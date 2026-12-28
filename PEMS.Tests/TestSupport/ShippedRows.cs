using System.Text.Json.Nodes;
using PEMS.Web.Definitions;

namespace PEMS.Tests.TestSupport;

/// <summary>
/// The rows of a SHIPPED rows-pipeline source over rows the test gives: every pipeline it stands on, joins or adds is run from its shipped definition, and a source that is read from the database
/// is answered with the rows of the test (already narrowed as its own filters would). A figures source (SCRUM-1374) is worked out the same way. Pure: no database, no rights.
/// </summary>
public sealed class ShippedRows(DateTime now, Dictionary<string, List<Dictionary<string, object?>>> stored)
{
    private static readonly Lazy<IReadOnlyDictionary<string, JsonObject>> Sources = new(() =>
        ShippedDefinitions.All("data-source").ToDictionary(d => d.Key, d => ShippedSettings.Filled((JsonObject)d.Envelope["payload"]!), StringComparer.Ordinal));

    /// <summary>The stored sources that answer by the filters they are asked with (a source asked once per row, <c>row:column</c>); the others give the same rows to every question.</summary>
    public Dictionary<string, Func<IReadOnlyDictionary<string, string?>, IEnumerable<Dictionary<string, object?>>>> Answers { get; init; } = new(StringComparer.Ordinal);
    /// <summary>Answers a stored source the test gives no rows for (the in-memory tables: <see cref="InMemoryRecordSteps.Rows"/>); null: the source is refused.</summary>
    public Func<string, IReadOnlyDictionary<string, string?>, List<Dictionary<string, object?>>>? ReadStored { get; init; }

    /// <summary>The roles and permissions (Module.Action) of the reader, for the conditions of a figures source.</summary>
    public string[] Roles { get; init; } = [];
    public string[] Permissions { get; init; } = [];

    public static Dictionary<string, object?> Row(params (string Name, object? Value)[] columns) => columns.ToDictionary(c => c.Name, c => c.Value, StringComparer.Ordinal);

    public static JsonObject Source(string key) => Sources.Value[key];

    public List<Dictionary<string, object?>> Read(string key, params (string Name, string? Value)[] given)
        => Read(key, given.Where(g => g.Value is not null).ToDictionary(g => g.Name, g => g.Value, StringComparer.OrdinalIgnoreCase));

    public List<Dictionary<string, object?>> Read(string key, IReadOnlyDictionary<string, string?> given)
    {
        if ((Answers.TryGetValue(key, out var answer) ? answer(given) : stored.GetValueOrDefault(key)) is { } rows) return rows.Select(r => new Dictionary<string, object?>(r, StringComparer.Ordinal)).ToList();
        var source = Sources.Value[key];
        if ((string?)source["provider"] == StepsRowProvider.ProviderKey) return [Computed((JsonObject)source["parameters"]!, given)];
        if ((string?)source["provider"] == FiguresProvider.ProviderKey) return Figures((JsonObject)source["parameters"]!, given);
        if ((string?)source["provider"] != RowsPipelineProvider.ProviderKey && ReadStored is not null) return ReadStored(key, given);
        if ((string?)source["provider"] != RowsPipelineProvider.ProviderKey) throw new InvalidOperationException($"The test gives no rows for the stored source '{key}'.");
        var parameters = (JsonObject)source["parameters"]!;
        var stages = (JsonArray)parameters["stages"]!;
        if (!RowsPipelineProvider.Given(parameters["needs"]?.ToJsonString(), given)) return [];
        var (first, args) = GridSource.Of(parameters);
        if (Asked(args, given) is not { } asked) return [];
        var from = ReadStage(first, asked);
        return RowsPipelineEach.RunAsync(stages, from, given, now, RowsPipelineProvider.MaxRows, (other, narrowed) => Task.FromResult(ReadStage(other, Plain(narrowed)))).GetAwaiter().GetResult();
    }

