using MasterPOS.Application.Common;
using MasterPOS.Application.Masters;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MasterPOS.Api.Controllers;

/// <summary>
/// The "+ quick-add" lookups from the Product form. Grouped in one
/// controller — each is a two-endpoint list/create pair, not worth its own file.
/// </summary>
[Authorize]
[ApiController]
[Route("api/masters")]
public class MastersLookupsController : ControllerBase
{
    private readonly IProductCategoryService _categories;
    private readonly IProductGroupService _groups;
    private readonly IUnitService _units;
    private readonly IWarehouseService _warehouses;

    public MastersLookupsController(
        IProductCategoryService categories, IProductGroupService groups, IUnitService units,
        IWarehouseService warehouses)
    {
        _categories = categories;
        _groups = groups;
        _units = units;
        _warehouses = warehouses;
    }

    [HttpGet("categories")]
    public async Task<ActionResult<IReadOnlyList<ProductCategoryDto>>> ListCategories(CancellationToken ct)
        => Ok(await _categories.ListAsync(ct));

    [HttpPost("categories")]
    public async Task<ActionResult<ProductCategoryDto>> CreateCategory(CreateProductCategoryRequest request, CancellationToken ct)
    {
        try { return Ok(await _categories.CreateAsync(request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPut("categories/{id:guid}")]
    public async Task<ActionResult<ProductCategoryDto>> UpdateCategory(Guid id, UpdateProductCategoryRequest request, CancellationToken ct)
    {
        try { return Ok(await _categories.UpdateAsync(id, request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpDelete("categories/{id:guid}")]
    public async Task<ActionResult> DeleteCategory(Guid id, CancellationToken ct)
    {
        try { await _categories.DeleteAsync(id, ct); return NoContent(); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpGet("groups")]
    public async Task<ActionResult<IReadOnlyList<ProductGroupDto>>> ListGroups(CancellationToken ct)
        => Ok(await _groups.ListAsync(ct));

    [HttpPost("groups")]
    public async Task<ActionResult<ProductGroupDto>> CreateGroup(CreateProductGroupRequest request, CancellationToken ct)
    {
        try { return Ok(await _groups.CreateAsync(request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPut("groups/{id:guid}")]
    public async Task<ActionResult<ProductGroupDto>> UpdateGroup(Guid id, UpdateProductGroupRequest request, CancellationToken ct)
    {
        try { return Ok(await _groups.UpdateAsync(id, request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpDelete("groups/{id:guid}")]
    public async Task<ActionResult> DeleteGroup(Guid id, CancellationToken ct)
    {
        try { await _groups.DeleteAsync(id, ct); return NoContent(); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpGet("units")]
    public async Task<ActionResult<IReadOnlyList<UnitDto>>> ListUnits(CancellationToken ct)
        => Ok(await _units.ListAsync(ct));

    [HttpPost("units")]
    public async Task<ActionResult<UnitDto>> CreateUnit(CreateUnitRequest request, CancellationToken ct)
    {
        try { return Ok(await _units.CreateAsync(request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPut("units/{id:guid}")]
    public async Task<ActionResult<UnitDto>> UpdateUnit(Guid id, UpdateUnitRequest request, CancellationToken ct)
    {
        try { return Ok(await _units.UpdateAsync(id, request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpDelete("units/{id:guid}")]
    public async Task<ActionResult> DeleteUnit(Guid id, CancellationToken ct)
    {
        try { await _units.DeleteAsync(id, ct); return NoContent(); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpGet("warehouses")]
    public async Task<ActionResult<IReadOnlyList<WarehouseDto>>> ListWarehouses(CancellationToken ct)
        => Ok(await _warehouses.ListAsync(ct));

    [HttpPost("warehouses")]
    public async Task<ActionResult<WarehouseDto>> CreateWarehouse(CreateWarehouseRequest request, CancellationToken ct)
    {
        try { return Ok(await _warehouses.CreateAsync(request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPut("warehouses/{id:guid}")]
    public async Task<ActionResult<WarehouseDto>> UpdateWarehouse(Guid id, UpdateWarehouseRequest request, CancellationToken ct)
    {
        try { return Ok(await _warehouses.UpdateAsync(id, request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpDelete("warehouses/{id:guid}")]
    public async Task<ActionResult> DeleteWarehouse(Guid id, CancellationToken ct)
    {
        try { await _warehouses.DeleteAsync(id, ct); return NoContent(); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }
}
