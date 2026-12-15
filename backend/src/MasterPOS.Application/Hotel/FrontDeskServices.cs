using MasterPOS.Application.Common;
using MasterPOS.Domain.Common;
using MasterPOS.Domain.Hotel;
using MasterPOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MasterPOS.Application.Hotel;

// ---------------------------------------------------------------------------
// Hotel / HMS Phase 2 — Front Desk services. Same conventions as Phase 1:
// company-scoped queries, BranchId from the caller's default branch, enum
// strings parsed by HotelEnum, AppException for user-facing errors.
// ---------------------------------------------------------------------------

// ---- Guests ---------------------------------------------------------------

public interface IHotelGuestService
{
    Task<IReadOnlyList<GuestDto>> ListAsync(string? search = null, bool activeOnly = true, CancellationToken ct = default);
    Task<GuestDto> GetAsync(Guid id, CancellationToken ct = default);
    Task<GuestDto> CreateAsync(UpsertGuestRequest request, CancellationToken ct = default);
    Task<GuestDto> UpdateAsync(Guid id, UpsertGuestRequest request, CancellationToken ct = default);
    Task<GuestDto> SetActiveAsync(Guid id, bool isActive, CancellationToken ct = default);
    Task<GuestHistoryDto> GetHistoryAsync(Guid id, CancellationToken ct = default);
}

public class HotelGuestService : IHotelGuestService
{
    private readonly MasterPosDbContext _db;
    private readonly ICurrentUserContext _currentUser;
    public HotelGuestService(MasterPosDbContext db, ICurrentUserContext currentUser) { _db = db; _currentUser = currentUser; }

    public async Task<IReadOnlyList<GuestDto>> ListAsync(string? search = null, bool activeOnly = true, CancellationToken ct = default)
    {
        var q = _db.Guests.Where(g => g.CompanyId == _currentUser.CompanyId && !g.IsDeleted);
        if (activeOnly) q = q.Where(g => g.IsActive);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim();
            q = q.Where(g => g.GuestName.Contains(s) || g.Phone.Contains(s) || (g.IdNumber != null && g.IdNumber.Contains(s)));
        }
        return await q.OrderBy(g => g.GuestName).Take(200).Select(g => ToDto(g)).ToListAsync(ct);
    }

    public async Task<GuestDto> GetAsync(Guid id, CancellationToken ct = default) => ToDto(await OwnedAsync(id, ct));

    public async Task<GuestDto> CreateAsync(UpsertGuestRequest request, CancellationToken ct = default)
    {
        Validate(request);
        var e = new Guest { CompanyId = _currentUser.CompanyId, BranchId = _currentUser.BranchId };
        Apply(e, request);
        _db.Guests.Add(e);
        await _db.SaveChangesAsync(ct);
        return ToDto(e);
    }

    public async Task<GuestDto> UpdateAsync(Guid id, UpsertGuestRequest request, CancellationToken ct = default)
    {
        Validate(request);
        var e = await OwnedAsync(id, ct);
        Apply(e, request);
        await _db.SaveChangesAsync(ct);
        return ToDto(e);
    }

    public async Task<GuestDto> SetActiveAsync(Guid id, bool isActive, CancellationToken ct = default)
    {
        var e = await OwnedAsync(id, ct);
        e.IsActive = isActive;
        await _db.SaveChangesAsync(ct);
        return ToDto(e);
    }

    public async Task<GuestHistoryDto> GetHistoryAsync(Guid id, CancellationToken ct = default)
    {
        await OwnedAsync(id, ct);
        var stays = await _db.RoomStays
            .Where(s => s.CompanyId == _currentUser.CompanyId && !s.IsDeleted && s.GuestId == id)
            .Select(s => new { s.CheckInAtUtc, s.RoomId })
            .ToListAsync(ct);

        DateOnly? lastDate = null;
        string? lastRoomType = null;
        if (stays.Count > 0)
        {
            var last = stays.OrderByDescending(s => s.CheckInAtUtc).First();
            lastDate = DateOnly.FromDateTime(last.CheckInAtUtc);
            lastRoomType = await _db.Rooms
                .Where(r => r.Id == last.RoomId)
                .Select(r => r.RoomType!.Name)
                .FirstOrDefaultAsync(ct);
        }

        var totalSpent = await _db.FolioCharges
            .Join(_db.Folios, c => c.FolioId, f => f.Id, (c, f) => new { c, f })
            .Where(x => x.c.CompanyId == _currentUser.CompanyId && !x.c.IsDeleted && !x.f.IsDeleted && x.f.GuestId == id)
            .SumAsync(x => (decimal?)x.c.Amount, ct) ?? 0m;

        var currencyCode = await _db.HotelCurrencies
            .Where(c => c.CompanyId == _currentUser.CompanyId && !c.IsDeleted && c.IsBaseCurrency)
            .Select(c => c.Code)
            .FirstOrDefaultAsync(ct) ?? "";

        return new GuestHistoryDto
        {
            Stays = stays.Count,
            LastStayDate = lastDate,
            LastStayRoomType = lastRoomType,
            TotalSpent = totalSpent,
            CurrencyCode = currencyCode,
        };
    }

    private static void Validate(UpsertGuestRequest r)
    {
        if (string.IsNullOrWhiteSpace(r.GuestName)) throw new AppException("Guest name is required.");
        if (string.IsNullOrWhiteSpace(r.Phone)) throw new AppException("Guest phone is required.");
        if (r.IsDoNotRent && string.IsNullOrWhiteSpace(r.DoNotRentReason))
            throw new AppException("A reason is required when the guest is marked do-not-rent.");
        if (r.LoyaltyPoints < 0) throw new AppException("Loyalty points cannot be negative.");
    }

    private static void Apply(Guest e, UpsertGuestRequest r)
    {
        e.GuestName = r.GuestName.Trim();
        e.Phone = r.Phone.Trim();
        e.Email = Blank(r.Email);
        e.Nationality = Blank(r.Nationality);
        e.City = Blank(r.City);
        e.DateOfBirth = r.DateOfBirth;
        e.IdType = string.IsNullOrWhiteSpace(r.IdType) ? null : HotelEnum.Parse<GuestIdType>(r.IdType, "ID type");
        e.IdNumber = Blank(r.IdNumber);
        e.VisaType = Blank(r.VisaType);
        e.VisaNumber = Blank(r.VisaNumber);
        e.VisaExpiry = r.VisaExpiry;
        e.Company = Blank(r.Company);
        e.IsVip = r.IsVip;
        e.IsDoNotRent = r.IsDoNotRent;
        e.DoNotRentReason = r.IsDoNotRent ? Blank(r.DoNotRentReason) : null;
        e.Preferences = Blank(r.Preferences);
        e.LoyaltyPoints = r.LoyaltyPoints;
        e.IsActive = r.IsActive;
    }

    private async Task<Guest> OwnedAsync(Guid id, CancellationToken ct)
        => await _db.Guests.FirstOrDefaultAsync(g => g.Id == id && g.CompanyId == _currentUser.CompanyId && !g.IsDeleted, ct)
           ?? throw new AppException("Guest not found.");

    private static string? Blank(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();

    private static GuestDto ToDto(Guest g) => new()
    {
        Id = g.Id,
        GuestName = g.GuestName,
        Phone = g.Phone,
        Email = g.Email,
        Nationality = g.Nationality,
        City = g.City,
        DateOfBirth = g.DateOfBirth,
        IdType = g.IdType?.ToString(),
        IdNumber = g.IdNumber,
        VisaType = g.VisaType,
        VisaNumber = g.VisaNumber,
        VisaExpiry = g.VisaExpiry,
        Company = g.Company,
        IsVip = g.IsVip,
        IsDoNotRent = g.IsDoNotRent,
        DoNotRentReason = g.DoNotRentReason,
        Preferences = g.Preferences,
        LoyaltyPoints = g.LoyaltyPoints,
        IsActive = g.IsActive,
    };
}

// ---- Reservations ---------------------------------------------------------

