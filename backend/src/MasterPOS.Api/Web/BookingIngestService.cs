using MasterPOS.Application.Common;
using MasterPOS.Application.Hotel;
using MasterPOS.Domain.Auth;
using MasterPOS.Domain.Hotel;
using MasterPOS.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace MasterPOS.Api.Web;

// ---- Public shapes (the booking page's contract) --------------------------

/// <summary>One bookable room type for the requested range.</summary>
/// <param name="Available">Worst-night free count for these dates (0 = full).</param>
public record PublicRoomTypeAvailabilityDto(
    Guid RoomTypeId, string Name, decimal NightlyRate, int Available, int TotalRooms);

public record PublicAvailabilityDto(
    DateOnly FromDate, DateOnly ToDate, IReadOnlyList<PublicRoomTypeAvailabilityDto> RoomTypes);

/// <summary>What the public form submits. The server re-validates everything.</summary>
public record PublicBookingRequest(
    string GuestName,
    string Phone,
    DateOnly ArrivalDate,
    DateOnly DepartureDate,
    Guid RoomTypeId,
    int Rooms,
    int Adults,
    int Children);

public record PublicBookingDto(
    string ReservationNumber, Guid ReservationId, DateOnly ArrivalDate, DateOnly DepartureDate, decimal NightlyRate);

/// <summary>
/// The booking engine's ingest — turns the public <c>/book</c> page's calls
/// into ordinary hotel records.
///
/// Same doctrine as <see cref="WebOrderIngestService"/>: the tenant/branch are
/// resolved server-side (exactly one company — OnPrem is single-company by
/// construction), a dedicated service principal runs the REAL guarded services
/// (<see cref="ServicePrincipal"/>), and every rule the front desk lives under
/// applies here too — the availability gate is the same
/// <c>GetAvailabilityAsync</c> the booking screen reads, reservations go
/// through the ordinary <c>CreateAsync</c> (race-safe numbering and all), and
/// guests match by PHONE the way website ordering matches customers, so a
/// repeat booker stays one guest.
/// </summary>
public sealed class BookingIngestService
{
    private const int MaxRoomsPerBooking = 5;
    private const int MaxAdults = 20;
    private const int MaxAdvanceDays = 366;
    private const int MaxNameLength = 120;
    private const int MaxPhoneLength = 30;

    private readonly MasterPosDbContext _db;
    private readonly IPasswordHasher<User> _passwordHasher;
    private readonly IHttpContextAccessor _http;
    private readonly BookingEngineOptions _options;
    private readonly IHotelFrontDeskService _frontDesk;
    private readonly IHotelReservationService _reservations;
    private readonly IHotelGuestService _guests;

    public BookingIngestService(
        MasterPosDbContext db,
        IPasswordHasher<User> passwordHasher,
        IHttpContextAccessor http,
        BookingEngineOptions options,
        IHotelFrontDeskService frontDesk,
        IHotelReservationService reservations,
        IHotelGuestService guests)
    {
        _db = db;
        _passwordHasher = passwordHasher;
        _http = http;
        _options = options;
        _frontDesk = frontDesk;
        _reservations = reservations;
        _guests = guests;
    }

    /// <summary>Priced, bookable room types for a date range: the front desk's
    /// worst-night availability joined with the DEFAULT rate plan's prices.
    /// Types the default plan has no rate for are simply not offered — the
    /// seeded plan ships unpriced, so a fresh install shows an empty list
    /// until the operator prices it (which is the correct behavior: a 0.00
    /// online rate would be worse than none).</summary>
    public async Task<PublicAvailabilityDto> GetAvailabilityAsync(DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        if (to <= from)
            throw new AppException("Departure must be after arrival.");

        var (companyId, branchId, userId) = await ResolveTenantAsync(ct);
        Impersonate(companyId, branchId, userId);

        var plan = await DefaultPlanAsync(companyId, ct);
        var rates = await _db.RatePlanRates
            .AsNoTracking()
            .Where(r => r.RatePlanId == plan.Id && r.CompanyId == companyId && !r.IsDeleted)
            .ToListAsync(ct);
        var rateByType = rates.ToDictionary(r => r.RoomTypeId, r => r.NightlyRate);

        var availability = await _frontDesk.GetAvailabilityAsync(from, to, ct);
        var roomTypes = availability
            .Where(a => rateByType.ContainsKey(a.RoomTypeId))
            .Select(a => new PublicRoomTypeAvailabilityDto(
                a.RoomTypeId, a.RoomTypeName, rateByType[a.RoomTypeId], a.Available, a.TotalRooms))
            .OrderBy(t => t.NightlyRate)
            .ThenBy(t => t.Name)
            .ToList();

        return new PublicAvailabilityDto(from, to, roomTypes);
    }

