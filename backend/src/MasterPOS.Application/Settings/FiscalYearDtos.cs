namespace MasterPOS.Application.Settings;

/// <summary>One fiscal-year period (Settings → Fiscal Year). "Active Now" is
/// true when today's date falls inside the period — the date-range match that
/// every numbered document uses to resolve its year.</summary>
public record FiscalYearDto(
    Guid Id,
    string Label,
    DateOnly StartDate,
    DateOnly EndDate,
    bool IsActiveNow,
    bool IsCurrent);

public record CreateFiscalYearRequest(
    string Label,
    DateOnly StartDate,
    DateOnly EndDate,
    bool IsCurrent = false);

public record UpdateFiscalYearRequest(
    string Label,
    DateOnly StartDate,
    DateOnly EndDate,
    bool IsCurrent);