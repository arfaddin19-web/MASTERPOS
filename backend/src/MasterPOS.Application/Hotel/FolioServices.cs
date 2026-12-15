using MasterPOS.Application.Common;
using MasterPOS.Application.Masters;
using MasterPOS.Domain.Common;
using MasterPOS.Domain.Hotel;
using MasterPOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MasterPOS.Application.Hotel;

/// <summary>Hotel / HMS — guest folios (the running bill of a stay): post
/// charges, take payments, read the bill and settle + check out.</summary>
public interface IHotelFolioService
{
    Task<IReadOnlyList<FolioSummaryDto>> ListAsync(string? status = null, CancellationToken ct = default);
    Task<FolioDto> GetAsync(Guid folioId, CancellationToken ct = default);
    Task<FolioDto> GetOrCreateForStayAsync(Guid stayId, CancellationToken ct = default);
    Task<FolioDto> PostChargeAsync(Guid folioId, PostFolioChargeRequest request, CancellationToken ct = default);
    Task<FolioDto> AddPaymentAsync(Guid folioId, AddFolioPaymentRequest request, CancellationToken ct = default);
    Task<FolioDto> SettleAsync(Guid folioId, SettleFolioRequest request, CancellationToken ct = default);

    // ---- Master folio (shared group bill, parked item decided 12/15/2026) --
    Task<IReadOnlyList<MasterFolioDto>> ListMastersAsync(CancellationToken ct = default);
    Task<MasterFolioDetailDto> GetMasterAsync(Guid id, CancellationToken ct = default);
    Task<MasterFolioDetailDto> CreateMasterAsync(CreateMasterFolioRequest request, CancellationToken ct = default);
    Task<MasterFolioDetailDto> UpdateMasterAsync(Guid id, UpdateMasterFolioRequest request, CancellationToken ct = default);
    Task<MasterFolioDetailDto> LinkFolioAsync(Guid masterId, Guid folioId, CancellationToken ct = default);
    Task<MasterFolioDetailDto> UnlinkFolioAsync(Guid masterId, Guid folioId, CancellationToken ct = default);

    /// <summary>One tender for the whole group: applied to the open members
    /// in room order — a member whose share is covered settles immediately,
    /// the rest take partial payments until the money runs out (any surplus
    /// is NEVER recorded, exactly like a single-bill overpayment).</summary>
    Task<MasterFolioDetailDto> SettleMasterAsync(Guid masterId, SettleMasterFolioRequest request, CancellationToken ct = default);

    /// <summary>Corrections. Each one posts the OPPOSITE row rather than
    /// deleting history — a voided charge becomes a negative charge linked by
    /// <see cref="FolioCharge.SourceChargeId"/>, a refunded payment a negative
    /// payment linked by <see cref="FolioPayment.RefundOfPaymentId"/> — so the
    /// audit trail, the printed bill and the revenue reports keep both sides.</summary>
    Task<FolioDto> VoidChargeAsync(Guid folioId, Guid chargeId, string reason, CancellationToken ct = default);
    Task<FolioDto> RefundPaymentAsync(Guid folioId, Guid paymentId, string reason, CancellationToken ct = default);
    Task<FolioDto> VoidAsync(Guid folioId, string reason, CancellationToken ct = default);

    /// <summary>Pays back a bill's EXCESS credit (paid &gt; charged) with a
    /// linked negative payment — reason mandatory, tender chosen by the caller
    /// (review D4). Only while the folio is open; a settled bill is closed.</summary>
    Task<FolioDto> RefundExcessAsync(Guid folioId, string reason, string? paymentMode, Guid? companyPartyId, CancellationToken ct = default);

    /// <summary>Posts the room-night charges for every in-house folio up to and
    /// including the business date being closed. Idempotent per night; called
    /// by the night audit. Returns how many room-night charges were added.</summary>
    Task<int> PostRoomChargesAsync(DateOnly businessDate, CancellationToken ct = default);
}

/// <summary>Hotel billing: the company's service charge, posted as a REAL
/// charge line on a folio. Called from settle, check-out and refund-excess so
/// every balance computation, the printed bill and the revenue reports see the
/// same number with no special case. Recalculated each time: if the base (or
/// the %) moved, the old line is offset with a linked reversal and the fresh
/// one posted — corrections never delete. No-op when the company has no
/// service charge or the bill's net is ≤ 0. Static (not a service) so both
/// HotelFolioService and HotelFrontDeskService can share it without a
/// circular DI dependency.</summary>
internal static class HotelBilling
{
    public static async Task EnsureServiceChargeAsync(MasterPosDbContext db, ICurrentUserContext currentUser, Guid folioId, CancellationToken ct)
    {
        var pct = await db.Companies
            .Where(c => c.Id == currentUser.CompanyId)
            .Select(c => (decimal?)c.ServiceChargePercent)
            .SingleOrDefaultAsync(ct) ?? 0m;
        if (pct <= 0m) return;

        const string marker = "Service charge (";
        var charges = await db.FolioCharges.Where(c => c.FolioId == folioId && !c.IsDeleted).ToListAsync(ct);
        var existing = charges
            .Where(c => c.ChargeType == FolioChargeType.Service
                && c.Description != null && c.Description.StartsWith(marker, StringComparison.Ordinal))
            .ToList();
        var baseCharged = charges.Sum(c => c.Amount) - existing.Sum(c => c.Amount);
        var expected = baseCharged > 0m ? Math.Round(baseCharged * pct / 100m, 2) : 0m;
        if (existing.Sum(c => c.Amount) == expected) return;

        foreach (var line in existing)
        {
            var reversal = $"Reversal — {line.Description}";
            db.FolioCharges.Add(new FolioCharge
            {
                Id = Guid.NewGuid(),
                CompanyId = currentUser.CompanyId,
                FolioId = folioId,
                ChargeType = FolioChargeType.Service,
                Description = reversal.Length <= 250 ? reversal : reversal[..250],
                Quantity = line.Quantity,
                UnitPrice = -line.UnitPrice,
                Amount = -line.Amount,
                BusinessDate = line.BusinessDate,
                SourceChargeId = line.Id,
                PostedAtUtc = DateTime.UtcNow,
            });
        }
        if (expected > 0m)
        {
            db.FolioCharges.Add(new FolioCharge
            {
                Id = Guid.NewGuid(),
                CompanyId = currentUser.CompanyId,
                FolioId = folioId,
                ChargeType = FolioChargeType.Service,
                Description = $"Service charge ({pct:0.##}%)",
                Quantity = 1m,
                UnitPrice = expected,
                Amount = expected,
                PostedAtUtc = DateTime.UtcNow,
            });
        }
        await db.SaveChangesAsync(ct);
    }
}

