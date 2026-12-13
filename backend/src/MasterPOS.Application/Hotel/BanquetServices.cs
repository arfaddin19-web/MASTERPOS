using MasterPOS.Application.Common;
using MasterPOS.Domain.Common;
using MasterPOS.Domain.Hotel;
using MasterPOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MasterPOS.Application.Hotel;

// HMS Banquet (section-3 slice 5) — masters (halls, packages) and the event
// bookings themselves. The heart of the booking side is the conflict guard:
// one live booking per hall per date.

// ---- Halls ----------------------------------------------------------------

public class BanquetHallDto
{
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    public int Capacity { get; set; }
    public string? Location { get; set; }
    public string? Notes { get; set; }
    public bool IsActive { get; set; }
}

public class UpsertBanquetHallRequest
{
    public string Name { get; set; } = null!;
    public int Capacity { get; set; }
    public string? Location { get; set; }
    public string? Notes { get; set; }
    public bool IsActive { get; set; } = true;
}

// ---- Packages -------------------------------------------------------------

public class BanquetPackageDto
{
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public decimal Price { get; set; }
    public bool IsActive { get; set; }
}

public class UpsertBanquetPackageRequest
{
    public string Name { get; set; } = null!;
    public string? Description { get; set; }
    public decimal Price { get; set; }
    public bool IsActive { get; set; } = true;
}

// ---- Bookings -------------------------------------------------------------

public class BanquetBookingDto
{
    public Guid Id { get; set; }
    public Guid BanquetHallId { get; set; }
    public string HallName { get; set; } = "";
    public Guid? BanquetPackageId { get; set; }
    public string? PackageName { get; set; }
    public string EventName { get; set; } = "";
    public string CustomerName { get; set; } = "";
    public string Phone { get; set; } = "";
    public Guid? PartyId { get; set; }
    public DateOnly EventDate { get; set; }
    public TimeOnly? StartTime { get; set; }
    public TimeOnly? EndTime { get; set; }
    public int ExpectedPax { get; set; }
    public string Status { get; set; } = "";
    public decimal Rate { get; set; }
    public decimal AdvanceAmount { get; set; }
    public string? Notes { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}

public class UpsertBanquetBookingRequest
{
    public Guid BanquetHallId { get; set; }
    public Guid? BanquetPackageId { get; set; }
    public string EventName { get; set; } = null!;
    public string CustomerName { get; set; } = null!;
    public string Phone { get; set; } = null!;
    public Guid? PartyId { get; set; }
    public DateOnly EventDate { get; set; }
    public TimeOnly? StartTime { get; set; }
    public TimeOnly? EndTime { get; set; }
    public int ExpectedPax { get; set; }
    public decimal Rate { get; set; }
    public decimal AdvanceAmount { get; set; }
    public string? Notes { get; set; }
}

/// <summary>Status flip body for PATCH banquet/bookings/{id}/status.</summary>
public class SetBanquetBookingStatusRequest
{
    public string Status { get; set; } = null!;
}

// ---- Service --------------------------------------------------------------

public interface IHotelBanquetService
{
    Task<IReadOnlyList<BanquetHallDto>> ListHallsAsync(bool activeOnly = true, CancellationToken ct = default);
    Task<BanquetHallDto> CreateHallAsync(UpsertBanquetHallRequest request, CancellationToken ct = default);
    Task<BanquetHallDto> UpdateHallAsync(Guid id, UpsertBanquetHallRequest request, CancellationToken ct = default);
    Task<BanquetHallDto> SetHallActiveAsync(Guid id, bool isActive, CancellationToken ct = default);

    Task<IReadOnlyList<BanquetPackageDto>> ListPackagesAsync(bool activeOnly = true, CancellationToken ct = default);
    Task<BanquetPackageDto> CreatePackageAsync(UpsertBanquetPackageRequest request, CancellationToken ct = default);
    Task<BanquetPackageDto> UpdatePackageAsync(Guid id, UpsertBanquetPackageRequest request, CancellationToken ct = default);
    Task<BanquetPackageDto> SetPackageActiveAsync(Guid id, bool isActive, CancellationToken ct = default);

