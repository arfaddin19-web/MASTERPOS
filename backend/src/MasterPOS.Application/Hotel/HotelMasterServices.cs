using MasterPOS.Application.Common;
using MasterPOS.Domain.Common;
using MasterPOS.Domain.Hotel;
using MasterPOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MasterPOS.Application.Hotel;

/// <summary>Hotel request DTOs carry enum fields as strings (the codebase
/// convention — no JsonStringEnumConverter is registered), so every service
/// parses them here and reports a friendly AppException on a bad value.</summary>
internal static class HotelEnum
{
    public static T Parse<T>(string? value, string field) where T : struct, Enum
        => Enum.TryParse<T>(value, ignoreCase: true, out var v) && Enum.IsDefined(v)
            ? v
            : throw new AppException($"Unknown {field} '{value}'.");
}

// ---------------------------------------------------------------------------
// Hotel / HMS Phase 1 master services (design recap section 3).
// Every service scopes to the caller's company and sets BranchId from the
// caller's default branch (nullable in this module).
// ---------------------------------------------------------------------------

public interface IHotelCurrencyService
{
    Task<IReadOnlyList<CurrencyDto>> ListAsync(bool activeOnly = true, CancellationToken ct = default);
    Task<CurrencyDto> GetAsync(Guid id, CancellationToken ct = default);
    Task<CurrencyDto> CreateAsync(UpsertCurrencyRequest request, CancellationToken ct = default);
    Task<CurrencyDto> UpdateAsync(Guid id, UpsertCurrencyRequest request, CancellationToken ct = default);
    Task<CurrencyDto> SetActiveAsync(Guid id, bool isActive, CancellationToken ct = default);
}

public class HotelCurrencyService : IHotelCurrencyService
{
    private readonly MasterPosDbContext _db;
    private readonly ICurrentUserContext _currentUser;
    public HotelCurrencyService(MasterPosDbContext db, ICurrentUserContext currentUser) { _db = db; _currentUser = currentUser; }

    public async Task<IReadOnlyList<CurrencyDto>> ListAsync(bool activeOnly = true, CancellationToken ct = default)
    {
        var q = _db.HotelCurrencies.Where(c => c.CompanyId == _currentUser.CompanyId && !c.IsDeleted);
        if (activeOnly) q = q.Where(c => c.IsActive);
        return await q.OrderBy(c => c.Code).Select(c => ToDto(c)).ToListAsync(ct);
    }

    public async Task<CurrencyDto> GetAsync(Guid id, CancellationToken ct = default) => ToDto(await OwnedAsync(id, ct));

    public async Task<CurrencyDto> CreateAsync(UpsertCurrencyRequest request, CancellationToken ct = default)
    {
        var code = (request.Code ?? "").Trim().ToUpperInvariant();
        if (code.Length != 3) throw new AppException("Currency code must be exactly 3 letters.");
        if (string.IsNullOrWhiteSpace(request.Name)) throw new AppException("Currency name is required.");
        if (await _db.HotelCurrencies.AnyAsync(c => c.CompanyId == _currentUser.CompanyId && c.Code == code && !c.IsDeleted, ct))
            throw new AppException($"A currency with code '{code}' already exists.");

        if (request.IsBaseCurrency) await ClearBaseAsync(null, ct);

        var e = new Currency
        {
            CompanyId = _currentUser.CompanyId,
            Code = code,
            Name = request.Name.Trim(),
            Symbol = request.Symbol,
            DecimalPlaces = request.DecimalPlaces,
            IsBaseCurrency = request.IsBaseCurrency,
            IsActive = request.IsActive,
        };
        _db.HotelCurrencies.Add(e);
        await _db.SaveChangesAsync(ct);
        return ToDto(e);
    }

    public async Task<CurrencyDto> UpdateAsync(Guid id, UpsertCurrencyRequest request, CancellationToken ct = default)
    {
        var e = await OwnedAsync(id, ct);
        var code = (request.Code ?? "").Trim().ToUpperInvariant();
        if (code.Length != 3) throw new AppException("Currency code must be exactly 3 letters.");
        if (await _db.HotelCurrencies.AnyAsync(c => c.Id != id && c.CompanyId == _currentUser.CompanyId && c.Code == code && !c.IsDeleted, ct))
            throw new AppException($"A currency with code '{code}' already exists.");
        if (request.IsBaseCurrency) await ClearBaseAsync(id, ct);

        e.Code = code;
        e.Name = request.Name.Trim();
        e.Symbol = request.Symbol;
        e.DecimalPlaces = request.DecimalPlaces;
        e.IsBaseCurrency = request.IsBaseCurrency;
        e.IsActive = request.IsActive;
        await _db.SaveChangesAsync(ct);
        return ToDto(e);
    }

    public async Task<CurrencyDto> SetActiveAsync(Guid id, bool isActive, CancellationToken ct = default)
    {
        var e = await OwnedAsync(id, ct);
        e.IsActive = isActive;
        await _db.SaveChangesAsync(ct);
        return ToDto(e);
    }

    private async Task ClearBaseAsync(Guid? exceptId, CancellationToken ct)
    {
        var others = await _db.HotelCurrencies
            .Where(c => c.CompanyId == _currentUser.CompanyId && c.IsBaseCurrency && (exceptId == null || c.Id != exceptId) && !c.IsDeleted)
            .ToListAsync(ct);
        foreach (var o in others) o.IsBaseCurrency = false;
    }

    private async Task<Currency> OwnedAsync(Guid id, CancellationToken ct)
        => await _db.HotelCurrencies.FirstOrDefaultAsync(c => c.Id == id && c.CompanyId == _currentUser.CompanyId && !c.IsDeleted, ct)
           ?? throw new AppException("Currency not found.");

    private static CurrencyDto ToDto(Currency c) => new()
    {
        Id = c.Id, Code = c.Code, Name = c.Name, Symbol = c.Symbol,
        DecimalPlaces = c.DecimalPlaces, IsBaseCurrency = c.IsBaseCurrency, IsActive = c.IsActive,
    };
}

public interface IHotelExchangeRateService
{
    Task<IReadOnlyList<ExchangeRateDto>> ListAsync(Guid? currencyId = null, DateOnly? from = null, DateOnly? to = null, CancellationToken ct = default);
    Task<ExchangeRateDto> UpsertAsync(UpsertExchangeRateRequest request, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
}

public class HotelExchangeRateService : IHotelExchangeRateService
{
    private readonly MasterPosDbContext _db;
    private readonly ICurrentUserContext _currentUser;
    public HotelExchangeRateService(MasterPosDbContext db, ICurrentUserContext currentUser) { _db = db; _currentUser = currentUser; }

