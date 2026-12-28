using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using PEMS.Application.Definitions;
using PEMS.Persistence.Definitions;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// The side tables of the fields stored outside the row of an adopted model: a child row with the value, or a list of links.
public static partial class ModelAdoptions
{
    /// <summary>The mapped entities a side table is found in, by their name (not required in the catalog: nothing of them is read but the named
    /// columns).</summary>
    private sealed record SideTables(IModel Model, string Where, List<string> Problems)
    {
        public (IEntityType Type, Func<string, string?> Column)? Find(string entityName, string slug)
        {
            if (NamedTable.ClassOf(Model, entityName) is not { } side)
            {
                Problems.Add($"{Where}: '{entityName}' (the field '{slug}') is not a mapped entity with a table.");
                return null;
            }
            var store = StoreObjectIdentifier.Table(side.GetTableName()!, side.GetSchema());
            return (side, name =>
            {
                if (side.FindProperty(name)?.GetColumnName(store) is { } found) return Bracket(found);
                Problems.Add($"{Where}: '{name}' is not a mapped column of {entityName} (the field '{slug}').");
                return null;
            });
        }
    }

    private static void ResolveSides(ModelAdoption adopt, IModel model, string where, Dictionary<string, string> columns, List<string> problems,
        out Dictionary<string, AdoptedChild> children, out Dictionary<string, AdoptedLinks> linkLists)
    {
        children = new Dictionary<string, AdoptedChild>(StringComparer.Ordinal);
        linkLists = new Dictionary<string, AdoptedLinks>(StringComparer.Ordinal);
        if (!columns.TryGetValue("id", out var ownKey)) return;
        var side = new SideTables(model, where, problems);
        foreach (var (slug, map) in adopt.Children.Select(c => (c.Key, Placed(c.Value))))
        {
            if ((map.Table is { } table ? PlainChild(side, slug, map, table) : MappedChild(side, slug, map)) is not { } child) continue;
            children[slug] = child;
            columns[slug] = ChildReadSql(child, ownKey);
        }
        foreach (var (slug, map) in adopt.Links.Select(l => (l.Key, l.Value.Table is null && Named(l.Value.Links) is { } table
            ? l.Value with { Table = table.Table } : l.Value)))
        {
            if ((map.Table is { } table ? PlainLinks(side, slug, map, table) : MappedLinks(side, slug, map)) is not { } links) continue;
            linkLists[slug] = links;
            columns[slug] = LinksReadSql(links, ownKey);
        }
    }

    private static NamedTable? Named(string entity) => NamedTable.WithoutClass.GetValueOrDefault(entity);

    /// <summary>The side row with its table, when only the word of one without a class is given.</summary>
    private static AdoptedChild Placed(AdoptedChild map)
        => map.Table is not null || Named(map.Child) is not { } table ? map : map with
        {
            Table = table.Table, RowKeyColumn = map.RowKeyColumn ?? table.Key,
            New = table.Defaults.Where(d => !map.New.ContainsKey(d.Key)).Concat(map.New).ToDictionary(StringComparer.Ordinal),
        };

    private static AdoptedChild? PlainChild(SideTables side, string slug, AdoptedChild map, string plainTable)
    {
        var names = map.Where.Keys.Append(map.Key).Append(map.Column).Concat(map.New.Keys).Append(map.RowKeyColumn ?? map.Key).Append(plainTable);
        if (names.Any(n => !AdoptedStore.IsIdentifier(n)))
            { side.Problems.Add($"{side.Where}: the side table of '{slug}' names something that is not a plain identifier."); return null; }
        return new AdoptedChild($"[dbo].{Bracket(plainTable)}", Bracket(map.Key),
            map.Where.ToDictionary(w => Bracket(w.Key), w => w.Value, StringComparer.Ordinal), Bracket(map.Column))
        {
            Entity = map.Child, RowKey = Bracket(map.RowKeyColumn ?? map.Key), Table = plainTable,
            Defaults = () => map.New.Select(n => (Bracket(n.Key), n.Value == "{now}" ? (object?)Clock.Now : n.Value)).ToList(),
        };
    }

    private static AdoptedChild? MappedChild(SideTables side, string slug, AdoptedChild map)
    {
        if (side.Find(map.Child, slug) is not { } found) return null;
        var fixedValues = map.Where.Select(w => (Column: found.Column(w.Key), w.Value)).ToList();
        if (found.Column(map.Key) is not { } keyColumn || found.Column(map.Column) is not { } valueColumn || fixedValues.Any(w => w.Column is null))
            return null;
        return new AdoptedChild(TableName(found.Type), keyColumn, fixedValues.ToDictionary(w => w.Column!, w => w.Value, StringComparer.Ordinal), valueColumn)
        {
            Entity = found.Type.ClrType.Name,
            RowKey = found.Type.FindPrimaryKey()?.Properties is [var rowKey]
                && rowKey.GetColumnName(StoreObjectIdentifier.Table(found.Type.GetTableName()!, found.Type.GetSchema())) is { } rk ? Bracket(rk) : null,
            Defaults = NewRowDefaults(found.Type),
        };
    }

    private static AdoptedLinks? PlainLinks(SideTables side, string slug, AdoptedLinks map, string joinTable)
    {
        if (new[] { joinTable, map.Key, map.Value }.Concat(map.Set.Keys).Concat(map.Where.Keys).Append(map.Order ?? map.Key).Append(map.Text ?? map.Key)
            .Any(n => !AdoptedStore.IsIdentifier(n))) { side.Problems.Add($"{side.Where}: the join table of '{slug}' names something that is not a plain "
            + "identifier."); return null; }
        return new AdoptedLinks($"[dbo].{Bracket(joinTable)}", Bracket(map.Key), Bracket(map.Value), map.ExceptSelf,
            map.Set.ToDictionary(w => Bracket(w.Key), w => w.Value, StringComparer.Ordinal)) { Table = joinTable,
            Where = map.Where.ToDictionary(w => Bracket(w.Key), w => w.Value, StringComparer.Ordinal), Target = map.Target, TargetLabel = map.TargetLabel,
            Max = map.Max, Order = map.Order is null ? null : Bracket(map.Order), Text = map.Text is null ? null
            : Bracket(map.Text), Separator = map.Separator, Always = map.Always };
    }

    private static AdoptedLinks? MappedLinks(SideTables side, string slug, AdoptedLinks map)
    {
        if (side.Find(map.Links, slug) is not { } found) return null;
        var fixedValues = map.Set.Select(w => (Column: found.Column(w.Key), w.Value)).ToList();
        if (found.Column(map.Key) is not { } keyColumn || found.Column(map.Value) is not { } valueColumn || fixedValues.Any(w => w.Column is null)) return null;
        var onlyValues = map.Where.Select(w => (Column: found.Column(w.Key), w.Value)).ToList();
        if (onlyValues.Any(w => w.Column is null)) return null;
        var orderColumn = map.Order is null ? null : found.Column(map.Order);
        if (map.Order is not null && orderColumn is null) return null;
        var textColumn = map.Text is null ? null : found.Column(map.Text);
        if (map.Text is not null && textColumn is null) return null;
        return new AdoptedLinks(TableName(found.Type), keyColumn, valueColumn, map.ExceptSelf,
            fixedValues.ToDictionary(w => w.Column!, w => w.Value, StringComparer.Ordinal)) { Where = onlyValues.ToDictionary(w => w.Column!, w => w.Value,
            StringComparer.Ordinal), Target = map.Target, TargetLabel = map.TargetLabel, Max = map.Max, Order = orderColumn, Text = textColumn,
            Separator = map.Separator, Always = map.Always };
    }
}