    Task<IReadOnlyList<BanquetBookingDto>> ListBookingsAsync(DateOnly? from = null, DateOnly? to = null, string? status = null, CancellationToken ct = default);
    Task<BanquetBookingDto> CreateBookingAsync(UpsertBanquetBookingRequest request, CancellationToken ct = default);
    Task<BanquetBookingDto> UpdateBookingAsync(Guid id, UpsertBanquetBookingRequest request, CancellationToken ct = default);
    Task<BanquetBookingDto> SetBookingStatusAsync(Guid id, string status, CancellationToken ct = default);
}

public class HotelBanquetService : IHotelBanquetService
{
    private readonly MasterPosDbContext _db;
    private readonly ICurrentUserContext _currentUser;

    public HotelBanquetService(MasterPosDbContext db, ICurrentUserContext currentUser)
    {
        _db = db;
        _currentUser = currentUser;
    }

    // ---- halls ------------------------------------------------------------

    public async Task<IReadOnlyList<BanquetHallDto>> ListHallsAsync(bool activeOnly = true, CancellationToken ct = default)
    {
        var q = _db.BanquetHalls.AsNoTracking()
            .Where(h => h.CompanyId == _currentUser.CompanyId && !h.IsDeleted);
        if (activeOnly) q = q.Where(h => h.IsActive);
        var list = await q.OrderBy(h => h.Name).ToListAsync(ct);
        return list.Select(ToDto).ToList();
    }

    public async Task<BanquetHallDto> CreateHallAsync(UpsertBanquetHallRequest request, CancellationToken ct = default)
    {
        var name = RequireName(request.Name, "hall");
        if (request.Capacity <= 0) throw new AppException("Capacity must be greater than zero.");
        await EnsureHallNameFreeAsync(name, null, ct);

        var hall = new BanquetHall
        {
            Id = Guid.NewGuid(),
            CompanyId = _currentUser.CompanyId,
            Name = name,
            Capacity = request.Capacity,
            Location = TrimOrNull(request.Location, 200),
            Notes = TrimOrNull(request.Notes, 500),
            IsActive = request.IsActive,
        };
        _db.BanquetHalls.Add(hall);
        await _db.SaveChangesAsync(ct);
        return ToDto(hall);
    }

    public async Task<BanquetHallDto> UpdateHallAsync(Guid id, UpsertBanquetHallRequest request, CancellationToken ct = default)
    {
        var hall = await OwnedHallAsync(id, ct);
        var name = RequireName(request.Name, "hall");
        if (request.Capacity <= 0) throw new AppException("Capacity must be greater than zero.");
        await EnsureHallNameFreeAsync(name, id, ct);

        hall.Name = name;
        hall.Capacity = request.Capacity;
        hall.Location = TrimOrNull(request.Location, 200);
        hall.Notes = TrimOrNull(request.Notes, 500);
        hall.IsActive = request.IsActive;
        await _db.SaveChangesAsync(ct);
        return ToDto(hall);
    }

    public async Task<BanquetHallDto> SetHallActiveAsync(Guid id, bool isActive, CancellationToken ct = default)
    {
        var hall = await OwnedHallAsync(id, ct);
        hall.IsActive = isActive;
        await _db.SaveChangesAsync(ct);
        return ToDto(hall);
    }

    // ---- packages ---------------------------------------------------------

    public async Task<IReadOnlyList<BanquetPackageDto>> ListPackagesAsync(bool activeOnly = true, CancellationToken ct = default)
    {
        var q = _db.BanquetPackages.AsNoTracking()
            .Where(p => p.CompanyId == _currentUser.CompanyId && !p.IsDeleted);
        if (activeOnly) q = q.Where(p => p.IsActive);
        var list = await q.OrderBy(p => p.Name).ToListAsync(ct);
        return list.Select(ToDto).ToList();
    }

    public async Task<BanquetPackageDto> CreatePackageAsync(UpsertBanquetPackageRequest request, CancellationToken ct = default)
    {
        var name = RequireName(request.Name, "package");
        if (request.Price < 0) throw new AppException("Price cannot be negative.");
        await EnsurePackageNameFreeAsync(name, null, ct);

        var package = new BanquetPackage
        {
            Id = Guid.NewGuid(),
            CompanyId = _currentUser.CompanyId,
            Name = name,
            Description = TrimOrNull(request.Description, 500),
            Price = request.Price,
            IsActive = request.IsActive,
        };
        _db.BanquetPackages.Add(package);
        await _db.SaveChangesAsync(ct);
        return ToDto(package);
    }

