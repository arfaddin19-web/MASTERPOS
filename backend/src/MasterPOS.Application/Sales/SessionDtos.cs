namespace MasterPOS.Application.Sales;

public record OpenSessionRequest(string TerminalName, decimal Float);

public record PosSessionSummaryDto(
    Guid Id, string TerminalName, string? CashierName, decimal FloatAmount,
    DateTime OpenedAtUtc,
    decimal CashCollected, decimal CardCollected, decimal OtherCollected,
    decimal RefundCash, decimal PayoutTotal, decimal ExpectedCash,
    Guid? OpenedByUserId = null);

public record CloseSessionRequest(decimal DeclaredCash, string? Note);

public record ClosedSessionDto(
    Guid Id, string TerminalName, string? CashierName, decimal FloatAmount,
    DateTime OpenedAtUtc, DateTime ClosedAtUtc,
    decimal CashCollected, decimal CardCollected, decimal OtherCollected,
    decimal RefundCash, decimal PayoutTotal, decimal ExpectedCash,
    decimal DeclaredCash, decimal Variance);

public record OpenSessionListDto(Guid Id, string TerminalName, string? CashierName,
    decimal FloatAmount, DateTime OpenedAtUtc);

public record BusinessDaySummaryDto(
    DateOnly BusinessDate, string? Notes, DateTime? ClosedAtUtc,
    decimal CashCollected, decimal CardCollected, decimal OtherCollected,
    decimal RefundCash, decimal PayoutTotal, decimal ExpectedCashTotal,
    IReadOnlyList<ClosedSessionDto> Sessions,
    IReadOnlyList<string> UnclosedTerminals,
    IReadOnlyList<string> OpenTables);

public record EndDayRequest(DateOnly BusinessDate, decimal DeclaredCashTotal, string? Notes);