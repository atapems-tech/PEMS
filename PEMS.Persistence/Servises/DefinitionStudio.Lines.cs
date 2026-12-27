using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;
using static PEMS.Persistence.Services.KindDesigner;

namespace PEMS.Persistence.Services;

/// <summary>SCRUM-1419: the columns of a list and the fields of a form of a model: a line is the slug of a field, or an object with what differs
/// (<see cref="ModelFieldLines"/>).</summary>
public sealed partial class DefinitionStudio
{
    private const string Own = "It reads or saves its values in a way of its own: change it in the general editor.";

    public Task<(bool Success, string? Error)> AddLineAsync(string reference, string pointer, string field, string actor)
        => ServedDefinitions.EditAsync(definitions, reference, actor, $"Designer: {field} in {pointer}", (root, _) =>
        {
            if (JsonPointer.Resolve(root, pointer) is not JsonArray lines || JsonPointer.Resolve(root, JsonPointer.Parent(pointer)) is not JsonObject owner)
                return Gone;
            if (BySlug(root["fields"] as JsonArray ?? [], field) is null) return $"The model has no field '{field}'.";
            if (lines.Any(l => NameOf(l) == field || Str((l as JsonObject)?[ModelFieldLines.Fills]) == field)) return $"'{field}' is already shown.";
            var (section, entry) = (JsonPointer.Segments(pointer)[0], JsonPointer.Segments(pointer)[1]);
            new ModelFieldLines(root).WriteMaps(owner);
            // SCRUM-1429: a form whose steps list the fields they write gets the field in each list, filled under a name of its own
            var written = Ways(owner, entry).Select(way => Written(way.Block).ToList()).ToList();
            var listed = section == "form" && written.All(way => way.Count == 1);
            if (!listed && !(section == "form" ? Saves(owner, entry, field,
                reference.Split(':')[^1].Replace(ServedDefinitions.StoredMark, "", StringComparison.Ordinal)) : Reads(root, owner, field))) return Own;
            if (listed)
                foreach (var slugs in written.Select(way => way[0]).Where(slugs => slugs.All(s => Str(s) != field))) slugs.Add(field);
            // the buttons of a row stay at its end
            var last = lines.Count > 0 && lines[^1] is JsonObject buttons && Str(buttons["type"]) == "actions" ? 1 : 0;
            lines.Insert(lines.Count - last, listed ? new JsonObject { [ModelFieldLines.Fills] = field } : field);
            return null;
        });

