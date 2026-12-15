namespace PEMS.Application.Interfaces;

/// <summary>One equipment with recurring NCRs (SCRUM-668).</summary>
public sealed record AiNcrPatternRow(int EquipmentId, string EquipmentTagNumber, string EquipmentName, int NcrCount, string NcrNumbers, string? DominantQcDiscipline, bool HasOpenMoc, string Suggestion);

/// <summary>One group of the delay analysis (discipline, stage or vendor).</summary>
public sealed record AiDelayGroupRow(string GroupName, int Count, double AvgDelayDays);

/// <summary>The totals and the narrative of the delay analysis (one row).</summary>
public sealed record AiDelaySummaryRow(int TotalDelayedDocuments, double AverageDelayDays, string? NarrativeSummary);
