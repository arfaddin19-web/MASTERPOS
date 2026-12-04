using MasterPOS.Application.Accounting;
using MasterPOS.Application.Reports;
using MasterPOS.Tests.Testing;

namespace MasterPOS.Tests;

/// <summary>The Day Book — Tally's classic register, the piece the Journal
/// Register could not be: ONE ROW PER VOUCHER (not per account touched),
/// carrying the voucher type, and filterable to a single type.
///
/// A contra voucher is the probe because it is small, unambiguous and
/// exercises the newest voucher type end to end in the same assertion.</summary>
[Collection(ApiCollection.Name)]
public class DayBookTests(ApiTestFixture fixture)
{
    private HttpClient Client => fixture.AdminClient;

    [Fact]
    public async Task The_day_book_lists_one_row_per_voucher_with_its_type_and_can_be_filtered()
    {
        var accounts = await Client.GetJsonAsync<List<ChartOfAccountDto>>("/api/accounting/chart-of-accounts");
        var cash = Assert.Single(accounts!, a => a.Name == "Cash");
        var bank = Assert.Single(accounts!, a => a.Name == "Bank");
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        var contra = await (await Client.PostJsonAsync("/api/accounting/contras",
            new CreateContraRequest(today, cash.Id, bank.Id, 750m, "day book probe")))
            .ReadAsAsync<ContraDto>();

        var book = await Client.GetJsonAsync<DayBookDto>(
            $"/api/reports/day-book?fromDate={today:yyyy-MM-dd}&toDate={today:yyyy-MM-dd}");
        Assert.NotNull(book);

        // The defining property: one row per voucher, never one per line.
        Assert.Equal(book!.Rows.Count, book.Rows.Select(r => r.JournalEntryId).Distinct().Count());

        // Our voucher shows up with its type, amount and ledgers.
        var mine = Assert.Single(book.Rows, r => r.JournalEntryId == contra!.JournalEntryId);
        Assert.Equal("Contra", mine.VoucherType);
        Assert.Equal(750m, mine.Debit);
        Assert.Equal(mine.Debit, mine.Credit);       // a voucher is balanced
        Assert.Contains("Cash", mine.Accounts);
        Assert.Contains("Bank", mine.Accounts);

        // Every posted voucher balances, so the register's totals agree.
        Assert.Equal(book.Rows.Sum(r => r.Debit), book.Rows.Sum(r => r.Credit));

        // The type filter narrows to that voucher type only.
        var contrasOnly = await Client.GetJsonAsync<DayBookDto>(
            $"/api/reports/day-book?fromDate={today:yyyy-MM-dd}&toDate={today:yyyy-MM-dd}&voucherType=Contra");
        Assert.NotNull(contrasOnly);
        Assert.NotEmpty(contrasOnly!.Rows);
        Assert.All(contrasOnly.Rows, r => Assert.Equal("Contra", r.VoucherType));
        Assert.Contains(contrasOnly.Rows, r => r.JournalEntryId == contra!.JournalEntryId);
    }
}
