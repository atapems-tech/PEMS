using System.Text.Json.Nodes;
using Lines = PEMS.Application.Definitions.ModelFieldLines;

namespace PEMS.Application.Definitions;

/// <summary>The readable sections of a model, <c>list</c>, <c>detail</c>, <c>views</c> and <c>form</c> (docs/guidelines/14-four-kinds-structure.md, section
/// 2a). <see cref="Read"/> gives the page, form, sources and actions the engines ask for, so every address stays.</summary>
public static partial class ModelSections
{
    public const string List = "list", Form = "form";

    private const string ListPage = "def:entity-list";

    private const string Table = "table", TableKind = "component", Asked = "asked", Titled = "def:related-table";

    // the sections of pages and the layout an entry has when it names none
    private static readonly Dictionary<string, string> Layouts = new(StringComparer.Ordinal) { [List] = "list-page", ["detail"] = "detail-page",
        ["views"] = "dashboard-page" };

    private static readonly string[] Modes = ["create", "edit"];

    // the member sections whose entries may be short
    private const string PageSection = "pages", Forms = "forms", Sources = "sources", Actions = "actions";
    private static readonly string[] Held = [PageSection, Forms, Sources, Actions];

    // A part of a page that names no component: its texts and links, or the figures of one source (each tile with the field its value shows); PartShapes reads
    // the other short parts
    private const string Blocks = "blocks", Tiles = "tiles";
    private static readonly CatalogInputs PartOwn = CatalogInputs.Of("page.instance");

    // the handlers a step names no model for when they work on the rows of its own, and the fields such a step writes
    private static readonly HashSet<string?> OnRows = ["record.create", "record.read", "record.update", "record.delete"];
    private const string Writes = "writes";

    // what an entry says itself (the inputs of the catalog); every other property is of the page or form it gives, or a parameter of the source or action
    private static readonly CatalogInputs RowsOwn = CatalogInputs.Of("model.rows"), ActionOwn = CatalogInputs.Of("model.action");
    private static readonly HashSet<string> FormOwn = CatalogInputs.Of("model.form").Except(CatalogInputs.Of("form")).ToHashSet(StringComparer.Ordinal);
    private static readonly HashSet<string> PageOwn = CatalogInputs.Of("model.page").Except(CatalogInputs.Of("page")).Append("args")
        .ToHashSet(StringComparer.Ordinal);

    public static bool Is(string kind, string section) => kind == DefinitionSections.Model && (section == Form || Layouts.ContainsKey(section));

    public static string KindOf(string section, JsonNode? entry) => DefinitionSections.Contained.GetValueOrDefault(section)
        ?? (section == Form ? "form" : IsTable(entry) ? TableKind : "page");

    /// <summary>True for an entry of a member section that is written short: it holds no document (<c>payload</c>) but what differs from the
    /// defaults.</summary>
    public static bool IsShort(string section, JsonNode? entry) => Held.Contains(section) && entry is JsonObject o && !o.ContainsKey("payload")
        && !o.ContainsKey("appKey");

    /// <summary>True for a list that is no page of its own.</summary>
    public static bool IsTable(JsonNode? entry) => (entry as JsonObject)?.ContainsKey(Table) == true;

    /// <summary>The entries of a section by key; what is no object is an address (<c>list.page</c>, <c>detail.page</c>).</summary>
    public static IEnumerable<KeyValuePair<string, JsonObject>> Entries(JsonNode? section)
        => (section as JsonObject ?? new JsonObject()).Where(e => e.Value is JsonObject).Select(e => KeyValuePair.Create(e.Key, (JsonObject)e.Value!));

    /// <summary>Every page, form, source and action the sections give, each at the place of its entry (<c>/list/{key}</c>).</summary>
    public static IEnumerable<SectionedDefinition> Read(JsonObject payload, ICollection<DefinitionFieldError> problems)
    {
        var fields = new Lines(payload);
        foreach (var section in Layouts.Keys.Append(Form).Concat(Held))
        {
            var held = Held.Contains(section);
            if (!held && payload[section] is not (null or JsonObject))
                problems.Add(new("/" + section, "wrong-type", "Def_Err_Type", $"{section} holds its pages or forms by key."));
            foreach (var (key, entry) in Entries(payload[section]).Where(e => !held || IsShort(section, e.Value) && !string.IsNullOrWhiteSpace(e.Key)))
            {
                var at = DefinitionSections.PlaceOf(section, key);
                List<SectionedDefinition> given;
                try { given = new Entry(fields, payload, key, at).Give(section, entry); }
                catch (FormatException e) { problems.Add(new(at, "wrong-type", "Def_Err_Type", e.Message)); continue; }
                foreach (var definition in given) yield return definition;
            }
        }
    }