/// <summary>Prices a cancellation/no-show fee exactly ONCE, from the booking's
/// own rate plan policy (falling back to the company default policy).
///
/// The four charge shapes are <see cref="CancellationChargeType"/>: no fee,
/// one night's room revenue, a percentage of the stay, or a fixed amount in
/// the base currency. A cancellation made outside the policy's free window
/// is free; a no-show is never inside it. Re-statusing (Cancelled → NoShow
/// or back) never re-prices — the first verdict stands, so the number a
/// receptionist quoted is the number that sticks.
///
/// Shared by the MANUAL status flip (<see cref="HotelReservationService"/>) and
/// the NIGHT AUDIT's automatic no-show of overdue arrivals — review F7: the
/// audit's silent flip used to set NoShow directly and leak the fee the policy
/// was owed, while "first verdict sticks" made it un-collectable afterwards.
/// The caller must set <see cref="Reservation.Status"/> itself AFTER this
/// returns (the pricing guard reads the current status).</summary>
internal static class HotelCancellationPricing
{
    public static async Task PriceAsync(MasterPosDbContext db, ICurrentUserContext currentUser, Reservation e, ReservationStatus terminal, CancellationToken ct)
    {
        if (e.Status is ReservationStatus.Cancelled or ReservationStatus.NoShow || e.CancellationFeeAmount > 0)
            return;

        // Decision 12/13 (F14): fees apply only to CONFIRMED bookings — a
        // Tentative hold carries no guarantee and no deposit, so dropping it
        // (or never showing up for it) is always free.
        if (e.Status != ReservationStatus.Confirmed)
            return;

        var policyId = await db.RatePlans
            .Where(p => p.Id == e.RatePlanId && p.CancellationPolicyId != null)
            .Select(p => p.CancellationPolicyId!.Value)
            .FirstOrDefaultAsync(ct);

        var policy = policyId != default
            ? await db.CancellationPolicies.FirstOrDefaultAsync(
                p => p.Id == policyId && p.CompanyId == currentUser.CompanyId && !p.IsDeleted, ct)
            : null;
        policy ??= await db.CancellationPolicies.FirstOrDefaultAsync(
            p => p.CompanyId == currentUser.CompanyId && p.IsDefault && !p.IsDeleted, ct);
        if (policy is null) return;

        var chargeType = terminal == ReservationStatus.NoShow ? policy.NoShowChargeType : policy.LateChargeType;
        var chargeValue = terminal == ReservationStatus.NoShow ? policy.NoShowChargeValue : policy.LateChargeValue;
        if (chargeType == CancellationChargeType.None) return;

        // Free window: only a cancellation made in time qualifies (a no-show is
        // by definition past it), and a value of 0 means "never free".
        if (terminal != ReservationStatus.NoShow && policy.FreeCancelValue > 0)
        {
            var lead = e.ArrivalDate.ToDateTime(TimeOnly.MinValue) - DateTime.UtcNow;
            var free = policy.FreeCancelUnit == FreeCancelUnit.Days
                ? TimeSpan.FromDays(policy.FreeCancelValue)
                : TimeSpan.FromHours(policy.FreeCancelValue);
            if (lead >= free) return;
        }

        var perNight = e.Rooms.Sum(r => r.NightlyRate);
        var nights = Math.Max(0, e.DepartureDate.DayNumber - e.ArrivalDate.DayNumber);
        var stayTotal = perNight * nights;
        var fee = chargeType switch
        {
            CancellationChargeType.FirstNight => perNight,
            CancellationChargeType.PercentOfStay => stayTotal * ((chargeValue ?? 0m) / 100m),
            CancellationChargeType.FixedAmount => chargeValue ?? 0m,
            _ => 0m,
        };
        e.CancellationFeeAmount = Math.Round(Math.Max(0m, fee), 2);
    }
}

public interface IHotelReservationService
{
    Task<IReadOnlyList<ReservationDto>> ListAsync(DateOnly? from = null, DateOnly? to = null, string? status = null, CancellationToken ct = default);
    Task<ReservationDto> GetAsync(Guid id, CancellationToken ct = default);
    Task<ReservationDto> CreateAsync(UpsertReservationRequest request, CancellationToken ct = default);
    Task<ReservationDto> UpdateAsync(Guid id, UpsertReservationRequest request, CancellationToken ct = default);
    Task<ReservationDto> SetStatusAsync(Guid id, string status, CancellationToken ct = default);

    /// <summary>Zeroes a priced cancellation/no-show fee with a mandatory
    /// reason (review F8: a wrongly-charged fee had no way off the booking).
    /// The reason is appended to the booking's Notes; the field change itself
    /// lands in the audit trail like every other reservation edit.</summary>
    Task<ReservationDto> WaiveCancellationFeeAsync(Guid id, string reason, CancellationToken ct = default);

    /// <summary>Advance/deposit money actually collected against a booking.</summary>
    Task<IReadOnlyList<ReservationPaymentDto>> ListAdvancesAsync(Guid id, CancellationToken ct = default);
    Task<ReservationDto> AddAdvanceAsync(Guid id, AddReservationAdvanceRequest request, CancellationToken ct = default);
    Task<ReservationDto> RemoveAdvanceAsync(Guid id, Guid paymentId, CancellationToken ct = default);
}

public class HotelReservationService : IHotelReservationService
{
    private readonly MasterPosDbContext _db;
    private readonly ICurrentUserContext _currentUser;
    public HotelReservationService(MasterPosDbContext db, ICurrentUserContext currentUser) { _db = db; _currentUser = currentUser; }