    /// <summary>Places one online booking: availability-checked against the
    /// SAME numbers the front desk sees, priced from the default plan, guest
    /// matched by phone (created minimally if new), status Confirmed so it
    /// lands in the arrivals list like any other booking.</summary>
    public async Task<PublicBookingDto> CreateBookingAsync(PublicBookingRequest request, CancellationToken ct = default)
    {
        // Shape checks BEFORE any work — a public endpoint must not burn
        // tenant queries on garbage.
        var name = request.GuestName?.Trim() ?? string.Empty;
        var phone = request.Phone?.Trim() ?? string.Empty;
        if (name.Length == 0) throw new AppException("Guest name is required.");
        if (name.Length > MaxNameLength) throw new AppException($"Guest name must be at most {MaxNameLength} characters.");
        if (phone.Length == 0) throw new AppException("Phone number is required.");
        if (phone.Length > MaxPhoneLength) throw new AppException($"Phone number must be at most {MaxPhoneLength} characters.");
        if (request.DepartureDate <= request.ArrivalDate) throw new AppException("Departure must be after arrival.");
        if (request.ArrivalDate < DateOnly.FromDateTime(DateTime.Today))
            throw new AppException("Arrival cannot be in the past.");
        if (request.ArrivalDate > DateOnly.FromDateTime(DateTime.Today).AddDays(MaxAdvanceDays))
            throw new AppException($"Bookings can be made up to {MaxAdvanceDays} days ahead.");
        if (request.Rooms < 1 || request.Rooms > MaxRoomsPerBooking)
            throw new AppException($"Between 1 and {MaxRoomsPerBooking} rooms per booking.");
        if (request.Adults < 1 || request.Adults > MaxAdults)
            throw new AppException($"Between 1 and {MaxAdults} adults per booking.");
        if (request.Children < 0) throw new AppException("Children cannot be negative.");

        var (companyId, branchId, userId) = await ResolveTenantAsync(ct);
        Impersonate(companyId, branchId, userId);

        // Price + availability through the REAL services: the online booker
        // gets exactly the front desk's numbers (worst night, out-of-order
        // rooms subtracted, holds counted), never a parallel calculation.
        var plan = await DefaultPlanAsync(companyId, ct);
        var rate = await _db.RatePlanRates.AsNoTracking().FirstOrDefaultAsync(
                r => r.RatePlanId == plan.Id && r.RoomTypeId == request.RoomTypeId
                    && r.CompanyId == companyId && !r.IsDeleted, ct)
            ?? throw new AppException("That room type cannot be booked online.");

        var availability = await _frontDesk.GetAvailabilityAsync(request.ArrivalDate, request.DepartureDate, ct);
        var slot = availability.FirstOrDefault(a => a.RoomTypeId == request.RoomTypeId)
            ?? throw new AppException("That room type cannot be booked online.");
        if (slot.Available < request.Rooms)
            throw new AppException(slot.Available <= 0
                ? "That room type is fully booked for these dates."
                : $"Only {slot.Available} room(s) of that type are free for these dates.");

        // The phone identifies a repeat booker — same guest, like website
        // ordering's customer match; otherwise the minimal guest the hotel
        // master expects (ID/visa details come at check-in).
        var guest = await _db.Guests.AsNoTracking().FirstOrDefaultAsync(
            g => g.CompanyId == companyId && !g.IsDeleted && g.Phone == phone, ct);
        Guid guestId;
        if (guest != null)
        {
            guestId = guest.Id;
        }
        else
        {
            var created = await _guests.CreateAsync(new UpsertGuestRequest
            {
                GuestName = name,
                Phone = phone,
                IsActive = true,
            }, ct);
            guestId = created.Id;
        }

        var reservation = await _reservations.CreateAsync(new UpsertReservationRequest
        {
            GuestId = guestId,
            GuestCategoryId = plan.GuestCategoryId,
            RatePlanId = plan.Id,
            ArrivalDate = request.ArrivalDate,
            DepartureDate = request.DepartureDate,
            Adults = request.Adults,
            Children = request.Children,
            Source = "Online",
            Status = "Confirmed",
            AdvanceAmount = 0m,
            // One line PER room, exactly like the booking screen builds it.
            Rooms = Enumerable.Range(0, request.Rooms)
                .Select(_ => new ReservationRoomInput { RoomTypeId = request.RoomTypeId, NightlyRate = rate.NightlyRate })
                .ToList(),
        }, ct);

        // The bell's one-off event: an online booking is the thing a desk
        // working another screen must notice (slice 6).
        _db.Notifications.Add(new Domain.Hotel.HotelNotification
        {
            CompanyId = companyId,
            Kind = "OnlineBooking",
            Title = $"New online booking {reservation.ReservationNumber}",
            Body = $"{name} · {request.Rooms} room(s) · {request.ArrivalDate:yyyy-MM-dd} → {request.DepartureDate:yyyy-MM-dd}",
            RelatedId = reservation.Id,
        });
        await _db.SaveChangesAsync(ct);

        return new PublicBookingDto(
            reservation.ReservationNumber, reservation.Id, request.ArrivalDate, request.DepartureDate, rate.NightlyRate);
    }

