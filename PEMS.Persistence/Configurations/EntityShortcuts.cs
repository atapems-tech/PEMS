using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace PEMS.Persistence.Configurations;

/// <summary>What the entity configurations repeat, in one line.</summary>
internal static class EntityShortcuts
{
    /// <summary>
    /// Each reference refuses the delete of the row it points at. Its foreign key is the name of the reference and "Id"; the other side has no collection for it. A reference with another key, a
    /// collection or another delete rule is written out.
    /// </summary>
    public static EntityTypeBuilder<T> Restrict<T>(this EntityTypeBuilder<T> entity, params Expression<Func<T, object?>>[] references) where T : class
    {
        foreach (var name in references.Select(r => r.GetMemberAccess().Name))
            entity.HasOne(name).WithMany().HasForeignKey(name + "Id").OnDelete(DeleteBehavior.Restrict);
        return entity;
    }

    /// <summary>The precision and scale of decimal columns.</summary>
    public static EntityTypeBuilder<T> Precision<T>(this EntityTypeBuilder<T> entity, int precision, int scale, params Expression<Func<T, object?>>[] properties) where T : class
    {
        foreach (var property in properties) entity.Property(property.GetMemberAccess().Name).HasPrecision(precision, scale);
        return entity;
    }
}
