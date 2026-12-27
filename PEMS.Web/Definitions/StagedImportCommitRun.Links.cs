using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore.Storage;
using PEMS.Application.Imports;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>The rows a committed row brings with it: its groups, its children and its links.</summary>
internal sealed partial class StagedImportCommitRun
{
    /// <summary>
    /// the rows the lookups of a row create when they find none; the new keys go into the row's values. A lookup whose new row names another new lookup
    /// ({vendor} of a purchase order) comes after it: the order does not depend on how the definition store keeps the keys.
    /// </summary>
    private async Task<TranslatableText?> EnsureAsync(RecordType type, JsonObject? specs, IReadOnlyDictionary<string, string>? creates,
        Dictionary<string, object?> values, Func<string, object?>? outer)
    {
        if (creates is not { Count: > 0 } || specs is null) return null;
        foreach (var name in StagedImportEntities.Order(specs, creates.Keys))
        {
            if (specs[name] is not JsonObject spec || !creates.TryGetValue(name, out var text) || type.Field(name) is not { } field) continue;
            var (id, refusal) = await _entities.EnsureAsync(field, spec, text, n => values.TryGetValue(n, out var v) ? v : outer?.Invoke(n), ct);
            if (refusal is not null) return refusal;
            if (id is not null) values[field.Name] = id;
        }
        return null;
    }

    // ---- the child rows and the links of a row

    /// <summary>The child rows of a staged row, written after it: replaced (an update deletes the old ones first), their own lookups created, their links
    /// made.</summary>
    private async Task<TranslatableText?> WriteGroupsAsync(JsonObject payload, int parentId, IReadOnlyDictionary<string, object?> parent, bool update)
    {
        foreach (var (name, node) in _groups ?? [])
        {
            if (node is not JsonObject group) continue;
            var blocks = Objects((payload[StagedImportGroups.Marker] as JsonObject)?[name]).ToList();
            var refused = group["recordType"] is null ? await WritePlainAsync(group, blocks, parentId, parent)
                : _groupTypes.TryGetValue(name, out var type) && Str(group["link"]) is { } link
                    ? await WriteChildrenAsync(group, blocks, type, link, parentId, parent, update) : null;
            if (refused is not null) return refused;
        }
        return null;
    }

    private async Task<TranslatableText?> WriteChildrenAsync(JsonObject group, List<JsonObject> blocks, RecordType type, string link, int parentId,
        IReadOnlyDictionary<string, object?> parent, bool update)
    {
        if (update && On(group["replace"]))
            await RecordDb.ExecuteAsync(_db, $"DELETE FROM {RecordSql.Quoted(type.Key)} WHERE {RecordSql.Column(type, link)} = @p0;", [parentId], ct);
        var flow = await ModelFlows.ForAsync(services, type, ct);
        object? Outer(string n) => n == "parent.id" ? parentId : parent.GetValueOrDefault(n);
        // the saved child of the line's record is updated, or refuses another one; the unique rules are asked for every written child
        var rules = group["uniqueRows"] is JsonArray unique ? new JsonObject { ["unique"] = unique.DeepClone() } : null;
        var saved = update && group["existing"] is JsonObject existing
            ? await StagedImportRelations.SavedChildrenAsync(services, _db, type, link, parentId, existing, _user, ct) : [];
        foreach (var block in blocks)
        {
            var values = Converted(block, type);
            values[link] = parentId;
            var creates = (block["$creates"] as JsonObject)?.ToDictionary(x => x.Key, x => Str(x.Value) ?? "", StringComparer.Ordinal);
            if (await EnsureAsync(type, group["lookups"] as JsonObject, creates, values, Outer) is { } notEnsured) return notEnsured;
            if (saved.Count > 0)
            {
                if (await UpdateChildAsync((JsonObject)group["existing"]!, saved, type, values, rules) is { } notUpdated) return notUpdated;
                continue;
            }
            foreach (var (name, given) in group["onCreate"] as JsonObject ?? [])
                if (values.GetValueOrDefault(name) is null or "" && type.Field(name) is { } field
                    && RecordValues.Convert(field, EntityJson.Show(RecordValues.Shown(StagedImportTemplates.Expand(AsText(given) ?? "", Outer))),
                        _user) is var value and not EntityJson.NotConvertible)
                    values[field.Name] = value;
            if (await RecordWrites.CreateRowAsync(services, _db, type, values, _user, invocation.Roles, null, flow, rules, rollups: false, ct) is { } refused)
                return StagedImportRuns.Reason(refused);
            foreach (var made in Objects(group["links"]))
                if ((await _entities.LinkAsync(made, n => values.TryGetValue(n, out var v) ? v : Outer(n), ct)).Refusal is { } notLinked) return notLinked;
        }
        return null;
    }

