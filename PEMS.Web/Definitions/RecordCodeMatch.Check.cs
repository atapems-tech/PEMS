using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

/// <summary>The definition check of the source record-code-match.</summary>
public sealed partial class RecordCodeMatchProvider
{
    protected override void Check(JsonObject? parameters, List<DefinitionFieldError> errors)
    {
        if (parameters is null) { errors.Required("/sources", "record-code-match needs probes and sources."); return; }
        var probes = parameters["probes"] as JsonObject;
        if (probes is null || probes.Count is 0 or > 5 || probes.Any(p => !RecordLookups.ColumnName.IsMatch(p.Key) || !IsParameter(p.Value)))
            errors.WrongType("/probes", "probes is { name: the request parameter that carries a typed code }, 1 to 5.");
        bool IsForm(JsonNode? n) => Str(n) is { Length: > 0 } form && form == SimilarNames.Key(form);
        errors.Expect(parameters["ignore"], n => n is JsonArray { Count: <= 50 } forms
            && forms.All(IsForm), "/ignore", "ignore lists compared forms (letters and digits in upper case), at most 50.");
        bool IsPermission(JsonNode? n) => Str(n) is { } permission && RecordSql.Permission.IsMatch(permission);
        errors.Expect(parameters["anyOf"], n => n is JsonArray { Count: >= 1 and <= 10 } held
            && held.All(IsPermission), "/anyOf", "anyOf lists 1 to 10 permission names (Module.Action).");
        if (parameters["except"] is { } except && !IsParameter(except))
            errors.WrongType("/except", "except names the request parameter that carries the id of a row to leave out.");
        CheckHolder(parameters["holder"], errors);
        if (parameters["sources"] is not JsonArray sources || sources.Count is 0 or > 5)
            { errors.WrongType("/sources", "sources lists 1 to 5 sources."); return; }
        for (var i = 0; i < sources.Count; i++) CheckSource(sources[i], $"/sources/{i}", probes, parameters["except"] is not null, errors);
    }

    private static void CheckSource(JsonNode? node, string at, JsonObject? probes, bool leavesOut, List<DefinitionFieldError> errors)
    {
        if (node is not JsonObject s) { errors.WrongType(at, "A source is an object."); return; }
        if (!RecordLookups.ColumnName.IsMatch(Str(s["name"]) ?? ""))
            errors.WrongType(at + "/name", "name is the word the rows of the source carry in the column source.");
        if (!IsType(s["recordType"])) errors.Required(at + "/recordType", "recordType names the model of the source.");
        errors.ExpectWhere(s["where"], at + "/where");
        if (s["except"] is not null && !leavesOut)
            errors.WrongType(at + "/except", "A source leaves a row out only when the parameters name except.");
        if (!RecordSql.IsName(Str(s["code"]))) errors.Required(at + "/code", "code names the field that holds the row's own code.");
        var codes = s["codes"] as JsonObject;
        if (!IsFieldMap(codes, 8))
            errors.WrongType(at + "/codes", "codes is { name of the hit: a code field }, 1 to 8.");
        if (s["compare"] is { } compare
            && !(compare is JsonObject byProbe && byProbe.All(c => probes?.ContainsKey(c.Key) == true && c.Value is JsonArray names
                && names.All(n => codes?.ContainsKey(Str(n) ?? "") == true))))
            errors.WrongType(at + "/compare",
                "compare is { probe: [names of codes] }: the codes a probe is compared with (an empty list: none of this source).");
        errors.Expect(s["texts"], n => IsFieldMap(n, 5), at + "/texts", "texts is { name of the hit: a text field }, 1 to 5.");
        var read = new List<string?> { Str(s["code"]) };
        read.AddRange((s["lookups"] as JsonArray ?? []).OfType<JsonObject>().Select(l => Str(l["field"])));
        RecordLookups.Check(s, read.OfType<string>().ToList(), "fields of the lookups", errors);
        if (s["holder"] is { } rowHolder && Names(rowHolder) is null)
            errors.WrongType(at + "/holder", "holder is a field or lookup name, or a list of up to 5: the first that has a value.");
        bool IsColumn(KeyValuePair<string, JsonNode?> c) => RecordLookups.ColumnName.IsMatch(c.Key) && !Reserved.Contains(c.Key)
            && ColumnNames(c.Value) is not null;
        errors.Expect(s["columns"], n => n is JsonObject { Count: <= 20 } map && map.All(IsColumn), at + "/columns",
            "columns is { column name: a field or lookup name, a list of up to 5 (the first that has a value), or { join: [up to 5 names], separator } }; "
                + "source, id, code, matchedOn, match and holder are taken.");
        if (s["order"] is { } order && !RecordSql.IsName(Str(order)))
            errors.WrongType(at + "/order", "order names the field the rows of the source are read by.");
    }

    private static void CheckHolder(JsonNode? holderNode, List<DefinitionFieldError> errors)
    {
        if (holderNode is not null
            && (HolderProperties.Fit(holderNode) is not { } holder || (holder["text"] is null && holder["id"] is null)
            || (holder["text"] is { } text && !IsParameter(text)) || (holder["id"] is { } id && !IsParameter(id))
            || (holder["id"] is not null) != (holder["recordType"] is not null) || (holder["id"] is not null) != (holder["field"] is not null)
            || (holder["recordType"] is { } holderType && !IsType(holderType))
            || (holder["field"] is { } holderField && !RecordSql.IsName(Str(holderField)))))
            errors.WrongType("/holder", "holder is { text: a request parameter with the typed name, and / or id: a request parameter with a row id, "
                + "recordType and field: the model and its name field }.");
    }
}
