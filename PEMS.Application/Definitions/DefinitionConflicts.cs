using System.Text.Json.Nodes;
using PEMS.Licensing.Formats;
using Unit = PEMS.Application.Definitions.DefinitionMembers.Unit;

namespace PEMS.Application.Definitions;

/// <summary>The places of a definition where a change of the product does not reach a client who changed the same one. What only one side changed is merged by
/// <see cref="DefinitionMembers.Upgrade"/>; a choice of <see cref="ShipDecisions"/> is put into the client's part before it.</summary>
public static class DefinitionConflicts
{
    private const string Rows = "seed";   // the lists of a module: their rows stay with the client

    private sealed record Clash(UpdateConflict Conflict, JsonNode? Product, Action<JsonNode?> Put);

    /// <summary>The upgrade with the choices that were made; what none settles is open in <paramref name="decisions"/>, and the client's part stays there.</summary>
    /// <param name="upgrade">The upgrade of the client's payload.</param>
    public static MemberUpgrade Upgrade(string kind, string key, JsonObject? before, JsonObject mine, JsonObject now, Func<JsonObject, MemberUpgrade> upgrade,
        ShipDecisions decisions)
    {
        var merged = upgrade(mine);
        if (merged.Kept.Count == 0 || JsonNode.Parse(merged.PayloadJson) is not JsonObject result) return merged;
        var decided = (JsonObject)mine.DeepClone();
        var settled = false;
        foreach (var clash in Of(kind, key, before, decided, now, result).ToList())
        {
            if (decisions.For(clash.Conflict) is not { } choice) continue;
            settled = true;
            if (choice.Choice != ConflictChoice.Client) clash.Put(choice.Choice == ConflictChoice.Product ? clash.Product?.DeepClone() : JsonNode.Parse(choice.Content!));
        }
        return settled ? upgrade(decided) with { IsDecided = true } : merged;
    }

    private static IEnumerable<Clash> Of(string kind, string key, JsonObject? before, JsonObject mine, JsonObject now, JsonObject result)
    {
        JsonObject Own(JsonObject payload) => NestedDefinitions.Without(kind, payload);
        var (was, has, ships, got) = (before is null ? null : DefinitionMembers.Units(kind, Own(before)), DefinitionMembers.Units(kind, Own(mine)),
            DefinitionMembers.Units(kind, Own(now)), DefinitionMembers.Units(kind, Own(result)));
        foreach (var unit in DefinitionMembers.Customized(kind, before is null ? null : Own(before), Own(mine), Own(now)))
        {
            JsonNode? Of(IReadOnlyDictionary<Unit, JsonNode>? side) => side?.GetValueOrDefault(unit);
            if (unit.IsHead)
                foreach (var clash in OfHead(kind, key, Of(was) as JsonObject, Of(has) as JsonObject ?? [], Of(ships) as JsonObject ?? [], Of(got) as JsonObject ?? [], mine))
                    yield return clash;
            else if (before is null || !JsonNode.DeepEquals(Of(was), Of(ships)))
                yield return new(Between(Place(kind, key, unit.Section, unit.Key), unit.Section == Rows, Of(was), Of(has), Of(ships)), Of(ships), value => Put(mine, unit, value));
        }
        if (NestedDefinitions.SectionOf(kind) is not { } section) yield break;
        foreach (var (name, entry) in (mine[section] as JsonObject ?? []).Concat(now[section] as JsonObject ?? []).DistinctBy(e => e.Key).ToList())
        {
            var inner = NestedDefinitions.KindIn(kind)!;
            var (b, m, n) = (before?[section]?[name] as JsonObject, mine[section]?[name] as JsonObject, now[section]?[name] as JsonObject);
            if (JsonNode.DeepEquals(m, n) || (before is null ? m is null : JsonNode.DeepEquals(m, b) || JsonNode.DeepEquals(n, b))) continue;
            if (m is null || n is null || m["payload"] is not JsonObject own || n["payload"] is not JsonObject next)
            {
                if (before is not null && m is not null && b is null) continue;   // the client's own
                yield return new(Between(Place(inner, name, "", ""), false, b, m, n), n, value => Put(mine, new Unit(section, name), value));
                continue;
            }
            foreach (var text in new[] { "title", "description" })
                if (IsBoth(b?[text], m[text], n[text])) yield return new(Between(Place(inner, name, "", text), false, b?[text], m[text], n[text]), n[text], value => Set(m, text, value));
            foreach (var clash in Of(inner, name, b?["payload"] as JsonObject, own, next, result[section]?[name]?["payload"] as JsonObject ?? [])) yield return clash;
        }
    }

