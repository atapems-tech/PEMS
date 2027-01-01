using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using static PEMS.Web.Definitions.RowsPipelineProvider;

namespace PEMS.Web.Definitions;

/// <summary>The check of the parameters of a rows-pipeline: its sources, its limits and one method per stage; every refusal goes to <paramref name="errors"/>
/// at its pointer.</summary>
internal sealed class RowsPipelineChecks(List<DefinitionFieldError> errors)
{
    private static readonly Regex Column = new("^[A-Za-z][A-Za-z0-9_-]{0,60}$", RegexOptions.Compiled);

    public void Check(JsonObject? parameters)
    {
        if (parameters is null) { errors.Required("/source", "source is required."); return; }
        Known(parameters, CatalogInputs.Of("source:rows-pipeline"), "");
        RecordAccess.CheckPermission(parameters[RecordAccess.Permission], "/permission", errors);
        Source(parameters, "", stage: false);
        errors.Expect(parameters["pass"], IsNames, "/pass", "pass is a list of request parameter names.");
        errors.Expect(parameters["needs"], n => n is JsonArray { Count: > 0 } && IsNames(n), "/needs", "needs is a list of request parameter names.");
        errors.Expect(parameters["maxRows"], IsRowCount, "/maxRows", $"maxRows is a whole number from 1 to {MaxRows}.");
        if (parameters["stages"] is not JsonArray { Count: > 0 and <= MaxStages } stages)
            { errors.Required("/stages", $"stages is a list of 1 to {MaxStages} stages."); return; }
        for (var i = 0; i < stages.Count; i++)
        {
            if (stages[i] is JsonObject { Count: 1 } stage && RowsPipelineStages.Names.Contains(stage.First().Key))
                Stage(stage.First().Key, stage.First().Value, $"/stages/{i}/{stage.First().Key}");
            else errors.WrongType($"/stages/{i}",
                "A stage is an object with one of: " + string.Join(", ", RowsPipelineStages.Names.Order(StringComparer.Ordinal)) + ".");
        }
    }

    private void Stage(string kind, JsonNode? node, string at)
    {
        switch (kind)
        {
            case "where": Expression(node, at); return;
            case "sort": Columns(node, at, descending: true); return;
            case "limit": if (!IsRowCount(node)) errors.WrongType(at, $"limit is a whole number from 1 to {MaxRows}."); return;
            case "select": Renames(node, at); return;
            case "stages": errors.Expect(node, n => IsSlug(n), at, "stages is the key of another rows-pipeline data source."); return;
            case "texts": foreach (var (name, value) in Named(node, at)) Text(value, $"{at}/{name}"); return;
            case "compute":
                foreach (var (name, value) in Named(node, at)) Compute(value, $"{at}/{name}");
                if (node is JsonObject columns) errors.ExpectNoCircle(columns, "row", at);
                return;
        }
        if (node is not JsonObject body) { errors.WrongType(at, $"{kind} is an object."); return; }
        switch (kind)
        {
            case "split": Split(body, at); break;
            case "join": Join(body, at); break;
            case "union":
                Known(body, CatalogInputs.Of("pipeline.union"), at);
                Source(body, at, stage: true);
                if (body["columns"] is { } columns) Renames(columns, at + "/columns");
                break;
            case "ancestors" or "simulate":
                Known(body, kind == "ancestors" ? CatalogInputs.Of("pipeline.ancestors") : CatalogInputs.Of("pipeline.simulate"), at);
                RowsPipelineSeries.Validate(kind, body, at, ColumnAt, errors);
                break;
            case "unpivot": Unpivot(body, at); break;
            case "group":
                Known(body, CatalogInputs.Of("pipeline.group"), at);
                Columns(body["by"], at + "/by");
                foreach (var (name, value) in Named(body["measures"], at + "/measures")) Measure(value, $"{at}/measures/{name}");
                break;
            case "window": Window(body, at); break;
        }
    }

