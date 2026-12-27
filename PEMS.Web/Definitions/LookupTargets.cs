using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

/// <summary>The row a lookup field points to: its table, the SQL of one of its fields, and the model as the reader of a label sees it.</summary>
public static class LookupTargets
{
    /// <summary>The column of a field of a model, known by its address alone; null when an adopted table has no such field.</summary>
    public static string? Column(string? model, string? field)
        => !RecordSql.IsModel(model) || !Slug.IsValid(field) ? null : ModelAdoptions.TableOf(model) is { } adopted ? adopted.Columns.GetValueOrDefault(field!)
            : ModelSql.Name(field!);

    public static string? IdColumn(string model) => ModelAdoptions.TableOf(model) is { } adopted ? adopted.Columns.GetValueOrDefault("id") : "[id]";

    /// <summary>The value of <paramref name="field"/> of the row of <paramref name="model"/> with the id <paramref name="id"/>; null when the model has no such
    /// field.</summary>
    public static string? Sql(string? model, string? field, string id)
        => Column(model, field) is { } column && IdColumn(model!) is { } key
            ? $"(SELECT TOP (1) p_s.[v] FROM (SELECT {key} AS [k], {column} AS [v] FROM {RecordSql.Quoted(model!)}) p_s WHERE p_s.[k] = {id})" : null;

    /// <summary>The value of <paramref name="field"/> of the row the lookup field of <paramref name="type"/> points to.</summary>
    public static string? Sql(RecordType type, string lookup, string field)
    {
        if (type.Field(lookup) is not { Type: "lookup", Target: { } target }) return null;
        var own = RecordSql.Column(type, lookup);
        return Sql(target, field, own.StartsWith('[') ? RecordSql.Quoted(type.Key) + "." + own : own);
    }

    /// <summary>
    /// The target of a lookup as the reader of <paramref name="names"/> sees it: every row when the lookup is read under the source (<c>labelAccess:
    /// "grid"</c>) or the field gives its label with the model's own right (<c>labelWith: "model"</c>); else by the lookup's permission, a grant or the read
    /// right of the target. Null when the reader may not read it.
    /// </summary>
    public static async Task<RecordType?> SeenAsync(IServiceProvider services, RecordField? field, RecordType target, JsonObject lookup,
        IReadOnlyList<string> names, IReadOnlyCollection<string> roles, CancellationToken ct)
        => RecordLookups.UnderGrid(lookup) && !target.Fixed || ModelLabelWith.Covers(field, target, names)
            ? RecordAccess.EveryRow(await RecordRowAccess.BindAsync(services, target, roles, ct))
            : names.Any(RecordLookups.IsPath) ? null   // a field two steps away is read only where a model names it as its own label
            : await RecordFieldGrants.ReaderAsync(services, target, lookup, names, roles, ct);

    /// <summary>What the start check finds: a label, a condition or a link list that names a field its target has not.</summary>
    public static IEnumerable<string> Problems(RecordType type, IReadOnlyDictionary<string, RecordType> types)
    {
        foreach (var f in type.Fields.Where(f => f.Type == "lookup" && f.Target is not null))
            foreach (var name in Unknown(f.Target!, f.TargetLabel, types)
                .Concat(((f.MustExist?["where"] as JsonObject)?.Select(w => w.Key) ?? []).SelectMany(n => Unknown(f.Target!, n, types))))
                yield return $"model {type.Key}: the field '{f.Name}': '{name}' is not a field of {f.Target}.";
        foreach (var (slug, links) in type.Adopt?.Links ?? new Dictionary<string, AdoptedLinks>())
            if (links.Target is { } target)
                foreach (var name in Unknown(target, links.TargetLabel, types))
                    yield return $"model {type.Key}: the link list '{slug}': '{name}' is not a field of {target}.";
    }

    private static IEnumerable<string> Unknown(string target, string? label, IReadOnlyDictionary<string, RecordType> types)
    {
        if (label is null) return [];
        if (!types.TryGetValue(target, out var row)) return [target];
        return RecordLookups.Names(label)
            .Where(n => !(RecordLookups.IsPath(n) ? n.Split('.') is [var first, var then] && row.Field(first) is { Type: "lookup", Target: { } next }
            && types.TryGetValue(next, out var beyond) && RecordFields.Of(beyond, then) is not null : RecordFields.Of(row, n) is not null));
    }

    /// <summary>The named fields of the rows with these ids, whoever reads them: the caller has the right of what it shows.</summary>
    public static async Task<Dictionary<int, Dictionary<string, object?>>> RowsAsync(IServiceProvider services, string? target, IReadOnlyList<string> names,
        IReadOnlyList<int> ids, CancellationToken ct)
        => await services.GetRequiredService<RecordTypeRegistry>().GetAsync(target, ct) is { } type
            && names.All(n => RecordLookups.IsPath(n) || RecordFields.Of(type, n) is not null)
            ? await RecordLookups.ValuesAsync(services.GetRequiredService<PEMSDbContext>(), RecordAccess.EveryRow(type), names, ids, [], null, "en", ct)
            : throw new PEMS.Application.Grids.GridQueryException($"The lookup to {target} is not set up.");
}