public class HotelFolioService : IHotelFolioService
{
    private const decimal Tolerance = 0.009m;

    private readonly MasterPosDbContext _db;
    private readonly ICurrentUserContext _currentUser;
    private readonly IHotelFrontDeskService _frontDesk;
    private readonly ILoyaltySettingsService _loyaltySettings;
    private readonly IAuditLogger _auditLogger;

    public HotelFolioService(MasterPosDbContext db, ICurrentUserContext currentUser, IHotelFrontDeskService frontDesk,
        ILoyaltySettingsService loyaltySettings, IAuditLogger auditLogger)
    {
        _db = db;
        _currentUser = currentUser;
        _frontDesk = frontDesk;
        _loyaltySettings = loyaltySettings;
        _auditLogger = auditLogger;
    }

    public async Task<IReadOnlyList<FolioSummaryDto>> ListAsync(string? status = null, CancellationToken ct = default)
    {
        var q = _db.Folios.Where(f => f.CompanyId == _currentUser.CompanyId && !f.IsDeleted);
        if (string.Equals(status, "All", StringComparison.OrdinalIgnoreCase))
        {
            // The whole history (settled and voided included) — the Guest Bills
            // screen's "All" filter; nothing is excluded.
        }
        else if (!string.IsNullOrWhiteSpace(status))
        {
            var wanted = HotelEnum.Parse<FolioStatus>(status, "status");
            q = q.Where(f => f.Status == wanted);
        }
        else
        {
            q = q.Where(f => f.Status == FolioStatus.Open);
        }

        var rows = await q.OrderByDescending(f => f.OpenedAtUtc).Take(500).ToListAsync(ct);
        var ids = rows.Select(f => f.Id).ToList();

        var charges = await _db.FolioCharges.Where(c => ids.Contains(c.FolioId) && !c.IsDeleted)
            .GroupBy(c => c.FolioId).Select(g => new { g.Key, Total = g.Sum(c => c.Amount) })
            .ToDictionaryAsync(x => x.Key, x => x.Total, ct);
        var payments = await _db.FolioPayments.Where(p => ids.Contains(p.FolioId) && !p.IsDeleted)
            .GroupBy(p => p.FolioId).Select(g => new { g.Key, Total = g.Sum(p => p.Amount) })
            .ToDictionaryAsync(x => x.Key, x => x.Total, ct);

        return rows.Select(f =>
        {
            var charged = charges.GetValueOrDefault(f.Id);
            var paid = f.AdvanceAmount + payments.GetValueOrDefault(f.Id);
            return new FolioSummaryDto
            {
                Id = f.Id,
                RoomStayId = f.RoomStayId,
                RoomNumber = f.RoomNumber,
                GuestName = f.GuestName,
                Status = f.Status.ToString(),
                MasterFolioId = f.MasterFolioId,
                TotalCharges = charged,
                TotalPaid = paid,
                Balance = charged - paid,
                OpenedAtUtc = f.OpenedAtUtc,
            };
        }).ToList();
    }

    public async Task<FolioDto> GetAsync(Guid folioId, CancellationToken ct = default)
    {
        await OwnedAsync(folioId, ct);
        return await BuildDtoAsync(folioId, ct);
    }

    public async Task<FolioDto> GetOrCreateForStayAsync(Guid stayId, CancellationToken ct = default)
    {
        var stay = await _db.RoomStays.FirstOrDefaultAsync(st => st.Id == stayId && st.CompanyId == _currentUser.CompanyId && !st.IsDeleted, ct)
            ?? throw new AppException("Stay not found.");
        var folio = await EnsureFolioAsync(stay, ct);
        return await BuildDtoAsync(folio.Id, ct);
    }