    public async Task<IReadOnlyList<ReservationDto>> ListAsync(DateOnly? from = null, DateOnly? to = null, string? status = null, CancellationToken ct = default)
    {
        var q = _db.Reservations
            .Include(r => r.Rooms).ThenInclude(rr => rr.RoomType)
            .Include(r => r.Rooms).ThenInclude(rr => rr.Room)
            .Where(r => r.CompanyId == _currentUser.CompanyId && !r.IsDeleted);
        if (from.HasValue) q = q.Where(r => r.DepartureDate >= from.Value);
        if (to.HasValue) q = q.Where(r => r.ArrivalDate <= to.Value);
        if (!string.IsNullOrWhiteSpace(status)) q = q.Where(r => r.Status == HotelEnum.Parse<ReservationStatus>(status, "status"));
        var list = await q.OrderBy(r => r.ArrivalDate).ThenBy(r => r.ReservationNumber).Take(500).ToListAsync(ct);
        var ids = list.Select(r => r.Id).ToList();
        var stays = await _db.RoomStays
            .Where(st => st.CompanyId == _currentUser.CompanyId && !st.IsDeleted
                && st.ReservationId != null && ids.Contains(st.ReservationId.Value)
                && st.Status == RoomStayStatus.InHouse)
            .Select(st => new { ReservationId = st.ReservationId!.Value, st.Id, st.CheckInAtUtc })
            .ToListAsync(ct);
        var stayByReservation = stays.GroupBy(x => x.ReservationId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.CheckInAtUtc).First().Id);
        var dtos = list.Select(r => ToDto(r, stayByReservation.TryGetValue(r.Id, out var sid) ? sid : null)).ToList();
        await PopulateNamesAsync(dtos, ct);
        return dtos;
    }

    public async Task<ReservationDto> GetAsync(Guid id, CancellationToken ct = default)
    {
        var dto = ToDto(await OwnedAsync(id, ct), await LatestStayIdAsync(id, ct));
        await PopulateNamesAsync(new List<ReservationDto> { dto }, ct);
        return dto;
    }

    private async Task PopulateNamesAsync(List<ReservationDto> dtos, CancellationToken ct)
    {
        var catIds = dtos.Where(d => d.GuestCategoryId.HasValue).Select(d => d.GuestCategoryId!.Value).Distinct().ToList();
        if (catIds.Count > 0)
        {
            var catNames = await _db.GuestCategories
                .Where(c => c.CompanyId == _currentUser.CompanyId && catIds.Contains(c.Id))
                .ToDictionaryAsync(c => c.Id, c => c.Name, ct);
            foreach (var d in dtos)
                if (d.GuestCategoryId.HasValue && catNames.TryGetValue(d.GuestCategoryId.Value, out var n)) d.GuestCategoryName = n;
        }
        var planIds = dtos.Where(d => d.RatePlanId.HasValue).Select(d => d.RatePlanId!.Value).Distinct().ToList();
        if (planIds.Count > 0)
        {
            var planNames = await _db.RatePlans
                .Where(p => p.CompanyId == _currentUser.CompanyId && planIds.Contains(p.Id))
                .ToDictionaryAsync(p => p.Id, p => p.Name, ct);
            foreach (var d in dtos)
                if (d.RatePlanId.HasValue && planNames.TryGetValue(d.RatePlanId.Value, out var n)) d.RatePlanName = n;
        }
    }

    private async Task<Guid?> LatestStayIdAsync(Guid reservationId, CancellationToken ct)
        => await _db.RoomStays
            .Where(st => st.CompanyId == _currentUser.CompanyId && !st.IsDeleted
                && st.ReservationId == reservationId && st.Status == RoomStayStatus.InHouse)
            .OrderByDescending(st => st.CheckInAtUtc)
            .Select(st => (Guid?)st.Id)
            .FirstOrDefaultAsync(ct);

    public async Task<ReservationDto> CreateAsync(UpsertReservationRequest request, CancellationToken ct = default)
    {
        await ValidateAsync(request, ct);
        var guest = await _db.Guests.FirstAsync(g => g.Id == request.GuestId && g.CompanyId == _currentUser.CompanyId && !g.IsDeleted, ct);

        var e = new Reservation
        {
            CompanyId = _currentUser.CompanyId,
            BranchId = _currentUser.BranchId,
            GuestId = guest.Id,
            GuestName = guest.GuestName,
        };
        ApplyHeader(e, request);

        // Nationality → preset category (parked item, decided 12/15/2026):
        // only when the desk left the category BLANK — an explicit choice
        // always wins. The lookup only finds a category the company actually
        // has (Add presets stamps the Code), so installs without presets —
        // or with a blank nationality — behave exactly as before.
        if (e.GuestCategoryId is null)
        {
            var code = NationalityCategory.ResolveCode(guest.Nationality);
            if (code is not null)
                e.GuestCategoryId = await _db.GuestCategories
                    .Where(g => g.CompanyId == _currentUser.CompanyId && !g.IsDeleted && g.IsActive && g.Code == code)
                    .Select(g => (Guid?)g.Id)
                    .FirstOrDefaultAsync(ct);
        }

        ApplyRooms(e, request.Rooms);

        // Race-safe numbering: two counters can compute the same free number,
        // and the unique index rejects the loser — so retry with the next one
        // instead of surfacing a 500 at the desk. The graph stays tracked
        // across retries; only the number changes.
        for (var attempt = 1; ; attempt++)
        {
            e.ReservationNumber = await NextNumberAsync(attempt, ct);
            _db.Reservations.Add(e);
            try
            {
                await _db.SaveChangesAsync(ct);
                break;
            }
            catch (DbUpdateException) when (attempt < 3)
            {
            }
        }
        return await GetAsync(e.Id, ct);
    }

    public async Task<ReservationDto> UpdateAsync(Guid id, UpsertReservationRequest request, CancellationToken ct = default)
    {
        await ValidateAsync(request, ct);
        var e = await OwnedAsync(id, ct);
        if (e.Status is ReservationStatus.CheckedOut or ReservationStatus.Cancelled)
            throw new AppException($"A {e.Status} reservation cannot be edited.");

        var guest = await _db.Guests.FirstAsync(g => g.Id == request.GuestId && g.CompanyId == _currentUser.CompanyId && !g.IsDeleted, ct);
        e.GuestId = guest.Id;
        e.GuestName = guest.GuestName;
        ApplyHeader(e, request);

        // Money already collected is not the edit form's to rewrite: once an
        // advance has been tendered the field is a running total of the
        // payment rows, and the form's typed value is only a suggestion.
        var collected = await CollectedAdvanceAsync(e.Id, ct);
        if (collected > 0) e.AdvanceAmount = collected;

        // Replace the room lines (check-in assignments live on stays, not here).
        foreach (var old in e.Rooms.ToList()) _db.ReservationRooms.Remove(old);
        e.Rooms.Clear();
        ApplyRooms(e, request.Rooms);
        await _db.SaveChangesAsync(ct);
        return await GetAsync(e.Id, ct);
    }

    public async Task<ReservationDto> SetStatusAsync(Guid id, string status, CancellationToken ct = default)
    {
        var e = await OwnedAsync(id, ct);
        var next = HotelEnum.Parse<ReservationStatus>(status, "status");
        if (next is ReservationStatus.Cancelled or ReservationStatus.NoShow)
            await PriceCancellationAsync(e, next, ct);
        e.Status = next;
        await _db.SaveChangesAsync(ct);
        return ToDto(e, await LatestStayIdAsync(e.Id, ct));
    }

    public async Task<ReservationDto> WaiveCancellationFeeAsync(Guid id, string reason, CancellationToken ct = default)
    {
        var e = await OwnedAsync(id, ct);
        if (e.CancellationFeeAmount <= 0m)
            throw new AppException("This booking has no cancellation fee to waive.");
        if (string.IsNullOrWhiteSpace(reason))
            throw new AppException("A reason is required to waive a cancellation fee.");

        // Zero the fee, never delete the verdict: the reason rides on the
        // booking's Notes and the field change itself is captured by the
        // AuditTrail interceptor, so both the charge and its waiver stay on
        // record (review F8).
        e.CancellationFeeAmount = 0m;
        var note = $"Fee waived: {reason.Trim()}";
        e.Notes = string.IsNullOrWhiteSpace(e.Notes) ? note : $"{e.Notes} [{note}]";
        await _db.SaveChangesAsync(ct);
        return ToDto(e, await LatestStayIdAsync(e.Id, ct));
    }

    /// <summary>Prices a cancellation/no-show exactly ONCE — thin call into
    /// <see cref="HotelCancellationPricing"/>, shared with the night audit's
    /// automatic no-show flip so both charge the same policy verdict.</summary>
    private Task PriceCancellationAsync(Reservation e, ReservationStatus terminal, CancellationToken ct)
        => HotelCancellationPricing.PriceAsync(_db, _currentUser, e, terminal, ct);

    /// <summary>The sum of every advance actually tendered against a booking —
    /// the number <see cref="Reservation.AdvanceAmount"/> mirrors so the
    /// check-in snapshot and the folio's "Paid · advance" stay true.</summary>
    private async Task<decimal> CollectedAdvanceAsync(Guid reservationId, CancellationToken ct)
        => await _db.ReservationPayments
            .Where(p => p.CompanyId == _currentUser.CompanyId && !p.IsDeleted && p.ReservationId == reservationId)
            .SumAsync(p => p.Amount, ct);

    public async Task<IReadOnlyList<ReservationPaymentDto>> ListAdvancesAsync(Guid id, CancellationToken ct = default)
    {
        await OwnedAsync(id, ct);
        var rows = await _db.ReservationPayments
            .Where(p => p.CompanyId == _currentUser.CompanyId && !p.IsDeleted && p.ReservationId == id)
            .OrderByDescending(p => p.ReceivedAtUtc)
            .ToListAsync(ct);
        return rows.Select(p => new ReservationPaymentDto
        {
            Id = p.Id,
            PaymentMode = p.PaymentMode.ToString(),
            Amount = p.Amount,
            Reference = p.Reference,
            Notes = p.Notes,
            ReceivedAtUtc = p.ReceivedAtUtc,
        }).ToList();
    }

    public async Task<ReservationDto> AddAdvanceAsync(Guid id, AddReservationAdvanceRequest request, CancellationToken ct = default)
    {
        var e = await OwnedAsync(id, ct);
        if (e.Status is ReservationStatus.Cancelled or ReservationStatus.CheckedOut)
            throw new AppException($"A {e.Status} booking cannot take an advance.");
        if (request.Amount <= 0)
            throw new AppException("Advance amount must be greater than zero.");

        var mode = HotelEnum.Parse<FolioPaymentMode>(request.PaymentMode, "payment mode");
        var amount = Math.Round(request.Amount, 2);
        _db.ReservationPayments.Add(new ReservationPayment
        {
            CompanyId = _currentUser.CompanyId,
            ReservationId = e.Id,
            PaymentMode = mode,
            Amount = amount,
            Reference = string.IsNullOrWhiteSpace(request.Reference) ? null : request.Reference.Trim(),
            Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim(),
        });
        e.AdvanceAmount = await CollectedAdvanceAsync(e.Id, ct) + amount;
        await _db.SaveChangesAsync(ct);
        return await GetAsync(e.Id, ct);
    }

    public async Task<ReservationDto> RemoveAdvanceAsync(Guid id, Guid paymentId, CancellationToken ct = default)
    {
        var e = await OwnedAsync(id, ct);
        if (e.Status is ReservationStatus.CheckedOut)
            throw new AppException("A checked-out booking's advance can no longer be reversed here.");

        var payment = await _db.ReservationPayments
            .FirstOrDefaultAsync(p => p.Id == paymentId && p.ReservationId == e.Id
                && p.CompanyId == _currentUser.CompanyId && !p.IsDeleted, ct)
            ?? throw new AppException("Advance entry not found.");

        _db.ReservationPayments.Remove(payment);
        e.AdvanceAmount = await _db.ReservationPayments
            .Where(p => p.Id != paymentId && p.ReservationId == e.Id
                && p.CompanyId == _currentUser.CompanyId && !p.IsDeleted)
            .SumAsync(p => p.Amount, ct);
        await _db.SaveChangesAsync(ct);
        return await GetAsync(e.Id, ct);
    }

    private static void ApplyHeader(Reservation e, UpsertReservationRequest r)
    {
        e.GuestCategoryId = r.GuestCategoryId;
        e.RatePlanId = r.RatePlanId;
        e.ArrivalDate = r.ArrivalDate;
        e.DepartureDate = r.DepartureDate;
        e.Adults = r.Adults;
        e.Children = r.Children;
        e.Source = HotelEnum.Parse<ReservationSource>(r.Source, "source");
        e.Status = HotelEnum.Parse<ReservationStatus>(r.Status, "status");
        e.CompanyOrAgent = string.IsNullOrWhiteSpace(r.CompanyOrAgent) ? null : r.CompanyOrAgent.Trim();
        e.AdvanceAmount = r.AdvanceAmount;
        e.CurrencyId = r.CurrencyId;
        e.SpecialRequests = string.IsNullOrWhiteSpace(r.SpecialRequests) ? null : r.SpecialRequests.Trim();
        e.Notes = string.IsNullOrWhiteSpace(r.Notes) ? null : r.Notes.Trim();
    }

    private void ApplyRooms(Reservation e, IEnumerable<ReservationRoomInput> rooms)
    {
        foreach (var line in rooms)
            e.Rooms.Add(new ReservationRoom
            {
                CompanyId = _currentUser.CompanyId,
                RoomTypeId = line.RoomTypeId,
                NightlyRate = line.NightlyRate,
            });
    }

    private async Task ValidateAsync(UpsertReservationRequest r, CancellationToken ct)
    {
        if (r.DepartureDate <= r.ArrivalDate) throw new AppException("Departure must be after arrival.");
        if (r.Adults < 1) throw new AppException("At least one adult is required.");
        if (r.AdvanceAmount < 0) throw new AppException("Advance cannot be negative.");
        if (r.Rooms is null || r.Rooms.Count == 0) throw new AppException("Add at least one room.");
        if (r.Rooms.Any(x => x.NightlyRate < 0)) throw new AppException("Nightly rate cannot be negative.");
        var typeIds = r.Rooms.Select(x => x.RoomTypeId).Distinct().ToList();
        var found = await _db.RoomTypes.CountAsync(rt => rt.CompanyId == _currentUser.CompanyId && !rt.IsDeleted && typeIds.Contains(rt.Id), ct);
        if (found != typeIds.Count) throw new AppException("One or more room types were not found.");
    }

    /// <summary>The next free <c>R00001</c>-style number for this company.
    ///
    /// COUNT-based on purpose (the filtered unique index only covers live rows,
    /// so a cancelled/removed booking's number is never reissued), plus a
    /// retry offset: two simultaneous bookings both see the same count, and the
    /// loser of the race retries with count+2 instead of failing the save.
    /// The unique index <c>(CompanyId, ReservationNumber)</c> is the real
    /// backstop — this only keeps the common case off it.</summary>
    private async Task<string> NextNumberAsync(int attempt, CancellationToken ct)
    {
        var count = await _db.Reservations.CountAsync(r => r.CompanyId == _currentUser.CompanyId, ct);
        return $"R{(count + attempt):D5}";
    }

    private async Task<Reservation> OwnedAsync(Guid id, CancellationToken ct)
        => await _db.Reservations
            .Include(r => r.Rooms).ThenInclude(rr => rr.RoomType)
            .Include(r => r.Rooms).ThenInclude(rr => rr.Room)
            .FirstOrDefaultAsync(r => r.Id == id && r.CompanyId == _currentUser.CompanyId && !r.IsDeleted, ct)
           ?? throw new AppException("Reservation not found.");

    private static ReservationDto ToDto(Reservation r, Guid? stayId = null) => new()
    {
        Id = r.Id,
        ReservationNumber = r.ReservationNumber,
        GuestId = r.GuestId,
        GuestName = r.GuestName,
        GuestCategoryId = r.GuestCategoryId,
        RatePlanId = r.RatePlanId,
        ArrivalDate = r.ArrivalDate,
        DepartureDate = r.DepartureDate,
        Nights = Math.Max(0, r.DepartureDate.DayNumber - r.ArrivalDate.DayNumber),
        Adults = r.Adults,
        Children = r.Children,
        Source = r.Source.ToString(),
        Status = r.Status.ToString(),
        CompanyOrAgent = r.CompanyOrAgent,
        AdvanceAmount = r.AdvanceAmount,
        CancellationFeeAmount = r.CancellationFeeAmount,
        CurrencyId = r.CurrencyId,
        SpecialRequests = r.SpecialRequests,
        Notes = r.Notes,
        HoldUntilUtc = r.HoldUntilUtc,
        StayId = stayId,
        Rooms = r.Rooms.Select(rr => new ReservationRoomDto
        {
            Id = rr.Id,
            RoomTypeId = rr.RoomTypeId,
            RoomTypeName = rr.RoomType?.Name ?? "",
            RoomId = rr.RoomId,
            RoomNumber = rr.Room?.RoomNumber,
            NightlyRate = rr.NightlyRate,
        }).ToList(),
    };
}

