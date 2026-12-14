namespace PEMS.Application.Interfaces;

/// <summary>
/// SCRUM-716, 715: the commands of the letter details page as operations: the letter's own access check (a letter the user may not see is refused), the response requirement, the star, the recipients, the tags,
/// the review steps, the issue and close, the draft edits, the referrals, the signature, and the send, archive, approver change and draft discard of the compose workspace. Each keeps the rule and the texts of
/// LetterController and LetterComposeController. The list, the details page, create, reply, the composer's own JSON endpoints, the bulk bar and the files stay on the controllers.
/// </summary>
public sealed record LetterEmployeeChoice(int EmployeeId, string Name);
public sealed record LetterThreadMemberRow(int LetterId, int? ParentLetterId, int Depth, string? LetterNumber, string? Subject, string? LetterType, string? Status, string? SenderName, bool IsCurrent, string Date, string Url);
