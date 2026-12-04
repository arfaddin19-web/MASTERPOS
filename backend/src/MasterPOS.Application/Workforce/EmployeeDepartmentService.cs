using MasterPOS.Application.Common;
using MasterPOS.Domain.Common;
using MasterPOS.Domain.Workforce;
using MasterPOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MasterPOS.Application.Workforce;

public interface IEmployeeDepartmentService
{
    Task<IReadOnlyList<EmployeeDepartmentDto>> ListAsync(bool activeOnly = false, CancellationToken ct = default);
    Task<EmployeeDepartmentDto> CreateAsync(CreateEmployeeDepartmentRequest request, CancellationToken ct = default);
}

public class EmployeeDepartmentService : IEmployeeDepartmentService
{
    private readonly MasterPosDbContext _db;
    private readonly ICurrentUserContext _currentUser;

    public EmployeeDepartmentService(MasterPosDbContext db, ICurrentUserContext currentUser)
    {
        _db = db;
        _currentUser = currentUser;
    }

    public async Task<IReadOnlyList<EmployeeDepartmentDto>> ListAsync(bool activeOnly = false, CancellationToken ct = default)
    {
        var query = _db.EmployeeDepartments
            .Where(d => d.CompanyId == _currentUser.CompanyId && !d.IsDeleted);
        if (activeOnly) query = query.Where(d => d.IsActive);

        var departments = await query.OrderBy(d => d.Name).ToListAsync(ct);
        return departments.Select(ToDto).ToList();
    }

    public async Task<EmployeeDepartmentDto> CreateAsync(CreateEmployeeDepartmentRequest request, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
            throw new AppException("Department name is required.");
        var name = request.Name.Trim();

        var existing = await _db.EmployeeDepartments
            .SingleOrDefaultAsync(d => d.CompanyId == _currentUser.CompanyId && d.Name == name && !d.IsDeleted, ct);
        if (existing is not null)
            throw new AppException($"Department '{name}' already exists.");

        var department = new EmployeeDepartment
        {
            CompanyId = _currentUser.CompanyId,
            Name = name,
        };
        _db.EmployeeDepartments.Add(department);
        await _db.SaveChangesAsync(ct);
        return ToDto(department);
    }

    private static EmployeeDepartmentDto ToDto(EmployeeDepartment d) => new(d.Id, d.Name, d.IsActive);
}