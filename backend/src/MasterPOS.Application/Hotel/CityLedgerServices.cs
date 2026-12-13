using MasterPOS.Application.Common;
using MasterPOS.Domain.Common;
using MasterPOS.Domain.Hotel;
using MasterPOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MasterPOS.Application.Hotel;

/// <summary>City ledger — the corporate-account side of "Credit to company":
/// every Company-mode folio payment charges a party, every receipt against
/// that party pays it down, and the screen shows who owes what.</summary>
public interface IHotelCityLedgerService
{
    /// <summary>Every party with city-ledger activity, most-owed first.</summary>
    Task<IReadOnlyList<CityLedgerRowDto>> ListAsync(CancellationToken ct = default);

    /// <summary>One party's ledger: charged payments and receipts, newest first.</summary>
    Task<IReadOnlyList<CityLedgerEntryDto>> EntriesAsync(Guid partyId, CancellationToken ct = default);

    /// <summary>Records money actually received against a party's account.</summary>
    Task<CityLedgerRowDto> AddReceiptAsync(Guid partyId, AddCityLedgerReceiptRequest request, CancellationToken ct = default);
}

/// <summary>Money received against a corporate account (Cash/Bank/… — never
/// Company mode, which would cancel itself out).</summary>
public class AddCityLedgerReceiptRequest
{
    public decimal Amount { get; set; }
    public string PaymentMode { get; set; } = "Cash";
    public string? Reference { get; set; }
    public string? Notes { get; set; }
}

/// <summary>One corporate account's position: what has been charged to it
/// (Company-mode bill payments), what has been received, and the difference.</summary>
public record CityLedgerRowDto(Guid PartyId, string PartyName, decimal Charged, decimal Received, decimal Outstanding);

/// <summary>One line of a party's ledger.</summary>
/// <param name="Kind">"Charged" (a bill payment) or "Received" (a receipt).</param>
public record CityLedgerEntryDto(DateTime AtUtc, string Kind, decimal Amount, string? PaymentMode, string? Reference, string? RoomNumber);

public class HotelCityLedgerService : IHotelCityLedgerService
{
    private const decimal Tolerance = 0.009m;

    private readonly MasterPosDbContext _db;
    private readonly ICurrentUserContext _currentUser;

    public HotelCityLedgerService(MasterPosDbContext db, ICurrentUserContext currentUser)
    {
        _db = db;
        _currentUser = currentUser;
    }

    public async Task<IReadOnlyList<CityLedgerRowDto>> ListAsync(CancellationToken ct = default)
    {
        var charged = await _db.FolioPayments
            .Where(p => p.CompanyId == _currentUser.CompanyId && !p.IsDeleted
                && p.PaymentMode == FolioPaymentMode.Company && p.CompanyPartyId != null)
            .GroupBy(p => p.CompanyPartyId!.Value)
            .Select(g => new { PartyId = g.Key, Amount = g.Sum(p => p.Amount) })
            .ToListAsync(ct);
        var received = await _db.CityLedgerReceipts
            .Where(r => r.CompanyId == _currentUser.CompanyId && !r.IsDeleted)
            .GroupBy(r => r.PartyId)
            .Select(g => new { PartyId = g.Key, Amount = g.Sum(r => r.Amount) })
            .ToListAsync(ct);

        var ids = charged.Select(x => x.PartyId).Union(received.Select(x => x.PartyId)).Distinct().ToList();
        if (ids.Count == 0) return Array.Empty<CityLedgerRowDto>();

        // Deliberately NOT filtered on IsDeleted: a removed company's debt must
        // stay visible until it is settled.
        var parties = await _db.Parties
            .Where(p => ids.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, p => p.Name, ct);

        return ids
            .Select(id =>
            {
                var c = charged.FirstOrDefault(x => x.PartyId == id)?.Amount ?? 0m;
                var r = received.FirstOrDefault(x => x.PartyId == id)?.Amount ?? 0m;
                var name = parties.TryGetValue(id, out var n) ? n : "(removed company)";
                return new CityLedgerRowDto(id, name, c, r, c - r);
            })
            .OrderByDescending(r => r.Outstanding)
            .ThenBy(r => r.PartyName)
            .ToList();
    }

