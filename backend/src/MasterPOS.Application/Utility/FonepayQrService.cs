using System.Collections.Concurrent;
using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MasterPOS.Application.Common;
using MasterPOS.Domain.Utility;
using MasterPOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MasterPOS.Application.Utility;

public interface IFonepayQrService
{
    /// <summary>Asks Fonepay for a live dynamic-QR payment for <paramref name="amount"/>
    /// using the company's stored Fonepay credentials. Returns the raw QR payload to
    /// render at the till and the PRN to poll the settlement status with.</summary>
    Task<FonepayQrCreated> CreateAsync(decimal amount, string? reference, CancellationToken ct);

    Task<FonepayQrStatus> CheckStatusAsync(string prn, CancellationToken ct);
}

public record FonepayQrCreated(string Prn, string QrPayload);

public record FonepayQrStatus(bool Paid, string? Detail, bool Scanned = false);

/// <summary>
/// Generates Fonepay dynamic QR codes through one of two transports, selected by the
/// mode's <c>QrEnvironment</c> ("Settings -> Payment Modes -> Fonepay -> Integration"):
/// <list type="bullet">
/// <item><b>Portal (default, "Fonepay Portal API")</b> — signs in to Fonepay's corporate
/// platform (the same API behind fonebiz.fonepay.com) with the company's Fonebizz
/// username/password, holds a bearer session, and calls
/// <c>corporate-kong.fonepay.com/.../qr/dynamic</c>. Settlement is confirmed by matching
/// the embedded PRN against the corporate transaction list. This is the transport every
/// modern Fonepay integration (including the Fonebiz portal itself) uses.</item>
/// <item><b>ThirdParty ("Third-party Merchant API")</b> — the classic
/// <c>merchantapi.fonepay.com</c> endpoints, signed with HMAC-SHA512 over
/// <c>amount,prn,merchantCode,remarks1,remarks2</c> / <c>prn,merchantCode</c> with the
/// merchant credentials. Kept intact for when Fonepay provisions a third-party API user
/// for the account (their spec V1.2 flow).</item>
/// </list>
/// Fonepay reports business failures (bad creds, bad signature) variously — as HTTP
/// 200/201 bodies with <c>success</c>/<c>isSuccess</c> false plus a <c>message</c>, as
/// M99-format 400s, or as empty 401s — all surfaced here as clear <see cref="AppException"/>
/// messages rather than pretending the call succeeded.
/// </summary>
public class FonepayQrService : IFonepayQrService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(25) };

    // --- Third-party merchant API (spec V1.2) ---
    private const string ApiBase = "https://merchantapi.fonepay.com";
    private const string DownloadPath = "/api/merchant/merchantDetailsForThirdParty/thirdPartyDynamicQrDownload";
    private const string StatusPath = "/api/merchant/merchantDetailsForThirdParty/thirdPartyDynamicQrGetStatus";

    // --- Fonepay Portal (corporate) API — the platform behind fonebiz.fonepay.com ---
    private const string PortalAuthBase = "https://corporate-kong.fonepay.com/corporate/auth";
    private const string PortalApiBase = "https://corporate-kong.fonepay.com/corporate/api/v1";
    private const string PortalClientCode = "CORPORATE_USER";
    private const string PortalOrigin = "https://fonebiz.fonepay.com";

    /// <summary>Bearer sessions per company+username, refreshed before expiry.</summary>
    private static readonly ConcurrentDictionary<string, PortalSession> Sessions = new();

    /// <summary>Resolved link/sub-merchant/terminal ids per company+merchant PAN.</summary>
    private static readonly ConcurrentDictionary<string, PortalIds> IdCache = new();

    /// <summary>Live till QR sessions. Fonepay hands every generated QR its own
    /// websocket URL; that socket pushes QR-verification (customer scanned) and
    /// payment-success events in real time, so status checks read these flags first
    /// and fall back to the transaction list (restarts, missed pushes).</summary>
    private sealed class PortalQrSession
    {
        public PortalQrSession(string key, string? webSocketUrl)
        {
            Key = key;
            WebSocketUrl = webSocketUrl;
            CreatedUtc = DateTime.UtcNow;
        }

        public string Key { get; }
        public string? WebSocketUrl { get; }
        public DateTime CreatedUtc { get; }
        public volatile bool Scanned;
        public volatile bool Paid;
        public CancellationTokenSource? Cts;
    }

    /// <summary>Keyed by "companyId:prn" — one active QR per till.</summary>
    private static readonly ConcurrentDictionary<string, PortalQrSession> QrSessions = new();

    private static readonly SemaphoreSlim SessionGate = new(1, 1);

    private sealed record PortalSession(string Jwt, DateTime ExpiresUtc, string CorporateCode);

    private sealed record PortalIds(long LinkId, long SubMerchantId, long TerminalId);

    /// <summary>HTTP 401 from the portal API — the caller refreshes the session once and retries.</summary>
    private sealed class PortalUnauthorizedException : Exception;

    private readonly MasterPosDbContext _db;
    private readonly ICurrentUserContext _currentUser;

    public FonepayQrService(MasterPosDbContext db, ICurrentUserContext currentUser)
    {
        _db = db;
        _currentUser = currentUser;
    }

    public async Task<FonepayQrCreated> CreateAsync(decimal amount, string? reference, CancellationToken ct)
    {
        var mode = await LoadModeAsync(ct);
        var prn = ChoosePrn(reference);

        if (IsPortalMode(mode))
            return await PortalCreateAsync(mode, amount, prn, ct);

        var (code, secret, username, password) = RequireThirdPartyCredentials(mode);
        var amountText = amount.ToString("0.00", CultureInfo.InvariantCulture);
        var remarks1 = "MasterPOS FonePay";
        var remarks2 = prn;
        var message = $"{amountText},{prn},{code},{remarks1},{remarks2}";
        var signature = HmacSha512Hex(secret, message);

        var request = new Dictionary<string, string>
        {
            ["amount"] = amountText,
            ["remarks1"] = remarks1,
            ["remarks2"] = remarks2,
            ["prn"] = prn,
            ["merchantCode"] = code,
            ["username"] = username,
            ["password"] = password,
            ["dataValidation"] = signature,
        };

        var payload = await PostJsonAsync($"{ApiBase}{DownloadPath}", request, ct, context: $"merchant code {code}");
        var qr = FindString(payload, "qrMessage");
        if (qr is not { Length: > 0 })
            qr = FindAnyQrPayload(payload);
        if (qr is { Length: > 0 })
            return new FonepayQrCreated(prn, qr);

        throw new AppException("Fonepay accepted the request but returned no QR payload.");
    }

    public async Task<FonepayQrStatus> CheckStatusAsync(string prn, CancellationToken ct)
    {
        var mode = await LoadModeAsync(ct);

        if (IsPortalMode(mode))
            return await PortalStatusAsync(mode, prn, ct);

        var (code, secret, username, password) = RequireThirdPartyCredentials(mode);
        var signature = HmacSha512Hex(secret, $"{prn},{code}");

        var request = new Dictionary<string, string>
        {
            ["prn"] = prn,
            ["merchantCode"] = code,
            ["username"] = username,
            ["password"] = password,
            ["dataValidation"] = signature,
        };

        var payload = await PostJsonAsync($"{ApiBase}{StatusPath}", request, ct, context: $"merchant code {code}");
        var status = FindString(payload, "paymentStatus")
                     ?? FindString(payload, "payment_status")
                     ?? FindString(payload, "status");

        var paid = status is not null && IsPaid(status);
        return new FonepayQrStatus(paid, status);
    }

    // ------------------------------------------------------------------
    // Portal (corporate) transport
    // ------------------------------------------------------------------

    private async Task<FonepayQrCreated> PortalCreateAsync(PaymentModeSetting mode, decimal amount, string prn, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                var session = await GetPortalSessionAsync(mode, ct, forceRefresh: attempt > 0);
                var ids = await GetPortalIdsAsync(mode, session, ct);
                var url = $"{PortalApiBase}/merchant-collection/linked-merchants/{ids.LinkId}/qr/dynamic";
                var body = new { amount, remarks = prn, subMerchantId = ids.SubMerchantId, terminalId = ids.TerminalId };
                var (status, text) = await PortalSendAsync(HttpMethod.Post, url, body, session.Jwt, ct);

                using var doc = ParsePortalBody(text, status);
                EnsurePortalSuccess(doc, text, status, "qr");
                var qr = FindString(doc, "qrMessage");
                if (qr is not { Length: > 0 })
                    throw new AppException("Fonepay accepted the request but returned no QR payload.");

                // Fonepay gives every QR its own websocket for scan/payment pushes —
                // listen for them so the till can show "scanned" and settle instantly.
                // Best-effort: a failed socket never fails the QR itself.
                RegisterPortalQrSession(_currentUser.CompanyId, prn, FindString(doc, "websocketId"));
                return new FonepayQrCreated(prn, qr);
            }
            catch (PortalUnauthorizedException) when (attempt == 0)
            {
                // Stale/early-expired session — refresh and retry once.
            }
        }
    }

    private async Task<FonepayQrStatus> PortalStatusAsync(PaymentModeSetting mode, string prn, CancellationToken ct)
    {
        // 1) Real-time first: the QR's own websocket push already told us the outcome.
        var qrKey = $"{_currentUser.CompanyId}:{prn}";
        QrSessions.TryGetValue(qrKey, out var qrSession);
        if (qrSession is not null && qrSession.CreatedUtc < DateTime.UtcNow.AddMinutes(-30))
        {
            RetirePortalQrSession(qrSession); // socket long gone — settle via transactions below
            qrSession = null;
        }
        if (qrSession is { Paid: true })
        {
            RetirePortalQrSession(qrSession);
            return new FonepayQrStatus(true, "Success", qrSession.Scanned);
        }

        // 2) Fallback (and the source of truth): the corporate transaction list.
        var (from, to) = StatusDateRange(prn);
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                var session = await GetPortalSessionAsync(mode, ct, forceRefresh: attempt > 0);
                var ids = await GetPortalIdsAsync(mode, session, ct);
                var url = $"{PortalApiBase}/merchant-collection/collections/transactions/filtered" +
                          $"?page=0&size=100&fromTransmissionDateTime={from}&toTransmissionDateTime={to}";
                var body = new { merchantId = ids.LinkId };
                var (status, text) = await PortalSendAsync(HttpMethod.Post, url, body, session.Jwt, ct);

                using var doc = ParsePortalBody(text, status);
                EnsurePortalSuccess(doc, text, status, "transactions");

                var scanned = qrSession?.Scanned == true;
                var content = FindIn(doc.RootElement, "content");
                if (content is { ValueKind: JsonValueKind.Array })
                {
                    foreach (var row in content.Value.EnumerateArray())
                    {
                        var remarks = FindStringIn(row, "remarks") ?? FindStringIn(row, "remarks1");
                        if (remarks is null || !remarks.Contains(prn, StringComparison.OrdinalIgnoreCase))
                            continue;
                        var paymentStatus = FindStringIn(row, "paymentStatus");
                        if (paymentStatus is null)
                            continue;
                        var paid = IsPaid(paymentStatus);
                        if (paid && qrSession is not null)
                            RetirePortalQrSession(qrSession);
                        return new FonepayQrStatus(paid, paymentStatus, scanned);
                    }
                }

                // No matching row yet — the QR simply hasn't been paid.
                return new FonepayQrStatus(false, "pending", scanned);
            }
            catch (PortalUnauthorizedException) when (attempt == 0)
            {
                // Stale/early-expired session — refresh and retry once.
            }
        }
    }

    /// <summary>Tracks a freshly generated QR's websocket (retiring any previous one —
    /// the till only ever shows a single active QR) and starts its listener.</summary>
    private static void RegisterPortalQrSession(Guid companyId, string prn, string? webSocketUrl)
    {
        var prefix = companyId + ":";
        foreach (var existing in QrSessions.ToArray())
        {
            if (existing.Key.StartsWith(prefix, StringComparison.Ordinal) && existing.Key != prefix + prn)
                RetirePortalQrSession(existing.Value);
        }

        var session = new PortalQrSession(prefix + prn, webSocketUrl);
        QrSessions[session.Key] = session;
        if (!string.IsNullOrEmpty(webSocketUrl))
            _ = ListenPortalQrAsync(session);
    }

    private static void RetirePortalQrSession(PortalQrSession session)
    {
        QrSessions.TryRemove(session.Key, out _);
        try { session.Cts?.Cancel(); }
        catch (ObjectDisposedException) { /* listener already wound down */ }
    }

    /// <summary>Connects to Fonepay's per-QR websocket and folds incoming pushes into
    /// the session's Scanned/Paid flags. Any failure just ends the listener — status
    /// checks then rely on the transaction list, exactly as before this existed.</summary>
    private static async Task ListenPortalQrAsync(PortalQrSession session)
    {
        var cts = new CancellationTokenSource(TimeSpan.FromMinutes(30));
        session.Cts = cts;
        try
        {
            using var ws = new ClientWebSocket();
            ws.Options.SetRequestHeader("Origin", PortalOrigin);
            await ws.ConnectAsync(new Uri(session.WebSocketUrl!), cts.Token);

            var buffer = new byte[16 * 1024];
            while (!cts.IsCancellationRequested && ws.State == WebSocketState.Open)
            {
                var message = new StringBuilder();
                WebSocketReceiveResult result;
                do
                {
                    result = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), cts.Token);
                    if (result.MessageType == WebSocketMessageType.Close)
                        return;
                    message.Append(Encoding.UTF8.GetString(buffer, 0, result.Count));
                } while (!result.EndOfMessage);

                ApplyPortalQrPush(session, message.ToString());
                if (session.Paid)
                    return;
            }
        }
        catch (OperationCanceledException) { /* timed out or retired */ }
        catch (Exception)
        {
            // Best-effort only — the transaction-list fallback covers settlement.
        }
    }

    /// <summary>Fonepay wraps the payload in transactionStatus (a JSON string), which
    /// carries QRVerified on scan and paymentSuccess on settlement. Outer and inner
    /// levels are both inspected to tolerate shape drift across Fonepay releases.</summary>
    private static void ApplyPortalQrPush(PortalQrSession session, string message)
    {
        try
        {
            using var doc = JsonDocument.Parse(message);
            ApplyPortalQrPushTo(session, doc.RootElement);
            var inner = FindString(doc, "transactionStatus");
            if (inner is { Length: > 0 } && inner.TrimStart().StartsWith('{'))
            {
                using var innerDoc = JsonDocument.Parse(inner);
                ApplyPortalQrPushTo(session, innerDoc.RootElement);
            }
        }
        catch (JsonException)
        {
            // Unparseable frame — ignore; the next one may be well-formed.
        }
    }

    private static void ApplyPortalQrPushTo(PortalQrSession session, JsonElement root)
    {
        if (ReadBoolIn(root, "QRVerified") == true) session.Scanned = true;
        var message = FindStringIn(root, "message");
        if (string.Equals(message, "VERIFIED", StringComparison.OrdinalIgnoreCase)) session.Scanned = true;
        if (ReadBoolIn(root, "paymentSuccess") == true) session.Paid = true;
    }

    /// <summary>Signs in to the Fonepay corporate platform (email-lookup -> corporate-login)
    /// and caches the bearer JWT until shortly before its exp.</summary>
    private async Task<PortalSession> GetPortalSessionAsync(PaymentModeSetting mode, CancellationToken ct, bool forceRefresh = false)
    {
        var username = mode.QrUsername?.Trim();
        var password = mode.QrPassword?.Trim();
        if (string.IsNullOrEmpty(username) || string.IsNullOrEmpty(password))
            throw new AppException("Fonepay Portal credentials are incomplete: username and password are required. Save your Fonebizz login in Settings -> Payment Modes.");

        var key = $"{_currentUser.CompanyId}:{username}";
        if (!forceRefresh && Sessions.TryGetValue(key, out var cached) && cached.ExpiresUtc > DateTime.UtcNow.AddSeconds(90))
            return cached;

        await SessionGate.WaitAsync(ct);
        try
        {
            if (!forceRefresh && Sessions.TryGetValue(key, out cached) && cached.ExpiresUtc > DateTime.UtcNow.AddSeconds(90))
                return cached;

            // 1) Resolve the corporate code for this username (avoids hand-entered code drift).
            var (lookupStatus, lookupText) = await PortalSendAsync(
                HttpMethod.Post, $"{PortalAuthBase}/authentication/email-lookup",
                new { emailOrUsername = username, clientCode = PortalClientCode }, jwt: null, ct);
            using (var lookupDoc = ParsePortalBody(lookupText, lookupStatus))
            {
                EnsurePortalSuccess(lookupDoc, lookupText, lookupStatus, "lookup");
                var corporateCode = FindString(lookupDoc, "corporateCode");
                if (string.IsNullOrEmpty(corporateCode))
                    throw new AppException("Fonepay could not find a corporate account for this username. Check the Username in Settings -> Payment Modes.");

                // 2) Exchange username+password for a bearer session.
                var (loginStatus, loginText) = await PortalSendAsync(
                    HttpMethod.Post, $"{PortalAuthBase}/authentication/corporate-login",
                    new { emailOrUsername = username, password, clientCode = PortalClientCode, corporateCode }, jwt: null, ct);
                using var loginDoc = ParsePortalBody(loginText, loginStatus);
                EnsurePortalSuccess(loginDoc, loginText, loginStatus, "login");

                if (ReadBool(loginDoc, "passwordExpired") == true)
                    throw new AppException("Your Fonepay password has expired. Change it in the Fonebiz portal, then update it in Settings -> Payment Modes.");

                var accessToken = FindString(loginDoc, "accessToken");
                if (string.IsNullOrEmpty(accessToken))
                    throw new AppException("Fonepay login returned no session token. Check the saved username & password in Settings -> Payment Modes.");

                var jwt = StripBearerPrefix(accessToken);
                var session = new PortalSession(jwt, TryReadJwtExpiry(jwt) ?? DateTime.UtcNow.AddMinutes(5), corporateCode);
                Sessions[key] = session;
                return session;
            }
        }
        finally
        {
            SessionGate.Release();
        }
    }

    /// <summary>Resolves (and caches) the merchant link + default sub-merchant + default
    /// terminal for this company — the ids the portal's QR endpoint requires.</summary>
    private async Task<PortalIds> GetPortalIdsAsync(PaymentModeSetting mode, PortalSession session, CancellationToken ct)
    {
        var key = $"{_currentUser.CompanyId}:{mode.QrMerchantId}";
        if (IdCache.TryGetValue(key, out var cached))
            return cached;

        var (linkStatus, linkText) = await PortalSendAsync(
            HttpMethod.Get, $"{PortalApiBase}/merchant-collection/linked-merchants", body: null, session.Jwt, ct);
        using var linkDoc = ParsePortalBody(linkText, linkStatus);
        EnsurePortalSuccess(linkDoc, linkText, linkStatus, "linked-merchants");

        var links = FindIn(linkDoc.RootElement, "data");
        if (links is not { ValueKind: JsonValueKind.Array } || links.Value.GetArrayLength() == 0)
            throw new AppException("No linked merchant found on your Fonepay account. Open the Fonebiz portal and confirm the merchant is linked.");

        long? linkId = null;
        var wantedPan = mode.QrMerchantId?.Trim();
        foreach (var link in links.Value.EnumerateArray())
        {
            var pan = FindStringIn(link, "fonepayPan");
            if (wantedPan is { Length: > 0 } && pan is not null &&
                (pan.Equals(wantedPan, StringComparison.OrdinalIgnoreCase) || pan.EndsWith(wantedPan, StringComparison.OrdinalIgnoreCase)))
            {
                linkId = FindLongIn(link, "id");
                break;
            }
        }
        linkId ??= FindLongIn(links.Value.EnumerateArray().First(), "id");
        if (linkId is null)
            throw new AppException("Could not read the merchant link id from Fonepay's response.");

        var (hierStatus, hierText) = await PortalSendAsync(
            HttpMethod.Get, $"{PortalApiBase}/merchant-collection/linked-merchants/{linkId}/hierarchy", body: null, session.Jwt, ct);
        using var hierDoc = ParsePortalBody(hierText, hierStatus);
        EnsurePortalSuccess(hierDoc, hierText, hierStatus, "hierarchy");

        var data = FindIn(hierDoc.RootElement, "data");
        if (data is not { ValueKind: JsonValueKind.Object })
            throw new AppException("No sub-merchant found on your Fonepay account hierarchy.");
        var subs = FindIn(data.Value, "subMerchants");
        if (subs is not { ValueKind: JsonValueKind.Array } || subs.Value.GetArrayLength() == 0)
            throw new AppException("No sub-merchant found on your Fonepay account hierarchy.");
        var sub = PickDefault(subs.Value) ?? throw new AppException("No sub-merchant found on your Fonepay account hierarchy.");
        var terminals = FindIn(sub, "terminals");
        if (terminals is not { ValueKind: JsonValueKind.Array } || terminals.Value.GetArrayLength() == 0)
            throw new AppException("No terminal found for your Fonepay sub-merchant.");
        var terminal = PickDefault(terminals.Value) ?? throw new AppException("No terminal found for your Fonepay sub-merchant.");

        var subId = FindLongIn(sub, "id");
        var terminalId = FindLongIn(terminal, "id");
        if (subId is null || terminalId is null)
            throw new AppException("Could not read terminal ids from Fonepay's hierarchy response.");

        var ids = new PortalIds(linkId.Value, subId.Value, terminalId.Value);
        IdCache[key] = ids;
        return ids;
    }

    /// <summary>Prefers the element marked isDefault, else the first one.</summary>
    private static JsonElement? PickDefault(JsonElement array)
    {
        JsonElement? first = null;
        foreach (var item in array.EnumerateArray())
        {
            first ??= item;
            if (ReadBoolIn(item, "isDefault") == true)
                return item;
        }
        return first;
    }

    private static async Task<(int Status, string Body)> PortalSendAsync(HttpMethod method, string url, object? body, string? jwt, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, url);
        if (!string.IsNullOrEmpty(jwt))
            request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + jwt);
        request.Headers.TryAddWithoutValidation("Origin", PortalOrigin);
        // Fonepay's gateway 500s on requests with no User-Agent at all — send a
        // normal browser UA (verified: identical request fails UA-less, passes with it).
        request.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/152.0.0.0 Safari/537.36");
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (body is not null)
            request.Content = JsonContent.Create(body);

        HttpResponseMessage response;
        try
        {
            response = await Http.SendAsync(request, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            throw new AppException($"Could not reach Fonepay ({url}). Check the machine's internet access and try again.");
        }

        using (response)
        {
            var text = await response.Content.ReadAsStringAsync(ct);
            if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized)
                throw new PortalUnauthorizedException();
            return ((int)response.StatusCode, text);
        }
    }

    private static JsonDocument ParsePortalBody(string body, int status)
    {
        if (string.IsNullOrWhiteSpace(body))
            throw new AppException($"Fonepay rejected the request (HTTP {status}). Check the saved Username & Password in Settings -> Payment Modes.");
        try
        {
            return JsonDocument.Parse(body);
        }
        catch (JsonException)
        {
            throw new AppException($"Fonepay returned an unreadable response (HTTP {status}): {Truncate(body)}");
        }
    }

    private static void EnsurePortalSuccess(JsonDocument doc, string body, int status, string step = "request")
    {
        var ok = ReadBool(doc, "isSuccess") ?? ReadBool(doc, "success");
        if (ok == false)
            throw new AppException($"Fonepay ({step}): {Truncate(FindString(doc, "message") ?? $"request failed (HTTP {status})")} [HTTP {status}]");
        if (status < 200 || status >= 300)
            throw new AppException($"Fonepay ({step}) rejected the request (HTTP {status}): {Truncate(body)}");
    }

    private static string StripBearerPrefix(string token)
        => token.StartsWith("BEARER ", StringComparison.OrdinalIgnoreCase) ? token[6..].Trim()
         : token.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? token[7..].Trim()
         : token;

    /// <summary>Reads the exp claim out of a JWT so sessions refresh before Fonepay expires them.</summary>
    private static DateTime? TryReadJwtExpiry(string jwt)
    {
        try
        {
            var parts = jwt.Split('.');
            if (parts.Length < 2) return null;
            var payload = parts[1].Replace('-', '+').Replace('_', '/');
            payload = payload.PadRight(payload.Length + (4 - payload.Length % 4) % 4, '=');
            using var doc = JsonDocument.Parse(Convert.FromBase64String(payload));
            if (doc.RootElement.TryGetProperty("exp", out var exp) && exp.TryGetInt64(out var seconds))
                return DateTimeOffset.FromUnixTimeSeconds(seconds).UtcDateTime;
        }
        catch (Exception ex) when (ex is FormatException or JsonException or ArgumentOutOfRangeException)
        {
            // Fall through to the short default — a re-login on expiry is harmless.
        }
        return null;
    }

    /// <summary>Payment date window for the transaction-list lookup. The PRN embeds its
    /// creation timestamp (MP+yyyyMMddHHmmss...), so the window starts there and always
    /// extends to today (a payment can land after midnight).</summary>
    private static (string From, string To) StatusDateRange(string prn)
    {
        var today = DateTime.Now.Date;
        var from = today.AddDays(-1);
        if (prn.StartsWith("MP", StringComparison.Ordinal) && prn.Length >= 16 &&
            DateTime.TryParseExact(prn.Substring(2, 14), "yyyyMMddHHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var created))
        {
            from = created.Date;
        }
        if (from > today) from = today;
        return (from.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
    }

    // ------------------------------------------------------------------
    // Shared plumbing
    // ------------------------------------------------------------------

    private async Task<PaymentModeSetting> LoadModeAsync(CancellationToken ct)
    {
        var mode = await _db.PaymentModeSettings.SingleOrDefaultAsync(
                       m => m.CompanyId == _currentUser.CompanyId && m.Code == "Fonepay", ct)
                   ?? throw new AppException("Fonepay is not set up for this company.");

        if (!mode.IsDynamicQrEnabled)
            throw new AppException("Dynamic QR is disabled for Fonepay. Turn it on in Settings -> Payment Modes first.");
        return mode;
    }

    /// <summary>Portal is the default transport (null/empty/"Portal"); the classic
    /// third-party merchant API is only used when explicitly selected.</summary>
    private static bool IsPortalMode(PaymentModeSetting mode)
        => !string.Equals(mode.QrEnvironment?.Trim(), "ThirdParty", StringComparison.OrdinalIgnoreCase);

    private static (string code, string secret, string username, string password) RequireThirdPartyCredentials(PaymentModeSetting mode)
    {
        var code = mode.QrMerchantId?.Trim();
        var secret = mode.QrSecretKey?.Trim();
        var username = mode.QrUsername?.Trim();
        var password = mode.QrPassword?.Trim();

        var missing = new List<string>();
        if (string.IsNullOrEmpty(code)) missing.Add("Merchant ID");
        if (string.IsNullOrEmpty(secret)) missing.Add("Secret Key");
        if (string.IsNullOrEmpty(username)) missing.Add("Username");
        if (string.IsNullOrEmpty(password)) missing.Add("Password");
        if (missing.Count > 0)
            throw new AppException($"Fonepay QR credentials are incomplete: {string.Join(", ", missing)}. Save them in Settings -> Payment Modes.");

        return (code!, secret!, username!, password!);
    }

    private static string ChoosePrn(string? reference)
        => reference is { Length: > 0 and <= 20 } ? SanitizePrn(reference) : BuildPrn();

    private static async Task<JsonDocument> PostJsonAsync(string url, Dictionary<string, string> request, CancellationToken ct, string? context = null)
    {
        try
        {
            using var response = await Http.PostAsJsonAsync(url, request, ct);
            var body = await response.Content.ReadAsStringAsync(ct);
            JsonDocument doc;
            try { doc = JsonDocument.Parse(body); }
            catch (JsonException) { throw new AppException($"Fonepay returned an unreadable response ({response.StatusCode}): {Truncate(body)}"); }

            // Fonepay reports failures (bad creds, bad hash) as HTTP 200/201
            // bodies carrying success/isSuccess=false + a message. Surface that
            // message instead of pretending the call succeeded.
            var success = ReadBool(doc, "success") ?? ReadBool(doc, "isSuccess");
            var errorMessage = FindString(doc, "message");
            if (success == false)
            {
                var hint = errorMessage?.Contains("INVALID USERNAME OR PASSWORD", StringComparison.OrdinalIgnoreCase) == true
                    ? " Use your Fonepay login username (often your phone number), not the email."
                    : null;
                throw new AppException(
                    $"Fonepay: {Truncate(errorMessage ?? "request failed")}{(string.IsNullOrEmpty(context) ? "" : $" ({context})")}{hint}");
            }

            if (!response.IsSuccessStatusCode)
                throw new AppException($"Fonepay rejected the request ({response.StatusCode}): {Truncate(body)}");
            return doc;
        }
        catch (AppException) { throw; }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            throw new AppException($"Could not reach Fonepay ({url}). Check the machine's internet access and try again.");
        }
    }

    /// <summary>Case-insensitive bool read from a JSON bool or "true"/"false" string.</summary>
    private static bool? ReadBool(JsonDocument doc, string name)
        => ReadBoolIn(doc.RootElement, name);

    private static bool? ReadBoolIn(JsonElement root, string name)
    {
        foreach (var property in EnumerateProperties(root))
        {
            if (!string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase)) continue;
            if (property.Value.ValueKind == JsonValueKind.True) return true;
            if (property.Value.ValueKind == JsonValueKind.False) return false;
            if (property.Value.ValueKind == JsonValueKind.String && bool.TryParse(property.Value.GetString(), out var b)) return b;
            return null;
        }
        return null;
    }

    /// <summary>Searches a JSON response for the first property whose name matches
    /// <paramref name="name"/> (case-insensitive) with a string value.</summary>
    private static string? FindString(JsonDocument doc, string name)
        => FindStringIn(doc.RootElement, name);

    private static string? FindStringIn(JsonElement root, string name)
    {
        foreach (var property in EnumerateProperties(root))
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase)
                && property.Value.ValueKind == JsonValueKind.String)
                return property.Value.GetString();
        }
        return null;
    }

    /// <summary>The object's OWN (direct) property matching <paramref name="name"/> — never
    /// nested. Deliberately non-recursive: an id must come from this object, and recursing
    /// would return a child's id first (e.g. a terminal id inside a sub-merchant).</summary>
    private static long? FindLongIn(JsonElement root, string name)
    {
        if (root.ValueKind != JsonValueKind.Object) return null;
        foreach (var property in root.EnumerateObject())
        {
            if (!string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase)) continue;
            if (property.Value.ValueKind == JsonValueKind.Number && property.Value.TryGetInt64(out var n)) return n;
            if (property.Value.ValueKind == JsonValueKind.String && long.TryParse(property.Value.GetString(), out var s)) return s;
            return null;
        }
        return null;
    }

    /// <summary>First property matching <paramref name="name"/> with any JSON value — used
    /// to walk known portal envelopes (data/content/subMerchants/...).</summary>
    private static JsonElement? FindIn(JsonElement root, string name)
    {
        foreach (var property in EnumerateProperties(root))
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
                return property.Value;
        }
        return null;
    }

    /// <summary>Union of the QR payload property names the different Fonepay
    /// deployments have been seen to return (QrMessage, qrCode, qrURL...).</summary>
    private static string? FindAnyQrPayload(JsonDocument doc)
    {
        foreach (var property in EnumerateProperties(doc.RootElement))
        {
            if (property.Value.ValueKind != JsonValueKind.String) continue;
            var value = property.Value.GetString();
            if (value is null || value.Length < 8) continue;
            if (property.Name.Contains("message", StringComparison.OrdinalIgnoreCase)
                || property.Name.Contains("qr", StringComparison.OrdinalIgnoreCase))
                return value;
        }
        return null;
    }

    private static IEnumerable<JsonProperty> EnumerateProperties(JsonElement root)
    {
        // Objects yield their properties; arrays are walked too — Fonepay nests
        // key values (corporateCode in corporateOptions[], txns in content[]) inside
        // arrays, and a lookup that stops at arrays silently misses them.
        if (root.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in root.EnumerateObject())
            {
                yield return property;
                foreach (var nested in EnumerateProperties(property.Value)) yield return nested;
            }
        }
        else if (root.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in root.EnumerateArray())
            {
                foreach (var nested in EnumerateProperties(item)) yield return nested;
            }
        }
    }

    private static bool IsPaid(string status)
    {
        var s = status.Trim();
        if (bool.TryParse(s, out var b)) return b;
        return s.Equals("paid", StringComparison.OrdinalIgnoreCase)
            || s.Equals("completed", StringComparison.OrdinalIgnoreCase)
            || s.Equals("success", StringComparison.OrdinalIgnoreCase)
            || s.Equals("successful", StringComparison.OrdinalIgnoreCase)
            || s.Equals("COMPLETED", StringComparison.Ordinal)
            || s.StartsWith("completed", StringComparison.OrdinalIgnoreCase);
    }

    private static string BuildPrn()
    {
        var random = Random.Shared.Next(1000, 9999);
        return $"MP{DateTime.Now:yyyyMMddHHmmss}{random}";
    }

    private static string SanitizePrn(string reference)
    {
        var cleaned = new string(reference.Where(char.IsLetterOrDigit).ToArray());
        return cleaned.Length < 6 ? BuildPrn() : cleaned[..Math.Min(cleaned.Length, 20)];
    }

    private static string HmacSha512Hex(string secret, string message)
    {
        using var hmac = new HMACSHA512(Encoding.UTF8.GetBytes(secret));
        var hash = hmac.ComputeHash(Encoding.UTF8.GetBytes(message));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static string Truncate(string text) => text.Length > 400 ? $"{text[..400]}..." : text;
}