    public async Task<IReadOnlyList<ExchangeRateDto>> ListAsync(Guid? currencyId = null, DateOnly? from = null, DateOnly? to = null, CancellationToken ct = default)
    {
        var q = _db.ExchangeRates.Include(x => x.Currency)
            .Where(x => x.CompanyId == _currentUser.CompanyId && !x.IsDeleted);
        if (currencyId is { } cid) q = q.Where(x => x.CurrencyId == cid);
        if (from is { } f) q = q.Where(x => x.RateDate >= f);
        if (to is { } t) q = q.Where(x => x.RateDate <= t);
        return await q.OrderByDescending(x => x.RateDate).ThenBy(x => x.Currency.Code)
            .Select(x => ToDto(x)).ToListAsync(ct);
    }

    public async Task<ExchangeRateDto> UpsertAsync(UpsertExchangeRateRequest request, CancellationToken ct = default)
    {
        if (request.PublishedRate <= 0) throw new AppException("Published rate must be greater than zero.");
        if (request.MarginPercent < 0 || request.MarginPercent >= 100) throw new AppException("Margin percent must be between 0 and 100.");
        var source = string.IsNullOrWhiteSpace(request.RateSource) ? "NRB" : request.RateSource.Trim();
        if (source != "NRB" && source != "Manual") throw new AppException("Rate source must be NRB or Manual.");

        var currency = await _db.HotelCurrencies.FirstOrDefaultAsync(c => c.Id == request.CurrencyId && c.CompanyId == _currentUser.CompanyId && !c.IsDeleted, ct)
            ?? throw new AppException("Currency not found.");
        if (currency.IsBaseCurrency) throw new AppException("The base currency always has a rate of 1 and needs no exchange rate.");

        var e = await _db.ExchangeRates.FirstOrDefaultAsync(x =>
            x.CompanyId == _currentUser.CompanyId && x.CurrencyId == request.CurrencyId && x.RateDate == request.RateDate && !x.IsDeleted, ct);
        if (e == null)
        {
            e = new ExchangeRate
            {
                CompanyId = _currentUser.CompanyId,
                BranchId = _currentUser.BranchId,
                CurrencyId = request.CurrencyId,
                RateDate = request.RateDate,
            };
            _db.ExchangeRates.Add(e);
        }
        e.PublishedRate = request.PublishedRate;
        e.MarginPercent = request.MarginPercent;
        e.RateSource = source;
        await _db.SaveChangesAsync(ct);
        await _db.Entry(e).ReloadAsync(ct);
        e.Currency = currency;
        return ToDto(e);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var e = await _db.ExchangeRates.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _currentUser.CompanyId && !x.IsDeleted, ct)
            ?? throw new AppException("Exchange rate not found.");
        _db.ExchangeRates.Remove(e);
        await _db.SaveChangesAsync(ct);
    }

    private static ExchangeRateDto ToDto(ExchangeRate x) => new()
    {
        Id = x.Id, CurrencyId = x.CurrencyId, CurrencyCode = x.Currency.Code,
        RateDate = x.RateDate, PublishedRate = x.PublishedRate, MarginPercent = x.MarginPercent,
        AppliedRate = x.AppliedRate, RateSource = x.RateSource,
    };
}

public interface IHotelAmenityService
{
    Task<IReadOnlyList<AmenityDto>> ListAsync(bool activeOnly = true, CancellationToken ct = default);
    Task<AmenityDto> CreateAsync(UpsertAmenityRequest request, CancellationToken ct = default);
    Task<AmenityDto> UpdateAsync(Guid id, UpsertAmenityRequest request, CancellationToken ct = default);
    Task<AmenityDto> SetActiveAsync(Guid id, bool isActive, CancellationToken ct = default);
}

public class HotelAmenityService : IHotelAmenityService
{
    private readonly MasterPosDbContext _db;
    private readonly ICurrentUserContext _currentUser;
    public HotelAmenityService(MasterPosDbContext db, ICurrentUserContext currentUser) { _db = db; _currentUser = currentUser; }

    public async Task<IReadOnlyList<AmenityDto>> ListAsync(bool activeOnly = true, CancellationToken ct = default)
    {
        var q = _db.Amenities.Where(a => a.CompanyId == _currentUser.CompanyId && !a.IsDeleted);
        if (activeOnly) q = q.Where(a => a.IsActive);
        return await q.OrderBy(a => a.Name).Select(a => ToDto(a)).ToListAsync(ct);
    }

    public async Task<AmenityDto> CreateAsync(UpsertAmenityRequest request, CancellationToken ct = default)
    {
        var name = (request.Name ?? "").Trim();
        if (name.Length == 0) throw new AppException("Amenity name is required.");
        if (await _db.Amenities.AnyAsync(a => a.CompanyId == _currentUser.CompanyId && a.Name == name && !a.IsDeleted, ct))
            throw new AppException($"An amenity named '{name}' already exists.");
        var e = new Amenity { CompanyId = _currentUser.CompanyId, Name = name, IsActive = request.IsActive };
        _db.Amenities.Add(e);
        await _db.SaveChangesAsync(ct);
        return ToDto(e);
    }

    public async Task<AmenityDto> UpdateAsync(Guid id, UpsertAmenityRequest request, CancellationToken ct = default)
    {
        var e = await OwnedAsync(id, ct);
        var name = (request.Name ?? "").Trim();
        if (name.Length == 0) throw new AppException("Amenity name is required.");
        if (await _db.Amenities.AnyAsync(a => a.Id != id && a.CompanyId == _currentUser.CompanyId && a.Name == name && !a.IsDeleted, ct))
            throw new AppException($"An amenity named '{name}' already exists.");
        e.Name = name; e.IsActive = request.IsActive;
        await _db.SaveChangesAsync(ct);
        return ToDto(e);
    }

    public async Task<AmenityDto> SetActiveAsync(Guid id, bool isActive, CancellationToken ct = default)
    {
        var e = await OwnedAsync(id, ct);
        e.IsActive = isActive;
        await _db.SaveChangesAsync(ct);
        return ToDto(e);
    }

    private async Task<Amenity> OwnedAsync(Guid id, CancellationToken ct)
        => await _db.Amenities.FirstOrDefaultAsync(a => a.Id == id && a.CompanyId == _currentUser.CompanyId && !a.IsDeleted, ct)
           ?? throw new AppException("Amenity not found.");

    private static AmenityDto ToDto(Amenity a) => new() { Id = a.Id, Name = a.Name, IsActive = a.IsActive };
}

public interface IHotelRoomTypeService
{
    Task<IReadOnlyList<RoomTypeDto>> ListAsync(bool activeOnly = true, CancellationToken ct = default);
    Task<RoomTypeDto> GetAsync(Guid id, CancellationToken ct = default);
    Task<RoomTypeDto> CreateAsync(UpsertRoomTypeRequest request, CancellationToken ct = default);
    Task<RoomTypeDto> UpdateAsync(Guid id, UpsertRoomTypeRequest request, CancellationToken ct = default);
    Task<RoomTypeDto> SetActiveAsync(Guid id, bool isActive, CancellationToken ct = default);
}

