using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

public sealed class TechnicalQueryConfiguration() : Mapping<TechnicalQuery>(builder =>
{
    builder.Length(100, x => x.QueryNumber);
    builder.Length(10, x => x.QueryType);
    builder.Length(30, x => x.Status);
    builder.Length(20, x => x.Priority);

    builder.HasIndex(x => new { x.ProjectId, x.QueryNumber }).IsUnique();

    builder.Restrict(x => x.Discipline, x => x.RelatedDocument, x => x.RelatedEquipment);
});
