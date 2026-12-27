using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

/// <summary>The definition check of the <c>bindings</c> of a part of a page: one method for each binding.</summary>
internal static class PageBindingCheck
{
    public static void Run(JsonNode? bindings, string at, List<DefinitionFieldError> errors)
    {
        if (bindings is null) return;
        if (bindings is not JsonObject named) { errors.WrongType(at, "bindings is an object."); return; }
        foreach (var (name, node) in named) Check(name)(node, at + "/" + name, errors);
    }

    private static Action<JsonNode?, string, List<DefinitionFieldError>> Check(string name) => name switch
    {
        "matrix" => Matrix,
        "steps" => Steps,
        "navItems" => NavItems,
        "threadItems" => ThreadItems,
        "workflowHistory" => WorkflowHistory,
        "filterOptions" => FilterOptions,
        "each" => Each,
        "chart" => Chart,
        "record" => Record,
        "fill" => Fill,
        _ => (_, at, errors) => errors.Unknown(at,
            $"'{name}' is not a binding (record, chart, each, matrix, steps, filterOptions, navItems, threadItems, workflowHistory, fill)." )
    };

    /// <summary>The rows of a binding come from a grid data source of this host.</summary>
    private static void Source(JsonNode? source, string at, List<DefinitionFieldError> errors)
    {
        if (!Regex.IsMatch(Str(source) ?? "", "^/d/[a-z0-9][a-z0-9._-]*([?].*)?$"))
            errors.Add(new(at + "/source", "invalid", "Def_Err_Binding", "source is /d/{key} of a grid data source."));
    }

    /// <summary>The rows, columns and values of a matrix.</summary>
    private static void Matrix(JsonNode? node, string at, List<DefinitionFieldError> errors)
    {
        if (node is not JsonObject mx) { errors.WrongType(at, "matrix is an object (source, rowField, columnField, valueField)."); return; }
        Source(mx["source"], at, errors);
        foreach (var need in new[] { "rowField", "columnField", "valueField" })
            if (!(mx[need] is JsonValue nv && nv.GetValueKind() == JsonValueKind.String && !string.IsNullOrWhiteSpace((string?)nv)))
                errors.Required(at + "/" + need, need + " names a row property.");
    }

    /// <summary>The labels and states of a line of steps.</summary>
    private static void Steps(JsonNode? node, string at, List<DefinitionFieldError> errors)
    {
        if (node is not JsonObject st) { errors.WrongType(at, "steps is an object (source, labelField, stateField)."); return; }
        Source(st["source"], at, errors);
        foreach (var need in new[] { "labelField", "stateField" })
            if (!(st[need] is JsonValue nv && nv.GetValueKind() == JsonValueKind.String && !string.IsNullOrWhiteSpace((string?)nv)))
                errors.Required(at + "/" + need, need + " names a row property.");
    }

    /// <summary>The items of a nav rail (the tag rail with counts beside the folders).</summary>
    private static void NavItems(JsonNode? node, string at, List<DefinitionFieldError> errors)
    {
        if (node is not JsonObject ni) { errors.WrongType(at, "navItems is an object (source, labelField, href, countField, keyField)."); return; }
        Source(ni["source"], at, errors);
        if (!(ni["labelField"] is JsonValue nl && nl.GetValueKind() == JsonValueKind.String && !string.IsNullOrWhiteSpace((string?)nl)))
            errors.Required(at + "/labelField", "labelField names the row property of the labels.");
        if (!(ni["href"] is JsonValue nh && nh.GetValueKind() == JsonValueKind.String && ((string?)nh)!.StartsWith('/')
            && !((string?)nh)!.StartsWith("//", StringComparison.Ordinal))) errors.Add(new(at + "/href", "invalid", "Def_Err_Binding",
            "href is a path of this site; {field} is replaced by the value of the row."));
        foreach (var extra in ni.Select(x => x.Key)
            .Where(k => k is not ("source" or "labelField" or "href" or "countField" or "keyField" or "dotField" or "depthField" or "flagField" or "flagIcon"))) errors.Unknown(at + "/" + extra, $"'{extra}' is not a property of a navItems binding.");
    }

