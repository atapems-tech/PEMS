using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace PEMS.Persistence.Configurations;

/// <summary>What the entity configurations repeat, in one line.</summary>
internal static class EntityShortcuts
{
    /// <summary>
    /// Each reference refuses the delete of the row it points at. Its foreign key is the name of the reference and "Id"; the other side has no collection
    /// for it. A reference with another key, a collection or another delete rule is written out.
    /// </summary>
    public static EntityTypeBuilder<T> Restrict<T>(this EntityTypeBuilder<T> entity, params Expression<Func<T, object?>>[] references) where T : class
    {
        foreach (var name in references.Select(r => r.GetMemberAccess().Name))
            entity.HasOne(name).WithMany().HasForeignKey(name + "Id").OnDelete(DeleteBehavior.Restrict);
        return entity;
    }

    /// <summary>As <see cref="Restrict"/>, for a reference whose foreign key has another name.</summary>
    public static EntityTypeBuilder<T> RestrictBy<T, TOwner>(this EntityTypeBuilder<T> entity, Expression<Func<T, TOwner?>> reference,
        Expression<Func<T, object?>> key) where T : class where TOwner : class
    {
        entity.HasOne(reference).WithMany().HasForeignKey(key).OnDelete(DeleteBehavior.Restrict);
        return entity;
    }

    /// <summary>The reference to the row whose collection holds this one, as <see cref="Restrict"/>: that row is not deleted while this one is there.</summary>
    public static EntityTypeBuilder<T> RowOf<T, TOwner>(this EntityTypeBuilder<T> entity, Expression<Func<T, TOwner?>> owner,
        Expression<Func<TOwner, IEnumerable<T>?>> rows) where T : class where TOwner : class
        => entity.Refer(owner, rows, DeleteBehavior.Restrict);

    /// <summary>The reference to the row this one is a part of: the delete of that row deletes this one.</summary>
    public static EntityTypeBuilder<T> PartOf<T, TOwner>(this EntityTypeBuilder<T> entity, Expression<Func<T, TOwner?>> owner,
        Expression<Func<TOwner, IEnumerable<T>?>>? parts = null) where T : class where TOwner : class
        => entity.Refer(owner, parts, DeleteBehavior.Cascade);

    private static EntityTypeBuilder<T> Refer<T, TOwner>(this EntityTypeBuilder<T> entity, Expression<Func<T, TOwner?>> owner,
        Expression<Func<TOwner, IEnumerable<T>?>>? rows, DeleteBehavior delete) where T : class where TOwner : class
    {
        entity.HasOne(owner).WithMany(rows).HasForeignKey(owner.GetMemberAccess().Name + "Id").OnDelete(delete);
        return entity;
    }

    /// <summary>The longest text of the columns.</summary>
    public static EntityTypeBuilder<T> Length<T>(this EntityTypeBuilder<T> entity, int most, params Expression<Func<T, object?>>[] properties) where T : class
    {
        foreach (var property in properties) entity.Property(property.GetMemberAccess().Name).HasMaxLength(most);
        return entity;
    }

    /// <summary>The database type of the columns.</summary>
    public static EntityTypeBuilder<T> Stored<T>(this EntityTypeBuilder<T> entity, string type, params Expression<Func<T, object?>>[] properties) where T
        : class
    {
        foreach (var property in properties) entity.Property(property.GetMemberAccess().Name).HasColumnType(type);
        return entity;
    }

    /// <summary>The precision and scale of decimal columns.</summary>
    public static EntityTypeBuilder<T> Precision<T>(this EntityTypeBuilder<T> entity, int precision, int scale,
        params Expression<Func<T, object?>>[] properties) where T : class
    {
        foreach (var property in properties) entity.Property(property.GetMemberAccess().Name).HasPrecision(precision, scale);
        return entity;
    }
}
