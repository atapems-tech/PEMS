using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

public sealed class QualificationConfiguration() : Mapping<Qualification>(builder =>
{
    builder.Length(150, x => x.Name);
    builder.HasIndex(x => x.Name).IsUnique();

    builder.Restrict(x => x.Discipline);
});

public sealed class CertificationConfiguration() : Mapping<Certification>(builder =>
{
    builder.Length(150, x => x.Name);
    builder.HasIndex(x => x.Name).IsUnique();

    builder.Restrict(x => x.Discipline);
});
