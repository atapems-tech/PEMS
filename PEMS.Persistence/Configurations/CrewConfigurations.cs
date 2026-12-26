using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

public sealed class CrewConfiguration() : Mapping<Crew>(builder =>
{
    builder.Length(30, x => x.Code);
    builder.Length(150, x => x.Name);

    builder.HasIndex(x => x.Code).IsUnique();

    builder.Restrict(x => x.WorkOrder);
});