    public async Task<FolioDto> PostChargeAsync(Guid folioId, PostFolioChargeRequest request, CancellationToken ct = default)
    {
        var folio = await OwnedAsync(folioId, ct);
        if (folio.Status != FolioStatus.Open) throw new AppException("This folio is closed.");
        if (request.Quantity <= 0) throw new AppException("Quantity must be greater than zero.");
        if (request.UnitPrice < 0) throw new AppException("Unit price cannot be negative.");

        var type = string.IsNullOrWhiteSpace(request.ChargeType)
            ? FolioChargeType.Other
            : HotelEnum.Parse<FolioChargeType>(request.ChargeType, "charge type");

        DateOnly? businessDate = null;
        if (!string.IsNullOrWhiteSpace(request.BusinessDate))
        {
            if (!DateOnly.TryParse(request.BusinessDate, out var parsed)) throw new AppException("Invalid business date.");
            businessDate = parsed;
        }

        _db.FolioCharges.Add(new FolioCharge
        {
            Id = Guid.NewGuid(),
            CompanyId = _currentUser.CompanyId,
            FolioId = folio.Id,
            ChargeType = type,
            Description = string.IsNullOrWhiteSpace(request.Description) ? type.ToString() : request.Description.Trim(),
            Quantity = request.Quantity,
            UnitPrice = request.UnitPrice,
            Amount = Math.Round(request.Quantity * request.UnitPrice, 2),
            BusinessDate = businessDate,
            SourceOrderId = request.SourceOrderId,
            PostedAtUtc = DateTime.UtcNow,
        });
        await _db.SaveChangesAsync(ct);
        return await BuildDtoAsync(folio.Id, ct);
    }

    /// <summary>Guests earn loyalty on what they actually pay, at the company's
    /// DEFAULT (Silver) earn rate — a hotel guest carries no membership grade,
    /// so the POS scheme's base tier is the rate that applies, and a scheme
    /// with a zero rate disables earning entirely. Only positive tenders reach
    /// this (refunds are negative and never accrue).</summary>
    private async Task AccrueLoyaltyAsync(Folio folio, decimal amount, CancellationToken ct)
    {
        if (amount <= 0) return;

        var scheme = await _loyaltySettings.GetAsync(ct);
        var earnRate = scheme.SilverEarnRate;
        if (earnRate <= 0m) return;

        var guest = await _db.Guests.FirstOrDefaultAsync(
            g => g.Id == folio.GuestId && g.CompanyId == _currentUser.CompanyId && !g.IsDeleted, ct);
        if (guest is null) return;

        var points = Math.Round(amount / earnRate, 2, MidpointRounding.AwayFromZero);
        if (points <= 0m) return;

        guest.LoyaltyPoints += points;
        await _db.SaveChangesAsync(ct);
        await _auditLogger.LogAsync("Earned", "Hotel.Guests", guest.Id,
            $"earned {points:0.00} loyalty points on the folio for room {folio.RoomNumber} (Rs. {amount:0.00} at 1pt per Rs. {earnRate:0.##}); balance now {guest.LoyaltyPoints:0.00}", ct);
    }

    public async Task<FolioDto> AddPaymentAsync(Guid folioId, AddFolioPaymentRequest request, CancellationToken ct = default)
    {
        var folio = await OwnedAsync(folioId, ct);
        if (folio.Status != FolioStatus.Open) throw new AppException("This folio is closed.");
        if (request.Amount <= 0) throw new AppException("Payment amount must be greater than zero.");

        var mode = ResolveMode(request.PaymentMode);
        var companyPartyId = await ResolveCompanyPartyAsync(mode, request.CompanyPartyId, ct);

        _db.FolioPayments.Add(new FolioPayment
        {
            Id = Guid.NewGuid(),
            CompanyId = _currentUser.CompanyId,
            FolioId = folio.Id,
            PaymentMode = mode,
            CompanyPartyId = companyPartyId,
            Amount = request.Amount,
            Reference = string.IsNullOrWhiteSpace(request.Reference) ? null : request.Reference.Trim(),
            Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim(),
            ReceivedAtUtc = DateTime.UtcNow,
        });
        await _db.SaveChangesAsync(ct);
        await AccrueLoyaltyAsync(folio, request.Amount, ct);
        return await BuildDtoAsync(folio.Id, ct);
    }

    public async Task<FolioDto> SettleAsync(Guid folioId, SettleFolioRequest request, CancellationToken ct = default)
    {
        var folio = await OwnedAsync(folioId, ct);
        if (folio.Status == FolioStatus.Settled) throw new AppException("This folio is already settled.");
        if (folio.Status == FolioStatus.Void) throw new AppException("This folio is void.");

        // Hotel billing gates (company settings): the minibar confirmation
        // first, then the service charge line — posted BEFORE the balance is
        // read so the tender cap and the guard below both see the real total.
        var minibarRequired = await _db.Companies
            .Where(c => c.Id == _currentUser.CompanyId)
            .Select(c => (bool?)c.MinibarCheckRequired)
            .SingleOrDefaultAsync(ct) ?? false;
        if (minibarRequired && !request.MinibarChecked)
            throw new AppException("The minibar must be checked before this bill can be settled.");
        await HotelBilling.EnsureServiceChargeAsync(_db, _currentUser, folio.Id, ct);

        var charged = await _db.FolioCharges.Where(c => c.FolioId == folio.Id && !c.IsDeleted).SumAsync(c => c.Amount, ct);
        var paid = folio.AdvanceAmount + await _db.FolioPayments.Where(p => p.FolioId == folio.Id && !p.IsDeleted).SumAsync(p => p.Amount, ct);
        var balance = charged - paid;

        // The tender is CAPPED at what the bill is actually owed: a guest
        // handing over 5,000 against a 4,500 balance records a 4,500 payment
        // and 500 goes back as change — the drawer and the folio agree, and no
        // un-refundable credit pile up on the bill (review F10 / D4). The UI
        // shows the change before settling. Below the balance, the payment is
        // recorded as tendered and the guard below refuses the settle.
        decimal applied = 0m;
        if (request.Amount > 0 && balance > Tolerance)
        {
            applied = Math.Min(request.Amount, balance);
            var settleMode = ResolveMode(request.PaymentMode);
            var settleParty = await ResolveCompanyPartyAsync(settleMode, request.CompanyPartyId, ct);
            _db.FolioPayments.Add(new FolioPayment
            {
                Id = Guid.NewGuid(),
                CompanyId = _currentUser.CompanyId,
                FolioId = folio.Id,
                PaymentMode = settleMode,
                CompanyPartyId = settleParty,
                Amount = applied,
                Reference = string.IsNullOrWhiteSpace(request.Reference) ? null : request.Reference.Trim(),
                Notes = "Settlement",
                ReceivedAtUtc = DateTime.UtcNow,
            });
            await _db.SaveChangesAsync(ct);
            await AccrueLoyaltyAsync(folio, applied, ct);
        }

        if (balance - applied > Tolerance) throw new AppException($"Balance of {balance - applied:0.00} is still due before this bill can be settled.");

        folio.Status = FolioStatus.Settled;
        folio.SettledAtUtc = DateTime.UtcNow;
        folio.Notes = string.IsNullOrWhiteSpace(request.Notes) ? folio.Notes : request.Notes.Trim();
        await _db.SaveChangesAsync(ct);

        await _frontDesk.CheckOutAsync(folio.RoomStayId, ct);
        return await BuildDtoAsync(folio.Id, ct);
    }

