using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace PEMS.Tests.Surface;

/// <summary>One difference between two surfaces: the JSON pointer, the value before (null: it did not exist) and after (null: it no longer exists).</summary>
internal sealed record SurfaceDifference(string Pointer, JsonNode? Old, JsonNode? New);

/// <summary>
/// An accepted change of a group's surface (<c>PEMS.Tests/Surface/Accepted/&lt;group&gt;.json</c>): at <see cref="Pointer"/> the golden holds <see cref="Old"/> (null: nothing) and the group now
/// holds <see cref="New"/> (null: nothing), for <see cref="Reason"/>, decided in <see cref="Jira"/>. <see cref="Kind"/> is <c>improvement</c>, <c>change</c> or <c>removal</c>; only a
/// <c>removal</c> may take away a whole address, a whole role or a whole top-level collection (<see cref="SurfaceDiff.Apply"/>).
/// </summary>
internal sealed record AcceptedChange(string Pointer, JsonNode? Old, JsonNode? New, string Reason, string Jira, string Kind = AcceptedChange.Change)
{
    public const string Improvement = "improvement";
    public const string Change = "change";
    public const string Removal = "removal";
    public static readonly IReadOnlyList<string> Kinds = [Improvement, Change, Removal];
}

/// <summary>
/// SCRUM-1283: compares two surfaces (<see cref="SurfaceExtractor"/>), applies the accepted changes to a golden, and says in a few lines what changed: per address, field, workflow, menu item and role.
/// Objects are compared key by key; a value or an array is compared whole, except an order list (a property whose name ends in <c>Order</c>), which differs only when the entries both sides hold
/// are in another order (an entry added or removed is reported where it is described, not twice).
/// </summary>
internal static class SurfaceDiff
{
    public static readonly JsonSerializerOptions Written = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static string Write(JsonNode node) => node.ToJsonString(Written).ReplaceLineEndings("\n") + "\n";

    public static List<SurfaceDifference> Compare(JsonNode? before, JsonNode? after)
    {
        var result = new List<SurfaceDifference>();
        Compare(before, after, "", null, result);
        return result;
    }

    private static void Compare(JsonNode? before, JsonNode? after, string pointer, string? name, List<SurfaceDifference> into)
    {
        if (before is JsonObject b && after is JsonObject a)
        {
            foreach (var key in b.Select(p => p.Key).Union(a.Select(p => p.Key)).Order(StringComparer.Ordinal))
            {
                var at = pointer + "/" + Escape(key);
                var hasB = b.TryGetPropertyValue(key, out var vb);
                var hasA = a.TryGetPropertyValue(key, out var va);
                if (hasB && hasA) Compare(vb, va, at, key, into);
                else into.Add(new SurfaceDifference(at, hasB ? vb?.DeepClone() : null, hasA ? va?.DeepClone() : null));
            }
            return;
        }
        if (name is not null && name.EndsWith("Order", StringComparison.Ordinal) && before is JsonArray ob && after is JsonArray oa)
        {
            var left = ob.Select(n => n?.ToJsonString()).ToList();
            var right = oa.Select(n => n?.ToJsonString()).ToList();
            var common = left.Intersect(right).ToHashSet();
            if (!left.Where(common.Contains).SequenceEqual(right.Where(common.Contains))) into.Add(new SurfaceDifference(pointer, before.DeepClone(), after.DeepClone()));
            return;
        }
        if (!JsonNode.DeepEquals(before, after)) into.Add(new SurfaceDifference(pointer, before?.DeepClone(), after?.DeepClone()));
    }

    public static string Escape(string segment) => segment.Replace("~", "~0", StringComparison.Ordinal).Replace("/", "~1", StringComparison.Ordinal);

    public static string Unescape(string segment) => segment.Replace("~1", "/", StringComparison.Ordinal).Replace("~0", "~", StringComparison.Ordinal);

    public static IReadOnlyList<string> Segments(string pointer) => pointer.Length == 0 ? [] : pointer[1..].Split('/').Select(Unescape).ToList();

    public static string Pointer(params string[] segments) => string.Concat(segments.Select(s => "/" + Escape(s)));

    /// <summary>
    /// What an accepted change takes away as a whole, or null: an address (<c>/addresses/a</c>), a role (<c>/roles/r</c>) or a top-level collection (<c>/addresses</c>, <c>/roles</c> ...), gone or
    /// emptied. Only an entry of kind <c>removal</c> may do that. SCRUM-1301: a replaced <c>/addresses</c> or <c>/roles</c> is walked key by key, so an entry that replaces the collection with
    /// fewer addresses or roles takes those away as a whole too.
    /// </summary>
    public static string? WholeRemoval(AcceptedChange change)
    {
        var s = Segments(change.Pointer);
        if (change.Old is null) return null;
        if (Gone(change.New))
            return s.Count switch
            {
                1 => "the whole collection " + s[0],
                2 when s[0] == "addresses" => "the whole address " + s[1],
                2 when s[0] == "roles" => "the whole role " + s[1],
                _ => null,
            };
        if (s.Count != 1 || s[0] is not ("addresses" or "roles") || change.Old is not JsonObject before) return null;
        var after = change.New as JsonObject;
        var lost = before.Select(p => p.Key).Where(k => after is null || !after.TryGetPropertyValue(k, out var now) || Gone(now)).ToList();
        if (lost.Count == 0) return null;
        return (s[0] == "addresses" ? "the whole address " : "the whole role ") + string.Join(", ", lost);
    }

