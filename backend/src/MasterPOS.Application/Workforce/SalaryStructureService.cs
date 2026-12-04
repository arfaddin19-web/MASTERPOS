using MasterPOS.Application.Common;
using MasterPOS.Domain.Common;
using MasterPOS.Domain.Workforce;
using MasterPOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MasterPOS.Application.Workforce;

public class SalaryStructureService : ISalaryStructureService
{
    private readonly MasterPosDbContext _db;
    private readonly ICurrentUserContext _currentUser;

    public SalaryStructureService(MasterPosDbContext db, ICurrentUserContext currentUser)
    {
        _db = db;
        _currentUser = currentUser;
    }

    // ---- Components ----

    public async Task<IReadOnlyList<SalaryComponentDto>> ListComponentsAsync(CancellationToken ct = default)
    {
        var components = await _db.SalaryComponents
            .Where(c => c.CompanyId == _currentUser.CompanyId && !c.IsDeleted)
            .OrderBy(c => c.ComponentType).ThenBy(c => c.Name)
            .ToListAsync(ct);
        return components.Select(ToDto).ToList();
    }

    public async Task<SalaryComponentDto> CreateComponentAsync(UpsertSalaryComponentRequest request, CancellationToken ct = default)
    {
        var component = Upsert(request);
        component.CompanyId = _currentUser.CompanyId;
        _db.SalaryComponents.Add(component);
        await _db.SaveChangesAsync(ct);
        return ToDto(component);
    }

    public async Task<SalaryComponentDto> UpdateComponentAsync(Guid id, UpsertSalaryComponentRequest request, CancellationToken ct = default)
    {
        var component = await GetOwnedComponentAsync(id, ct);
        var merged = Upsert(request);
        component.Name = merged.Name;
        component.ComponentType = merged.ComponentType;
        component.IsPercent = merged.IsPercent;
        component.Value = merged.Value;
        component.IsActive = merged.IsActive;
        await _db.SaveChangesAsync(ct);
        return ToDto(component);
    }

    public async Task DeleteComponentAsync(Guid id, CancellationToken ct = default)
    {
        var component = await GetOwnedComponentAsync(id, ct);
        var inUse = await _db.EmployeeSalaryStructures.AnyAsync(s => s.SalaryComponentId == component.Id && !s.IsDeleted, ct);
        if (inUse)
            throw new AppException("This component is part of an employee's salary structure — remove it from those employees first.");
        component.IsDeleted = true;
        await _db.SaveChangesAsync(ct);
    }

    // ---- Employee structure ----

    public async Task<EmployeeSalaryStructureDto> GetEmployeeStructureAsync(Guid employeeId, CancellationToken ct = default)
    {
        var employee = await GetOwnedEmployeeAsync(employeeId, ct);
        var rows = await _db.EmployeeSalaryStructures
            .Include(s => s.SalaryComponent)
            .Where(s => s.EmployeeId == employee.Id && !s.IsDeleted)
            .OrderBy(s => s.SalaryComponent.ComponentType).ThenBy(s => s.SalaryComponent.Name)
            .ToListAsync(ct);

        return ToEmployeeDto(employee, rows);
    }

    public async Task<EmployeeSalaryStructureDto> SaveEmployeeStructureAsync(UpsertEmployeeSalaryStructureRequest request, CancellationToken ct = default)
    {
        var employee = await GetOwnedEmployeeAsync(request.EmployeeId, ct);

        var existing = await _db.EmployeeSalaryStructures
            .Where(s => s.EmployeeId == employee.Id && !s.IsDeleted)
            .ToListAsync(ct);
        _db.EmployeeSalaryStructures.RemoveRange(existing);

        if (request.Items.Count > 0)
        {
            var componentIds = request.Items.Select(i => i.ComponentId).Distinct().ToList();
            var components = await _db.SalaryComponents
                .Where(c => componentIds.Contains(c.Id) && c.CompanyId == _currentUser.CompanyId && !c.IsDeleted && c.IsActive)
                .ToDictionaryAsync(c => c.Id, ct);
            if (components.Count != componentIds.Count)
                throw new AppException("One or more salary components no longer exist or are inactive.");

            foreach (var item in request.Items)
            {
                if (item.Value < 0)
                    throw new AppException("Component values can't be negative.");
                if (components[item.ComponentId].IsPercent && item.Value > 100m)
                    throw new AppException($"'{components[item.ComponentId].Name}' is a percentage — it can't exceed 100.");

                _db.EmployeeSalaryStructures.Add(new EmployeeSalaryStructure
                {
                    CompanyId = _currentUser.CompanyId,
                    EmployeeId = employee.Id,
                    SalaryComponentId = item.ComponentId,
                    Value = item.Value,
                });
            }
        }
        await _db.SaveChangesAsync(ct);

        var rows = await _db.EmployeeSalaryStructures
            .Include(s => s.SalaryComponent)
            .Where(s => s.EmployeeId == employee.Id && !s.IsDeleted)
            .OrderBy(s => s.SalaryComponent.ComponentType).ThenBy(s => s.SalaryComponent.Name)
            .ToListAsync(ct);
        return ToEmployeeDto(employee, rows);
    }

