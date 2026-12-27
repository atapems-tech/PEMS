using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.AI.Interfaces;
using PEMS.AI.Models;
using PEMS.Application.AI.Parser;

namespace PEMS.Web.Definitions;

// the AI reads the text of a file, by the words of the definition:
//   "ask": { "prompt": "Read this order.\n{shape}\nIt is about: {hint}\n{text}", "chars": 12000, "pieces": true }
// {shape} is the JSON the answer has (made from the input answer), {text} the text of the file, {hint} what the user typed; a line of the prompt with {hint} is
// left out when nothing was typed. A text longer than chars is cut at the end of a line: with pieces every piece is asked and the lists are joined, without it
// only the first piece is read. The AI may add warnings of its own.
public static class FileAsk
{
    public static async Task<FileReading> ReadAsync(IServiceProvider services, string path, string ending, JsonObject ask, FileAnswer answer, string? hint,
        CancellationToken ct)
    {
        if (services.GetRequiredService<IDocumentTextExtractorFactory>().GetExtractor(ending) is not { } extractor)
            return FileReading.Failed($"A file of the type {ending} cannot be read.", $"فایل از نوع {ending} خوانده نمی‌شود.");
        var text = await extractor.ExtractAsync(path);
        if (!text.HasContent)
            return FileReading.Failed("No text was found in the file (a poor scan, "
                + "or an empty file).", "متنی در فایل پیدا نشد (اسکن کم‌کیفیت یا فایل خالی).") with { UsedOcr = text.UsedOcr };

        var pieces = Pieces(text.FullText, (int)ask["chars"]!, (bool?)ask["pieces"] == true);
        var (answers, warnings) = (new List<JsonElement>(), new List<string>());
        for (var i = 0; i < pieces.Count; i++)
        {
            var (found, problem) = await AskAsync(services, Prompt((string)ask["prompt"]!, answer, pieces[i], hint), ct);
            if (found is { } one) answers.Add(one);
            else warnings.Add(FileReading.Say($"Part {i + 1} of {pieces.Count}: ", $"بخش {i + 1} از {pieces.Count}: ") + problem);
        }
        var read = answers.Count > 0 ? Joined(answers, answer) : new FileReading(false, warnings[0]);
        return read with { UsedOcr = text.UsedOcr, Pieces = pieces.Count, Warnings = [.. warnings, .. read.Warnings] };
    }

    private static async Task<(JsonElement? Answer, string? Problem)> AskAsync(IServiceProvider services, string prompt, CancellationToken ct)
    {
        try
        {
            return Json(await services.GetRequiredService<IOllamaService>().GenerateAsync(prompt, new OllamaGenerateOptions { JsonMode = true })) is { } answer
                ? (answer, null)
                : (null, FileReading.Say(
                    "the answer of the AI could not be read; a larger model may read it.", "پاسخ هوش مصنوعی خوانا نبود؛ شاید مدل بزرگ‌تری لازم باشد."));
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            services.GetService<ILoggerFactory>()?.CreateLogger(typeof(FileAsk)).LogError(ex, "The AI engine gave no answer for the text of a file.");
            return (null, FileReading.Say("the AI engine gave no answer.", "موتور هوش مصنوعی پاسخ نداد."));
        }
    }

    /// <summary>The text in pieces of at most <paramref name="chars"/> characters, cut at the end of a line where there is one; only the first when not
    /// <paramref name="all"/>. Pure.</summary>
    public static IReadOnlyList<string> Pieces(string text, int chars, bool all)
    {
        var pieces = new List<string>();
        for (var rest = text; rest.Length > 0 && (all || pieces.Count == 0);)
        {
            var line = rest.Length > chars ? rest.LastIndexOf('\n', chars - 1) : rest.Length;
            var end = line > 0 ? line : chars;
            pieces.Add(rest[..end]);
            rest = rest[end..].TrimStart('\n');
        }
        return pieces;
    }

