namespace PEMS.Application.Interfaces;

/// <summary>One choice of a form list (a value and its label); the QC create forms (SCRUM-694) and the MDB options read it. SCRUM-1321: kept here when the QC operations moved.</summary>
public sealed record QcOption(string Value, string Label);
