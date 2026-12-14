namespace PEMS.Application.Interfaces;

/// <summary>A choice of the task pages (value, label); SCRUM-1320: moved out of the deleted ITaskPagesOperations, used by the task manager pages and the named queries of the module tasks.</summary>
public sealed record TaskChoice(string Value, string Label);