    /// <summary>The comments of a comments-thread (the conversation of a letter).</summary>
    private static void ThreadItems(JsonNode? node, string at, List<DefinitionFieldError> errors)
    {
        if (node is not JsonObject ti)
            { errors.WrongType(at, "threadItems is an object (source, authorField, textField, whenField, statusField, toneField, href, actionLabel)."); return;
                }
        Source(ti["source"], at, errors);
        foreach (var need in new[] { "authorField", "textField", "whenField" })
            if (!(ti[need] is JsonValue tnv && tnv.GetValueKind() == JsonValueKind.String && !string.IsNullOrWhiteSpace((string?)tnv)))
                errors.Required(at + "/" + need, need + " names a row property.");
        if (ti["href"] is { } th && !(th is JsonValue thv && thv.GetValueKind() == JsonValueKind.String && ((string?)thv)!.StartsWith('/')
            && !((string?)thv)!.StartsWith("//", StringComparison.Ordinal))) errors.Add(new(at + "/href", "invalid", "Def_Err_Binding",
            "href is a path of this site; {field} is replaced by the value of the row."));
        foreach (var extra in ti.Select(x => x.Key)
            .Where(k => k is not ("source" or "authorField" or "textField" or "whenField" or "statusField" or "toneField" or "href" or "actionLabel"))) errors.Unknown(at + "/" + extra, $"'{extra}' is not a property of a threadItems binding.");
    }

    /// <summary>The entries of a workflow-history timeline.</summary>
    private static void WorkflowHistory(JsonNode? node, string at, List<DefinitionFieldError> errors)
    {
        if (node is not JsonObject wh) { errors.WrongType(at, "workflowHistory is an object (source)."); return; }
        Source(wh["source"], at, errors);
        foreach (var extra in wh.Select(x => x.Key).Where(k => k is not "source"))
            errors.Unknown(at + "/" + extra, $"'{extra}' is not a property of a workflowHistory binding.");
    }

    /// <summary>The choices of a filter from a data source.</summary>
    private static void FilterOptions(JsonNode? node, string at, List<DefinitionFieldError> errors)
    {
        if (node is not JsonArray fltList || fltList.Count == 0 || fltList.Count > 10)
            { errors.WrongType(at, "filterOptions is a list of 1 to 10 { field, source, valueField, labelField, searched }."); return; }
        for (var fltIndex = 0; fltIndex < fltList.Count; fltIndex++)
        {
            var fltAt = at + "/" + fltIndex;
            if (fltList[fltIndex] is not JsonObject fltItem) { errors.WrongType(fltAt, "A filter choice binding is an object."); continue; }
            var fltSrc = fltItem["source"] is JsonValue fltSv && fltSv.GetValueKind() == JsonValueKind.String ? (string?)fltSv : null;
            if (fltSrc is null || !Regex.IsMatch(fltSrc, "^/d/[a-z0-9][a-z0-9._-]*$"))
                errors.Add(new(fltAt + "/source", "invalid", "Def_Err_Binding", "source is /d/{key} of a grid data source."));
            errors.Expect(fltItem["searched"], IsYesNo, fltAt + "/searched", "searched is true or false.");
            foreach (var fltNeed in new[] { "field", "valueField" }.Where(n => string.IsNullOrWhiteSpace(Str(fltItem[n]))))
                errors.Required(fltAt + "/" + fltNeed, fltNeed + " is required.");
        }
    }

    /// <summary>The part once per row; map feeds its options.</summary>
    private static void Each(JsonNode? node, string at, List<DefinitionFieldError> errors)
    {
        if (node is not JsonObject ea) { errors.WrongType(at, "each is an object (source, map, top, sort)."); return; }
        Source(ea["source"], at, errors);
        if (!(ea["map"] is JsonObject em && em.Count > 0 && em.All(x => x.Value is JsonValue xv && xv.GetValueKind() == JsonValueKind.String)))
            errors.Required(at + "/map", "map is an object: option name to row property or template.");
        if (ea["top"] is { } etop && WholeNumber(etop) is not (>= 1 and <= 200)) errors.Add(new(at + "/top", "invalid", "Def_Err_Type", "top is 1 to 200."));
        foreach (var extra in ea.Select(x => x.Key).Where(k => k is not ("source" or "map" or "top" or "sort")))
            errors.Unknown(at + "/" + extra, $"'{extra}' is not a property of an each binding.");
    }

