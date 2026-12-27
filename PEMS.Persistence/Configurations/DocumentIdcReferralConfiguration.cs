using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

public sealed class DocumentIdcReferralConfiguration() : Mapping<DocumentIdcReferral>(builder =>
{
    builder.HasIndex(x => new { x.DocumentId, x.DisciplineId }).IsUnique();

    // SCRUM-1250 (wave 2d): database defaults, so the link-list field review-disciplines of vdr.item (a join table written by the record engine) needs no
    // value for them
    builder.Property(x => x.Status).HasMaxLength(20).IsRequired().HasDefaultValue("Pending");
    builder.Property(x => x.CreatedDate).HasDefaultValueSql("GETDATE()");
    builder.Length(2000, x => x.Comment);

    builder.Restrict(x => x.Discipline);
});
