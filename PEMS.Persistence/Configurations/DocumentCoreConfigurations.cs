using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

public sealed class DocumentConfiguration() : Mapping<Document>(builder =>
{
    builder.Restrict(x => x.Project, x => x.Discipline);

    builder.RestrictBy(x => x.FrozenByEmployee, x => x.FrozenById);
    builder.RestrictBy(x => x.UnfrozenByEmployee, x => x.UnfrozenById);

    builder.HasIndex(x => new { x.IsActive, x.DisciplineId, x.CreatedDate });
    builder.HasIndex(x => new { x.IsActive, x.ProjectId, x.CreatedDate });
    builder.HasIndex(x => new { x.IsActive, x.Status });

    // No document number twice, whether it came from NumberingService or was typed by hand (CanManualNumber). Only over filled values: old records may have an
    // empty number, and a plain unique index of SQL Server refuses a second empty one.
    builder.HasIndex(x => x.DocumentNo)
        .IsUnique()
        .HasFilter("[DocumentNo] IS NOT NULL AND [DocumentNo] <> ''");
});
