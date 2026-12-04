using MasterPOS.Domain.Common;

namespace MasterPOS.Domain.Hotel;

/// <summary>Quick-add amenity list used by Room Type (AC, TV, Wi-Fi...).</summary>
public class Amenity : CompanyOwnedEntity
{
    public string Name { get; set; } = null!;
    public bool IsActive { get; set; } = true;
}