    /// <summary>The prompt with its places filled in one pass, so a place named in the text of the file stays as it is. Pure.</summary>
    public static string Prompt(string prompt, FileAnswer answer, string text, string? hint)
    {
        if (hint is null) prompt = string.Join('\n', prompt.Split('\n').Where(line => !line.Contains("{hint}")));
        return Regex.Replace(prompt, @"\{(shape|text|hint)\}", m => m.Groups[1].Value switch { "shape" => Shape(answer), "text" => text, _ => hint! });
    }

    private static string Shape(FileAnswer answer)
    {
        static string Fields(JsonObject fields, string indent) => string.Join(",\n", fields.Select(f => $"{indent}\"{f.Key}\": {Str(f.Value)}"));
        var parts = answer.Lists.Select(l => $"  \"{l.Name}\": [\n    {{\n{Fields(l.Fields, "      ")}\n    }}\n  ]").Append("  \"warnings\": [string]");
        if (answer.About is { } about) parts = parts.Prepend($"  \"{about}\": {{\n{Fields(answer.AboutFields, "    ")}\n  }}");
        return $"{{\n{string.Join(",\n", parts)}\n}}";
    }

    /// <summary>The JSON object in an answer, also between other words; null when there is none. Pure.</summary>
    public static JsonElement? Json(string answer)
    {
        var (start, end) = (answer.IndexOf('{'), answer.LastIndexOf('}'));
        if (start < 0 || end < start) return null;
        try { return JsonSerializer.Deserialize<JsonElement>(answer[start..(end + 1)]); }
        catch (JsonException) { return null; }
    }

    /// <summary>The answers of the pieces as one: what the file says about itself from the first that says it, the rows and warnings of all. Pure.</summary>
    public static FileReading Joined(IReadOnlyList<JsonElement> answers, FileAnswer answer) => new(true)
    {
        Understood = answers.Count,
        About = answers.Select(a => Part(a, answer.About)).Where(a => a.ValueKind == JsonValueKind.Object)
            .Select(a => answer.AboutFields.ToDictionary(f => f.Key, f => Value(Part(a, f.Key)))).FirstOrDefault(),
        Lists = answer.Lists.ToDictionary(l => l.Name,
            l => answers.SelectMany(a => Items(a, l.Name)).Where(i => i.ValueKind == JsonValueKind.Object).Select(i => Row(i, l)).Where(l.Keeps).ToList()),
        Warnings = answers.SelectMany(a => Items(a, "warnings")).Select(w => Value(w) as string).OfType<string>().Where(w => w.Trim().Length > 0).ToList(),
    };

    private static Dictionary<string, object?> Row(JsonElement item, FileList list)
    {
        var row = list.Blank();
        foreach (var (field, _) in list.Fields)
            if (field != list.Rest) row[field] = Value(Part(item, field));
            else if (Part(item, field) is { ValueKind: JsonValueKind.Object } rest)
                list.SetRest(row, rest.EnumerateObject().GroupBy(p => p.Name).Select(g => KeyValuePair.Create(g.Key, Value(g.Last().Value)?.ToString() ?? ""))
                    .ToList());
        return row;
    }

    /// <summary>A member of an object by its name, in any case; an undefined element when it has none.</summary>
    private static JsonElement Part(JsonElement item, string? name)
        => item.ValueKind == JsonValueKind.Object
            ? item.EnumerateObject().LastOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)).Value : default;

    private static List<JsonElement> Items(JsonElement answer, string name) => Part(answer, name) is { ValueKind: JsonValueKind.Array } list
        ? list.EnumerateArray().ToList() : [];

    private static object? Value(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Undefined or JsonValueKind.Null => null,
        JsonValueKind.True or JsonValueKind.False => value.GetBoolean(),
        JsonValueKind.String => value.GetString(),
        _ => value.GetRawText(),
    };
}
