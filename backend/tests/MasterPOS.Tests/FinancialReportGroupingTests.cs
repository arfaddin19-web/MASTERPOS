using MasterPOS.Application.Reports;
using MasterPOS.Tests.Testing;

namespace MasterPOS.Tests;

/// <summary>The group-hierarchical (Tally-style) statements: every group row
/// is the roll-up of its subtree, every ledger appears exactly once beneath
/// it, and the hierarchy carries the same money as the flat view the totals
/// and exports are computed from.
///
/// These are the invariants that make the new presentation trustworthy: if a
/// build ever emitted a group row as an extra line item, or dropped a ledger
/// whose neighbours happen to offset it, the report would show a different
/// truth from the Trial Balance everyone reconciles against.</summary>
[Collection(ApiCollection.Name)]
public class FinancialReportGroupingTests(ApiTestFixture fixture)
{
    private HttpClient Client => fixture.AdminClient;
    private static string Today => DateOnly.FromDateTime(DateTime.UtcNow).ToString("yyyy-MM-dd");

    [Fact]
    public async Task Trial_balance_hierarchy_carries_the_same_money_as_the_flat_view()
    {
        var tb = await Client.GetJsonAsync<TrialBalanceDto>($"/api/reports/trial-balance?asOfDate={Today}");
        Assert.NotNull(tb);
        Assert.NotEmpty(tb!.GroupedRows);

        // Group rows are roll-ups: only leaves may add up to the statement
        // totals, otherwise every figure would be counted twice.
        Assert.Equal(tb.Rows.Sum(r => r.Debit), Math.Round(tb.GroupedRows.Where(r => !r.IsGroup).Sum(r => r.Debit), 2));
        Assert.Equal(tb.Rows.Sum(r => r.Credit), Math.Round(tb.GroupedRows.Where(r => !r.IsGroup).Sum(r => r.Credit), 2));

        // Every ledger with a balance appears exactly once in the hierarchy —
        // nothing may hide behind an offsetting sibling or an empty branch.
        Assert.Equal(
            tb.Rows.Where(r => !r.IsGroup).Select(r => r.AccountId).OrderBy(id => id),
            tb.GroupedRows.Where(r => !r.IsGroup).Select(r => r.AccountId).OrderBy(id => id));

        Assert.Equal(tb.TotalDebit, tb.TotalCredit);
    }

    [Fact]
    public async Task Profit_and_loss_exposes_a_trading_subtotal_alongside_its_hierarchy()
    {
        var pnl = await Client.GetJsonAsync<ProfitLossDto>($"/api/reports/profit-loss?fromDate={Today}&toDate={Today}");
        Assert.NotNull(pnl);

        // Hierarchy and flat list must agree to the paisa, both sides.
        if (pnl!.IncomeRows.Count > 0)
            Assert.Equal(pnl.TotalIncome, Math.Round(pnl.IncomeRows.Where(r => !r.IsGroup).Sum(r => r.Amount), 2));
        if (pnl.ExpenseRows.Count > 0)
            Assert.Equal(pnl.TotalExpenses, Math.Round(pnl.ExpenseRows.Where(r => !r.IsGroup).Sum(r => r.Amount), 2));

        // The Gross Profit line is derived from the two Trading groups, so it
        // must always equal that arithmetic when the chart has them.
        if (pnl.GrossProfit is { } grossProfit)
            Assert.Equal(Math.Round(pnl.DirectIncome - pnl.DirectExpenses, 2), grossProfit);

        // The vertical/T layouts are driven by the same rows: every flat line
        // shows up exactly once as a leaf (plus group rows above them).
        Assert.Equal(pnl.IncomeLines.Count, pnl.IncomeRows.Count(r => !r.IsGroup));
        Assert.Equal(pnl.ExpenseLines.Count, pnl.ExpenseRows.Count(r => !r.IsGroup));
    }

    [Fact]
    public async Task Balance_sheet_sections_roll_up_through_the_same_tree()
    {
        var bs = await Client.GetJsonAsync<BalanceSheetDto>($"/api/reports/balance-sheet?asOfDate={Today}");
        Assert.NotNull(bs);

        Assert.Equal(
            bs!.AssetLines.Select(l => l.AccountId).OrderBy(id => id),
            bs.AssetRows.Where(r => !r.IsGroup).Select(r => r.AccountId!.Value).OrderBy(id => id));
        Assert.Equal(
            bs.LiabilityLines.Select(l => l.AccountId).OrderBy(id => id),
            bs.LiabilityRows.Where(r => !r.IsGroup).Select(r => r.AccountId!.Value).OrderBy(id => id));

        // Top-of-section rows (a group roll-up, or a parentless ledger the
        // user parked at the top) must add back to the section totals.
        Assert.Equal(bs.TotalAssets, Math.Round(bs.AssetRows.Where(r => r.Level == 0).Sum(r => r.Amount), 2));
        Assert.Equal(bs.TotalLiabilities, Math.Round(bs.LiabilityRows.Where(r => r.Level == 0).Sum(r => r.Amount), 2));
    }
}
