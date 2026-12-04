using MasterPOS.Application.Common;
using MasterPOS.Domain.Common;
using MasterPOS.Domain.Workforce;
using MasterPOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MasterPOS.Application.Workforce;

public class EmployeeContractService : IEmployeeContractService
{
    private readonly MasterPosDbContext _db;
    private readonly ICurrentUserContext _currentUser;

    public EmployeeContractService(MasterPosDbContext db, ICurrentUserContext currentUser)
    {
        _db = db;
        _currentUser = currentUser;
    }

    public async Task<IReadOnlyList<EmployeeContractDto>> ListAsync(
        Guid? employeeId = null, bool activeOnly = false, CancellationToken ct = default)
    {
        var query = _db.EmployeeContracts
            .Include(c => c.Employee)
            .Where(c => c.Employee.CompanyId == _currentUser.CompanyId && !c.IsDeleted);
        if (employeeId is { } e) query = query.Where(c => c.EmployeeId == e);

        var contracts = await query.OrderByDescending(c => c.StartDate).ToListAsync(ct);
        if (activeOnly)
        {
            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            contracts = contracts.Where(c => IsActive(c, today)).ToList();
        }
        return contracts.Select(ToDto).ToList();
    }

    public async Task<EmployeeContractDto> CreateAsync(CreateEmployeeContractRequest request, CancellationToken ct = default)
    {
        var employee = await GetOwnedEmployeeAsync(request.EmployeeId, ct);
        var contractType = ParseContractType(request.ContractType);
        ValidateDates(request.StartDate, request.EndDate, request.ResignationDate);

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        if (IsActive(request.StartDate, request.EndDate, request.ResignationDate, today) &&
            await HasActiveContractAsync(employee.Id, today, ct))
            throw new AppException($"'{employee.FullName}' already has an active contract — resign or close it first.");

        var contract = new EmployeeContract
        {
            CompanyId = _currentUser.CompanyId,
            EmployeeId = employee.Id,
            ContractType = contractType,
            Designation = request.Designation,
            StartDate = request.StartDate,
            EndDate = request.EndDate,
            ResignationDate = request.ResignationDate,
            Notes = request.Notes,
        };
        _db.EmployeeContracts.Add(contract);
        await _db.SaveChangesAsync(ct);

        return ToDto(await GetOwnedAsync(contract.Id, ct));
    }

    public async Task<EmployeeContractDto> UpdateAsync(Guid id, UpdateEmployeeContractRequest request, CancellationToken ct = default)
    {
        var contract = await GetOwnedAsync(id, ct);
        var contractType = ParseContractType(request.ContractType);
        ValidateDates(request.StartDate, request.EndDate, request.ResignationDate);

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        if (IsActive(request.StartDate, request.EndDate, request.ResignationDate, today) &&
            await HasActiveContractAsync(contract.EmployeeId, today, ct))
            throw new AppException("This employee already has another active contract.");

        contract.ContractType = contractType;
        contract.Designation = request.Designation;
        contract.StartDate = request.StartDate;
        contract.EndDate = request.EndDate;
        contract.ResignationDate = request.ResignationDate;
        contract.Notes = request.Notes;
        await _db.SaveChangesAsync(ct);

        return ToDto(contract);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var contract = await GetOwnedAsync(id, ct);
        contract.IsDeleted = true;
        await _db.SaveChangesAsync(ct);
    }

    private async Task<bool> HasActiveContractAsync(Guid employeeId, DateOnly today, CancellationToken ct)
    {
        var contracts = await _db.EmployeeContracts
            .Where(c => c.EmployeeId == employeeId && !c.IsDeleted)
            .ToListAsync(ct);
        return contracts.Any(c => IsActive(c, today));
    }

    private static bool IsActive(EmployeeContract c, DateOnly today)
        => c.ResignationDate is null && (c.EndDate is null || c.EndDate >= today);

    private static bool IsActive(DateOnly start, DateOnly? end, DateOnly? resignation, DateOnly today)
        => resignation is null && (end is null || end >= today);

    private static void ValidateDates(DateOnly start, DateOnly? end, DateOnly? resignation)
    {
        if (end is { } e && e <= start)
            throw new AppException("Contract end date must be after the start date.");
        if (resignation is { } r && r < start)
            throw new AppException("Resignation date can't be before the contract start date.");
    }

    private static EmployeeContractType ParseContractType(string? value)
    {
        if (!Enum.TryParse<EmployeeContractType>(value, ignoreCase: true, out var parsed))
            throw new AppException($"Unknown contract type '{value}'.");
        return parsed;
    }

    private async Task<Employee> GetOwnedEmployeeAsync(Guid employeeId, CancellationToken ct)
    {
        var employee = await _db.Employees.SingleOrDefaultAsync(
            e => e.Id == employeeId && e.CompanyId == _currentUser.CompanyId && !e.IsDeleted, ct);
        return employee ?? throw new AppException("The selected employee does not exist.");
    }

    private async Task<EmployeeContract> GetOwnedAsync(Guid id, CancellationToken ct)
    {
        var contract = await _db.EmployeeContracts
            .Include(c => c.Employee)
            .SingleOrDefaultAsync(c => c.Id == id && c.Employee.CompanyId == _currentUser.CompanyId && !c.IsDeleted, ct);
        return contract ?? throw new AppException("Contract not found.");
    }

    private static EmployeeContractDto ToDto(EmployeeContract c)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var status = c.ResignationDate is not null
            ? "Resigned"
            : c.EndDate is { } end && end < today
                ? "Expired"
                : "Active";
        return new EmployeeContractDto(c.Id, c.EmployeeId, c.Employee.FullName, c.ContractType.ToString(),
            c.Designation, c.StartDate, c.EndDate, c.ResignationDate, status, c.Notes);
    }
}