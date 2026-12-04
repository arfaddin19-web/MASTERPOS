using System.Net.Http;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using MasterPOS.Application.Common;
using MasterPOS.Domain.Core;
using MasterPOS.Domain.Sales;
using MasterPOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MasterPOS.Application.Utility;

/// <summary>Outcome of one CBMS sync attempt. <c>null</c> from the service
/// means sync is disabled for the company (no attempt made); otherwise
/// <c>Success</c> is true on the IRD's HTTP 200 confirmation.</summary>
public record CbmsSyncResultDto(
    bool Success,
    string? Error,
    DateTime? SyncedAtUtc,
    string? ResponseCode = null);

/// <summary>
/// Real-time IRD e-billing (CBMS / CFMS) push for closed sale bills and
/// posted credit notes. The IRD authenticates per request — the taxpayer
/// username/password and the seller PAN ride in the JSON body — and answers
/// with a bare integer body: 200 = accepted, 100 = invalid login,
/// 101 = bill absent or already posted, 102 = failed to save credit note,
/// 103 = unknown, 104 = payload/date validation failed, 105 = return bill
/// not found. Every failure is kept on the Order/SalesReturn row so the
/// operator can fix the cause and retry without re-keying the bill.
/// </summary>
public interface ICbmsService
{
    Task<CbmsSyncResultDto?> SyncSaleBillAsync(Guid orderId, CancellationToken ct = default);
    Task<CbmsSyncResultDto?> SyncCreditNoteAsync(Guid returnId, CancellationToken ct = default);

    /// <summary>Manual re-push of a bill that failed to sync — persists the
    /// fresh outcome on the order. Throws when CBMS is disabled.</summary>
    Task<CbmsSyncResultDto> RetrySaleBillAsync(Guid orderId, CancellationToken ct = default);

    /// <summary>Manual re-push of a credit note that failed to sync —
    /// persists the fresh outcome on the return. Throws when CBMS is
    /// disabled.</summary>
    Task<CbmsSyncResultDto> RetryCreditNoteAsync(Guid returnId, CancellationToken ct = default);
}

public class CbmsService : ICbmsService
{
    private const string BaseUrl = "https://cbapi.ird.gov.np";