    /// <summary>The head is merged field by field: a change of the product counts as lost only when it is not in the result.</summary>
    private static IEnumerable<Clash> OfHead(string kind, string key, JsonObject? before, JsonObject mine, JsonObject now, JsonObject result, JsonObject payload)
    {
        foreach (var name in now.Concat(before ?? []).Select(p => p.Key).Distinct().ToList())
        {
            var (b, m, n) = (before?[name], mine[name], now[name]);
            if (JsonNode.DeepEquals(m, n) || before is not null && JsonNode.DeepEquals(n, b) || Has(result[name], b, n)) continue;
            yield return new(Between(Place(kind, key, "", name), name == Rows, b, m, n), n, value =>
            {
                if (!ModelSections.Is(kind, name)) { Set(payload, name, value); return; }
                // only the addresses of a readable section stand in the head
                if (payload[name] is not JsonObject section) payload[name] = section = new JsonObject();
                foreach (var old in ModelSections.Addresses(section)?.Select(a => a.Key).ToList() ?? []) section.Remove(old);
                foreach (var (address, to) in value as JsonObject ?? []) section[address] = to?.DeepClone();
            });
        }
    }

    /// <summary>True when everything the product changed from <paramref name="before"/> to <paramref name="now"/> is in <paramref name="result"/>.</summary>
    private static bool Has(JsonNode? result, JsonNode? before, JsonNode? now)
    {
        if (JsonNode.DeepEquals(result, now) || JsonNode.DeepEquals(before, now)) return true;
        return (result, now) switch
        {
            (JsonObject got, JsonObject next) when before is null or JsonObject
                => next.Concat(before as JsonObject ?? []).Select(p => p.Key).Distinct().All(k => Has(got[k], before?[k], next[k])),
            (JsonArray got, JsonArray next) when before is null or JsonArray
                => (before as JsonArray ?? []).All(e => next.Any(x => JsonNode.DeepEquals(x, e)))
                    && next.Where(x => (before as JsonArray)?.Any(e => JsonNode.DeepEquals(x, e)) != true).All(x => got.Any(e => JsonNode.DeepEquals(x, e))),
            _ => false,
        };
    }

    private static bool IsBoth(JsonNode? before, JsonNode? mine, JsonNode? now)
        => !JsonNode.DeepEquals(mine, now) && !JsonNode.DeepEquals(mine, before) && !JsonNode.DeepEquals(now, before);

    private static UpdateConflict Between(string place, bool rows, JsonNode? before, JsonNode? client, JsonNode? product)
    {
        var mine = client?.ToJsonString();
        return rows ? new(place, UpdateConflict.SealOf(mine), null, null, null, Different(client, product).Take(50).ToList())
            : new(place, UpdateConflict.SealOf(mine), before?.ToJsonString(), mine, product?.ToJsonString());
    }

    /// <summary>The names below which two lists differ, never what stands there.</summary>
    private static IEnumerable<string> Different(JsonNode? one, JsonNode? other, string at = "")
        => JsonNode.DeepEquals(one, other) ? [] : one is JsonObject a && other is JsonObject b
            ? a.Concat(b).Select(p => p.Key).Distinct().SelectMany(k => Different(a[k], b[k], $"{at}/{k}")) : [at];

    private static string Place(string kind, string key, string section, string name)
        => $"{kind}/{key}#{(section.Length > 0 ? "/" + section : "")}{(name.Length > 0 ? "/" + name : "")}";

    private static void Put(JsonObject payload, Unit unit, JsonNode? value)
    {
        if (unit.Key.Length == 0) { Set(payload, unit.Section, value); return; }
        if (payload[unit.Section] is not JsonObject entries)
        {
            if (value is null) return;
            payload[unit.Section] = entries = new JsonObject();
        }
        Set(entries, unit.Key, value);
    }

    private static void Set(JsonObject at, string name, JsonNode? value)
    {
        if (value is null) at.Remove(name); else at[name] = value;
    }
}