    public async Task<int> PostRoomChargesAsync(DateOnly businessDate, CancellationToken ct = default)
    {
        var stays = await _db.RoomStays.Where(st => st.CompanyId == _currentUser.CompanyId && !st.IsDeleted
            && st.Status == RoomStayStatus.InHouse).ToListAsync(ct);
        if (stays.Count == 0) return 0;

        var roomIds = stays.Select(s => s.RoomId).Distinct().ToList();
        var rooms = await _db.Rooms.Where(r => roomIds.Contains(r.Id)).Include(r => r.RoomType)
            .ToDictionaryAsync(r => r.Id, ct);

        var posted = 0;
        foreach (var stay in stays)
        {
            var folio = await EnsureFolioAsync(stay, ct);
            var checkInDate = DateOnly.FromDateTime(stay.CheckInAtUtc);
            var lastNight = stay.ExpectedCheckOut.AddDays(-1);
            if (businessDate < lastNight) lastNight = businessDate;
            if (lastNight < checkInDate) continue;

            // A night counts as posted only when a POSITIVE, UN-REVERSED room
            // charge exists for it: a reopened audit leaves its original charge
            // in place beside a linked reversal (corrections never delete), so
            // counting either of those would make the re-run post nothing and
            // leave the guest's bill short by the whole night.
            var existing = await _db.FolioCharges
                .Where(c => c.FolioId == folio.Id && !c.IsDeleted && c.ChargeType == FolioChargeType.Room
                    && c.BusinessDate != null && c.Amount > 0
                    && !_db.FolioCharges.Any(r => r.SourceChargeId == c.Id && !r.IsDeleted))
                .Select(c => c.BusinessDate!.Value)
                .ToListAsync(ct);

            rooms.TryGetValue(stay.RoomId, out var room);
            var label = room?.RoomType?.Name ?? "Room";
            for (var night = checkInDate; night <= lastNight; night = night.AddDays(1))
            {
                if (existing.Contains(night)) continue;
                _db.FolioCharges.Add(new FolioCharge
                {
                    Id = Guid.NewGuid(),
                    CompanyId = _currentUser.CompanyId,
                    FolioId = folio.Id,
                    ChargeType = FolioChargeType.Room,
                    Description = $"Room charge · {label} (night audit)",
                    Quantity = 1m,
                    UnitPrice = stay.NightlyRate,
                    Amount = stay.NightlyRate,
                    BusinessDate = night,
                    PostedAtUtc = DateTime.UtcNow,
                });
                posted++;
            }
        }

        if (posted > 0) await _db.SaveChangesAsync(ct);
        return posted;
    }

    // ---- helpers ----------------------------------------------------------

    private static FolioPaymentMode ResolveMode(string? mode)
        => string.IsNullOrWhiteSpace(mode) ? FolioPaymentMode.Cash : HotelEnum.Parse<FolioPaymentMode>(mode, "payment mode");

    /// <summary>A Company-mode payment must name the corporate account it is
    /// charged to (the city ledger sums per party); every other mode ignores
    /// the field.</summary>
    private async Task<Guid?> ResolveCompanyPartyAsync(FolioPaymentMode mode, Guid? partyId, CancellationToken ct)
    {
        if (mode != FolioPaymentMode.Company) return null;
        if (partyId is null)
            throw new AppException("Choose the company this bill is being charged to.");
        var exists = await _db.Parties.AnyAsync(
            p => p.Id == partyId && p.CompanyId == _currentUser.CompanyId && !p.IsDeleted, ct);
        if (!exists) throw new AppException("Company not found.");
        return partyId;
    }

    private async Task<Folio> OwnedAsync(Guid folioId, CancellationToken ct)
        => await _db.Folios.FirstOrDefaultAsync(f => f.Id == folioId && f.CompanyId == _currentUser.CompanyId && !f.IsDeleted, ct)
            ?? throw new AppException("Folio not found.");

