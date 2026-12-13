using MasterPOS.Application.Accounting;
using MasterPOS.Application.Common;
using MasterPOS.Application.Inventory;
using MasterPOS.Domain.Accounting;
using MasterPOS.Domain.Common;
using MasterPOS.Domain.Masters;
using MasterPOS.Domain.Purchase;
using MasterPOS.Domain.Utility;
using MasterPOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using System.Text.RegularExpressions;

namespace MasterPOS.Application.Reports;

public class ReportService : IReportService
{
    private readonly MasterPosDbContext _db;
    private readonly ICurrentUserContext _currentUser;
    private readonly IStockValueService _stockValue;

    public ReportService(MasterPosDbContext db, ICurrentUserContext currentUser, IStockValueService stockValue)
    {
        _db = db;
        _currentUser = currentUser;
        _stockValue = stockValue;
    }

    public async Task<SalesSummaryDto> GetSalesSummaryAsync(DateOnly fromDate, DateOnly toDate, Guid? branchId = null, CancellationToken ct = default)
    {
        var (fromUtc, toUtc) = ToUtcRange(fromDate, toDate);
        var query = _db.Orders
            .Where(o => o.CompanyId == _currentUser.CompanyId && o.Status == OrderStatus.Paid
                && o.ClosedAtUtc >= fromUtc && o.ClosedAtUtc < toUtc);
        if (branchId is { } b) query = query.Where(o => o.BranchId == b);

        var orders = await query.ToListAsync(ct);
        var orderIds = orders.Select(o => o.Id).ToList();

        var byMode = await _db.OrderPayments
            .Where(p => orderIds.Contains(p.OrderId))
            .GroupBy(p => p.PaymentMode)
            .Select(g => new PaymentModeBreakdownDto(g.Key.ToString(), g.Sum(p => p.Amount)))
            .ToListAsync(ct);

        return new SalesSummaryDto(
            fromDate, toDate, orders.Count,
            orders.Sum(o => o.SubTotalAmount), orders.Sum(o => o.DiscountAmount),
            orders.Sum(o => o.VatAmount), orders.Sum(o => o.GrandTotalAmount), byMode);
    }

    /// <summary>Sales forecast over the next <paramref name="forecastDays"/> days,
    /// learned from the selected history window. Each weekday's average daily
    /// takings (so Fri/Sat peaks repeat weekly) are scaled by the window's
    /// second-half vs first-half trend — a plain, explainable model, no ML.</summary>
    public async Task<SalesForecastDto> GetSalesForecastAsync(DateOnly fromDate, DateOnly toDate, int forecastDays = 7, CancellationToken ct = default)
    {
        if (toDate < fromDate) (fromDate, toDate) = (toDate, fromDate);
        forecastDays = Math.Clamp(forecastDays, 1, 31);

        var (fromUtc, toUtc) = ToUtcRange(fromDate, toDate);
        var orders = await _db.Orders
            .Where(o => o.CompanyId == _currentUser.CompanyId && o.Status == OrderStatus.Paid
                && o.ClosedAtUtc >= fromUtc && o.ClosedAtUtc < toUtc)
            .ForActiveBranch(_currentUser.BranchId, o => o.BranchId)
            .Select(o => new { ClosedAtUtc = o.ClosedAtUtc!.Value, o.GrandTotalAmount })
            .ToListAsync(ct);

        var byDay = orders
            .GroupBy(o => DateOnly.FromDateTime(o.ClosedAtUtc))
            .ToDictionary(g => g.Key, g => (Amount: g.Sum(x => x.GrandTotalAmount), Count: g.Count()));

        var daily = new List<(DateOnly Date, decimal Amount, int Count)>();
        for (var d = fromDate; d <= toDate; d = d.AddDays(1))
        {
            var has = byDay.TryGetValue(d, out var v);
            daily.Add((d, has ? v.Amount : 0m, has ? v.Count : 0));
        }

        var historyTotal = daily.Sum(x => x.Amount);
        var historyAvg = daily.Count > 0 ? historyTotal / daily.Count : 0m;

        var weekdayAmount = new decimal[7];
        var weekdayOrders = new int[7];
        var weekdayDays = new int[7];
        foreach (var x in daily)
        {
            var w = (int)x.Date.DayOfWeek;
            weekdayAmount[w] += x.Amount;
            weekdayOrders[w] += x.Count;
            weekdayDays[w]++;
        }
        var weekdayAvg = new decimal[7];
        var weekdayAvgOrders = new double[7];
        for (var w = 0; w < 7; w++)
        {
            weekdayAvg[w] = weekdayDays[w] > 0 ? weekdayAmount[w] / weekdayDays[w] : historyAvg;
            weekdayAvgOrders[w] = weekdayDays[w] > 0 ? (double)weekdayOrders[w] / weekdayDays[w] : 0d;
        }

        // Trend = second half of the window vs the first half (clamped so a
        // single spike can't send the forecast wild).
        var half = daily.Count / 2;
        var trendPercent = 0m;
        var trendFactor = 1m;
        if (half > 0 && daily.Count - half > 0)
        {
            var older = daily.Take(half).Sum(x => x.Amount) / half;
            var recent = daily.Skip(half).Sum(x => x.Amount) / (daily.Count - half);
            if (older > 0m)
            {
                trendPercent = Math.Round((recent - older) / older * 100m, 1);
                trendFactor = Math.Clamp(recent / older, 0.5m, 2.0m);
            }
        }

        var rows = new List<SalesForecastDayDto>(forecastDays);
        for (var i = 1; i <= forecastDays; i++)
        {
            var date = toDate.AddDays(i);
            var w = (int)date.DayOfWeek;
            rows.Add(new SalesForecastDayDto(
                date.ToString("yyyy-MM-dd"),
                date.DayOfWeek.ToString(),
                w == 6,
                Math.Round(weekdayAvg[w] * trendFactor, 2),
                Math.Max(0, (int)Math.Round(weekdayAvgOrders[w] * (double)trendFactor)),
                Math.Round(weekdayAvg[w], 2),
                weekdayDays[w]));
        }

        var totalPredicted = rows.Sum(r => r.PredictedAmount);
        var history = daily
            .Select(x => new SalesForecastHistoryDayDto(
                x.Date.ToString("yyyy-MM-dd"), x.Date.DayOfWeek.ToString(), (int)x.Date.DayOfWeek == 6,
                Math.Round(x.Amount, 2), x.Count))
            .ToList();
        return new SalesForecastDto(fromDate, toDate, daily.Count, forecastDays,
            Math.Round(historyTotal, 2), Math.Round(historyAvg, 2), orders.Count,
            Math.Round(totalPredicted, 2), Math.Round(rows.Count > 0 ? totalPredicted / rows.Count : 0m, 2),
            trendPercent,
            "Each weekday's average daily sales across the selected period, scaled by the period's recent-vs-earlier trend.",
            rows, history);
    }

    public async Task<SalesCollectionDto> GetSalesCollectionAsync(DateOnly fromDate, DateOnly toDate, CancellationToken ct = default)
    {
        var (fromUtc, toUtc) = ToUtcRange(fromDate, toDate);
        var rows = await _db.OrderPayments
            .Where(p => p.Order.CompanyId == _currentUser.CompanyId && p.Order.Status == OrderStatus.Paid
                && p.PaidAtUtc >= fromUtc && p.PaidAtUtc < toUtc)
            // OrderPayment carries no BranchId of its own -- scope through the
            // parent Order, which is what actually owns the branch.
            .ForActiveBranch(_currentUser.BranchId, p => p.Order.BranchId)
            .OrderBy(p => p.PaidAtUtc)
            .Select(p => new
            {
                p.Id,
                p.Order.OrderNumber,
                p.PaidAtUtc,
                Mode = p.PaymentMode.ToString(),
                p.CashierUserId,
                p.Amount,
            })
            .ToListAsync(ct);

        var cashierIds = rows.Select(r => r.CashierUserId).Distinct().ToList();
        var cashiers = await _db.Users
            .Where(u => cashierIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.FullName, ct);

        var dtoRows = rows.Select(r => new SalesCollectionRowDto(r.Id, r.OrderNumber, r.PaidAtUtc, r.Mode,
            cashiers.GetValueOrDefault(r.CashierUserId) ?? "Unknown", r.Amount)).ToList();

        var byMode = dtoRows
            .GroupBy(r => r.PaymentMode)
            .Select(g => new PaymentModeBreakdownDto(g.Key, Math.Round(g.Sum(r => r.Amount), 2)))
            .ToList();
        var byCashier = dtoRows
            .GroupBy(r => r.CashierName)
            .Select(g => new CashierBreakdownDto(g.Key, Math.Round(g.Sum(r => r.Amount), 2)))
            .ToList();

        return new SalesCollectionDto(fromDate, toDate, Math.Round(dtoRows.Sum(r => r.Amount), 2), byMode, byCashier, dtoRows);
    }

    public async Task<SalesBookDto> GetSalesBookAsync(DateOnly fromDate, DateOnly toDate, bool includeCreditNotes = false, bool detail = false, CancellationToken ct = default)
    {
        var (fromUtc, toUtc) = ToUtcRange(fromDate, toDate);
        var info = await _db.Orders
            .Where(o => o.CompanyId == _currentUser.CompanyId && o.Status == OrderStatus.Paid
                && o.ClosedAtUtc >= fromUtc && o.ClosedAtUtc < toUtc)
            .ForActiveBranch(_currentUser.BranchId, o => o.BranchId)
            .OrderBy(o => o.ClosedAtUtc)
            .Select(o => new
            {
                o.Id,
                o.OrderNumber,
                o.BillNo,
                o.BillType,
                Type = o.OrderType.ToString(),
                Table = o.Table != null ? o.Table.TableNumber : null,
                Customer = o.Customer != null ? o.Customer.Name : null,
                o.TerminalName,
                ClosedAt = o.ClosedAtUtc!.Value,
                LineCount = o.Lines.Count,
                o.SubTotalAmount,
                o.DiscountAmount,
                o.VatAmount,
                o.RoundOffAmount,
                o.GrandTotalAmount,
                o.Note,
            })
            .ToListAsync(ct);

        var modesByOrder = (await _db.OrderPayments
                .Where(p => p.Order.CompanyId == _currentUser.CompanyId && p.Order.Status == OrderStatus.Paid
                    && p.Order.ClosedAtUtc >= fromUtc && p.Order.ClosedAtUtc < toUtc)
                .ForActiveBranch(_currentUser.BranchId, p => p.Order.BranchId)
                .Select(p => new { p.OrderId, p.PaymentMode })
                .ToListAsync(ct))
            .GroupBy(p => p.OrderId)
            .ToDictionary(g => g.Key, g => string.Join(", ", g.Select(x => x.PaymentMode.ToString()).Distinct().OrderBy(x => x)));

        // Detail granularity: the items inside each bill. Fetched only when
        // asked — Summary stays one row per bill with no line payload, so the
        // default response is byte-for-byte what it was before.
        var linesByOrder = new Dictionary<Guid, List<SalesBookLineDto>>();
        var linesByReturn = new Dictionary<Guid, List<SalesBookLineDto>>();
        if (detail)
        {
            var billLines = await _db.OrderLines
                .Where(l => l.Order.CompanyId == _currentUser.CompanyId
                    && l.Order.Status == OrderStatus.Paid
                    && l.Order.ClosedAtUtc >= fromUtc && l.Order.ClosedAtUtc < toUtc
                    && !l.IsDeleted)
                .Select(l => new { l.OrderId, ProductName = l.Product.Name, l.Quantity, l.UnitPrice, l.LineTotalAmount })
                .ToListAsync(ct);
            foreach (var g in billLines.GroupBy(x => x.OrderId))
                linesByOrder[g.Key] = g.Select(x => new SalesBookLineDto(x.ProductName, x.Quantity, x.UnitPrice, x.LineTotalAmount)).ToList();

            if (includeCreditNotes)
            {
                var returnLines = await _db.SalesReturnLines
                    .Where(l => l.SalesReturn.CompanyId == _currentUser.CompanyId
                        && !l.SalesReturn.IsDeleted
                        && l.SalesReturn.ReturnedAtUtc >= fromUtc && l.SalesReturn.ReturnedAtUtc < toUtc
                        && !l.IsDeleted)
                    .Select(l => new { l.SalesReturnId, l.ProductName, l.Quantity, l.UnitPrice, l.LineTotalAmount })
                    .ToListAsync(ct);
                foreach (var g in returnLines.GroupBy(x => x.SalesReturnId))
                    linesByReturn[g.Key] = g.Select(x => new SalesBookLineDto(x.ProductName, x.Quantity, x.UnitPrice, x.LineTotalAmount)).ToList();
            }
        }

        var rows = info.Select(o => new SalesBookRowDto(o.Id, o.OrderNumber,
            // OrderNumber is the internal ORD-… id; the IRD serial is BillNo.
            // Older bills carried the serial in OrderNumber only, so fall back.
            string.IsNullOrEmpty(o.BillNo) ? o.OrderNumber : o.BillNo, o.BillType, o.Type,
            o.Table, o.Customer, o.ClosedAt, o.LineCount,
            o.SubTotalAmount, o.DiscountAmount, o.VatAmount, o.RoundOffAmount, o.GrandTotalAmount,
            modesByOrder.GetValueOrDefault(o.Id), o.TerminalName, o.Note,
            linesByOrder.GetValueOrDefault(o.Id))).ToList();

        if (includeCreditNotes)
        {
            // Credit notes are posted refunds against paid bills; their amounts
            // are stored positive (the money given back), so they are negated
            // here so the register nets to money actually collected.
            var returns = await _db.SalesReturns
                .Where(r => r.CompanyId == _currentUser.CompanyId && !r.IsDeleted
                    && r.ReturnedAtUtc >= fromUtc && r.ReturnedAtUtc < toUtc)
                .ForActiveBranch(_currentUser.BranchId, r => r.BranchId)
                .OrderBy(r => r.ReturnedAtUtc)
                .Select(r => new
                {
                    r.Id,
                    r.CreditNoteNumber,
                    r.BillType,
                    r.CustomerName,
                    r.TerminalName,
                    r.ReturnedAtUtc,
                    Lines = r.Lines.Count,
                    r.SubTotalAmount,
                    r.DiscountAmount,
                    r.VatAmount,
                    r.RoundOffAmount,
                    r.GrandTotalAmount,
                    // A credit note's reason is mandatory at return time, so it
                    // lands in the same Remarks column as an order's note —
                    // every row of the register can say WHY.
                    r.Reason,
                })
                .ToListAsync(ct);

            rows.AddRange(returns.Select(r => new SalesBookRowDto(r.Id, r.CreditNoteNumber, r.CreditNoteNumber,
                "CN", "Return", null, r.CustomerName, r.ReturnedAtUtc, r.Lines,
                -r.SubTotalAmount, -r.DiscountAmount, -r.VatAmount, -r.RoundOffAmount, -r.GrandTotalAmount,
                null, r.TerminalName, r.Reason,
                linesByReturn.GetValueOrDefault(r.Id))));
            rows = rows.OrderBy(r => r.ClosedAtUtc).ToList();
        }

        return new SalesBookDto(fromDate, toDate, rows.Count,
            Math.Round(rows.Sum(r => r.SubTotal), 2), Math.Round(rows.Sum(r => r.Discount), 2),
            Math.Round(rows.Sum(r => r.Vat), 2), Math.Round(rows.Sum(r => r.GrandTotal), 2), rows);
    }

