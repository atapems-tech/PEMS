using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;
using PEMS.Application.Validation;

namespace PEMS.Persistence.Services;

/// <summary>The editor of the definitions; see <see cref="IDefinitionDesigner"/>. Every change is one save of the open draft (<see
/// cref="ServedDefinitions.EditAsync"/>, opened when there is none); nothing is published here, and the kinds check the whole draft again when it is.</summary>
public sealed partial class DefinitionDesigner(IDefinitionService definitions, IFieldTypeChanges changes, IDefinitionStore? store = null,
    DraftSteps? steps = null) : IDefinitionDesigner
{
    private static string Gone => Say("designer.gone");
    private const int MaxRoles = 50;

    public Task<(bool Success, string? Error)> RemoveRowAsync(string rowId, string actor)
        => Row(rowId) is not { } row ? Refuse(NotARow) : RemoveAsync(row.Reference, JsonPointer.Append(row.Pointer, row.Name), actor);

    public Task<(bool Success, string? Error)> MoveRowAsync(string rowId, string direction, string actor)
    {
        var step = string.Equals(direction, "up", StringComparison.OrdinalIgnoreCase) ? -1 : 1;
        return MoveAsync(rowId, (at, last) => at + step >= 0 && at + step <= last ? at + step : null, actor);
    }

    public Task<(bool Success, string? Error)> MoveToAsync(string rowId, int to, string actor)
        => MoveAsync(rowId, (_, last) => Math.Clamp(to, 0, last), actor);

    private Task<(bool Success, string? Error)> MoveAsync(string rowId, Func<int, int, int?> place, string actor)
    {
        if (Row(rowId) is not { } row) return Refuse(NotARow);
        if (row.Index is not { } from) return Refuse(Say("designer.onlyRowsListCanMoved"));
        return EditAsync(row.Reference, actor, "Designer: order of " + row.Pointer, root =>
        {
            if (JsonPointer.Resolve(root, row.Pointer) is not JsonArray list || from >= list.Count) return Gone;
            if (place(from, list.Count - 1) is not { } to) return Say("designer.positionOutsideList");
            var item = list[from];
            list.RemoveAt(from);
            list.Insert(to, item);
            return null;
        });
    }

    public async Task<(bool Success, string? Error)> UndoDraftAsync(string reference, string actor, bool? withFlows = null)
    {
        var rows = withFlows == true ? await FlowsOfModel.RowsAsync(definitions, store, reference) : [];
        var served = rows.Select(r => r.Served).Where(s => s.Row.HasDraft).MaxBy(s => steps?.LastSave(s.Row))
            ?? await ServedDefinitions.FindAsync(definitions, reference);
        if (served is null) return (false, ServedDefinitions.Missing(reference));
        if (await definitions.GetDraftAsync(served.Row.Id) is not { Success: true, Value: { } draft }) return (false, Say("designer.noDraftToUndo"));
        if (steps?.Back(served.Row, draft.Info.Number, draft.PayloadJson) is not { } before)
            return (false, Say("designer.noEarlierStep"));
        return ServedDefinitions.Answer(await definitions.SaveDraftAsync(served.Row.Id, before, "Designer: undo", draft.Info.Revision, actor));
    }

    public async Task<List<PublishSummary>> PublishSummaryAsync(string reference, string? culture = null)
    {
        var rows = await FlowsOfModel.RowsAsync(definitions, store, reference);
        if (rows.Count == 0) return [];
        var changed = new List<DefinitionChange>();
        foreach (var (_, served) in rows) changed.AddRange(await ChangesAsync(definitions, served, culture));
        var (kind, key) = (rows[0].Served.Row.Kind, rows[0].Served.Row.Key);
        var (module, model) = Address(key);
        return [new(reference, kind == SlugKinds.Model ? key : "", module, model, changed.Count, string.Join("\n", changed.Select(c => c.Text)))];
    }

    /// <summary>What the open draft of a definition changes, over its whole stored row; nothing when it has no draft.</summary>
    public static async Task<IReadOnlyList<DefinitionChange>> ChangesAsync(IDefinitionService definitions, ServedDefinition served, string? culture,
        CancellationToken ct = default)
    {
        if (await definitions.GetDraftAsync(served.Row.Id, ct) is not { Success: true, Value: { } draft }
            || ServedDefinitions.Parse(draft.PayloadJson) is not { } current) return [];
        return DefinitionChanges.Of(ServedDefinitions.Parse((await ServedDefinitions.PublishedAsync(definitions, served.Row, ct))?.PayloadJson), current,
            culture);
    }

    private static (string Module, string Name) Address(string key) => key.Split('.', 2) is [var module, var name] ? (module, name) : (key, "");

    /// <summary>The definition of a reference with its draft (otherwise its published version) and its published version, parsed. A part reads
    /// as its own document; the summary is the row that holds it (id, revision), under the part's kind and key (<see cref="ServedDefinitions"/>).</summary>
    internal async Task<(DefinitionSummary? Found, JsonObject? Current, JsonObject? Published)> ReadAsync(string reference)
    {
        if (await ServedDefinitions.FindAsync(definitions, reference) is not { } served) return (null, null, null);
        var current = await ServedDefinitions.CurrentAsync(definitions, served);
        var published = await ServedDefinitions.PublishedAsync(definitions, served.Row) is { } p
            ? ServedDefinitions.Parse(served.DocumentIn(p.PayloadJson)) : null;
        return (served.Summary, current?.Root, published);
    }

    private async Task<DefinitionSummary?> FindAsync(string reference)
    {
        var parts = (reference ?? "").Split(':', 3);
        return parts.Length != 3 || parts[2].Length == 0 ? null : await definitions.FindAsync(parts[0], parts[1], parts[2]);
    }

    /// <summary>Changes the open draft of a definition (opened from the published version when there is none) and saves it; the change answers the first
    /// problem or null.</summary>
    internal Task<(bool Success, string? Error)> EditAsync(string reference, string actor, string summary, Func<JsonObject, string?> change)
        => EditAsync(reference, actor, summary, (root, _) => change(root));

    /// <summary>As above; <paramref name="change"/> also gets the published version (null when there is none), so an item that is not published
    /// yet may be renamed.</summary>
    internal Task<(bool Success, string? Error)> EditAsync(string reference, string actor, string summary, Func<JsonObject, JsonObject?, string?> change)
        => ServedDefinitions.EditAsync(definitions, reference, actor, summary, change);

    // what a grid of the editor names a row by: reference|pointer|index of a list, or name of a property
    private static (string Reference, string Pointer, string Name, int? Index)? Row(string? rowId)
        => (rowId ?? "").Split('|', 3) is [var reference, var pointer, var name] && pointer.StartsWith('/')
            ? (reference, pointer, name, int.TryParse(name, NumberStyles.None, CultureInfo.InvariantCulture, out var index) ? index : null) : null;

    private static string NotARow => Say("designer.notADesignerRow");

    private static Task<(bool Success, string? Error)> Refuse(string error) => Task.FromResult((false, (string?)error));

    /// <summary>The refusal when a name is not given in both languages; null when it is.</summary>
    private static string? Unnamed(string? en, string? fa, string key = "designer.nameInBoth")
        => Clean(en) is null || Clean(fa) is null ? Say(key) : null;

    /// <summary>The refusal when a text that may be left out is given in one language only.</summary>
    private static string? Halved(string? en, string? fa)
        => Clean(en) is null != (Clean(fa) is null) ? Say("designer.bothOrNone") : null;

    private static JsonArray Words(IEnumerable<string> words) => new(words.Select(w => (JsonNode?)JsonValue.Create(w)).ToArray());

    private static JsonObject InBoth(string en, string fa) => new() { ["en"] = en.Trim(), ["fa"] = fa.Trim() };

    /// <summary>The objects of a list of a definition; none when it has no such list.</summary>
    private static IEnumerable<JsonObject> Items(JsonNode? root, string list) => ((root as JsonObject)?[list] as JsonArray ?? []).OfType<JsonObject>();

    private static JsonObject? BySlug(IEnumerable<JsonNode?> items, string? slug) => items.OfType<JsonObject>().FirstOrDefault(o => Str(o["slug"]) == slug);

    /// <summary>Sets a property; nothing takes it out.</summary>
    private static void Keep(JsonObject target, string name, JsonNode? value)
    {
        if (value is null) target.Remove(name); else target[name] = value;
    }

    private static JsonArray ListIn(JsonObject owner, string name)
    {
        if (owner[name] is not JsonArray list) owner[name] = list = [];
        return list;
    }

    private async Task<(bool Success, string? Error)> CreateAsync(string kind, string key, string appKey, string titleEn, string titleFa, JsonObject payload,
        string summary, string actor)
        => ServedDefinitions.Answer(await definitions.CreateAsync(new CreateDefinition(kind, key, appKey, InBoth(titleEn, titleFa).ToJsonString(), null,
            payload.ToJsonString(), "Designer: " + summary), actor));

    internal static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    internal static bool IsOn(string? value) => Clean(value)?.ToLowerInvariant() is "true" or "on" or "yes" or "1";

    internal static JsonNode? ParseOrNull(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return JsonNode.Parse(json); }
        catch (JsonException) { return null; }
    }

    internal static (string En, string Fa) Texts(JsonNode? node) => node is JsonObject o ? (Str(o["en"]) ?? "", Str(o["fa"]) ?? "")
        : (Str(node) ?? "", Str(node) ?? "");

    internal static string Label(string slug, JsonNode? title, string? culture)
    {
        var text = TitleOr(slug, title, culture);
        return text == slug ? slug : $"{text} ({slug})";
    }

    /// <summary>A title in the language of the reader, else in the other one, else <paramref name="slug"/>.</summary>
    private static string TitleOr(string slug, JsonNode? title, string? culture)
    {
        var (en, fa) = Texts(title);
        var (first, second) = DefinitionChanges.IsPersian(culture) ? (fa, en) : (en, fa);
        return first.Length > 0 ? first : second.Length > 0 ? second : slug;
    }

    /// <summary>A value as the text of a form field or a grid cell: a text as it is, anything else as JSON; nothing as the empty text.</summary>
    internal static string Show(JsonNode? node) => node switch
    {
        null => "",
        JsonValue v when v.GetValueKind() == JsonValueKind.String => v.GetValue<string>(),
        _ => node.ToJsonString(),
    };

    internal static string Join(JsonNode? node) => node is JsonArray a ? string.Join(", ", a.Select(Str).OfType<string>()) : Str(node) ?? "";

    private static string FormDigits(string text) => string.Concat(text.Select(FieldValidator.Digit));

    private static string? SetInt(JsonObject target, string name, string? text, int min, int max)
    {
        var value = Clean(text);
        if (value is null) { target.Remove(name); return null; }
        if (!int.TryParse(FormDigits(value), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) || n < min || n > max)
            return Say("designer.wholeNumberRange", name, min, max);
        target[name] = n;
        return null;
    }

    internal static string? SetRoles(JsonObject target, string name, string? text)
    {
        var roles = (text ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.Ordinal).ToList();
        if (roles.Count == 0) { target.Remove(name); return null; }
        if (roles.Count > MaxRoles || roles.Any(r => r.Length > 256)) return Say("designer.rolesAtMost", name, MaxRoles);
        target[name] = Words(roles);
        return null;
    }
}