    // ---- tenant / principal ------------------------------------------------

    /// <summary>The install's ONE company and its primary branch — resolved
    /// from configuration first (BookingEngine:CompanyId/BranchId, pinned by
    /// tests and by installs with a history of throwaway tenants), else from
    /// the database: OnPrem is single-company by construction, and anything
    /// else is a configuration this endpoint refuses to guess at.</summary>
    private async Task<(Guid CompanyId, Guid BranchId, Guid UserId)> ResolveTenantAsync(CancellationToken ct)
    {
        Guid companyId;
        if (_options.CompanyId is { } pinnedCompany)
        {
            var exists = await _db.Companies.AsNoTracking()
                .AnyAsync(c => c.Id == pinnedCompany && !c.IsDeleted, ct);
            if (!exists) throw new AppException("The configured booking company no longer exists.");
            companyId = pinnedCompany;
        }
        else
        {
            var companies = await _db.Companies.AsNoTracking()
                .Where(c => !c.IsDeleted)
                .Select(c => c.Id)
                .ToListAsync(ct);
            if (companies.Count != 1)
                throw new AppException("Online booking needs exactly one company on this server (or BookingEngine:CompanyId set).");
            companyId = companies[0];
        }

        Guid branchId;
        if (_options.BranchId is { } pinnedBranch)
        {
            var exists = await _db.Branches.AsNoTracking()
                .AnyAsync(b => b.Id == pinnedBranch && b.CompanyId == companyId && b.IsActive && !b.IsDeleted, ct);
            if (!exists) throw new AppException("The configured booking branch no longer exists.");
            branchId = pinnedBranch;
        }
        else
        {
            var branches = await _db.Branches.AsNoTracking()
                .Where(b => b.CompanyId == companyId && b.IsActive && !b.IsDeleted)
                .ToListAsync(ct);
            var branch = branches.FirstOrDefault(b => b.IsPrimary)
                ?? (branches.Count == 1 ? branches[0] : null)
                ?? throw new AppException("The shop has no active branch, so online booking cannot be routed.");
            branchId = branch.Id;
        }

        var userId = await ServicePrincipal.EnsureServiceUserAsync(_db, _passwordHasher, companyId, branchId, ct);
        return (companyId, branchId, userId);
    }

    private void Impersonate(Guid companyId, Guid branchId, Guid userId)
    {
        var http = _http.HttpContext
            ?? throw new AppException("This booking needs an HTTP request context.");
        ServicePrincipal.Impersonate(http, companyId, branchId, userId);
    }

    private async Task<RatePlan> DefaultPlanAsync(Guid companyId, CancellationToken ct)
        => await _db.RatePlans.AsNoTracking().FirstOrDefaultAsync(
                p => p.CompanyId == companyId && p.IsDefault && p.IsActive && !p.IsDeleted, ct)
            ?? throw new AppException("No default rate plan is configured — price the default plan before taking online bookings.");
}
