namespace MasterPOS.Application.Masters;

/// <summary>The POS terminal master list. Sessions/bills/payouts/refunds all
/// carry a terminal name and Day End reconciles on it, so names live here as
/// a controlled list — no free text, no typo-created phantom terminals.</summary>
public interface ITerminalService
{
    Task<TerminalDto> CreateAsync(CreateTerminalRequest request, CancellationToken ct = default);
    Task<TerminalDto> UpdateAsync(Guid id, UpdateTerminalRequest request, CancellationToken ct = default);
    /// <summary>Hides/shows a terminal in the pickers and blocks new sessions on
    /// an inactive one. Never deletes history — bills keep their stamp.</summary>
    Task<TerminalDto> SetActiveAsync(Guid id, SetTerminalActiveRequest request, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
    Task<TerminalDto> GetAsync(Guid id, CancellationToken ct = default);
    Task<IReadOnlyList<TerminalDto>> ListAsync(Guid? branchId = null, bool activeOnly = false, CancellationToken ct = default);
}