    public async Task<BanquetPackageDto> UpdatePackageAsync(Guid id, UpsertBanquetPackageRequest request, CancellationToken ct = default)
    {
        var package = await OwnedPackageAsync(id, ct);
        var name = RequireName(request.Name, "package");
        if (request.Price < 0) throw new AppException("Price cannot be negative.");
        await EnsurePackageNameFreeAsync(name, id, ct);

        package.Name = name;
        package.Description = TrimOrNull(request.Description, 500);
        package.Price = request.Price;
        package.IsActive = request.IsActive;
        await _db.SaveChangesAsync(ct);
        return ToDto(package);
    }

    public async Task<BanquetPackageDto> SetPackageActiveAsync(Guid id, bool isActive, CancellationToken ct = default)
    {
        var package = await OwnedPackageAsync(id, ct);
        package.IsActive = isActive;
        await _db.SaveChangesAsync(ct);
        return ToDto(package);
    }

    // ---- bookings ---------------------------------------------------------

    public async Task<IReadOnlyList<BanquetBookingDto>> ListBookingsAsync(DateOnly? from = null, DateOnly? to = null, string? status = null, CancellationToken ct = default)
    {
        var q = _db.BanquetBookings.AsNoTracking()
            .Include(b => b.Hall)
            .Include(b => b.Package)
            .Where(b => b.CompanyId == _currentUser.CompanyId && !b.IsDeleted);
        if (from.HasValue) q = q.Where(b => b.EventDate >= from.Value);
        if (to.HasValue) q = q.Where(b => b.EventDate <= to.Value);
        if (!string.IsNullOrWhiteSpace(status))
            q = q.Where(b => b.Status == HotelEnum.Parse<BanquetBookingStatus>(status, "status"));
        var list = await q.OrderBy(b => b.EventDate).ThenBy(b => b.StartTime).ToListAsync(ct);
        return list.Select(ToDto).ToList();
    }

    public async Task<BanquetBookingDto> CreateBookingAsync(UpsertBanquetBookingRequest request, CancellationToken ct = default)
    {
        ValidateBooking(request);
        var hall = await OwnedHallAsync(request.BanquetHallId, ct);
        if (!hall.IsActive) throw new AppException("That hall is not active.");
        var packageId = await ResolvePackageAsync(request.BanquetPackageId, ct);

        await EnsureHallFreeAsync(request.BanquetHallId, request.EventDate, null,
            $"{hall.Name} is already booked on {request.EventDate:yyyy-MM-dd}", ct);

        var booking = new BanquetBooking
        {
            Id = Guid.NewGuid(),
            CompanyId = _currentUser.CompanyId,
            BanquetHallId = hall.Id,
            BanquetPackageId = packageId,
            EventName = request.EventName.Trim(),
            CustomerName = request.CustomerName.Trim(),
            Phone = request.Phone.Trim(),
            PartyId = request.PartyId,
            EventDate = request.EventDate,
            StartTime = request.StartTime,
            EndTime = request.EndTime,
            ExpectedPax = request.ExpectedPax,
            Status = BanquetBookingStatus.Booked,
            Rate = request.Rate,
            AdvanceAmount = request.AdvanceAmount,
            Notes = TrimOrNull(request.Notes, 500),
        };
        _db.BanquetBookings.Add(booking);
        await _db.SaveChangesAsync(ct);
        return await ReloadAsync(booking.Id, ct);
    }

