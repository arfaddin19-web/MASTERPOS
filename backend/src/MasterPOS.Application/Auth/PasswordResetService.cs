using System.Collections.Concurrent;
using System.Security.Cryptography;
using MasterPOS.Application.Common;
using MasterPOS.Domain.Auth;
using MasterPOS.Domain.Utility;
using MasterPOS.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace MasterPOS.Application.Auth;

/// <summary>
/// Password reset by an emailed one-time code -- the third way out of a
/// forgotten password, after the administrator reset (which needs an
/// administrator) and direct SQL (which needs a DBA).
///
/// <para><b>Uniformity is the security property here.</b> Every account state
/// -- unknown username, deactivated, no email on file, or a send that failed --
/// returns the SAME sentence, so this anonymous endpoint cannot be used to
/// discover which usernames exist. The one error it does throw (SMTP not
/// configured) is decided BEFORE any account is looked up and is therefore
/// identical for every caller.</para>
/// </summary>
public sealed class PasswordResetService : IPasswordResetService
{
    private const int CodeTtlMinutes = 10;
    /// <summary>Wrong guesses a single code survives. 6 digits, 5 tries, 10
    /// minutes -- brute force is hopeless, and the auth rate limiter sits in
    /// front of the endpoint as a second wall.</summary>
    private const int MaxAttempts = 5;

    /// <summary>
    /// Codes live in process memory ON PURPOSE. This product runs one API per
    /// install (local-server-per-client), a code is valid for ten minutes, and
    /// a restart expiring outstanding codes early is the SAFE direction --
    /// persisting them would mean a table, a migration on every live database,
    /// and a row whose only purpose is to be deleted minutes later.
    /// </summary>
    private static readonly ConcurrentDictionary<string, PendingCode> Pending = new();

    /// <summary>Stored hashed, not in the clear: a memory dump of the box
    /// behind the counter should not hand over live reset codes.</summary>
    private sealed record PendingCode(string CodeHash, DateTimeOffset ExpiresAtUtc, int Attempts);

    private const string InvalidCodeMessage = "That code is invalid or has expired.";

    private readonly MasterPosDbContext _db;
    private readonly ITenantResolver _tenantResolver;
    private readonly IPasswordHasher<User> _passwordHasher;
    private readonly IEmailSender _email;

    public PasswordResetService(
        MasterPosDbContext db,
        ITenantResolver tenantResolver,
        IPasswordHasher<User> passwordHasher,
        IEmailSender email)
    {
        _db = db;
        _tenantResolver = tenantResolver;
        _passwordHasher = passwordHasher;
        _email = email;
    }

    public async Task<RequestPasswordResetResponse> RequestCodeAsync(
        RequestPasswordResetRequest request, string? host, CancellationToken ct = default)
    {
        // SERVER-WIDE, and checked before the account lookup so it is byte-for-byte
        // the same answer for every username -- it cannot become an oracle.
        if (!_email.IsConfigured)
            throw new AppException(
                "Password reset email is not configured on this server. " +
                "Ask an administrator to reset the password instead.");

        var username = request.Username?.Trim() ?? string.Empty;
        if (username.Length == 0)
            return new RequestPasswordResetResponse(RequestPasswordResetResponse.Sent);

        var companyId = await _tenantResolver.ResolveAsync(request.Org, host, ct);
        var user = await FindUserAsync(username, companyId, ct);

        // Unknown / deactivated / no email on file: indistinguishable from success.
        if (user is null || !user.IsActive || string.IsNullOrWhiteSpace(user.Email))
            return new RequestPasswordResetResponse(RequestPasswordResetResponse.Sent);

        var code = GenerateCode();
        var key = KeyFor(companyId, username);
        Pending[key] = new PendingCode(
            _passwordHasher.HashPassword(new User(), code),
            DateTimeOffset.UtcNow.AddMinutes(CodeTtlMinutes),
            0);

        string? deliveryError = null;
        try
        {
            await _email.SendAsync(user.Email!, CodeSubject, BuildBody(code), ct);
        }
        catch (Exception ex)
        {
            // The code is withdrawn: it was never delivered, so it must not stay
            // usable. The caller still gets the generic success -- surfacing this
            // would reveal that THIS username exists. It is returned out-of-band
            // for the controller to log.
            Pending.TryRemove(key, out _);
            deliveryError = ex.Message;
        }

        return new RequestPasswordResetResponse(RequestPasswordResetResponse.Sent, deliveryError);
    }

