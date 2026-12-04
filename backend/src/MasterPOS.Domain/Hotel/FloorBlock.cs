using MasterPOS.Domain.Common;

namespace MasterPOS.Domain.Hotel;

/// <summary>Floor/Block quick-add list used by Room (design recap 3.2).
/// Deliberately separate from the restaurant DiningTables/floor master.</summary>
public class FloorBlock : CompanyOwnedEntity
{
    public string Name { get; set; } = null!;
    public bool IsActive { get; set; } = true;
}