public class HotelRoomTypeService : IHotelRoomTypeService
{
    private readonly MasterPosDbContext _db;
    private readonly ICurrentUserContext _currentUser;
    public HotelRoomTypeService(MasterPosDbContext db, ICurrentUserContext currentUser) { _db = db; _currentUser = currentUser; }

    public async Task<IReadOnlyList<RoomTypeDto>> ListAsync(bool activeOnly = true, CancellationToken ct = default)
    {
        var q = _db.RoomTypes.Where(rt => rt.CompanyId == _currentUser.CompanyId && !rt.IsDeleted);
        if (activeOnly) q = q.Where(rt => rt.IsActive);
        return await q.OrderBy(rt => rt.Name).Select(rt => ToDto(rt)).ToListAsync(ct);
    }

    public async Task<RoomTypeDto> GetAsync(Guid id, CancellationToken ct = default) => ToDto(await OwnedAsync(id, ct));

    public async Task<RoomTypeDto> CreateAsync(UpsertRoomTypeRequest request, CancellationToken ct = default)
    {
        Validate(request);
        var bedType = HotelEnum.Parse<BedType>(request.BedType, "bed type");
        var name = request.Name.Trim();
        if (await _db.RoomTypes.AnyAsync(rt => rt.CompanyId == _currentUser.CompanyId && rt.Name == name && !rt.IsDeleted, ct))
            throw new AppException($"A room type named '{name}' already exists.");
        await ValidateAmenitiesAsync(request.AmenityIds, ct);

        var e = new RoomType
        {
            CompanyId = _currentUser.CompanyId,
            BranchId = _currentUser.BranchId,
            Name = name,
            ShortCode = string.IsNullOrWhiteSpace(request.ShortCode) ? null : request.ShortCode.Trim(),
            BedType = bedType,
            MaxAdults = request.MaxAdults,
            MaxChildren = request.MaxChildren,
            ExtraBedAllowed = request.ExtraBedAllowed,
            Description = request.Description,
            RevenueAccountId = request.RevenueAccountId,
            IsActive = request.IsActive,
        };
        SyncAmenities(e, request.AmenityIds);
        _db.RoomTypes.Add(e);
        await _db.SaveChangesAsync(ct);
        return await GetAsync(e.Id, ct);
    }

    public async Task<RoomTypeDto> UpdateAsync(Guid id, UpsertRoomTypeRequest request, CancellationToken ct = default)
    {
        Validate(request);
        var e = await OwnedAsync(id, ct);
        var bedType = HotelEnum.Parse<BedType>(request.BedType, "bed type");
        var name = request.Name.Trim();
        if (await _db.RoomTypes.AnyAsync(rt => rt.Id != id && rt.CompanyId == _currentUser.CompanyId && rt.Name == name && !rt.IsDeleted, ct))
            throw new AppException($"A room type named '{name}' already exists.");
        await ValidateAmenitiesAsync(request.AmenityIds, ct);

        e.Name = name;
        e.ShortCode = string.IsNullOrWhiteSpace(request.ShortCode) ? null : request.ShortCode.Trim();
        e.BedType = bedType;
        e.MaxAdults = request.MaxAdults;
        e.MaxChildren = request.MaxChildren;
        e.ExtraBedAllowed = request.ExtraBedAllowed;
        e.Description = request.Description;
        e.RevenueAccountId = request.RevenueAccountId;
        e.IsActive = request.IsActive;
        SyncAmenities(e, request.AmenityIds);
        await _db.SaveChangesAsync(ct);
        return await GetAsync(e.Id, ct);
    }

    public async Task<RoomTypeDto> SetActiveAsync(Guid id, bool isActive, CancellationToken ct = default)
    {
        var e = await OwnedAsync(id, ct);
        e.IsActive = isActive;
        await _db.SaveChangesAsync(ct);
        return ToDto(e);
    }

    private static void Validate(UpsertRoomTypeRequest r)
    {
        if (string.IsNullOrWhiteSpace(r.Name)) throw new AppException("Room type name is required.");
        if (r.MaxAdults < 1) throw new AppException("Max adults must be at least 1.");
        if (r.MaxChildren < 0) throw new AppException("Max children cannot be negative.");
        if (!string.IsNullOrWhiteSpace(r.ShortCode) && r.ShortCode.Trim().Length > 10)
            throw new AppException("Short code cannot exceed 10 characters.");
    }

    private async Task ValidateAmenitiesAsync(List<Guid> amenityIds, CancellationToken ct)
    {
        if (amenityIds.Count == 0) return;
        var ids = amenityIds.Distinct().ToList();
        var found = await _db.Amenities.CountAsync(a => a.CompanyId == _currentUser.CompanyId && !a.IsDeleted && ids.Contains(a.Id), ct);
        if (found != ids.Count) throw new AppException("One or more amenities were not found.");
    }

    private static void SyncAmenities(RoomType e, List<Guid> amenityIds)
    {
        var wanted = amenityIds.Distinct().ToHashSet();
        foreach (var existing in e.Amenities.ToList())
            if (!wanted.Contains(existing.AmenityId)) e.Amenities.Remove(existing);
        var have = e.Amenities.Select(a => a.AmenityId).ToHashSet();
        foreach (var aid in wanted.Where(a => !have.Contains(a)))
            e.Amenities.Add(new RoomTypeAmenity { AmenityId = aid });
    }

    private async Task<RoomType> OwnedAsync(Guid id, CancellationToken ct)
        => await _db.RoomTypes.Include(rt => rt.Amenities)
             .FirstOrDefaultAsync(rt => rt.Id == id && rt.CompanyId == _currentUser.CompanyId && !rt.IsDeleted, ct)
           ?? throw new AppException("Room type not found.");

    private static RoomTypeDto ToDto(RoomType rt) => new()
    {
        Id = rt.Id, Name = rt.Name, ShortCode = rt.ShortCode, BedType = rt.BedType.ToString(),
        MaxAdults = rt.MaxAdults, MaxChildren = rt.MaxChildren, ExtraBedAllowed = rt.ExtraBedAllowed,
        Description = rt.Description, RevenueAccountId = rt.RevenueAccountId, IsActive = rt.IsActive,
        AmenityIds = rt.Amenities.Select(a => a.AmenityId).ToList(),
    };
}

public interface IHotelFloorBlockService
{
    Task<IReadOnlyList<FloorBlockDto>> ListAsync(bool activeOnly = true, CancellationToken ct = default);
    Task<FloorBlockDto> CreateAsync(UpsertFloorBlockRequest request, CancellationToken ct = default);
    Task<FloorBlockDto> UpdateAsync(Guid id, UpsertFloorBlockRequest request, CancellationToken ct = default);
    Task<FloorBlockDto> SetActiveAsync(Guid id, bool isActive, CancellationToken ct = default);
}