    public async Task<BanquetBookingDto> UpdateBookingAsync(Guid id, UpsertBanquetBookingRequest request, CancellationToken ct = default)
    {
        var booking = await OwnedBookingAsync(id, ct);
        if (booking.Status is BanquetBookingStatus.Completed or BanquetBookingStatus.Cancelled)
            throw new AppException("A finished booking cannot be edited — create a new one instead.");
        ValidateBooking(request);
        var hall = await OwnedHallAsync(request.BanquetHallId, ct);
        if (!hall.IsActive) throw new AppException("That hall is not active.");
        var packageId = await ResolvePackageAsync(request.BanquetPackageId, ct);

        await EnsureHallFreeAsync(request.BanquetHallId, request.EventDate, booking.Id,
            $"{hall.Name} is already booked on {request.EventDate:yyyy-MM-dd}", ct);

        booking.BanquetHallId = hall.Id;
        booking.BanquetPackageId = packageId;
        booking.EventName = request.EventName.Trim();
        booking.CustomerName = request.CustomerName.Trim();
        booking.Phone = request.Phone.Trim();
        booking.PartyId = request.PartyId;
        booking.EventDate = request.EventDate;
        booking.StartTime = request.StartTime;
        booking.EndTime = request.EndTime;
        booking.ExpectedPax = request.ExpectedPax;
        booking.Rate = request.Rate;
        booking.AdvanceAmount = request.AdvanceAmount;
        booking.Notes = TrimOrNull(request.Notes, 500);
        await _db.SaveChangesAsync(ct);
        return await ReloadAsync(booking.Id, ct);
    }

    public async Task<BanquetBookingDto> SetBookingStatusAsync(Guid id, string status, CancellationToken ct = default)
    {
        var booking = await OwnedBookingAsync(id, ct);
        var next = HotelEnum.Parse<BanquetBookingStatus>(status, "status");

        var allowed = (booking.Status, next) switch
        {
            (BanquetBookingStatus.Booked, BanquetBookingStatus.Confirmed) => true,
            (BanquetBookingStatus.Booked, BanquetBookingStatus.Cancelled) => true,
            (BanquetBookingStatus.Confirmed, BanquetBookingStatus.Completed) => true,
            (BanquetBookingStatus.Confirmed, BanquetBookingStatus.Cancelled) => true,
            _ => false,
        };
        if (!allowed)
            throw new AppException($"A {booking.Status} booking cannot become {next}.");

        booking.Status = next;
        await _db.SaveChangesAsync(ct);
        return await ReloadAsync(booking.Id, ct);
    }

    // ---- helpers ----------------------------------------------------------