    /// <summary>Whether a value holds nothing: null, an empty object or an empty array.</summary>
    private static bool Gone(JsonNode? node) => node is null || node is JsonObject { Count: 0 } || node is JsonArray { Count: 0 };

    /// <summary>
    /// Whether a difference gives a role more than it had (a widening of access: a loss, never an improvement): something added under <c>/roles</c>. SCRUM-1301: the old and new values are walked
    /// key by key at any depth, so a replaced <c>/roles</c>, <c>/roles/r</c> or <c>/roles/r/may</c> that adds a role, an address or a reach anywhere below is a widening; so is false turned true.
    /// </summary>
    public static bool Widens(JsonNode? old, JsonNode? @new, string pointer)
    {
        var s = Segments(pointer);
        if (s.Count < 1 || s[0] != "roles" || @new is null) return false;
        return Gains(old, @new, s.Count);
    }

    private static bool Gains(JsonNode? old, JsonNode? @new, int depth)
    {
        if (@new is null) return false;
        if (old is null) return depth >= 2 || !Gone(@new);   // a role, or anything under one, that was not there; a /roles that was not there and now holds a role
        return (old, @new) switch
        {
            (JsonObject o, JsonObject n) => n.Any(p => Gains(o.TryGetPropertyValue(p.Key, out var before) ? before : null, p.Value, depth + 1)),
            (JsonArray o, JsonArray n) => n.Select(x => x?.ToJsonString()).Except(o.Select(x => x?.ToJsonString())).Any(),
            (JsonValue, JsonObject n) => !Gone(n),   // shown before, and now with something to do in it
            (JsonValue o, JsonValue n) => o.TryGetValue<bool>(out var was) && !was && n.TryGetValue<bool>(out var now) && now,
            _ => false,
        };
    }

    /// <summary>
    /// The golden with the accepted changes applied; <paramref name="stale"/> lists every change that cannot be applied: its old value is not what the golden holds (re-record or fix the file), or
    /// it takes away a whole address, role or top-level collection without being a <c>removal</c> (<see cref="WholeRemoval"/>). <paramref name="applied"/> lists every applied removal and widening,
    /// which the test prints even when it passes.
    /// </summary>
    public static JsonNode Apply(JsonNode golden, IEnumerable<AcceptedChange> accepted, out List<string> stale, out List<string> applied)
    {
        var result = golden.DeepClone();
        stale = [];
        applied = [];
        foreach (var change in accepted)
        {
            var segments = Segments(change.Pointer);
            if (segments.Count == 0) { stale.Add($"{change.Pointer}: the pointer names the whole surface ({change.Jira})"); continue; }
            if (WholeRemoval(change) is { } whole && change.Kind != AcceptedChange.Removal)
            {
                stale.Add($"{change.Pointer}: takes away {whole}; only an entry of \"kind\": \"removal\" with its SCRUM key may ({change.Jira}, {change.Kind})");
                continue;
            }
            JsonNode? parent = result;
            foreach (var s in segments.Take(segments.Count - 1)) parent = parent is JsonObject o && o.TryGetPropertyValue(s, out var next) ? next : null;
            if (parent is not JsonObject container) { stale.Add($"{change.Pointer}: the golden has nothing to hold it ({change.Jira})"); continue; }
            var last = segments[^1];
            container.TryGetPropertyValue(last, out var current);
            if (!JsonNode.DeepEquals(current, change.Old)) { stale.Add($"{change.Pointer}: the golden holds {Short(current)}, the accepted change expects {Short(change.Old)} ({change.Jira})"); continue; }
            if (change.New is null) container.Remove(last);
            else container[last] = SurfaceExtractor.Canonical(change.New);
            if (change.Kind == AcceptedChange.Removal || change.New is null) applied.Add($"removal  {change.Pointer} ({change.Jira}, {change.Kind}): {change.Reason}");
            if (Widens(change.Old, change.New, change.Pointer)) applied.Add($"widening {change.Pointer} ({change.Jira}, {change.Kind}): {change.Reason}");
        }
        return result;
    }

    public static JsonNode Apply(JsonNode golden, IEnumerable<AcceptedChange> accepted, out List<string> stale) => Apply(golden, accepted, out stale, out _);