public class HotelFloorBlockService : IHotelFloorBlockService
{
    private readonly MasterPosDbContext _db;
    private readonly ICurrentUserContext _currentUser;
    public HotelFloorBlockService(MasterPosDbContext db, ICurrentUserContext currentUser) { _db = db; _currentUser = currentUser; }

    public async Task<IReadOnlyList<FloorBlockDto>> ListAsync(bool activeOnly = true, CancellationToken ct = default)
    {
        var q = _db.FloorBlocks.Where(f => f.CompanyId == _currentUser.CompanyId && !f.IsDeleted);
        if (activeOnly) q = q.Where(f => f.IsActive);
        return await q.OrderBy(f => f.Name).Select(f => ToDto(f)).ToListAsync(ct);
    }

    public async Task<FloorBlockDto> CreateAsync(UpsertFloorBlockRequest request, CancellationToken ct = default)
    {
        var name = (request.Name ?? "").Trim();
        if (name.Length == 0) throw new AppException("Floor/Block name is required.");
        if (await _db.FloorBlocks.AnyAsync(f => f.CompanyId == _currentUser.CompanyId && f.Name == name && !f.IsDeleted, ct))
            throw new AppException($"A floor/block named '{name}' already exists.");
        var e = new FloorBlock { CompanyId = _currentUser.CompanyId, Name = name, IsActive = request.IsActive };
        _db.FloorBlocks.Add(e);
        await _db.SaveChangesAsync(ct);
        return ToDto(e);
    }

    public async Task<FloorBlockDto> UpdateAsync(Guid id, UpsertFloorBlockRequest request, CancellationToken ct = default)
    {
        var e = await OwnedAsync(id, ct);
        var name = (request.Name ?? "").Trim();
        if (name.Length == 0) throw new AppException("Floor/Block name is required.");
        if (await _db.FloorBlocks.AnyAsync(f => f.Id != id && f.CompanyId == _currentUser.CompanyId && f.Name == name && !f.IsDeleted, ct))
            throw new AppException($"A floor/block named '{name}' already exists.");
        e.Name = name; e.IsActive = request.IsActive;
        await _db.SaveChangesAsync(ct);
        return ToDto(e);
    }

    public async Task<FloorBlockDto> SetActiveAsync(Guid id, bool isActive, CancellationToken ct = default)
    {
        var e = await OwnedAsync(id, ct);
        e.IsActive = isActive;
        await _db.SaveChangesAsync(ct);
        return ToDto(e);
    }

    private async Task<FloorBlock> OwnedAsync(Guid id, CancellationToken ct)
        => await _db.FloorBlocks.FirstOrDefaultAsync(f => f.Id == id && f.CompanyId == _currentUser.CompanyId && !f.IsDeleted, ct)
           ?? throw new AppException("Floor/Block not found.");

    private static FloorBlockDto ToDto(FloorBlock f) => new() { Id = f.Id, Name = f.Name, IsActive = f.IsActive };
}

public interface IHotelRoomService
{
    Task<IReadOnlyList<RoomDto>> ListAsync(Guid? roomTypeId = null, Guid? floorBlockId = null, bool activeOnly = true, CancellationToken ct = default);
    Task<RoomDto> GetAsync(Guid id, CancellationToken ct = default);
    Task<RoomDto> CreateAsync(UpsertRoomRequest request, CancellationToken ct = default);
    Task<RoomDto> UpdateAsync(Guid id, UpsertRoomRequest request, CancellationToken ct = default);
    Task<RoomDto> SetActiveAsync(Guid id, bool isActive, CancellationToken ct = default);
    Task<int> GenerateAsync(GenerateRoomsRequest request, CancellationToken ct = default);
}

public class HotelRoomService : IHotelRoomService
{
    private readonly MasterPosDbContext _db;
    private readonly ICurrentUserContext _currentUser;
    public HotelRoomService(MasterPosDbContext db, ICurrentUserContext currentUser) { _db = db; _currentUser = currentUser; }

    public async Task<IReadOnlyList<RoomDto>> ListAsync(Guid? roomTypeId = null, Guid? floorBlockId = null, bool activeOnly = true, CancellationToken ct = default)
    {
        var q = _db.Rooms.Include(r => r.RoomType).Include(r => r.FloorBlock)
            .Where(r => r.CompanyId == _currentUser.CompanyId && !r.IsDeleted);
        if (roomTypeId is { } t) q = q.Where(r => r.RoomTypeId == t);
        if (floorBlockId is { } f) q = q.Where(r => r.FloorBlockId == f);
        if (activeOnly) q = q.Where(r => r.IsActive);
        return await q.OrderBy(r => r.RoomNumber).Select(r => ToDto(r)).ToListAsync(ct);
    }

    public async Task<RoomDto> GetAsync(Guid id, CancellationToken ct = default) => ToDto(await OwnedAsync(id, ct));

    public async Task<RoomDto> CreateAsync(UpsertRoomRequest request, CancellationToken ct = default)
    {
        var number = (request.RoomNumber ?? "").Trim();
        if (number.Length == 0) throw new AppException("Room number is required.");
        await ValidateRefsAsync(request.RoomTypeId, request.FloorBlockId, ct);
        if (await _db.Rooms.AnyAsync(r => r.CompanyId == _currentUser.CompanyId && r.RoomNumber == number && !r.IsDeleted, ct))
            throw new AppException($"A room numbered '{number}' already exists.");
        var e = new Room
        {
            CompanyId = _currentUser.CompanyId,
            BranchId = _currentUser.BranchId,
            RoomNumber = number,
            RoomTypeId = request.RoomTypeId,
            FloorBlockId = request.FloorBlockId,
            IsSmoking = request.IsSmoking,
            Notes = request.Notes,
            IsActive = request.IsActive,
        };
        _db.Rooms.Add(e);
        await _db.SaveChangesAsync(ct);
        return await GetAsync(e.Id, ct);
    }

    public async Task<RoomDto> UpdateAsync(Guid id, UpsertRoomRequest request, CancellationToken ct = default)
    {
        var e = await OwnedAsync(id, ct);
        var number = (request.RoomNumber ?? "").Trim();
        if (number.Length == 0) throw new AppException("Room number is required.");
        await ValidateRefsAsync(request.RoomTypeId, request.FloorBlockId, ct);
        if (await _db.Rooms.AnyAsync(r => r.Id != id && r.CompanyId == _currentUser.CompanyId && r.RoomNumber == number && !r.IsDeleted, ct))
            throw new AppException($"A room numbered '{number}' already exists.");
        e.RoomNumber = number;
        e.RoomTypeId = request.RoomTypeId;
        e.FloorBlockId = request.FloorBlockId;
        e.IsSmoking = request.IsSmoking;
        e.Notes = request.Notes;
        e.IsActive = request.IsActive;
        await _db.SaveChangesAsync(ct);
        return await GetAsync(e.Id, ct);
    }

