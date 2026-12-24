using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1376: what a source file-analysis reads in a file is its input "answer", so no document type and none of its fields is named in code:
//   "answer": { "about": { "name": "document", "fields": { "number": "string or null" } },                          what the file says about itself, once
//               "lists": { "items": { "fields": { "code": "string", "note": "string or null" }, "needs": ["code"], "key": "code", "rest": "others" } } }
// The words after a field tell the AI what is asked. A row of a list is kept when one of needs has a value (without needs: any field). key is the field the head tells the rows by; rest is the field
// with the pairs that fit no other one (also as text, in the column <rest>Text).

/// <summary>A list of rows of the answer.</summary>
public sealed record FileList(string Name, JsonObject Fields, IReadOnlyList<string> Needs, string? Key, string? Rest)
{
    /// <summary>A row with every column and no value.</summary>
    public Dictionary<string, object?> Blank()
    {
        var row = Fields.ToDictionary(f => f.Key, _ => (object?)null, StringComparer.Ordinal);
        if (Rest is not null) row[Rest + "Text"] = null;
        return row;
    }

    /// <summary>Whether the row holds what the list needs.</summary>
    public bool Keeps(IReadOnlyDictionary<string, object?> row) => (Needs.Count > 0 ? Needs : Fields.Select(f => f.Key)).Any(n => FileReading.Text(row, n) is not null);

    /// <summary>Writes the pairs that fit no field as one value and as a text.</summary>
    public void SetRest(Dictionary<string, object?> row, IReadOnlyCollection<KeyValuePair<string, string>> pairs)
    {
        if (Rest is null || pairs.Count == 0) return;
        row[Rest] = JsonSerializer.Serialize(new Dictionary<string, string>(pairs));
        row[Rest + "Text"] = string.Join("; ", pairs.Select(p => $"{p.Key}={p.Value}"));
    }
}

/// <summary>What is read in a file: the part about the file itself and the lists.</summary>
public sealed record FileAnswer(string? About, JsonObject AboutFields, IReadOnlyList<FileList> Lists)
{
    public static FileAnswer Of(JsonObject? answer)
    {
        var about = answer?["about"] as JsonObject;
        return new FileAnswer(EntityJson.Str(about?["name"]), about?["fields"] as JsonObject ?? [],
            (answer?["lists"] as JsonObject ?? []).Where(l => l.Value is JsonObject)
                .Select(l => new FileList(l.Key, l.Value!["fields"] as JsonObject ?? [], EntityJson.Names(l.Value["needs"]), EntityJson.Str(l.Value["key"]), EntityJson.Str(l.Value["rest"]))).ToList());
    }

    public FileList? List(string? name) => Lists.FirstOrDefault(l => l.Name == name);
}

/// <summary>What was read in one file: <c>Pieces</c> is how many parts it was read in (pages of a table, pieces of a long text), <c>Understood</c> how many of them gave something.</summary>
public sealed record FileReading(bool Success, string? Error = null)
{
    private static readonly string[] Roots = ["row"];

    public bool UsedOcr { get; init; }
    public int Pieces { get; init; }
    public int Understood { get; init; }
    public Dictionary<string, object?>? About { get; init; }
    public Dictionary<string, List<Dictionary<string, object?>>> Lists { get; init; } = [];
    public List<string> Warnings { get; init; } = [];

    public static FileReading Failed(string en, string fa) => new(false, Say(en, fa));

    public static string Say(string en, string fa) => TranslatableText.Of(("en", en), ("fa", fa)).Resolve(CultureInfo.CurrentUICulture) ?? en;

    public static string? Text(IReadOnlyDictionary<string, object?> row, string? column)
        => column is not null && Convert.ToString(row.GetValueOrDefault(column), CultureInfo.InvariantCulture) is { } text && !string.IsNullOrWhiteSpace(text) ? text : null;

    /// <summary>
    /// The one row about the reading: success, error, described, read, usedOcr, pieces, understood, warningCount, the fields about the file, for each list its Count, Keys (each key once) and First, and
    /// then the columns of <paramref name="own"/>, each an expression over the ones before it. Every column is there also when nothing was read. Pure.
    /// </summary>
    public Dictionary<string, object?> Head(FileAnswer answer, JsonObject? own, string read)
    {
        var head = answer.AboutFields.ToDictionary(f => f.Key, f => About?.GetValueOrDefault(f.Key), StringComparer.Ordinal);
        foreach (var list in answer.Lists)
        {
            var rows = Lists.GetValueOrDefault(list.Name) ?? [];
            var keys = rows.Select(r => Text(r, list.Key)).OfType<string>().Distinct().ToList();
            (head[list.Name + "Count"], head[list.Name + "Keys"], head[list.Name + "First"]) = (rows.Count, keys.Count > 0 ? string.Join(", ", keys) : null, keys.FirstOrDefault());
        }
        (head["success"], head["error"], head["described"], head["read"]) = (Success, Error, About is not null, read);
        (head["usedOcr"], head["pieces"], head["understood"], head["warningCount"]) = (UsedOcr, Pieces, Understood, Warnings.Count);
        foreach (var (name, value) in own ?? []) head[name] = Success ? Worked(Expression(value), head) : null;
        return head;
    }

    /// <summary>The expression of a column of the head: one, or one for each language.</summary>
    private static string? Expression(JsonNode? value) => value is JsonObject texts ? texts.Deserialize<TranslatableText>(PemsJson.Options)?.Resolve(CultureInfo.CurrentUICulture) : EntityJson.Str(value);

    private static object? Worked(string? expression, Dictionary<string, object?> head)
    {
        try { return expression is null ? null : ExpressionCompiler.Compile(expression, Roots).Evaluate(new ExpressionContext(new Dictionary<string, object?> { ["row"] = head }, DateTime.Now)); }
        catch (ExpressionException) { return null; }
    }

    public static bool IsExpression(string? text) => text is { Length: > 0 } && ExpressionCompiler.TryCompile(text, out _, out _, Roots);
}
