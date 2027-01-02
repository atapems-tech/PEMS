using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace PEMS.Licensing.Formats;

/// <summary>What a version may bring: files of the program, definitions, and rows of the basics (value lists, rights, help, texts, units, numbering). The one
/// list of it, <c>shipped-content.json</c>, lies in every program folder, and tools/release/shipped_content.py reads the same one. Every other table holds data
/// of the users: nothing that is handed out may bring a row of it.</summary>
public sealed class ShippedContent
{
    public const string FileName = "shipped-content.json";
    private const string Modules = "definitions-system/module/", Models = "definitions-system/model/core/", Changes = "definitions-migrations/";

    private sealed record Written(IReadOnlyList<string> Files, IReadOnlyList<string> LeftOut, IReadOnlyList<string> Tables);

    /// <summary>A list of rows in a definition: the table it fills, null when it names none.</summary>
    private sealed record Rows(string? Table, bool IsSample);

    private readonly Regex _files, _leftOut;
    private readonly HashSet<string> _tables;

    private ShippedContent(byte[] text)
    {
        var written = JsonSerializer.Deserialize<Written>(text, JsonSerializerOptions.Web)!;
        static Regex One(IEnumerable<string> shapes) => new($"^(?:{string.Join("|", shapes)})\\z", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        (_files, _leftOut, _tables) = (One(written.Files), One(written.LeftOut), written.Tables.ToHashSet(StringComparer.Ordinal));
    }

    /// <summary>The list of this build.</summary>
    public static ShippedContent Own { get; } = new(Embedded());

    /// <summary>True for a table whose rows the product may bring: an entity of the platform or the key of a model.</summary>
    public bool IsBasic(string table) => _tables.Contains(table);

    /// <summary>What in these files of a version is not of the product: a file nobody expects, or the table of the users a list fills, with its file. Both versions say what
    /// is basic; a table the installed one has is believed to that one only.</summary>
    /// <param name="paths">The files that are new or changed.</param>
    /// <param name="target">The bytes of a file of the version that comes; null when it has none.</param>
    /// <param name="installed">The same of the version that is there.</param>
    public static IEnumerable<string> Foreign(IEnumerable<string> paths, Func<string, byte[]?> target, Func<string, byte[]?> installed)
    {
        static ShippedContent Of(Func<string, byte[]?> version) => version(FileName) is { } text ? new(text) : Own;
        var (to, from) = (Of(target), Of(installed));
        bool IsBasic(string table) => from.IsBasic(table) || to.IsBasic(table) && installed($"{Models}{table}.json") is null;
        foreach (var path in paths)
        {
            if (from._leftOut.IsMatch(path) || !to._files.IsMatch(path)) yield return path;
            else if (path.StartsWith(Modules, StringComparison.Ordinal) || path.StartsWith(Changes, StringComparison.Ordinal))
                foreach (var rows in RowsIn(path, target).Where(r => r.IsSample || r.Table is null || !IsBasic(r.Table)).Distinct())
                    yield return rows.Table is null ? path : $"{rows.Table} ({path})";
        }
    }

    /// <summary>The same for the definitions of a package: the tables of the users their lists fill.</summary>
    /// <param name="definitions">The files of the definitions, each with its kind and payload.</param>
    /// <param name="program">The bytes of a file of the program that runs the package, for the pieces modules share; null where there is none: a list that takes its
    /// table from a piece is then not judged.</param>
    public static IEnumerable<string> ForeignIn(IEnumerable<byte[]> definitions, Func<string, byte[]?>? program)
        => definitions.Select(Parsed).Where(d => Text(d?["kind"]) == "module").SelectMany(d => Lists(d!["payload"]?["seed"]))
            .Where(l => program is not null || l["use"] is null).SelectMany(l => TablesOf(l, program ?? (_ => null)))
            .Where(r => r.IsSample || r.Table is null || !Own.IsBasic(r.Table)).Select(r => r.Table ?? "?").Distinct();

    private static IEnumerable<Rows> RowsIn(string path, Func<string, byte[]?> files)
    {
        if (Parsed(files(path)) is not { } file) return [new(null, false)];
        if (path.StartsWith(Modules, StringComparison.Ordinal)) return Lists(file["payload"]?["seed"]).SelectMany(l => TablesOf(l, files));
        return (file["changes"] as JsonArray ?? []).OfType<JsonObject>().Where(c => c["remove"] is null).SelectMany(change =>
        {
            var (at, value) = (Text(change["at"]) ?? "", change["add"] ?? change["change"]);
            if (at.Length == 0) return Lists(value?["payload"]?["seed"]).SelectMany(l => TablesOf(l, files));
            if (!at.StartsWith("/payload/seed", StringComparison.Ordinal)) return [];
            var lists = Lists(value).ToList();
            return lists.Count > 0 ? lists.SelectMany(l => TablesOf(l, files)) : Around(at.Split('/'), Text(change["key"]), files);
        });
    }

    /// <summary>A change inside a list: the list is the one of that name in the file of the module.</summary>
    private static IEnumerable<Rows> Around(string[] at, string? module, Func<string, byte[]?> files)
    {
        var list = at is ["", "payload", "seed", var seed, "payload", ..] ? Parsed(files($"{Modules}core/{module}.json"))?["payload"]?["seed"]?[seed]?["payload"] : null;
        if (at is [_, _, _, _, _, "lists", var name, ..]) list = (list?["lists"] as JsonArray)?.FirstOrDefault(l => Text(l?["key"]) == name);
        return list is JsonObject found && found["lists"] is null ? TablesOf(found, files) : [new(null, false)];
    }

    /// <summary>Every list with rows below a node; its rows stand in it or in a file of the program.</summary>
    private static IEnumerable<JsonObject> Lists(JsonNode? node) => node switch
    {
        JsonObject list when list["rows"] is JsonArray || list["file"] is JsonObject => [list],
        JsonObject other => other.SelectMany(p => Lists(p.Value)),
        JsonArray items => items.SelectMany(Lists),
        _ => [],
    };

    private static IEnumerable<Rows> TablesOf(JsonObject list, Func<string, byte[]?> files)
    {
        var table = Text(list["model"]) ?? Text(list["table"]?["entity"]) ?? (Text(list["use"]) is { } shared ? OfShared(shared, files) : null);
        var others = (list["ensure"] as JsonArray ?? []).Select(e => Text(e?["model"]))
            .Concat((list["table"]?["links"] as JsonObject ?? []).Where(l => l.Value?["through"] is not null).Select(l => Text(l.Value!["through"])));
        return others.Prepend(table).Select(t => new Rows(t, list["sample"] is JsonValue sample && sample.TryGetValue<bool>(out var on) && on));
    }

    /// <summary>A list that takes its table from a piece modules share: <c>module.piece</c>, or the piece of the help.</summary>
    private static string? OfShared(string name, Func<string, byte[]?> files)
    {
        var dot = name.IndexOf('.');
        var piece = Parsed(files($"{Modules}core/{(dot < 0 ? "help" : name[..dot])}.json"))?["payload"]?["shared"]?[name[(dot + 1)..]];
        return Text(piece?["model"]) ?? Text(piece?["table"]?["entity"]);
    }

    private static string? Text(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private static JsonObject? Parsed(byte[]? file)
    {
        if (file is null) return null;
        try { return JsonNode.Parse(file.AsSpan().StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]) ? file.AsSpan(3) : file) as JsonObject; }
        catch (JsonException) { return null; }
    }

    private static byte[] Embedded()
    {
        using var stream = typeof(ShippedContent).Assembly.GetManifestResourceStream("PEMS.Licensing." + FileName)!;
        using var bytes = new MemoryStream();
        stream.CopyTo(bytes);
        return bytes.ToArray();
    }
}