// ---- Front Desk (room board + stays) --------------------------------------

public interface IHotelFrontDeskService
{
    Task<IReadOnlyList<RoomBoardRowDto>> RoomBoardAsync(CancellationToken ct = default);
    Task<IReadOnlyList<RoomStayDto>> ListStaysAsync(bool inHouseOnly = true, CancellationToken ct = default);
    Task<IReadOnlyList<ReservationDto>> ArrivalsAsync(DateOnly date, CancellationToken ct = default);
    Task<RoomStayDto> CheckInAsync(CheckInRequest request, CancellationToken ct = default);
    Task<RoomStayDto> CheckOutAsync(Guid stayId, CancellationToken ct = default);

    /// <summary>Room-type availability over [from, to]: the worst night's
    /// demand (in-house stays + Tentative/Confirmed reservations — Tentative
    /// counts so two holds can't both sell the same room) against the type's
    /// ACTIVE rooms, minus out-of-order ones (review F11).</summary>
    Task<IReadOnlyList<RoomTypeAvailabilityDto>> GetAvailabilityAsync(DateOnly from, DateOnly to, CancellationToken ct = default);

    /// <summary>Stay change — push the expected check-out out. Keeps the
    /// booking's departure in step (occupancy reads Reservation.DepartureDate).</summary>
    Task<RoomStayDto> ExtendStayAsync(Guid stayId, DateOnly expectedCheckOut, CancellationToken ct = default);

    /// <summary>Stay change — move the in-house guest to another vacant, clean
    /// room. The folio follows (its room number is denormalised), the old room
    /// becomes Vacant + Dirty, the booking's room line follows when set.</summary>
    Task<RoomStayDto> MoveRoomAsync(Guid stayId, Guid roomId, CancellationToken ct = default);
}

public class HotelFrontDeskService : IHotelFrontDeskService
{
    private readonly MasterPosDbContext _db;
    private readonly ICurrentUserContext _currentUser;
    private readonly IHotelReservationService _reservations;
    public HotelFrontDeskService(MasterPosDbContext db, ICurrentUserContext currentUser, IHotelReservationService reservations)
    { _db = db; _currentUser = currentUser; _reservations = reservations; }

    public async Task<IReadOnlyList<RoomBoardRowDto>> RoomBoardAsync(CancellationToken ct = default)
    {
        var rooms = await _db.Rooms
            .Include(r => r.RoomType)
            .Include(r => r.FloorBlock)
            .Where(r => r.CompanyId == _currentUser.CompanyId && !r.IsDeleted && r.IsActive)
            .OrderBy(r => r.RoomNumber)
            .ToListAsync(ct);

        var statuses = await _db.RoomStatuses
            .Where(s => s.CompanyId == _currentUser.CompanyId && !s.IsDeleted)
            .ToDictionaryAsync(s => s.RoomId, ct);

        var stayIds = statuses.Values.Where(s => s.CurrentStayId.HasValue).Select(s => s.CurrentStayId!.Value).ToList();
        var stays = await _db.RoomStays
            .Where(st => stayIds.Contains(st.Id))
            .ToDictionaryAsync(st => st.Id, ct);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        return rooms.Select(room =>
        {
            statuses.TryGetValue(room.Id, out var st);
            var stayId = st?.CurrentStayId;
            RoomStay? stay = null;
            if (stayId.HasValue) stays.TryGetValue(stayId.Value, out stay);
            return new RoomBoardRowDto
            {
                RoomId = room.Id,
                RoomNumber = room.RoomNumber,
                RoomTypeId = room.RoomTypeId,
                RoomTypeName = room.RoomType?.Name ?? "",
                FloorBlockName = room.FloorBlock?.Name,
                Occupancy = (st?.Occupancy ?? RoomOccupancyStatus.Vacant).ToString(),
                Housekeeping = (st?.Housekeeping ?? RoomHousekeepingStatus.Clean).ToString(),
                CurrentStayId = stayId,
                GuestName = stay?.GuestName,
                ExpectedCheckOut = stay?.ExpectedCheckOut,
                DueOut = stay is not null && stay.ExpectedCheckOut <= today,
                Notes = st?.Notes,
            };
        }).ToList();
    }

