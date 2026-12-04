namespace MasterPOS.Application.Masters;

public record TerminalDto(Guid Id, Guid BranchId, string BranchName, string Name, bool IsActive);

public record CreateTerminalRequest(Guid BranchId, string Name);

public record UpdateTerminalRequest(string Name);

public record SetTerminalActiveRequest(bool IsActive);