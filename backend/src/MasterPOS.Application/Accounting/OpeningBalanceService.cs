using System.Text.RegularExpressions;
using MasterPOS.Application.Common;
using MasterPOS.Domain.Accounting;
using MasterPOS.Domain.Common;
using MasterPOS.Domain.Core;
using MasterPOS.Domain.Sales;
using MasterPOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MasterPOS.Application.Accounting;

public class OpeningBalanceService : IOpeningBalanceService
{
    /// <summary>Voucher sequence key + prefix — "OP-3-83/84", numbered per
    /// fiscal year exactly like OpeningStock's "OS-" sequence.</summary>
    private const string NumberPrefix = "OP";

    private readonly MasterPosDbContext _db;
    private readonly ICurrentUserContext _currentUser;

    public OpeningBalanceService(MasterPosDbContext db, ICurrentUserContext currentUser)
    {
        _db = db;
        _currentUser = currentUser;
    }

    public async Task<OpeningBalanceDto> CreateAsync(UpsertOpeningBalanceRequest request, CancellationToken ct = default)
    {
        var balanceType = await ValidateAsync(request, ct);
        var balance = new OpeningBalance
        {
            CompanyId = _currentUser.CompanyId,
            // A legacy single-row entry is its own one-line voucher. Numbered
            // company-wide (no fiscal year) so this path never depends on a
            // FiscalYears row existing — same OP- space, format "OP-7".
            VoucherNumber = await GenerateUngroupedNumberAsync(ct),
            PartyId = request.PartyId,
            AccountId = request.AccountId,
            Amount = request.Amount,
            BalanceType = balanceType,
            AsOfDate = request.AsOfDate,
        };
        _db.OpeningBalances.Add(balance);
        await _db.SaveChangesAsync(ct);
        return ToDto(await GetOwnedAsync(balance.Id, ct));
    }