    /// <summary>The addresses of the pages a container holds, as members or as entries.</summary>
    public static IReadOnlyList<string> Pages(string kind, JsonObject payload)
        => (payload["pages"] as JsonObject ?? new JsonObject()).Select(p => p.Key)
            .Concat(Layouts.Keys.Where(s => Is(kind, s)).SelectMany(s => Entries(payload[s]).Where(e => !IsTable(e.Value)).Select(e => e.Key))).ToList();

    /// <summary>What a section holds besides its entries (<c>list.page</c>, <c>detail.page</c>): part of the head of the model. Null when there is
    /// nothing.</summary>
    public static JsonObject? Addresses(JsonNode? section)
    {
        var rest = (section as JsonObject ?? new JsonObject()).Where(e => e.Value is not (null or JsonObject))
            .Select(e => KeyValuePair.Create(e.Key, e.Value?.DeepClone())).ToList();
        return rest.Count == 0 ? null : new(rest);
    }

    /// <summary>Writes what the entry that gives (<paramref name="kind"/>, <paramref name="key"/>) holds as members of the model and takes the entry away;
    /// nothing when no entry gives it.</summary>
    public static void Unfold(JsonObject payload, string kind, string key)
    {
        var given = Read(payload, []).ToLookup(d => d.Pointer);
        if (given.FirstOrDefault(g => g.Any(d => d.Kind == kind && d.Key == key)) is not { } wanted) return;
        var done = new HashSet<string>(StringComparer.Ordinal);
        for (var next = new List<IGrouping<string, SectionedDefinition>> { wanted }; next.Count > 0;)
        {
            foreach (var entry in next)
            {
                WriteOut(payload, entry);
                done.Add(entry.Key);
            }
            var left = Read(payload, []).ToLookup(d => d.Pointer);
            next = given.Where(g => !done.Contains(g.Key) && !g.SequenceEqual(left[g.Key])).ToList();
        }
    }

    private static void WriteOut(JsonObject payload, IEnumerable<SectionedDefinition> given)
    {
        var place = DefinitionSections.Parts(given.First().Pointer);
        foreach (var d in given)
        {
            var section = DefinitionSections.MemberSection(d.Kind);
            if (payload[section] is not JsonObject members) payload[section] = members = new JsonObject();
            members[d.Key] = d.Entry();
        }
        var entries = (JsonObject)payload[place[0]]!;
        if (IsShort(place[0], entries[place[1]]) || !Held.Contains(place[0])) entries.Remove(place[1]);   // a short member was replaced by the long one above
        if (entries.Count == 0) payload.Remove(place[0]);
    }

    /// <summary>The provider of a source as it is written: one that names none works its <c>stages</c> out, counts its <c>measures</c>, or gives the rows of a
    /// model.</summary>
    public static string ProviderOf(JsonObject written)
    {
        var given = written["parameters"] as JsonObject ?? written;
        return Word(written["provider"]) ?? (given["stages"] is not null ? "rows-pipeline" : given["measures"] is not null ? "record-aggregate" : "record");
    }

    /// <summary>Every source a container writes short, by key: an entry of <c>sources</c>, or <c>rows</c> and <c>reads</c> of an entry.</summary>
    public static IEnumerable<(string Key, JsonObject Written)> WrittenSources(JsonObject payload)
    {
        foreach (var (key, source) in Entries(payload[Sources]))
            if (IsShort(Sources, source)) yield return (key, source);
        foreach (var (key, entry) in Layouts.Keys.Concat([Form, PageSection, Forms]).SelectMany(s => Entries(payload[s]))
            .Where(e => !e.Value.ContainsKey("payload")))
        {
            if (entry["rows"] is JsonObject rows) yield return (RowsKey(key, entry), rows);
            foreach (var (name, read) in Entries(entry["reads"])) yield return (name, read);
        }
    }

    // the key of the source of the rows: its own, else that of the table, or of the page with -grid
    private static string RowsKey(string key, JsonObject entry) => Word((entry["rows"] as JsonObject)?["key"]) ?? (IsTable(entry) ? key : OwnOf(key) + "-grid");

    private static string OwnOf(string key) => key.Length > Lines.DetailsSuffix.Length && key.EndsWith(Lines.DetailsSuffix, StringComparison.Ordinal)
        ? key[..^Lines.DetailsSuffix.Length] : key;
}