    private async Task<Folio> EnsureFolioAsync(RoomStay stay, CancellationToken ct)
    {
        var folio = await _db.Folios.FirstOrDefaultAsync(f => f.CompanyId == _currentUser.CompanyId && f.RoomStayId == stay.Id && !f.IsDeleted, ct);
        if (folio != null) return folio;

        var roomNumber = await _db.Rooms.Where(r => r.Id == stay.RoomId).Select(r => r.RoomNumber).FirstOrDefaultAsync(ct) ?? "";
        var advance = 0m;
        if (stay.ReservationId.HasValue)
        {
            advance = await _db.Reservations.Where(r => r.Id == stay.ReservationId && r.CompanyId == _currentUser.CompanyId)
                .Select(r => r.AdvanceAmount).FirstOrDefaultAsync(ct);
        }

        folio = new Folio
        {
            Id = Guid.NewGuid(),
            CompanyId = _currentUser.CompanyId,
            BranchId = stay.BranchId ?? _currentUser.BranchId,
            RoomStayId = stay.Id,
            GuestId = stay.GuestId,
            GuestName = stay.GuestName,
            RoomNumber = roomNumber,
            Status = FolioStatus.Open,
            AdvanceAmount = advance,
            OpenedAtUtc = DateTime.UtcNow,
        };
        _db.Folios.Add(folio);
        await _db.SaveChangesAsync(ct);
        return folio;
    }

    /// <summary>Every correction needs a reason: it lands on the reversal row,
    /// in the audit trail, and on the printed bill.</summary>
    private static string RequireReason(string reason)
        => string.IsNullOrWhiteSpace(reason)
            ? throw new AppException("A reason is required.")
            : reason.Trim();

    public async Task<FolioDto> VoidChargeAsync(Guid folioId, Guid chargeId, string reason, CancellationToken ct = default)
    {
        var why = RequireReason(reason);
        var folio = await OwnedAsync(folioId, ct);
        if (folio.Status != FolioStatus.Open) throw new AppException("This folio is closed.");

        var charge = await _db.FolioCharges
            .FirstOrDefaultAsync(c => c.Id == chargeId && c.FolioId == folio.Id
                && c.CompanyId == _currentUser.CompanyId && !c.IsDeleted, ct)
            ?? throw new AppException("Charge not found.");
        if (charge.Amount <= 0) throw new AppException("Only a posted charge can be voided.");
        if (await _db.FolioCharges.AnyAsync(c => c.SourceChargeId == charge.Id && c.FolioId == folio.Id && !c.IsDeleted, ct))
            throw new AppException("That charge has already been voided.");

        _db.FolioCharges.Add(new FolioCharge
        {
            Id = Guid.NewGuid(),
            CompanyId = _currentUser.CompanyId,
            FolioId = folio.Id,
            ChargeType = charge.ChargeType,
            Description = Truncate($"Reversal — {charge.Description} ({why})", 250),
            Quantity = charge.Quantity,
            UnitPrice = -charge.UnitPrice,
            Amount = -charge.Amount,
            BusinessDate = charge.BusinessDate,
            SourceOrderId = charge.SourceOrderId,
            SourceChargeId = charge.Id,
            PostedAtUtc = DateTime.UtcNow,
        });
        await _db.SaveChangesAsync(ct);
        return await BuildDtoAsync(folio.Id, ct);
    }

    public async Task<FolioDto> RefundPaymentAsync(Guid folioId, Guid paymentId, string reason, CancellationToken ct = default)
    {
        var why = RequireReason(reason);
        var folio = await OwnedAsync(folioId, ct);
        // Settled folios are closed history: a refund there needs a credit
        // note against the settled bill, not a silent reopen.
        if (folio.Status != FolioStatus.Open) throw new AppException("This folio is closed.");

        var payment = await _db.FolioPayments
            .FirstOrDefaultAsync(p => p.Id == paymentId && p.FolioId == folio.Id
                && p.CompanyId == _currentUser.CompanyId && !p.IsDeleted, ct)
            ?? throw new AppException("Payment not found.");
        if (payment.Amount <= 0) throw new AppException("Only a received payment can be refunded.");
        if (await _db.FolioPayments.AnyAsync(p => p.RefundOfPaymentId == payment.Id && p.FolioId == folio.Id && !p.IsDeleted, ct))
            throw new AppException("That payment has already been refunded.");

        _db.FolioPayments.Add(new FolioPayment
        {
            Id = Guid.NewGuid(),
            CompanyId = _currentUser.CompanyId,
            FolioId = folio.Id,
            PaymentMode = payment.PaymentMode,
            CompanyPartyId = payment.CompanyPartyId,
            Amount = -payment.Amount,
            Reference = payment.Reference,
            Notes = Truncate(why, 250),
            RefundOfPaymentId = payment.Id,
            ReceivedAtUtc = DateTime.UtcNow,
        });
        await _db.SaveChangesAsync(ct);
        return await BuildDtoAsync(folio.Id, ct);
    }

    public async Task<FolioDto> VoidAsync(Guid folioId, string reason, CancellationToken ct = default)
    {
        var why = RequireReason(reason);
        var folio = await OwnedAsync(folioId, ct);
        if (folio.Status != FolioStatus.Open) throw new AppException("Only an open folio can be voided.");
        if (await _db.FolioPayments.AnyAsync(p => p.FolioId == folio.Id && !p.IsDeleted, ct))
            throw new AppException("This folio has payments on it — refund them first, then void.");

        folio.Status = FolioStatus.Void;
        folio.SettledAtUtc = DateTime.UtcNow;
        folio.Notes = Truncate(string.IsNullOrWhiteSpace(folio.Notes) ? $"Voided: {why}" : $"{folio.Notes} · Voided: {why}", 500);
        await _db.SaveChangesAsync(ct);
        return await BuildDtoAsync(folio.Id, ct);
    }