    /// <summary>IRD-style bill-wise sales register ("Materialized View"):
    /// one row per closed bill, with the tax-office column set (fiscal year,
    /// customer PAN, taxable/tax split, print counters, entered-by). Amounts
    /// are the bill totals; VAT-inclusive bills back out the taxable base.</summary>
    public async Task<MaterializedViewDto> GetMaterializedViewAsync(DateOnly fromDate, DateOnly toDate, CancellationToken ct = default)
    {
        var (fromUtc, toUtc) = ToUtcRange(fromDate, toDate);

        var fyLabels = (await _db.FiscalYears
                .Where(f => f.CompanyId == _currentUser.CompanyId)
                .Select(f => new { f.Id, f.Label })
                .ToListAsync(ct))
            .ToDictionary(f => f.Id, f => f.Label);

        var bills = await _db.Orders
            .Where(o => o.CompanyId == _currentUser.CompanyId && o.Status == OrderStatus.Paid
                && o.ClosedAtUtc >= fromUtc && o.ClosedAtUtc < toUtc)
            .ForActiveBranch(_currentUser.BranchId, o => o.BranchId)
            .OrderBy(o => o.ClosedAtUtc)
            .Select(o => new
            {
                o.Id,
                o.BillNo,
                o.OrderNumber,
                o.BillType,
                o.OrderDateBs,
                CustomerName = o.Customer != null ? o.Customer.Name : null,
                CustomerPan = o.Customer != null ? o.Customer.VatOrPanNumber : null,
                o.FiscalYearId,
                o.CashierUserId,
                o.InvoicePrintCount,
                o.SubTotalAmount,
                o.DiscountAmount,
                o.VatAmount,
                o.RoundOffAmount,
                o.GrandTotalAmount,
                ClosedAt = o.ClosedAtUtc!.Value,
                o.OpenedAtUtc,
                o.ReturnedAtUtc,
                o.CbmsSynced,
            })
            .ToListAsync(ct);

        var orderIds = bills.Select(b => b.Id).ToList();

        // A settled bill becomes inactive once it has been returned — the
        // Order.ReturnedAtUtc stamp and/or a SalesReturns row.
        var returnedIds = (await _db.SalesReturns
                .Where(r => orderIds.Contains(r.OrderId) && !r.IsDeleted)
                .Select(r => r.OrderId)
                .Distinct()
                .ToListAsync(ct))
            .ToHashSet();

        var modesByOrder = (await _db.OrderPayments
                .Where(p => orderIds.Contains(p.OrderId))
                .Select(p => new { p.OrderId, p.PaymentMode })
                .ToListAsync(ct))
            .GroupBy(p => p.OrderId)
            .ToDictionary(g => g.Key,
                g => string.Join(", ", g.Select(x => x.PaymentMode.ToString()).Distinct().OrderBy(x => x)));

        var userIds = bills.Select(b => b.CashierUserId).Distinct().ToList();
        var namesByUser = (await _db.Users
                .Where(u => u.CompanyId == _currentUser.CompanyId && userIds.Contains(u.Id))
                .Select(u => new { u.Id, u.FullName })
                .ToListAsync(ct))
            .ToDictionary(u => u.Id, u => u.FullName);

        var rows = bills.Select(o =>
        {
            var vatBill = string.Equals(o.BillType, "Vat", StringComparison.OrdinalIgnoreCase);
            var tax = vatBill ? o.VatAmount : 0m;
            // The stored SubTotal is VAT-inclusive on newer bills but exclusive
            // on older ones, so derive the register figures from the invariant
            // identity Total = Taxable + Tax + RoundOff instead.
            var taxable = Math.Max(o.GrandTotalAmount - tax - o.RoundOffAmount, 0m);
            var amount = taxable + tax;
            var by = namesByUser.GetValueOrDefault(o.CashierUserId, string.Empty);
            return new MaterializedViewRowDto(
                o.FiscalYearId is { } fy ? fyLabels.GetValueOrDefault(fy, string.Empty) : string.Empty,
                string.IsNullOrEmpty(o.BillNo) ? o.OrderNumber : o.BillNo,
                o.CustomerName ?? string.Empty,
                o.CustomerPan ?? string.Empty,
                o.OrderDateBs ?? string.Empty,
                Math.Round(amount, 2),
                Math.Round(o.DiscountAmount, 2),
                Math.Round(taxable, 2),
                Math.Round(tax, 2),
                Math.Round(o.GrandTotalAmount, 2),
                SyncWithIrd: o.CbmsSynced == true,
                IsBillPrinted: o.InvoicePrintCount > 0,
                IsBillActive: o.ReturnedAtUtc == null && !returnedIds.Contains(o.Id),
                PrintedTime: o.ClosedAt,
                PrintNo: o.InvoicePrintCount,
                EnteredBy: by,
                PrintedBy: by,
                Edate: o.OpenedAtUtc,
                Stamp: o.ClosedAt,
                IsRealtime: true,
                PaymentMethod: modesByOrder.GetValueOrDefault(o.Id, string.Empty),
                VatRefundAmount: 0m,
                TransactionId: o.Id.ToString());
        }).ToList();

        return new MaterializedViewDto(fromDate, toDate, rows.Count,
            Math.Round(rows.Sum(r => r.Amount), 2), Math.Round(rows.Sum(r => r.Discount), 2),
            Math.Round(rows.Sum(r => r.TaxableAmount), 2), Math.Round(rows.Sum(r => r.TaxAmount), 2),
            Math.Round(rows.Sum(r => r.TotalAmount), 2), rows);
    }

    public async Task<VatSalesReturnDto> GetVatSalesReturnAsync(DateOnly fromDate, DateOnly toDate, CancellationToken ct = default)
    {
        var returns = await _db.SalesReturns
            .Where(r => r.CompanyId == _currentUser.CompanyId
                && r.ReturnDate >= fromDate && r.ReturnDate <= toDate)
            .ForActiveBranch(_currentUser.BranchId, r => r.BranchId)
            .OrderBy(r => r.ReturnDate)
            .Select(r => new
            {
                ReturnId = r.Id,
                r.CreditNoteNumber,
                r.BillType,
                r.OriginalBillNo,
                CustomerName = r.Order.Customer != null ? r.Order.Customer.Name : null,
                CustomerPan = r.Order.Customer != null ? r.Order.Customer.VatOrPanNumber : null,
                r.ReturnDate,
                r.ReturnDateBs,
            })
            .ToListAsync(ct);

        var returnIds = returns.Select(r => r.ReturnId).ToList();
        var lines = await _db.SalesReturnLines
            .Where(l => returnIds.Contains(l.SalesReturnId))
            .Select(l => new
            {
                l.SalesReturnId,
                l.ProductName,
                l.Quantity,
                l.LineTotalAmount,
            })
            .ToListAsync(ct);

        var linesByBill = lines
            .GroupBy(l => l.SalesReturnId)
            .ToDictionary(g => g.Key, g => g.OrderBy(l => l.ProductName).ToList());

        var rows = new List<VatSalesReturnRowDto>();
        foreach (var r in returns)
        {
            if (!linesByBill.TryGetValue(r.ReturnId, out var billLines)) continue;
            var isVatBill = string.Equals(r.BillType, "Vat", StringComparison.OrdinalIgnoreCase);
            foreach (var l in billLines)
            {
                var total = Math.Round(l.LineTotalAmount, 2);
                var (taxable, vat, nonTaxable) = isVatBill
                    ? (Math.Round(total / 1.13m, 2), Math.Round(total - Math.Round(total / 1.13m, 2), 2), 0m)
                    : (0m, 0m, total);
                rows.Add(new VatSalesReturnRowDto(
                    r.ReturnDateBs is { } bs
                        ? NepaliDateConverter.ToCbmsDateFormat(bs) ?? string.Empty
                        : NepaliDateConverter.ToCbmsDateFormat(NepaliDateConverter.ToBsString(r.ReturnDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc))) ?? string.Empty,
                    r.CreditNoteNumber,
                    r.CustomerName ?? string.Empty,
                    r.CustomerPan ?? string.Empty,
                    l.ProductName,
                    l.Quantity,
                    total, nonTaxable, taxable, vat,
                    0m, string.Empty, string.Empty, string.Empty));
            }
        }

