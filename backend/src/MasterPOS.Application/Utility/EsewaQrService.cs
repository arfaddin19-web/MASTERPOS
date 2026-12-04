using System.Globalization;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MasterPOS.Application.Common;
using MasterPOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MasterPOS.Application.Utility;

public interface IEsewaQrService
{
    /// <summary>Books an eSewa INTENT payment for <paramref name="amount"/> using the
    /// company's stored eSewa credentials and returns the payment URL to render as a
    /// QR plus the handle to poll settlement status with.</summary>
    Task<EsewaQrCreated> CreateAsync(decimal amount, string? reference, CancellationToken ct);

    Task<EsewaQrStatus> CheckStatusAsync(string bookingId, string correlationId, CancellationToken ct);
}

public record EsewaQrCreated(string BookingId, string CorrelationId, string QrPayload);

public record EsewaQrStatus(bool Paid, string? Detail);

/// <summary>
/// Speaks eSewa's INTENT payment API (the <c>checkout.esewa.com.np</c> merchant
/// endpoints; <c>rc-checkout</c> is the test realm). Every request is signed with
/// HMAC-SHA256 (base64) over the signed fields — for booking the canonical form is
/// <c>product_code=X,amount=Y,transaction_uuid=Z</c> and for the status check
/// <c>booking_id=X,product_code=Y,correlation_id=Z</c>, exactly as eSewa's own
/// INTENT reference clients do it. The validated test-vector pair is pinned in
/// MasterPOS.Tests so a signature change fails CI before any live money is at risk.
/// </summary>
public class EsewaQrService : IEsewaQrService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(25) };

    private const string LiveBase = "https://checkout.esewa.com.np";
    private const string RcBase = "https://rc-checkout.esewa.com.np";
    private const string BookPath = "/api/client/intent/payment/book";
    private const string StatusPath = "/api/client/intent/payment/status";

    private readonly MasterPosDbContext _db;
    private readonly ICurrentUserContext _currentUser;

    public EsewaQrService(MasterPosDbContext db, ICurrentUserContext currentUser)
    {
        _db = db;
        _currentUser = currentUser;
    }

    public async Task<EsewaQrCreated> CreateAsync(decimal amount, string? reference, CancellationToken ct)
    {
        var (productCode, accessKey, baseUrl, callbackUrl) = await LoadCredentialsAsync(ct);

        var transactionUuid = reference is { Length: > 0 and <= 50 }
            ? SanitizeTxn(reference)
            : BuildTxn();

        // The amount canonical string MUST match how the decimal serialises in the
        // JSON body (no forced ".00"): "100" not "100.00", else eSewa's own
        // reconstruction of the signed fields differs and rejects the signature.
        var amountText = amount.ToString(CultureInfo.InvariantCulture);
        var canonical = $"product_code={productCode},amount={amountText},transaction_uuid={transactionUuid}";
        var signature = HmacSha256Base64(accessKey, canonical);

        var request = new Dictionary<string, object?>
        {
            ["product_code"] = productCode,
            ["amount"] = decimal.Parse(amountText, CultureInfo.InvariantCulture),
            ["transaction_uuid"] = transactionUuid,
            ["signed_field_names"] = "product_code,amount,transaction_uuid",
            ["signature"] = signature,
            ["callback_url"] = callbackUrl,
            ["redirect_url"] = callbackUrl,
            ["properties"] = new Dictionary<string, string> { ["remarks"] = "MasterPOS payment", ["customer_id"] = "POS" },
        };

        var doc = await PostJsonAsync($"{baseUrl}{BookPath}", request, ct);

        var bookingId = FindString(doc, "booking_id") ?? FindString(doc, "bookingId");
        var paymentUrl = FindString(doc, "payment_url")
                       ?? FindString(doc, "paymentUrl")
                       ?? FindString(doc, "qr_image")
                       ?? FindString(doc, "qr_message")
                       ?? FindString(doc, "qr");
        if (string.IsNullOrEmpty(bookingId))
            throw new AppException("eSewa accepted the booking but returned no booking_id.");
        if (string.IsNullOrEmpty(paymentUrl))
            throw new AppException("eSewa accepted the booking but returned no payment URL to render.");

        // eSewa may return a correlation_id for the status call; when absent a
        // merchant-generated one is fine — either way we hand it back so the
        // same value signs the status request.
        var correlationId = FindString(doc, "correlation_id") ?? FindString(doc, "correlationId") ?? BuildCorrelationId();

        return new EsewaQrCreated(bookingId, correlationId, paymentUrl);
    }

    public async Task<EsewaQrStatus> CheckStatusAsync(string bookingId, string correlationId, CancellationToken ct)
    {
        var (productCode, accessKey, baseUrl, _) = await LoadCredentialsAsync(ct);

        var canonical = $"booking_id={bookingId},product_code={productCode},correlation_id={correlationId}";
        var signature = HmacSha256Base64(accessKey, canonical);

        var request = new Dictionary<string, object?>
        {
            ["booking_id"] = bookingId,
            ["product_code"] = productCode,
            ["correlation_id"] = correlationId,
            ["signed_field_names"] = "booking_id,product_code,correlation_id",
            ["signature"] = signature,
        };

        var doc = await PostJsonAsync($"{baseUrl}{StatusPath}", request, ct);

        var state = FindString(doc, "state")
                 ?? FindString(doc, "status")
                 ?? FindString(doc, "payment_status")
                 ?? FindString(doc, "bill_status");
        var detail = FindString(doc, "status_message")
                  ?? FindString(doc, "message")
                  ?? FindString(doc, "state")
                  ?? FindString(doc, "status");

        return new EsewaQrStatus(IsPaid(state), detail);
    }

    // ---- signature + canonical helpers (public static so the validated test
    //      vectors in MasterPOS.Tests can pin them without network access) ----

    public static string BuildBookSignature(string accessKey, string productCode, string amountText, string transactionUuid)
        => HmacSha256Base64(accessKey, $"product_code={productCode},amount={amountText},transaction_uuid={transactionUuid}");

    public static string BuildStatusSignature(string accessKey, string bookingId, string productCode, string correlationId)
        => HmacSha256Base64(accessKey, $"booking_id={bookingId},product_code={productCode},correlation_id={correlationId}");

    public static string LiveEndpoint => LiveBase;
    public static string RcEndpoint => RcBase;

    public static string EndpointFor(string? environment)
        => string.Equals(environment?.Trim(), "rc", StringComparison.OrdinalIgnoreCase)
            ? RcBase
            : LiveBase;

    /// <summary>eSewa's state enum is INITIATED / PENDING / COMPLETED / CANCELLED;
    /// only a settlement counts, never a booked-but-unpaid state.</summary>
    public static bool IsPaid(string? state)
    {
        if (string.IsNullOrWhiteSpace(state)) return false;
        var s = state.Trim();
        if (bool.TryParse(s, out var b)) return b;
        return s.Equals("completed", StringComparison.OrdinalIgnoreCase)
            || s.Equals("success", StringComparison.OrdinalIgnoreCase)
            || s.Equals("successful", StringComparison.OrdinalIgnoreCase)
            || s.Equals("paid", StringComparison.OrdinalIgnoreCase)
            || s.Equals("COMPLETED", StringComparison.Ordinal)
            || s.Equals("SUCCESS", StringComparison.Ordinal)
            || s.Equals("PAID", StringComparison.Ordinal)
            || s.StartsWith("completed", StringComparison.OrdinalIgnoreCase);
    }

    private async Task<(string productCode, string accessKey, string baseUrl, string callbackUrl)> LoadCredentialsAsync(CancellationToken ct)
    {
        var mode = await _db.PaymentModeSettings.SingleOrDefaultAsync(
                       m => m.CompanyId == _currentUser.CompanyId && m.Code == "ESewa", ct)
                   ?? throw new AppException("eSewa is not set up for this company.");

        if (!mode.IsDynamicQrEnabled)
            throw new AppException("Dynamic QR is disabled for eSewa. Turn it on in Settings → Payment Modes first.");

        var productCode = mode.QrMerchantId?.Trim();
        var accessKey = mode.QrSecretKey?.Trim();
        var callbackUrl = mode.QrReturnUrl?.Trim();
        var environment = mode.QrEnvironment?.Trim();

        var missing = new List<string>();
        if (string.IsNullOrEmpty(productCode)) missing.Add("Merchant ID (product code)");
        if (string.IsNullOrEmpty(accessKey)) missing.Add("Access Key");
        if (missing.Count > 0)
            throw new AppException($"eSewa QR credentials are incomplete: {string.Join(", ", missing)}. Save them in Settings → Payment Modes.");
        if (string.IsNullOrEmpty(callbackUrl))
            throw new AppException("eSewa needs a Callback URL (where eSewa posts the payment webhook). Save it in Settings → Payment Modes.");

        return (productCode!, accessKey!, EndpointFor(environment), callbackUrl!);
    }

    private static string BuildTxn()
    {
        var random = Random.Shared.Next(1000, 9999);
        return $"MP{DateTime.UtcNow:yyyyMMddHHmmss}{random}";
    }

    private static string SanitizeTxn(string reference)
        => new(reference.Where(char.IsLetterOrDigit).ToArray());

    private static string BuildCorrelationId(int length = 16)
    {
        var bytes = RandomNumberGenerator.GetBytes(length);
        return Convert.ToHexString(bytes).ToUpperInvariant();
    }

    private static async Task<JsonDocument> PostJsonAsync(string url, Dictionary<string, object?> request, CancellationToken ct)
    {
        try
        {
            using var response = await Http.PostAsJsonAsync(url, request, ct);
            var body = await response.Content.ReadAsStringAsync(ct);
            JsonDocument doc;
            try { doc = JsonDocument.Parse(body); }
            catch (JsonException) { throw new AppException($"eSewa returned an unreadable response ({response.StatusCode}): {Truncate(body)}"); }

            // eSewa surfaces failures as booleans plus a message field — surface
            // that message instead of pretending the call succeeded.
            var success = ReadBool(doc, "success");
            if (success == false)
            {
                var message = FindString(doc, "error")
                           ?? FindString(doc, "message")
                           ?? FindString(doc, "error_message")
                           ?? FindString(doc, "data");
                throw new AppException($"eSewa: {Truncate(message ?? "request failed")}");
            }

            if (!response.IsSuccessStatusCode)
                throw new AppException($"eSewa rejected the request ({response.StatusCode}): {Truncate(body)}");
            return doc;
        }
        catch (AppException) { throw; }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            throw new AppException("Could not reach eSewa. Check this machine's internet access and try again.");
        }
    }

    private static bool? ReadBool(JsonDocument doc, string name)
    {
        foreach (var property in EnumerateProperties(doc.RootElement))
        {
            if (!string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase)) continue;
            if (property.Value.ValueKind == JsonValueKind.True) return true;
            if (property.Value.ValueKind == JsonValueKind.False) return false;
            if (property.Value.ValueKind == JsonValueKind.String && bool.TryParse(property.Value.GetString(), out var b)) return b;
            return null;
        }
        return null;
    }

    private static string? FindString(JsonDocument doc, string name)
    {
        foreach (var property in EnumerateProperties(doc.RootElement))
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase)
                && property.Value.ValueKind == JsonValueKind.String)
                return property.Value.GetString();
        }
        return null;
    }

    private static IEnumerable<JsonProperty> EnumerateProperties(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object) yield break;
        foreach (var property in root.EnumerateObject())
        {
            yield return property;
            foreach (var nested in EnumerateProperties(property.Value)) yield return nested;
        }
    }

    private static string HmacSha256Base64(string accessKey, string message)
    {
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(accessKey));
        var hash = hmac.ComputeHash(Encoding.UTF8.GetBytes(message));
        return Convert.ToBase64String(hash);
    }

    private static string Truncate(string text) => text.Length > 400 ? string.Concat(text.AsSpan(0, 400), "…") : text;
}