    /// <summary>Pays back the surplus when a bill is overpaid (review D4): the
    /// credit is computed live (paid − charged), ONE negative payment for exactly
    /// that amount lands on the bill in the tender the caller names, and the
    /// balance returns to zero — the drawer's cash-out and the folio agree.
    /// Reason is mandatory like every other correction; only an OPEN folio can
    /// be corrected (a settled bill is closed history).</summary>
    public async Task<FolioDto> RefundExcessAsync(Guid folioId, string reason, string? paymentMode, Guid? companyPartyId, CancellationToken ct = default)
    {
        var why = RequireReason(reason);
        var folio = await OwnedAsync(folioId, ct);
        if (folio.Status != FolioStatus.Open) throw new AppException("This folio is closed.");

        // Hotel billing: post the service charge first — the excess credit is
        // (paid − charges), and the service charge is part of what is owed.
        await HotelBilling.EnsureServiceChargeAsync(_db, _currentUser, folio.Id, ct);

        var charged = await _db.FolioCharges.Where(c => c.FolioId == folio.Id && !c.IsDeleted).SumAsync(c => c.Amount, ct);
        var paid = folio.AdvanceAmount + await _db.FolioPayments.Where(p => p.FolioId == folio.Id && !p.IsDeleted).SumAsync(p => p.Amount, ct);
        var credit = paid - charged;
        if (credit <= Tolerance) throw new AppException("This bill has no excess to refund.");

        var refundMode = ResolveMode(paymentMode);
        var refundParty = await ResolveCompanyPartyAsync(refundMode, companyPartyId, ct);
        _db.FolioPayments.Add(new FolioPayment
        {
            Id = Guid.NewGuid(),
            CompanyId = _currentUser.CompanyId,
            FolioId = folio.Id,
            PaymentMode = refundMode,
            CompanyPartyId = refundParty,
            Amount = -credit,
            Notes = Truncate($"Excess refunded: {why}", 250),
            ReceivedAtUtc = DateTime.UtcNow,
        });
        await _db.SaveChangesAsync(ct);
        return await BuildDtoAsync(folio.Id, ct);
    }

    private static string Truncate(string value, int max)
        => value.Length <= max ? value : value[..max];

    // ---- Master folio (shared group bill) --------------------------------

    public async Task<IReadOnlyList<MasterFolioDto>> ListMastersAsync(CancellationToken ct = default)
    {
        var masters = await _db.MasterFolios.AsNoTracking()
            .Where(m => m.CompanyId == _currentUser.CompanyId && !m.IsDeleted)
            .OrderByDescending(m => m.CreatedAtUtc)
            .ToListAsync(ct);
        var result = new List<MasterFolioDto>();
        foreach (var m in masters)
            result.Add(ToDto(m, await LoadMemberDtosAsync(m.Id, ct)));
        return result;
    }

    public async Task<MasterFolioDetailDto> GetMasterAsync(Guid id, CancellationToken ct = default)
    {
        var master = await OwnedMasterAsync(id, ct);
        var members = await LoadMemberDtosAsync(id, ct);
        return new MasterFolioDetailDto
        {
            Master = ToDto(master, members),
            Members = members.Select(ToMemberDto).ToList(),
        };
    }

    public async Task<MasterFolioDetailDto> CreateMasterAsync(CreateMasterFolioRequest request, CancellationToken ct = default)
    {
        var name = RequireMasterName(request.Name);
        var folios = await ValidateLinkableAsync(request.FolioIds, excludeMasterId: null, ct);

        var master = new MasterFolio
        {
            Id = Guid.NewGuid(),
            CompanyId = _currentUser.CompanyId,
            Name = name,
            CustomerName = TrimOrNull(request.CustomerName, 100),
            Phone = TrimOrNull(request.Phone, 20),
            Notes = TrimOrNull(request.Notes, 500),
        };
        _db.MasterFolios.Add(master);
        foreach (var folio in folios) folio.MasterFolioId = master.Id;
        await _db.SaveChangesAsync(ct);
        return await GetMasterAsync(master.Id, ct);
    }

    public async Task<MasterFolioDetailDto> UpdateMasterAsync(Guid id, UpdateMasterFolioRequest request, CancellationToken ct = default)
    {
        var master = await OwnedMasterAsync(id, ct);
        master.Name = RequireMasterName(request.Name);
        master.CustomerName = TrimOrNull(request.CustomerName, 100);
        master.Phone = TrimOrNull(request.Phone, 20);
        master.Notes = TrimOrNull(request.Notes, 500);
        await _db.SaveChangesAsync(ct);
        return await GetMasterAsync(master.Id, ct);
    }

    public async Task<MasterFolioDetailDto> LinkFolioAsync(Guid masterId, Guid folioId, CancellationToken ct = default)
    {
        await OwnedMasterAsync(masterId, ct);
        var folios = await ValidateLinkableAsync(new[] { folioId }, masterId, ct);
        folios[0].MasterFolioId = masterId;
        await _db.SaveChangesAsync(ct);
        return await GetMasterAsync(masterId, ct);
    }

    public async Task<MasterFolioDetailDto> UnlinkFolioAsync(Guid masterId, Guid folioId, CancellationToken ct = default)
    {
        await OwnedMasterAsync(masterId, ct);
        var folio = await _db.Folios.FirstAsync(
                f => f.Id == folioId && f.CompanyId == _currentUser.CompanyId && !f.IsDeleted, ct);
        if (folio.MasterFolioId != masterId)
            throw new AppException("That bill is not part of this group bill.");
        if (folio.Status != FolioStatus.Open)
            throw new AppException("A settled bill stays with its group — only open bills can leave.");
        folio.MasterFolioId = null;
        await _db.SaveChangesAsync(ct);
        return await GetMasterAsync(masterId, ct);
    }