    private async Task<TranslatableText?> UpdateChildAsync(JsonObject existing, List<Dictionary<string, object?>> saved, RecordType type,
        Dictionary<string, object?> values, JsonObject? rules)
    {
        if (saved.Count > 1 || StagedImportRelations.ChildChanges(existing, saved[0], values) is not { } changes)
            return StagedImportRelations.Refused(new JsonArray(new JsonObject { ["when"] = "true", ["message"] = existing["message"]?.DeepClone() }),
                ("values", values)) ?? Msg("The record already has another row.", "این رکورد ردیف دیگری دارد.");
        return changes.Count > 0 && await RecordWrites.UpdateAsync(services, _db, type, Number(saved[0][RecordSql.SystemName(type, "id")]), saved[0], changes,
            _user, ct, rules) is { } refused ? StagedImportRuns.Reason(refused) : null;
    }

    /// <summary>What the links of one block or row have made so far: the key of each name, whether it made a new row, and the row each link made for the block
    /// before.</summary>
    private sealed record Made(Dictionary<string, int> Keys, Dictionary<string, bool> New, Dictionary<int, int> Before)
    {
        public static Made Start(Dictionary<int, int>? before = null) => new(new(StringComparer.Ordinal), new(StringComparer.Ordinal), before ?? []);
    }

    /// <summary>
    /// the link <paramref name="at"/> (<c>{ entity, name, only, ifMade, when, unique, values, chain }</c>) of a row or a block: made only when it applies, its
    /// key kept under <c>name</c> for the links after it; <c>chain</c> names the property of the row made before it (by the same link) that takes the new key.
    /// </summary>
    private async Task<TranslatableText?> LinkAsync(JsonObject link, int at, Func<string, object?> token, bool isLast, Made made)
    {
        if (!StagedImportCommitAction.LinkApplies(link, isLast, made.New)) return null;
        var result = await _entities.LinkAsync(link, n => made.Keys.TryGetValue(n, out var key) ? key : token(n), ct);
        if (result.Refusal is not null) return result.Refusal;
        if (result.Id is not { } id) return null;
        if (Str(link["name"]) is { } name)
        {
            made.Keys[name] = id;
            made.New[name] = result.Made;
        }
        if (result.Made && Str(link["chain"]) is { } chain && made.Before.TryGetValue(at, out var earlier)
            && await _entities.SetAsync(Str(link["entity"])!, earlier, chain, id, ct) is { } notChained) return notChained;
        made.Before[at] = id;
        return null;
    }

    /// <summary>A group without a record type: for each block, its links in order (a revision, the transmittal, the workflow rows), the blocks of one row in
    /// the order of the file.</summary>
    private async Task<TranslatableText?> WritePlainAsync(JsonObject group, List<JsonObject> blocks, int parentId, IReadOnlyDictionary<string, object?> parent)
    {
        var before = new Dictionary<int, int>();
        var links = Objects(group["links"]).ToList();
        // a name of the block (a field or a derived value) that the block has no value for is empty: it never falls through to the field of the row of the same
        // name
        var own = Objects(group["fields"]).Concat(Objects(group["derive"])).Select(x => Str(x["field"])).ToHashSet(StringComparer.Ordinal);
        JsonObject? previous = null;
        foreach (var block in blocks)
        {
            var prior = previous;
            object? Token(string n)
            {
                if (n == "parent.id") return parentId;
                if (n.StartsWith("previous.", StringComparison.Ordinal)) return Str(prior?[n["previous.".Length..]]);
                return Text(block, n) ?? (own.Contains(n) ? null : parent.GetValueOrDefault(n));
            }
            var made = Made.Start(before);
            for (var i = 0; i < links.Count; i++)
                if (await LinkAsync(links[i], i, Token, On(block["$last"]), made) is { } refused) return refused;
            previous = block;
        }
        return null;
    }

    /// <summary>The links of the profile that come before the row: the requisition a document refers to, made when there is none; the key goes into the field
    /// named by <c>into</c>.</summary>
    private async Task<TranslatableText?> RowLinksAsync(JsonObject payload, IReadOnlyDictionary<string, object?> row, Dictionary<string, object?> into)
    {
        var made = Made.Start();
        for (var i = 0; i < _links.Count; i++)
        {
            if (await LinkAsync(_links[i], i, n => Filled(row, payload, n), true, made) is { } refused) return refused;
            if (Str(_links[i]["into"]) is { } field && Str(_links[i]["name"]) is { } name && made.Keys.TryGetValue(name, out var key)) into[field] = key;
        }
        return null;
    }
}
