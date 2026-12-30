using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

/// <summary>The tables of official letters, one class for each entity.</summary>
public sealed class LetterConfiguration() : Mapping<Letter>(builder =>
{
    builder.Restrict(x => x.Project, x => x.Discipline, x => x.ReceiverDepartment, x => x.ReceiverEmployee, x => x.RelatedDocument,
        x => x.ParentLetter);

    // finds a letter registered twice (party + number of the sender) and the letters of one party; not unique on purpose, old data may have doubles
    builder.HasIndex(x => new { x.CorrespondentPartyId, x.SenderReference });
    builder.HasIndex(x => x.LetterNumber);
    builder.HasIndex(x => new { x.Status, x.IsActive });
    builder.HasIndex(x => x.RegisteredById);
    builder.HasIndex(x => x.SenderEmployeeId);

    builder.HasIndex(x => new { x.IsActive, x.LetterDate });
    builder.HasIndex(x => x.Status);
    builder.HasIndex(x => x.LetterType);
});

public sealed class NotificationConfiguration() : Mapping<Notification>(builder =>
{
    builder.HasIndex(x => new { x.UserId, x.IsRead });

    // the active inbox (DismissedDate IS NULL) by date; (UserId, IsRead) is enough for the counter
    builder.HasIndex(x => new { x.UserId, x.DismissedDate, x.CreatedDate });
});

public sealed class DocumentAttachmentLetterConfiguration() : Mapping<DocumentAttachment>(builder =>
{
    builder.RowOf(x => x.Letter, x => x.Attachments);
});