    public async Task<MasterFolioDetailDto> SettleMasterAsync(Guid masterId, SettleMasterFolioRequest request, CancellationToken ct = default)
    {
        await OwnedMasterAsync(masterId, ct);
        var members = await _db.Folios
            .Where(f => f.CompanyId == _currentUser.CompanyId && !f.IsDeleted
                && f.MasterFolioId == masterId && f.Status == FolioStatus.Open)
            .OrderBy(f => f.RoomNumber)
            .ToListAsync(ct);
        if (members.Count == 0)
            throw new AppException("Every bill on this group is already settled.");

        // The pending service charge must be ON each bill before the shares
        // are computed, or the tender would be short by exactly that much.
        foreach (var member in members)
            await HotelBilling.EnsureServiceChargeAsync(_db, _currentUser, member.Id, ct);

        // One tender, applied in room order: a member whose share is covered
        // settles (its stay checks out, exactly like a standalone settle);
        // the next gets a partial payment until the money runs out. Any
        // SURPLUS is never recorded — the change goes back to the guest,
        // same rule as a single-bill overpayment (F10).
        decimal remaining = request.Amount;
        foreach (var member in members)
        {
            var dto = await BuildDtoAsync(member.Id, ct);
            var owed = dto.Balance;

            if (owed <= Tolerance)
            {
                // Already fully paid at some earlier point — just close it.
                await SettleAsync(member.Id, new SettleFolioRequest
                {
                    PaymentMode = request.PaymentMode ?? "Cash",
                    Amount = 0m,
                    MinibarChecked = request.MinibarChecked,
                    CompanyPartyId = request.CompanyPartyId,
                }, ct);
                continue;
            }

            if (owed <= remaining + Tolerance)
            {
                await SettleAsync(member.Id, new SettleFolioRequest
                {
                    PaymentMode = request.PaymentMode,
                    Amount = owed,
                    Reference = request.Reference,
                    MinibarChecked = request.MinibarChecked,
                    CompanyPartyId = request.CompanyPartyId,
                }, ct);
                remaining -= owed;
            }
            else if (remaining > 0m)
            {
                await AddPaymentAsync(member.Id, new AddFolioPaymentRequest
                {
                    PaymentMode = request.PaymentMode,
                    Amount = remaining,
                    Reference = request.Reference,
                    CompanyPartyId = request.CompanyPartyId,
                }, ct);
                break; // money exhausted — the rest keep their balances
            }
            else
            {
                break; // nothing left to apply
            }
        }

        return await GetMasterAsync(masterId, ct);
    }

    /// <summary>All member folios of a master, in room order (the settle
    /// applies the tender in exactly this order).</summary>
    private async Task<List<FolioDto>> LoadMemberDtosAsync(Guid masterId, CancellationToken ct)
    {
        var folioIds = await _db.Folios.AsNoTracking()
            .Where(f => f.CompanyId == _currentUser.CompanyId && !f.IsDeleted && f.MasterFolioId == masterId)
            .OrderBy(f => f.RoomNumber)
            .Select(f => f.Id)
            .ToListAsync(ct);
        var dtos = new List<FolioDto>(folioIds.Count);
        foreach (var id in folioIds) dtos.Add(await BuildDtoAsync(id, ct));
        return dtos;
    }

    /// <summary>Validates a create/link batch: every id is an OPEN bill of
    /// this company that is not already on a (different) group bill.</summary>
    private async Task<List<Folio>> ValidateLinkableAsync(IReadOnlyCollection<Guid> ids, Guid? excludeMasterId, CancellationToken ct)
    {
        var wanted = ids.Distinct().ToList();
        if (wanted.Count == 0) throw new AppException("Choose at least one bill.");
        var folios = await _db.Folios
            .Where(f => wanted.Contains(f.Id) && f.CompanyId == _currentUser.CompanyId && !f.IsDeleted)
            .ToListAsync(ct);
        if (folios.Count != wanted.Count)
            throw new AppException("One or more bills were not found.");
        foreach (var folio in folios)
        {
            if (folio.Status != FolioStatus.Open)
                throw new AppException($"Room {folio.RoomNumber}'s bill is settled — only open bills can join a group bill.");
            if (folio.MasterFolioId is { } current && current != excludeMasterId)
                throw new AppException($"Room {folio.RoomNumber}'s bill is already on a group bill.");
        }
        return folios;
    }

    private static string RequireMasterName(string? name)
    {
        var trimmed = name?.Trim() ?? string.Empty;
        if (trimmed.Length == 0) throw new AppException("Name is required.");
        if (trimmed.Length > 150) throw new AppException("Name must be at most 150 characters.");
        return trimmed;
    }

