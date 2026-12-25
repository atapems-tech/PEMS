using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;

namespace PEMS.Application.ActorResolution;

// SCRUM-1415: a model says that its rows name responsible persons (storage.persons), and the actor resolver reads every such model in the same way.
//   "persons": { "kind": "RegionPosition", "key": "responsibility", "group": "region", "facts": ["RegionId"], "employee": "employee", "position": "position",
//                "priority": "priority", "from": "valid-from", "to": "valid-to", "where": { "is-active": true }, "words": { ... } }
//     kind: the kind of the responsibilities that take their persons here; a row belongs to the responsibility its key field names.
//     group, facts: only the rows of the record's group count; the first fact whose group has a row decides.
//   "persons": { "scope": "Crew", "group": "crew", "employee": "employee" }
//     scope: a responsibility with this scope keeps only the persons of the chosen groups; without group the chosen rows count themselves, with the rows below them when the model is a tree.

/// <summary>The persons input of a model: what its rows are a source of, the fields that carry it, and the words the resolution shows for it.</summary>
public sealed record PersonSource(string Model, string? Kind, string? Scope, IReadOnlyDictionary<string, string> Fields)
{
    public const string Property = "persons";

    /// <summary>The inputs that name a field of the model.</summary>
    public static readonly IReadOnlyList<string> FieldInputs = ["key", "employee", "position", "discipline", "group", "priority", "from", "to"];

    public JsonObject? Where { get; init; }
    public IReadOnlyList<string> Facts { get; init; } = [];
    public IReadOnlyDictionary<string, string> Words { get; init; } = new Dictionary<string, string>();

    /// <summary>The model of the groups; null when the group is no lookup to a model.</summary>
    public string? GroupModel { get; init; }

    /// <summary>The parent field of a model that is a tree.</summary>
    public string? Tree { get; init; }

    public bool Grouped => Fields.ContainsKey("group");

    public string Word(string name) => Words.GetValueOrDefault(name) ?? "";

    /// <summary>The source of the model <paramref name="model"/>; null when it says none.</summary>
    public static PersonSource? Parse(string model, JsonObject root)
    {
        if (root[Property] is not JsonObject persons) return null;
        var named = FieldInputs.Select(n => (Input: n, Field: ModelFieldLines.Str(persons[n]))).Where(n => n.Field is not null).ToDictionary(n => n.Input, n => n.Field!, StringComparer.Ordinal);
        var fields = (root["fields"] as JsonArray ?? []).OfType<JsonObject>().ToList();
        return new PersonSource(model, ModelFieldLines.Str(persons["kind"]), ModelFieldLines.Str(persons["scope"]), named)
        {
            Where = persons["where"]?.DeepClone() as JsonObject,
            Facts = (persons["facts"] as JsonArray ?? []).Select(ModelFieldLines.Str).OfType<string>().ToList(),
            Words = (persons["words"] as JsonObject ?? []).ToDictionary(w => w.Key, w => ModelFieldLines.Str(w.Value) ?? "", StringComparer.Ordinal),
            GroupModel = named.GetValueOrDefault("group") is { } group ? ModelFieldLines.Str(fields.FirstOrDefault(f => ModelFieldLines.Str(f["slug"]) == group)?["target"]) : null,
            Tree = ModelFieldLines.Str(fields.FirstOrDefault(f => f["tree"] is JsonValue v && v.TryGetValue<bool>(out var tree) && tree)?["slug"]),
        };
    }
}

/// <summary>One row of a source; a field the source does not name is null.</summary>
public sealed record PersonRow(int Id, int? Employee, int? Position, int? Discipline, int? Group, int Priority, DateTime? From, DateTime? To)
{
    public bool ValidAt(DateTime time) => (From is null || From <= time) && (To is null || To >= time);
}

/// <summary>The sources of persons among the published models, and their rows. The caller is trusted: no right of a user is asked (<see cref="IRecordRows"/>).</summary>
public sealed class PersonSources(IDefinitionStore store, IRecordRows rows)
{
    private const int MaxRows = 5000;

    /// <summary>The model the responsibilities of <paramref name="kind"/> take their persons from; null when no model says so.</summary>
    public Task<PersonSource?> OfKindAsync(string kind, CancellationToken ct) => FindAsync(s => s.Kind == kind, ct);

    private async Task<PersonSource?> FindAsync(Func<PersonSource, bool> fits, CancellationToken ct)
    {
        foreach (var model in (await store.ListPublishedAsync(SlugKinds.Model, "core", ct)).OrderBy(d => d.Key, StringComparer.Ordinal))
            // a cheap look first: a payload without the word names no source
            if (model.PayloadJson.Contains("\"" + PersonSource.Property + "\"", StringComparison.Ordinal) && JsonNode.Parse(model.PayloadJson) is JsonObject root
                && PersonSource.Parse(model.Key, root) is { } source && fits(source)) return source;
        return null;
    }

    /// <summary>The rows of the responsibility <paramref name="key"/>, by their id.</summary>
    public async Task<IReadOnlyList<PersonRow>> OfResponsibilityAsync(PersonSource source, string key, CancellationToken ct)
    {
        var where = source.Where?.DeepClone() as JsonObject ?? [];
        where[source.Fields["key"]] = key;
        return Read(source, await rows.RowsAsync(source.Model, source.Fields.Values.ToList(), where, null, MaxRows, null, ct));
    }

    /// <summary>How many active groups the source could have a person for.</summary>
    public async Task<int> GroupCountAsync(PersonSource source, CancellationToken ct)
        => source.GroupModel is { } model ? await rows.CountAsync(model, new JsonObject { ["is-active"] = true }, ct) : 0;

    /// <summary>The rows of the chosen groups of a scope; null when no model says who belongs to that scope.</summary>
    public async Task<IReadOnlyList<PersonRow>?> InScopeAsync(string scope, IReadOnlyCollection<int> chosen, CancellationToken ct)
    {
        if (await FindAsync(s => s.Scope == scope, ct) is not { } source) return null;
        var ids = source.Grouped ? chosen : await WithBelowAsync(source, chosen, ct);
        return Read(source, await rows.RowsByAsync(source.Model, source.Fields.Values.ToList(), source.Fields.GetValueOrDefault("group") ?? "id", ids, source.Where, ct));
    }

    private async Task<IReadOnlyCollection<int>> WithBelowAsync(PersonSource source, IReadOnlyCollection<int> chosen, CancellationToken ct)
    {
        var all = chosen.ToHashSet();
        var level = all.ToList();
        while (source.Tree is { } parent && level.Count > 0)
            level = (await rows.RowsByAsync(source.Model, [], parent, level, null, ct)).Select(r => Whole(r["id"])!.Value).Where(all.Add).ToList();
        return all;
    }

    private static IReadOnlyList<PersonRow> Read(PersonSource source, IEnumerable<Dictionary<string, object?>> found)
        => found.Select(row =>
        {
            object? Of(string input) => source.Fields.TryGetValue(input, out var field) ? row.GetValueOrDefault(field) : null;
            return new PersonRow(Whole(row["id"])!.Value, Whole(Of("employee")), Whole(Of("position")), Whole(Of("discipline")), Whole(Of("group")),
                Whole(Of("priority")) ?? int.MaxValue, Of("from") as DateTime?, Of("to") as DateTime?);
        }).OrderBy(r => r.Id).ToList();

    private static int? Whole(object? value) => value is null ? null : Convert.ToInt32(value, CultureInfo.InvariantCulture);
}
