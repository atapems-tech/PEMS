using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

public sealed class SkillConfiguration() : Mapping<Skill>(builder =>
{
    builder.Length(150, x => x.Name);
    builder.HasIndex(x => x.Name).IsUnique();

    builder.Restrict(x => x.Discipline);
});
