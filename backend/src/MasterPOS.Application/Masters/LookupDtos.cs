namespace MasterPOS.Application.Masters;

public record ProductCategoryDto(Guid Id, string Name, Guid? ParentCategoryId);
public record CreateProductCategoryRequest(string Name, Guid? ParentCategoryId);
public record UpdateProductCategoryRequest(string Name, Guid? ParentCategoryId);

public record ProductGroupDto(Guid Id, string Name, int Code);
public record CreateProductGroupRequest(string Name);
public record UpdateProductGroupRequest(string Name);

public record UnitDto(Guid Id, string Name, string? ShortCode);
public record CreateUnitRequest(string Name, string? ShortCode);
public record UpdateUnitRequest(string Name, string? ShortCode);

public record WarehouseDto(Guid Id, string Name, Guid BranchId, bool IsDefault);
public record CreateWarehouseRequest(string Name, Guid BranchId, bool IsDefault);
public record UpdateWarehouseRequest(string Name, bool IsDefault);
