using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

public sealed class SkillConfiguration() : Mapping<Skill>(builder =>
{
    builder.Length(150, x => x.Name);
    builder.HasIndex(x => x.Name).IsUnique();

    builder.Restrict(x => x.Discipline);
});

public sealed class RequiredSkillConfiguration() : Mapping<RequiredSkill>(builder =>
{
    builder.HasIndex(x => new { x.WorkOrderId, x.SkillId }).IsUnique();

    builder.PartOf(x => x.WorkOrder);

    builder.Restrict(x => x.Skill);
});