    /// <summary>The rows of a figures source; its today is the day the test runs, as FiguresProvider.Context takes it.</summary>
    private List<Dictionary<string, object?>> Figures(JsonObject parameters, IReadOnlyDictionary<string, string?> given)
    {
        var param = given.ToDictionary(g => g.Key, g => (object?)g.Value, StringComparer.Ordinal);
        var values = new Dictionary<string, object?>(StringComparer.Ordinal);
        var none = new Dictionary<string, object?>();
        var user = new Dictionary<string, object?>(StringComparer.Ordinal) { ["roles"] = Roles };
        var read = new Dictionary<string, Dictionary<string, object?>?>(StringComparer.Ordinal);
        foreach (var (name, node) in parameters["figures"] as JsonObject ?? [])
        {
            if ((string?)node!["expr"] is { } expression) { values[name] = PEMS.Application.Expressions.ExpressionCompiler.Compile(expression, FiguresProvider.Roots).Evaluate(FiguresProvider.Context(values, param, user, none, Permissions)); continue; }
            var source = (string)node["source"]!;
            if (!read.ContainsKey(source)) read[source] = Asked(node["args"], given) is { } asked ? Read(source, asked).FirstOrDefault() : null;
            values[name] = read[source]?.GetValueOrDefault((string)node["column"]!);
        }
        return parameters["rows"] is JsonArray rows ? FiguresProvider.Rows(rows, values, FiguresProvider.Context(values, param, user, none, Permissions), "en") : [values];
    }

    /// <summary>The one row of a steps-row source whose only step works out values (no read).</summary>
    private static Dictionary<string, object?> Computed(JsonObject parameters, IReadOnlyDictionary<string, string?> given)
    {
        var step = (JsonObject)parameters["steps"]!.AsArray().Single()!;
        var posted = ((JsonObject)step["values"]!).ToDictionary(v => v.Key, v => given.GetValueOrDefault(((string)v.Value!)["field:".Length..]), StringComparer.Ordinal);
        var outcome = new ValuesComputeStep(null).ExecuteAsync(new ActionInvocation(posted, "en", [], "tester", (JsonObject)step["parameters"]!.DeepClone()), default).GetAwaiter().GetResult();
        return StepsRowProvider.Row((JsonObject)parameters["row"]!, given, outcome.Returned!.ToDictionary(r => $"{(string)step["as"]!}.{r.Key}", r => r.Value, StringComparer.Ordinal));
    }

    /// <summary>A model a stage reads itself (<c>read</c>) answers under its record type, asked with the value of each field of its where (of an <c>exists</c> as model.field) and with the word it
    /// searches. The computed columns the rows of the test do not hold are worked out.</summary>
    private List<Dictionary<string, object?>> ReadStage(GridSource source, Dictionary<string, string?> given)
    {
        if (source.Read is not { } read) return Read(source.Key, given);
        var asked = Where(read["where"] as JsonObject, "").Select(w => (w.Name, Value: w.Text.StartsWith("param:", StringComparison.Ordinal) ? given.GetValueOrDefault(w.Text[6..].TrimEnd('?')) : w.Text))
            .Where(w => w.Value is not null).ToDictionary(w => w.Name, w => w.Value, StringComparer.OrdinalIgnoreCase);
        if ((string?)read["searchParam"] is { } word) asked[word] = given.GetValueOrDefault(word);
        var rows = Read(source.Name, asked);
        foreach (var column in (read["computed"] as JsonArray ?? []).OfType<JsonObject>())
            RecordReadColumns.FillComputed(rows.Where(r => !r.ContainsKey((string)column["name"]!)).ToList(), new JsonArray(column.DeepClone()), new Dictionary<string, object?>(), Permissions, now, "en");
        return rows;
    }

    private static IEnumerable<(string Name, string Text)> Where(JsonObject? where, string at)
    {
        foreach (var (name, value) in where ?? [])
            if (value is JsonValue) yield return (at + name, value.ToString());
            else if (name == "exists" && value is JsonObject other)
                foreach (var inner in Where(other["where"] as JsonObject, (string)other["model"]! + ".")) yield return inner;
    }

    private static Dictionary<string, string?>? Asked(JsonNode? args, IReadOnlyDictionary<string, string?> given)
        => RowsPipelineProvider.Filters(args as JsonObject, given) is { } filters ? Plain(filters) : null;

    private static Dictionary<string, string?> Plain(IEnumerable<KeyValuePair<string, string?>> filters) => filters.ToDictionary(f => f.Key[2..], f => f.Value, StringComparer.OrdinalIgnoreCase);
}
