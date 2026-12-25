namespace PEMS.Application.Imports;

/// <summary>A problem a check of a staged import found on one row (by its position), on a field or on the row; the text in both languages.</summary>
public sealed record ImportStepError(int StagedRowId, int SourceRowNumber, string? Field, string En, string Fa);
