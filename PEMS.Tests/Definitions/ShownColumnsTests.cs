using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>Every column a page shows is given by the source of its table or part (SCRUM-1542). A column nobody gives stays empty on the screen, and no other check says so.</summary>
public sealed class ShownColumnsTests
{
    private sealed record Part(string Page, string Source, IReadOnlyList<string> Shown);

    private static string? Key(JsonNode? address) => JsonText.Str(address) is { } text && text.StartsWith("/d/", StringComparison.Ordinal) ? text[3..].Split('?', '/')[0] : null;

    private static IEnumerable<string> Names(JsonNode? columns) => (columns as JsonArray ?? []).Select(c => c is JsonObject o ? JsonText.Str(o["key"]) ?? JsonText.Str(o["field"]) : JsonText.Str(c))
        .OfType<string>().Where(k => !k.StartsWith('_'));

    /// <summary>The tables (address and columns) and the parts of one record (bound source and fields) of a page.</summary>
    private static IEnumerable<Part> Parts(string page, JsonNode? node) => node switch
    {
        JsonObject o => (Key(o["url"]) is { } rows && o["columns"] is JsonArray ? [new Part(page, rows, Names(o["columns"]).ToList())] : Array.Empty<Part>())
            .Concat(Key(o["bindings"]?["record"]?["source"]) is { } record && o["inputs"]?["fields"] is JsonArray ? [new Part(page, record, Names(o["inputs"]!["fields"]).ToList())] : [])
            .Concat(o.SelectMany(p => Parts(page, p.Value))),
        JsonArray a => a.SelectMany(n => Parts(page, n)),
        _ => [],
    };

    /// <summary>The names in the rows of a source: its fields, their other names, the added columns, the texts of linked rows, the rows made from columns, the label of a tree and the search word.</summary>
    private static HashSet<string> Given(JsonObject parameters)
        => (parameters["fields"] as JsonArray ?? []).SelectMany(f => f is JsonObject o ? o.Select(p => p.Key).Concat([(string?)o["name"] ?? ""]) : [(string)f!])
            .Concat((parameters["as"] as JsonObject ?? []).Select(a => a.Key))
            .Concat((parameters["linkTexts"] as JsonArray ?? []).Select(t => (string)t!["name"]!))
            .Concat(new[] { parameters["rowsFrom"]?["name"], parameters["rowsFrom"]?["value"], parameters["searchParam"], parameters["versionAs"] }.Select(JsonText.Str).OfType<string>())
            .Concat((parameters["rowsFrom"]?["with"] as JsonObject ?? []).Select(c => c.Key))
            .Append(parameters["tree"] is null ? "" : "treeLabel")
            .Concat(RecordWholeList.Added(parameters.ToDictionary(p => p.Key, p => p.Value is null ? null : JsonText.Str(p.Value) ?? p.Value.ToJsonString())))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static Dictionary<string, HashSet<string>> Sources()
        => ShippedDefinitions.All("data-source").Where(d => JsonText.Str(d.Payload["provider"]) == "record" && d.Payload["parameters"]?["fields"] is JsonArray)
            .ToDictionary(d => d.Key, d => Given((JsonObject)d.Payload["parameters"]!));

    [Fact]
    public void Every_column_a_page_shows_is_given_by_its_source()
    {
        var sources = Sources();
        var parts = ShippedDefinitions.All("page").SelectMany(p => Parts(p.Key, p.Payload)).Where(p => sources.ContainsKey(p.Source)).ToList();
        Assert.True(parts.Count > 150, $"{parts.Count} parts over {sources.Count} sources");
        var empty = parts.SelectMany(p => p.Shown.Where(c => c != "id" && !sources[p.Source].Contains(c)).Select(c => $"{p.Page}: {c} of {p.Source}")).Distinct().Order(StringComparer.Ordinal).ToList();
        Assert.True(empty.Count == 0, string.Join("\n", empty));
    }

    /// <summary>What a form asks anew each time: the completion of a work order (its save keeps the old failure texts when they are left empty) and a choice that is no field of the record.</summary>
    private static readonly string[] AskedAnew = ["work-order-complete", "pc-request-edit: submitAfterSave",
        "vendor-qualification: newStatus", "vendor-qualification: reason",   // each qualification is a decision of its own, with its reason
        "eng-doc-submit", "vdr-submit-review"];   // a new round: only the reviewers of the last one are proposed

    /// <summary>The fields that hold the record's own id: the address gives them and a step of the save names them (<c>"id": "field:jobPlanId"</c>).</summary>
    private static IEnumerable<string> OwnId(JsonNode? node) => node switch
    {
        JsonObject o => (JsonText.Str(o["id"]) is { } id && id.StartsWith("field:", StringComparison.Ordinal) ? [id[6..]] : Array.Empty<string>()).Concat(o.SelectMany(p => OwnId(p.Value))),
        JsonArray a => a.SelectMany(OwnId),
        _ => [],
    };

    /// <summary>A hidden field that must be there comes with the address of the form; one shown only while there is no record is asked for a new one.</summary>
    private static bool FromTheAddress(JsonNode field) => (bool?)field["hidden"] == true && (bool?)field["required"] == true || JsonText.Str(field["visible"]) == "isEmpty(values.id)";

    /// <summary>A field the form shows and does not load is empty on the screen, and the save would write that emptiness over the stored value.</summary>
    [Fact]
    public void Every_field_of_an_edit_form_is_loaded_with_the_record()
    {
        var sources = Sources();
        var forms = ShippedDefinitions.All("form").SelectMany(f => (f.Payload["modes"] as JsonObject ?? []).Select(m => m.Value as JsonObject).Prepend(f.Payload)
            .Select(mode => (f.Key, f.Payload, Mode: mode, Source: JsonText.Str(mode?["load"]?["source"])))).Where(f => f.Source is not null && sources.ContainsKey(f.Source)).ToList();
        Assert.True(forms.Count > 10, forms.Count.ToString());
        var empty = from form in forms
                    let save = JsonText.Str(form.Mode!["actionKey"]) ?? JsonText.Str(form.Payload["actionKey"])
                    let own = OwnId(save is null ? null : ShippedDefinitions.Payload("action", save)).Append("id").ToHashSet(StringComparer.Ordinal)
                    let taken = (form.Mode!["fields"] as JsonObject ?? []).Where(f => f.Value is null).Select(f => f.Key).ToHashSet()   // the mode leaves the field out
                    from field in (form.Payload["fields"] as JsonArray ?? []).OfType<JsonObject>()
                    let name = JsonText.Str(field["name"])
                    where name is not null && !taken.Contains(name) && !own.Contains(name) && !AskedAnew.Contains(form.Key) && !AskedAnew.Contains($"{form.Key}: {name}") && !sources[form.Source!].Contains(name) && field["value"] is null && !FromTheAddress(field) && JsonText.Str(field["kind"]) is not ("file" or "password")
                    select $"{form.Key}: {name} of {form.Source}";
        Assert.True(!empty.Any(), string.Join("\n", empty.Distinct().Order(StringComparer.Ordinal)));
    }
}
