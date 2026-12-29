using System.Text.Json.Nodes;

namespace PEMS.Web.Definitions;

// Which rows of a model a reader may find. The one rule of every search: the global search and the entries of the semantic search (KnowledgeBaseService) both
// ask it, so a new reader of either has it too.

/// <summary>Who asks: the roles and the name of the signed-in user.</summary>
public sealed record RecordFinder(IReadOnlyCollection<string> Roles, string? UserName);

/// <summary>A record the row belongs to: the field with its id, the model it is of and the rows it holds for.</summary>
public sealed record RecordIndexParent(string Field, string Model, JsonObject? Where);

public static class RecordFindable
{
    private const int MaxDepth = 3;
    private const string None = "1 = 0";

    /// <summary>Keeps the rows of <paramref name="type"/> the reader may find: with their parents when the model names some; an <paramref name="open"/> picker
    /// leaves out the row access.</summary>
    public static async Task NarrowAsync(IServiceProvider services, RecordFilter filter, RecordModel type, RecordFinder finder, bool open, CancellationToken ct)
    {
        if (open || Parents(type).Count == 0) await OwnAsync(services, filter, type, finder, open, ct);
        else filter.Add(await ConditionAsync(services, filter, type, finder, ct, 0));
    }

    /// <summary>The query of the ids the reader may find, its values added to <paramref name="parameters"/>.</summary>
    public static async Task<string> IdsAsync(IServiceProvider services, RecordModel type, RecordFinder finder, List<object?> parameters, CancellationToken ct)
        => Ids(type, await ConditionAsync(services, new RecordFilter(type, parameters), type, finder, ct, 0));

    private static string Ids(RecordModel type, string condition)
        => $"SELECT {RecordSql.Column(type, "id")} FROM {RecordSql.Quoted(type.Key)} WHERE {condition}";

    private static IReadOnlyList<RecordIndexParent> Parents(RecordModel type) => type.Index?.Parents ?? [];

    private static async Task OwnAsync(IServiceProvider services, RecordFilter filter, RecordModel type, RecordFinder finder, bool open, CancellationToken ct)
    {
        if (!open) RecordRowAccess.Apply(filter, await RecordRowAccess.BindAsync(services, type, finder.Roles, ct), finder.Roles, finder.UserName);
        filter.Add(RecordSql.Column(type, "is-active") + " = 1");
        await filter.WhereAsync(services, type.Search?.Where, null, finder.UserName, ct);
    }

    private static async Task<string> ConditionAsync(IServiceProvider services, RecordFilter over, RecordModel type, RecordFinder finder, CancellationToken ct,
        int depth)
    {
        var own = over.Branch();
        if (HasRule(type) && await RecordAccess.CanReadAsync(services, type, finder.Roles, ct)) await OwnAsync(services, own, type, finder, open: false, ct);
        else own.Add(None);
        return Parents(type) is { Count: > 0 } parents ? await FollowAsync(services, over, type, parents, own.Condition, finder, ct, depth) : own.Condition;
    }

    private static bool HasRule(RecordModel type) => type.ReadPermission is not null || type.ReadRoles is not null || type.RowAccess is not null;

    private static async Task<string> FollowAsync(IServiceProvider services, RecordFilter over, RecordModel type, IReadOnlyList<RecordIndexParent> parents,
        string own, RecordFinder finder, CancellationToken ct, int depth)
    {
        var registry = services.GetRequiredService<RecordModelRegistry>();
        List<string> hidden = [], held = [];
        foreach (var parent in parents)
        {
            var column = RecordSql.Column(type, parent.Field);
            var has = over.Branch();
            has.Add(column + " IS NOT NULL");
            has.Fixed(parent.Where, finder.UserName);
            held.Add($"({has.Condition})");
            var found = depth < MaxDepth && await registry.GetAsync(parent.Model, ct) is { } model
                ? Ids(model, await ConditionAsync(services, over.Branch(model), model, finder, ct, depth + 1)) : null;
            hidden.Add(found is null ? $"WHEN {held[^1]} THEN 0" : $"WHEN {held[^1]} AND {column} NOT IN ({found}) THEN 0");
        }
        return $"{RecordSql.Column(type, "is-active")} = 1 AND CASE {string.Join(" ", hidden)} "
            + $"WHEN {string.Join(" OR ", held)} THEN 1 WHEN {own} THEN 1 ELSE 0 "
            + "END = 1";
    }
}
