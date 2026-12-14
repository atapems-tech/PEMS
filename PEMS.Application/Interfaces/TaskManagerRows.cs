namespace PEMS.Application.Interfaces;

/// <summary>
/// SCRUM-756: the scalar commands of TaskManagerController as operations over the task manager and the work space services: the task steps (assign, status, archive, rank, sprint, comments, links, watch),
/// the board and backlog ordering, the bulk bar, the sprint commands and the space administration (members, statuses, transitions, types; system administrators only). The actor is the current user and the
/// error keys of the services are translated. The create and update of a task (an input object) and the save of a space stay on the controller together with the pages.
/// </summary>
public sealed record TaskManagerCreateAnswer(bool Success, string? Error, int NewId);