    public async Task<OpeningBalanceDto> UpdateAsync(Guid id, UpsertOpeningBalanceRequest request, CancellationToken ct = default)
    {
        var balanceType = await ValidateAsync(request, ct);
        var balance = await GetOwnedAsync(id, ct);
        balance.PartyId = request.PartyId;
        balance.AccountId = request.AccountId;
        balance.Amount = request.Amount;
        balance.BalanceType = balanceType;
        balance.AsOfDate = request.AsOfDate;
        await _db.SaveChangesAsync(ct);
        return ToDto(await GetOwnedAsync(id, ct));
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var balance = await GetOwnedAsync(id, ct);
        balance.IsDeleted = true;
        await _db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<OpeningBalanceDto>> ListAsync(CancellationToken ct = default)
    {
        var balances = await _db.OpeningBalances
            .Include(b => b.Party)
            .Include(b => b.Account)
            .Where(b => b.CompanyId == _currentUser.CompanyId && !b.IsDeleted)
            .OrderByDescending(b => b.AsOfDate)
            .ToListAsync(ct);
        return balances.Select(ToDto).ToList();
    }

    // ---- vouchers (many lines under one OP- number) ----

    public async Task<NextOpeningBalanceNumberDto> GetNextNumberAsync(DateOnly asOfDate, CancellationToken ct = default)
    {
        var fy = await FiscalYearResolver.ResolveAsync(_db, _currentUser.CompanyId, asOfDate, ct);
        var counter = await ResolveCounterAsync(fy, ct);
        return new NextOpeningBalanceNumberDto($"OP-{counter.LastSerial + 1}-{fy.Label}");
    }

    public async Task<OpeningBalanceVoucherDto> CreateVoucherAsync(CreateOpeningBalanceVoucherRequest request, CancellationToken ct = default)
    {
        if (request.Lines is null || request.Lines.Count == 0)
            throw new AppException("Add at least one line to the opening balance voucher.");
        if (request.Narration is { Length: > 500 })
            throw new AppException("Narration can't be longer than 500 characters.");
        if (request.Lines.GroupBy(TargetKey).Any(g => g.Count() > 1))
            throw new AppException("A party or account appears more than once on this voucher.");

        var validated = new List<(CreateOpeningBalanceVoucherLineRequest Line, BalanceType Type)>();
        foreach (var line in request.Lines)
        {
            var type = await ValidateAsync(
                new UpsertOpeningBalanceRequest(line.PartyId, line.AccountId, line.Amount, line.BalanceType, request.AsOfDate), ct);
            validated.Add((line, type));
        }

        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        var fy = await FiscalYearResolver.ResolveAsync(_db, _currentUser.CompanyId, request.AsOfDate, ct);
        var voucherNumber = await GenerateNumberAsync(fy, ct);
        var narration = string.IsNullOrWhiteSpace(request.Narration) ? null : request.Narration.Trim();

        foreach (var (line, type) in validated)
        {
            _db.OpeningBalances.Add(new OpeningBalance
            {
                CompanyId = _currentUser.CompanyId,
                VoucherNumber = voucherNumber,
                PartyId = line.PartyId,
                AccountId = line.AccountId,
                Amount = line.Amount,
                BalanceType = type,
                AsOfDate = request.AsOfDate,
                Narration = narration,
            });
        }
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return await GetVoucherAsync(voucherNumber, ct);
    }

    public async Task<IReadOnlyList<OpeningBalanceVoucherSummaryDto>> ListVouchersAsync(CancellationToken ct = default)
    {
        var groups = await _db.OpeningBalances
            .Where(b => b.CompanyId == _currentUser.CompanyId && !b.IsDeleted)
            .GroupBy(b => b.VoucherNumber)
            .Select(g => new
            {
                VoucherNumber = g.Key,
                AsOfDate = g.Min(b => b.AsOfDate),
                Narration = g.Where(b => b.Narration != null).Select(b => b.Narration).FirstOrDefault(),
                LineCount = g.Count(),
                TotalDebit = g.Where(b => b.BalanceType == BalanceType.Dr).Sum(b => b.Amount),
                TotalCredit = g.Where(b => b.BalanceType == BalanceType.Cr).Sum(b => b.Amount),
            })
            .ToListAsync(ct);

        return groups
            .OrderByDescending(g => g.AsOfDate)
            .ThenByDescending(g => g.VoucherNumber)
            .Select(g => new OpeningBalanceVoucherSummaryDto(
                g.VoucherNumber, g.AsOfDate, g.Narration, g.LineCount, g.TotalDebit, g.TotalCredit))
            .ToList();
    }

    public async Task<OpeningBalanceVoucherDto> GetVoucherAsync(string voucherNumber, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(voucherNumber))
            throw new AppException("Voucher number is required.");

        var lines = await _db.OpeningBalances
            .Include(b => b.Party)
            .Include(b => b.Account)
            .Where(b => b.CompanyId == _currentUser.CompanyId && !b.IsDeleted && b.VoucherNumber == voucherNumber)
            .ToListAsync(ct);
        if (lines.Count == 0)
            throw new AppException("Opening balance voucher not found.");

        // Parties first, then accounts, each by name — a stable display order
        // (the rows are inserted in one SaveChanges, so CreatedAtUtc ties).
        var ordered = lines
            .OrderBy(b => b.PartyId is null ? 1 : 0)
            .ThenBy(b => b.Party?.Name ?? b.Account?.Name ?? string.Empty)
            .ToList();

        return new OpeningBalanceVoucherDto(
            voucherNumber,
            ordered.Min(b => b.AsOfDate),
            ordered.Select(b => b.Narration).FirstOrDefault(n => n != null),
            ordered.Where(b => b.BalanceType == BalanceType.Dr).Sum(b => b.Amount),
            ordered.Where(b => b.BalanceType == BalanceType.Cr).Sum(b => b.Amount),
            ordered.Select(b => new OpeningBalanceVoucherLineDto(
                b.Id, b.PartyId, b.Party?.Name, b.AccountId, b.Account?.Name,
                b.Amount, b.BalanceType.ToString()))
            .ToList());
    }

    public async Task DeleteVoucherAsync(string voucherNumber, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(voucherNumber))
            throw new AppException("Voucher number is required.");

        var lines = await _db.OpeningBalances
            .Where(b => b.CompanyId == _currentUser.CompanyId && !b.IsDeleted && b.VoucherNumber == voucherNumber)
            .ToListAsync(ct);
        if (lines.Count == 0)
            throw new AppException("Opening balance voucher not found.");

