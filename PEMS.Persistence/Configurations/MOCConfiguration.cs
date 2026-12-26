using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

public sealed class MOCConfiguration() : Mapping<MOC>(builder =>
{
    builder.Length(100, x => x.MOCNumber);
    builder.Length(20, x => x.ChangeType, x => x.RiskLevel);
    builder.Length(30, x => x.Status);

    builder.HasIndex(x => new { x.ProjectId, x.MOCNumber }).IsUnique();

    builder.Restrict(x => x.Discipline, x => x.RelatedDocument, x => x.RelatedEquipment);
});
