using MasterPOS.Application.Accounting;
using MasterPOS.Domain.Common;
using MasterPOS.Infrastructure.Persistence;
using MasterPOS.Tests.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MasterPOS.Tests;

/// <summary>Guards the chart-of-accounts cleanup (11/26/2026). Three defects
/// were found on the live install and fixed by the reparent/retire/rename
/// migrations plus the seed/writer changes:
///
/// (1) the seed created 'Purchase A/c' / 'Sales A/c' / 'VAT Payables' /
///     'VAT Receivables' / 'Salary' while the posting code writes to
///     'Cost of Goods Sold' / 'Sales Revenue' / 'VAT Payable' / 'Input VAT' /
///     'Salaries & Wages' — two ledgers per concept, one of them always
///     empty;
/// (2) AutopostJournalWriter created missing accounts with a NULL parent, so
///     every such ledger sat at the chart root, outside every group;
/// (3) under perpetual inventory 'Purchases / COGS' stopped meaning what it
///     said (purchases debit Stock in Hand now), so it was renamed
///     'Cost of Goods Sold' with its history preserved.
///
/// These tests pin the invariants: the names must agree, an auto-posted
/// ledger must always resolve inside a group, and the pre-rename name must
/// stay resolvable so a not-yet-migrated install can never grow a second
/// ledger.</summary>
[Collection(ApiCollection.Name)]
public class ChartOfAccountsGroupingTests(ApiTestFixture fixture)
{
    [Fact]
    public void Seed_and_posting_names_agree_so_no_duplicate_ledger_can_appear()
    {
        // The names the posting services actually write to must be known to
        // the group map (so a first-time account lands inside its group)…
        Assert.True(DefaultChartOfAccounts.TryGroupNameFor("Cost of Goods Sold", out var cogsGroup));
        Assert.Equal("Direct Expenses", cogsGroup);

        Assert.True(DefaultChartOfAccounts.TryGroupNameFor("Sales Revenue", out var salesGroup));
        Assert.Equal("Direct Income", salesGroup);

        Assert.True(DefaultChartOfAccounts.TryGroupNameFor("VAT Payable", out var vatGroup));
        Assert.Equal("Current Liabilities", vatGroup);

        Assert.True(DefaultChartOfAccounts.TryGroupNameFor("Input VAT", out var inputVatGroup));
        Assert.Equal("Current Assets", inputVatGroup);

        Assert.True(DefaultChartOfAccounts.TryGroupNameFor("Salaries & Wages", out var wagesGroup));
        Assert.Equal("Indirect Expenses", wagesGroup);

        Assert.True(DefaultChartOfAccounts.TryGroupNameFor("Stock in Hand", out var stockGroup));
        Assert.Equal("Current Assets", stockGroup);

        Assert.True(DefaultChartOfAccounts.TryGroupNameFor("Stock Adjustment", out var adjustmentGroup));
        Assert.Equal("Indirect Expenses", adjustmentGroup);

        // …and the retired twins must NOT be recognised as posting targets —
        // otherwise a future change could resurrect the duplicates.
        Assert.False(DefaultChartOfAccounts.TryGroupNameFor("Purchase A/c", out _));
        Assert.False(DefaultChartOfAccounts.TryGroupNameFor("Sales A/c", out _));
        Assert.False(DefaultChartOfAccounts.TryGroupNameFor("VAT Payables", out _));
        Assert.False(DefaultChartOfAccounts.TryGroupNameFor("VAT Receivables", out _));
        Assert.False(DefaultChartOfAccounts.TryGroupNameFor("Salary", out _));
        Assert.False(DefaultChartOfAccounts.TryGroupNameFor("Opening Stock", out _));
        Assert.False(DefaultChartOfAccounts.TryGroupNameFor("Closing Stock", out _));
    }

    [Fact]
    public void The_pre_rename_cogs_name_still_resolves_so_history_cannot_split_in_two()
    {
        // Belt: the writer adopts the old row (renaming it in place) when a
        // database has not run the rename migration yet. Without this, the
        // first purchase on such an install would open a SECOND ledger next
        // to 14k of history — the exact defect this cleanup exists to end.
        Assert.True(DefaultChartOfAccounts.TryLegacyAliasFor("Cost of Goods Sold", out var legacy));
        Assert.Equal("Purchases / COGS", legacy);
        Assert.False(DefaultChartOfAccounts.TryLegacyAliasFor("Sales Revenue", out _));
    }

    [Fact]
    public async Task Every_auto_posted_ledger_resolves_inside_a_group_never_at_the_root()
    {
        using var scope = fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MasterPosDbContext>();

        // The same lookup every posting service does — for the accounts that
        // were orphans on the live install. Whether the row already exists
        // (repair path) or has to be created (seed path), the result must
        // hang off a group.
        (string Name, AccountType Type)[] postingTargets =
        [
            ("Cost of Goods Sold", AccountType.Expense),
            ("Sales Revenue", AccountType.Income),
            ("VAT Payable", AccountType.Liability),
            ("Input VAT", AccountType.Asset),
            ("Stock in Hand", AccountType.Asset),
            ("Stock Adjustment", AccountType.Expense),
            ("Cheques Issued", AccountType.Liability),
            ("Salaries & Wages", AccountType.Expense),
        ];

        foreach (var (name, type) in postingTargets)
        {
            var account = await AutopostJournalWriter.GetAccountAsync(
                db, fixture.CompanyId, name, type, CancellationToken.None);

            Assert.True(account.ParentAccountId.HasValue, $"'{name}' resolved at the chart root.");

            var parent = await db.ChartOfAccounts.SingleAsync(a => a.Id == account.ParentAccountId);
            Assert.True(parent.IsGroup, $"'{name}' hangs off '{parent.Name}', which is not a group.");
        }
    }

    [Fact]
    public async Task No_group_mapped_ledger_sits_outside_its_group()
    {
        using var scope = fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MasterPosDbContext>();

        // Sweep: any account the writer claims responsibility for must be
        // parented. This is what the heal migration establishes on existing
        // installs and what the seed establishes on new ones.
        var orphans = await db.ChartOfAccounts
            .Where(a => a.CompanyId == fixture.CompanyId && !a.IsDeleted && !a.IsGroup
                        && a.ParentAccountId == null
                        && (a.Name == "Cost of Goods Sold" || a.Name == "Sales Revenue"
                            || a.Name == "VAT Payable" || a.Name == "Input VAT"
                            || a.Name == "Stock in Hand" || a.Name == "Stock Adjustment"
                            || a.Name == "Salaries & Wages" || a.Name == "Cheques Issued"
                            || a.Name == "Cheques in Hand" || a.Name == "Employee Advances"
                            || a.Name == "Staff Credit Receivable" || a.Name == "Cash Out"))
            .Select(a => a.Name)
            .ToListAsync(CancellationToken.None);

        Assert.True(orphans.Count == 0,
            $"Ledger(s) still outside every group: {string.Join(", ", orphans)}");
    }
}
