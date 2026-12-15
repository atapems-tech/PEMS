namespace PEMS.Application.Interfaces;

public sealed record TableAnalysisHead(int Id, string File, bool Success, string? Error, string? Summary, int Rows, string Confidence, string UsedOcr, int Warnings, string? DocumentNo, string? Title, string? Type, string? Discipline, string? Revision, string? Vendor, string? AreaUnit, string? System, bool CanStage);
public sealed record TableAnalysisWarning(int Id, string Warning);
public sealed record TableAnalysisRow(int Id, string Tag, string? Description, string? Signal, string? JunctionBoxTerminal, string? Cable, string? Marshalling, string? IoCard, string? Loop, string? System, string Spare, string? Remarks, string? RawExtra);