    public async Task<IReadOnlyList<RoomStayDto>> ListStaysAsync(bool inHouseOnly = true, CancellationToken ct = default)
    {
        var q = _db.RoomStays.Where(st => st.CompanyId == _currentUser.CompanyId && !st.IsDeleted);
        if (inHouseOnly) q = q.Where(st => st.Status == RoomStayStatus.InHouse);
        var rows = await q.OrderByDescending(st => st.CheckInAtUtc).Take(500).ToListAsync(ct);
        var roomNumbers = await _db.Rooms.Where(r => r.CompanyId == _currentUser.CompanyId)
            .ToDictionaryAsync(r => r.Id, r => r.RoomNumber, ct);
        return rows.Select(st => ToStayDto(st, roomNumbers.GetValueOrDefault(st.RoomId, ""))).ToList();
    }

    public async Task<IReadOnlyList<ReservationDto>> ArrivalsAsync(DateOnly date, CancellationToken ct = default)
    {
        var q = _db.Reservations
            .Include(r => r.Rooms).ThenInclude(rr => rr.RoomType)
            .Include(r => r.Rooms).ThenInclude(rr => rr.Room)
            .Where(r => r.CompanyId == _currentUser.CompanyId && !r.IsDeleted
                && r.ArrivalDate == date
                && (r.Status == ReservationStatus.Confirmed || r.Status == ReservationStatus.Tentative));
        var list = await q.OrderBy(r => r.GuestName).ToListAsync(ct);
        // Reuse the reservation projection via the service's public list on the ids.
        var ids = list.Select(r => r.Id).ToHashSet();
        var all = await _reservations.ListAsync(date, date, null, ct);
        return all.Where(d => ids.Contains(d.Id)).ToList();
    }

    /// <summary>Converts a nightly rate quoted in the booking's own currency
    /// into BASE money — the currency every folio, night-audit posting and
    /// report is denominated in.
    ///
    /// The currency is the booking's explicit <c>CurrencyId</c>, falling back to
    /// the guest category's (the currency that category's rates are quoted in).
    /// Base or unpriced bookings pass through untouched. The rate is the latest
    /// published on-or-before the arrival date — the "carried forward" behaviour
    /// the Exchange Rate screen documents — and a booking with NO rate at all
    /// refuses to check in, because posting a foreign number as if it were
    /// rupees is silently wrong money.</summary>
    private async Task<decimal> ToBaseCurrencyAsync(Reservation reservation, decimal amount, CancellationToken ct)
    {
        if (amount == 0m) return amount;

        var currencyId = reservation.CurrencyId;
        var categoryId = reservation.GuestCategoryId;
        if (currencyId is null && categoryId.HasValue)
        {
            currencyId = await _db.GuestCategories
                .Where(c => c.Id == categoryId.Value && c.CompanyId == _currentUser.CompanyId && !c.IsDeleted)
                .Select(c => (Guid?)c.CurrencyId)
                .FirstOrDefaultAsync(ct);
        }
        if (currencyId is null) return amount;

        var baseId = await _db.HotelCurrencies
            .Where(c => c.CompanyId == _currentUser.CompanyId && c.IsBaseCurrency && !c.IsDeleted)
            .Select(c => (Guid?)c.Id)
            .FirstOrDefaultAsync(ct);
        if (baseId is null || baseId == currencyId) return amount;

        var rate = await _db.ExchangeRates
                .Where(r => r.CompanyId == _currentUser.CompanyId && r.CurrencyId == currencyId
                    && !r.IsDeleted && r.RateDate <= reservation.ArrivalDate)
                .OrderByDescending(r => r.RateDate)
                .Select(r => (decimal?)r.AppliedRate)
                .FirstOrDefaultAsync(ct)
            ?? await _db.ExchangeRates
                .Where(r => r.CompanyId == _currentUser.CompanyId && r.CurrencyId == currencyId && !r.IsDeleted)
                .OrderByDescending(r => r.RateDate)
                .Select(r => (decimal?)r.AppliedRate)
                .FirstOrDefaultAsync(ct);

        if (rate is null || rate.Value <= 0m)
            throw new AppException(
                $"No exchange rate entered on or before {reservation.ArrivalDate:yyyy-MM-dd} — add it under Hotel → Exchange Rates before checking in.");

        return Math.Round(amount * rate.Value, 2);
    }

    public async Task<RoomStayDto> CheckInAsync(CheckInRequest request, CancellationToken ct = default)
    {
        var room = await _db.Rooms.FirstOrDefaultAsync(r => r.Id == request.RoomId && r.CompanyId == _currentUser.CompanyId && !r.IsDeleted, ct)
            ?? throw new AppException("Room not found.");
        var guest = await _db.Guests.FirstOrDefaultAsync(g => g.Id == request.GuestId && g.CompanyId == _currentUser.CompanyId && !g.IsDeleted, ct)
            ?? throw new AppException("Guest not found.");
        if (guest.IsDoNotRent)
            throw new AppException($"{guest.GuestName} is marked do-not-rent. An admin must clear it first.");
        if (request.ExpectedCheckOut < DateOnly.FromDateTime(DateTime.UtcNow))
            throw new AppException("Expected check-out cannot be in the past.");

        var occupied = await _db.RoomStays.AnyAsync(st => st.CompanyId == _currentUser.CompanyId && !st.IsDeleted
            && st.RoomId == room.Id && st.Status == RoomStayStatus.InHouse, ct);
        if (occupied) throw new AppException($"Room {room.RoomNumber} is already occupied.");

        var nightlyRate = request.NightlyRate ?? 0m;
        if (!request.NightlyRate.HasValue)
        {
            ReservationRoom? line = null;
            if (request.ReservationRoomId.HasValue)
                line = await _db.ReservationRooms.FirstOrDefaultAsync(rr => rr.Id == request.ReservationRoomId && rr.CompanyId == _currentUser.CompanyId, ct);
            else if (request.ReservationId.HasValue)
                line = await _db.ReservationRooms.FirstOrDefaultAsync(rr => rr.ReservationId == request.ReservationId && rr.CompanyId == _currentUser.CompanyId, ct);
            if (line != null) nightlyRate = line.NightlyRate;
        }
        if (nightlyRate < 0) throw new AppException("Nightly rate cannot be negative.");

        // Load the booking once: it drives the currency conversion here AND the
        // status flip further down (so the check-in doesn't query it twice).
        Reservation? reservation = request.ReservationId.HasValue
            ? await _db.Reservations.FirstOrDefaultAsync(
                r => r.Id == request.ReservationId.Value && r.CompanyId == _currentUser.CompanyId && !r.IsDeleted, ct)
            : null;

        // Multi-currency: a rate plan priced in a foreign guest category's
        // currency must land on the stay in BASE money — the night audit posts
        // base amounts and every folio balance is base. Converted ONCE, here,
        // with the rate for the arrival date (carried forward from the latest
        // entry, exactly as the Exchange Rate screen promises).
        if (reservation is not null)
            nightlyRate = await ToBaseCurrencyAsync(reservation, nightlyRate, ct);

        var stay = new RoomStay
        {
            Id = Guid.NewGuid(),
            CompanyId = _currentUser.CompanyId,
            BranchId = _currentUser.BranchId,
            ReservationId = request.ReservationId,
            ReservationRoomId = request.ReservationRoomId,
            RoomId = room.Id,
            GuestId = guest.Id,
            GuestName = string.IsNullOrWhiteSpace(request.GuestName) ? guest.GuestName : request.GuestName!,
            ExpectedCheckOut = request.ExpectedCheckOut,
            NightlyRate = nightlyRate,
            Status = RoomStayStatus.InHouse,
        };
        _db.RoomStays.Add(stay);

        var status = await GetOrCreateStatusAsync(room.Id, ct);
        status.Occupancy = RoomOccupancyStatus.Occupied;
        status.CurrentStayId = stay.Id;

        if (request.ReservationId.HasValue && reservation != null)
        {
            reservation.Status = ReservationStatus.CheckedIn;
        }
        if (request.ReservationRoomId.HasValue)
        {
            var line = await _db.ReservationRooms.FirstOrDefaultAsync(rr => rr.Id == request.ReservationRoomId && rr.CompanyId == _currentUser.CompanyId, ct);
            if (line != null) line.RoomId = room.Id;
        }

        await _db.SaveChangesAsync(ct);

        // Auto-create folio for this stay.
        try
        {
            var advance = 0m;
            if (stay.ReservationId.HasValue)
            {
                advance = await _db.Reservations.Where(r => r.Id == stay.ReservationId && r.CompanyId == _currentUser.CompanyId)
                    .Select(r => r.AdvanceAmount).FirstOrDefaultAsync(ct);
            }
            _db.Folios.Add(new Folio
            {
                Id = Guid.NewGuid(),
                CompanyId = _currentUser.CompanyId,
                BranchId = stay.BranchId ?? _currentUser.BranchId,
                RoomStayId = stay.Id,
                GuestId = stay.GuestId,
                GuestName = stay.GuestName,
                RoomNumber = room.RoomNumber,
                Status = FolioStatus.Open,
                AdvanceAmount = advance,
                OpenedAtUtc = DateTime.UtcNow,
            });
            await _db.SaveChangesAsync(ct);
        }
        catch { /* ignore */ }

        return ToStayDto(stay, room.RoomNumber);
    }

