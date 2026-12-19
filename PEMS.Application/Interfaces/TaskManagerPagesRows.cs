namespace PEMS.Application.Interfaces;

public sealed record TaskBoardHeadRow(int Id, string Key, string Name, string? Role, string? Description, string Sprint, string Hint, bool CanCreate);
public sealed record TaskBoardGroupRow(string Value, string Label, string Tone);
public sealed record TaskBoardCardRow(int Id, string Title, string Subtitle, string? Badge, string Status, string Allowed, string? RowVersion);

public sealed record TaskBacklogHeadRow(int Id, string Key, string Name, string? Role, string? Description, string Hint, bool CanCreate, bool CanManageSprints, bool CanRank);
public sealed record TaskSprintRow(int Id, string Name, string State, string StateCode, string Period, string Counts, string? Goal, bool CanStart, bool CanComplete, bool CanManage);
public sealed record TaskBacklogItemRow(int Id, string Key, string Title, string? Type, string Status, string Priority, string Assignee, DateTime? DueDate, bool Overdue, decimal? Points, string Sprint, int SprintId, bool CanRank, bool Archived);

public sealed record TaskWorkRow(int Id, string Key, string Space, string Title, string? Type, string Status, string Priority, string Assignee, DateTime? DueDate, bool Overdue, decimal? Points, bool Archived);


public sealed record TaskHeadRow(int Id, string Key, string Title, string? Type, string Space, string SpaceKey, string Status, string StatusCategory, bool Overdue, bool Archived, string? Description, string Priority, decimal? Points, DateTime? StartDate, DateTime? DueDate,
    DateTime Created, DateTime? Completed, string Sprint, string Assignee, string Reporter, string? AssignedBy, string? Related, string? RelatedUrl, string Watchers, string? CompletionNote, string? RowVersion, int? TypeId, string PriorityCode, int? WorkSpaceId, int? SprintId, int? ParentId,
    bool IsLegacy, bool CanEdit, bool CanTransition, bool CanAssign, bool CanComment, bool CanArchive, bool CanLink, bool IsWatching, string WatchNext, string ArchiveNext, bool CanCreateSubtask, int? SubtaskTypeId, string TransitionForm);
public sealed record TaskLinkRow(int Id, string Type, string? OtherKey, string? OtherTitle, string? OtherStatus, int OtherId, bool Visible, bool CanRemove);
public sealed record TaskCommentRow(int Id, string Author, DateTime Created, string Body, bool Deleted, bool CanDelete);
public sealed record TaskHistoryRow(int Id, DateTime When, string? Who, string Action, string? Changes);