    private static string? TrimOrNull(string? value, int max)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed)) return null;
        return trimmed.Length <= max ? trimmed : trimmed[..max];
    }

    private async Task<MasterFolio> OwnedMasterAsync(Guid id, CancellationToken ct)
        => await _db.MasterFolios.FirstOrDefaultAsync(
                m => m.Id == id && m.CompanyId == _currentUser.CompanyId && !m.IsDeleted, ct)
            ?? throw new AppException("Group bill not found.");

    private static MasterFolioDto ToDto(MasterFolio m, IReadOnlyList<FolioDto> members) => new()
    {
        Id = m.Id,
        Name = m.Name,
        CustomerName = m.CustomerName,
        Phone = m.Phone,
        Notes = m.Notes,
        MemberCount = members.Count,
        OpenCount = members.Count(x => x.Status == "Open"),
        TotalCharges = members.Sum(x => x.TotalCharges),
        TotalPaid = members.Sum(x => x.TotalPaid),
        TotalBalance = members.Sum(x => x.Balance),
        AllSettled = members.Count > 0 && members.All(x => x.Status != "Open"),
        CreatedAtUtc = m.CreatedAtUtc,
    };

    private static MasterFolioMemberDto ToMemberDto(FolioDto f) => new()
    {
        FolioId = f.Id,
        RoomStayId = f.RoomStayId,
        RoomNumber = f.RoomNumber,
        GuestName = f.GuestName,
        Status = f.Status,
        TotalCharges = f.TotalCharges,
        TotalPaid = f.TotalPaid,
        Balance = f.Balance,
        MinibarCheckRequired = f.MinibarCheckRequired,
    };

    private async Task<FolioDto> BuildDtoAsync(Guid folioId, CancellationToken ct)
    {
        var folio = await _db.Folios.FirstOrDefaultAsync(f => f.Id == folioId && f.CompanyId == _currentUser.CompanyId && !f.IsDeleted, ct)
            ?? throw new AppException("Folio not found.");

        var charges = await _db.FolioCharges.Where(c => c.FolioId == folioId && !c.IsDeleted)
            .OrderBy(c => c.PostedAtUtc).ThenBy(c => c.Id).ToListAsync(ct);
        var payments = await _db.FolioPayments.Where(p => p.FolioId == folioId && !p.IsDeleted)
            .OrderBy(p => p.ReceivedAtUtc).ThenBy(p => p.Id).ToListAsync(ct);

        var charged = charges.Sum(c => c.Amount);
        var paid = folio.AdvanceAmount + payments.Sum(p => p.Amount);

        // Hotel billing: project the company's service charge so the BALANCE
        // the guest sees before settling already includes it. The real line is
        // posted by EnsureServiceChargeAsync at settle/check-out; once it
        // exists this adjustment is 0, so the numbers never double-count.
        var billing = await _db.Companies
            .Where(c => c.Id == _currentUser.CompanyId)
            .Select(c => new { c.ServiceChargePercent, c.MinibarCheckRequired })
            .SingleOrDefaultAsync(ct);
        var servicePct = billing?.ServiceChargePercent ?? 0m;
        var serviceAdjustment = 0m;
        if (servicePct > 0m)
        {
            var serviceLines = charges
                .Where(c => c.ChargeType == FolioChargeType.Service
                    && c.Description != null && c.Description.StartsWith("Service charge (", StringComparison.Ordinal))
                .ToList();
            var serviceBase = charged - serviceLines.Sum(c => c.Amount);
            var expectedService = serviceBase > 0m ? Math.Round(serviceBase * servicePct / 100m, 2) : 0m;
            serviceAdjustment = expectedService - serviceLines.Sum(c => c.Amount);
        }

        var stay = await _db.RoomStays.FirstOrDefaultAsync(st => st.Id == folio.RoomStayId && !st.IsDeleted, ct);
        var roomTypeName = stay is null ? "" : await _db.Rooms
            .Where(r => r.Id == stay.RoomId)
            .Select(r => r.RoomType.Name).FirstOrDefaultAsync(ct) ?? "";

        return new FolioDto
        {
            Id = folio.Id,
            RoomStayId = folio.RoomStayId,
            GuestId = folio.GuestId,
            GuestName = folio.GuestName,
            RoomNumber = folio.RoomNumber,
            RoomTypeName = roomTypeName,
            CheckInDate = stay is null ? null : DateOnly.FromDateTime(stay.CheckInAtUtc),
            ExpectedCheckOut = stay?.ExpectedCheckOut,
            NightlyRate = stay?.NightlyRate ?? 0m,
            Status = folio.Status.ToString(),
            OpenedAtUtc = folio.OpenedAtUtc,
            SettledAtUtc = folio.SettledAtUtc,
            AdvanceAmount = folio.AdvanceAmount,
            MasterFolioId = folio.MasterFolioId,
            MasterFolioName = folio.MasterFolioId is { } mid
                ? await _db.MasterFolios.AsNoTracking().Where(m => m.Id == mid).Select(m => m.Name).FirstOrDefaultAsync(ct)
                : null,
            TotalCharges = charged + serviceAdjustment,
            PaymentsTotal = payments.Sum(p => p.Amount),
            TotalPaid = paid,
            Balance = charged + serviceAdjustment - paid,
            ServiceChargePercent = servicePct,
            ServiceChargeAdjustment = serviceAdjustment,
            MinibarCheckRequired = billing?.MinibarCheckRequired ?? false,
            Charges = charges.Select(c => new FolioChargeDto
            {
                Id = c.Id,
                ChargeType = c.ChargeType.ToString(),
                Description = c.Description,
                Quantity = c.Quantity,
                UnitPrice = c.UnitPrice,
                Amount = c.Amount,
                BusinessDate = c.BusinessDate?.ToString("yyyy-MM-dd"),
                SourceOrderId = c.SourceOrderId,
                SourceChargeId = c.SourceChargeId,
                PostedAtUtc = c.PostedAtUtc,
            }).ToList(),
            Payments = payments.Select(p => new FolioPaymentDto
            {
                Id = p.Id,
                PaymentMode = p.PaymentMode.ToString(),
                Amount = p.Amount,
                Reference = p.Reference,
                ReceivedAtUtc = p.ReceivedAtUtc,
                Notes = p.Notes,
                RefundOfPaymentId = p.RefundOfPaymentId,
            }).ToList(),
        };
    }
}