    private void Text(JsonNode? value, string at)
    {
        if (value is not JsonObject text) { errors.WrongType(at, "A text column is { of, texts }."); return; }
        Known(text, CatalogInputs.Of("pipeline.texts"), at);
        ColumnAt(text["of"], at + "/of");
        if (text["texts"] is not JsonObject { Count: > 0 and <= 40 } map
            || map.Any(t => t.Value is not JsonObject o || Str(o["fa"]) is null || Str(o["en"]) is null))
            errors.WrongType(at + "/texts", "texts maps 1 to 40 values to a text in fa and en.");
    }

    private void Compute(JsonNode? value, string at)
    {
        if (value is not JsonObject call) { Expression(value, at); return; }
        Known(call, CatalogInputs.Of("pipeline.compute"), at);
        if (Calc(call, RowsPipelineStages.ComputeFunctions) is not { } fn)
            { errors.WrongType(at + "/calc", "calc is one of: " + string.Join(", ", RowsPipelineStages.ComputeFunctions) + "."); return; }
        foreach (var input in fn switch { "days" or "hours" => new[] { "from", "to" }, "pow" => ["of", "by"], _ => ["of"] })
            ColumnAt(call[input], $"{at}/{input}");
    }

    private void Split(JsonObject body, string at)
    {
        Known(body, CatalogInputs.Of("pipeline.split"), at);
        ColumnAt(body["column"], at + "/column");
        ColumnAt(body["as"], at + "/as");
        errors.Expect(body["separator"], s => Str(s) is { Length: > 0 and <= 5 }, at + "/separator", "separator is a short text.");
    }

    private void Join(JsonObject body, string at)
    {
        Known(body, CatalogInputs.Of("pipeline.join"), at);
        Source(body, at, stage: true);
        if (body["match"] is { } match) Renames(match, at + "/match");
        Renames(body["columns"], at + "/columns");
        errors.Expect(body["many"], IsYesNo, at + "/many", "many is true or false.");
        errors.Expect(body["default"], d => d is JsonValue, at + "/default", "default is one value.");
    }

    private void Unpivot(JsonObject body, string at)
    {
        Known(body, CatalogInputs.Of("pipeline.unpivot"), at);
        Columns(body["columns"], at + "/columns");
        foreach (var name in new[] { "name", "value" }) if (body[name] is { } given) ColumnAt(given, $"{at}/{name}");
        errors.Expect(body["skipEmpty"], IsYesNo, at + "/skipEmpty", "skipEmpty is true or false.");
    }

    private void Measure(JsonNode? value, string at)
    {
        if (value is not JsonObject measure || Calc(measure, RowsPipelineStages.MeasureFunctions) is not { } fn)
        {
            errors.WrongType(at, "A measure has calc, one of: " + string.Join(", ", RowsPipelineStages.MeasureFunctions) + ".");
            return;
        }
        Known(measure, CatalogInputs.Of("pipeline.measure"), at);
        errors.Expect(measure["separator"], s => fn == "join"
            && Str(s) is { Length: <= 20 }, at + "/separator", "separator is the text between the values of the calc join.");
        if (fn != "count") ColumnAt(measure["of"], at + "/of");
        if (fn is "slope" or "intercept") ColumnAt(measure["over"], at + "/over");
        if (measure["when"] is { } when) Expression(when, at + "/when");
    }

    private void Window(JsonObject body, string at)
    {
        Known(body, CatalogInputs.Of("pipeline.window"), at);
        if (body["by"] is { } by) Columns(by, at + "/by");
        if (body["order"] is { } order) Columns(order, at + "/order", descending: true);
        foreach (var (name, value) in Named(body["columns"], at + "/columns"))
        {
            var where = $"{at}/columns/{name}";
            if (value is not JsonObject window || Calc(window, RowsPipelineStages.WindowFunctions) is not { } fn)
            {
                errors.WrongType(where, "A window column has calc, one of: " + string.Join(", ", RowsPipelineStages.WindowFunctions) + ".");
                continue;
            }
            Known(window, CatalogInputs.Of("pipeline.measure"), where);
            if (fn is not ("rank" or "count")) ColumnAt(window["of"], where + "/of");
        }
    }