    private void ValidateBooking(UpsertBanquetBookingRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.EventName))
            throw new AppException("Event name is required.");
        if (request.EventName.Trim().Length > 150)
            throw new AppException("Event name must be at most 150 characters.");
        if (string.IsNullOrWhiteSpace(request.CustomerName))
            throw new AppException("Customer name is required.");
        if (string.IsNullOrWhiteSpace(request.Phone))
            throw new AppException("Phone number is required.");
        if (request.Phone.Trim().Length > 20)
            throw new AppException("Phone number must be at most 20 characters.");
        if (request.ExpectedPax <= 0)
            throw new AppException("Expected number of guests must be greater than zero.");
        if (request.Rate < 0)
            throw new AppException("Rate cannot be negative.");
        if (request.AdvanceAmount < 0)
            throw new AppException("Advance cannot be negative.");
        if (request.AdvanceAmount > request.Rate)
            throw new AppException("Advance cannot exceed the rate.");
        if (request.StartTime.HasValue && request.EndTime.HasValue && request.EndTime <= request.StartTime)
            throw new AppException("End time must be after start time.");
    }

    /// <summary>The conflict guard: one LIVE (non-cancelled) booking per hall
    /// per date — refusing the double-book here is the whole point of the
    /// module (review R1 section 3: the dropped tables never came back with
    /// their rules).</summary>
    private async Task EnsureHallFreeAsync(Guid hallId, DateOnly date, Guid? excludeId, string message, CancellationToken ct)
    {
        var clash = await _db.BanquetBookings.AsNoTracking().AnyAsync(
            b => b.CompanyId == _currentUser.CompanyId && !b.IsDeleted
                && b.BanquetHallId == hallId
                && b.EventDate == date
                && b.Status != BanquetBookingStatus.Cancelled
                && (excludeId == null || b.Id != excludeId), ct);
        if (clash) throw new AppException(message + ".");
    }

    private async Task<Guid?> ResolvePackageAsync(Guid? packageId, CancellationToken ct)
    {
        if (packageId is null) return null;
        var exists = await _db.BanquetPackages.AnyAsync(
            p => p.Id == packageId && p.CompanyId == _currentUser.CompanyId && !p.IsDeleted, ct);
        if (!exists) throw new AppException("Package not found.");
        return packageId;
    }

    private async Task EnsureHallNameFreeAsync(string name, Guid? excludeId, CancellationToken ct)
    {
        var inUse = await _db.BanquetHalls.AnyAsync(
            h => h.CompanyId == _currentUser.CompanyId && !h.IsDeleted
                && h.Name == name && (excludeId == null || h.Id != excludeId), ct);
        if (inUse) throw new AppException($"A hall named '{name}' already exists.");
    }

    private async Task EnsurePackageNameFreeAsync(string name, Guid? excludeId, CancellationToken ct)
    {
        var inUse = await _db.BanquetPackages.AnyAsync(
            p => p.CompanyId == _currentUser.CompanyId && !p.IsDeleted
                && p.Name == name && (excludeId == null || p.Id != excludeId), ct);
        if (inUse) throw new AppException($"A package named '{name}' already exists.");
    }

    private static string RequireName(string? name, string what)
    {
        var trimmed = name?.Trim() ?? string.Empty;
        if (trimmed.Length == 0) throw new AppException($"Name is required.");
        if (trimmed.Length > 100) throw new AppException($"Name must be at most 100 characters.");
        return trimmed;
    }

    private static string? TrimOrNull(string? value, int max)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed)) return null;
        return trimmed.Length <= max ? trimmed : trimmed[..max];
    }

    private async Task<BanquetHall> OwnedHallAsync(Guid id, CancellationToken ct)
        => await _db.BanquetHalls.FirstOrDefaultAsync(
                h => h.Id == id && h.CompanyId == _currentUser.CompanyId && !h.IsDeleted, ct)
            ?? throw new AppException("Hall not found.");

    private async Task<BanquetPackage> OwnedPackageAsync(Guid id, CancellationToken ct)
        => await _db.BanquetPackages.FirstOrDefaultAsync(
                p => p.Id == id && p.CompanyId == _currentUser.CompanyId && !p.IsDeleted, ct)
            ?? throw new AppException("Package not found.");

    private async Task<BanquetBooking> OwnedBookingAsync(Guid id, CancellationToken ct)
        => await _db.BanquetBookings.FirstOrDefaultAsync(
                b => b.Id == id && b.CompanyId == _currentUser.CompanyId && !b.IsDeleted, ct)
            ?? throw new AppException("Booking not found.");

    private async Task<BanquetBookingDto> ReloadAsync(Guid id, CancellationToken ct)
    {
        var booking = await _db.BanquetBookings.AsNoTracking()
            .Include(b => b.Hall)
            .Include(b => b.Package)
            .FirstAsync(b => b.Id == id, ct);
        return ToDto(booking);
    }

    private static BanquetHallDto ToDto(BanquetHall h) => new()
    {
        Id = h.Id,
        Name = h.Name,
        Capacity = h.Capacity,
        Location = h.Location,
        Notes = h.Notes,
        IsActive = h.IsActive,
    };

    private static BanquetPackageDto ToDto(BanquetPackage p) => new()
    {
        Id = p.Id,
        Name = p.Name,
        Description = p.Description,
        Price = p.Price,
        IsActive = p.IsActive,
    };

    private static BanquetBookingDto ToDto(BanquetBooking b) => new()
    {
        Id = b.Id,
        BanquetHallId = b.BanquetHallId,
        HallName = b.Hall.Name,
        BanquetPackageId = b.BanquetPackageId,
        PackageName = b.Package?.Name,
        EventName = b.EventName,
        CustomerName = b.CustomerName,
        Phone = b.Phone,
        PartyId = b.PartyId,
        EventDate = b.EventDate,
        StartTime = b.StartTime,
        EndTime = b.EndTime,
        ExpectedPax = b.ExpectedPax,
        Status = b.Status.ToString(),
        Rate = b.Rate,
        AdvanceAmount = b.AdvanceAmount,
        Notes = b.Notes,
        CreatedAtUtc = b.CreatedAtUtc,
    };
}