    public async Task<IReadOnlyList<CityLedgerEntryDto>> EntriesAsync(Guid partyId, CancellationToken ct = default)
    {
        var payments = await _db.FolioPayments
            .Where(p => p.CompanyId == _currentUser.CompanyId && !p.IsDeleted
                && p.PaymentMode == FolioPaymentMode.Company && p.CompanyPartyId == partyId)
            .Select(p => new { p.ReceivedAtUtc, p.Amount, Mode = p.PaymentMode.ToString(), p.Reference, p.FolioId })
            .ToListAsync(ct);

        var folioIds = payments.Select(p => p.FolioId).Distinct().ToList();
        var rooms = folioIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await _db.Folios
                .Where(f => folioIds.Contains(f.Id))
                .ToDictionaryAsync(f => f.Id, f => f.RoomNumber, ct);

        var receipts = await _db.CityLedgerReceipts
            .Where(r => r.CompanyId == _currentUser.CompanyId && !r.IsDeleted && r.PartyId == partyId)
            .Select(r => new { r.ReceivedAtUtc, r.Amount, Mode = r.PaymentMode.ToString(), r.Reference })
            .ToListAsync(ct);

        var entries = payments.Select(p => new CityLedgerEntryDto(
                p.ReceivedAtUtc, "Charged", p.Amount, p.Mode, p.Reference,
                rooms.TryGetValue(p.FolioId, out var room) ? room : null))
            .Concat(receipts.Select(r => new CityLedgerEntryDto(
                r.ReceivedAtUtc, "Received", r.Amount, r.Mode, r.Reference, null)))
            .OrderByDescending(e => e.AtUtc)
            .ToList();
        return entries;
    }

    public async Task<CityLedgerRowDto> AddReceiptAsync(Guid partyId, AddCityLedgerReceiptRequest request, CancellationToken ct = default)
    {
        if (request.Amount <= 0m)
            throw new AppException("Amount must be greater than zero.");
        var mode = HotelEnum.Parse<FolioPaymentMode>(request.PaymentMode, "payment mode");
        if (mode == FolioPaymentMode.Company)
            throw new AppException("A receipt cannot be taken in Company mode.");
        var partyExists = await _db.Parties.AnyAsync(
            p => p.Id == partyId && p.CompanyId == _currentUser.CompanyId && !p.IsDeleted, ct);
        if (!partyExists) throw new AppException("Company not found.");

        var charged = await _db.FolioPayments
            .Where(p => p.CompanyId == _currentUser.CompanyId && !p.IsDeleted
                && p.PaymentMode == FolioPaymentMode.Company && p.CompanyPartyId == partyId)
            .SumAsync(p => (decimal?)p.Amount, ct) ?? 0m;
        var received = await _db.CityLedgerReceipts
            .Where(r => r.CompanyId == _currentUser.CompanyId && !r.IsDeleted && r.PartyId == partyId)
            .SumAsync(r => (decimal?)r.Amount, ct) ?? 0m;
        var outstanding = charged - received;
        if (request.Amount > outstanding + Tolerance)
            throw new AppException($"Amount exceeds the outstanding balance of {outstanding:0.00}.");

        _db.CityLedgerReceipts.Add(new CityLedgerReceipt
        {
            Id = Guid.NewGuid(),
            CompanyId = _currentUser.CompanyId,
            PartyId = partyId,
            Amount = request.Amount,
            PaymentMode = mode,
            Reference = string.IsNullOrWhiteSpace(request.Reference) ? null : request.Reference.Trim(),
            Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim(),
            ReceivedAtUtc = DateTime.UtcNow,
        });
        await _db.SaveChangesAsync(ct);

        var name = await _db.Parties.Where(p => p.Id == partyId).Select(p => p.Name).FirstOrDefaultAsync(ct) ?? "(removed company)";
        return new CityLedgerRowDto(partyId, name, charged, received + request.Amount, outstanding - request.Amount);
    }
}