        foreach (var line in lines)
            line.IsDeleted = true;
        await _db.SaveChangesAsync(ct);
    }

    /// <summary>Exactly-one-target key used to reject a duplicate party/account
    /// on the same voucher.</summary>
    private static string TargetKey(CreateOpeningBalanceVoucherLineRequest line)
        => $"{(line.PartyId is null ? 'A' : 'P')}:{line.PartyId ?? line.AccountId}";

    // ---- OP- numbering (mirrors OpeningStock's OS- sequence) ----

    /// <summary>Finds (or creates on demand) the per-company, per-fiscal-year
    /// "OP" counter and repairs it first whenever it has drifted behind the
    /// highest OP- serial actually on file for that year — so a row imported
    /// or written by an older build can never cause a duplicate number.</summary>
    private async Task<BillSerialCounter> ResolveCounterAsync(FiscalYear fy, CancellationToken ct)
    {
        var companyId = _currentUser.CompanyId;
        var existing = await _db.OpeningBalances
            .Where(b => b.CompanyId == companyId && !b.IsDeleted
                && b.VoucherNumber.StartsWith(NumberPrefix + "-")
                && b.AsOfDate >= fy.StartDate && b.AsOfDate <= fy.EndDate)
            .Select(b => b.VoucherNumber)
            .ToListAsync(ct);
        var highest = existing.Select(ParseSerial).DefaultIfEmpty(0).Max();

        var counter = await _db.BillSerialCounters
            .SingleOrDefaultAsync(c => c.CompanyId == companyId && c.Key == NumberPrefix && c.FiscalYearId == fy.Id && !c.IsDeleted, ct);
        if (counter is null)
        {
            counter = new BillSerialCounter { CompanyId = companyId, Key = NumberPrefix, FiscalYearId = fy.Id, LastSerial = highest };
            _db.BillSerialCounters.Add(counter);
            await _db.SaveChangesAsync(ct);
        }
        else if (counter.LastSerial < highest)
        {
            counter.LastSerial = highest;
            await _db.SaveChangesAsync(ct);
        }

        return counter;
    }

    /// <summary>Advances the counter and returns the next voucher number
    /// ("OP-3-83/84"). Call inside the creating transaction.</summary>
    private async Task<string> GenerateNumberAsync(FiscalYear fy, CancellationToken ct)
    {
        var counter = await ResolveCounterAsync(fy, ct);
        counter.LastSerial += 1;
        await _db.SaveChangesAsync(ct);
        return $"OP-{counter.LastSerial}-{fy.Label}";
    }

    /// <summary>Numbers a legacy single-row entry "OP-{n}" from a company-wide
    /// scan — no fiscal-year dependency, never collides with the labelled
    /// "OP-{n}-{fy}" numbers the voucher path issues.</summary>
    private async Task<string> GenerateUngroupedNumberAsync(CancellationToken ct)
    {
        var existing = await _db.OpeningBalances
            .Where(b => b.CompanyId == _currentUser.CompanyId && !b.IsDeleted
                && b.VoucherNumber.StartsWith(NumberPrefix + "-"))
            .Select(b => b.VoucherNumber)
            .ToListAsync(ct);
        var highest = existing.Select(ParseSerial).DefaultIfEmpty(0).Max();
        return $"{NumberPrefix}-{highest + 1}";
    }

    /// <summary>Parses "OP-3" / "OP-3-83/84" down to its serial.</summary>
    private static int ParseSerial(string number)
    {
        var m = Regex.Match(number, @"^OP-(\d+)(?:-\d{2}/\d{2})?$");
        return m.Success && int.TryParse(m.Groups[1].Value, out var serial) ? serial : 0;
    }

    private async Task<BalanceType> ValidateAsync(UpsertOpeningBalanceRequest request, CancellationToken ct)
    {
        if ((request.PartyId is null) == (request.AccountId is null))
            throw new AppException("Set exactly one of Party or Account, not both or neither.");
        if (request.Amount <= 0)
            throw new AppException("Amount must be greater than zero.");
        if (!Enum.TryParse<BalanceType>(request.BalanceType, ignoreCase: true, out var balanceType))
            throw new AppException($"Unknown balance type '{request.BalanceType}'.");

        if (request.PartyId is { } partyId
            && !await _db.Parties.AnyAsync(p => p.Id == partyId && p.CompanyId == _currentUser.CompanyId && !p.IsDeleted, ct))
            throw new AppException("The selected party does not exist.");
        if (request.AccountId is { } accountId
            && !await _db.ChartOfAccounts.AnyAsync(a => a.Id == accountId && a.CompanyId == _currentUser.CompanyId && !a.IsDeleted, ct))
            throw new AppException("The selected account does not exist.");

        return balanceType;
    }

    private async Task<OpeningBalance> GetOwnedAsync(Guid id, CancellationToken ct)
    {
        var balance = await _db.OpeningBalances
            .Include(b => b.Party)
            .Include(b => b.Account)
            .SingleOrDefaultAsync(b => b.Id == id && b.CompanyId == _currentUser.CompanyId && !b.IsDeleted, ct);
        return balance ?? throw new AppException("Opening balance not found.");
    }

    private static OpeningBalanceDto ToDto(OpeningBalance b) => new(
        b.Id, b.PartyId, b.Party?.Name, b.AccountId, b.Account?.Name, b.Amount, b.BalanceType.ToString(), b.AsOfDate);
}
