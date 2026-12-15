namespace PEMS.Application.Interfaces;

public sealed record DocImportBatchRow(int Id, string File, string Project, DateTime ImportDate, int Total, int Valid, int Warning, int Error, int Duplicate, string Status);
public sealed record DocImportHeadRow(int Id, string File, string Project, int Total, int Valid, int Warning, int Error, int Duplicate, string Status, bool Staged, string? HeaderWarnings);
public sealed record VdrImportRow(int Id, int RowNumber, bool Include, string DocumentNumber, string? Vendor, string? Type, string? Discipline, int Revisions, string Validation, string? Message, string Duplicate, bool CanToggle, bool CanInclude, bool CanExclude);
public sealed record MdrImportRow(int Id, int RowNumber, bool Include, string? Sheet, string DocumentNumber, string? Title, string? Scope, string? Area, string? Discipline, string? Revision, string? CommentStatus, string? FinalStatus, string? Remark, string Frozen,
    string Validation, string? Message, string Duplicate, bool CanInclude, bool CanExclude);