    public async Task ResetAsync(ResetPasswordWithOtpRequest request, string? host, CancellationToken ct = default)
    {
        // Same floor as the administrator's own reset (UserService:94) -- a
        // self-service path must not set a weaker password than an admin can.
        if (string.IsNullOrWhiteSpace(request.NewPassword) || request.NewPassword.Length < 6)
            throw new AppException("Password must be at least 6 characters.");

        var username = request.Username?.Trim() ?? string.Empty;
        var supplied = request.Code?.Trim() ?? string.Empty;
        if (username.Length == 0 || supplied.Length == 0)
            throw new AppException(InvalidCodeMessage);

        var companyId = await _tenantResolver.ResolveAsync(request.Org, host, ct);
        var user = await FindUserAsync(username, companyId, ct);

        // A wrong username gets the SAME message as a wrong code: never confirm
        // that an account exists to someone who does not hold its code.
        if (user is null || !user.IsActive)
            throw new AppException(InvalidCodeMessage);

        var key = KeyFor(companyId, username);
        if (!Pending.TryGetValue(key, out var pending))
            throw new AppException(InvalidCodeMessage);

        if (pending.Attempts >= MaxAttempts || DateTimeOffset.UtcNow > pending.ExpiresAtUtc)
        {
            Pending.TryRemove(key, out _);
            throw new AppException(InvalidCodeMessage);
        }

        // Count the attempt BEFORE checking, so guessing costs a try even when
        // the guess is wrong.
        Pending[key] = pending with { Attempts = pending.Attempts + 1 };

        if (_passwordHasher.VerifyHashedPassword(new User(), pending.CodeHash, supplied)
            != PasswordVerificationResult.Success)
        {
            throw new AppException(InvalidCodeMessage);
        }

        Pending.TryRemove(key, out _);

        user.PasswordHash = _passwordHasher.HashPassword(user, request.NewPassword);

        // Written directly rather than through IAuditLogger: that reads
        // ICurrentUserContext.CompanyId, which THROWS on an anonymous request
        // (no JWT claims), and AuditLogger swallows the exception -- so the
        // reset would look audited while recording nothing. The OTP proves the
        // caller IS this user, so attributing the row to them is accurate.
        _db.AuditLogEntries.Add(new AuditLogEntry
        {
            CompanyId = user.CompanyId,
            UserId = user.Id,
            Action = "Updated",
            EntityType = "Auth.Users",
            EntityId = user.Id,
            Description = $"reset own password via emailed code for user '{user.Username}'",
        });

        // ONE SaveChanges: password + audit commit together, so a crash can
        // never leave a changed password with no record of who changed it.
        await _db.SaveChangesAsync(ct);
    }

    /// <summary>The same lookup <c>AuthService.LoginAsync</c> performs:
    /// IgnoreQueryFilters so a stale token on the request cannot pre-scope the
    /// query (and zero the row for a legitimate caller), then the resolved
    /// tenant, exactly as login does.</summary>
    private async Task<User?> FindUserAsync(string username, Guid? companyId, CancellationToken ct)
    {
        var query = _db.Users
            .IgnoreQueryFilters()
            .Where(u => u.Username == username && !u.IsDeleted);

        if (companyId is not null)
            query = query.Where(u => u.CompanyId == companyId.Value);

        return await query.SingleOrDefaultAsync(ct);
    }

    private static string KeyFor(Guid? companyId, string username)
        => $"{companyId?.ToString() ?? "-"}|{username.ToLowerInvariant()}";

    /// <summary>Cryptographically strong -- a predictable code is a password
    /// reset anybody could complete.</summary>
    private static string GenerateCode()
        => RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");

    private const string CodeSubject = "Your MasterPOS password reset code";

    /// <summary>Plain text on purpose: it has to render in every mail client a
    /// counter till uses, and the code is spelled out rather than linked -- a
    /// link would hand the code to any mail scanner that follows URLs.</summary>
    private static string BuildBody(string code)
        =>
            "A password reset was requested for your MasterPOS account." +
            $"{Environment.NewLine}{Environment.NewLine}" +
            $"Your code is: {code}" +
            $"{Environment.NewLine}{Environment.NewLine}" +
            $"It expires in {CodeTtlMinutes} minutes." +
            $"{Environment.NewLine}{Environment.NewLine}" +
            "If you did not ask for this, ignore this email -- your password has NOT been changed.";
}