    public async Task<RoomStayDto> CheckOutAsync(Guid stayId, CancellationToken ct = default)
    {
        var stay = await _db.RoomStays.FirstOrDefaultAsync(st => st.Id == stayId && st.CompanyId == _currentUser.CompanyId && !st.IsDeleted, ct)
            ?? throw new AppException("Stay not found.");
        if (stay.Status != RoomStayStatus.InHouse) throw new AppException("This stay is already closed.");

        // A stay closes against its bill: an OPEN folio with money still owed
        // refuses here, so the counter's direct "Check out" button can never
        // strand an unpaid balance on a bill forever. The settle flow calls
        // this AFTER settling (folio = Settled), so Path A passes untouched,
        // and a stay with no folio has nothing owed.
        var folio = await _db.Folios.FirstOrDefaultAsync(f => f.RoomStayId == stayId
            && f.CompanyId == _currentUser.CompanyId && !f.IsDeleted, ct);
        if (folio != null && folio.Status == FolioStatus.Open)
        {
            // Hotel billing: post the service charge first so a guest who paid
            // the displayed balance (which includes it) passes the guard with
            // the real line on record — reports and the printed bill agree.
            await HotelBilling.EnsureServiceChargeAsync(_db, _currentUser, folio.Id, ct);
            var charged = await _db.FolioCharges
                .Where(c => c.FolioId == folio.Id && !c.IsDeleted)
                .SumAsync(c => (decimal?)c.Amount, ct) ?? 0m;
            var paid = folio.AdvanceAmount + (await _db.FolioPayments
                .Where(p => p.FolioId == folio.Id && !p.IsDeleted)
                .SumAsync(p => (decimal?)p.Amount, ct) ?? 0m);
            var balance = charged - paid;
            const decimal tolerance = 0.009m; // mirrors FolioServices.SettleAsync
            if (balance > tolerance)
                throw new AppException($"The bill still has a balance of {balance:0.00} due — settle it (Front Desk → Guest Bills) before checking out.");
        }

        stay.Status = RoomStayStatus.CheckedOut;
        stay.CheckOutAtUtc = DateTime.UtcNow;

        var status = await GetOrCreateStatusAsync(stay.RoomId, ct);
        status.Occupancy = RoomOccupancyStatus.Vacant;
        status.Housekeeping = RoomHousekeepingStatus.Dirty;
        status.CurrentStayId = null;

        if (stay.ReservationId.HasValue)
        {
            var stillInHouse = await _db.RoomStays.AnyAsync(st => st.CompanyId == _currentUser.CompanyId && !st.IsDeleted
                && st.ReservationId == stay.ReservationId && st.Status == RoomStayStatus.InHouse && st.Id != stay.Id, ct);
            if (!stillInHouse)
            {
                var reservation = await _db.Reservations.FirstOrDefaultAsync(r => r.Id == stay.ReservationId && r.CompanyId == _currentUser.CompanyId && !r.IsDeleted, ct);
                if (reservation != null)
                {
                    reservation.Status = ReservationStatus.CheckedOut;
                    // Ending the stay EARLY (or on time) closes the booking's
                    // departure to today: occupancy and revenue then count only
                    // the nights actually kept — the audit never posted the
                    // unused ones. A LATE departure keeps its original date
                    // (those nights were never posted either, so reports stay
                    // aligned with the charges on the bill).
                    // CK_Reservations_Dates demands Departure > Arrival, so a
                    // same-day in-out clamps to the earliest legal date.
                    var today = DateOnly.FromDateTime(DateTime.Today);
                    var closedTo = today > reservation.ArrivalDate ? today : reservation.ArrivalDate.AddDays(1);
                    if (reservation.DepartureDate > closedTo) reservation.DepartureDate = closedTo;
                }
            }
        }

        // The bell's one-off event (parked item 3): this room just turned
        // over — Vacant/Dirty is exactly what housekeeping must notice next.
        // Added in the SAME SaveChanges as the status flip, so the event can
        // never announce a room that didn't actually check out.
        var roomNumber = await _db.Rooms.Where(r => r.Id == stay.RoomId).Select(r => r.RoomNumber).FirstOrDefaultAsync(ct) ?? "";
        _db.Notifications.Add(new HotelNotification
        {
            CompanyId = stay.CompanyId,
            Kind = "RoomNeedsCleaning",
            Title = $"Room {roomNumber} needs cleaning",
            Body = $"{stay.GuestName} has left — the room is vacant and dirty.",
            RelatedId = stay.Id,
        });

        await _db.SaveChangesAsync(ct);
        return ToStayDto(stay, roomNumber);
    }

    public async Task<IReadOnlyList<RoomTypeAvailabilityDto>> GetAvailabilityAsync(DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        if (to < from) (from, to) = (to, from);
        if (to.DayNumber - from.DayNumber > 366) to = from.AddDays(366);

        var types = await _db.RoomTypes
            .Where(t => t.CompanyId == _currentUser.CompanyId && !t.IsDeleted && t.IsActive)
            .Select(t => new { t.Id, t.Name })
            .ToListAsync(ct);
        if (types.Count == 0) return Array.Empty<RoomTypeAvailabilityDto>();
        var typeIds = types.Select(t => t.Id).ToList();

        var rooms = await _db.Rooms
            .Where(r => r.CompanyId == _currentUser.CompanyId && !r.IsDeleted && r.IsActive && typeIds.Contains(r.RoomTypeId))
            .Select(r => new { r.Id, r.RoomTypeId })
            .ToListAsync(ct);
        var typeByRoom = rooms.ToDictionary(r => r.Id, r => r.RoomTypeId);

        var oooByType = new Dictionary<Guid, int>();
        var oooStatuses = await _db.RoomStatuses
            .Where(s => s.CompanyId == _currentUser.CompanyId && !s.IsDeleted && s.Occupancy == RoomOccupancyStatus.OutOfOrder)
            .Select(s => s.RoomId)
            .ToListAsync(ct);
        foreach (var roomId in oooStatuses)
            if (typeByRoom.TryGetValue(roomId, out var tid))
                oooByType[tid] = oooByType.TryGetValue(tid, out var n) ? n + 1 : 1;

        // In-house stays materialise as occupied rooms; reservations before
        // arrival hold their type. CheckedIn reservations are NOT counted here
        // — their stay already is — so nothing is double-booked.
        var stays = await _db.RoomStays
            .Where(st => st.CompanyId == _currentUser.CompanyId && !st.IsDeleted && st.Status == RoomStayStatus.InHouse)
            .Select(st => new { st.RoomId, st.CheckInAtUtc, st.ExpectedCheckOut })
            .ToListAsync(ct);
        var reservations = await _db.Reservations
            .Include(r => r.Rooms)
            .Where(r => r.CompanyId == _currentUser.CompanyId && !r.IsDeleted
                && (r.Status == ReservationStatus.Tentative || r.Status == ReservationStatus.Confirmed)
                && r.ArrivalDate < to && r.DepartureDate > from)
            .ToListAsync(ct);

        var result = new List<RoomTypeAvailabilityDto>();
        foreach (var type in types)
        {
            var total = rooms.Count(r => r.RoomTypeId == type.Id);
            var ooo = oooByType.TryGetValue(type.Id, out var o) ? o : 0;
            var worst = 0;
            for (var night = from; night < to; night = night.AddDays(1))
            {
                var demand = 0;
                foreach (var st in stays)
                {
                    if (!typeByRoom.TryGetValue(st.RoomId, out var tid) || tid != type.Id) continue;
                    if (DateOnly.FromDateTime(st.CheckInAtUtc) <= night && st.ExpectedCheckOut > night) demand++;
                }
                foreach (var r in reservations)
                {
                    if (r.ArrivalDate > night || r.DepartureDate <= night) continue;
                    demand += r.Rooms.Count(line => line.RoomTypeId == type.Id);
                }
                if (demand > worst) worst = demand;
            }
            result.Add(new RoomTypeAvailabilityDto
            {
                RoomTypeId = type.Id,
                RoomTypeName = type.Name,
                TotalRooms = total,
                Booked = worst,
                OutOfOrder = ooo,
                Available = Math.Max(0, total - ooo - worst),
            });
        }
        return result;
    }