    public async Task<RoomDto> SetActiveAsync(Guid id, bool isActive, CancellationToken ct = default)
    {
        var e = await OwnedAsync(id, ct);
        e.IsActive = isActive;
        await _db.SaveChangesAsync(ct);
        return ToDto(e);
    }

    public async Task<int> GenerateAsync(GenerateRoomsRequest request, CancellationToken ct = default)
    {
        if (request.FromNumber > request.ToNumber) throw new AppException("From number must not exceed To number.");
        if (request.ToNumber - request.FromNumber >= 500) throw new AppException("A single run can create at most 500 rooms.");
        await ValidateRefsAsync(request.RoomTypeId, request.FloorBlockId, ct);
        var prefix = request.Prefix ?? "";
        var existing = await _db.Rooms
            .Where(r => r.CompanyId == _currentUser.CompanyId && !r.IsDeleted)
            .Select(r => r.RoomNumber)
            .ToListAsync(ct);
        var have = existing.ToHashSet();
        var created = 0;
        for (var n = request.FromNumber; n <= request.ToNumber; n++)
        {
            var number = prefix + n.ToString();
            if (have.Contains(number)) continue;
            _db.Rooms.Add(new Room
            {
                CompanyId = _currentUser.CompanyId,
                BranchId = _currentUser.BranchId,
                RoomNumber = number,
                RoomTypeId = request.RoomTypeId,
                FloorBlockId = request.FloorBlockId,
                IsActive = true,
            });
            have.Add(number);
            created++;
        }
        await _db.SaveChangesAsync(ct);
        return created;
    }

    private async Task ValidateRefsAsync(Guid roomTypeId, Guid? floorBlockId, CancellationToken ct)
    {
        if (!await _db.RoomTypes.AnyAsync(rt => rt.Id == roomTypeId && rt.CompanyId == _currentUser.CompanyId && !rt.IsDeleted, ct))
            throw new AppException("Room type not found.");
        if (floorBlockId is { } f && !await _db.FloorBlocks.AnyAsync(fb => fb.Id == f && fb.CompanyId == _currentUser.CompanyId && !fb.IsDeleted, ct))
            throw new AppException("Floor/Block not found.");
    }

    private async Task<Room> OwnedAsync(Guid id, CancellationToken ct)
        => await _db.Rooms.Include(r => r.RoomType).Include(r => r.FloorBlock)
             .FirstOrDefaultAsync(r => r.Id == id && r.CompanyId == _currentUser.CompanyId && !r.IsDeleted, ct)
           ?? throw new AppException("Room not found.");

    private static RoomDto ToDto(Room r) => new()
    {
        Id = r.Id, RoomNumber = r.RoomNumber, RoomTypeId = r.RoomTypeId, RoomTypeName = r.RoomType.Name,
        FloorBlockId = r.FloorBlockId, FloorBlockName = r.FloorBlock?.Name, IsSmoking = r.IsSmoking,
        Notes = r.Notes, IsActive = r.IsActive,
    };
}

public interface IHotelGuestCategoryService
{
    Task<IReadOnlyList<GuestCategoryDto>> ListAsync(bool activeOnly = true, CancellationToken ct = default);
    Task<GuestCategoryDto> CreateAsync(UpsertGuestCategoryRequest request, CancellationToken ct = default);
    Task<GuestCategoryDto> UpdateAsync(Guid id, UpsertGuestCategoryRequest request, CancellationToken ct = default);
    Task<GuestCategoryDto> SetActiveAsync(Guid id, bool isActive, CancellationToken ct = default);

    /// <summary>Seeds the three nationality presets idempotently by Code —
    /// DOMESTIC (NPR), SAARC (NPR), INTERNATIONAL (USD, currency created if
    /// absent). Running it twice never duplicates; returns the full category
    /// list afterwards.</summary>
    Task<IReadOnlyList<GuestCategoryDto>> CreatePresetsAsync(CancellationToken ct = default);
}

public class HotelGuestCategoryService : IHotelGuestCategoryService
{
    private readonly MasterPosDbContext _db;
    private readonly ICurrentUserContext _currentUser;
    public HotelGuestCategoryService(MasterPosDbContext db, ICurrentUserContext currentUser) { _db = db; _currentUser = currentUser; }

    public async Task<IReadOnlyList<GuestCategoryDto>> ListAsync(bool activeOnly = true, CancellationToken ct = default)
    {
        var q = _db.GuestCategories.Include(g => g.Currency)
            .Where(g => g.CompanyId == _currentUser.CompanyId && !g.IsDeleted);
        if (activeOnly) q = q.Where(g => g.IsActive);
        return await q.OrderBy(g => g.Name).Select(g => ToDto(g)).ToListAsync(ct);
    }

    public async Task<GuestCategoryDto> CreateAsync(UpsertGuestCategoryRequest request, CancellationToken ct = default)
    {
        var name = (request.Name ?? "").Trim();
        if (name.Length == 0) throw new AppException("Category name is required.");
        var code = NormCode(request.Code);
        await EnsureCurrencyAsync(request.CurrencyId, ct);
        if (await _db.GuestCategories.AnyAsync(g => g.CompanyId == _currentUser.CompanyId && g.Name == name && !g.IsDeleted, ct))
            throw new AppException($"A guest category named '{name}' already exists.");
        if (code is not null && await _db.GuestCategories.AnyAsync(g => g.CompanyId == _currentUser.CompanyId && g.Code == code && !g.IsDeleted, ct))
            throw new AppException($"A guest category with code '{code}' already exists.");
        var e = new GuestCategory { CompanyId = _currentUser.CompanyId, Name = name, Code = code, CurrencyId = request.CurrencyId, IsActive = request.IsActive };
        _db.GuestCategories.Add(e);
        await _db.SaveChangesAsync(ct);
        e.Currency = await _db.HotelCurrencies.FirstAsync(c => c.Id == e.CurrencyId, ct);
        return ToDto(e);
    }

    public async Task<GuestCategoryDto> UpdateAsync(Guid id, UpsertGuestCategoryRequest request, CancellationToken ct = default)
    {
        var e = await _db.GuestCategories.Include(g => g.Currency)
            .FirstOrDefaultAsync(g => g.Id == id && g.CompanyId == _currentUser.CompanyId && !g.IsDeleted, ct)
            ?? throw new AppException("Guest category not found.");
        var name = (request.Name ?? "").Trim();
        if (name.Length == 0) throw new AppException("Category name is required.");
        var code = NormCode(request.Code);
        await EnsureCurrencyAsync(request.CurrencyId, ct);
        if (await _db.GuestCategories.AnyAsync(g => g.Id != id && g.CompanyId == _currentUser.CompanyId && g.Name == name && !g.IsDeleted, ct))
            throw new AppException($"A guest category named '{name}' already exists.");
        if (code is not null && await _db.GuestCategories.AnyAsync(g => g.Id != id && g.CompanyId == _currentUser.CompanyId && g.Code == code && !g.IsDeleted, ct))
            throw new AppException($"A guest category with code '{code}' already exists.");
        e.Name = name; e.Code = code; e.CurrencyId = request.CurrencyId; e.IsActive = request.IsActive;
        await _db.SaveChangesAsync(ct);
        e.Currency = await _db.HotelCurrencies.FirstAsync(c => c.Id == e.CurrencyId, ct);
        return ToDto(e);
    }