    public async Task<IReadOnlyList<EmployeeSalaryStructureDto>> ListAllEmployeeStructuresAsync(CancellationToken ct = default)
    {
        var employees = await _db.Employees
            .Where(e => e.CompanyId == _currentUser.CompanyId && e.IsActive && !e.IsDeleted)
            .OrderBy(e => e.FullName)
            .ToListAsync(ct);

        var allRows = await _db.EmployeeSalaryStructures
            .Include(s => s.SalaryComponent)
            .Where(s => employees.Select(e => e.Id).Contains(s.EmployeeId) && !s.IsDeleted)
            .ToListAsync(ct);

        return employees.Select(e =>
        {
            var rows = allRows.Where(s => s.EmployeeId == e.Id)
                .OrderBy(s => s.SalaryComponent.ComponentType).ThenBy(s => s.SalaryComponent.Name)
                .ToList();
            return ToEmployeeDto(e, rows);
        }).ToList();
    }

    public async Task<int> ApplyComponentToAllAsync(ApplySalaryComponentToAllRequest request, CancellationToken ct = default)
    {
        if (request.Value < 0)
            throw new AppException("Component values can't be negative.");

        var component = await GetOwnedComponentAsync(request.SalaryComponentId, ct);
        if (!component.IsActive)
            throw new AppException($"'{component.Name}' is inactive — activate it before applying it to everyone.");
        if (component.IsPercent && request.Value > 100m)
            throw new AppException($"'{component.Name}' is a percentage — it can't exceed 100.");

        var employees = await _db.Employees
            .Where(e => e.CompanyId == _currentUser.CompanyId && e.IsActive && !e.IsDeleted)
            .Select(e => e.Id)
            .ToListAsync(ct);
        if (employees.Count == 0) return 0;

        var existing = await _db.EmployeeSalaryStructures
            .Where(s => employees.Contains(s.EmployeeId) && s.SalaryComponentId == component.Id && !s.IsDeleted)
            .ToListAsync(ct);

        var applied = 0;
        foreach (var employeeId in employees)
        {
            var owned = existing.SingleOrDefault(s => s.EmployeeId == employeeId);
            if (owned is not null)
            {
                owned.Value = request.Value;
            }
            else
            {
                _db.EmployeeSalaryStructures.Add(new EmployeeSalaryStructure
                {
                    CompanyId = _currentUser.CompanyId,
                    EmployeeId = employeeId,
                    SalaryComponentId = component.Id,
                    Value = request.Value,
                });
            }
            applied++;
        }
        await _db.SaveChangesAsync(ct);
        return applied;
    }

    // ---- helpers ----

    private static EmployeeSalaryStructureDto ToEmployeeDto(Employee employee, List<EmployeeSalaryStructure> rows)
    {
        var components = rows.Select(s => rowToComponent(employee.BasicSalary, s)).ToList();
        var totalEarnings = components.Where(c => c.ComponentType == "Earning").Sum(c => c.ComputedAmount);
        var totalDeductions = components.Where(c => c.ComponentType == "Deduction").Sum(c => c.ComputedAmount);
        return new EmployeeSalaryStructureDto(employee.Id, employee.FullName, employee.BasicSalary,
            components, Math.Round(totalEarnings, 2), Math.Round(totalDeductions, 2));
    }

    private static EmployeeSalaryComponentRowDto rowToComponent(decimal basic, EmployeeSalaryStructure s)
    {
        var amount = s.SalaryComponent.IsPercent ? basic * s.Value / 100m : s.Value;
        return new EmployeeSalaryComponentRowDto(s.Id, s.SalaryComponentId, s.SalaryComponent.Name,
            s.SalaryComponent.ComponentType.ToString(), s.SalaryComponent.IsPercent, s.Value, Math.Round(amount, 2));
    }

    private static SalaryComponent Upsert(UpsertSalaryComponentRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
            throw new AppException("Component name is required.");
        if (!Enum.TryParse<SalaryComponentType>(request.ComponentType, ignoreCase: true, out var type))
            throw new AppException($"Unknown component type '{request.ComponentType}'.");
        if (request.Value < 0)
            throw new AppException("Component value can't be negative.");
        if (request.IsPercent && request.Value > 100m)
            throw new AppException("A percentage-based component can't exceed 100.");

        return new SalaryComponent
        {
            Name = request.Name.Trim(),
            ComponentType = type,
            IsPercent = request.IsPercent,
            Value = request.Value,
            IsActive = request.IsActive,
        };
    }

    private async Task<SalaryComponent> GetOwnedComponentAsync(Guid id, CancellationToken ct)
    {
        var component = await _db.SalaryComponents.SingleOrDefaultAsync(
            c => c.Id == id && c.CompanyId == _currentUser.CompanyId && !c.IsDeleted, ct);
        return component ?? throw new AppException("Salary component not found.");
    }

    private async Task<Employee> GetOwnedEmployeeAsync(Guid employeeId, CancellationToken ct)
    {
        var employee = await _db.Employees.SingleOrDefaultAsync(
            e => e.Id == employeeId && e.CompanyId == _currentUser.CompanyId && !e.IsDeleted, ct);
        return employee ?? throw new AppException("The selected employee does not exist.");
    }

    private static SalaryComponentDto ToDto(SalaryComponent c) =>
        new(c.Id, c.Name, c.ComponentType.ToString(), c.IsPercent, c.Value, c.IsActive);
}