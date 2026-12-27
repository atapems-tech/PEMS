using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PEMS.Domain.Common;

namespace PEMS.Persistence.Context;

/// <summary>
/// SCRUM-1398: the columns no definition reads or writes. A property is secret by its mark: <see cref="SecretAttribute"/> on a property of ours,
/// <see cref="IsSecret{T}(PropertyBuilder{T})"/> in the configuration of an entity of the framework, whose class cannot carry the attribute.
/// </summary>
public static class SecretColumns
{
    private const string Mark = "Pems:Secret";
    private static readonly ConditionalWeakTable<IModel, IReadOnlySet<string>> Known = new();

    public static PropertyBuilder<T> IsSecret<T>(this PropertyBuilder<T> property) => property.HasAnnotation(Mark, true);

    public static bool IsSecret(this PropertyInfo property) => Attribute.IsDefined(property, typeof(SecretAttribute));

    public static bool IsSecret(this IReadOnlyProperty property) => property.FindAnnotation(Mark) is not null || property.PropertyInfo?.IsSecret() == true;

    /// <summary>Whether a column named as text is a secret one. SQL Server does not tell upper from lower case in a name, so neither does this.</summary>
    public static bool Contains(IModel model, string schema, string table, string column) => Known.GetValue(model, Read).Contains(Name(schema, table, column));

    private static IReadOnlySet<string> Read(IModel model)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var type in model.GetEntityTypes())
            if (type.GetTableName() is { } table)
                foreach (var property in type.GetProperties().Where(p => p.IsSecret()))
                    if (property.GetColumnName(StoreObjectIdentifier.Table(table, type.GetSchema())) is { } column)
                        names.Add(Name(type.GetSchema() ?? "dbo", table, column));
        return names;
    }

    private static string Name(string schema, string table, string column) => $"{schema}.{table}.{column}";
}
