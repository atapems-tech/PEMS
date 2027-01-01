using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;

namespace PEMS.Persistence.Services;

/// <summary>The columns of a list and the fields of a form of a model: a line is the slug of a field, or an object with what differs (<see
/// cref="ModelFieldLines"/>).</summary>
public sealed partial class DefinitionDesigner
{
    public Task<(bool Success, string? Error)> AddLineAsync(string reference, string pointer, string field, string? step, string actor)
        => EditAsync(reference, actor, $"Designer: {field} in {pointer}", (root, _) =>
        {
            if (JsonPointer.Resolve(root, JsonPointer.Parent(pointer)) is not JsonObject owner) return Gone;
            // a list or a form that was just added has no lines yet
            var last = JsonPointer.Segments(pointer) switch { ["list", _, "columns"] => "columns", ["form", _, "fields"] => "fields", _ => null };
            if (last is not null && owner[last] is null)
            {
                owner[last] = new JsonArray();
                if (last == "fields") FormSaves.Begin(owner);
            }
            BeginRows(root, pointer);
            if (JsonPointer.Resolve(root, pointer) is not JsonArray lines) return Gone;
            if (FieldOf(root, field) is null) return Say("designer.noField", field);
            if (lines.Any(l => NameOf(l) == field || Str((l as JsonObject)?[ModelFieldLines.Fills]) == field)) return Say("designer.alreadyShown", field);
            JsonNode? line = field;
            if (SavesOf(root, reference, pointer) is { } form)
            {
                (line, var refused) = form.Take(field, step);
                if (refused is not null) return Say(refused, field);
            }
            else if (PartTable.At(root, pointer) is { } table)
            {
                if (!table.ShowsRecordsOf(KeyIn(reference)) || !Gives(table.Rows!, field)) return Say("designer.rowsOfOther", field);
            }
            else if (owner["rows"] is { } rows)
            {
                if (rows is not JsonObject own || !Gives(own, field)) return Say("designer.ownWay");
                // the search box of the list finds a text the list shows
                if (Str(FieldOf(root, field)!["type"]) is null or "text" && (own["parameters"] as JsonObject ?? own)["search"] is JsonArray searched
                    && searched.All(s => Str(s) != field)) searched.Add(field);
            }
            lines.Insert(lines.Count - (IsButtons(lines.LastOrDefault()) ? 1 : 0), line);   // the buttons of a row stay at its end
            return null;
        });

    // a list with columns at an address of its own needs the source of its rows; without a word it gives those of the model
    private static void BeginRows(JsonObject root, string pointer)
    {
        if (JsonPointer.Segments(pointer) is ["list", var key, ..] && !ModelArrangements.Is(root, pointer) && root["list"]?[key] is JsonObject { } list
            && list["columns"] is JsonArray && !RowsElsewhere.Any(list.ContainsKey) && root["sources"]?[key + "-grid"] is null) list["rows"] = new JsonObject();
    }

    private static readonly string[] RowsElsewhere = ["rows", "args", "parts", "use", "with", "payload", "reads", "table"];

    public async Task<List<SlugOption>> SaveStepsAsync(string reference, string pointer, string? culture = null)
    {
        var persian = culture?.StartsWith("fa", StringComparison.Ordinal) ?? IsPersian;
        if (await ServedDefinitions.FindAsync(definitions, reference) is not { } served
            || (await ServedDefinitions.CurrentAsync(definitions, served))?.Root is not { } root
            || SavesOf(root, reference, pointer)?.Choices is not { Count: > 0 } steps) return [];
        return steps.Select((step, at) => new SlugOption(step.Name, EngineWords.Say(persian, "designer.saveStep", at + 1,
                EngineWords.Say(persian, step.IsNew ? "designer.stepMakes" : step.OfTheForm ? "designer.stepChanges" : "designer.stepChangesFound"),
                step.Always ? "" : EngineWords.Say(persian, "designer.stepSometimes"))))
            .Append(new(FormSaves.Everywhere, EngineWords.Say(persian, "designer.stepAll"))).ToList();
    }

    /// <summary>Where the form whose fields stand at this place saves them; null for a list.</summary>
    public static FormSaves? SavesOf(JsonObject root, string reference, string pointer)
        => JsonPointer.Segments(pointer) is ["form", var form, ..] ? new(root, form, KeyIn(reference)) : null;

    /// <summary>The address of the model a reference names, without the mark of the stored row.</summary>
    public static string KeyIn(string reference) => ServedDefinitions.Plain(reference).Split(':')[^1];