    private void Source(JsonObject node, string at, bool stage)
    {
        if (node[GridSource.ReadProperty] is { } read) Read(read, node, at, stage);
        else if (!IsSlug(node["source"])) errors.Required(at + "/source", "source is the key of a grid data source.");
        var ofAllRows = node["columns"] is not null && node["match"] is not null;
        bool Handed(JsonNode? value) => Str(value) is { } text
            && (IsSourceArg(text)
                || stage && RowsPipelineEach.IsRow(text) && Column.IsMatch(text[RowsPipelineEach.Prefix.Length..])
                || ofAllRows && RowsPipelineEach.AllOf(text) is { } all && Column.IsMatch(all));
        errors.Expect(node["args"], args => args is JsonObject map && map.All(a => Handed(a.Value)), at + "/args",
            "args maps a filter of the source to param:name, param:name? or literal:text"
                + (stage ? ", or row:column of the rows at this stage (rows:column of a join with a match)." : "."));
        if (stage && node[RowsPipelineEach.When] is { } when)
            errors.CheckExpression(Str(when) ?? "", RowsPipelineStages.Request, $"{at}/{RowsPipelineEach.When}");
    }

    // the parameters of the provider record in place of a source; it reads under the permission of the pipeline, so it names none
    private void Read(JsonNode node, JsonObject stage, string at, bool overRows)
    {
        var place = $"{at}/{GridSource.ReadProperty}";
        if (stage["source"] is not null) errors.Overlap(place, "A source or a model (read) is read, not both.");
        if (node is not JsonObject written)
        {
            errors.WrongType(place, "read is what a source of the provider record reads: { model, fields, where }.");
            return;
        }
        if (written[RecordAccess.Permission] is not null) errors.Overlap($"{place}/{RecordAccess.Permission}", "A read takes the permission of its pipeline.");
        var (source, args) = GridSource.Of(stage);
        if (args!.Any(a => Str(a.Value) is { } text && RowsPipelineEach.IsRow(text)
            && !(overRows && Column.IsMatch(text[RowsPipelineEach.Prefix.Length..]))))
            errors.WrongType(place, "row: is followed by the name of a column of the rows at this stage; the first read has no rows yet.");
        errors.AddRange(new RecordGridProvider(null!).ValidateParameters(source.Read).Select(e => e with { Pointer = place + e.Pointer }));
    }

    private void Known(JsonObject node, CatalogInputs inputs, string at)
    {
        errors.ExpectOnly(node, inputs, at, "an input here");
    }

    private void Expression(JsonNode? node, string at)
    {
        if (Str(node) is not { Length: > 0 } source) errors.WrongType(at, "An expression over row and param is expected.");
        else errors.CheckExpression(source, RowsPipelineStages.Roots, at);
    }

    private void ColumnAt(JsonNode? node, string at)
    {
        if (Str(node) is not { } name || !Column.IsMatch(name)) errors.WrongType(at, "The name of a column is expected.");
    }

    private void Columns(JsonNode? node, string at, bool descending = false)
    {
        if (node is not JsonArray { Count: <= MaxColumns } list
            || list.Any(n => Str(n) is not { } name || !Column.IsMatch(descending && name.StartsWith('-') ? name[1..] : name)))
            errors.WrongType(at, "A list of column names is expected" + (descending ? " (a leading - is descending)." : "."));
    }

    private void Renames(JsonNode? node, string at)
    {
        foreach (var (name, from) in Named(node, at)) ColumnAt(from, $"{at}/{name}");
    }

    private JsonObject Named(JsonNode? node, string at)
    {
        if (node is JsonObject { Count: > 0 and <= MaxColumns } columns && columns.All(c => Column.IsMatch(c.Key))) return columns;
        errors.WrongType(at, $"An object of 1 to {MaxColumns} columns is expected.");
        return [];
    }

    /// <summary>The calc of a column when it is one of <paramref name="functions"/>, else null.</summary>
    private static string? Calc(JsonObject node, IReadOnlySet<string> functions) => Str(node["calc"]) is { } fn && functions.Contains(fn) ? fn : null;

    private static bool IsNames(JsonNode node) => node is JsonArray names && names.All(n => RecordSql.IsName(Str(n)));

    private static bool IsRowCount(JsonNode? node) => WholeNumber(node) is >= 1 and <= MaxRows;
}
