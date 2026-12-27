using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Caching.Memory;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

// File-analysis, a data source whose rows are what was read in one stored file. One reading serves every part: it is kept for ten minutes for its reader (a
// failure for one), and inside an action for that action only, so an action that runs again reads the file again.
public sealed class FileAnalysisProvider(IServiceScopeFactory scopes, IMemoryCache? cache = null) : DefinitionHandler(ProviderKey), IGridDataProvider,
    IAccessGate<GridDataRequest>, IReadsUnderPermission
{
    public const string ProviderKey = "file-analysis";
    private static readonly CatalogInputs Properties = CatalogInputs.Of("source:file-analysis");
    private static readonly string[] Roots = ["param"];

    private static readonly string[] Ways = ["ask", "table"];

    protected override void Check(JsonObject? parameters, List<DefinitionFieldError> errors)
    {
        if (parameters is null) { errors.Required("/source", "source is the key of the grid data source that names the file."); return; }
        errors.ExpectOnly(parameters, Properties, "", "a parameter of file-analysis");
        RecordAccess.CheckPermission(parameters[RecordAccess.Permission], "/permission", errors);
        var shared = parameters["setup"] is not null;   // what is left out is given by the other source
        if (shared && !IsSlug(parameters["setup"])) errors.WrongType("/setup", "setup is the key of another file-analysis data source.");
        if (!shared || parameters["source"] is not null) RowsReadStep.CheckSource(parameters, 1, errors);
        foreach (var name in new[] { "file", "name", "read", "part" })
            if (Str(parameters[name]) is not { Length: > 0 } && !(shared && name != "part" && parameters[name] is null))
                errors.Required("/" + name, $"{name} is required.");
        if (Str(parameters["read"]) is { } read) CheckWay(read, "/read", parameters, shared, errors);
        if (!shared && parameters["answer"] is null) errors.Required("/answer", "answer says what is read in the file.");
        if (parameters["answer"] is { } answer && Str(parameters["part"]) is { } part && part is not ("head" or "warnings")
            && FileAnswer.Of(answer as JsonObject).List(part) is null)
            errors.Add(new("/part", "invalid", "Def_Err_Type", "part is head, warnings or a list of the input answer."));
        new FileReadingSetup(errors).Check(parameters);
        if (parameters["hint"] is { } hint && Str(hint) is not { Length: > 0 }) errors.WrongType("/hint", "hint is the name of a request parameter.");
        if (parameters["readWhen"] is { } choices)
        {
            if (choices is not JsonObject { Count: > 0 } map) errors.WrongType("/readWhen", "readWhen maps a way to read to a condition over param.");
            else
                foreach (var (name, condition) in map)
                {
                    CheckWay(name, "/readWhen/" + name, parameters, shared, errors);
                    if (Str(condition) is not { Length: > 0 } text) errors.WrongType("/readWhen/" + name, "An expression over param is expected.");
                    else errors.CheckExpression(text, Roots, "/readWhen/" + name);
                }
        }
    }

    private static void CheckWay(string way, string at, JsonObject parameters, bool shared, List<DefinitionFieldError> errors)
    {
        if (!Ways.Contains(way)) errors.Add(new(at, "invalid", "Def_Err_Type", $"read is one of: {string.Join(", ", Ways)}."));
        else if (!shared && parameters[way] is null) errors.Required("/" + way, $"The way {way} needs the input {way}.");
    }

    /// <summary>Whether the caller may read the source that names the file.</summary>
    public async Task<bool> MayAsync(GridDataRequest request, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        return await ShapeAsync(scope.ServiceProvider, request.Parameters, ct) is not { } p
            || await scope.ServiceProvider.GetRequiredService<DataSourceExecutor>()
            .AccessAsync(Str(p["source"])!, request.Culture, request.Roles, request.UserName, "core", ct,
                Str(p[RecordAccess.Permission])) != DataStatus.Forbidden;
    }

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        var given = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var filter in request.Grid.Filters) given[filter.Field] = filter.Value;

        using var scope = ActionScope.Open(scopes);
        var services = scope.ServiceProvider;
        if (await ShapeAsync(services, request.Parameters, ct) is not { } p || RowsPipelineProvider.Filters(p["args"] as JsonObject, given) is not { } filters)
            return ([], 0);
        var files = await RowsPipelineProvider.ReadAsync(services.GetRequiredService<DataSourceExecutor>(), Str(p["source"])!, filters, 1, request.Culture,
            request.Roles, request.UserName, ct, Str(p[RecordAccess.Permission]));
        if (files.Count == 0) return ([], 0);

        var hinted = Str(p["hint"]);
        var answer = FileAnswer.Of(p["answer"] as JsonObject);
        var way = ReadOf(Str(p["read"]), p["readWhen"] as JsonObject, given);
        var found = await ReadAsync(services, FileReading.Text(files[0], Str(p["file"])), FileReading.Text(files[0], Str(p["name"])) ?? "", way, p, answer,
            hinted is not null && !string.IsNullOrWhiteSpace(given.GetValueOrDefault(hinted)) ? given[hinted] : null, request.UserName, ct);
        // the filters that chose the file and how it is read are not asked of the rows found in it
        var taken = Regex.Matches(p["args"]?.ToJsonString() + p["readWhen"]?.ToJsonString(), @"\bparam[:.]([A-Za-z][A-Za-z0-9_-]*)")
            .Select(m => m.Groups[1].Value).Append(hinted ?? "").ToHashSet(StringComparer.OrdinalIgnoreCase);
        return GridRows.Page(Part(Str(p["part"]), found, answer, p["head"] as JsonObject, way), request.Grid, taken);
    }

    private static async Task<JsonObject?> ShapeAsync(IServiceProvider services, IReadOnlyDictionary<string, string?> parameters, CancellationToken ct)
    {
        var own = new JsonObject();
        foreach (var (name, value) in parameters) own[name] = value is null ? null : value.StartsWith('{') ? JsonNode.Parse(value) : JsonValue.Create(value);
        if (Str(own["setup"]) is not { } setup) return own;
        if (await services.GetRequiredService<IDefinitionStore>().GetPublishedAsync("data-source", setup, "core", ct) is not { } published
            || JsonNode.Parse(published.PayloadJson) is not JsonObject root || Str(root["provider"]) != ProviderKey
                || root["parameters"] is not JsonObject shared) return null;
        foreach (var (name, value) in shared) if (name != RecordAccess.Permission && !own.ContainsKey(name)) own[name] = value?.DeepClone();
        // the settings the shared setup names, as those of a source of its own
        return await new ParameterSettings(services).FilledAsync(own, ct) as JsonObject;
    }

    /// <summary>A part of a reading as rows with an id from 1: the head, the warnings or a list. Pure.</summary>
    public static IEnumerable<IDictionary<string, object?>> Part(string? part, FileReading found, FileAnswer answer, JsonObject? head, string way)
    {
        IEnumerable<Dictionary<string, object?>> rows = part switch
        {
            "head" => [found.Head(answer, head, way)],
            "warnings" => found.Warnings.Select(w => new Dictionary<string, object?> { ["text"] = w }),
            _ => (found.Lists.GetValueOrDefault(part ?? "") ?? []).Select(r => new Dictionary<string, object?>(r)),   // a kept reading stays as it is
        };
        return rows.Select((row, i) => { row["id"] = i + 1; return row; }).ToList();
    }

    /// <summary>The way to read of a request: the first one of <paramref name="readWhen"/> whose condition holds, else <paramref name="read"/>. Pure.</summary>
    public static string ReadOf(string? read, JsonObject? readWhen, IReadOnlyDictionary<string, string?> given)
    {
        if (readWhen is { Count: > 0 })
        {
            var roots = new Dictionary<string, object?> { ["param"] = given.ToDictionary(g => g.Key, g => (object?)g.Value, StringComparer.OrdinalIgnoreCase) };
            foreach (var (name, condition) in readWhen)
            {
                try { if (ExpressionCompiler.Compile(Str(condition) ?? "", Roots).EvaluateCondition(new ExpressionContext(roots, Clock.Now))) return name; }
                catch (ExpressionException) { /* a condition that cannot be worked out does not hold */ }
            }
        }
        return read ?? Ways[0];
    }

    private async Task<FileReading> ReadAsync(IServiceProvider services, string? file, string name, string way, JsonObject p, FileAnswer answer, string? hint,
        string? userName, CancellationToken ct)
    {
        if (file is null || p[way] is not JsonObject words) return FileReading.Failed(EngineText("file.recordNoFile"));
        var run = ActionScope.Running ? services.GetRequiredService<PEMSDbContext>().ContextId.ToString() : "";
        var key = (ProviderKey, userName, file, words.ToJsonString() + p["answer"]?.ToJsonString(), hint, run);
        if (cache?.TryGetValue(key, out FileReading? kept) == true && kept is not null) return kept;
        var result = await OpenAsync(services, file, name, (path, ending) => way == "table"
            ? Task.Run(() => FileTable.Read(path, ending, words, answer), ct) : FileAsk.ReadAsync(services, path, ending, words, answer, hint, ct));
        cache?.Set(key, result, TimeSpan.FromMinutes(result.Success ? 10 : 1));
        return result;
    }

    private static async Task<FileReading> OpenAsync(IServiceProvider services, string file, string name, Func<string, string, Task<FileReading>> read)
    {
        var storage = services.GetRequiredService<IFileStorageService>();
        var ending = Path.GetExtension(name) is { Length: > 0 } own ? own : Path.GetExtension(file);
        if (!Regex.IsMatch(ending, @"^\.[A-Za-z0-9]{1,10}$")) return FileReading.Failed(EngineText("file.typeFileNotKnown"));
        var copy = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName() + ending);
        try
        {
            if (!await storage.ExistsAsync(file)) return FileReading.Failed(EngineText("file.storedFileNotFound"));
            await using (var content = await storage.OpenReadAsync(file))
            await using (var target = File.Create(copy)) await content.CopyToAsync(target);
            return await read(copy, ending);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            services.GetRequiredService<ILogger<FileAnalysisProvider>>().LogError(ex, "A stored file could not be read.");
            return FileReading.Failed(EngineText("file.fileCouldNotReadAdministrator"));
        }
        finally { File.Delete(copy); }
    }
}