    public Task<(bool Success, string? Error)> RemoveLineAsync(string rowId, string actor)
    {
        if (Row(rowId) is not { } row) return Task.FromResult((false, (string?)Gone));
        return ServedDefinitions.EditAsync(definitions, row.Reference, actor, "Designer: take a line from " + row.Pointer, (root, _) =>
        {
            if (JsonPointer.Resolve(root, row.Pointer) is not JsonArray lines || row.Index >= lines.Count) return Gone;
            if (lines.Count == 1) return "The last one stays: a list or a form shows at least one field.";
            var name = Str((lines[row.Index] as JsonObject)?[ModelFieldLines.Fills]) ?? NameOf(lines[row.Index]);
            lines.RemoveAt(row.Index);
            if (JsonPointer.Resolve(root, JsonPointer.Parent(row.Pointer)) is not JsonObject owner) return null;
            new ModelFieldLines(root).WriteMaps(owner);
            var ways = Ways(owner, JsonPointer.Segments(row.Pointer)[1]).Select(way => way.Block).ToList();
            foreach (var map in ways.SelectMany(Writes).Select(write => (JsonObject)write["map"]!))   // what the form no longer asks is not saved as empty
                foreach (var saved in map.Where(m => Str(m.Value) == name).Select(m => m.Key).ToList()) map.Remove(saved);
            foreach (var slugs in ways.SelectMany(Written))
                if (slugs.FirstOrDefault(s => Str(s) == name) is { } gone) slugs.Remove(gone);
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
        return [new(row, module, model, place[0], place.ElementAtOrDefault(1) ?? "", NameOf(lines[at.Index]) ?? "", en, fa, line?["width"]?.ToString() ?? "",
            line?["span"]?.ToString() == "2" ? "true" : "")];
    }

    public Task<(bool Success, string? Error)> SaveLineAsync(string row, string? titleEn, string? titleFa, int? width, string? wide, string actor)
    {
        if (Row(row) is not { } at) return Task.FromResult((false, (string?)Gone));
        if (Clean(titleEn) is null != (Clean(titleFa) is null))
            return Task.FromResult((false, (string?)"The name is given in English and in Persian, or not at all."));
        if (width is < 40 or > 1000) return Task.FromResult((false, (string?)"The width is 40 to 1000."));
        return ServedDefinitions.EditAsync(definitions, at.Reference, actor, "Designer: a line of " + at.Pointer, (root, _) =>
        {
            if (JsonPointer.Resolve(root, at.Pointer) is not JsonArray lines || at.Index >= lines.Count || NameOf(lines[at.Index]) is not { } name) return Gone;
            var section = JsonPointer.Segments(at.Pointer)[0];
            var line = lines[at.Index] as JsonObject ?? new JsonObject { [section == "form" ? "name" : "key"] = name };
            Put(line, TitleIn(section), Clean(titleEn) is { } en ? new JsonObject { ["en"] = en, ["fa"] = Clean(titleFa) } : null);
            if (section == "form") Put(line, "span", IsOn(wide) ? 2 : null); else Put(line, "width", width);
            lines[at.Index] = line.Count == 1 && !line.ContainsKey(ModelFieldLines.Fills) ? name : line.DeepClone();
            return null;
        });
    }

    private static string TitleIn(string section) => section == "form" ? "label" : "header";

    private static void Put(JsonObject target, string name, JsonNode? value)
    {
        if (value is null) target.Remove(name); else target[name] = value;
    }

    /// <summary>The name a line of a list or a form shows.</summary>
    public static string? NameOf(JsonNode? line) => line is JsonObject o ? Str(o["key"]) ?? Str(o["name"]) ?? Str(o[ModelFieldLines.Fills]) : Str(line);

    /// <summary>Whether the rows of a list give the field: rows of the model with no list of fields give every one; a list of fields gets it, or gives it
    /// when it only read it.</summary>
    private static bool Reads(JsonObject root, JsonObject owner, string field)
    {
        if (owner["rows"] is not JsonObject rows) return owner["rows"] is null;
        if (ModelSections.ProviderOf(rows) != "record") return false;
        if (rows["fields"] is not JsonArray read) return true;
        if (read.FirstOrDefault(f => NameOf(f) == field) is not { } there) read.Add(field);
        else (there as JsonObject)?.Remove("hidden");
        return true;
    }

    /// <summary>
    /// Whether a form saves the field, in each of its ways (its own save, a new record, a record that is there): a map gets the field under its own name;
    /// without a map it saves what it shows. Not when what it writes is a record of another model, which does not have the field. Of several records it
    /// writes, the new record of the model itself gets the field (SCRUM-1430).
    /// </summary>
    private static bool Saves(JsonObject owner, string key, string field, string model)
    {
        // a converted model may still be named as before: shop-order
        bool OfModel(JsonObject write) => Str(write["recordType"]) is not { } written || written == model || written == model.Replace('.', '-');
        List<JsonObject> Kept(JsonObject way)
        {
            var all = Writes(way).ToList();
            return all.Count > 1 && Created(way).Where(write => write["map"] is JsonObject && OfModel(write)).ToList() is { Count: 1 } one ? one : all;
        }
        var ways = Ways(owner, key).Select(w => (Way: w, Writes: Kept(w.Block))).ToList();
        if (ways.Any(w => w.Writes.Count > 1 || w.Writes.Count == 0 && !SavesWhatItShows(w.Way.Block, w.Way.Action))) return false;
        var writes = ways.SelectMany(w => w.Writes).ToList();
        if (!writes.All(OfModel)) return false;
        foreach (var write in writes) write["map"]![field] = field;
        return true;
    }

    private static readonly string[] Conventional = ["-create", "-edit", "-update"];

    /// <summary>
    /// A way to save with no map: the engine works the map out of the shown fields, unless the way has steps, a handler, a shared save or a named
    /// action of its own, or only takes a step of the flow (<c>"step": "reject"</c>, <see cref="FormSteps"/>).
    /// </summary>
    private static bool SavesWhatItShows(JsonObject way, string action)
        => way[FormSteps.Step] is null && (way["save"] is JsonObject save
            ? save["steps"] is null && save["handler"] is null && save[SharedPieces.Use] is null
            : Conventional.Any(end => action.EndsWith(end, StringComparison.Ordinal)));

    /// <summary>The ways a form saves, each with its action (that of the form, or its own name, when it gives none, as
    /// <see cref="ModelSections"/> writes it): its modes, else the form itself.</summary>
    private static IEnumerable<(JsonObject Block, string Action)> Ways(JsonObject owner, string key)
    {
        var ways = new[] { "create", "edit" }.Where(mode => owner[mode] is JsonObject)
            .Select(mode => (Block: (JsonObject)owner[mode]!, Name: $"{key}-{mode}")).ToList();
        return (ways.Count > 0 ? ways : [(owner, key)]).Select(way => (way.Block, Str(way.Block["actionKey"]) ?? Str(owner["actionKey"]) ?? way.Name));
    }

    /// <summary>SCRUM-1429: the lists of fields (<c>writes</c>) of the steps of a way that write a record of the model itself.</summary>
    private static IEnumerable<JsonArray> Written(JsonObject way)
        => (way["save"]?["steps"] as JsonArray ?? []).OfType<JsonObject>().Where(step => step["parameters"]?["recordType"] is null)
            .Select(step => step["writes"]).OfType<JsonArray>();

    /// <summary>What the steps of a way write as a new record.</summary>
    private static IEnumerable<JsonObject> Created(JsonObject way)
        => (way["save"]?["steps"] as JsonArray ?? []).OfType<JsonObject>().Where(step => Str(step["handler"]) == "record.create")
            .Select(step => step["parameters"]).OfType<JsonObject>();

    /// <summary>What a way writes, each with its map (field by field): its action, or the steps of its action.</summary>
    private static IEnumerable<JsonObject> Writes(JsonObject way)
        => way["save"] is not JsonObject save ? [] : (save["steps"] as JsonArray ?? []).Select(step => step?["parameters"]).Prepend(save).OfType<JsonObject>()
            .Where(write => write["map"] is JsonObject);
}
