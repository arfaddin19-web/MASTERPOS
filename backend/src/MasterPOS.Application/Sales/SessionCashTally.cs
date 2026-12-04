using MasterPOS.Domain.Common;
using MasterPOS.Domain.Sales;
using MasterPOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MasterPOS.Application.Sales;

/// <summary>
/// The cash that physically sits in a drawer is a pure ledger question:
///
///   Expected = Float + NetCashCollected − CashRefunded − PayoutsDrawn
///
/// NetCashCollected mirrors the sales journal line-for-line (Cash payments
/// received minus the change handed back — Card/eSewa/Khalti/BankTransfer go
/// to bank instead, cheques sit in Cheques in Hand, StaffCredit/Credit are
/// receivables). Refunds mirror the original payment mix. This tally is reused
/// by session close (per terminal over the session window) and by day close
/// (whole branch over the business day).
/// </summary>
public static class SessionCashTally
{
    public static Task<Tally> ComputeAsync(
        MasterPosDbContext db, Guid companyId, Guid branchId,
        DateTime fromUtc, DateTime toUtc, string? terminalName, CancellationToken ct = default)
    {
        var terminal = terminalName;
        return ComputeCoreAsync(db, companyId, branchId, fromUtc, toUtc, terminal, ct);
    }

    private static async Task<Tally> ComputeCoreAsync(
        MasterPosDbContext db, Guid companyId, Guid branchId,
        DateTime fromUtc, DateTime toUtc, string? terminal, CancellationToken ct)
    {
        // --- Paid bills closed in the window (with their payment mix) ---
        var rowQuery = db.Orders
            .Where(o => o.CompanyId == companyId && o.BranchId == branchId
                && o.Status == OrderStatus.Paid && o.ClosedAtUtc >= fromUtc && o.ClosedAtUtc < toUtc
                && (terminal == null || (o.TerminalName ?? "Default") == terminal))
            .Select(o => new
            {
                o.GrandTotalAmount,
                CashPaid = o.Payments.Where(p => p.PaymentMode == PaymentMode.Cash).Sum(p => p.Amount),
                CardPaid = o.Payments.Where(p => p.PaymentMode == PaymentMode.Card).Sum(p => p.Amount),
                OtherPaid = o.Payments.Where(p => p.PaymentMode == PaymentMode.ESewa
                    || p.PaymentMode == PaymentMode.Khalti || p.PaymentMode == PaymentMode.BankTransfer
                    || p.PaymentMode == PaymentMode.Fonepay).Sum(p => p.Amount),
                TotalPaid = o.Payments.Sum(p => p.Amount),
            });
        var rows = await rowQuery.ToListAsync(ct);

        var cashCollected = Math.Round(rows.Sum(r => NetCash(r.CashPaid, r.TotalPaid, r.GrandTotalAmount)), 2);
        var cardCollected = Math.Round(rows.Sum(r => r.CardPaid), 2);
        var otherCollected = Math.Round(rows.Sum(r => r.OtherPaid), 2);

        // --- Cash refunded via credit notes in the window (mirror of the
        //     original payment mix) ---
        var refundCash = await ComputeRefundCashAsync(db, companyId, branchId, fromUtc, toUtc, terminal, ct);

        // --- Non-voided till payouts drawn in the window ---
        var payoutTotal = await db.CashPayouts
            .Where(p => p.CompanyId == companyId && p.BranchId == branchId
                && p.PayoutDateUtc >= fromUtc && p.PayoutDateUtc < toUtc && p.VoidedAtUtc == null
                && (terminal == null || (p.TerminalName ?? "Default") == terminal))
            .SumAsync(p => (decimal?)p.Amount, ct) ?? 0m;

        return new Tally(cashCollected, cardCollected, otherCollected, refundCash, Math.Round(payoutTotal, 2));
    }

    /// <summary>Cash kept in the drawer from one bill: the Cash payments
    /// received minus whatever change was handed back (the ChangeAmount the
    /// close-bill journal crediting "Cr Cash change refunded" mirrors).</summary>
    private static decimal NetCash(decimal cashPaid, decimal totalPaid, decimal grandTotal)
        => Math.Max(0m, cashPaid - Math.Max(0m, totalPaid - grandTotal));

    /// <summary>A credit note refunds the returned share of the grand total,
    /// split across the same modes the original sale debited — so the cash
    /// given back for return R against order O is
    /// (R.GrandTotal / O.GrandTotal) × O.NetCash.</summary>
    private static async Task<decimal> ComputeRefundCashAsync(
        MasterPosDbContext db, Guid companyId, Guid branchId,
        DateTime fromUtc, DateTime toUtc, string? terminal, CancellationToken ct)
    {
        var returns = await db.SalesReturns
            .Where(r => r.CompanyId == companyId && r.BranchId == branchId
                && r.ReturnedAtUtc >= fromUtc && r.ReturnedAtUtc < toUtc
                && (terminal == null || (r.TerminalName ?? "Default") == terminal))
            .Select(r => new { r.OrderId, r.GrandTotalAmount })
            .ToListAsync(ct);
        if (returns.Count == 0) return 0m;

        var returnOrderIds = returns.Select(r => r.OrderId).Distinct().ToList();
        var orderMixes = await db.Orders
            .Where(o => o.CompanyId == companyId && returnOrderIds.Contains(o.Id))
            .Select(o => new
            {
                o.Id,
                o.GrandTotalAmount,
                CashPaid = o.Payments.Where(p => p.PaymentMode == PaymentMode.Cash).Sum(p => p.Amount),
                TotalPaid = o.Payments.Sum(p => p.Amount),
            })
            .ToListAsync(ct);
        var mixByOrder = orderMixes.ToDictionary(o => o.Id);

        var total = 0m;
        foreach (var r in returns)
        {
            if (!mixByOrder.TryGetValue(r.OrderId, out var m) || m.GrandTotalAmount <= 0) continue;
            var share = r.GrandTotalAmount / m.GrandTotalAmount;
            total += share * NetCash(m.CashPaid, m.TotalPaid, m.GrandTotalAmount);
        }
        return Math.Round(total, 2);
    }

    /// <summary>The immutable result of a tally pass. ExpectedCash is applied
    /// by the caller (it needs the session float).</summary>
    public readonly record struct Tally(
        decimal CashCollected,
        decimal CardCollected,
        decimal OtherCollected,
        decimal RefundCash,
        decimal PayoutTotal)
    {
        public decimal ExpectedCash(decimal floatAmount) =>
            Math.Round(floatAmount + CashCollected - RefundCash - PayoutTotal, 2);
    }
}