    public async Task<GuestCategoryDto> SetActiveAsync(Guid id, bool isActive, CancellationToken ct = default)
    {
        var e = await _db.GuestCategories.Include(g => g.Currency)
            .FirstOrDefaultAsync(g => g.Id == id && g.CompanyId == _currentUser.CompanyId && !g.IsDeleted, ct)
            ?? throw new AppException("Guest category not found.");
        e.IsActive = isActive;
        await _db.SaveChangesAsync(ct);
        return ToDto(e);
    }

    // The nationality presets (parked item, decided 12/15/2026): DOMESTIC and
    // SAARC quote in NPR, INTERNATIONAL in USD — the currency is ensured by
    // code, so a fresh company gets USD created on first run and a company
    // that already has these currencies reuses them.
    private static readonly (string Code, string Name, string CurrencyCode, string CurrencyName, string Symbol)[] PresetDefs =
    {
        ("DOMESTIC", "Domestic", "NPR", "Nepalese Rupee", "Rs"),
        ("SAARC", "SAARC", "NPR", "Nepalese Rupee", "Rs"),
        ("INTERNATIONAL", "International", "USD", "US Dollar", "$"),
    };

    public async Task<IReadOnlyList<GuestCategoryDto>> CreatePresetsAsync(CancellationToken ct = default)
    {
        foreach (var p in PresetDefs)
        {
            // Idempotent by Code: a preset that exists (or a hand-made
            // category that already claimed the code) is left alone.
            if (await _db.GuestCategories.AnyAsync(
                    g => g.CompanyId == _currentUser.CompanyId && g.Code == p.Code && !g.IsDeleted, ct))
                continue;

            var currency = await EnsureCurrencyByCodeAsync(p.CurrencyCode, p.CurrencyName, p.Symbol, ct);

            // The name index is per company and a hand-made category may
            // already be called "Domestic" — never 500 on the unique index.
            var name = p.Name;
            if (await _db.GuestCategories.AnyAsync(g => g.CompanyId == _currentUser.CompanyId && g.Name == name && !g.IsDeleted, ct))
                name = $"{p.Name} ({p.Code})";
            if (await _db.GuestCategories.AnyAsync(g => g.CompanyId == _currentUser.CompanyId && g.Name == name && !g.IsDeleted, ct))
                name = $"{p.Name} ({p.Code}) {Guid.NewGuid().ToString("N")[..4]}";

            _db.GuestCategories.Add(new GuestCategory
            {
                CompanyId = _currentUser.CompanyId,
                Name = name,
                Code = p.Code,
                CurrencyId = currency.Id,
                IsActive = true,
            });
            await _db.SaveChangesAsync(ct);
        }
        return await ListAsync(activeOnly: false, ct);
    }

    /// <summary>Hotel currency by ISO code — created (never base) when the
    /// company doesn't have it yet.</summary>
    private async Task<Currency> EnsureCurrencyByCodeAsync(string code, string name, string symbol, CancellationToken ct)
    {
        var existing = await _db.HotelCurrencies
            .FirstOrDefaultAsync(c => c.CompanyId == _currentUser.CompanyId && c.Code == code && !c.IsDeleted, ct);
        if (existing is not null) return existing;

        var created = new Currency
        {
            CompanyId = _currentUser.CompanyId,
            Code = code,
            Name = name,
            Symbol = symbol,
            DecimalPlaces = 2,
            IsBaseCurrency = false,
            IsActive = true,
        };
        _db.HotelCurrencies.Add(created);
        await _db.SaveChangesAsync(ct);
        return created;
    }

    /// <summary>Preset code as stored: trimmed, blank → null, upper-cased,
    /// at most 20 chars.</summary>
    private static string? NormCode(string? code)
    {
        var trimmed = code?.Trim();
        if (string.IsNullOrEmpty(trimmed)) return null;
        return trimmed.ToUpperInvariant()[..Math.Min(20, trimmed.Length)];
    }

    private async Task EnsureCurrencyAsync(Guid currencyId, CancellationToken ct)
    {
        if (!await _db.HotelCurrencies.AnyAsync(c => c.Id == currencyId && c.CompanyId == _currentUser.CompanyId && !c.IsDeleted, ct))
            throw new AppException("Currency not found.");
    }

    private static GuestCategoryDto ToDto(GuestCategory g) => new()
    { Id = g.Id, Name = g.Name, Code = g.Code, CurrencyId = g.CurrencyId, CurrencyCode = g.Currency.Code, IsActive = g.IsActive };
}

public interface IHotelCancellationPolicyService
{
    Task<IReadOnlyList<CancellationPolicyDto>> ListAsync(bool activeOnly = true, CancellationToken ct = default);
    Task<CancellationPolicyDto> CreateAsync(UpsertCancellationPolicyRequest request, CancellationToken ct = default);
    Task<CancellationPolicyDto> UpdateAsync(Guid id, UpsertCancellationPolicyRequest request, CancellationToken ct = default);
    Task<CancellationPolicyDto> SetActiveAsync(Guid id, bool isActive, CancellationToken ct = default);
}

public class HotelCancellationPolicyService : IHotelCancellationPolicyService
{
    private readonly MasterPosDbContext _db;
    private readonly ICurrentUserContext _currentUser;
    public HotelCancellationPolicyService(MasterPosDbContext db, ICurrentUserContext currentUser) { _db = db; _currentUser = currentUser; }

    public async Task<IReadOnlyList<CancellationPolicyDto>> ListAsync(bool activeOnly = true, CancellationToken ct = default)
    {
        var q = _db.CancellationPolicies.Where(p => p.CompanyId == _currentUser.CompanyId && !p.IsDeleted);
        if (activeOnly) q = q.Where(p => p.IsActive);
        return await q.OrderBy(p => p.Name).Select(p => ToDto(p)).ToListAsync(ct);
    }

    public async Task<CancellationPolicyDto> CreateAsync(UpsertCancellationPolicyRequest request, CancellationToken ct = default)
    {
        var (freeUnit, late, noShow) = ValidateAndParse(request);
        var name = request.Name.Trim();
        if (await _db.CancellationPolicies.AnyAsync(p => p.CompanyId == _currentUser.CompanyId && p.Name == name && !p.IsDeleted, ct))
            throw new AppException($"A cancellation policy named '{name}' already exists.");
        if (request.IsDefault) await ClearDefaultAsync(null, ct);
        var e = Map(new CancellationPolicy { CompanyId = _currentUser.CompanyId }, request, name, freeUnit, late, noShow);
        _db.CancellationPolicies.Add(e);
        await _db.SaveChangesAsync(ct);
        return ToDto(e);
    }

