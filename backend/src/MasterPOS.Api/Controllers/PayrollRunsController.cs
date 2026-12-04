using MasterPOS.Api.Features;
using MasterPOS.Application.Common;
using MasterPOS.Application.Workforce;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MasterPOS.Api.Controllers;

[Authorize]
[RequireFeature(RequiredFeature.Payroll)]
[ApiController]
[Route("api/workforce/payroll-runs")]
public class PayrollRunsController : ControllerBase
{
    private readonly IPayrollRunService _payrollRuns;

    public PayrollRunsController(IPayrollRunService payrollRuns) => _payrollRuns = payrollRuns;

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<PayrollRunDto>>> List([FromQuery] Guid? branchId, CancellationToken ct)
        => Ok(await _payrollRuns.ListAsync(branchId, ct));

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<PayrollRunDto>> Get(Guid id, CancellationToken ct)
    {
        try { return Ok(await _payrollRuns.GetAsync(id, ct)); }
        catch (AppException ex) { return NotFound(new { message = ex.Message }); }
    }

    /// <summary>The "Run Payroll" button — creates the Draft run and computes
    /// every active employee's line in this one call. Pass EmployeeIds to scope
    /// the run to chosen staff (late payments, resignation settlements).</summary>
    [HttpPost]
    public async Task<ActionResult<PayrollRunDto>> Create(CreatePayrollRunRequest request, CancellationToken ct)
    {
        try { return Ok(await _payrollRuns.CreateAsync(request, ct)); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPost("{id:guid}/recompute")]
    public async Task<ActionResult<PayrollRunDto>> Recompute(Guid id, CancellationToken ct)
    {
        try { return Ok(await _payrollRuns.RecomputeAsync(id, ct)); }
        catch (AppException ex) when (ex.Message == "Payroll run not found.") { return NotFound(new { message = ex.Message }); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPost("{id:guid}/calculate")]
    public async Task<ActionResult<PayrollRunDto>> Calculate(Guid id, CancellationToken ct)
    {
        try { return Ok(await _payrollRuns.CalculateAsync(id, ct)); }
        catch (AppException ex) when (ex.Message == "Payroll run not found.") { return NotFound(new { message = ex.Message }); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPost("{id:guid}/review")]
    public async Task<ActionResult<PayrollRunDto>> Review(Guid id, CancellationToken ct)
    {
        try { return Ok(await _payrollRuns.ReviewAsync(id, ct)); }
        catch (AppException ex) when (ex.Message == "Payroll run not found.") { return NotFound(new { message = ex.Message }); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPost("{id:guid}/approve")]
    public async Task<ActionResult<PayrollRunDto>> Approve(Guid id, CancellationToken ct)
    {
        try { return Ok(await _payrollRuns.ApproveAsync(id, ct)); }
        catch (AppException ex) when (ex.Message == "Payroll run not found.") { return NotFound(new { message = ex.Message }); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    /// <summary>The ledger accounts the "paid from Bank" option may credit —
    /// Bank root plus its sub-accounts. Kept separate from the full chart so
    /// payroll only offers real bank ledgers.</summary>
    [HttpGet("bank-accounts")]
    public async Task<ActionResult<IReadOnlyList<PayrollBankAccountDto>>> BankAccounts(CancellationToken ct)
        => Ok(await _payrollRuns.ListBankAccountsAsync(ct));

    [HttpPost("{id:guid}/pay")]
    public async Task<ActionResult<PayrollRunDto>> Pay(Guid id, PayPayrollRunRequest request, CancellationToken ct)
    {
        try { return Ok(await _payrollRuns.PayAsync(id, request, ct)); }
        catch (AppException ex) when (ex.Message == "Payroll run not found.") { return NotFound(new { message = ex.Message }); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpPost("{id:guid}/cancel")]
    public async Task<ActionResult<PayrollRunDto>> Cancel(Guid id, CancellationToken ct)
    {
        try { return Ok(await _payrollRuns.CancelAsync(id, ct)); }
        catch (AppException ex) when (ex.Message == "Payroll run not found.") { return NotFound(new { message = ex.Message }); }
        catch (AppException ex) { return BadRequest(new { message = ex.Message }); }
    }

    /// <summary>The "Payslips" button — printable payslips for every employee in
    /// this run, letterhead included. Any run status works, so payslips can be
    /// previewed before approving.</summary>
    [HttpGet("{id:guid}/payslips")]
    public async Task<ActionResult<PayrollPayslipsDto>> Payslips(Guid id, CancellationToken ct)
    {
        try { return Ok(await _payrollRuns.GetPayslipsAsync(id, ct)); }
        catch (AppException ex) { return NotFound(new { message = ex.Message }); }
    }
}
