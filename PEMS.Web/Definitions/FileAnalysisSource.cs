using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Caching.Memory;
using PEMS.Application.AI.Interfaces;
using PEMS.Application.AI.Models;
using PEMS.Application.AI.Parser;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1374 (batch B10): file-analysis, a data source whose rows are what the analyser found in one stored file:
//   { "kind": "grid", "provider": "file-analysis", "parameters": {
//       "source": "scan-file", "args": { "id": "param:id" }, "file": "path", "name": "file-name",     the row that names the file: its storage key and its name (the ending says how it is read)
//       "read": "table", "readWhen": { "table-text": "param.mode == 'plain'" }, "hint": "hint",      how it is read; the first condition over param that holds wins
//       "part": "rows" } }
// read: document (the AI reads a document), table (the AI reads a table), table-text (a table read without AI, from the text of a PDF). hint names the request parameter whose text helps the AI.
// part: head (one row: success, error, summary, confidence, usedOcr, keywords, tags, firstTag, described, rowCount, warningCount and what was read about the document itself), tags,
// specifications, rows (the lines of a table) or warnings. Every row has an id from 1 and every column of its part, empty when nothing was read.
// The file is read through the row its source gives, with the rights and the row access of that source; permission is the right a base source of it is read under. No row: no rows. A file that
// cannot be read or analysed is a head with success false and the reason. One analysis serves every part: it is kept for ten minutes for its reader (a failure for one), and inside an action
// for that action only, so an action that runs again reads the file again.
public sealed class FileAnalysisProvider(IServiceScopeFactory scopes, IMemoryCache? cache = null) : IGridDataProvider, IReadsUnderPermission
{
    public const string ProviderKey = "file-analysis";
    private static readonly CatalogInputs Properties = CatalogInputs.Of("source:file-analysis");
    private static readonly string[] Roots = ["param"];

    private static readonly IReadOnlyDictionary<string, Func<IServiceProvider, string, string, string?, Task<AIAnalysisResult>>> Reads = new Dictionary<string, Func<IServiceProvider, string, string, string?, Task<AIAnalysisResult>>>(StringComparer.Ordinal)
    {
        ["document"] = (services, path, ending, _) => services.GetRequiredService<IDocumentAIService>().AnalyzeDocumentAsync(path, ending),
        ["table"] = (services, path, ending, hint) => services.GetRequiredService<IDocumentAIService>().AnalyzeTableDocumentAsync(path, ending, hint),
        ["table-text"] = (_, path, ending, _) => Task.Run(() => TableText(path, ending)),
    };

    private static readonly IReadOnlyDictionary<string, Func<AIAnalysisResult, IEnumerable<Dictionary<string, object?>>>> Parts = new Dictionary<string, Func<AIAnalysisResult, IEnumerable<Dictionary<string, object?>>>>(StringComparer.Ordinal)
    {
        ["head"] = r => [Head(r)],
        ["tags"] = r => (r.ExtractedData?.EquipmentTags ?? []).Select(Columns),
        ["specifications"] = r => (r.ExtractedData?.Specifications ?? []).Select(Columns),
        ["rows"] = r => (r.ExtractedTableData?.Rows ?? []).Select(Line),
        ["warnings"] = r => r.Warnings.Select(w => new Dictionary<string, object?> { ["text"] = w }),
    };

