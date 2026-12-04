using MasterPOS.Domain.Common;
using MasterPOS.Domain.Masters;
using MasterPOS.Infrastructure.Persistence;

namespace MasterPOS.Application.Accounting;

/// <summary>
/// The stock chart of accounts a brand-new company ships with. Seeded
/// automatically during first-time setup and re-created by the manual
/// "seed-defaults" endpoint. One shared definition so the two paths can
/// never drift apart.
/// </summary>
public static class DefaultChartOfAccounts
{
    /// <param name="branchId">Branch that owns the seeded chart. REQUIRED for
    /// a real install: branch = mini-company, so a chart with a NULL branch is
    /// "shared" — visible in every branch but owned by none, which means a
    /// newly created branch clones NOTHING from its source (the clone reads
    /// <c>BranchId == source</c>) and the books silently stay combined.
    /// First-time setup passes the primary branch it just created; a reseed
    /// passes the caller's current branch (null only when genuinely unknown).</param>
    public static async Task SeedAsync(MasterPosDbContext db, Guid companyId, Guid? branchId, CancellationToken ct = default)
    {
        // Level-1 parent groups (system accounts, cannot be deleted)
        var groups = new (string Name, AccountType Type)[]
        {
            ("Assets", AccountType.Asset),
            ("Liabilities", AccountType.Liability),
            ("Capital", AccountType.Equity),
            ("Direct Expenses", AccountType.Expense),
            ("Direct Income", AccountType.Income),
            ("Indirect Expenses", AccountType.Expense),
            ("Indirect Income", AccountType.Income),
        };
        var idMap = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, type) in groups)
        {
            var id = Guid.NewGuid();
            idMap[name] = id;
            db.ChartOfAccounts.Add(new ChartOfAccount
            {
                Id = id,
                CompanyId = companyId,
                BranchId = branchId,
                Name = name,
                AccountType = type,
                IsSystemAccount = true,
                IsGroup = true,
            });
        }
        await db.SaveChangesAsync(ct);

        // Level-2 subgroups + Level-3 leaf accounts — created in order so
        // parents exist before children reference them.  Each tuple:
        //   (Name, Type, ParentKey, IsSystem, IsGroup)
        //
        // NOTE: the leaf names here must be the EXACT names the auto-posting
        // code writes to (see the posting services), otherwise the first
        // purchase/sale creates a SECOND, root-level ledger and the chart
        // grows duplicates. AutoCreatedGroups below is the inverse map for
        // accounts that only exist once someone creates them.
        var defaults = new (string Name, AccountType Type, string ParentKey, bool IsSystem, bool IsGroup)[]
        {
            // ── Assets ──────────────────────────────────────────────
            ("Current Assets", AccountType.Asset, "Assets", false, true),
            ("Fixed Assets", AccountType.Asset, "Assets", false, true),

            // Current Assets children
            ("Cash", AccountType.Asset, "Current Assets", false, false),
            ("Bank", AccountType.Asset, "Current Assets", false, false),
            ("Sundry Debtors", AccountType.Asset, "Current Assets", false, false),
            ("Input VAT", AccountType.Asset, "Current Assets", false, false),
            ("Stock in Hand", AccountType.Asset, "Current Assets", false, false),
            ("Outstanding Cheques", AccountType.Asset, "Current Assets", false, false),
            ("Cheques in Hand", AccountType.Asset, "Current Assets", false, false),
            ("Employee Advances", AccountType.Asset, "Current Assets", false, false),
            ("Staff Credit Receivable", AccountType.Asset, "Current Assets", false, false),

            // Fixed Assets children
            ("Furniture & Fixtures", AccountType.Asset, "Fixed Assets", false, false),
            ("Computer & Equipment", AccountType.Asset, "Fixed Assets", false, false),
            ("Motor Vehicle", AccountType.Asset, "Fixed Assets", false, false),

            // ── Liabilities ─────────────────────────────────────────
            ("Current Liabilities", AccountType.Liability, "Liabilities", false, true),
            ("Long-term Liabilities", AccountType.Liability, "Liabilities", false, true),

            // Current Liabilities children
            ("Sundry Creditors", AccountType.Liability, "Current Liabilities", false, false),
            ("VAT Payable", AccountType.Liability, "Current Liabilities", false, false),
            ("TDS Payable", AccountType.Liability, "Current Liabilities", false, false),
            ("Salaries Payable", AccountType.Liability, "Current Liabilities", false, false),
            ("Cheques Issued", AccountType.Liability, "Current Liabilities", false, false),
            ("PF Payable", AccountType.Liability, "Current Liabilities", false, false),
            ("SSF Payable", AccountType.Liability, "Current Liabilities", false, false),

            // Long-term Liabilities children
            ("Term Loans", AccountType.Liability, "Long-term Liabilities", false, false),

            // ── Capital ─────────────────────────────────────────────
            ("Capital Account", AccountType.Equity, "Capital", false, false),
            ("Retained Earnings", AccountType.Equity, "Capital", false, false),
            ("Owner's Drawings", AccountType.Equity, "Capital", false, false),

            // ── Direct Expenses (Trading / Purchase) ────────────────
            // Note: no 'Opening Stock' here. That ledger belonged to the old
            // periodic inventory model; per the 11/26/2026 decision stock is
            // perpetual (Dr Stock in Hand on purchase, Cr on sale), so opening
            // and closing stock ledgers are retired — existing installs keep
            // their historical rows (see RetirePeriodicStockAccounts).
            // 'Cost of Goods Sold' was renamed from 'Purchases / COGS' the same
            // day: purchases now debit Stock in Hand, so this ledger is
            // purely cost-of-sales, debited when a sale closes.
            ("Cost of Goods Sold", AccountType.Expense, "Direct Expenses", false, false),
            ("Purchase Return", AccountType.Expense, "Direct Expenses", false, false),
            ("Discount on Purchase", AccountType.Expense, "Direct Expenses", false, false),
            ("Rounding", AccountType.Expense, "Direct Expenses", false, false),
            ("Freight & Cartage", AccountType.Expense, "Direct Expenses", false, false),

            // ── Direct Income (Trading / Sales) ─────────────────────
            ("Sales Revenue", AccountType.Income, "Direct Income", false, false),
            ("Sales Return", AccountType.Income, "Direct Income", false, false),
            ("Discount on Sales", AccountType.Income, "Direct Income", false, false),

            // ── Indirect Expenses ───────────────────────────────────
            ("Stock Adjustment", AccountType.Expense, "Indirect Expenses", false, false),
            ("Salaries & Wages", AccountType.Expense, "Indirect Expenses", false, false),
            ("Cash Out", AccountType.Expense, "Indirect Expenses", false, false),
            ("Rent", AccountType.Expense, "Indirect Expenses", false, false),
            ("Utilities", AccountType.Expense, "Indirect Expenses", false, false),
            ("Office Expenses", AccountType.Expense, "Indirect Expenses", false, false),
            ("Depreciation", AccountType.Expense, "Indirect Expenses", false, false),
            ("Miscellaneous Expenses", AccountType.Expense, "Indirect Expenses", false, false),

            // ── Indirect Income ─────────────────────────────────────
            ("Interest Income", AccountType.Income, "Indirect Income", false, false),
            ("Other Income", AccountType.Income, "Indirect Income", false, false),
            ("Discount Received", AccountType.Income, "Indirect Income", false, false),
        };

        foreach (var (name, type, parentKey, isSystem, isGroup) in defaults)
        {
            var id = Guid.NewGuid();
            idMap[name] = id;
            db.ChartOfAccounts.Add(new ChartOfAccount
            {
                Id = id,
                CompanyId = companyId,
                BranchId = branchId,
                Name = name,
                AccountType = type,
                ParentAccountId = idMap.TryGetValue(parentKey, out var pid) ? pid : null,
                IsSystemAccount = isSystem,
                IsGroup = isGroup,
            });
        }
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Home group for accounts the seeding does NOT create up front —
    /// ones that only come into existence when a feature first posts to them
    /// (purchases, payroll, cheques, …). The auto-posting writer looks here
    /// before creating one, so a first-time account lands INSIDE its group
    /// instead of at the chart's root — which is how
    /// "Purchases / COGS", "Sales Revenue" and the tax ledgers all ended up
    /// parentless on existing installs. Keys are the exact account names the
    /// posting services use.</summary>
    private static readonly IReadOnlyDictionary<string, string> AutoCreatedGroups =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            // Assets
            ["Cash"] = "Current Assets",
            ["Bank"] = "Current Assets",
            ["Cheques in Hand"] = "Current Assets",
            ["Sundry Debtors"] = "Current Assets",
            ["Stock in Hand"] = "Current Assets",
            ["Outstanding Cheques"] = "Current Assets",
            ["Input VAT"] = "Current Assets",
            ["Employee Advances"] = "Current Assets",
            ["Staff Credit Receivable"] = "Current Assets",
            // Liabilities
            ["Sundry Creditors"] = "Current Liabilities",
            ["VAT Payable"] = "Current Liabilities",
            ["TDS Payable"] = "Current Liabilities",
            ["Salaries Payable"] = "Current Liabilities",
            ["Cheques Issued"] = "Current Liabilities",
            ["PF Payable"] = "Current Liabilities",
            ["SSF Payable"] = "Current Liabilities",
            ["Term Loans"] = "Long-term Liabilities",
            // Expense
            ["Cost of Goods Sold"] = "Direct Expenses",
            ["Purchase Return"] = "Direct Expenses",
            ["Rounding"] = "Direct Expenses",
            ["Stock Adjustment"] = "Indirect Expenses",
            ["Salaries & Wages"] = "Indirect Expenses",
            ["Cash Out"] = "Indirect Expenses",
            ["Rent"] = "Indirect Expenses",
            ["Utilities"] = "Indirect Expenses",
            ["Office Expenses"] = "Indirect Expenses",
            ["Depreciation"] = "Indirect Expenses",
            ["Miscellaneous Expenses"] = "Indirect Expenses",
            // Income
            ["Sales Revenue"] = "Direct Income",
            ["Sales Return"] = "Direct Income",
            ["Discount on Sales"] = "Direct Income",
            ["Interest Income"] = "Indirect Income",
            ["Other Income"] = "Indirect Income",
            ["Discount Received"] = "Indirect Income",
        };

    /// <summary>The group name a (possibly not-yet-existing) account belongs
    /// in: the explicit map above, else a sensible default for its type.</summary>
    public static string GroupNameFor(string accountName, AccountType type)
    {
        if (AutoCreatedGroups.TryGetValue(accountName, out var group)) return group;
        return type switch
        {
            AccountType.Asset => "Current Assets",
            AccountType.Liability => "Current Liabilities",
            AccountType.Equity => "Capital",
            AccountType.Income => "Indirect Income",
            _ => "Indirect Expenses",
        };
    }

    /// <summary>Map lookup only — no type fallback. Used to recognise
    /// auto-created ledgers (so a parentless one can be repaired) without
    /// ever claiming ownership of a chart row a user built by hand.</summary>
    public static bool TryGroupNameFor(string accountName, out string groupName)
        => AutoCreatedGroups.TryGetValue(accountName, out groupName!);

    /// <summary>Pre-rename names of ledgers the code now writes to. If an
    /// install has the new binary but the rename migration has not run yet,
    /// resolving the OLD row (its history intact) beats creating a second,
    /// empty ledger next to it — the same split-brain defect the whole
    /// 11/26/2026 cleanup exists to remove. The writer renames the row on
    /// the spot once it picks it up.</summary>
    private static readonly IReadOnlyDictionary<string, string> LegacyAliases =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Cost of Goods Sold"] = "Purchases / COGS",
        };

    public static bool TryLegacyAliasFor(string accountName, out string legacyName)
        => LegacyAliases.TryGetValue(accountName, out legacyName!);
}