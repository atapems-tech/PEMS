using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

/// <summary>Checks the inputs <c>ask</c>, <c>answer</c>, <c>table</c> and <c>head</c> of a source file-analysis when it is saved: every name is known, and
/// every field a table fills is one the answer has.</summary>
public sealed class FileReadingSetup(List<DefinitionFieldError> errors)
{
    private static readonly CatalogInputs AskInputs = CatalogInputs.Of("file-analysis.ask");
    private static readonly CatalogInputs AnswerInputs = CatalogInputs.Of("file-analysis.answer");
    private static readonly CatalogInputs AboutInputs = CatalogInputs.Of("file-analysis.about");
    private static readonly CatalogInputs ListInputs = CatalogInputs.Of("file-analysis.list");
    private static readonly CatalogInputs TableInputs = CatalogInputs.Of("file-analysis.table");
    private static readonly CatalogInputs HeadingInputs = CatalogInputs.Of("file-analysis.heading");
    private static readonly CatalogInputs MoveInputs = CatalogInputs.Of("file-analysis.move");

    /// <summary>How many characters one question holds: a number, or a setting, which arrives as a text; 0 for anything else.</summary>
    public static int Chars(JsonNode? node)
        => WholeNumber(node) ?? (int.TryParse(Str(node), NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : 0);

    public void Check(JsonObject parameters)
    {
        var answer = FileAnswer.Of(parameters["answer"] as JsonObject);
        if (parameters["answer"] is { } given) Answer(given, answer);
        if (parameters["ask"] is { } asked && Known(asked, "/ask", AskInputs) is { } ask)
        {
            if (Str(ask["prompt"])?.Contains("{text}") != true) Wrong("/ask/prompt", "prompt is the text for the AI, with the place {text}.");
            if (Chars(ask["chars"]) <= 0) Wrong("/ask/chars", "chars is the number of characters one question holds.");
        }
        if (parameters["table"] is { } read && Known(read, "/table", TableInputs) is { } table) Table(table, answer);
        if (parameters["head"] is not { } own) return;
        if (own is not JsonObject columns) { Wrong("/head", "head maps a column to an expression over row."); return; }
        foreach (var (name, value) in columns)
            if (!(value is JsonObject { Count: > 0 } texts ? texts.All(t => FileReading.IsExpression(Str(t.Value))) : FileReading.IsExpression(Str(value))))
                Wrong("/head/" + name, "An expression over row is expected, or one for each language.");
    }

    private void Answer(JsonNode given, FileAnswer answer)
    {
        if (Known(given, "/answer", AnswerInputs) is not { } node) return;
        if (node["about"] is { } about && Known(about, "/answer/about", AboutInputs) is not null && (answer.About is null || answer.AboutFields.Count == 0))
            Wrong("/answer/about", "about has a name and fields.");
        if (answer.Lists.Count == 0) Wrong("/answer/lists", "lists has at least one list of rows.");
        foreach (var list in answer.Lists)
        {
            var at = "/answer/lists/" + list.Name;
            Known(node["lists"]![list.Name]!, at, ListInputs);
            if (list.Name is "head" or "warnings" || !Regex.IsMatch(list.Name, "^[A-Za-z][A-Za-z0-9]*$"))
                Wrong(at, "A list has a name of letters and digits, other than head and warnings.");
            if (list.Fields.Count == 0) Wrong(at + "/fields", "fields maps each field to the words that ask for it.");
            Fields(list.Needs.Append(list.Key).Append(list.Rest), list, at);
        }
    }

    private void Table(JsonObject table, FileAnswer answer)
    {
        if (answer.List(Str(table["list"])) is not { } list) { Wrong("/table/list", "list is one of the lists of the input answer."); return; }
        if (table["heading"] is not { } first || Known(first, "/table/heading", HeadingInputs) is not { } heading
            || EntityJson.Names(heading["words"]).Count == 0
            || WholeNumber(heading["least"]) is not > 0) Wrong("/table/heading", "heading has words, and least: how many of them a line of the heading holds.");
        var (columns, flags, overlap) = (table["columns"] as JsonObject ?? [], table["flags"] as JsonObject ?? [], table["overlap"] as JsonObject ?? []);
        if (columns.Count == 0) Wrong("/table/columns", "columns maps a field to the pattern of its heading.");
        foreach (var (field, pattern) in columns) Pattern(pattern, "/table/columns/" + field);
        foreach (var (field, word) in flags.Concat(overlap))
            if (Str(word) is not { Length: > 0 }) Wrong("/table/" + field, "A word, or the name of a field, is expected.");
        Fields(columns.Concat(flags).Concat(overlap).Select(f => (string?)f.Key).Concat(overlap.Select(o => Str(o.Value))).Append(Str(table["anchor"])), list,
            "/table");
        foreach (var node in table["moves"] as JsonArray ?? [])
        {
            if (Known(node, "/table/moves", MoveInputs) is not { } move) continue;
            Pattern(move["pattern"], "/table/moves/pattern");
            if (Str(move["to"]) is null) Wrong("/table/moves/to", "to is the field the parts are moved to.");
            Fields(EntityJson.Names(move["from"]).Append(Str(move["to"])), list, "/table/moves");
        }
        foreach (var (field, _) in table["about"] as JsonObject ?? [])
            if (!answer.AboutFields.ContainsKey(field)) Wrong("/table/about/" + field, $"'{field}' is not a field of about.");
    }

    private void Fields(IEnumerable<string?> names, FileList list, string at)
    {
        foreach (var name in names.OfType<string>().Where(n => !list.Fields.ContainsKey(n))) Wrong(at, $"'{name}' is not a field of the list {list.Name}.");
    }

    private void Pattern(JsonNode? node, string at)
    {
        try { if (Str(node) is { Length: > 0 } pattern) { _ = new Regex(pattern); return; } }
        catch (ArgumentException) { /* told below */ }
        Wrong(at, "A regular expression is expected.");
    }

    private JsonObject? Known(JsonNode? node, string at, CatalogInputs inputs)
    {
        if (node is not JsonObject given) { Wrong(at, "An object is expected."); return null; }
        errors.ExpectOnly(given, inputs, at, "a property here");
        return given;
    }

    private void Wrong(string at, string message) => errors.WrongType(at, message);
}
