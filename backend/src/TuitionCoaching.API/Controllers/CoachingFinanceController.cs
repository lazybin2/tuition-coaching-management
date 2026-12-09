using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TuitionCoaching.API.Authorization;
using TuitionCoaching.Application.Coaching;

namespace TuitionCoaching.API.Controllers;

// No class-level [Authorize]: every action has its own policy.
// Payroll, expenses, profit/loss and settings: Coaching workspace Owner only.
[Route("api")]
public class CoachingFinanceController : ApiControllerBase
{
    private readonly IPayrollService _payroll;
    private readonly IExpenseService _expenses;
    private readonly IProfitLossService _profitLoss;
    private readonly ICoachingSettingsService _settings;
    private readonly IAuditService _audit;

    public CoachingFinanceController(
        IPayrollService payroll, IExpenseService expenses, IProfitLossService profitLoss,
        ICoachingSettingsService settings, IAuditService audit)
    {
        _payroll = payroll;
        _expenses = expenses;
        _profitLoss = profitLoss;
        _settings = settings;
        _audit = audit;
    }

    // ---------- Teacher pay setup ----------

    [HttpGet("payroll/teachers")]
    [Authorize(Policy = Policies.CoachingOwner)]
    public async Task<IActionResult> Teachers(CancellationToken ct)
        => ToResult(await _payroll.ListTeachersAsync(ct));

    [HttpPut("payroll/teachers/{userId:guid}")]
    [Authorize(Policy = Policies.CoachingOwner)]
    public async Task<IActionResult> SetPay(Guid userId, TeacherPayRequest request, CancellationToken ct)
        => ToResult(await _payroll.SetPayAsync(userId, request, ct));

    // ---------- Payroll ----------

    [HttpPost("payroll/generate")]
    [Authorize(Policy = Policies.CoachingOwner)]
    public async Task<IActionResult> Generate(GeneratePayrollRequest request, CancellationToken ct)
        => ToResult(await _payroll.GenerateAsync(request, ct));

    // ?month=2026-12-01 (default: this month)
    [HttpGet("payroll")]
    [Authorize(Policy = Policies.CoachingOwner)]
    public async Task<IActionResult> Month([FromQuery] DateOnly? month, CancellationToken ct)
        => ToResult(await _payroll.ListAsync(month, ct));

    [HttpGet("payroll/{id:guid}")]
    [Authorize(Policy = Policies.CoachingOwner)]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct)
        => ToResult(await _payroll.GetAsync(id, ct));

    [HttpPut("payroll/{id:guid}/adjustment")]
    [Authorize(Policy = Policies.CoachingOwner)]
    public async Task<IActionResult> Adjust(Guid id, AdjustSalaryRequest request, CancellationToken ct)
        => ToResult(await _payroll.AdjustAsync(id, request, ct));

    [HttpPost("payroll/{id:guid}/finalize")]
    [Authorize(Policy = Policies.CoachingOwner)]
    public async Task<IActionResult> Finalize(Guid id, CancellationToken ct)
        => ToResult(await _payroll.FinalizeAsync(id, ct));

    [HttpPost("payroll/{id:guid}/payments")]
    [Authorize(Policy = Policies.CoachingOwner)]
    public async Task<IActionResult> Pay(Guid id, PaySalaryRequest request, CancellationToken ct)
        => ToResult(await _payroll.PayAsync(id, request, ct));

    // A teacher (or the owner) sees only their own finalized salaries
    [HttpGet("me/payslips")]
    [Authorize(Policy = Policies.SessionWrite)]
    public async Task<IActionResult> MyPayslips(CancellationToken ct)
        => ToResult(await _payroll.GetMineAsync(ct));

    // ---------- Expenses ----------

    [HttpGet("expenses")]
    [Authorize(Policy = Policies.CoachingOwner)]
    public async Task<IActionResult> ListExpenses([FromQuery] ExpenseListQuery query, CancellationToken ct)
        => ToResult(await _expenses.ListAsync(query, ct));

    [HttpPost("expenses")]
    [Authorize(Policy = Policies.CoachingOwner)]
    public async Task<IActionResult> CreateExpense(ExpenseRequest request, CancellationToken ct)
        => ToResult(await _expenses.CreateAsync(request, ct));

    [HttpPut("expenses/{id:guid}")]
    [Authorize(Policy = Policies.CoachingOwner)]
    public async Task<IActionResult> UpdateExpense(Guid id, ExpenseRequest request, CancellationToken ct)
        => ToResult(await _expenses.UpdateAsync(id, request, ct));

    [HttpDelete("expenses/{id:guid}")]
    [Authorize(Policy = Policies.CoachingOwner)]
    public async Task<IActionResult> DeleteExpense(Guid id, CancellationToken ct)
        => ToResult(await _expenses.DeleteAsync(id, ct));

    // ---------- Profit / loss ----------

    [HttpGet("reports/profit-loss")]
    [Authorize(Policy = Policies.CoachingOwner)]
    public async Task<IActionResult> ProfitLoss([FromQuery] DateOnly? month, CancellationToken ct)
        => ToResult(await _profitLoss.GetAsync(month, ct));

    // ---------- Sibling discount ----------

    [HttpGet("coaching/settings")]
    [Authorize(Policy = Policies.CoachingOwner)]
    public async Task<IActionResult> GetSettings(CancellationToken ct)
        => ToResult(await _settings.GetAsync(ct));

    [HttpPut("coaching/settings")]
    [Authorize(Policy = Policies.CoachingOwner)]
    public async Task<IActionResult> UpdateSettings(UpdateCoachingSettingsRequest request, CancellationToken ct)
        => ToResult(await _settings.UpdateAsync(request, ct));

    [HttpGet("coaching/families")]
    [Authorize(Policy = Policies.CoachingOwner)]
    public async Task<IActionResult> Families(CancellationToken ct)
        => ToResult(await _settings.ListFamiliesAsync(ct));

    // ---------- Audit log (Owner of any workspace) ----------

    [HttpGet("audit-logs")]
    [Authorize(Policy = Policies.OwnerOnly)]
    public async Task<IActionResult> AuditLogs([FromQuery] AuditQuery query, CancellationToken ct)
        => ToResult(await _audit.ListAsync(query, ct));

    [HttpGet("audit-logs/entity-types")]
    [Authorize(Policy = Policies.OwnerOnly)]
    public IActionResult AuditEntityTypes() => Ok(_audit.EntityTypes());
}