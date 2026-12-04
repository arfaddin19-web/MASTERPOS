using MasterPOS.Domain.Common;

namespace MasterPOS.Domain.Hotel;

/// <summary>Room Type master (design recap 3.1). No rate here (rates live in
/// the Rate Plan grid) and no room count (calculated from <see cref="Room"/>);
/// VAT follows the global company settings.</summary>
public class RoomType : CompanyOwnedEntity
{
    public Guid? BranchId { get; set; }
    public string Name { get; set; } = null!;
    public string? ShortCode { get; set; }
    public BedType BedType { get; set; }
    public byte MaxAdults { get; set; }
    public byte MaxChildren { get; set; }

    /// <summary>Yes/No; the extra-bed charge comes from Extra Services.</summary>
    public bool ExtraBedAllowed { get; set; }

    public string? Description { get; set; }

    /// <summary>Income ledger for this room type; null = the default
    /// "Room Revenue" account.</summary>
    public Guid? RevenueAccountId { get; set; }

    public bool IsActive { get; set; } = true;

    public ICollection<RoomTypeAmenity> Amenities { get; set; } = new List<RoomTypeAmenity>();
    public ICollection<Room> Rooms { get; set; } = new List<Room>();
}

/// <summary>Which amenities a room type has (many-to-many).</summary>
public class RoomTypeAmenity
{
    /// <summary>Owning company (tenant key) — stamped by SaveChanges from the
    /// parent RoomType (the row belongs to the room type, not the amenity).</summary>
    public Guid CompanyId { get; set; }

    public Guid RoomTypeId { get; set; }
    public Guid AmenityId { get; set; }

    public RoomType RoomType { get; set; } = null!;
    public Amenity Amenity { get; set; } = null!;
}
