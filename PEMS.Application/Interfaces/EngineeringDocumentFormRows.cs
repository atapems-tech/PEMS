using PEMS.Application.Common;

namespace PEMS.Application.Interfaces;

public sealed record EngDocSaveAnswer(bool Success, string? Error, int NewId);
public sealed record EngDocEditRow(int Id, string DocumentNo, string DocumentType, string Title, string? Description, int ProjectId, int DisciplineId, string? Area, string? IssuePurpose, string? PreparedBy, string? CheckedBy, string? ApprovedBy, int? EquipmentId, int? ContractId, int? RelatedMRId);
public sealed record EngDocChoice(string Value, string Label);
