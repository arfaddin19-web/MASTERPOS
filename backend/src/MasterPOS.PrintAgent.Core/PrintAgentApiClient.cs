using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace MasterPOS.PrintAgent.Core;

/// <summary>
/// The real wire client for the three agent endpoints
/// (PRINT-AGENT-PROTOCOL §9). Outbound HTTPS only — no listener, no inbound
/// firewall rule (§10.1).
///
/// Every failure is folded into an <see cref="ApiOutcome"/> instead of
/// throwing: the engine's loop makes keep-polling/backoff/stop decisions
/// from the outcome alone, and the tray renders the same enum for humans —
/// one vocabulary for both.
/// </summary>
public sealed class PrintAgentApiClient : IPrintAgentApi
{
    private readonly Uri _baseUri;
    private readonly string _token;
    private readonly string _deviceId;
    private readonly HttpClient _http;

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    public PrintAgentApiClient(AgentConfig config, HttpClient? http = null)
    {
        _baseUri = new Uri(config.ServerUrl.TrimEnd('/') + "/");
        _token = config.Token;
        _deviceId = config.DeviceId;
        _http = http ?? new HttpClient();

        // Both headers ride EVERY call (protocol §4.4): the bearer is the
        // agent JWT, X-Device-Id is the device-identity convention and must
        // equal the token's deviceId claim — the server 401s on a split.
        // Pre-enrollment the token is empty, so nothing is attached and the
        // anonymous code exchange goes out clean.
        if (!string.IsNullOrWhiteSpace(_token))
        {
            _http.DefaultRequestHeaders.Authorization =
                new AuthenticationHeaderValue("Bearer", _token);
            if (!_http.DefaultRequestHeaders.Contains("X-Device-Id"))
                _http.DefaultRequestHeaders.Add("X-Device-Id", _deviceId);
        }
    }

    public async Task<ApiResult<EnrollResult>> EnrollAsync(
        string code, string name, CancellationToken ct)
    {
        try
        {
            // Anonymous: the one-time code IS the credential (§4.2).
            using var response = await _http.PostAsJsonAsync(
                new Uri(_baseUri, "api/print/agent/enroll"),
                new { code, deviceId = _deviceId, name, version = AgentVersion.Current() },
                Json, ct);
            return await ReadAsync<EnrollResult>(response, ApiOutcome.Unauthorized, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            return new ApiResult<EnrollResult>(ApiOutcome.Network, null, Describe(ex), null);
        }
    }

    public async Task<ApiResult<IReadOnlyList<PollJob>>> PollAsync(
        IReadOnlyList<string> printers, int waitSeconds, string version, CancellationToken ct)
    {
        try
        {
            // The hold itself can eat most of the wait — the HTTP timeout
            // must outlive it (the server clamps at 30 s, so 60 s leaves
            // room for transit + processing before we call it a network
            // failure and re-poll).
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(Math.Max(60, waitSeconds + 30)));

            using var response = await _http.PostAsJsonAsync(
                new Uri(_baseUri, "api/print/agent/jobs"),
                new { waitSeconds, printers, version },
                Json, timeout.Token);
            var result = await ReadAsync<PollResponse>(response, ApiOutcome.Unauthorized, timeout.Token);
            if (!result.Ok)
                return new ApiResult<IReadOnlyList<PollJob>>(
                    result.Outcome, null, result.Message, result.StatusCode);
            return new ApiResult<IReadOnlyList<PollJob>>(
                ApiOutcome.Ok, result.Value?.Jobs ?? Array.Empty<PollJob>(), null, 200);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            // A disconnect mid-hold is NORMAL (proxy timeout, line blip):
            // the caller treats it as Network → re-polls immediately-ish.
            return new ApiResult<IReadOnlyList<PollJob>>(ApiOutcome.Network, null, Describe(ex), null);
        }
    }

    public async Task<ApiResult<bool>> AckAsync(Guid jobId, string outcome, string? error, CancellationToken ct)
    {
        try
        {
            using var response = await _http.PostAsJsonAsync(
                new Uri(_baseUri, $"api/print/agent/jobs/{jobId}/ack"),
                new { outcome, error },
                Json, ct);
            var result = await ReadAsync<Empty>(response, ApiOutcome.Unauthorized, ct);
            return new ApiResult<bool>(result.Outcome, result.Ok, result.Message, result.StatusCode);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            return new ApiResult<bool>(ApiOutcome.Network, false, Describe(ex), null);
        }
    }

    /// <summary>Reads the body, maps status codes to outcomes. 401 splits by
    /// the server's message: the protocol gives revocation its own text
    /// (§4.4), everything else 401 is a credential problem.</summary>
    private static async Task<ApiResult<T>> ReadAsync<T>(
        HttpResponseMessage response, ApiOutcome unauthorized, CancellationToken ct)
    {
        var status = (int)response.StatusCode;
        string? body = null;
        try { body = await response.Content.ReadAsStringAsync(ct); }
        catch (Exception ex) when (ex is IOException or OperationCanceledException) { /* status-only */ }

        var message = ExtractMessage(body);
        if (response.IsSuccessStatusCode)
        {
            try
            {
                var value = JsonSerializer.Deserialize<T>(body ?? string.Empty, Json);
                return value is null
                    ? new ApiResult<T>(ApiOutcome.ServerError, default!, "Empty response body.", status)
                    : new ApiResult<T>(ApiOutcome.Ok, value, null, status);
            }
            catch (JsonException)
            {
                return new ApiResult<T>(ApiOutcome.ServerError, default!, "Unreadable response body.", status);
            }
        }

        var outcome = response.StatusCode switch
        {
            HttpStatusCode.Unauthorized =>
                message is not null && message.Contains("revoked", StringComparison.OrdinalIgnoreCase)
                    ? ApiOutcome.Revoked
                    : unauthorized,
            HttpStatusCode.PaymentRequired => ApiOutcome.Locked,
            HttpStatusCode.Conflict => ApiOutcome.LocalQueueConflict,
            _ => ApiOutcome.ServerError,
        };
        return new ApiResult<T>(outcome, default!, message ?? $"Server returned {status}.", status);
    }

    private static string? ExtractMessage(string? body)
    {
        if (string.IsNullOrWhiteSpace(body))
            return null;
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("message", out var message))
                return message.GetString();
        }
        catch (JsonException) { /* fall through */ }
        return null;
    }

    private static string Describe(Exception ex) => ex switch
    {
        TaskCanceledException => "Timed out or disconnected.",
        HttpRequestException http when http.StatusCode is not null => $"HTTP {(int)http.StatusCode.Value}.",
        HttpRequestException => "Cannot reach the server.",
        _ => ex.Message,
    };

    private sealed record PollResponse(IReadOnlyList<PollJob> Jobs);

    private sealed record Empty();
}