    public async Task<RoomStayDto> ExtendStayAsync(Guid stayId, DateOnly expectedCheckOut, CancellationToken ct = default)
    {
        var stay = await _db.RoomStays
            .FirstOrDefaultAsync(st => st.Id == stayId && st.CompanyId == _currentUser.CompanyId && !st.IsDeleted, ct)
            ?? throw new AppException("Stay not found.");
        if (stay.Status != RoomStayStatus.InHouse) throw new AppException("Only an in-house stay can be extended.");
        if (expectedCheckOut <= stay.ExpectedCheckOut)
            throw new AppException("The new check-out date must be after the current one.");
        if (expectedCheckOut <= DateOnly.FromDateTime(DateTime.Today))
            throw new AppException("The new check-out date must be in the future.");

        stay.ExpectedCheckOut = expectedCheckOut;

        // Keep the booking in step: occupancy and revenue read
        // Reservation.DepartureDate, not the stay. Never SHORTEN it — a booking
        // that already runs later than the stay stays as it is.
        if (stay.ReservationId.HasValue)
        {
            var reservation = await _db.Reservations.FirstOrDefaultAsync(
                r => r.Id == stay.ReservationId.Value && r.CompanyId == _currentUser.CompanyId && !r.IsDeleted, ct);
            if (reservation != null && reservation.DepartureDate < expectedCheckOut)
                reservation.DepartureDate = expectedCheckOut;
        }

        await _db.SaveChangesAsync(ct);
        var roomNumber = await _db.Rooms.Where(r => r.Id == stay.RoomId).Select(r => r.RoomNumber).FirstOrDefaultAsync(ct) ?? "";
        return ToStayDto(stay, roomNumber);
    }

    public async Task<RoomStayDto> MoveRoomAsync(Guid stayId, Guid roomId, CancellationToken ct = default)
    {
        var stay = await _db.RoomStays
            .FirstOrDefaultAsync(st => st.Id == stayId && st.CompanyId == _currentUser.CompanyId && !st.IsDeleted, ct)
            ?? throw new AppException("Stay not found.");
        if (stay.Status != RoomStayStatus.InHouse) throw new AppException("Only an in-house guest can be moved.");
        if (roomId == stay.RoomId) throw new AppException("The guest is already in that room.");

        var target = await _db.Rooms.FirstOrDefaultAsync(
                r => r.Id == roomId && r.CompanyId == _currentUser.CompanyId && !r.IsDeleted && r.IsActive, ct)
            ?? throw new AppException("Room not found.");

        var targetStatus = await _db.RoomStatuses.FirstOrDefaultAsync(
            s => s.RoomId == roomId && s.CompanyId == _currentUser.CompanyId && !s.IsDeleted, ct);
        if (targetStatus != null && targetStatus.Occupancy != RoomOccupancyStatus.Vacant)
            throw new AppException("That room is not vacant.");
        if (targetStatus != null && targetStatus.Housekeeping == RoomHousekeepingStatus.Dirty)
            throw new AppException("That room has not been cleaned yet.");

        var oldRoomId = stay.RoomId;
        stay.RoomId = target.Id;

        // The folio's room number is denormalised — the bill must follow the
        // guest, or it would keep printing the old room forever.
        var folio = await _db.Folios.FirstOrDefaultAsync(
            f => f.RoomStayId == stay.Id && f.CompanyId == _currentUser.CompanyId && !f.IsDeleted, ct);
        if (folio != null) folio.RoomNumber = target.RoomNumber;

        // The booking's room line follows too, when check-in assigned one.
        if (stay.ReservationId.HasValue)
        {
            var line = await _db.ReservationRooms.FirstOrDefaultAsync(
                rr => rr.ReservationId == stay.ReservationId.Value && rr.RoomId == oldRoomId
                    && rr.CompanyId == _currentUser.CompanyId && !rr.IsDeleted, ct);
            if (line != null) line.RoomId = target.Id;
        }

        // Old room: free + needs cleaning (the guest's things just left it).
        var oldStatus = await _db.RoomStatuses.FirstOrDefaultAsync(
            s => s.RoomId == oldRoomId && s.CompanyId == _currentUser.CompanyId && !s.IsDeleted, ct);
        if (oldStatus != null)
        {
            oldStatus.Occupancy = RoomOccupancyStatus.Vacant;
            oldStatus.Housekeeping = RoomHousekeepingStatus.Dirty;
            oldStatus.CurrentStayId = null;
        }

        // New room: occupied by this stay.
        if (targetStatus == null)
        {
            targetStatus = new RoomStatus
            {
                Id = Guid.NewGuid(),
                CompanyId = _currentUser.CompanyId,
                RoomId = target.Id,
            };
            _db.RoomStatuses.Add(targetStatus);
        }
        targetStatus.Occupancy = RoomOccupancyStatus.Occupied;
        targetStatus.CurrentStayId = stay.Id;

        await _db.SaveChangesAsync(ct);
        return ToStayDto(stay, target.RoomNumber);
    }

    private async Task<RoomStatus> GetOrCreateStatusAsync(Guid roomId, CancellationToken ct)
    {
        var status = await _db.RoomStatuses.FirstOrDefaultAsync(s => s.CompanyId == _currentUser.CompanyId && s.RoomId == roomId && !s.IsDeleted, ct);
        if (status == null)
        {
            status = new RoomStatus { CompanyId = _currentUser.CompanyId, RoomId = roomId };
            _db.RoomStatuses.Add(status);
        }
        return status;
    }

    private static RoomStayDto ToStayDto(RoomStay st, string roomNumber) => new()
    {
        Id = st.Id,
        RoomId = st.RoomId,
        RoomNumber = roomNumber,
        GuestId = st.GuestId,
        GuestName = st.GuestName,
        CheckInAtUtc = st.CheckInAtUtc,
        ExpectedCheckOut = st.ExpectedCheckOut,
        CheckOutAtUtc = st.CheckOutAtUtc,
        Status = st.Status.ToString(),
    };
}

// ---- Housekeeping ---------------------------------------------------------

public interface IHotelHousekeepingService
{
    Task<RoomBoardRowDto> SetStatusAsync(Guid roomId, HousekeepingUpdateRequest request, CancellationToken ct = default);
}

public class HotelHousekeepingService : IHotelHousekeepingService
{
    private readonly MasterPosDbContext _db;
    private readonly ICurrentUserContext _currentUser;
    private readonly IHotelFrontDeskService _frontDesk;
    public HotelHousekeepingService(MasterPosDbContext db, ICurrentUserContext currentUser, IHotelFrontDeskService frontDesk)
    { _db = db; _currentUser = currentUser; _frontDesk = frontDesk; }

    public async Task<RoomBoardRowDto> SetStatusAsync(Guid roomId, HousekeepingUpdateRequest request, CancellationToken ct = default)
    {
        var room = await _db.Rooms.FirstOrDefaultAsync(r => r.Id == roomId && r.CompanyId == _currentUser.CompanyId && !r.IsDeleted, ct)
            ?? throw new AppException("Room not found.");

        var status = await _db.RoomStatuses.FirstOrDefaultAsync(s => s.CompanyId == _currentUser.CompanyId && s.RoomId == roomId && !s.IsDeleted, ct);
        if (status == null)
        {
            status = new RoomStatus { CompanyId = _currentUser.CompanyId, RoomId = roomId };
            _db.RoomStatuses.Add(status);
        }
        if (!string.IsNullOrWhiteSpace(request.Occupancy))
            status.Occupancy = HotelEnum.Parse<RoomOccupancyStatus>(request.Occupancy, "occupancy");
        if (!string.IsNullOrWhiteSpace(request.Housekeeping))
            status.Housekeeping = HotelEnum.Parse<RoomHousekeepingStatus>(request.Housekeeping, "housekeeping");
        status.Notes = string.IsNullOrWhiteSpace(request.Notes) ? status.Notes : request.Notes.Trim();
        await _db.SaveChangesAsync(ct);

        var board = await _frontDesk.RoomBoardAsync(ct);
        return board.First(r => r.RoomId == roomId);
    }
}

// ---- Night audit ----------------------------------------------------------

public interface IHotelNightAuditService
{
    Task<NightAuditDto> GetAsync(CancellationToken ct = default);
    Task<NightAuditDto> RunAsync(RunNightAuditRequest request, CancellationToken ct = default);

