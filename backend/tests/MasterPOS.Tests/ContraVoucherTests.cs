using System.Net;
using MasterPOS.Application.Accounting;
using MasterPOS.Domain.Accounting;
using MasterPOS.Domain.Common;
using MasterPOS.Infrastructure.Persistence;
using MasterPOS.Tests.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MasterPOS.Tests;

/// <summary>Contra vouchers (Tally F6) — the missing "money moved from the
/// till to the bank" voucher. Two properties matter and both are pinned here:
/// it moves ONLY between the company's own asset ledgers, and it posts as a
/// first-class journal of its own voucher type so the register, Day Book and
/// Trial Balance all name it correctly.</summary>
[Collection(ApiCollection.Name)]
public class ContraVoucherTests(ApiTestFixture fixture)
{
    private HttpClient Client => fixture.AdminClient;

    private async Task<(Guid CashId, Guid BankId, Guid RentId, Guid GroupId)> LedgersAsync()
    {
        var accounts = await Client.GetJsonAsync<List<ChartOfAccountDto>>("/api/accounting/chart-of-accounts");
        var cash = Assert.Single(accounts!, a => a.Name == "Cash");
        var bank = Assert.Single(accounts!, a => a.Name == "Bank");
        var rent = Assert.Single(accounts!, a => a.Name == "Rent");
        var group = Assert.Single(accounts!, a => a.Name == "Current Assets");
        return (cash.Id, bank.Id, rent.Id, group.Id);
    }

    private async Task<int> ContraCountAsync()
    {
        using var scope = fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MasterPosDbContext>();
        return await db.JournalEntries.CountAsync(e => e.VoucherType == VoucherTypes.Contra);
    }

    [Fact]
    public async Task A_contra_moves_money_from_cash_to_bank_as_one_balanced_journal()
    {
        var (cash, bank, _, _) = await LedgersAsync();
        var date = DateOnly.FromDateTime(DateTime.UtcNow);

        var contra = await (await Client.PostJsonAsync("/api/accounting/contras",
            new CreateContraRequest(date, cash, bank, 1500m, "day's deposit")))
            .ReadAsAsync<ContraDto>();

        Assert.Equal("Cash", contra!.FromAccountName);
        Assert.Equal("Bank", contra.ToAccountName);
        Assert.Equal(1500m, contra.Amount);

        using var scope = fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MasterPosDbContext>();
        var entry = await db.JournalEntries
            .Include(e => e.Lines).ThenInclude(l => l.Account)
            .SingleAsync(e => e.Id == contra.JournalEntryId);

        Assert.Equal(VoucherTypes.Contra, entry.VoucherType);
        Assert.Equal(DocumentStatus.Posted, entry.Status);
        Assert.Equal(date, entry.EntryDate);

        var debit = Assert.Single(entry.Lines, l => l.DebitAmount > 0m);
        Assert.Equal("Bank", debit.Account.Name);
        Assert.Equal(1500m, debit.DebitAmount);

        var credit = Assert.Single(entry.Lines, l => l.CreditAmount > 0m);
        Assert.Equal("Cash", credit.Account.Name);
        Assert.Equal(1500m, credit.CreditAmount);

        Assert.Equal(entry.Lines.Sum(l => l.DebitAmount), entry.Lines.Sum(l => l.CreditAmount));

        // It turns up in the recent list under the shared JE- numbering space.
        var list = await Client.GetJsonAsync<List<ContraDto>>("/api/accounting/contras?count=10");
        Assert.Contains(list!, c => c.JournalNumber == contra.JournalNumber);
    }

    [Fact]
    public async Task A_contra_refuses_anything_that_is_not_a_transfer_between_its_own_ledgers()
    {
        var (cash, bank, rent, group) = await LedgersAsync();
        var date = DateOnly.FromDateTime(DateTime.UtcNow);
        var before = await ContraCountAsync();

        // Same ledger twice — that moves nothing.
        Assert.Equal(HttpStatusCode.BadRequest, (await Client.PostJsonAsync("/api/accounting/contras",
            new CreateContraRequest(date, cash, cash, 500m, null))).StatusCode);

        // An expense ledger — this would be a mis-filed expense, not a contra.
        Assert.Equal(HttpStatusCode.BadRequest, (await Client.PostJsonAsync("/api/accounting/contras",
            new CreateContraRequest(date, rent, bank, 500m, null))).StatusCode);

        // A group rather than a ledger.
        Assert.Equal(HttpStatusCode.BadRequest, (await Client.PostJsonAsync("/api/accounting/contras",
            new CreateContraRequest(date, group, bank, 500m, null))).StatusCode);

        // Nothing to move.
        Assert.Equal(HttpStatusCode.BadRequest, (await Client.PostJsonAsync("/api/accounting/contras",
            new CreateContraRequest(date, cash, bank, 0m, null))).StatusCode);

        // Every rejection left the books untouched — no journal, no voucher.
        Assert.Equal(before, await ContraCountAsync());
    }
}
