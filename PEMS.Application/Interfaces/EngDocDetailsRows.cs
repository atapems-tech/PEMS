namespace PEMS.Application.Interfaces;

public sealed record EngDocHeadRow(int Id, string DocumentNo, string Title, string Status, string Revision, bool Frozen, bool OnHold, string? Project, string? Discipline, string? Area, string? Type, DateTime Created, string? Description, string? IssuePurpose, string? PreparedBy, string? CheckedBy, string? ApprovedBy,
    string? CommentStatus, string? ClientResponse, string? Equipment, int? EquipmentId, string? Contract, int? ContractId, string? NextStep, string? FrozenNote, string? PidOf, string Stage, string StageLabel,
    bool CanSubmit, bool CanCheck, bool CanReject, bool CanRevise, bool CanIdc, string? Waiting, bool CanApprove, bool CanIssue, bool CanClient, bool CanNewRevision, bool CanFreeze, bool CanUnfreeze, bool CanHold, bool CanRelease, bool CanAssign, string SubmitLabel,
    string? CheckedSignature = null, string? ApprovedSignature = null);
public sealed record EngDocStageRow(string Stage, string Step, string StepLabel, string StepName = "", string StepRole = "");
public sealed record EngDocIdcRow(int Id, string Discipline, string Status, string? Comment, string? RespondedBy, DateTime? Responded);
public sealed record EngDocHistoryRow(int Id, DateTime When, string Action, string? From, string? To, string? Decision, string? By, string? Comment);
public sealed record EngDocOption(string Value, string Label);