    public async Task<CancellationPolicyDto> UpdateAsync(Guid id, UpsertCancellationPolicyRequest request, CancellationToken ct = default)
    {
        var (freeUnit, late, noShow) = ValidateAndParse(request);
        var e = await OwnedAsync(id, ct);
        var name = request.Name.Trim();
        if (await _db.CancellationPolicies.AnyAsync(p => p.Id != id && p.CompanyId == _currentUser.CompanyId && p.Name == name && !p.IsDeleted, ct))
            throw new AppException($"A cancellation policy named '{name}' already exists.");
        if (request.IsDefault) await ClearDefaultAsync(id, ct);
        Map(e, request, name, freeUnit, late, noShow);
        await _db.SaveChangesAsync(ct);
        return ToDto(e);
    }

    public async Task<CancellationPolicyDto> SetActiveAsync(Guid id, bool isActive, CancellationToken ct = default)
    {
        var e = await OwnedAsync(id, ct);
        e.IsActive = isActive;
        await _db.SaveChangesAsync(ct);
        return ToDto(e);
    }

    private static (FreeCancelUnit FreeUnit, CancellationChargeType Late, CancellationChargeType NoShow) ValidateAndParse(UpsertCancellationPolicyRequest r)
    {
        if (string.IsNullOrWhiteSpace(r.Name)) throw new AppException("Policy name is required.");
        var freeUnit = HotelEnum.Parse<FreeCancelUnit>(r.FreeCancelUnit, "free-cancel unit");
        var late = HotelEnum.Parse<CancellationChargeType>(r.LateChargeType, "late-charge type");
        var noShow = HotelEnum.Parse<CancellationChargeType>(r.NoShowChargeType, "no-show charge type");
        if (r.FreeCancelValue < 0) throw new AppException("Free cancellation value cannot be negative.");
        if (late == CancellationChargeType.PercentOfStay && (r.LateChargeValue is null or < 0 or > 100))
            throw new AppException("Late-cancellation percent must be between 0 and 100.");
        if (noShow == CancellationChargeType.PercentOfStay && (r.NoShowChargeValue is null or < 0 or > 100))
            throw new AppException("No-show percent must be between 0 and 100.");
        if (late == CancellationChargeType.FixedAmount && r.LateChargeValue is null)
            throw new AppException("A fixed late-cancellation charge needs an amount.");
        if (noShow == CancellationChargeType.FixedAmount && r.NoShowChargeValue is null)
            throw new AppException("A fixed no-show charge needs an amount.");
        return (freeUnit, late, noShow);
    }

    private static CancellationPolicy Map(CancellationPolicy e, UpsertCancellationPolicyRequest r, string name,
        FreeCancelUnit freeUnit, CancellationChargeType late, CancellationChargeType noShow)
    {
        e.Name = name;
        e.FreeCancelUnit = freeUnit;
        e.FreeCancelValue = r.FreeCancelValue;
        e.LateChargeType = late;
        e.LateChargeValue = late is CancellationChargeType.PercentOfStay or CancellationChargeType.FixedAmount ? r.LateChargeValue : null;
        e.NoShowChargeType = noShow;
        e.NoShowChargeValue = noShow is CancellationChargeType.PercentOfStay or CancellationChargeType.FixedAmount ? r.NoShowChargeValue : null;
        e.IsDefault = r.IsDefault;
        e.IsActive = r.IsActive;
        return e;
    }

    private async Task ClearDefaultAsync(Guid? exceptId, CancellationToken ct)
    {
        var others = await _db.CancellationPolicies
            .Where(p => p.CompanyId == _currentUser.CompanyId && p.IsDefault && (exceptId == null || p.Id != exceptId) && !p.IsDeleted)
            .ToListAsync(ct);
        foreach (var o in others) o.IsDefault = false;
    }

    private async Task<CancellationPolicy> OwnedAsync(Guid id, CancellationToken ct)
        => await _db.CancellationPolicies.FirstOrDefaultAsync(p => p.Id == id && p.CompanyId == _currentUser.CompanyId && !p.IsDeleted, ct)
           ?? throw new AppException("Cancellation policy not found.");

    private static CancellationPolicyDto ToDto(CancellationPolicy p) => new()
    {
        Id = p.Id, Name = p.Name, FreeCancelUnit = p.FreeCancelUnit.ToString(), FreeCancelValue = p.FreeCancelValue,
        LateChargeType = p.LateChargeType.ToString(), LateChargeValue = p.LateChargeValue,
        NoShowChargeType = p.NoShowChargeType.ToString(), NoShowChargeValue = p.NoShowChargeValue,
        IsDefault = p.IsDefault, IsActive = p.IsActive,
    };
}

public interface IHotelRatePlanService
{
    Task<IReadOnlyList<RatePlanDto>> ListAsync(bool activeOnly = true, CancellationToken ct = default);
    Task<RatePlanDto> GetAsync(Guid id, CancellationToken ct = default);
    Task<RatePlanDto> CreateAsync(UpsertRatePlanRequest request, CancellationToken ct = default);
    Task<RatePlanDto> UpdateAsync(Guid id, UpsertRatePlanRequest request, CancellationToken ct = default);
    Task<RatePlanDto> SetActiveAsync(Guid id, bool isActive, CancellationToken ct = default);
}

public class HotelRatePlanService : IHotelRatePlanService
{
    private readonly MasterPosDbContext _db;
    private readonly ICurrentUserContext _currentUser;
    public HotelRatePlanService(MasterPosDbContext db, ICurrentUserContext currentUser) { _db = db; _currentUser = currentUser; }

    public async Task<IReadOnlyList<RatePlanDto>> ListAsync(bool activeOnly = true, CancellationToken ct = default)
    {
        var q = _db.RatePlans.Include(p => p.GuestCategory).ThenInclude(g => g.Currency).Include(p => p.CancellationPolicy).Include(p => p.Rates).ThenInclude(r => r.RoomType)
            .Where(p => p.CompanyId == _currentUser.CompanyId && !p.IsDeleted);
        if (activeOnly) q = q.Where(p => p.IsActive);
        return await q.OrderBy(p => p.GuestCategory.Name).ThenBy(p => p.Name).Select(p => ToDto(p)).ToListAsync(ct);
    }

    public async Task<RatePlanDto> GetAsync(Guid id, CancellationToken ct = default) => ToDto(await OwnedAsync(id, ct));