    /// <summary>Undoes the most recent night audit (see
    /// <see cref="HotelNightAuditService.ReopenAsync"/>).</summary>
    Task<NightAuditDto> ReopenAsync(string reason, CancellationToken ct = default);
}

public class HotelNightAuditService : IHotelNightAuditService
{
    private readonly MasterPosDbContext _db;
    private readonly ICurrentUserContext _currentUser;
    private readonly IHotelFolioService _folios;
    public HotelNightAuditService(MasterPosDbContext db, ICurrentUserContext currentUser, IHotelFolioService folios)
    { _db = db; _currentUser = currentUser; _folios = folios; }

    public async Task<NightAuditDto> GetAsync(CancellationToken ct = default)
    {
        var businessDate = await CurrentBusinessDateAsync(ct);
        var inHouseQuery = _db.RoomStays.Where(st => st.CompanyId == _currentUser.CompanyId && !st.IsDeleted && st.Status == RoomStayStatus.InHouse);
        var inHouse = await inHouseQuery.CountAsync(ct);
        var roomChargeAmount = await inHouseQuery.SumAsync(st => st.NightlyRate, ct);
        var arrivals = await _db.Reservations.CountAsync(r => r.CompanyId == _currentUser.CompanyId && !r.IsDeleted
            && r.ArrivalDate == businessDate && (r.Status == ReservationStatus.Confirmed || r.Status == ReservationStatus.Tentative), ct);
        var departures = await _db.RoomStays.CountAsync(st => st.CompanyId == _currentUser.CompanyId && !st.IsDeleted
            && st.Status == RoomStayStatus.InHouse && st.ExpectedCheckOut <= businessDate, ct);
        var dirty = await _db.RoomStatuses.CountAsync(s => s.CompanyId == _currentUser.CompanyId && !s.IsDeleted
            && s.Housekeeping == RoomHousekeepingStatus.Dirty && s.Occupancy != RoomOccupancyStatus.OutOfOrder, ct);
        var last = await _db.HotelDayEnds.Where(d => d.CompanyId == _currentUser.CompanyId && !d.IsDeleted)
            .OrderByDescending(d => d.BusinessDate).FirstOrDefaultAsync(ct);

        return new NightAuditDto
        {
            BusinessDate = businessDate,
            NextBusinessDate = businessDate.AddDays(1),
            LastRunAtUtc = last?.RunAtUtc,
            InHouse = inHouse,
            ArrivalsDue = arrivals,
            DeparturesDue = departures,
            DirtyRooms = dirty,
            PendingItems = arrivals + departures,
            RoomChargeCount = inHouse,
            RoomChargeAmount = roomChargeAmount,
            LastNotes = last?.Notes,
        };
    }

    public async Task<NightAuditDto> RunAsync(RunNightAuditRequest request, CancellationToken ct = default)
    {
        var businessDate = await CurrentBusinessDateAsync(ct);
        var already = await _db.HotelDayEnds.AnyAsync(d => d.CompanyId == _currentUser.CompanyId && !d.IsDeleted && d.BusinessDate == businessDate, ct);
        if (already) throw new AppException($"The night audit has already been run for {businessDate:yyyy-MM-dd}.");

        // Never close a day that has not happened yet. CurrentBusinessDateAsync
        // is "last closed + 1", so an accidental SECOND run (double-click on
        // Run) computes TOMORROW as the business date and sails past the guard
        // above — it would post tomorrow's room night early and push the
        // business date permanently a day ahead of the calendar (each further
        // run closing an even later date). Refused as a clean 400 instead; the
        // date catches up on its own when that day actually arrives.
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        if (businessDate > today)
            throw new AppException($"The night audit has already been run for {businessDate.AddDays(-1):yyyy-MM-dd} — {businessDate:yyyy-MM-dd} has not started yet.");

        // Overdue arrivals that never checked in become no-shows — priced with
        // the SAME policy verdict the manual No-show button applies (review F7:
        // this flip used to bypass pricing, silently leaking the fee the policy
        // was owed while "first verdict sticks" made it un-collectable later).
        // Rooms must come along: FirstNight/PercentOfStay price from them.
        var overdue = await _db.Reservations
            .Include(r => r.Rooms)
            .Where(r => r.CompanyId == _currentUser.CompanyId && !r.IsDeleted
                && r.ArrivalDate < businessDate && (r.Status == ReservationStatus.Confirmed || r.Status == ReservationStatus.Tentative))
            .ToListAsync(ct);
        foreach (var r in overdue)
        {
            await HotelCancellationPricing.PriceAsync(_db, _currentUser, r, ReservationStatus.NoShow, ct);
            r.Status = ReservationStatus.NoShow;
        }

        // Post room-night charges for every in-house folio up to the night being closed.
        await _folios.PostRoomChargesAsync(businessDate, ct);

        _db.HotelDayEnds.Add(new HotelDayEnd
        {
            CompanyId = _currentUser.CompanyId,
            BranchId = _currentUser.BranchId,
            BusinessDate = businessDate,
            Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim(),
        });
        await _db.SaveChangesAsync(ct);
        return await GetAsync(ct);
    }

    /// <summary>Undoes the MOST RECENT night audit: reverses the room-night
    /// charges it posted (linked negative rows — the same shape as a charge
    /// void, so history is kept) and removes the day-end record, which rolls
    /// the business date back one day so the audit can be run again.
    ///
    /// Guards: there must BE a day-end row. Folios that have SETTLED (or been
    /// voided) since the audit are closed history: their charges stay exactly
    /// as posted — reversing them would be a credit note against a closed
    /// bill, and refusing the WHOLE reopen because of them trapped the auditor
    /// (the bills blocking the reopen were precisely the ones that could no
    /// longer be voided — review R2.1). Everything else reverses normally; a
    /// re-run never re-touches the closed folios, because they are no longer
    /// in-house. The no-shows the audit marked are deliberately NOT reverted:
    /// it never recorded which ones it flipped, so those are re-statused by
    /// hand.</summary>
    public async Task<NightAuditDto> ReopenAsync(string reason, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(reason))
            throw new AppException("A reason is required to reopen the night audit.");

        var latest = await _db.HotelDayEnds
            .Where(d => d.CompanyId == _currentUser.CompanyId && !d.IsDeleted)
            .OrderByDescending(d => d.BusinessDate)
            .FirstOrDefaultAsync(ct)
            ?? throw new AppException("No night audit has been run yet.");

        var why = reason.Trim();
        var charges = await _db.FolioCharges
            .Where(c => c.CompanyId == _currentUser.CompanyId && !c.IsDeleted
                && c.ChargeType == FolioChargeType.Room
                && c.BusinessDate == latest.BusinessDate
                && c.Amount > 0 && c.SourceChargeId == null)
            .ToListAsync(ct);

        if (charges.Count > 0)
        {
            var folioIds = charges.Select(c => c.FolioId).Distinct().ToList();
            // Closed folios (settled or voided) keep their audit charges:
            // they are history and cannot be voided either. Skipping them —
            // instead of refusing the whole reopen — is what makes the undo
            // usable after guests have already paid and left; a re-run never
            // re-touches them because they are no longer in-house.
            var closedIds = await _db.Folios
                .Where(f => folioIds.Contains(f.Id) && !f.IsDeleted && f.Status != FolioStatus.Open)
                .Select(f => f.Id)
                .ToListAsync(ct);
            charges = charges.Where(c => !closedIds.Contains(c.FolioId)).ToList();

            foreach (var c in charges)
            {
                var description = $"Reversal — night audit {latest.BusinessDate:yyyy-MM-dd} reopened ({why})";
                _db.FolioCharges.Add(new FolioCharge
                {
                    Id = Guid.NewGuid(),
                    CompanyId = _currentUser.CompanyId,
                    FolioId = c.FolioId,
                    ChargeType = c.ChargeType,
                    Description = description.Length <= 250 ? description : description[..250],
                    Quantity = c.Quantity,
                    UnitPrice = -c.UnitPrice,
                    Amount = -c.Amount,
                    BusinessDate = c.BusinessDate,
                    SourceChargeId = c.Id,
                    PostedAtUtc = DateTime.UtcNow,
                });
            }
        }

        _db.HotelDayEnds.Remove(latest);
        await _db.SaveChangesAsync(ct);
        return await GetAsync(ct);
    }

    private async Task<DateOnly> CurrentBusinessDateAsync(CancellationToken ct)
    {
        var last = await _db.HotelDayEnds.Where(d => d.CompanyId == _currentUser.CompanyId && !d.IsDeleted)
            .OrderByDescending(d => d.BusinessDate).FirstOrDefaultAsync(ct);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        return last == null ? today : last.BusinessDate.AddDays(1);
    }
}
