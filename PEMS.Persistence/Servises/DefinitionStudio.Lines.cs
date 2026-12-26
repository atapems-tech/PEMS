using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;
using static PEMS.Persistence.Services.KindDesigner;

namespace PEMS.Persistence.Services;

/// <summary>SCRUM-1419: the columns of a list and the fields of a form of a model: a line is the slug of a field, or an object with what differs (<see cref="ModelFieldLines"/>).</summary>
public sealed partial class DefinitionStudio
{
    private const string Own = "It reads or saves its values in a way of its own: change it in the general editor.";

    public Task<(bool Success, string? Error)> AddLineAsync(string reference, string pointer, string field, string actor)
        => ServedDefinitions.EditAsync(definitions, reference, actor, $"Designer: {field} in {pointer}", (root, _) =>
        {
            if (JsonPointer.Resolve(root, pointer) is not JsonArray lines || JsonPointer.Resolve(root, JsonPointer.Parent(pointer)) is not JsonObject owner) return Gone;
            if (BySlug(root["fields"] as JsonArray ?? [], field) is null) return $"The model has no field '{field}'.";
            if (lines.Any(l => NameOf(l) == field)) return $"'{field}' is already shown.";
            if (!Reads(owner, field) || !Saves(owner, field)) return Own;
            var last = lines.Count > 0 && lines[^1] is JsonObject buttons && Str(buttons["type"]) == "actions" ? 1 : 0;   // the buttons of a row stay at its end
            lines.Insert(lines.Count - last, field);
            return null;
        });

    public Task<(bool Success, string? Error)> RemoveLineAsync(string rowId, string actor)
    {
        if (Row(rowId) is not { } row) return Task.FromResult((false, (string?)Gone));
        return ServedDefinitions.EditAsync(definitions, row.Reference, actor, "Designer: take a line from " + row.Pointer, (root, _) =>
        {
            if (JsonPointer.Resolve(root, row.Pointer) is not JsonArray lines || row.Index >= lines.Count) return Gone;
            if (lines.Count == 1) return "The last one stays: a list or a form shows at least one field.";
            var name = NameOf(lines[row.Index]);
            lines.RemoveAt(row.Index);
            if (JsonPointer.Resolve(root, JsonPointer.Parent(row.Pointer)) is JsonObject owner)
                foreach (var map in Maps(owner))
                    foreach (var saved in map.Where(m => Str(m.Value) == name).Select(m => m.Key).ToList()) map.Remove(saved);   // what the form no longer asks is not saved as empty
            return null;
        });
    }

    public async Task<List<LineValues>> LineAsync(string row)
    {
        if (Row(row) is not { } at || await ServedDefinitions.FindAsync(definitions, at.Reference) is not { } served) return [];
        var root = (await ServedDefinitions.CurrentAsync(definitions, served))?.Root;
        if (JsonPointer.Resolve(root, at.Pointer) is not JsonArray lines || at.Index >= lines.Count) return [];
        var (line, place) = (lines[at.Index] as JsonObject, JsonPointer.Segments(at.Pointer));
        var (en, fa) = Texts(line?[TitleIn(place[0])]);
        var (module, model) = Address(served.Row.Key);
        return [new(row, module, model, place[0], place.ElementAtOrDefault(1) ?? "", NameOf(lines[at.Index]) ?? "", en, fa, line?["width"]?.ToString() ?? "", line?["span"]?.ToString() == "2" ? "true" : "")];
    }

    public Task<(bool Success, string? Error)> SaveLineAsync(string row, string? titleEn, string? titleFa, int? width, string? wide, string actor)
    {
        if (Row(row) is not { } at) return Task.FromResult((false, (string?)Gone));
        if (Clean(titleEn) is null != (Clean(titleFa) is null)) return Task.FromResult((false, (string?)"The name is given in English and in Persian, or not at all."));
        if (width is < 40 or > 1000) return Task.FromResult((false, (string?)"The width is 40 to 1000."));
        return ServedDefinitions.EditAsync(definitions, at.Reference, actor, "Designer: a line of " + at.Pointer, (root, _) =>
        {
            if (JsonPointer.Resolve(root, at.Pointer) is not JsonArray lines || at.Index >= lines.Count || NameOf(lines[at.Index]) is not { } name) return Gone;
            var section = JsonPointer.Segments(at.Pointer)[0];
            var line = lines[at.Index] as JsonObject ?? new JsonObject { [section == "form" ? "name" : "key"] = name };
            Put(line, TitleIn(section), Clean(titleEn) is { } en ? new JsonObject { ["en"] = en, ["fa"] = Clean(titleFa) } : null);
            if (section == "form") Put(line, "span", IsOn(wide) ? 2 : null); else Put(line, "width", width);
            lines[at.Index] = line.Count == 1 ? name : line.DeepClone();
            return null;
        });
    }

    private static string TitleIn(string section) => section == "form" ? "label" : "header";

    private static void Put(JsonObject target, string name, JsonNode? value)
    {
        if (value is null) target.Remove(name); else target[name] = value;
    }

    /// <summary>The name a line of a list or a form shows.</summary>
    public static string? NameOf(JsonNode? line) => line is JsonObject o ? Str(o["key"]) ?? Str(o["name"]) : Str(line);

    /// <summary>Whether the rows of a list give the field: rows of the model with no list of fields give every one; a list of fields gets it.</summary>
    private static bool Reads(JsonObject owner, string field)
    {
        if (owner["rows"] is not JsonObject rows) return owner["rows"] is null;
        if (Str(rows["provider"]) is not (null or "record")) return false;
        if (rows["fields"] is JsonArray read && read.All(f => Str(f) != field)) read.Add(field);
        return true;
    }

    /// <summary>Whether a form saves the field: one without maps saves what it shows; a map gets the field under its own name.</summary>
    private static bool Saves(JsonObject owner, string field)
    {
        if (owner["save"] is not JsonObject save) return true;
        var maps = Maps(owner).ToList();
        if (maps.Count > 1 || maps.Count == 0 && save["steps"] is not null) return false;
        if (maps.Count == 1) maps[0][field] = field;
        return true;
    }

    /// <summary>What a form saves, field by field: the map of its action, or of the steps of its action.</summary>
    private static IEnumerable<JsonObject> Maps(JsonObject owner)
    {
        var save = owner["save"] as JsonObject;
        if (save?["map"] is JsonObject one) yield return one;
        foreach (var step in (save?["steps"] as JsonArray ?? []).OfType<JsonObject>())
            if (step["parameters"]?["map"] is JsonObject map) yield return map;
    }
}
