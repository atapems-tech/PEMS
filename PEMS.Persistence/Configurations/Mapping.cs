using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace PEMS.Persistence.Configurations;

/// <summary>
/// SCRUM-1445: how one entity is stored. Only what EF does not find by itself stands in a mapping: the table is the name of the set, the key is Id or the name of the class and "Id", a text without
/// <c>?</c> is required, and the key of a reference has an index.
/// </summary>
public abstract class Mapping<T>(Action<EntityTypeBuilder<T>> map) : IEntityTypeConfiguration<T> where T : class
{
    public void Configure(EntityTypeBuilder<T> builder) => map(builder);
}