    public Task<(bool Success, string? Error)> RemoveLineAsync(string rowId, string actor)
    {
        if (Row(rowId) is not { Index: { } at } row) return Refuse(Gone);
        return EditAsync(row.Reference, actor, "Designer: take a line from " + row.Pointer, (root, _) =>
        {
            if (JsonPointer.Resolve(root, row.Pointer) is not JsonArray lines || at >= lines.Count) return Gone;
            if (lines.Count == 1) return Say("designer.lastLineStays");
            var line = lines[at];
            lines.RemoveAt(at);
            SavesOf(root, row.Reference, row.Pointer)?.Forget(line);
            return null;
        });
    }

    public async Task<List<LineValues>> LineAsync(string row)
    {
        if (Row(row) is not { Index: { } index } at || await ServedDefinitions.FindAsync(definitions, at.Reference) is not { } served) return [];
        var root = (await ServedDefinitions.CurrentAsync(definitions, served))?.Root;
        if (JsonPointer.Resolve(root, at.Pointer) is not JsonArray lines || index >= lines.Count) return [];
        var (line, place) = (lines[index] as JsonObject, JsonPointer.Segments(at.Pointer));
        var (en, fa) = Texts(line?[TitleIn(place[0])]);
        var (module, model) = Address(served.Row.Key);
        // a table among the parts of a page is named by its place
        var (part, view) = place is ["list" or "form", var entry, _] ? (place[0], entry) : ("list", at.Pointer);
        return [new(row, module, model, part, view, NameOf(lines[index]) ?? "", en, fa, line?["width"]?.ToString() ?? "",
            line?["span"]?.ToString() == "2" ? "true" : "")];
    }

    public Task<(bool Success, string? Error)> SaveLineAsync(string row, string? titleEn, string? titleFa, int? width, string? wide, string actor,
        string? name = null)
    {
        if (Row(row) is not { Index: { } index } at) return Refuse(Gone);
        if (Halved(titleEn, titleFa) is { } halved) return Refuse(halved);
        if (width is < 40 or > 1000) return Refuse(Say("designer.widthRange"));
        return EditAsync(at.Reference, actor, "Designer: a line of " + at.Pointer, (root, _) =>
        {
            if (JsonPointer.Resolve(root, at.Pointer) is not JsonArray lines || index >= lines.Count || NameOf(lines[index]) is not { } own) return Gone;
            if (Clean(name) is { } asked && asked != own) return Say("designer.lineMoved", asked);   // moved or taken out since the form was opened
            var section = JsonPointer.Segments(at.Pointer)[0];
            var isPart = PartTable.At(root, at.Pointer) is not null;   // a column of a part keeps the type of its field by naming it
            var line = lines[index] as JsonObject ?? new JsonObject { [section == "form" ? "name" : isPart ? ModelFieldLines.Fills : "key"] = own };
            Keep(line, TitleIn(section), Clean(titleEn) is { } en ? InBoth(en, titleFa!) : null);
            if (section == "form") Keep(line, "span", IsOn(wide) ? 2 : null); else Keep(line, "width", width);
            lines[index] = line.Count == 1 && (isPart || !line.ContainsKey(ModelFieldLines.Fills)) ? own : line.DeepClone();
            return null;
        });
    }

    private static string TitleIn(string section) => section == "form" ? "label" : "header";

    /// <summary>The name a line of a list or a form shows.</summary>
    public static string? NameOf(JsonNode? line) => line is JsonObject o ? Str(o["key"]) ?? Str(o["name"]) ?? Str(o[ModelFieldLines.Fills]) : Str(line);

    /// <summary>The column of the buttons of a row.</summary>
    public static bool IsButtons(JsonNode? line) => line is JsonObject o && (Str(o["type"]) == "actions" || o["actions"] is JsonArray);

    /// <summary>Whether the rows give the field: rows of the model with no list of fields give every one; a list of fields gets it, or gives it when it only
    /// read it.</summary>
    private static bool Gives(JsonObject rows, string field)
    {
        if (ModelSections.ProviderOf(rows) != "record") return false;
        if ((rows["parameters"] as JsonObject ?? rows)["fields"] is not JsonArray read) return true;
        if (read.FirstOrDefault(f => NameOf(f) == field) is not { } there) read.Add(field);
        else (there as JsonObject)?.Remove("hidden");
        return true;
    }
}