    /// <summary>The labels and series of a chart; a gauge reads one number of the first row .</summary>
    private static void Chart(JsonNode? node, string at, List<DefinitionFieldError> errors)
    {
        if (node is not JsonObject ch) { errors.WrongType(at, "chart is an object (source, labelField, series)."); return; }
        Source(ch["source"], at, errors);
        if (ch["kind"] is JsonValue gk && gk.GetValueKind() == JsonValueKind.String && (string?)gk == "gauge")
        {
            // a gauge reads one number of the first row
            if (!(ch["valueField"] is JsonValue gvf && gvf.GetValueKind() == JsonValueKind.String && !string.IsNullOrWhiteSpace((string?)gvf)))
                errors.Required(at + "/valueField", "A gauge needs valueField, the row property of its number.");
            return;
        }
        if (ch["colors"] is { } cmap && !(cmap is JsonObject cmo
            && cmo.All(x => x.Value is JsonValue xv && xv.GetValueKind() == JsonValueKind.String && PageRenderer.ChartColor((string)xv!) is not null)))
            errors.Add(new(at + "/colors", "invalid", "Def_Err_Type",
                "colors maps a label to primary, secondary, tertiary, positive, negative, warning, neutral or accent."));
        if (!(ch["labelField"] is JsonValue lf && lf.GetValueKind() == JsonValueKind.String && !string.IsNullOrWhiteSpace((string?)lf)))
            errors.Required(at + "/labelField", "labelField names the row property of the labels.");
        if (ch["series"] is not JsonArray sa || sa.Count == 0
            || sa.Any(x => !(x is JsonObject xo && xo["field"] is JsonValue xf && xf.GetValueKind() == JsonValueKind.String))) errors.Required(at + "/series",
            "series is a list of { field, name, color }.");
    }

    /// <summary>One row of a grid data source for a details part.</summary>
    private static void Record(JsonNode? node, string at, List<DefinitionFieldError> errors)
    {
        if (node is not JsonObject rec) { errors.WrongType(at, "record is an object (source, idField, id)."); return; }
        Source(rec["source"], at, errors);
        var firstRow = rec["first"] is JsonValue fv0 && fv0.GetValueKind() == JsonValueKind.True;   // batch 5: the first row of the source needs no id
        if (!firstRow && !(rec["idField"] is JsonValue iv && iv.GetValueKind() == JsonValueKind.String && !string.IsNullOrWhiteSpace((string?)iv)))
            errors.Required(at + "/idField", "idField names the row property of the id.");
        if (!firstRow && !(rec["id"] is JsonValue idv2 && idv2.GetValueKind() == JsonValueKind.String))
            errors.Required(at + "/id", "id is text, usually {{params.id}}.");
        if (rec["map"] is { } map && !(map is JsonObject mo && mo.All(m => m.Value is JsonValue mv && mv.GetValueKind() == JsonValueKind.String)))
            errors.WrongType(at + "/map", "map is an object: option name to row property.");
        RecordNumberText.Check(rec[RecordNumberText.Key], rec["map"], at, errors);
        if (rec["showWhen"] is { } showWhen)
        {
            if (showWhen is JsonValue swv && swv.GetValueKind() == JsonValueKind.String)
            {
                if (!Application.Expressions.ExpressionCompiler.TryCompile((string)swv!, out _, out var swEx, PageRenderer.RecordExpressionRoots))
                    errors.Add(new(at + "/showWhen", swEx!.Code, "Def_Err_Expression", swEx.Message));
            }
            else errors.WrongType(at + "/showWhen", "showWhen is an expression (text) over record.");
    }
    // "empty" sets inputs when the source has no row (a fa/en text, or a plain value), e.g. { "value": { "en": "No employee is linked.", "fa": ... } }
    if (rec["empty"] is { } emptyNode)
    {
        if (emptyNode is not JsonObject emptyInputs || emptyInputs.Count == 0)
            errors.WrongType(at + "/empty", "empty is an object: input name -> a fa/en text or a value, used when there is no row.");
        else foreach (var (inputName, inputValue) in emptyInputs)
            if (inputValue is JsonObject) DataSourceDefinitionKind.CheckLabel(inputValue, at + "/empty/" + inputName, errors);
            else if (inputValue is not JsonValue) errors.WrongType(at + "/empty/" + inputName, "An empty input is a fa/en text or a value.");
    }
    foreach (var extra in rec.Select(x => x.Key)
        .Where(k => k is not ("source" or "idField" or "id" or "map" or "first" or "showWhen" or "empty" or RecordNumberText.Key))) errors.Unknown(at + "/"
        + extra, $"'{extra}' is not a property of a record binding.");
    }

    /// <summary><c>fill</c> names its source, and the list option its rows go into.</summary>
    private static void Fill(JsonNode? node, string at, List<DefinitionFieldError> errors)
    {
        if (node is not JsonObject fill) { errors.WrongType(at, "fill is an object (source, into, top)."); return; }
        Source(fill["source"], at, errors);
        if (fill["into"] is { } into && string.IsNullOrWhiteSpace(Str(into))) errors.WrongType(at + "/into", "into names a list option of the component.");
        foreach (var extra in fill.Select(x => x.Key).Where(k => k is not ("source" or "into" or "top")))
            errors.Unknown(at + "/" + extra, $"'{extra}' is not a property of a fill binding.");
    }
}