    public async Task<RatePlanDto> CreateAsync(UpsertRatePlanRequest request, CancellationToken ct = default)
    {
        await ValidateAsync(request, null, ct);
        var mealPlan = HotelEnum.Parse<MealPlan>(request.MealPlan, "meal plan");
        var e = new RatePlan { CompanyId = _currentUser.CompanyId, BranchId = _currentUser.BranchId };
        Map(e, request, mealPlan);
        if (request.IsDefault) await ClearDefaultAsync(request.GuestCategoryId, null, ct);
        _db.RatePlans.Add(e);
        await _db.SaveChangesAsync(ct);
        return await GetAsync(e.Id, ct);
    }

    public async Task<RatePlanDto> UpdateAsync(Guid id, UpsertRatePlanRequest request, CancellationToken ct = default)
    {
        var e = await OwnedAsync(id, ct);
        await ValidateAsync(request, id, ct);
        var mealPlan = HotelEnum.Parse<MealPlan>(request.MealPlan, "meal plan");
        if (request.IsDefault) await ClearDefaultAsync(request.GuestCategoryId, id, ct);
        Map(e, request, mealPlan);
        await _db.SaveChangesAsync(ct);
        return await GetAsync(e.Id, ct);
    }

    public async Task<RatePlanDto> SetActiveAsync(Guid id, bool isActive, CancellationToken ct = default)
    {
        var e = await OwnedAsync(id, ct);
        e.IsActive = isActive;
        await _db.SaveChangesAsync(ct);
        return ToDto(e);
    }

    private async Task ValidateAsync(UpsertRatePlanRequest r, Guid? selfId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(r.Name)) throw new AppException("Rate plan name is required.");
        if (r.ApplicableDaysMask < 0 || r.ApplicableDaysMask > 127) throw new AppException("Applicable days mask is out of range.");
        if (r.Priority < 0) throw new AppException("Priority cannot be negative.");
        if (r.ValidFrom is { } f && r.ValidTo is { } t && f > t) throw new AppException("Valid-from cannot be after valid-to.");
        if (!await _db.GuestCategories.AnyAsync(g => g.Id == r.GuestCategoryId && g.CompanyId == _currentUser.CompanyId && !g.IsDeleted, ct))
            throw new AppException("Guest category not found.");
        if (r.CancellationPolicyId is { } cp && !await _db.CancellationPolicies.AnyAsync(p => p.Id == cp && p.CompanyId == _currentUser.CompanyId && !p.IsDeleted, ct))
            throw new AppException("Cancellation policy not found.");
        if (await _db.RatePlans.AnyAsync(p => p.Id != selfId && p.CompanyId == _currentUser.CompanyId && p.Name == r.Name.Trim() && !p.IsDeleted, ct))
            throw new AppException($"A rate plan named '{r.Name.Trim()}' already exists.");

        var roomTypeIds = r.Rates.Select(x => x.RoomTypeId).Distinct().ToList();
        if (roomTypeIds.Count != r.Rates.Count) throw new AppException("Duplicate room type in the rate grid.");
        if (roomTypeIds.Count > 0)
        {
            var found = await _db.RoomTypes.CountAsync(rt => rt.CompanyId == _currentUser.CompanyId && !rt.IsDeleted && roomTypeIds.Contains(rt.Id), ct);
            if (found != roomTypeIds.Count) throw new AppException("One or more room types in the rate grid were not found.");
        }
        foreach (var rate in r.Rates)
            if (rate.NightlyRate < 0) throw new AppException("Nightly rate cannot be negative.");
    }

    private void Map(RatePlan e, UpsertRatePlanRequest r, MealPlan mealPlan)
    {
        e.Name = r.Name.Trim();
        e.MealPlan = mealPlan;
        e.GuestCategoryId = r.GuestCategoryId;
        e.ValidFrom = r.ValidFrom;
        e.ValidTo = r.ValidTo;
        e.ApplicableDaysMask = r.ApplicableDaysMask;
        e.CancellationPolicyId = r.CancellationPolicyId;
        e.CompanyName = string.IsNullOrWhiteSpace(r.CompanyName) ? null : r.CompanyName.Trim();
        e.Priority = r.Priority;
        e.TaxInclusive = r.TaxInclusive;
        e.IsDefault = r.IsDefault;
        e.IsActive = r.IsActive;

        // Replace the given grid line-by-line; lines not supplied are removed.
        var wanted = r.Rates.ToDictionary(x => x.RoomTypeId, x => x.NightlyRate);
        foreach (var existing in e.Rates.ToList())
            if (!wanted.ContainsKey(existing.RoomTypeId)) e.Rates.Remove(existing);
        foreach (var (roomTypeId, rate) in wanted)
        {
            var line = e.Rates.FirstOrDefault(x => x.RoomTypeId == roomTypeId);
            if (line == null) e.Rates.Add(new RatePlanRate { RoomTypeId = roomTypeId, NightlyRate = rate, CompanyId = _currentUser.CompanyId });
            else line.NightlyRate = rate;
        }
    }

    private async Task ClearDefaultAsync(Guid guestCategoryId, Guid? exceptId, CancellationToken ct)
    {
        var others = await _db.RatePlans
            .Where(p => p.CompanyId == _currentUser.CompanyId && p.GuestCategoryId == guestCategoryId && p.IsDefault
                        && (exceptId == null || p.Id != exceptId) && !p.IsDeleted)
            .ToListAsync(ct);
        foreach (var o in others) o.IsDefault = false;
    }

    private async Task<RatePlan> OwnedAsync(Guid id, CancellationToken ct)
        => await _db.RatePlans.Include(p => p.GuestCategory).ThenInclude(g => g.Currency).Include(p => p.CancellationPolicy).Include(p => p.Rates).ThenInclude(r => r.RoomType)
             .FirstOrDefaultAsync(p => p.Id == id && p.CompanyId == _currentUser.CompanyId && !p.IsDeleted, ct)
           ?? throw new AppException("Rate plan not found.");

    private static RatePlanDto ToDto(RatePlan p) => new()
    {
        Id = p.Id, Name = p.Name, MealPlan = p.MealPlan.ToString(), GuestCategoryId = p.GuestCategoryId,
        GuestCategoryName = p.GuestCategory.Name, ValidFrom = p.ValidFrom, ValidTo = p.ValidTo,
        GuestCategoryCurrencyCode = p.GuestCategory.Currency.Code,
        ApplicableDaysMask = p.ApplicableDaysMask, CancellationPolicyId = p.CancellationPolicyId,
        CancellationPolicyName = p.CancellationPolicy?.Name, TaxInclusive = p.TaxInclusive,
        CompanyName = p.CompanyName, Priority = p.Priority,
        IsDefault = p.IsDefault, IsActive = p.IsActive,
        Rates = p.Rates.OrderBy(r => r.RoomType.Name).Select(r => new RatePlanRateDto
        { RoomTypeId = r.RoomTypeId, RoomTypeName = r.RoomType.Name, NightlyRate = r.NightlyRate }).ToList(),
    };
}
