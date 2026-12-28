using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

public sealed class DocumentIdcReferralConfiguration() : Mapping<DocumentIdcReferral>(builder =>
{
    builder.HasIndex(x => new { x.DocumentId, x.DisciplineId }).IsUnique();

    // the record engine writes this table as a list of links and gives neither value
    builder.Property(x => x.Status).HasMaxLength(20).IsRequired().HasDefaultValue("Pending");
    builder.Property(x => x.CreatedDate).HasDefaultValueSql("GETDATE()");
    builder.Length(2000, x => x.Comment);

    builder.Restrict(x => x.Discipline);
});