    public string Key => ProviderKey;
    public IReadOnlyCollection<string>? AllowedRoles => null;

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        if (parameters is null) return [new("/source", "required", "Def_Err_Required", "source is the key of the grid data source that names the file.")];
        foreach (var name in Properties.Unknown(parameters)) errors.Add(new("/" + name, "unknown-property", "Def_Err_UnknownProperty", $"'{name}' is not a parameter of file-analysis."));
        RowsReadStep.CheckSource(parameters, 1, errors);
        RecordAccess.CheckPermission(parameters[RecordAccess.Permission], "/permission", errors);
        foreach (var name in new[] { "file", "name" })
            if (EntityJson.Str(parameters[name]) is not { Length: > 0 }) errors.Add(new("/" + name, "required", "Def_Err_Required", $"{name} is the column of the source that holds the {(name == "file" ? "storage key" : "name")} of the file."));
        if (EntityJson.Str(parameters["read"]) is not { } read || !Reads.ContainsKey(read)) errors.Add(new("/read", "invalid", "Def_Err_Type", $"read is one of: {string.Join(", ", Reads.Keys)}."));
        if (EntityJson.Str(parameters["part"]) is not { } part || !Parts.ContainsKey(part)) errors.Add(new("/part", "invalid", "Def_Err_Type", $"part is one of: {string.Join(", ", Parts.Keys)}."));
        if (parameters["hint"] is { } hint && EntityJson.Str(hint) is not { Length: > 0 }) errors.Add(new("/hint", "wrong-type", "Def_Err_Type", "hint is the name of a request parameter."));
        if (parameters["readWhen"] is { } choices)
        {
            if (choices is not JsonObject { Count: > 0 } map) errors.Add(new("/readWhen", "wrong-type", "Def_Err_Type", "readWhen maps a way to read to a condition over param."));
            else
                foreach (var (name, condition) in map)
                {
                    if (!Reads.ContainsKey(name)) errors.Add(new("/readWhen/" + name, "invalid", "Def_Err_Type", $"read is one of: {string.Join(", ", Reads.Keys)}."));
                    if (EntityJson.Str(condition) is not { Length: > 0 } text) errors.Add(new("/readWhen/" + name, "wrong-type", "Def_Err_Type", "An expression over param is expected."));
                    else if (!ExpressionCompiler.TryCompile(text, out _, out var problem, Roots)) errors.Add(new("/readWhen/" + name, problem!.Code, "Def_Err_Expression", problem.Message));
                }
        }
        return errors;
    }

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        var p = request.Parameters;
        var given = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var filter in request.Grid.Filters) given[filter.Field] = filter.Value;
        var args = JsonNode.Parse(p.GetValueOrDefault("args") ?? "{}") as JsonObject;
        if (!Parts.TryGetValue(p.GetValueOrDefault("part") ?? "", out var part) || RowsPipelineProvider.Filters(args, given) is not { } filters) return ([], 0);

        using var scope = ActionScope.Open(scopes);
        var services = scope.ServiceProvider;
        var files = await RowsPipelineProvider.ReadAsync(services.GetRequiredService<DataSourceExecutor>(), p.GetValueOrDefault("source")!, filters, 1, request.Culture, request.Roles, request.UserName, ct, p.GetValueOrDefault(RecordAccess.Permission));
        if (files.Count == 0) return ([], 0);

        var hint = p.GetValueOrDefault("hint") is { } named && given.GetValueOrDefault(named) is { } typed && !string.IsNullOrWhiteSpace(typed) ? typed : null;
        var found = await AnalyseAsync(services, Text(files[0], p.GetValueOrDefault("file")), Text(files[0], p.GetValueOrDefault("name")) ?? "", ReadOf(p.GetValueOrDefault("read"), p.GetValueOrDefault("readWhen"), given), hint, request.UserName);
        // the filters that chose the file and how it is read are not asked of the rows found in it
        var taken = Regex.Matches(p.GetValueOrDefault("args") + p.GetValueOrDefault("readWhen"), @"\bparam[:.]([A-Za-z][A-Za-z0-9_-]*)").Select(m => m.Groups[1].Value).Append(p.GetValueOrDefault("hint") ?? "").ToHashSet(StringComparer.OrdinalIgnoreCase);
        return GridRows.Page(Numbered(part(found)), request.Grid, taken);
    }

    private static string? Text(IReadOnlyDictionary<string, object?> row, string? column) => column is null ? null : Convert.ToString(row.GetValueOrDefault(column), CultureInfo.InvariantCulture);

    /// <summary>The way to read of a request: the first one of <paramref name="readWhen"/> whose condition holds, else <paramref name="read"/>. Pure.</summary>
    public static string ReadOf(string? read, string? readWhen, IReadOnlyDictionary<string, string?> given)
    {
        if (readWhen is { Length: > 0 } && JsonNode.Parse(readWhen) is JsonObject choices)
        {
            var roots = new Dictionary<string, object?> { ["param"] = given.ToDictionary(g => g.Key, g => (object?)g.Value, StringComparer.OrdinalIgnoreCase) };
            foreach (var (name, condition) in choices)
            {
                try { if (ExpressionCompiler.Compile(EntityJson.Str(condition) ?? "", Roots).EvaluateCondition(new ExpressionContext(roots, DateTime.Now))) return name; }
                catch (ExpressionException) { /* a condition that cannot be worked out does not hold */ }
            }
        }
        return read ?? "document";
    }

    private async Task<AIAnalysisResult> AnalyseAsync(IServiceProvider services, string? file, string name, string read, string? hint, string? userName)
    {
        if (string.IsNullOrWhiteSpace(file) || !Reads.TryGetValue(read, out var analyse)) return Failed(Say("The record has no file.", "این رکورد فایلی ندارد."));
        var run = ActionScope.Running ? services.GetRequiredService<PEMSDbContext>().ContextId.ToString() : "";
        var key = (ProviderKey, userName, file, read, hint, run);
        if (cache?.TryGetValue(key, out AIAnalysisResult? kept) == true && kept is not null) return kept;
        var result = await OpenAsync(services.GetRequiredService<IFileStorageService>(), file, name, (path, ending) => analyse(services, path, ending, hint));
        cache?.Set(key, result, TimeSpan.FromMinutes(result.Success ? 10 : 1));
        return result;
    }

    /// <summary>Gives the analyser the stored file as a file of its own, which is gone afterwards.</summary>
    private static async Task<AIAnalysisResult> OpenAsync(IFileStorageService storage, string file, string name, Func<string, string, Task<AIAnalysisResult>> analyse)
    {
        var ending = Path.GetExtension(name) is { Length: > 0 } own ? own : Path.GetExtension(file);
        if (!Regex.IsMatch(ending, @"^\.[A-Za-z0-9]{1,10}$")) return Failed(Say("The type of the file is not known.", "نوع فایل مشخص نیست."));
        var copy = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName() + ending);
        try
        {
            if (!await storage.ExistsAsync(file)) return Failed(Say("The stored file was not found.", "فایل روی دیسک یافت نشد."));
            await using (var content = await storage.OpenReadAsync(file))
            await using (var target = File.Create(copy)) await content.CopyToAsync(target);
            return await analyse(copy, ending);
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { return Failed(ex.Message); }
        finally { File.Delete(copy); }
    }

    private static string Say(string en, string fa) => TranslatableText.Of(("en", en), ("fa", fa)).Resolve(CultureInfo.CurrentUICulture) ?? en;

    private static AIAnalysisResult Failed(string reason) => new() { Success = false, ErrorMessage = reason };

    private static AIAnalysisResult TableText(string path, string ending)
    {
        if (!DeterministicTableExtractor.CanHandle(ending)) return Failed(Say($"A table is read without AI only from a PDF (this file: {ending}).", $"استخراج بدون AI فقط برای PDF پشتیبانی می‌شود (فایل فعلی: {ending})."));
        var table = DeterministicTableExtractor.Extract(path);
        return new() { Success = true, Summary = table.Summary, Confidence = 1.0, Warnings = table.Warnings, ExtractedTableData = table };
    }

    // ---- the parts as rows ----

    private static IEnumerable<IDictionary<string, object?>> Numbered(IEnumerable<Dictionary<string, object?>> rows)
        => rows.Select((row, i) => { row["id"] = i + 1; return row; }).ToList();

    private static string Camel(string name) => System.Text.Json.JsonNamingPolicy.CamelCase.ConvertName(name);

    /// <summary>The plain properties of an extracted item as columns.</summary>
    private static Dictionary<string, object?> Columns(object item) => Columns(item.GetType(), item);

    private static Dictionary<string, object?> Columns(Type type, object? item)
        => type.GetProperties().Where(p => p.PropertyType == typeof(string) || p.PropertyType.IsValueType).ToDictionary(p => Camel(p.Name), p => item is null ? null : p.GetValue(item), StringComparer.Ordinal);

    private static Dictionary<string, object?> Line(ExtractedTableRow row)
    {
        var columns = Columns(row);
        columns["rawExtra"] = row.RawExtra is { Count: > 0 } extra ? System.Text.Json.JsonSerializer.Serialize(extra) : null;
        columns["rawExtraText"] = row.RawExtra is { Count: > 0 } pairs ? string.Join("; ", pairs.Select(e => $"{e.Key}={e.Value}")) : null;
        return columns;
    }

    /// <summary>The head of an analysis: its result, and every property a document or a table can tell about itself.</summary>
    public static Dictionary<string, object?> Head(AIAnalysisResult result)
    {
        object? about = result.ExtractedTableData?.DocumentInfo ?? (object?)result.ExtractedData?.DocumentInfo;
        var head = Columns(typeof(ExtractedDocumentInfo), about as ExtractedDocumentInfo);
        foreach (var (name, value) in Columns(typeof(ExtractedTableDocumentInfo), about as ExtractedTableDocumentInfo)) if (value is not null || !head.ContainsKey(name)) head[name] = value;
        head["described"] = about is not null;
        head["success"] = result.Success;
        head["error"] = result.Success ? null : result.ErrorMessage;
        head["summary"] = result.Summary;
        head["confidence"] = result.Confidence;
        head["usedOcr"] = result.UsedOcr;
        head["keywords"] = result.Keywords.Count > 0 ? string.Join(", ", result.Keywords) : null;
        head["tags"] = result.ExtractedTags.Count > 0 ? string.Join(", ", result.ExtractedTags) : null;
        head["firstTag"] = result.ExtractedData?.EquipmentTags.FirstOrDefault()?.TagNumber;
        head["rowCount"] = result.ExtractedTableData?.RowCount ?? 0;
        head["warningCount"] = result.Warnings.Count;
        return head;
    }
}