    // Same static-client pattern as FonepayQrService. A real-time push happens
    // on the close path, so the timeout stays short — a dead IRD endpoint must
    // never stall billing for long (the bill still closes and can be retried).
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };

    private readonly MasterPosDbContext _db;
    private readonly ICurrentUserContext _currentUser;

    public CbmsService(MasterPosDbContext db, ICurrentUserContext currentUser)
    {
        _db = db;
        _currentUser = currentUser;
    }

    public async Task<CbmsSyncResultDto?> SyncSaleBillAsync(Guid orderId, CancellationToken ct = default)
    {
        var (company, fiscalYearLabel) = await LoadContextAsync(ct);
        if (!company.CbmsEnabled)
            return null;

        var order = await _db.Orders
            .Include(o => o.Customer)
            .SingleOrDefaultAsync(o => o.Id == orderId && o.CompanyId == _currentUser.CompanyId && !o.IsDeleted, ct)
            ?? throw new AppException("Order not found.");

        var payload = BuildBillPayload(company, order, fiscalYearLabel);
        return await PostAsync("/api/bill", payload, ct);
    }

    public async Task<CbmsSyncResultDto?> SyncCreditNoteAsync(Guid returnId, CancellationToken ct = default)
    {
        var (company, fiscalYearLabel) = await LoadContextAsync(ct);
        if (!company.CbmsEnabled)
            return null;

        // The credit note snapshots its own amounts/number; the original bill
        // (Order) still carries the ref invoice number and the buyer PAN.
        var ret = await _db.SalesReturns
            .Include(r => r.Order)
            .ThenInclude(o => o.Customer)
            .SingleOrDefaultAsync(r => r.Id == returnId && r.CompanyId == _currentUser.CompanyId && !r.IsDeleted, ct)
            ?? throw new AppException("Credit note not found.");

        var payload = BuildBillReturnPayload(company, ret, fiscalYearLabel);
        return await PostAsync("/api/billreturn", payload, ct);
    }

    public async Task<CbmsSyncResultDto> RetrySaleBillAsync(Guid orderId, CancellationToken ct = default)
    {
        var result = await SyncSaleBillAsync(orderId, ct)
            ?? throw new AppException("CBMS sync is disabled — turn it on in Database settings before retrying.");
        var order = await _db.Orders.SingleAsync(o => o.Id == orderId, ct);
        order.CbmsSynced = result.Success;
        order.CbmsSyncError = result.Success ? null : result.Error;
        order.CbmsSyncedAtUtc = result.SyncedAtUtc;
        if (!result.Success) order.CbmsRetryCount++;
        await _db.SaveChangesAsync(ct);
        return result;
    }

    public async Task<CbmsSyncResultDto> RetryCreditNoteAsync(Guid returnId, CancellationToken ct = default)
    {
        var result = await SyncCreditNoteAsync(returnId, ct)
            ?? throw new AppException("CBMS sync is disabled — turn it on in Database settings before retrying.");
        var ret = await _db.SalesReturns.SingleAsync(r => r.Id == returnId, ct);
        ret.CbmsSynced = result.Success;
        ret.CbmsSyncError = result.Success ? null : result.Error;
        ret.CbmsSyncedAtUtc = result.SyncedAtUtc;
        if (!result.Success) ret.CbmsRetryCount++;
        await _db.SaveChangesAsync(ct);
        return result;
    }

    private async Task<(Company Company, string FiscalYearLabel)> LoadContextAsync(CancellationToken ct)
    {
        var company = await _db.Companies.SingleOrDefaultAsync(c => c.Id == _currentUser.CompanyId, ct)
            ?? throw new AppException("Company not found.");
        var fiscalYear = await _db.FiscalYears.AsNoTracking()
            .OrderByDescending(f => f.StartDate)
            .FirstOrDefaultAsync(f => f.CompanyId == _currentUser.CompanyId && !f.IsDeleted, ct);
        return (company, fiscalYear?.Label ?? "");
    }

    private Dictionary<string, object?> BuildBillPayload(
        Company company, Order order, string fiscalYearLabel)
    {
        var (taxable, vat, exempt) = SplitTax(order.BillType ?? "Vat", order.GrandTotalAmount, order.VatAmount, company.VatRatePercent);
        // The stamped B.S. date wins; the register UI usually supplies it, but
        // older POS flows close bills without it — then the close time
        // converted to B.S. (today, for a fresh close) is used so the IRD push
        // still succeeds. This must never throw: sync runs on the close path.
        var billDate = order.OrderDateBs is { Length: > 0 } bs
            ? NepaliDateConverter.ToCbmsDateFormat(bs)
            : NepaliDateConverter.ToCbmsDateFormat(
                NepaliDateConverter.ToBsString(order.ClosedAtUtc ?? DateTime.UtcNow) ?? "");

        return new Dictionary<string, object?>
        {
            ["username"] = company.CbmsUsername,
            ["password"] = company.CbmsPassword,
            ["seller_pan"] = company.CbmsSellerPan,
            ["buyer_pan"] = order.Customer?.VatOrPanNumber,
            ["fiscal_year"] = FiscalYearSegment(fiscalYearLabel),
            ["buyer_name"] = order.Customer?.Name,
            ["invoice_number"] = order.BillNo ?? order.OrderNumber,
            ["invoice_date"] = billDate,
            ["total_sales"] = order.GrandTotalAmount,
            ["taxable_sales_vat"] = taxable,
            ["vat"] = vat,
            ["excisable_amount"] = 0m,
            ["excise"] = 0m,
            ["taxable_sales_hst"] = 0m,
            ["hst"] = 0m,
            ["amount_for_esf"] = 0m,
            ["esf"] = 0m,
            ["export_sales"] = 0m,
            ["tax_exempted_sales"] = exempt,
            ["isrealtime"] = true,
            ["datetimeclient"] = CbmsClientTime(),
        };
    }

    private Dictionary<string, object?> BuildBillReturnPayload(
        Company company, SalesReturn ret, string fiscalYearLabel)
    {
        var (taxable, vat, exempt) = SplitTax(ret.BillType, ret.GrandTotalAmount, ret.VatAmount, company.VatRatePercent);
        var returnDate = (ret.ReturnDateBs is { } bs ? NepaliDateConverter.ToCbmsDateFormat(bs) : null)
            ?? NepaliDateConverter.ToCbmsDateFormat(NepaliDateConverter.ToBsString(DateTime.UtcNow))
            ?? throw new AppException("Could not resolve a B.S. date for the credit note.");

        return new Dictionary<string, object?>
        {
            ["username"] = company.CbmsUsername,
            ["password"] = company.CbmsPassword,
            ["seller_pan"] = company.CbmsSellerPan,
            ["buyer_pan"] = ret.Order.Customer?.VatOrPanNumber,
            ["fiscal_year"] = FiscalYearSegment(fiscalYearLabel),
            ["buyer_name"] = ret.Order.Customer?.Name,
            ["ref_invoice_number"] = ret.Order.BillNo ?? ret.Order.OrderNumber,
            ["credit_note_number"] = ret.CreditNoteNumber,
            ["credit_note_date"] = returnDate,
            ["reason_for_return"] = ret.Reason,
            ["total_sales"] = ret.GrandTotalAmount,
            ["taxable_sales_vat"] = taxable,
            ["vat"] = vat,
            ["excisable_amount"] = 0m,
            ["excise"] = 0m,
            ["taxable_sales_hst"] = 0m,
            ["hst"] = 0m,
            ["amount_for_esf"] = 0m,
            ["esf"] = 0m,
            ["export_sales"] = 0m,
            ["tax_exempted_sales"] = exempt,
            ["isrealtime"] = true,
            ["datetimeclient"] = CbmsClientTime(),
        };
    }

    /// <summary>
    /// Splits a bill/credit-note total into the IRD's taxable / vat / exempt
    /// buckets. VAT bills: the VAT share is extracted at the company rate and
    /// the exempt bucket absorbs the non-vatable plus any round-off (so the
    /// three always sum back to the grand total). PAN (zero-rated) bills are
    /// reported entirely as exempt — no VAT was collected.
    /// </summary>
    private static (decimal Taxable, decimal Vat, decimal Exempt) SplitTax(
        string billType, decimal grandTotal, decimal vatAmount, decimal vatRatePercent)
    {
        if (billType != "Vat" || vatRatePercent <= 0 || vatAmount <= 0)
            return (0m, 0m, grandTotal);

        // invert VAT = round(netVatable * rate / (100 + rate)) → gross vatable
        var taxable = Math.Round(vatAmount * (100m + vatRatePercent) / vatRatePercent - vatAmount, 2);
        return (taxable, vatAmount, Math.Round(grandTotal - taxable - vatAmount, 2));
    }

    /// <summary>"83/84" (or "2083/84") → "2083.84", the fiscal year key the IRD
    /// expects. Already-dotted labels pass through untouched.</summary>
    private static string FiscalYearSegment(string label)
    {
        if (string.IsNullOrWhiteSpace(label)) return "";
        var m = Regex.Match(label.Trim(), @"^(\d{2,4})\s*[/-]\s*(\d{2})$");
        if (m.Success)
        {
            var start = int.Parse(m.Groups[1].Value);
            var year = start < 100 ? 2000 + start : start;
            return $"{year}.{m.Groups[2].Value}";
        }
        return label.Replace('/', '.');
    }

    private async Task<CbmsSyncResultDto?> PostAsync(
        string path, Dictionary<string, object?> payload, CancellationToken ct)
    {
        var contentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
        var request = new HttpRequestMessage(HttpMethod.Post, BaseUrl + path)
        {
            Content = JsonContent.Create(payload, contentType),
        };

        // A real-time push rides the close path, so a request failure is
        // surfaced as a sync-error string and the bill still stands — the
        // operator retries from the bill list once connectivity/credentials
        // are fixed.
        try
        {
            using var response = await Http.SendAsync(request, ct);
            var body = (await response.Content.ReadAsStringAsync(ct)).Trim();
            var syncedAt = DateTime.UtcNow;
            if (!response.IsSuccessStatusCode)
                return new CbmsSyncResultDto(false, $"HTTP {(int)response.StatusCode} — {Truncate(body)}", syncedAt, $"http-{(int)response.StatusCode}");

            if (int.TryParse(body, out var code) && code == 200)
                return new CbmsSyncResultDto(true, null, syncedAt, "200");

            return new CbmsSyncResultDto(false, DescribeError(body), syncedAt, body);
        }
        catch (OperationCanceledException)
        {
            return new CbmsSyncResultDto(false,
                $"Timed out contacting {BaseUrl} — the bill data is unchanged and can be retried.", DateTime.UtcNow, "timeout");
        }
        catch (HttpRequestException ex)
        {
            return new CbmsSyncResultDto(false, $"Could not reach {BaseUrl}: {ex.Message}", DateTime.UtcNow, "network");
        }
    }

    // The IRD deserializes datetimeclient as a System.DateTime — ASP.NET Core
    // (System.Text.Json) accepts ISO-8601 only, so "yyyy-MM-dd HH:mm:ss" 400s
    // before the payload is even validated. Send Nepal wall-clock time
    // (UTC+5:45), the seller's real client time, in ISO-8601.
    private static string CbmsClientTime()
    {
        try
        {
            var tz = TimeZoneInfo.FindSystemTimeZoneById("Nepal Standard Time");
            return TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, tz)
                .ToString("yyyy-MM-ddTHH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
        }
        catch (TimeZoneNotFoundException)
        {
            return DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
        }
    }

    private static string DescribeError(string body)
    {
        return body switch
        {
            "100" => "100 — invalid username/password (check the CBMS credentials in Database settings)",
            "101" => "101 — bill does not exist or was already posted (duplicate)",
            "102" => "102 — the IRD could not save the credit note for this return",
            "103" => "103 — unknown IRD error",
            "104" => "104 — payload / date validation failed (check invoice vs credit-note dates)",
            "105" => "105 — the referenced return bill was not found",
            _ => $"Unexpected IRD response: {Truncate(body)}",
        };
    }

    private static string Truncate(string value, int max = 2000)
        => value.Length <= max ? value : value[..max] + "…";
}