namespace PEMS.Application.Interfaces;

public sealed record LetterListRow(int Id, string Number, string Subject, string Type, string? SenderReceiver, string Status, string Priority, bool Starred, bool Unread, DateTime? ResponseDue, bool ResponseOverdue, DateTime Date, string? Discipline, int Attachments, DateTime LastActivity, string? Snippet, string? MyRole = null, string? RowTone = null, int ThreadCount = 1);
public sealed record LetterCountsRow(int Id, int Inbox, int InboxUnread, int Shared, int Sent, int Drafts, int Starred, int Archive, int Trash, int All, int Delegated,
    int PendingApproval = 0, int ReturnedForRevision = 0, int Approved = 0, int ReferredToMe = 0);
public sealed record LetterDashboardRow(int Id, int TotalActive, int OpenLetters, int Received30, int Issued30, int OpenReferrals, int OverdueReferrals, int OverdueResponses, int AwaitingApproval, int MyDrafts, int MyReturned, int MyOpenReferrals, bool CanRunReminders = false);
public sealed record LetterBreakdownRow(string Key, int Count);
public sealed record LetterAttentionRow(int Id, string Number, string Subject, string Reason, DateTime Due, int DaysOverdue);
public sealed record LetterReportRow(int Id, int Received, int Unread, int Sent, int OpenReferrals, int OverdueReferrals, int CompletedReferrals, string AvgReferralDays, int ResponseRequired, string AvgResponseDays, string OnTimePercent, int AnsweredOnTime, int AnsweredLate, int OpenOverdue, int OpenWithinSla);
public sealed record LetterBucketRow(string Label, int Count);
public sealed record LetterSubordinateRow(int Id, string Name, string? Position, int Received, int Unread, int OpenReferrals, int OverdueReferrals, int CompletedReferrals, string AvgReferralDays);
public sealed record LetterFileResult(bool Success, string? Error, byte[] Bytes, string FileName, string ContentType);