    public static IReadOnlyList<AcceptedChange> ReadAccepted(string json)
    {
        if (JsonNode.Parse(json) is not JsonArray list) throw new InvalidOperationException("An accepted-changes file is a JSON array.");
        var result = new List<AcceptedChange>();
        foreach (var item in list)
        {
            if (item is not JsonObject o || SurfaceExtractor.Str(o["pointer"]) is not { } pointer || SurfaceExtractor.Str(o["reason"]) is not { Length: > 0 } reason
                || SurfaceExtractor.Str(o["jira"]) is not { } jira || !System.Text.RegularExpressions.Regex.IsMatch(jira, "^SCRUM-[0-9]+$")
                || SurfaceExtractor.Str(o["kind"]) is not { } kind || !AcceptedChange.Kinds.Contains(kind))
                throw new InvalidOperationException("Every accepted change has pointer, old, new, reason, jira (SCRUM-n) and kind (improvement, change or removal): " + item?.ToJsonString());
            result.Add(new AcceptedChange(pointer, o["old"]?.DeepClone(), o["new"]?.DeepClone(), reason, jira, kind));
        }
        return result;
    }

    /// <summary>The differences grouped by what changed: an address (<c>address /p/k</c>), a field or column (<c>field name</c>), a workflow, a menu item, or a role whose access changed while
    /// what it opens did not (a grant). A role's change on an address, a part or a menu item that changed itself is reported with that thing.</summary>
    public static SortedDictionary<string, List<SurfaceDifference>> Group(IEnumerable<SurfaceDifference> differences)
    {
        var list = differences.ToList();
        var groups = new SortedDictionary<string, List<SurfaceDifference>>(StringComparer.Ordinal);
        void Put(string item, SurfaceDifference d) { if (!groups.TryGetValue(item, out var g)) groups[item] = g = []; g.Add(d); }
        var roleDiffs = new List<(SurfaceDifference D, IReadOnlyList<string> S)>();
        var addressItem = new Dictionary<string, string>(StringComparer.Ordinal);   // where the first change of each address was reported (the address, or one of its fields or columns)
        foreach (var d in list)
        {
            var s = Segments(d.Pointer);
            if (s.Count == 0) { Put("surface", d); continue; }
            switch (s[0])
            {
                case "addresses" when s.Count >= 2:
                {
                    var field = -1;
                    for (var i = 2; i < s.Count - 1; i++) if (s[i] is "fields" or "columns") { field = i; break; }
                    var item = field >= 0 ? "field " + s[field + 1] : "address " + s[1];
                    Put(item, d);
                    addressItem.TryAdd(s[1], item);
                    break;
                }
                case "workflows" when s.Count >= 2: Put("workflow " + s[1], d); break;
                case "menus" when s.Count >= 2: Put("menu " + s[1], d); break;
                case "roles": roleDiffs.Add((d, s)); break;
                default: Put(s[0], d); break;
            }
        }
        foreach (var (d, s) in roleDiffs)
        {
            if (s.Count >= 4 && s[2] is "may" or "shows" && addressItem.TryGetValue(s[3], out var item)) Put(item, d);
            else if (s.Count >= 4 && s[2] == "menu" && groups.ContainsKey("menu " + s[3])) Put("menu " + s[3], d);
            else Put(s.Count >= 2 ? "role " + s[1] : "roles", d);
        }
        return groups;
    }

    /// <summary>The short report of a failed parity check: one block per changed thing, each difference on one line.</summary>
    public static string Report(string module, IEnumerable<SurfaceDifference> differences, IEnumerable<string> stale, int perItem = 12)
    {
        var groups = Group(differences);
        var staleList = stale.ToList();
        var sb = new StringBuilder();
        sb.Append("The surface of ").Append(module).Append(" differs from its golden and its accepted changes: ").Append(groups.Count).Append(" thing(s) changed.\n");
        foreach (var (item, list) in groups)
        {
            sb.Append("- ").Append(item).Append(" (").Append(list.Count).Append(" difference(s))\n");
            foreach (var d in list.Take(perItem))
                sb.Append("    ").Append(Widens(d.Old, d.New, d.Pointer) ? "WIDENS  " : d.Old is null ? "added   " : d.New is null ? "removed " : "changed ").Append(d.Pointer).Append(": ").Append(Short(d.Old)).Append(" -> ").Append(Short(d.New)).Append('\n');
            if (list.Count > perItem) sb.Append("    ... ").Append(list.Count - perItem).Append(" more\n");
        }
        foreach (var s in staleList) sb.Append("- stale accepted change: ").Append(s).Append('\n');
        if (groups.Values.SelectMany(l => l).Any(d => Widens(d.Old, d.New, d.Pointer)))
            sb.Append("WIDENS: a role gains access. That is a loss (owner rule), not an improvement: fix it, or accept it with its SCRUM key.\n");
        sb.Append("Read docs/testing/SURFACE_PARITY.md: accept a change in PEMS.Tests/Surface/Accepted/").Append(module).Append(".json, or fix the loss.");
        return sb.ToString();
    }

    public static string Short(JsonNode? node)
    {
        if (node is null) return "(nothing)";
        var text = node.ToJsonString(new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        return text.Length <= 120 ? text : text[..117] + "...";
    }
}
