namespace MasterPOS.Application.Auth;

/// <summary>
/// Self-service password reset by an emailed one-time code.
///
/// There was no way out of a forgotten password before this existed except
/// direct SQL: setup is one-shot ("Setup has already been completed on this
/// install"), exactly one Admin role user typically exists, and the admin
/// reset screen is itself behind the password that is lost. This is the
/// missing third path -- the code goes to the address already on the user's
/// profile, so nothing new has to be enrolled first.
///
/// <para><see cref="RequestCodeAsync"/> never reveals whether an account
/// exists; <see cref="ResetAsync"/> is the only method that changes anything
/// and it demands a correct, unexpired, un-attempted-out code.</para>
/// </summary>
public interface IPasswordResetService
{
    /// <summary>Generates, stores and emails a 6-digit code. Returns the fixed
    /// success message regardless of outcome (see
    /// <see cref="RequestPasswordResetResponse.Sent"/>); throws only for
    /// server-wide conditions such as SMTP not being configured.</summary>
    Task<RequestPasswordResetResponse> RequestCodeAsync(
        RequestPasswordResetRequest request, string? host, CancellationToken ct = default);

    /// <summary>Verifies the code and replaces the password. Throws
    /// <see cref="AppException"/> for an unknown/expired/over-attempted code or
    /// a weak password -- never says WHICH of this user's codes failed.</summary>
    Task ResetAsync(ResetPasswordWithOtpRequest request, string? host, CancellationToken ct = default);
}