        return new VatSalesReturnDto(fromDate, toDate, rows.Count,
            Math.Round(rows.Sum(r => r.TotalValue), 2), Math.Round(rows.Sum(r => r.NonTaxableValue), 2),
            Math.Round(rows.Sum(r => r.TaxableValue), 2), Math.Round(rows.Sum(r => r.Vat), 2),
            Math.Round(rows.Sum(r => r.ExportValue), 2), rows);
    }

    public async Task<VatSalesRegisterDto> GetVatSalesRegisterAsync(DateOnly fromDate, DateOnly toDate, CancellationToken ct = default)
    {
        var (fromUtc, toUtc) = ToUtcRange(fromDate, toDate);
        var bills = await _db.Orders
            .Where(o => o.CompanyId == _currentUser.CompanyId && o.Status == OrderStatus.Paid
                && o.ClosedAtUtc >= fromUtc && o.ClosedAtUtc < toUtc && o.BillNo != null)
            .ForActiveBranch(_currentUser.BranchId, o => o.BranchId)
            .OrderBy(o => o.ClosedAtUtc)
            .Select(o => new
            {
                o.Id,
                InvoiceNo = o.BillNo ?? o.OrderNumber,
                o.BillType,
                o.OrderDateBs,
                o.ClosedAtUtc,
                CustomerName = o.Customer != null ? o.Customer.Name : null,
                CustomerPan = o.Customer != null ? o.Customer.VatOrPanNumber : null,
            })
            .ToListAsync(ct);

        var billIds = bills.Select(b => b.Id).ToList();
        var lines = await _db.OrderLines
            .Where(l => billIds.Contains(l.OrderId))
            .Select(l => new
            {
                l.OrderId,
                l.Product.Name,
                l.Quantity,
                Unit = l.Product.Unit.Name,
                l.LineTotalAmount,
            })
            .ToListAsync(ct);

        var linesByBill = lines
            .GroupBy(l => l.OrderId)
            .ToDictionary(g => g.Key, g => g.OrderBy(l => l.Name).ToList());

        var rows = new List<VatSalesRegisterRowDto>();
        foreach (var bill in bills)
        {
            if (!linesByBill.TryGetValue(bill.Id, out var billLines)) continue;
            var isVatBill = string.Equals(bill.BillType, "Vat", StringComparison.OrdinalIgnoreCase);
            foreach (var l in billLines)
            {
                var total = Math.Round(l.LineTotalAmount, 2);
                var (taxable, vat, nonTaxable) = isVatBill
                    ? (Math.Round(total / 1.13m, 2), Math.Round(total - Math.Round(total / 1.13m, 2), 2), 0m)
                    : (0m, 0m, total);
                rows.Add(new VatSalesRegisterRowDto(
                    bill.OrderDateBs is { } bs
                        ? NepaliDateConverter.ToCbmsDateFormat(bs) ?? string.Empty
                        : bill.ClosedAtUtc is { } closed
                            ? NepaliDateConverter.ToCbmsDateFormat(NepaliDateConverter.ToBsString(DateOnly.FromDateTime(closed).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc))) ?? string.Empty
                            : string.Empty,
                    bill.InvoiceNo,
                    bill.CustomerName ?? string.Empty,
                    bill.CustomerPan ?? string.Empty,
                    l.Name,
                    l.Quantity,
                    l.Unit,
                    total, nonTaxable, taxable, vat,
                    0m, string.Empty, string.Empty, string.Empty));
            }
        }

        return new VatSalesRegisterDto(fromDate, toDate, rows.Count,
            Math.Round(rows.Sum(r => r.TotalValue), 2), Math.Round(rows.Sum(r => r.NonTaxableValue), 2),
            Math.Round(rows.Sum(r => r.TaxableValue), 2), Math.Round(rows.Sum(r => r.Vat), 2),
            Math.Round(rows.Sum(r => r.ExportValue), 2), rows);
    }

    public async Task<SalesReturnReportDto> GetSalesReturnReportAsync(DateOnly fromDate, DateOnly toDate, CancellationToken ct = default)
    {
        var returns = await _db.SalesReturns
            .Where(r => r.CompanyId == _currentUser.CompanyId
                && r.ReturnDate >= fromDate && r.ReturnDate <= toDate)
            .ForActiveBranch(_currentUser.BranchId, r => r.BranchId)
            .OrderBy(r => r.ReturnDate)
            .Select(r => new
            {
                ReturnId = r.Id,
                r.CreditNoteNumber,
                r.OriginalBillNo,
                r.BillType,
                CustomerName = r.Order.Customer != null ? r.Order.Customer.Name : null,
                CustomerPan = r.Order.Customer != null ? r.Order.Customer.VatOrPanNumber : null,
                r.ReturnDate,
                r.ReturnDateBs,
                r.FiscalYearId,
                r.DiscountAmount,
                r.VatAmount,
                r.RoundOffAmount,
                r.GrandTotalAmount,
                r.Reason,
                r.ReturnedAtUtc,
            })
            .ToListAsync(ct);

        var returnIds = returns.Select(r => r.ReturnId).ToList();
        var linesByReturn = (await _db.SalesReturnLines
                .Where(l => returnIds.Contains(l.SalesReturnId))
                .Select(l => new
                {
                    l.SalesReturnId,
                    l.ProductId,
                    l.ProductName,
                    l.Quantity,
                    l.UnitPrice,
                    l.LineTotalAmount,
                })
                .ToListAsync(ct))
            .GroupBy(l => l.SalesReturnId)
            .ToDictionary(g => g.Key, g => g
                .OrderByDescending(l => l.LineTotalAmount)
                .Select(l => new SalesReturnReportLineDto(l.ProductId, l.ProductName,
                    l.Quantity, Math.Round(l.UnitPrice, 2), Math.Round(l.LineTotalAmount, 2)))
                .ToList());

        var fyLabels = (await _db.FiscalYears
                .Where(f => f.CompanyId == _currentUser.CompanyId)
                .Select(f => new { f.Id, f.Label })
                .ToListAsync(ct))
            .ToDictionary(f => f.Id, f => f.Label);

        var rows = returns.Select(r =>
        {
            var tax = Math.Round(r.VatAmount, 2);
            var taxable = Math.Max(0m, Math.Round(r.GrandTotalAmount - tax - r.RoundOffAmount, 2));
            return new SalesReturnReportRowDto(
                r.ReturnId,
                r.ReturnDate,
                r.FiscalYearId is { } fy ? fyLabels.GetValueOrDefault(fy, string.Empty) : string.Empty,
                r.CreditNoteNumber,
                r.OriginalBillNo,
                r.BillType,
                r.CustomerName ?? string.Empty,
                r.CustomerPan ?? string.Empty,
                r.ReturnDateBs ?? string.Empty,
                Math.Round(taxable + tax, 2),
                Math.Round(r.DiscountAmount, 2),
                taxable,
                tax,
                Math.Round(r.GrandTotalAmount, 2),
                r.Reason,
                r.ReturnedAtUtc,
                linesByReturn.GetValueOrDefault(r.ReturnId) ?? new List<SalesReturnReportLineDto>());
        }).ToList();

        return new SalesReturnReportDto(fromDate, toDate, rows.Count,
            Math.Round(rows.Sum(r => r.Amount), 2), Math.Round(rows.Sum(r => r.Discount), 2),
            Math.Round(rows.Sum(r => r.TaxableAmount), 2), Math.Round(rows.Sum(r => r.TaxAmount), 2),
            Math.Round(rows.Sum(r => r.TotalAmount), 2), rows);
    }

    public async Task<VatPurchaseReturnDto> GetVatPurchaseReturnAsync(DateOnly fromDate, DateOnly toDate, CancellationToken ct = default)
    {
        var returns = await _db.PurchaseReturns
            .Where(r => r.CompanyId == _currentUser.CompanyId && r.Status == DocumentStatus.Posted
                && r.ReturnDate >= fromDate && r.ReturnDate <= toDate)
            .ForActiveBranch(_currentUser.BranchId, r => r.BranchId)
            .OrderBy(r => r.ReturnDate)
            .Select(r => new
            {
                ReturnId = r.Id,
                r.ReturnNumber,
                SupplierName = r.Supplier.Name,
                SupplierPan = r.Supplier.VatOrPanNumber,
                r.BillType,
                r.ReturnDate,
                r.ReturnDateBs,
            })
            .ToListAsync(ct);

        var returnIds = returns.Select(r => r.ReturnId).ToList();
        var lines = await _db.PurchaseReturnLines
            .Where(l => returnIds.Contains(l.PurchaseReturnId))
            .Select(l => new
            {
                l.PurchaseReturnId,
                ItemName = l.Product != null ? l.Product.Name : (l.Description ?? "Expense"),
                l.Quantity,
                Unit = l.Product != null ? l.Product.Unit.Name : l.Unit.Name,
                l.VatPercent,
                l.LineAmount,
            })
            .ToListAsync(ct);

        var linesByReturn = lines
            .GroupBy(l => l.PurchaseReturnId)
            .ToDictionary(g => g.Key, g => g.OrderBy(l => l.ItemName).ToList());

        var rows = new List<VatPurchaseReturnRowDto>();
        foreach (var r in returns)
        {
            if (!linesByReturn.TryGetValue(r.ReturnId, out var returnLines)) continue;
            var isVatBill = string.Equals(r.BillType, "Vat", StringComparison.OrdinalIgnoreCase);
            foreach (var l in returnLines)
            {
                var vat = isVatBill ? Math.Round(l.LineAmount * l.VatPercent / 100m, 2) : 0m;
                var total = Math.Round(l.LineAmount, 2) + vat;
                var (taxable, nonTaxable) = isVatBill
                    ? (Math.Round(l.LineAmount, 2), 0m)
                    : (0m, Math.Round(l.LineAmount, 2));
                rows.Add(new VatPurchaseReturnRowDto(
                    r.ReturnDateBs is { } bs
                        ? NepaliDateConverter.ToCbmsDateFormat(bs) ?? string.Empty
                        : NepaliDateConverter.ToCbmsDateFormat(
                            NepaliDateConverter.ToBsString(r.ReturnDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc))) ?? string.Empty,
                    r.ReturnNumber,
                    r.SupplierName ?? string.Empty,
                    r.SupplierPan ?? string.Empty,
                    l.ItemName,
                    l.Quantity,
                    l.Unit,
                    total, nonTaxable, taxable, vat,
                    0m, string.Empty, string.Empty, string.Empty));
            }
        }

        return new VatPurchaseReturnDto(fromDate, toDate, rows.Count,
            Math.Round(rows.Sum(r => r.TotalValue), 2), Math.Round(rows.Sum(r => r.NonTaxableValue), 2),
            Math.Round(rows.Sum(r => r.TaxableValue), 2), Math.Round(rows.Sum(r => r.Vat), 2),
            0m, rows);
    }

    public async Task<SalesItemwiseDto> GetSalesItemwiseAsync(DateOnly fromDate, DateOnly toDate, CancellationToken ct = default)
    {
        var (fromUtc, toUtc) = ToUtcRange(fromDate, toDate);
        var sold = await _db.OrderLines
            .Where(l => l.Order.CompanyId == _currentUser.CompanyId && l.Order.Status == OrderStatus.Paid
                && l.Order.ClosedAtUtc >= fromUtc && l.Order.ClosedAtUtc < toUtc)
            // OrderLine has no BranchId of its own -- scope through the Order.
            .ForActiveBranch(_currentUser.BranchId, l => l.Order.BranchId)
            .OrderBy(l => l.Order.ClosedAtUtc)
            .Select(l => new
            {
                l.OrderId,
                OrderNumber = l.Order.OrderNumber,
                l.ProductId,
                ProductName = l.Product.Name,
                CategoryName = l.Product.Category != null ? l.Product.Category.Name : null,
                CustomerName = l.Order.Customer != null ? l.Order.Customer.Name : null,
                BillNo = l.Order.BillNo,
                OrderType = l.Order.OrderType.ToString(),
                ClosedAtUtc = l.Order.ClosedAtUtc!.Value,
                TerminalName = l.Order.TerminalName,
                l.Quantity,
                l.UnitPrice,
                Amount = l.LineTotalAmount,
            })
            .ToListAsync(ct);

        var lines = sold.Select(l => new SalesItemwiseLineDto(l.OrderId, l.OrderNumber, l.ProductId, l.ProductName,
            l.CategoryName, l.CustomerName, l.BillNo, l.OrderType, l.ClosedAtUtc, l.TerminalName,
            Math.Round(l.Quantity, 2), Math.Round(l.UnitPrice, 2), Math.Round(l.Amount, 2))).ToList();

        return new SalesItemwiseDto(fromDate, toDate,
            Math.Round(lines.Sum(r => r.Quantity), 2), Math.Round(lines.Sum(r => r.Amount), 2), lines);
    }

    public async Task<SalesProfitabilityDto> GetSalesProfitabilityAsync(DateOnly fromDate, DateOnly toDate, CancellationToken ct = default)
    {
        var (fromUtc, toUtc) = ToUtcRange(fromDate, toDate);
        var lines = await _db.OrderLines
            .Where(l => l.Order.CompanyId == _currentUser.CompanyId && l.Order.Status == OrderStatus.Paid
                && l.Order.ClosedAtUtc >= fromUtc && l.Order.ClosedAtUtc < toUtc)
            .ForActiveBranch(_currentUser.BranchId, l => l.Order.BranchId)
            .GroupBy(l => l.ProductId)
            .Select(g => new { ProductId = g.Key, Quantity = g.Sum(l => l.Quantity), Revenue = g.Sum(l => l.LineTotalAmount) })
            .ToListAsync(ct);

        var productIds = lines.Select(l => l.ProductId).ToList();
        var products = await _db.Products
            .Where(p => productIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, p => new { p.Name, p.PurchasePrice }, ct);

        var rows = lines
            .Select(l =>
            {
                var p = products.GetValueOrDefault(l.ProductId);
                var cogs = Math.Round(l.Quantity * (p?.PurchasePrice ?? 0), 2);
                var gross = Math.Round(l.Revenue - cogs, 2);
                var margin = l.Revenue != 0 ? Math.Round(gross / l.Revenue * 100, 2) : 0;
                return new SalesProfitabilityRowDto(l.ProductId, p?.Name ?? "Unknown",
                    Math.Round(l.Quantity, 2), Math.Round(l.Revenue, 2), cogs, gross, margin);
            })
            .OrderByDescending(r => r.GrossProfit)
            .ToList();

        return new SalesProfitabilityDto(fromDate, toDate,
            Math.Round(rows.Sum(r => r.Revenue), 2), Math.Round(rows.Sum(r => r.Cogs), 2),
            Math.Round(rows.Sum(r => r.GrossProfit), 2), rows);
    }

    public async Task<SalesRankingDto> GetSalesRankingAsync(DateOnly fromDate, DateOnly toDate, CancellationToken ct = default)
    {
        var (fromUtc, toUtc) = ToUtcRange(fromDate, toDate);
        var items = await _db.OrderLines
            .Where(l => l.Order.CompanyId == _currentUser.CompanyId && l.Order.Status == OrderStatus.Paid
                && l.Order.ClosedAtUtc >= fromUtc && l.Order.ClosedAtUtc < toUtc)
            .ForActiveBranch(_currentUser.BranchId, l => l.Order.BranchId)
            .GroupBy(l => l.ProductId)
            .Select(g => new { ProductId = g.Key, Quantity = g.Sum(l => l.Quantity), Amount = g.Sum(l => l.LineTotalAmount) })
            .ToListAsync(ct);

        var productIds = items.Select(i => i.ProductId).ToList();
        var names = await _db.Products
            .Where(p => productIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, p => p.Name, ct);

        var rows = items
            .Select(i => new SellerRankingRowDto(i.ProductId, names.GetValueOrDefault(i.ProductId) ?? "Unknown",
                Math.Round(i.Quantity, 2), Math.Round(i.Amount, 2)))
            .Where(r => r.Quantity > 0)
            .OrderByDescending(r => r.Quantity)
            .ThenByDescending(r => r.Amount)
            .ToList();

        return new SalesRankingDto(fromDate, toDate, rows);
    }

    public async Task<PurchaseSummaryDto> GetPurchaseSummaryAsync(DateOnly fromDate, DateOnly toDate, CancellationToken ct = default)
    {
        var invoices = await _db.PurchaseInvoices
            .Where(i => i.CompanyId == _currentUser.CompanyId && i.Status == DocumentStatus.Posted
                && i.InvoiceDate >= fromDate && i.InvoiceDate <= toDate)
            .ForActiveBranch(_currentUser.BranchId, i => i.BranchId)
            .ToListAsync(ct);
        var returns = await _db.PurchaseReturns
            .Where(r => r.CompanyId == _currentUser.CompanyId && r.Status == DocumentStatus.Posted
                && r.ReturnDate >= fromDate && r.ReturnDate <= toDate)
            .ForActiveBranch(_currentUser.BranchId, r => r.BranchId)
            .ToListAsync(ct);

        var invoiceTotal = invoices.Sum(i => i.GrandTotalAmount);
        var returnTotal = returns.Sum(r => r.GrandTotalAmount);
        return new PurchaseSummaryDto(fromDate, toDate, invoices.Count, invoiceTotal, returns.Count, returnTotal, invoiceTotal - returnTotal);
    }

    public async Task<PurchaseBookDto> GetPurchaseBookAsync(DateOnly fromDate, DateOnly toDate, CancellationToken ct = default)
    {
        var invoices = await _db.PurchaseInvoices
            .Where(i => i.CompanyId == _currentUser.CompanyId && i.Status == DocumentStatus.Posted
                && i.InvoiceDate >= fromDate && i.InvoiceDate <= toDate)
            .ForActiveBranch(_currentUser.BranchId, i => i.BranchId)
            .OrderBy(i => i.InvoiceDate)
            .Select(i => new
            {
                i.Id,
                i.InvoiceDate,
                i.InvoiceNumber,
                Supplier = i.Supplier.Name,
                i.BillType,
                LineCount = i.Lines.Count,
                i.SubTotalAmount,
                i.DiscountAmount,
                i.VatAmount,
                i.RoundOffAmount,
                i.GrandTotalAmount,
            })
            .ToListAsync(ct);

        var rows = invoices.Select(i => new PurchaseBookRowDto(i.Id, i.InvoiceDate, i.InvoiceNumber, i.Supplier,
            i.BillType, i.LineCount, i.SubTotalAmount, i.DiscountAmount, i.VatAmount, i.RoundOffAmount, i.GrandTotalAmount)).ToList();

        return new PurchaseBookDto(fromDate, toDate, rows.Count,
            Math.Round(rows.Sum(r => r.SubTotal), 2), Math.Round(rows.Sum(r => r.Discount), 2),
            Math.Round(rows.Sum(r => r.Vat), 2), Math.Round(rows.Sum(r => r.GrandTotal), 2), rows);
    }

    public async Task<PurchaseItemwiseDto> GetPurchaseItemwiseAsync(DateOnly fromDate, DateOnly toDate, CancellationToken ct = default)
    {
        var lines = await _db.PurchaseInvoiceLines
            .Where(l => l.PurchaseInvoice.CompanyId == _currentUser.CompanyId
                && l.PurchaseInvoice.Status == DocumentStatus.Posted
                && l.PurchaseInvoice.InvoiceDate >= fromDate && l.PurchaseInvoice.InvoiceDate <= toDate)
            .OrderBy(l => l.PurchaseInvoice.InvoiceDate)
            .Select(l => new
            {
                l.PurchaseInvoiceId,
                InvoiceNumber = l.PurchaseInvoice.InvoiceNumber,
                l.PurchaseInvoice.InvoiceDate,
                Supplier = l.PurchaseInvoice.Supplier.Name,
                l.ProductId,
                ItemName = l.Product != null ? l.Product.Name : (l.Description ?? "Expense"),
                Category = l.Product != null && l.Product.Category != null ? l.Product.Category.Name : null,
                l.Quantity,
                l.Rate,
                l.LineAmount,
            })
            .ToListAsync(ct);

        var rows = lines.Select(l => new PurchaseItemwiseLineDto(l.PurchaseInvoiceId, l.InvoiceNumber, l.InvoiceDate, l.Supplier,
            l.ProductId, l.ItemName, l.Category, Math.Round(l.Quantity, 2), Math.Round(l.Rate, 2), Math.Round(l.LineAmount, 2))).ToList();

        return new PurchaseItemwiseDto(fromDate, toDate,
            Math.Round(rows.Sum(r => r.Quantity), 2), Math.Round(rows.Sum(r => r.Amount), 2), rows);
    }

    public async Task<PurchaseReturnDto> GetPurchaseReturnAsync(DateOnly fromDate, DateOnly toDate, CancellationToken ct = default)
    {
        var returns = await _db.PurchaseReturns
            .Where(r => r.CompanyId == _currentUser.CompanyId && r.Status == DocumentStatus.Posted
                && r.ReturnDate >= fromDate && r.ReturnDate <= toDate)
            .ForActiveBranch(_currentUser.BranchId, r => r.BranchId)
            .OrderBy(r => r.ReturnDate)
            .Select(r => new
            {
                r.Id,
                r.ReturnDate,
                r.ReturnNumber,
                Supplier = r.Supplier.Name,
                Original = r.OriginalPurchaseInvoice != null ? r.OriginalPurchaseInvoice.InvoiceNumber : null,
                r.GrandTotalAmount,
            })
            .ToListAsync(ct);

        var returnIds = returns.Select(r => r.Id).ToList();
        var allLines = await _db.PurchaseReturnLines
            .Where(l => returnIds.Contains(l.PurchaseReturnId))
            .Select(l => new
            {
                l.PurchaseReturnId,
                l.ProductId,
                ItemName = l.Product != null ? l.Product.Name : (l.Description ?? "Expense"),
                l.Quantity,
                l.Rate,
                l.LineAmount,
            })
            .ToListAsync(ct);
        var byReturn = allLines.ToLookup(l => l.PurchaseReturnId);

        var rows = returns.Select(r => new PurchaseReturnRowDto(r.Id, r.ReturnDate, r.ReturnNumber,
            r.Supplier, r.Original, r.GrandTotalAmount,
            byReturn[r.Id].Select(l => new PurchaseReturnLineDto(l.ProductId, l.ItemName,
                Math.Round(l.Quantity, 2), Math.Round(l.Rate, 2), Math.Round(l.LineAmount, 2))).ToList())).ToList();

        return new PurchaseReturnDto(fromDate, toDate, rows.Count, Math.Round(rows.Sum(r => r.GrandTotal), 2), rows);
    }

    public async Task<VatPurchaseRegisterDto> GetVatPurchaseAsync(DateOnly fromDate, DateOnly toDate, CancellationToken ct = default)
    {
        var invoices = await _db.PurchaseInvoices
            .Where(i => i.CompanyId == _currentUser.CompanyId && i.Status == DocumentStatus.Posted
                && i.InvoiceDate >= fromDate && i.InvoiceDate <= toDate)
            .ForActiveBranch(_currentUser.BranchId, i => i.BranchId)
            .OrderBy(i => i.InvoiceDate)
            .Select(i => new
            {
                i.Id,
                i.InvoiceNumber,
                i.InvoiceDateBs,
                i.InvoiceDate,
                i.BillType,
                SupplierName = i.Supplier.Name,
                SupplierPan = i.Supplier.VatOrPanNumber,
            })
            .ToListAsync(ct);

        var invoiceIds = invoices.Select(i => i.Id).ToList();
        var lines = await _db.PurchaseInvoiceLines
            .Where(l => invoiceIds.Contains(l.PurchaseInvoiceId))
            .Select(l => new
            {
                l.PurchaseInvoiceId,
                ItemName = l.Product != null ? l.Product.Name : (l.Description ?? "Expense"),
                l.Quantity,
                Unit = l.Product != null ? l.Product.Unit.Name : l.Unit.Name,
                l.VatPercent,
                l.LineAmount,
            })
            .ToListAsync(ct);

        var linesByInvoice = lines
            .GroupBy(l => l.PurchaseInvoiceId)
            .ToDictionary(g => g.Key, g => g.OrderBy(l => l.ItemName).ToList());

        var rows = new List<VatPurchaseRegisterRowDto>();
        foreach (var inv in invoices)
        {
            if (!linesByInvoice.TryGetValue(inv.Id, out var invLines)) continue;
            var isVatBill = string.Equals(inv.BillType, "Vat", StringComparison.OrdinalIgnoreCase);
            foreach (var l in invLines)
            {
                var vat = isVatBill ? Math.Round(l.LineAmount * l.VatPercent / 100m, 2) : 0m;
                var total = Math.Round(l.LineAmount, 2) + vat;
                var (taxable, nonTaxable) = isVatBill
                    ? (Math.Round(l.LineAmount, 2), 0m)
                    : (0m, Math.Round(l.LineAmount, 2));
                rows.Add(new VatPurchaseRegisterRowDto(
                    inv.InvoiceDateBs is { } bs
                        ? NepaliDateConverter.ToCbmsDateFormat(bs) ?? string.Empty
                        : NepaliDateConverter.ToCbmsDateFormat(
                            NepaliDateConverter.ToBsString(inv.InvoiceDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc))) ?? string.Empty,
                    inv.InvoiceNumber,
                    inv.SupplierName ?? string.Empty,
                    inv.SupplierPan ?? string.Empty,
                    l.ItemName,
                    l.Quantity,
                    l.Unit,
                    total, nonTaxable, taxable, vat,
                    0m, string.Empty, string.Empty, string.Empty));
            }
        }

        return new VatPurchaseRegisterDto(fromDate, toDate, rows.Count,
            Math.Round(rows.Sum(r => r.TotalValue), 2), Math.Round(rows.Sum(r => r.NonTaxableValue), 2),
            Math.Round(rows.Sum(r => r.TaxableValue), 2), Math.Round(rows.Sum(r => r.Vat), 2),
            0m, rows);
    }

    public async Task<VatSummaryDto> GetVatSummaryAsync(DateOnly fromDate, DateOnly toDate, CancellationToken ct = default)
    {
        var (fromUtc, toUtc) = ToUtcRange(fromDate, toDate);
        var salesVat = await _db.Orders
            .Where(o => o.CompanyId == _currentUser.CompanyId && o.Status == OrderStatus.Paid
                && o.ClosedAtUtc >= fromUtc && o.ClosedAtUtc < toUtc)
            // Same branch scope as the purchase half below: this report must
            // not subtract branch-A purchases from company-wide sales.
            .ForActiveBranch(_currentUser.BranchId, o => o.BranchId)
            .SumAsync(o => (decimal?)o.VatAmount, ct) ?? 0m;

        var purchaseVatIn = await _db.PurchaseInvoices
            .Where(i => i.CompanyId == _currentUser.CompanyId && i.Status == DocumentStatus.Posted
                && i.InvoiceDate >= fromDate && i.InvoiceDate <= toDate)
            .ForActiveBranch(_currentUser.BranchId, i => i.BranchId)
            .SumAsync(i => (decimal?)i.VatAmount, ct) ?? 0m;
        var purchaseVatOut = await _db.PurchaseReturns
            .Where(r => r.CompanyId == _currentUser.CompanyId && r.Status == DocumentStatus.Posted
                && r.ReturnDate >= fromDate && r.ReturnDate <= toDate)
            .ForActiveBranch(_currentUser.BranchId, r => r.BranchId)
            .SumAsync(r => (decimal?)r.VatAmount, ct) ?? 0m;
        var purchaseVat = purchaseVatIn - purchaseVatOut;

        return new VatSummaryDto(fromDate, toDate, salesVat, purchaseVat, salesVat - purchaseVat);
    }

    public async Task<StockValuationDto> GetStockValuationAsync(Guid? warehouseId = null, CancellationToken ct = default)
    {
        var query = _db.StockLedgerEntries.Where(e => e.CompanyId == _currentUser.CompanyId);
        if (warehouseId is { } w) query = query.Where(e => e.WarehouseId == w);

        // Follows the branch switcher: with a branch active, "all warehouses"
        // means that branch's stock (mirrors StockReportService's scope), so
        // this total always agrees with Stock Summary's.
        if (warehouseId is null && _currentUser.BranchId is { } activeBranch)
        {
            var branchWarehouseIds = await _db.Warehouses
                .Where(x => x.BranchId == activeBranch)
                .Select(x => x.Id)
                .ToListAsync(ct);
            query = query.Where(e => branchWarehouseIds.Contains(e.WarehouseId));
        }

        var balances = await query
            .GroupBy(e => new { e.ProductId, e.WarehouseId })
            .Select(g => new { g.Key.ProductId, g.Key.WarehouseId, Balance = g.Sum(e => e.QuantityIn) - g.Sum(e => e.QuantityOut) })
            .Where(g => g.Balance != 0)
            .ToListAsync(ct);
        if (balances.Count == 0) return new StockValuationDto(0m, Array.Empty<StockValuationRowDto>());

        // ONE valuation source for every stock report: IStockValueService —
        // FIFO layer value per product/warehouse, falling back to the
        // product's PurchasePrice for stock that predates the perpetual
        // cutover. Stock Summary calls the same helper, so the two screens
        // can no longer disagree about what the same stock is worth (they
        // used to: qty × PurchasePrice here, FIFO there), which is what made
        // the stock reports look unreliable.
        var valued = new List<(Guid ProductId, decimal Balance, decimal Value)>();
        foreach (var b in balances)
        {
            var (value, _) = await _stockValue.ValuationForAsync(b.ProductId, b.WarehouseId, b.Balance, ct);
            valued.Add((b.ProductId, b.Balance, value));
        }

        var productIds = valued.Select(r => r.ProductId).Distinct().ToList();
        var products = await _db.Products.Where(p => productIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);
        var unitIds = products.Values.Select(p => p.UnitId).Distinct().ToList();
        var units = await _db.Units.Where(u => unitIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, ct);

        // Aggregate the warehouse rows per product; the rate is the product's
        // total value over its total balance, so it still multiplies out.
        var rows = valued
            .GroupBy(r => r.ProductId)
            .Select(g =>
            {
                var product = products[g.Key];
                var balance = g.Sum(x => x.Balance);
                var value = Math.Round(g.Sum(x => x.Value), 2);
                return new StockValuationRowDto(
                    g.Key, product.Name, units.GetValueOrDefault(product.UnitId)?.Name ?? "",
                    balance,
                    balance != 0 ? Math.Round(value / balance, 4) : product.PurchasePrice,
                    value);
            })
            .OrderByDescending(r => r.Value)
            .ToList();

        return new StockValuationDto(rows.Sum(r => r.Value), rows);
    }

    /// <summary>Builds the Tally-style hierarchical view of one statement
    /// section: the group first carrying its subtree roll-up, then its
    /// children indented one level deeper — branches that hold nothing are
    /// dropped entirely so the screen stays as tight as the flat list was.
    /// Roots are the section's top nodes (parentless, or whose parent sits in
    /// a different section), so an account hung off an unexpected group still
    /// appears instead of silently vanishing.</summary>
    private static List<ReportRowDto> BuildGroupedRows(
        IReadOnlyList<ChartOfAccount> accounts,
        IReadOnlyDictionary<Guid, decimal> amounts,
        AccountType type)
    {
        var section = accounts.Where(a => a.AccountType == type).ToList();

        // Every node gets a (possibly empty) child list up front, so the walk
        // below never has to guard for a miss.
        var children = section.ToDictionary(a => a.Id, _ => new List<ChartOfAccount>());
        foreach (var node in section)
            if (node.ParentAccountId is Guid parent && children.ContainsKey(parent))
                children[parent].Add(node);
        foreach (var list in children.Values)
            list.Sort((x, y) =>
            {
                var groupFirst = (x.IsGroup ? 0 : 1).CompareTo(y.IsGroup ? 0 : 1);
                return groupFirst != 0 ? groupFirst : string.Compare(x.Name, y.Name, StringComparison.CurrentCulture);
            });

        var roots = section
            .Where(a => a.ParentAccountId == null || !children.ContainsKey(a.ParentAccountId.Value))
            .OrderBy(a => a.IsGroup ? 0 : 1)
            .ThenBy(a => a.Name, StringComparer.CurrentCulture)
            .ToList();

        var totals = new Dictionary<Guid, decimal>();
        var active = new Dictionary<Guid, bool>();
        foreach (var root in roots) Compute(root);

        // Post-order: a group's displayed total must include everything under
        // it before the row itself is emitted. "Active" is deliberately NOT
        // the same as "non-zero total" — two ledgers of +100 and −100 net to
        // zero, and dropping that branch would hide two real balances from the
        // statement (they are still in the flat view and in the totals).
        decimal Compute(ChartOfAccount node)
        {
            var sum = amounts.GetValueOrDefault(node.Id);
            var has = sum != 0m;
            foreach (var kid in children[node.Id])
            {
                sum += Compute(kid);
                if (active[kid.Id]) has = true;
            }
            totals[node.Id] = sum;
            active[node.Id] = has;
            return sum;
        }

        var rows = new List<ReportRowDto>();
        foreach (var root in roots) Emit(root, 0);

        void Emit(ChartOfAccount node, int level)
        {
            if (!active[node.Id]) return; // nothing under here — drop it
            rows.Add(new ReportRowDto(node.Id, node.Name, node.AccountType.ToString(),
                level, node.IsGroup, Math.Round(totals[node.Id], 2)));
            foreach (var kid in children[node.Id]) Emit(kid, level + 1);
        }

        return rows;
    }

    /// <summary>Sum of every amount that ultimately sits under
    /// <paramref name="group"/>. Used for the Trading-section subtotals
    /// (Gross Profit), where one side may legitimately be zero — a branch
    /// that has vanished from the displayed tree must still count as zero
    /// here rather than make the subtotal disappear.</summary>
    private static decimal SubtreeTotal(
        ChartOfAccount? group, IReadOnlyList<ChartOfAccount> accounts, IReadOnlyDictionary<Guid, decimal> amounts)
    {
        if (group is null) return 0m;
        var ids = new HashSet<Guid> { group.Id };
        var changed = true;
        while (changed)
        {
            changed = false;
            foreach (var a in accounts)
                if (a.ParentAccountId is Guid parent && ids.Contains(parent) && ids.Add(a.Id)) changed = true;
        }
        return amounts.Where(kv => ids.Contains(kv.Key)).Sum(kv => kv.Value);
    }

    public async Task<TrialBalanceDto> GetTrialBalanceAsync(DateOnly asOfDate, CancellationToken ct = default)
    {
        var accounts = await _db.ChartOfAccounts
            .Where(a => a.CompanyId == _currentUser.CompanyId && !a.IsDeleted)
            .ToListAsync(ct);
        var balances = await GetCumulativeBalancesAsync(asOfDate, ct);

        var rows = new List<TrialBalanceRowDto>();
        foreach (var account in accounts)
        {
            var (debit, credit) = balances.TryGetValue(account.Id, out var b) ? b : (0m, 0m);
            var net = debit - credit;
            if (net == 0) continue;
            rows.Add(net > 0
                ? new TrialBalanceRowDto(account.Id, account.Name, account.AccountType.ToString(), net, 0m)
                : new TrialBalanceRowDto(account.Id, account.Name, account.AccountType.ToString(), 0m, -net));
        }

        rows = rows.OrderBy(r => r.AccountType).ThenBy(r => r.AccountName).ToList();

        // Hierarchical view for the screen: group → subtotal, its ledgers
        // indented beneath. Totals still come from the FLAT rows only — a
        // group row is the sum of its own children, so counting both would
        // double every figure (same reason Tally's report sums levels).
        var amounts = new Dictionary<Guid, decimal>();
        foreach (var account in accounts)
        {
            if (!balances.TryGetValue(account.Id, out var b)) continue;
            var net = b.Debit - b.Credit;
            if (net != 0m) amounts[account.Id] = net;
        }

        var grouped = new List<ReportRowDto>();
        foreach (var type in new[] { AccountType.Asset, AccountType.Equity, AccountType.Expense, AccountType.Income, AccountType.Liability })
            grouped.AddRange(BuildGroupedRows(accounts, amounts, type));

        var groupedRows = grouped
            .Select(g => new TrialBalanceRowDto(
                g.AccountId ?? Guid.Empty, g.Name, g.AccountType,
                g.Amount > 0 ? Math.Round(g.Amount, 2) : 0m,
                g.Amount < 0 ? Math.Round(-g.Amount, 2) : 0m,
                g.Level, g.IsGroup))
            .ToList();

        return new TrialBalanceDto(asOfDate, rows.Sum(r => r.Debit), rows.Sum(r => r.Credit), rows, groupedRows);
    }

    public async Task<ProfitLossDto> GetProfitLossAsync(DateOnly fromDate, DateOnly toDate, CancellationToken ct = default)
    {
        var accounts = await _db.ChartOfAccounts
            .Where(a => a.CompanyId == _currentUser.CompanyId && !a.IsDeleted)
            .ToListAsync(ct);

        // Period-based: only journal lines posted inside the window count —
        // opening balances and earlier months belong to the cumulative
        // Balance Sheet, not to "this month's" P&L.
        var journalTotals = await _db.JournalEntryLines
            .Where(l => l.JournalEntry.CompanyId == _currentUser.CompanyId
                && l.JournalEntry.Status == DocumentStatus.Posted
                && l.JournalEntry.EntryDate >= fromDate && l.JournalEntry.EntryDate <= toDate)
            .GroupBy(l => l.AccountId)
            .Select(g => new { AccountId = g.Key, Debit = g.Sum(l => l.DebitAmount), Credit = g.Sum(l => l.CreditAmount) })
            .ToDictionaryAsync(g => g.AccountId, ct);

        var incomeLines = new List<ProfitLossLineDto>();
        var expenseLines = new List<ProfitLossLineDto>();
        var totalIncome = 0m;
        var totalExpenses = 0m;

        foreach (var account in accounts)
        {
            var (debit, credit) = journalTotals.TryGetValue(account.Id, out var t) ? (t.Debit, t.Credit) : (0m, 0m);
            var net = debit - credit;
            if (net == 0) continue;

            if (account.AccountType == AccountType.Income)
            {
                var amount = Math.Round(-net, 2);
                incomeLines.Add(new ProfitLossLineDto(account.Id, account.Name, amount));
                totalIncome += amount;
            }
            else if (account.AccountType == AccountType.Expense)
            {
                var amount = Math.Round(net, 2);
                expenseLines.Add(new ProfitLossLineDto(account.Id, account.Name, amount));
                totalExpenses += amount;
            }
        }

        incomeLines = incomeLines.OrderByDescending(l => l.Amount).ToList();
        expenseLines = expenseLines.OrderByDescending(l => l.Amount).ToList();

        // Tally-style hierarchy for the screen: every group carries its own
        // roll-up with its ledgers indented underneath, empty branches gone.
        var incomeAmounts = incomeLines.ToDictionary(l => l.AccountId, l => l.Amount);
        var expenseAmounts = expenseLines.ToDictionary(l => l.AccountId, l => l.Amount);
        var incomeRows = BuildGroupedRows(accounts, incomeAmounts, AccountType.Income);
        var expenseRows = BuildGroupedRows(accounts, expenseAmounts, AccountType.Expense);

        // Gross Profit = the Trading block's own result: everything under
        // Direct Income minus everything under Direct Expenses (perpetual
        // inventory posts Cost of Goods Sold into the latter, so this is the
        // classic Trading-account figure). Taken from the subtree, NOT the
        // visible rows: a branch that happens to be empty on one side must
        // still count as zero instead of making the subtotal disappear.
        var directIncomeGroup = accounts.FirstOrDefault(a => a.IsGroup && a.Name == "Direct Income");
        var directExpenseGroup = accounts.FirstOrDefault(a => a.IsGroup && a.Name == "Direct Expenses");
        var directIncome = Math.Round(SubtreeTotal(directIncomeGroup, accounts, incomeAmounts), 2);
        var directExpenses = Math.Round(SubtreeTotal(directExpenseGroup, accounts, expenseAmounts), 2);
        var grossProfit = directIncomeGroup is null && directExpenseGroup is null
            ? (decimal?)null
            : Math.Round(directIncome - directExpenses, 2);

        return new ProfitLossDto(fromDate, toDate,
            Math.Round(totalIncome, 2), Math.Round(totalExpenses, 2), Math.Round(totalIncome - totalExpenses, 2),
            incomeLines, expenseLines, incomeRows, expenseRows,
            directIncome, directExpenses, grossProfit);
    }

    public async Task<BalanceSheetDto> GetBalanceSheetAsync(DateOnly asOfDate, CancellationToken ct = default)
    {
        var accounts = await _db.ChartOfAccounts
            .Where(a => a.CompanyId == _currentUser.CompanyId && !a.IsDeleted)
            .ToListAsync(ct);
        var balances = await GetCumulativeBalancesAsync(asOfDate, ct);

        var assetLines = new List<BalanceSheetLineDto>();
        var liabilityLines = new List<BalanceSheetLineDto>();
        var equityLines = new List<BalanceSheetLineDto>();
        var totalAssets = 0m;
        var totalLiabilities = 0m;
        var totalEquity = 0m;
        var netIncome = 0m;

        // Same signed convention as the flat lines, so the hierarchy and the
        // flat view can never disagree by a rupee.
        var assetAmounts = new Dictionary<Guid, decimal>();
        var liabilityAmounts = new Dictionary<Guid, decimal>();
        var equityAmounts = new Dictionary<Guid, decimal>();

        foreach (var account in accounts)
        {
            var (debit, credit) = balances.TryGetValue(account.Id, out var b) ? b : (0m, 0m);
            var net = debit - credit;
            if (net == 0) continue;

            switch (account.AccountType)
            {
                case AccountType.Asset:
                    assetAmounts[account.Id] = Math.Round(net, 2);
                    assetLines.Add(new BalanceSheetLineDto(account.Id, account.Name, Math.Round(net, 2)));
                    totalAssets += net;
                    break;
                case AccountType.Liability:
                    liabilityAmounts[account.Id] = Math.Round(-net, 2);
                    liabilityLines.Add(new BalanceSheetLineDto(account.Id, account.Name, Math.Round(-net, 2)));
                    totalLiabilities += -net;
                    break;
                case AccountType.Equity:
                    equityAmounts[account.Id] = Math.Round(-net, 2);
                    equityLines.Add(new BalanceSheetLineDto(account.Id, account.Name, Math.Round(-net, 2)));
                    totalEquity += -net;
                    break;
                case AccountType.Income:
                    // A credit profit / debit loss on the customer-facing
                    // ledger appears here as retained earnings.
                    netIncome += -net;
                    break;
                case AccountType.Expense:
                    netIncome += -net;
                    break;
            }
        }

        var retainedEarnings = Math.Round(netIncome, 2);
        return new BalanceSheetDto(asOfDate,
            Math.Round(totalAssets, 2), Math.Round(totalLiabilities, 2), Math.Round(totalEquity, 2),
            retainedEarnings, Math.Round(totalLiabilities + totalEquity + retainedEarnings, 2),
            assetLines.OrderBy(l => l.AccountName).ToList(),
            liabilityLines.OrderBy(l => l.AccountName).ToList(),
            equityLines.OrderBy(l => l.AccountName).ToList(),
            BuildGroupedRows(accounts, assetAmounts, AccountType.Asset),
            BuildGroupedRows(accounts, liabilityAmounts, AccountType.Liability),
            BuildGroupedRows(accounts, equityAmounts, AccountType.Equity));
    }

    /// <summary>Cumulative view used by Trial Balance and Balance Sheet:
    /// every posted journal line and opening balance dated up to asOfDate,
    /// netted per chart account as (Debit, Credit) pairs.</summary>
    private async Task<Dictionary<Guid, (decimal Debit, decimal Credit)>> GetCumulativeBalancesAsync(DateOnly asOfDate, CancellationToken ct)
    {
        var journalTotals = await _db.JournalEntryLines
            .Where(l => l.JournalEntry.CompanyId == _currentUser.CompanyId
                && l.JournalEntry.Status == DocumentStatus.Posted && l.JournalEntry.EntryDate <= asOfDate)
            .GroupBy(l => l.AccountId)
            .Select(g => new { AccountId = g.Key, Debit = g.Sum(l => l.DebitAmount), Credit = g.Sum(l => l.CreditAmount) })
            .ToListAsync(ct);

        var opening = await _db.OpeningBalances
            .Where(b => b.CompanyId == _currentUser.CompanyId && !b.IsDeleted && b.AccountId != null && b.AsOfDate <= asOfDate)
            .ToListAsync(ct);

        var balances = new Dictionary<Guid, (decimal Debit, decimal Credit)>();
        foreach (var t in journalTotals)
            balances[t.AccountId] = (t.Debit, t.Credit);
        foreach (var ob in opening)
        {
            var (debit, credit) = balances.TryGetValue(ob.AccountId!.Value, out var b) ? b : (0m, 0m);
            balances[ob.AccountId!.Value] = ob.BalanceType == BalanceType.Dr
                ? (debit + ob.Amount, credit)
                : (debit, credit + ob.Amount);
        }
        return balances;
    }

    public async Task<KotHistoryDto> GetKotHistoryAsync(DateOnly fromDate, DateOnly toDate, KotStation? station = null, string? table = null, Guid? cashierUserId = null, CancellationToken ct = default)
    {
        var (fromUtc, toUtc) = ToUtcRange(fromDate, toDate);
        var logs = await _db.KotPrintLogs
            .Include(l => l.Order).ThenInclude(o => o.Table)
            .Include(l => l.Order).ThenInclude(o => o.Lines).ThenInclude(l => l.Product)
            .Where(l => l.Order.CompanyId == _currentUser.CompanyId
                && l.PrintedAtUtc >= fromUtc && l.PrintedAtUtc < toUtc
                && (station == null || l.Station == station)
                && (table == null || (l.Order.Table != null && l.Order.Table.TableNumber == table))
                && (cashierUserId == null || l.Order.CashierUserId == cashierUserId))
            // KotPrintLog carries no BranchId of its own -- scope via Order.
            .ForActiveBranch(_currentUser.BranchId, l => l.Order.BranchId)
            .OrderByDescending(l => l.PrintedAtUtc)
            .ToListAsync(ct);

        var cashierIds = logs.Select(l => l.Order.CashierUserId).Distinct().ToList();
        var cashiers = await _db.Users
            .Where(u => cashierIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.FullName, ct);

        var rows = logs.Select(l =>
        {
            var lines = l.Order.Lines
                .Where(ol => ol.KotStation == l.Station)
                .Select(ol => new KotLineRowDto(ol.Id, ol.Product.Name, ol.Quantity, ol.Note, ol.KotStatus.ToString()))
                .OrderBy(ol => ol.ProductName)
                .ToList();
            return new KotHistoryRowDto(l.PrintedAtUtc, l.Order.OrderNumber, l.Order.Table?.TableNumber,
                l.Station.ToString(), l.IsReprint, l.Order.Status.ToString(),
                cashiers.GetValueOrDefault(l.Order.CashierUserId) ?? "Unknown", lines);
        }).ToList();

        return new KotHistoryDto(fromDate, toDate, rows.Count, rows);
    }

    public async Task<KotProductSearchDto> GetKotProductSearchAsync(DateOnly fromDate, DateOnly toDate, Guid productId, CancellationToken ct = default)
    {
        var (fromUtc, toUtc) = ToUtcRange(fromDate, toDate);
        var productName = await _db.Products
            .AsNoTracking()
            .Where(p => p.Id == productId && p.CompanyId == _currentUser.CompanyId)
            .Select(p => p.Name)
            .FirstOrDefaultAsync(ct);

        var logs = await _db.KotPrintLogs
            .Include(l => l.Order).ThenInclude(o => o.Table)
            .Include(l => l.Order).ThenInclude(o => o.Lines)
            .Where(l => l.Order.CompanyId == _currentUser.CompanyId
                && l.PrintedAtUtc >= fromUtc && l.PrintedAtUtc < toUtc
                && l.Order.Lines.Any(ol => ol.ProductId == productId && ol.KotStation == l.Station))
            .ForActiveBranch(_currentUser.BranchId, l => l.Order.BranchId)
            .OrderByDescending(l => l.PrintedAtUtc)
            .ToListAsync(ct);

        var cashierIds = logs.Select(l => l.Order.CashierUserId).Distinct().ToList();
        var cashiers = await _db.Users
            .Where(u => cashierIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.FullName, ct);

        var rows = logs.Select(l =>
        {
            var qty = l.Order.Lines
                .Where(ol => ol.ProductId == productId && ol.KotStation == l.Station)
                .Sum(ol => ol.Quantity);
            return new KotProductSearchRowDto(l.PrintedAtUtc, l.Order.OrderNumber, l.Order.Table?.TableNumber,
                l.Station.ToString(), qty, l.IsReprint, l.Order.Status.ToString(),
                cashiers.GetValueOrDefault(l.Order.CashierUserId) ?? "Unknown");
        }).ToList();

        return new KotProductSearchDto(fromDate, toDate, productName ?? "Product", rows.Count, rows);
    }

    public async Task<KotTimelineDto> GetKotTimelineAsync(DateOnly fromDate, DateOnly toDate, KotStation? station = null, string? table = null, Guid? cashierUserId = null, CancellationToken ct = default)
    {
        var (fromUtc, toUtc) = ToUtcRange(fromDate, toDate);

        var orders = await _db.Orders
            .Include(o => o.Table)
            .Include(o => o.Lines).ThenInclude(l => l.Product)
            .Include(o => o.Payments)
            .Where(o => o.CompanyId == _currentUser.CompanyId
                && o.OpenedAtUtc >= fromUtc && o.OpenedAtUtc < toUtc
                && (table == null || (o.Table != null && o.Table.TableNumber == table))
                && (cashierUserId == null || o.CashierUserId == cashierUserId))
            .ForActiveBranch(_currentUser.BranchId, o => o.BranchId)
            .OrderByDescending(o => o.OpenedAtUtc)
            .ToListAsync(ct);

        if (orders.Count == 0)
            return new KotTimelineDto(fromDate, toDate, 0, Array.Empty<KotTimelineRowDto>());

        var orderIds = orders.Select(o => o.Id).ToList();

        var prints = await _db.KotPrintLogs
            .Where(p => orderIds.Contains(p.OrderId) && (station == null || p.Station == station))
            .OrderBy(p => p.PrintedAtUtc)
            .ToListAsync(ct);

        var audits = await _db.AuditLogEntries
            .Where(a => a.CompanyId == _currentUser.CompanyId
                && a.EntityType == "Sales.Orders"
                && a.OccurredAtUtc >= fromUtc && a.OccurredAtUtc < toUtc)
            .OrderBy(a => a.OccurredAtUtc)
            .ToListAsync(ct);

        var orderByNumber = orders.ToDictionary(o => o.OrderNumber);

        var userIds = new HashSet<Guid>(
            orders.Where(o => o.CashierUserId != Guid.Empty).Select(o => o.CashierUserId));
        foreach (var p in prints) userIds.Add(p.PrintedByUserId);
        foreach (var p in orders.SelectMany(o => o.Payments)) userIds.Add(p.CashierUserId);
        foreach (var a in audits) userIds.Add(a.UserId);

        var users = await _db.Users
            .Where(u => userIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        string? Name(Guid id) => users.GetValueOrDefault(id);

        // Cross-order attribution: a merge/split is audited on one order only.
        // Parse the order numbers out of the audit text and tag the other side.
        var numberPattern = new Regex(@"\b\d{2,4}\-\d{1,5}\b");
        var cross = new List<(Guid OrderId, DateTime TimeUtc, string Kind, string Text, Guid Actor)>();
        foreach (var a in audits)
        {
            var nums = numberPattern.Matches(a.Description).Select(m => m.Value).ToList();
            if (a.Action == "Merged" && nums.Count >= 2 && orderByNumber.TryGetValue(nums[0], out var src))
                cross.Add((src.Id, a.OccurredAtUtc, "Merge", $"Order {nums[0]} merged into {nums[1]}", a.UserId));
            else if (a.Action == "Split" && nums.Count >= 2 && orderByNumber.TryGetValue(nums[1], out var dst))
                cross.Add((dst.Id, a.OccurredAtUtc, "Split", $"Order {nums[1]} split out of {nums[0]}", a.UserId));
        }

        var rows = new List<KotTimelineRowDto>();
        foreach (var order in orders)
        {
            var evts = new List<KotTimelineEventDto>();
            var orderUser = order.CashierUserId == Guid.Empty ? null : Name(order.CashierUserId);

            var guest = order.GuestCount is null ? "" : $" ({order.GuestCount} guests)";
            evts.Add(new KotTimelineEventDto(order.OpenedAtUtc, "Open",
                $"Order {order.OrderNumber} opened on {order.Table?.TableNumber ?? "Counter"}{guest}", orderUser));

            foreach (var line in order.Lines.OrderBy(l => l.CreatedAtUtc))
            {
                var stationText = line.KotStation is null ? "" : $" — {line.KotStation}";
                var removed = line.IsDeleted ? " — removed" : "";
                evts.Add(new KotTimelineEventDto(line.CreatedAtUtc, "Punch",
                    $"Punched {line.Quantity} × {line.Product.Name}{stationText}{removed}", orderUser));
            }

            foreach (var p in prints.Where(p => p.OrderId == order.Id))
                evts.Add(new KotTimelineEventDto(p.PrintedAtUtc, p.IsReprint ? "Reprint" : "Print",
                    $"KOT {(p.IsReprint ? "reprinted" : "printed")} — {p.Station}", Name(p.PrintedByUserId)));

            foreach (var a in audits.Where(a => a.EntityId == order.Id))
                if (a.Action is "Transferred" or "Split" or "Merged" or "Cancelled" or "Resumed" or "Closed")
                    evts.Add(new KotTimelineEventDto(a.OccurredAtUtc, a.Action, a.Description, Name(a.UserId)));

            foreach (var c in cross.Where(c => c.OrderId == order.Id))
                evts.Add(new KotTimelineEventDto(c.TimeUtc, c.Kind, c.Text, Name(c.Actor)));

            foreach (var p in order.Payments.OrderBy(p => p.PaidAtUtc))
            {
                var label = string.IsNullOrWhiteSpace(p.PaidByLabel) ? "" : $" ({p.PaidByLabel})";
                evts.Add(new KotTimelineEventDto(p.PaidAtUtc, "Payment",
                    $"Paid Rs {p.Amount:0.00} via {p.PaymentMode}{label}", Name(p.CashierUserId)));
            }

            if (order.Status == OrderStatus.OnHold && order.ClosedAtUtc is null)
                evts.Add(new KotTimelineEventDto(order.ModifiedAtUtc ?? order.OpenedAtUtc, "Hold",
                    "Order put on hold", orderUser));

            if (order.Status == OrderStatus.Cancelled && !string.IsNullOrWhiteSpace(order.CancelReason ?? order.Note))
                evts.Add(new KotTimelineEventDto(order.ClosedAtUtc ?? order.OpenedAtUtc, "Cancel",
                    $"Reason: {order.CancelReason ?? order.Note}", null));

            rows.Add(new KotTimelineRowDto(order.Id, order.OrderNumber, order.Table?.TableNumber,
                order.OrderType.ToString(), order.Status.ToString(), order.BillNo, order.TerminalName,
                order.OpenedAtUtc, order.ClosedAtUtc, order.GrandTotalAmount, orderUser,
                evts.OrderBy(e => e.TimeUtc).ToList()));
        }

        return new KotTimelineDto(fromDate, toDate, rows.Count, rows);
    }

    public async Task<AccountLedgerDto> GetAccountLedgerAsync(DateOnly fromDate, DateOnly toDate, Guid? accountId = null, CancellationToken ct = default)
    {
        var all = await _db.ChartOfAccounts
            .Where(a => a.CompanyId == _currentUser.CompanyId && !a.IsDeleted)
            .Select(a => new { a.Id, a.Name, a.ParentAccountId })
            .ToListAsync(ct);

        // "All accounts" is the default: every chart account gets its own
        // opening → closing section (flat, like the other financial reports).
        // Picking a specific account rolls its sub-accounts up into one section
        // so a group ledger (e.g. "Indirect Expenses") shows the postings made
        // to its children, each row attributed to the child it hit.
        List<Guid> queryIds;
        Guid? rootId = null;
        if (accountId is { } id)
        {
            var root = all.FirstOrDefault(a => a.Id == id);
            if (root == null)
                throw new AppException("Account not found.");
            rootId = root.Id;
            queryIds = new List<Guid> { root.Id };
            void Walk(Guid parent)
            {
                foreach (var child in all.Where(x => x.ParentAccountId == parent).OrderBy(x => x.Name))
                {
                    queryIds.Add(child.Id);
                    Walk(child.Id);
                }
            }
            Walk(root.Id);
        }
        else
        {
            queryIds = all.Select(a => a.Id).ToList();
            if (queryIds.Count == 0)
                return new AccountLedgerDto(fromDate, toDate, null, null, 0m, 0m, 0m, 0m, Array.Empty<AccountLedgerSectionDto>());
        }

        var lines = await _db.JournalEntryLines
            .Where(l => l.JournalEntry.CompanyId == _currentUser.CompanyId
                && l.JournalEntry.Status == DocumentStatus.Posted
                && l.JournalEntry.EntryDate <= toDate
                && queryIds.Contains(l.AccountId))
            .OrderBy(l => l.JournalEntry.EntryDate)
            // CreatedAtUtc, NOT JournalNumber: JE-999 → JE-1000 breaks the
            // STRING sort (a later voucher would list before an earlier one).
            .ThenBy(l => l.JournalEntry.CreatedAtUtc)
            .Select(l => new
            {
                l.AccountId,
                l.Id,
                Date = l.JournalEntry.EntryDate,
                Number = l.JournalEntry.SourceDocumentNumber ?? l.JournalEntry.JournalNumber,
                VoucherType = l.JournalEntry.VoucherType,
                l.DebitAmount,
                l.CreditAmount,
                l.LineNarration,
                l.SubLedgerAccountId,
                SubLedgerName = l.SubLedgerAccount != null ? l.SubLedgerAccount.Name : null,
            })
            .ToListAsync(ct);

        var nameById = all.ToDictionary(a => a.Id, a => a.Name);
        var sections = new List<AccountLedgerSectionDto>();

        if (rootId is { } rid)
        {
            // One section for the chosen account, fed by its whole subtree.
            var accountLines = lines.ToList();
            var opening = accountLines.Where(r => r.Date < fromDate).Sum(r => r.DebitAmount - r.CreditAmount);
            var period = accountLines.Where(r => r.Date >= fromDate).ToList();

            var balance = opening;
            var dtoRows = period.Select(r =>
            {
                balance += r.DebitAmount - r.CreditAmount;
                // Attribute a descendant posting to the account it landed on,
                // even when the line carries no explicit sub-ledger tag.
                var isDescendant = r.AccountId != rid;
                var subId = r.SubLedgerAccountId ?? (isDescendant ? r.AccountId : (Guid?)null);
                var subName = r.SubLedgerName ?? (isDescendant ? nameById.GetValueOrDefault(r.AccountId) : null);
                return new AccountLedgerRowDto(r.Id, r.Date, r.Number, r.LineNarration,
                    r.DebitAmount, r.CreditAmount, balance, subId, subName, r.VoucherType);
            }).ToList();

            sections.Add(new AccountLedgerSectionDto(rid, nameById[rid], Math.Round(opening, 2),
                Math.Round(period.Sum(r => r.DebitAmount), 2), Math.Round(period.Sum(r => r.CreditAmount), 2),
                Math.Round(balance, 2), dtoRows));
        }
        else
        {
            foreach (var account in all.OrderBy(a => a.Name))
            {
                var accountLines = lines.Where(l => l.AccountId == account.Id).ToList();
                var opening = accountLines.Where(r => r.Date < fromDate).Sum(r => r.DebitAmount - r.CreditAmount);
                var period = accountLines.Where(r => r.Date >= fromDate).ToList();

                var balance = opening;
                var dtoRows = period.Select(r =>
                {
                    balance += r.DebitAmount - r.CreditAmount;
                    return new AccountLedgerRowDto(r.Id, r.Date, r.Number, r.LineNarration,
                        r.DebitAmount, r.CreditAmount, balance, r.SubLedgerAccountId, r.SubLedgerName, r.VoucherType);
                }).ToList();

                sections.Add(new AccountLedgerSectionDto(account.Id, account.Name, Math.Round(opening, 2),
                    Math.Round(period.Sum(r => r.DebitAmount), 2), Math.Round(period.Sum(r => r.CreditAmount), 2),
                    Math.Round(balance, 2), dtoRows));
            }
        }

        return new AccountLedgerDto(fromDate, toDate, accountId, rootId is null ? null : nameById[rootId.Value],
            Math.Round(sections.Sum(s => s.OpeningBalance), 2), Math.Round(sections.Sum(s => s.TotalDebit), 2),
            Math.Round(sections.Sum(s => s.TotalCredit), 2), Math.Round(sections.Sum(s => s.ClosingBalance), 2),
            sections);
    }

    public async Task<PartyLedgerDto> GetPartyLedgerAsync(DateOnly fromDate, DateOnly toDate, Guid? partyId = null, CancellationToken ct = default)
    {
        // "All parties" is the default: without a partyId the report walks
        // every party and returns one opening → closing ledger section each.
        if (partyId is { } id)
        {
            var party = await _db.Parties
                .FirstOrDefaultAsync(p => p.Id == id && p.CompanyId == _currentUser.CompanyId && !p.IsDeleted, ct);
            if (party == null)
                throw new AppException("Party not found.");
        }

        var parties = await _db.Parties
            .Where(p => p.CompanyId == _currentUser.CompanyId && !p.IsDeleted
                && (partyId == null || p.Id == partyId))
            .OrderBy(p => p.Name)
            .ToListAsync(ct);

        var sections = new List<PartyLedgerSectionDto>();
        foreach (var party in parties)
        {
            // Opening must be the previous day's closing balance: the master
            // opening amount plus every movement dated before the report's
            // from date (invoices, returns, payments). Only rows inside the
            // period build the visible table.
            var masterOpening = party.OpeningBalanceType == BalanceType.Dr ? party.OpeningBalanceAmount : -party.OpeningBalanceAmount;
            var prior = await GetPartyLinesAsync(party.Id, DateOnly.MinValue, fromDate.AddDays(-1), ct);
            var opening = masterOpening + prior.Sum(l => l.Debit - l.Credit);

            var lines = await GetPartyLinesAsync(party.Id, fromDate, toDate, ct);

            // "All parties" mode only lists parties that actually moved inside
            // the selected range: a party with zero in-period lines has no
            // ledger to render, so hiding it is the point of the report.
            // A picked single party always keeps its section (drill-down must
            // still show even an empty ledger).
            if (partyId == null && lines.Count == 0)
                continue;

            var balance = opening;
            var dtoRows = lines.Select(l =>
            {
                balance += l.Debit - l.Credit;
                return new PartyLedgerLineDto(l.SourceId, l.Date, l.Reference, l.Narration, l.Debit, l.Credit, balance);
            }).ToList();

            sections.Add(new PartyLedgerSectionDto(party.Id, party.Name, party.PartyType.ToString(),
                Math.Round(opening, 2), Math.Round(balance, 2), dtoRows));
        }

        return new PartyLedgerDto(fromDate, toDate, partyId, partyId is { } pid ? parties.Single(p => p.Id == pid).Name : null,
            partyId is { } pid2 ? parties.Single(p => p.Id == pid2).PartyType.ToString() : null,
            Math.Round(sections.Sum(s => s.OpeningBalance), 2), Math.Round(sections.Sum(s => s.ClosingBalance), 2),
            sections);
    }

    public async Task<DebtorsCreditorsDto> GetDebtorsCreditorsAsync(DateOnly asOfDate, CancellationToken ct = default)
    {
        var parties = await _db.Parties
            .Where(p => p.CompanyId == _currentUser.CompanyId && !p.IsDeleted)
            .ToListAsync(ct);

        var rows = new List<DebtorsCreditorsRowDto>();
        foreach (var party in parties)
        {
            var lines = await GetPartyLinesAsync(party.Id, DateOnly.MinValue, asOfDate, ct);
            var opening = party.OpeningBalanceType == BalanceType.Dr ? party.OpeningBalanceAmount : -party.OpeningBalanceAmount;
            var net = opening + lines.Sum(l => l.Debit - l.Credit);
            if (Math.Round(net, 2) == 0m) continue;

            // Age = how many days ago the outstanding first accumulated, taken
            // from the earliest line that still stands on the unpaid side.
            int? ageDays = null;
            if (net > 0)
            {
                var drLines = lines.Where(l => l.Debit > 0).Select(l => l.Date).DefaultIfEmpty();
                if (drLines.Any()) ageDays = asOfDate.DayNumber - drLines.Min().DayNumber;
            }
            else
            {
                var crLines = lines.Where(l => l.Credit > 0).Select(l => l.Date).DefaultIfEmpty();
                if (crLines.Any()) ageDays = asOfDate.DayNumber - crLines.Min().DayNumber;
            }
            if (ageDays < 0) ageDays = 0;

            rows.Add(net > 0
                ? new DebtorsCreditorsRowDto(party.Id, party.Name, party.PartyType.ToString(), Math.Round(net, 2), 0m, ageDays)
                : new DebtorsCreditorsRowDto(party.Id, party.Name, party.PartyType.ToString(), 0m, Math.Round(-net, 2), ageDays));
        }

        rows = rows
            .OrderByDescending(r => r.Receivable + r.Payable)
            .ThenBy(r => r.PartyName)
            .ToList();

        return new DebtorsCreditorsDto(asOfDate,
            Math.Round(rows.Sum(r => r.Receivable), 2), Math.Round(rows.Sum(r => r.Payable), 2), rows);
    }

    /// <summary>Current net (Debit − Credit) of a single chart account, as of
    /// today, so voucher forms can show the live position while posting.</summary>
    public async Task<CurrentBalanceDto?> GetAccountCurrentBalanceAsync(Guid accountId, CancellationToken ct = default)
    {
        var account = await _db.ChartOfAccounts
            .Where(a => a.Id == accountId && a.CompanyId == _currentUser.CompanyId && !a.IsDeleted)
            .Select(a => new { a.Id, a.Name })
            .FirstOrDefaultAsync(ct);
        if (account is null) return null;

        var asOfDate = DateOnly.FromDateTime(DateTime.Now);
        var balances = await GetCumulativeBalancesAsync(asOfDate, ct);
        balances.TryGetValue(accountId, out var b);
        var net = Math.Round(b.Debit - b.Credit, 2);
        return new CurrentBalanceDto(account.Id, account.Name, net > 0m ? "Dr" : "Cr", Math.Abs(net), asOfDate);
    }

    /// <summary>Current party position from the sub-ledger (opening balance plus
    /// every dated transaction), using the same Debit = receivable / Credit =
    /// payable convention as the party ledger and Debtors &amp; Creditors.</summary>
    public async Task<CurrentBalanceDto?> GetPartyCurrentBalanceAsync(Guid partyId, CancellationToken ct = default)
    {
        var party = await _db.Parties
            .Where(p => p.Id == partyId && p.CompanyId == _currentUser.CompanyId && !p.IsDeleted)
            .Select(p => new { p.Id, p.Name, p.OpeningBalanceAmount, p.OpeningBalanceType })
            .FirstOrDefaultAsync(ct);
        if (party is null) return null;

        var asOfDate = DateOnly.FromDateTime(DateTime.Now);
        var lines = await GetPartyLinesAsync(partyId, DateOnly.MinValue, asOfDate, ct);
        var opening = party.OpeningBalanceType == BalanceType.Dr ? party.OpeningBalanceAmount : -party.OpeningBalanceAmount;
        var net = Math.Round(opening + lines.Sum(l => l.Debit - l.Credit), 2);
        return new CurrentBalanceDto(party.Id, party.Name, net > 0m ? "Dr" : "Cr", Math.Abs(net), asOfDate);
    }

    public async Task<BalanceConfirmationDto> GetBalanceConfirmationAsync(
        DateOnly asOfDate, bool customers, bool suppliers, string balanceFilter, Guid[]? partyIds = null, CancellationToken ct = default)
    {
        var filter = (balanceFilter ?? "nonzero").Trim().ToLowerInvariant();
        var explicitIds = partyIds is { Length: > 0 };
        var noRoleTicks = !customers && !suppliers;

        var parties = await _db.Parties
            .Where(p => p.CompanyId == _currentUser.CompanyId && !p.IsDeleted
                && (!explicitIds || partyIds!.Contains(p.Id)))
            .ToListAsync(ct);

        var rows = new List<BalanceConfirmationRowDto>();
        foreach (var party in parties)
        {
            // Explicitly chosen parties ignore the Customer/Supplier ticks;
            // otherwise (or with no ticks at all) use the resolved role scope.
            if (!explicitIds && !noRoleTicks)
            {
                var isCustomer = party.PartyType is PartyType.Customer or PartyType.Both;
                var isSupplier = party.PartyType is PartyType.Supplier or PartyType.Both;
                if (!((customers && isCustomer) || (suppliers && isSupplier))) continue;
            }

            // Same convention as Debtors & Creditors: Debit accumulates a
            // receivable, Credit accumulates a payable.
            var lines = await GetPartyLinesAsync(party.Id, DateOnly.MinValue, asOfDate, ct);
            var opening = party.OpeningBalanceType == BalanceType.Dr ? party.OpeningBalanceAmount : -party.OpeningBalanceAmount;
            var net = opening + lines.Sum(l => l.Debit - l.Credit);
            var rounded = Math.Round(net, 2);

            switch (filter)
            {
                case "all": break;
                case "receivable": if (rounded <= 0m) continue; break;
                case "payable": if (rounded >= 0m) continue; break;
                default: if (rounded == 0m) continue; break;
            }

            int? ageDays = null;
            if (rounded > 0)
            {
                var drLines = lines.Where(l => l.Debit > 0).Select(l => l.Date).DefaultIfEmpty();
                if (drLines.Any()) ageDays = asOfDate.DayNumber - drLines.Min().DayNumber;
            }
            else if (rounded < 0)
            {
                var crLines = lines.Where(l => l.Credit > 0).Select(l => l.Date).DefaultIfEmpty();
                if (crLines.Any()) ageDays = asOfDate.DayNumber - crLines.Min().DayNumber;
            }
            if (ageDays < 0) ageDays = 0;

            rows.Add(new BalanceConfirmationRowDto(party.Id, party.Name, party.PartyType.ToString(),
                party.Phone, party.Address, party.VatOrPanNumber,
                rounded > 0 ? rounded : 0m, rounded < 0 ? -rounded : 0m, rounded, ageDays));
        }

        rows = rows
            .OrderByDescending(r => r.Receivable + r.Payable)
            .ThenBy(r => r.PartyName)
            .ToList();

        return new BalanceConfirmationDto(asOfDate, rows.Count,
            Math.Round(rows.Sum(r => r.Receivable), 2), Math.Round(rows.Sum(r => r.Payable), 2), rows);
    }

    public async Task<BalanceConfirmationDetailDto> GetBalanceConfirmationDetailAsync(
        Guid partyId, DateOnly asOfDate, CancellationToken ct = default)
    {
        var party = await _db.Parties
            .FirstOrDefaultAsync(p => p.Id == partyId && p.CompanyId == _currentUser.CompanyId && !p.IsDeleted, ct);
        if (party == null)
            throw new AppException("Party not found.");

        // Statement from business start through the as-of date with a running
        // balance; the closing figure is what gets confirmed.
        var lines = await GetPartyLinesAsync(party.Id, DateOnly.MinValue, asOfDate, ct);
        var masterOpening = party.OpeningBalanceType == BalanceType.Dr ? party.OpeningBalanceAmount : -party.OpeningBalanceAmount;

        var balance = masterOpening;
        var dtoLines = lines.Select(l =>
        {
            balance += l.Debit - l.Credit;
            return new BalanceConfirmationLineDto(l.SourceId, l.Date, l.Reference, l.Narration, l.Debit, l.Credit, balance);
        }).ToList();

        return new BalanceConfirmationDetailDto(party.Id, party.Name, party.PartyType.ToString(),
            party.Phone, party.Address, party.VatOrPanNumber, asOfDate,
            Math.Round(masterOpening, 2), Math.Round(balance, 2), dtoLines);
    }

    /// <summary>
    /// Every dated transaction that moves money against a party, from oldest
    /// business book to newest — opening-balance documents, posted purchase
    /// invoices and returns, and party payments. One consistent convention
    /// throughout: Debit means "money the party owes us" (receivable) and
    /// Credit means "money we owe the party" (payable), so a positive running
    /// balance is a debtor and a negative one a creditor.
    /// </summary>
    private async Task<IReadOnlyList<(Guid SourceId, DateOnly Date, DateTime Seq, string Reference, string? Narration, decimal Debit, decimal Credit)>>
        GetPartyLinesAsync(Guid partyId, DateOnly fromDate, DateOnly toDate, CancellationToken ct)
    {
        var lines = new List<(Guid SourceId, DateOnly Date, DateTime Seq, string Reference, string? Narration, decimal Debit, decimal Credit)>();

        var openingDocs = await _db.OpeningBalances
            .Where(b => b.CompanyId == _currentUser.CompanyId && !b.IsDeleted && b.PartyId == partyId
                && b.AsOfDate >= fromDate && b.AsOfDate <= toDate)
            .ToListAsync(ct);
        foreach (var b in openingDocs)
            lines.Add(b.BalanceType == BalanceType.Dr
                ? (b.Id, b.AsOfDate, b.CreatedAtUtc, "Opening Balance", "Opening balance (Dr)", b.Amount, 0m)
                : (b.Id, b.AsOfDate, b.CreatedAtUtc, "Opening Balance", "Opening balance (Cr)", 0m, b.Amount));

        var invoices = await _db.PurchaseInvoices
            .Where(i => i.CompanyId == _currentUser.CompanyId && !i.IsDeleted && i.Status == DocumentStatus.Posted
                && i.SupplierId == partyId && i.InvoiceDate >= fromDate && i.InvoiceDate <= toDate)
            .ForActiveBranch(_currentUser.BranchId, i => i.BranchId)
            .OrderBy(i => i.InvoiceDate).ThenBy(i => i.CreatedAtUtc)
            .Select(i => new { i.Id, i.InvoiceDate, i.CreatedAtUtc, i.InvoiceNumber, i.GrandTotalAmount, i.Narration })
            .ToListAsync(ct);
        foreach (var i in invoices)
            lines.Add((i.Id, i.InvoiceDate, i.CreatedAtUtc, i.InvoiceNumber, i.Narration, 0m, i.GrandTotalAmount));

        var returns = await _db.PurchaseReturns
            .Where(r => r.CompanyId == _currentUser.CompanyId && !r.IsDeleted && r.Status == DocumentStatus.Posted
                && r.SupplierId == partyId && r.ReturnDate >= fromDate && r.ReturnDate <= toDate)
            .ForActiveBranch(_currentUser.BranchId, r => r.BranchId)
            .OrderBy(r => r.ReturnDate).ThenBy(r => r.CreatedAtUtc)
            .Select(r => new { r.Id, r.ReturnDate, r.CreatedAtUtc, r.ReturnNumber, r.GrandTotalAmount, r.Narration })
            .ToListAsync(ct);
        foreach (var r in returns)
            lines.Add((r.Id, r.ReturnDate, r.CreatedAtUtc, r.ReturnNumber, r.Narration, r.GrandTotalAmount, 0m));

        var partyPayments = await _db.PartyPayments
            .Where(p => p.CompanyId == _currentUser.CompanyId && !p.IsDeleted && p.PartyId == partyId
                && p.PaymentDate >= fromDate && p.PaymentDate <= toDate)
            .ForActiveBranch(_currentUser.BranchId, p => p.BranchId)
            .OrderBy(p => p.PaymentDate).ThenBy(p => p.CreatedAtUtc)
            .Select(p => new { p.Id, p.PaymentDate, p.CreatedAtUtc, p.Direction, p.Amount, p.Narration, p.PaymentMode })
            .ToListAsync(ct);
        foreach (var p in partyPayments)
        {
            var label = p.Narration ?? $"{p.PaymentMode} payment";
            if (p.Direction == PartyPaymentDirection.Paid)
                lines.Add((p.Id, p.PaymentDate, p.CreatedAtUtc, $"{p.PaymentMode} payment", label, p.Amount, 0m));
            else
                lines.Add((p.Id, p.PaymentDate, p.CreatedAtUtc, $"{p.PaymentMode} receipt", label, 0m, p.Amount));
        }

        // POS bills closed as credit against this customer are receivables —
        // the same Sundry Debtors posting the sales journal makes. Only the
        // credit portion of a bill counts (cash/card tenders on a mixed bill
        // were collected at the register and never hit the party ledger); a
        // later Received party payment nets these back off.
        var creditOrders = await _db.Orders
            .Include(o => o.Payments)
            .Where(o => o.CompanyId == _currentUser.CompanyId && !o.IsDeleted && o.Status == OrderStatus.Paid
                && o.CustomerId == partyId
                && o.Payments.Any(p => p.PaymentMode == PaymentMode.Credit))
            .ForActiveBranch(_currentUser.BranchId, o => o.BranchId)
            .OrderBy(o => o.ClosedAtUtc).ThenBy(o => o.CreatedAtUtc)
            .ToListAsync(ct);
        foreach (var o in creditOrders)
        {
            if (o.ClosedAtUtc is not { } closedAt) continue;
            var date = DateOnly.FromDateTime(closedAt);
            if (date < fromDate || date > toDate) continue;
            var credit = o.Payments.Where(p => p.PaymentMode == PaymentMode.Credit).Sum(p => p.Amount);
            if (credit <= 0m) continue;
            lines.Add((o.Id, date, o.CreatedAtUtc, o.OrderNumber, "Credit sale", credit, 0m));
        }

        return lines.OrderBy(l => l.Date).ThenBy(l => l.Seq).ThenBy(l => l.Reference).ToList();
    }

    public async Task<RecipeSourcingDto> GetRecipeSourcingAsync(CancellationToken ct = default)
    {
        var recipes = await _db.Products
            .Where(p => p.CompanyId == _currentUser.CompanyId && !p.IsDeleted && p.ProductType == ProductType.Service && p.IsRecipe)
            .OrderBy(p => p.Name)
            .ToListAsync(ct);
        if (recipes.Count == 0) return new RecipeSourcingDto(0, Array.Empty<RecipeSourcingRowDto>());

        var recipeIds = recipes.Select(r => r.Id).ToList();
        var boms = await _db.ProductBoms
            .Include(b => b.ComponentProduct).ThenInclude(p => p.Unit)
            .Where(b => recipeIds.Contains(b.FinishedProductId) && !b.ComponentProduct.IsDeleted)
            .ToListAsync(ct);

        var componentIds = boms.Select(b => b.ComponentProductId).Distinct().ToList();
        var onHandById = (await _db.StockLedgerEntries
            .Where(e => componentIds.Contains(e.ProductId) && e.CompanyId == _currentUser.CompanyId)
            .GroupBy(e => e.ProductId)
            .Select(g => new { ProductId = g.Key, Balance = g.Sum(e => e.QuantityIn) - g.Sum(e => e.QuantityOut) })
            .ToListAsync(ct))
            .ToDictionary(x => x.ProductId, x => x.Balance);

        var rows = new List<RecipeSourcingRowDto>();
        foreach (var recipe in recipes)
        {
            var ingredients = boms
                .Where(b => b.FinishedProductId == recipe.Id)
                .Select(b =>
                {
                    var component = b.ComponentProduct;
                    var lineCost = Math.Round(b.Quantity * component.PurchasePrice, 2);
                    return new RecipeSourcingLineDto(component.Id, component.Name, b.Quantity,
                        component.Unit.Name, component.PurchasePrice, lineCost,
                        onHandById.GetValueOrDefault(component.Id));
                })
                .OrderBy(i => i.IngredientName)
                .ToList();
            rows.Add(new RecipeSourcingRowDto(recipe.Id, recipe.Name,
                Math.Round(ingredients.Sum(i => i.LineCost), 2), ingredients));
        }

        return new RecipeSourcingDto(rows.Count, rows);
    }

    public async Task<CancelledKotDto> GetCancelledKotAsync(DateOnly fromDate, DateOnly toDate, string? table = null, Guid? cashierUserId = null, CancellationToken ct = default)
    {
        var (fromUtc, toUtc) = ToUtcRange(fromDate, toDate);
        var orders = await _db.Orders
            .Where(o => o.CompanyId == _currentUser.CompanyId && o.Status == OrderStatus.Cancelled
                && o.CreatedAtUtc >= fromUtc && o.CreatedAtUtc < toUtc
                && (table == null || (o.Table != null && o.Table.TableNumber == table))
                && (cashierUserId == null || o.CashierUserId == cashierUserId))
            .ForActiveBranch(_currentUser.BranchId, o => o.BranchId)
            .OrderByDescending(o => o.CreatedAtUtc)
            .Select(o => new
            {
                o.Id,
                o.OrderNumber,
                o.CreatedAtUtc,
                o.CashierUserId,
                Type = o.OrderType.ToString(),
                Table = o.Table != null ? o.Table.TableNumber : null,
                o.GrandTotalAmount,
                o.Note,
                o.CancelReason,
            })
            .ToListAsync(ct);

        var cashierIds = orders.Select(o => o.CashierUserId).Distinct().ToList();
        var cashiers = await _db.Users
            .Where(u => cashierIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.FullName, ct);

        var rows = orders.Select(o => new CancelledKotRowDto(o.Id, o.OrderNumber, o.CreatedAtUtc,
            o.Type, o.Table, o.GrandTotalAmount, o.CancelReason ?? o.Note,
            cashiers.GetValueOrDefault(o.CashierUserId) ?? "Unknown")).ToList();

        return new CancelledKotDto(fromDate, toDate, rows.Count, Math.Round(rows.Sum(r => r.GrandTotal), 2), rows);
    }

    /// <summary>The Day Book (Tally's classic register): one row per VOUCHER
    /// in the period, newest first — every voucher type, its source document
    /// and the ledgers it touched. The Journal Register is line-level; this is
    /// the bookkeeper's read of a day.</summary>
    public async Task<DayBookDto> GetDayBookAsync(DateOnly fromDate, DateOnly toDate, string? voucherType = null, CancellationToken ct = default)
    {
        var query = _db.JournalEntries
            .Where(e => e.CompanyId == _currentUser.CompanyId
                && e.Status == DocumentStatus.Posted
                && e.EntryDate >= fromDate && e.EntryDate <= toDate)
            .ForActiveBranch(_currentUser.BranchId);
        if (!string.IsNullOrWhiteSpace(voucherType))
            query = query.Where(e => e.VoucherType == voucherType);

        var entries = await query
            .Include(e => e.Lines).ThenInclude(l => l.Account)
            .OrderByDescending(e => e.EntryDate)
            // CreatedAtUtc, NOT JournalNumber — the four-digit string-sort
            // trap, see ContraVoucherService.ListAsync.
            .ThenByDescending(e => e.CreatedAtUtc)
            .ToListAsync(ct);

        var rows = entries.Select(e =>
        {
            var debit = e.Lines.Sum(l => l.DebitAmount);
            var credit = e.Lines.Sum(l => l.CreditAmount);
            var names = e.Lines
                .Select(l => l.Account.Name)
                .Where(n => !string.IsNullOrEmpty(n))
                .Distinct()
                .ToList();
            // One voucher per line, so the account list has to stay one line
            // too: four ledgers and then "+N" instead of a paragraph for a
            // payroll voucher.
            var accounts = names.Count <= 4
                ? string.Join(", ", names)
                : $"{string.Join(", ", names.Take(3))} +{names.Count - 3}";
            return new DayBookRowDto(e.Id, e.EntryDate, e.JournalNumber, e.VoucherType,
                e.SourceDocumentNumber, e.Narration, accounts,
                Math.Round(debit, 2), Math.Round(credit, 2));
        }).ToList();

        return new DayBookDto(fromDate, toDate, rows.Count,
            Math.Round(rows.Sum(r => r.Debit), 2), Math.Round(rows.Sum(r => r.Credit), 2), rows);
    }

    public async Task<JournalRegisterDto> GetJournalRegisterAsync(DateOnly fromDate, DateOnly toDate, Guid[]? accountIds = null, CancellationToken ct = default)
    {
        var rows = await _db.JournalEntryLines
            .Where(l => l.JournalEntry.CompanyId == _currentUser.CompanyId
                && l.JournalEntry.Status == DocumentStatus.Posted
                && l.JournalEntry.EntryDate >= fromDate && l.JournalEntry.EntryDate <= toDate
                && (accountIds == null || accountIds.Length == 0 || accountIds.Contains(l.AccountId)))
            .ForActiveBranch(_currentUser.BranchId)
            .OrderBy(l => l.JournalEntry.EntryDate)
            // CreatedAtUtc, NOT JournalNumber: JE-999 → JE-1000 breaks the
            // STRING sort (a later voucher would list before an earlier one).
            .ThenBy(l => l.JournalEntry.CreatedAtUtc)
            .Select(l => new JournalRegisterRowDto(l.Id, l.JournalEntryId, l.JournalEntry.EntryDate,
                l.JournalEntry.JournalNumber, l.Account.Name, l.DebitAmount, l.CreditAmount,
                l.LineNarration ?? l.JournalEntry.Narration))
            .ToListAsync(ct);

        return new JournalRegisterDto(fromDate, toDate, rows.Count,
            Math.Round(rows.Sum(r => r.Debit), 2), Math.Round(rows.Sum(r => r.Credit), 2), rows);
    }

    public async Task<CashBookDto> GetCashBookAsync(DateOnly fromDate, DateOnly toDate, CancellationToken ct = default)
        => await GetBookDtoAsync("Cash", fromDate, toDate, ct);

    public async Task<CashBookDto> GetBankBookAsync(DateOnly fromDate, DateOnly toDate, CancellationToken ct = default)
        => await GetBookDtoAsync("Bank", fromDate, toDate, ct);

    private async Task<CashBookDto> GetBookDtoAsync(string accountName, DateOnly fromDate, DateOnly toDate, CancellationToken ct)
    {
        var account = await _db.ChartOfAccounts.FirstOrDefaultAsync(
            a => a.CompanyId == _currentUser.CompanyId && a.Name == accountName && a.AccountType == AccountType.Asset && !a.IsDeleted, ct);
        if (account == null)
            return new CashBookDto(fromDate, toDate, 0m, 0m, 0m, 0m, Array.Empty<CashBookRowDto>());

        var rows = await _db.JournalEntryLines
            .Where(l => l.JournalEntry.CompanyId == _currentUser.CompanyId
                && l.JournalEntry.Status == DocumentStatus.Posted && l.JournalEntry.EntryDate <= toDate
                && l.AccountId == account.Id)
            .OrderBy(l => l.JournalEntry.EntryDate)
            // CreatedAtUtc, NOT JournalNumber: JE-999 → JE-1000 breaks the
            // STRING sort (a later voucher would list before an earlier one).
            .ThenBy(l => l.JournalEntry.CreatedAtUtc)
            .Select(l => new
            {
                l.Id,
                Date = l.JournalEntry.EntryDate,
                Number = l.JournalEntry.JournalNumber,
                Account = l.Account.Name,
                l.DebitAmount,
                l.CreditAmount,
                l.LineNarration,
            })
            .ToListAsync(ct);

        var opening = rows.Where(r => r.Date < fromDate).Sum(r => r.DebitAmount - r.CreditAmount);
        var period = rows.Where(r => r.Date >= fromDate).ToList();
        var dtoRows = period.Select(r => new CashBookRowDto(r.Id, r.Date, r.Number, r.Account,
            r.DebitAmount, r.CreditAmount, r.LineNarration)).ToList();

        return new CashBookDto(fromDate, toDate, Math.Round(opening, 2),
            Math.Round(period.Sum(r => r.DebitAmount), 2), Math.Round(period.Sum(r => r.CreditAmount), 2),
            Math.Round(opening + period.Sum(r => r.DebitAmount) - period.Sum(r => r.CreditAmount), 2), dtoRows);
    }

    /// <summary>Bank book balance as of a date, plus the cheques that are still
    /// moving between our books and the bank: deposits made but not yet credited
    /// by the bank (already in our Bank book) and issued cheques not yet
    /// presented (sit in the Cheques Issued liability, in neither book).</summary>
    public async Task<BankReconciliationDto> GetBankReconciliationAsync(DateOnly asOfDate, CancellationToken ct = default)
    {
        var companyId = _currentUser.CompanyId;
        var accounts = await ResolveAccountHierarchyAsync("Bank", AccountType.Asset, ct);
        var balances = await GetAccountBalancesAsync(accounts.Select(a => a.Id).ToArray(), asOfDate, ct);

        var accountRows = accounts
            .Select(a => new BankReconAccountDto(a.Id, a.Name,
                balances.TryGetValue(a.Id, out var b) ? Math.Round(b, 2) : 0m))
            .ToList();
        var bookBalance = Math.Round(accountRows.Sum(a => a.Balance), 2);

        var horizonUtc = asOfDate.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var orderDeposits = await _db.OrderPayments
            .Where(p => p.Order.CompanyId == companyId && !p.Order.IsDeleted && !p.IsDeleted
                && (p.PaymentMode == PaymentMode.Cheque || p.PaymentMode == PaymentMode.Pdc)
                && p.DepositedAtUtc != null && p.DepositedAtUtc < horizonUtc)
            // The accounts feeding the book balance are branch-filtered, so the
            // deposits against them must be too or the rec never reconciles.
            .ForActiveBranch(_currentUser.BranchId, p => p.Order.BranchId)
            .Select(p => new BankReconChequeRowDto(p.Id, "Order", p.Order.OrderNumber,
                p.ChequeBankName!, p.ChequeNumber!, p.ChequeDate, p.Amount))
            .ToListAsync(ct);
        var partyDeposits = await _db.PartyPayments
            .Where(p => p.CompanyId == companyId && !p.IsDeleted
                && p.Direction == PartyPaymentDirection.Received
                && (p.PaymentMode == PaymentMode.Cheque || p.PaymentMode == PaymentMode.Pdc)
                && p.DepositedAtUtc != null && p.DepositedAtUtc < horizonUtc)
            .ForActiveBranch(_currentUser.BranchId, p => p.BranchId)
            .Select(p => new BankReconChequeRowDto(p.Id, "Party", p.Party.Name,
                p.ChequeBankName!, p.ChequeNumber!, p.ChequeDate, p.Amount))
            .ToListAsync(ct);
        var deposits = orderDeposits.Concat(partyDeposits)
            .OrderBy(r => r.ChequeDate).ThenBy(r => r.ChequeNumber).ToList();

        var issued = await _db.PartyPayments
            .Where(p => p.CompanyId == companyId && !p.IsDeleted
                && p.Direction == PartyPaymentDirection.Paid
                && (p.PaymentMode == PaymentMode.Cheque || p.PaymentMode == PaymentMode.Pdc)
                && p.DepositedAtUtc == null && p.ClearedAtUtc == null
                && p.PaymentDate <= asOfDate)
            .ForActiveBranch(_currentUser.BranchId, p => p.BranchId)
            .Select(p => new BankReconChequeRowDto(p.Id, "Party", p.Party.Name,
                p.ChequeBankName!, p.ChequeNumber!, p.ChequeDate, p.Amount))
            .ToListAsync(ct);

        var depositsTotal = Math.Round(deposits.Sum(r => r.Amount), 2);
        var issuedTotal = Math.Round(issued.Sum(r => r.Amount), 2);

        return new BankReconciliationDto(asOfDate, bookBalance, depositsTotal, deposits,
            issuedTotal, issued.OrderBy(r => r.ChequeDate).ThenBy(r => r.ChequeNumber).ToList(),
            Math.Round(bookBalance - depositsTotal, 2), accountRows);
    }

    /// <summary>Cash ledger balances as of a date, for a physical cash count:
    /// the screen owner enters the counted amounts against each Cash account
    /// and compares them with the books.</summary>
    public async Task<CashReconciliationDto> GetCashReconciliationAsync(DateOnly asOfDate, CancellationToken ct = default)
    {
        var accounts = await ResolveAccountHierarchyAsync("Cash", AccountType.Asset, ct);
        var balances = await GetAccountBalancesAsync(accounts.Select(a => a.Id).ToArray(), asOfDate, ct);
        var rows = accounts
            .Select(a => new CashReconAccountDto(a.Id, a.Name,
                balances.TryGetValue(a.Id, out var b) ? Math.Round(b, 2) : 0m))
            .ToList();
        return new CashReconciliationDto(asOfDate, Math.Round(rows.Sum(a => a.BookBalance), 2), rows);
    }

    /// <summary>Resolves an account (e.g. "Bank", "Cash") plus every sub-account
    /// that hangs underneath it in the three-tier chart, so reconciliation
    /// covers manual postings to sub-ledgers too.</summary>
    private async Task<IReadOnlyList<(Guid Id, string Name)>> ResolveAccountHierarchyAsync(string rootName, AccountType type, CancellationToken ct)
    {
        var all = await _db.ChartOfAccounts
            .Where(a => a.CompanyId == _currentUser.CompanyId && !a.IsDeleted)
            .Select(a => new { a.Id, a.Name, a.AccountType, a.ParentAccountId })
            .ToListAsync(ct);

        var root = all.FirstOrDefault(a => a.Name == rootName && a.AccountType == type);
        if (root == null)
            return Array.Empty<(Guid, string)>();

        var result = new List<(Guid Id, string Name)> { (root.Id, root.Name) };
        void Walk(Guid? parentId)
        {
            foreach (var child in all.Where(c => c.ParentAccountId == parentId).OrderBy(c => c.Name))
            {
                result.Add((child.Id, child.Name));
                Walk(child.Id);
            }
        }
        Walk(root.Id);
        return result;
    }

    private async Task<Dictionary<Guid, decimal>> GetAccountBalancesAsync(Guid[] accountIds, DateOnly asOfDate, CancellationToken ct)
    {
        if (accountIds.Length == 0)
            return new Dictionary<Guid, decimal>();
        var sums = await _db.JournalEntryLines
            .Where(l => l.JournalEntry.CompanyId == _currentUser.CompanyId
                && l.JournalEntry.Status == DocumentStatus.Posted
                && l.JournalEntry.EntryDate <= asOfDate
                && accountIds.Contains(l.AccountId))
            .GroupBy(l => l.AccountId)
            .Select(g => new { AccountId = g.Key, Balance = g.Sum(l => l.DebitAmount - l.CreditAmount) })
            .ToListAsync(ct);
        return sums.ToDictionary(s => s.AccountId, s => s.Balance);
    }

    public async Task<PayrollSheetDto> GetPayrollSheetAsync(DateOnly fromDate, DateOnly toDate, CancellationToken ct = default)
    {
        var lines = await _db.PayrollRunLines
            .Where(l => l.PayrollRun.CompanyId == _currentUser.CompanyId
                && l.PayrollRun.Status == PayrollRunStatus.Paid
                && l.PayrollRun.RunAtUtc != null
                && l.PayrollRun.RunAtUtc >= fromDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc)
                && l.PayrollRun.RunAtUtc < toDate.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc))
            .OrderBy(l => l.PayrollRun.PeriodYear).ThenBy(l => l.PayrollRun.PeriodMonth)
            .Select(l => new
            {
                l.EmployeeId,
                Employee = l.Employee.FullName,
                Branch = l.Employee.Branch.Name,
                PeriodMonth = l.PayrollRun.PeriodMonth,
                PeriodYear = l.PayrollRun.PeriodYear,
                l.BasicAmount, l.LossOfPayAmount, l.LateDeductionAmount,
                l.AllowancesAmount, l.OvertimeAmount, l.DeductionsAmount,
                l.AdvanceDeductionAmount, l.PfEmployeeAmount, l.PfEmployerAmount,
                l.SsfEmployeeAmount, l.SsfEmployerAmount, l.TdsAmount, l.NetPayAmount,
            })
            .ToListAsync(ct);

        var rows = lines.Select(l => new PayrollSheetRowDto(l.EmployeeId, l.Employee, l.Branch,
            l.PeriodMonth, l.PeriodYear, l.BasicAmount, l.LossOfPayAmount, l.LateDeductionAmount,
            l.AllowancesAmount, l.OvertimeAmount,
            l.DeductionsAmount, l.AdvanceDeductionAmount, l.PfEmployeeAmount, l.PfEmployerAmount,
            l.SsfEmployeeAmount, l.SsfEmployerAmount, l.TdsAmount, l.NetPayAmount)).ToList();

        return new PayrollSheetDto(fromDate, toDate, rows.Count,
            Math.Round(rows.Sum(r => r.Basic), 2), Math.Round(rows.Sum(r => r.LossOfPay), 2),
            Math.Round(rows.Sum(r => r.LateDeduction), 2),
            Math.Round(rows.Sum(r => r.Allowances), 2),
            Math.Round(rows.Sum(r => r.Overtime), 2), Math.Round(rows.Sum(r => r.Deductions), 2),
            Math.Round(rows.Sum(r => r.AdvanceDeduction), 2), Math.Round(rows.Sum(r => r.Tds), 2),
            Math.Round(rows.Sum(r => r.NetPay), 2), rows);
    }

    public async Task<AttendanceRegisterDto> GetAttendanceRegisterAsync(DateOnly fromDate, DateOnly toDate, CancellationToken ct = default)
    {
        var records = await _db.Attendances
            .Where(a => a.AttendanceDate >= fromDate && a.AttendanceDate <= toDate
                && a.Employee.CompanyId == _currentUser.CompanyId)
            .OrderBy(a => a.AttendanceDate).ThenBy(a => a.Employee.FullName)
            .Select(a => new
            {
                a.EmployeeId,
                Employee = a.Employee.FullName,
                Branch = a.Employee.Branch.Name,
                a.AttendanceDate,
                Status = a.Status.ToString(),
                CheckIn = a.CheckInAtUtc != null ? a.CheckInAtUtc.Value.ToLocalTime().ToString("HH:mm") : null,
                CheckOut = a.CheckOutAtUtc != null ? a.CheckOutAtUtc.Value.ToLocalTime().ToString("HH:mm") : null,
                a.OvertimeHours,
            })
            .ToListAsync(ct);

        var rows = records.Select(a => new AttendanceRegisterRowDto(a.EmployeeId, a.Employee, a.Branch,
            a.AttendanceDate, a.Status, a.CheckIn, a.CheckOut, a.OvertimeHours)).ToList();

        return new AttendanceRegisterDto(fromDate, toDate,
            rows.Count(r => r.Status == "Present"), rows.Count(r => r.Status == "Late"),
            rows.Count(r => r.Status == "Absent"), rows.Count(r => r.Status == "OnLeave"), rows);
    }

    public async Task<AdvancesReportDto> GetAdvancesReportAsync(DateOnly fromDate, DateOnly toDate, CancellationToken ct = default)
    {
        var advances = await _db.EmployeeAdvances
            .Where(a => a.AdvanceDate >= fromDate && a.AdvanceDate <= toDate
                && a.Employee.CompanyId == _currentUser.CompanyId)
            .OrderByDescending(a => a.AdvanceDate)
            .Select(a => new
            {
                a.Id,
                Employee = a.Employee.FullName,
                a.AdvanceDate,
                a.Amount,
                a.AmountRecovered,
                Status = a.Status.ToString(),
                a.Reason,
            })
            .ToListAsync(ct);

        var rows = advances.Select(a => new AdvancesReportRowDto(a.Id, a.Employee, a.AdvanceDate,
            a.Amount, a.AmountRecovered, a.Amount - a.AmountRecovered, a.Status, a.Reason)).ToList();

        return new AdvancesReportDto(fromDate, toDate, rows.Count,
            Math.Round(rows.Sum(r => r.Amount), 2), Math.Round(rows.Sum(r => r.Recovered), 2),
            Math.Round(rows.Sum(r => r.Outstanding), 2), rows);
    }

    public async Task<TdsRegisterDto> GetTdsRegisterAsync(DateOnly fromDate, DateOnly toDate, CancellationToken ct = default)
    {
        var lines = await _db.PayrollRunLines
            .Where(l => l.PayrollRun.CompanyId == _currentUser.CompanyId
                && l.PayrollRun.Status == PayrollRunStatus.Paid
                && l.PayrollRun.RunAtUtc != null
                && l.PayrollRun.RunAtUtc >= fromDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc)
                && l.PayrollRun.RunAtUtc < toDate.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc)
                && l.TdsAmount > 0)
            .OrderBy(l => l.PayrollRun.PeriodYear).ThenBy(l => l.PayrollRun.PeriodMonth)
            .Select(l => new
            {
                l.EmployeeId,
                Employee = l.Employee.FullName,
                PeriodMonth = l.PayrollRun.PeriodMonth,
                PeriodYear = l.PayrollRun.PeriodYear,
                l.BasicAmount, l.LossOfPayAmount, l.AllowancesAmount, l.OvertimeAmount, l.TdsAmount,
            })
            .ToListAsync(ct);

        var rows = lines.Select(l => new TdsRegisterRowDto(l.EmployeeId, l.Employee, l.PeriodMonth,
            l.PeriodYear, l.BasicAmount - l.LossOfPayAmount + l.AllowancesAmount + l.OvertimeAmount, l.TdsAmount)).ToList();

        return new TdsRegisterDto(fromDate, toDate, Math.Round(rows.Sum(r => r.TaxableIncome), 2),
            Math.Round(rows.Sum(r => r.TdsAmount), 2), rows);
    }

    private static (DateTime FromUtc, DateTime ToUtcExclusive) ToUtcRange(DateOnly fromDate, DateOnly toDate)
        => (fromDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc), toDate.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc));
}
