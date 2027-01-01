using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-819: what the controller authorization tests of batch 7 proved, over the shipped definitions: a write action names a permission (on the definition or on its operation), and every link points to a definition that exists.</summary>
public class DefinitionGuardTests
{
    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "PEMS.Persistence", "Definitions", "System"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "PEMS.Persistence", "Definitions", "System");
    }

    /// <summary>The page keys, with the details pages the list pages hold (SCRUM-1241: <c>{key}-details</c> is served from the details block of page <c>{key}</c>).</summary>
    private static HashSet<string> PageKeys(List<(string Kind, string Key, string Text)> all)
        => all.Where(x => x.Kind == "page").SelectMany(x => System.Text.Json.Nodes.JsonNode.Parse(x.Text)?["payload"]?["details"] is System.Text.Json.Nodes.JsonObject ? new[] { x.Key, x.Key + "-details" } : new[] { x.Key }).ToHashSet();

    private static HashSet<string> ActionKeys(List<(string Kind, string Key, string Text)> all)
        => all.Where(x => x.Kind == "action").Select(x => x.Key).ToHashSet(StringComparer.Ordinal);

    private static readonly Lazy<List<(string Kind, string Key, string Text)>> Package = new(Read);   // read once for the tests of the class

    private static List<(string Kind, string Key, string Text)> All() => Package.Value;

    private static List<(string Kind, string Key, string Text)> Read()
    {
        // SCRUM-1313: every shipped definition by kind and key, its own file or held in a container
        var list = new List<(string, string, string)>();
        foreach (var kind in PEMS.Tests.TestSupport.ShippedDefinitions.Kinds(Root()))
            foreach (var definition in PEMS.Tests.TestSupport.ShippedDefinitions.All(kind, Root()))
                list.Add((kind, definition.Key, PEMS.Tests.TestSupport.ShippedDefinitions.Text(definition)));
        return list;
    }

    private static readonly string[] Models = ["JobPlan", "Crew", "MaintenancePlan", "Contract", "Tender", "Meeting", "Inspection", "Finding", "ShiftHandover", "Permit", "WorkRequest", "TechnicalQuery"];

    [Fact]
    public void A_write_action_of_the_converted_work_areas_names_a_permission_or_its_operation_does()
    {
        var operations = OperationCatalog.Scan(typeof(PEMS.Application.Common.PemsOperationAttribute).Assembly);
        var open = new List<string>();
        foreach (var (kind, key, text) in All().Where(x => x.Kind == "action"))
        {
            var payload = JsonNode.Parse(text)!["payload"]!.AsObject();
            if ((string?)payload["handler"] != "operation.invoke") continue;
            var p = payload["parameters"]!.AsObject();
            var model = (string)p["service"]!;
            var name = model + "." + (string)p["action"]!;
            if (!Models.Contains(model)) continue;
            var op = operations.Get(model, (string)p["action"]!);
            if (op is null) { open.Add(key + ": unknown operation " + name); continue; }
            if (string.IsNullOrWhiteSpace((string?)payload["permission"]) && string.IsNullOrWhiteSpace(op.Permission) && op.Roles.Count == 0) open.Add(key + " -> " + name);
        }
        Assert.True(open.Count == 0, "Write actions with no permission signal: " + string.Join(", ", open));
    }

    /// <summary>One check for every module (SCRUM-1510): the program holds engines, and what belongs to one module stands in its definitions.</summary>
    [Fact]
    public void No_class_of_the_program_belongs_to_one_module()
        => Assert.DoesNotContain(typeof(PEMS.Web.Definitions.EngineRegistrations).Assembly.GetTypes(), t => t.Namespace?.StartsWith("PEMS.Web.Functions.", StringComparison.Ordinal) == true);

    [Fact]
    public void Every_menu_entry_that_opens_a_definition_page_points_to_a_page_that_exists()
    {
        var pages = PageKeys(All());
        var broken = new List<string>();
        foreach (var item in PEMS.Tests.TestSupport.ShippedMenu.All.Where(i => i.ExternalPath != null && i.ExternalPath.StartsWith("/p/", StringComparison.Ordinal)))
        {
            var key = item.ExternalPath!["/p/".Length..].Split('?', '/')[0];
            if (!pages.Contains(key)) broken.Add(item.Key + " -> " + item.ExternalPath);
        }
        Assert.True(broken.Count == 0, "Menu entries that point to a page that does not exist: " + string.Join(", ", broken));
    }

    [Fact]
    public void Every_link_to_a_page_form_action_or_data_source_points_to_a_definition_that_exists()
    {
        var all = All();
        var keys = new Dictionary<string, HashSet<string>>
        {
            ["/p/"] = PageKeys(all),
            ["/f/"] = all.Where(x => x.Kind == "form").Select(x => x.Key).ToHashSet(),
            ["/a/"] = ActionKeys(all),
            ["/d/"] = all.Where(x => x.Kind == "data-source").Select(x => x.Key).ToHashSet()
        };
        // SCRUM-1258: a slug key (module.model, module.model.query, module.model.save, ...) is a stored definition or one the model engine derives; the product's own store answers which
        var store = new ShippedStore(all);
        var derived = new DerivedModelStore(store);
        var standard = new ActionConventions(store);
        var kinds = new Dictionary<string, string> { ["/p/"] = "page", ["/f/"] = "form", ["/a/"] = "action", ["/d/"] = "data-source" };
        var broken = new List<string>();
        foreach (var (kind, key, text) in all)
            foreach (Match m in Regex.Matches(text, "\"(/[pfad]/)([A-Za-z0-9.-]+)"))
            {
                var (prefix, target) = (m.Groups[1].Value, m.Groups[2].Value.TrimEnd('.'));
                if (keys[prefix].Contains(target)) continue;
                if (target.Contains('.') && derived.GetPublishedAsync(kinds[prefix], target).GetAwaiter().GetResult() is not null) continue;
                if (prefix == "/a/" && standard.ResolveAsync(target, null).GetAwaiter().GetResult() is not null) continue;   // the model gives its own standard actions
                broken.Add($"{kind}/{key}: {prefix}{target}");
            }
        Assert.True(broken.Count == 0, "Links to a definition that does not exist: " + string.Join(", ", broken.Distinct()));
    }

    /// <summary>SCRUM-1469: a link with a step the workflow does not have is shown to nobody.</summary>
    [Fact]
    public void Every_step_a_link_names_is_a_step_of_the_workflow_it_reads()
    {
        List<SectionedDefinition> Held(string kind) => All().Where(x => x.Kind == kind)
            .Select(x => new SectionedDefinition(kind, x.Key, JsonNode.Parse(x.Text)!["payload"]!.ToJsonString(), null, null, null, "")).ToList();
        var (flows, pages) = (Held("flow"), Held("page").Where(p => p.PayloadJson.Contains("\"openSteps\"")).ToList());

        Assert.NotEmpty(pages);
        Assert.All(pages, page =>
        {
            Assert.Empty(StepNames.Problems([page, .. flows]).Select(e => e.Message));
            // the same page with other names is refused, so its source does name a shipped workflow
            Assert.NotEmpty(StepNames.Problems([page with { PayloadJson = page.PayloadJson.Replace("\"step\":\"", "\"step\":\"no-") }, .. flows]));
        });
    }

    /// <summary>SCRUM-1469: a file somebody uploaded to a record is kept in the record, and a page of the record gives it back.</summary>
    [Fact]
    public async Task The_file_of_a_record_is_kept_and_a_page_offers_it()
    {
        var all = All();
        var (store, shipped) = (new DerivedModelStore(new ShippedStore(all)), new DerivedModelStore(PEMS.Tests.TestSupport.ShippedFiles.Store));
        var files = all.Where(x => x.Kind == "model").SelectMany(x => (JsonNode.Parse(x.Text)!["payload"]!["fields"] as JsonArray ?? []).OfType<JsonObject>()
            .Where(f => (string?)f["type"] == RecordFiles.FileType).Select(f => (Model: x.Key, Field: (string)f["slug"]!))).ToHashSet();
        var pages = string.Join('\n', all.Where(x => x.Kind == "page").Select(x => x.Text));

        Assert.NotEmpty(files);
        foreach (var model in files.Select(f => f.Model).Distinct())
            if (await store.GetPublishedAsync("action", model + "." + RecordFiles.ActionSlug) is not null)
                Assert.Contains($"/a/{model}.file?id=", pages + (await shipped.GetPublishedAsync("page", model + ".detail"))?.PayloadJson);   // a page of its own, or that of the record

        // the write of a record stores the file of its own file field, so the key an earlier step gives would be lost
        foreach (var step in all.Where(x => x.Kind == "action").SelectMany(x => Objects(JsonNode.Parse(x.Text))))
            if (((step["parameters"] as JsonObject) ?? step) is { } written && written["map"] is JsonObject map && step["handler"]?.ToString() is "record.create" or "record.update")
                Assert.All(map.Where(m => m.Value is JsonValue && files.Contains((written["model"]?.ToString() ?? "", m.Value.ToString()))),
                    m => Assert.DoesNotContain("step:", step["values"]?[m.Key]?.ToString() ?? ""));
    }

    private static IEnumerable<JsonObject> Objects(JsonNode? node) => node switch
    {
        JsonObject o => o.SelectMany(p => Objects(p.Value)).Prepend(o),
        JsonArray a => a.SelectMany(n => Objects(n)),
        _ => [],
    };

    /// <summary>SCRUM-1469: a form that writes every field it shows onto a stored record opens with what the record holds, or a save empties the rest.</summary>
    [Theory]
    [InlineData("po-update-line", "lineId")]
    [InlineData("equipment-assign-foundation", "equipmentId")]
    [InlineData("criticality-assessment-set-scores", "id")]
    [InlineData("qc-ncr-disposition", "id")]
    [InlineData("mr-update-quotation", "mrqId")]
    [InlineData("moc-mark-documents-updated", "mocId")]
    [InlineData("team-position-update", "positionId")]
    [InlineData("pc-admin-save-responsibility", "id")]
    [InlineData("pc-admin-save-settings", null)]   // one row for the system
    [InlineData("mechanical-equipment-classify-rotating", "mechanicalEquipmentId")]   // read from the equipment: the part may not be there yet
    [InlineData("mechanical-equipment-classify-static", "mechanicalEquipmentId")]
    [InlineData("vendor-qualification", "id", "newStatus", "reason")]   // the decision itself is asked each time
    [InlineData("eng-doc-submit", "id", "comment")]
    [InlineData("vdr-submit-review", "vdrItemId", "vendorTransmittalNo", "vendorActualIssuedDate", "purposeOfIssueCode")]
    public void A_form_that_changes_a_record_opens_with_its_values(string key, string? address, params string[] asked)
    {
        var form = PEMS.Tests.TestSupport.ShippedDefinitions.Payload("form", key);
        var load = form["load"]!;
        var read = PEMS.Tests.TestSupport.ShippedDefinitions.Payload("data-source", (string)load["source"]!)["parameters"]!;
        var names = read["fields"]!.AsArray().Select(f => (string?)(f as JsonObject)?["name"] ?? f!.ToString()).Concat(read["as"]?.AsObject().Select(a => a.Key) ?? [])
            .Concat(new[] { "counts", "computed" }.SelectMany(k => read[k]?.AsArray().Select(c => (string?)c!["name"]) ?? [])).ToHashSet();

        Assert.Equal(address is null ? null : "param:" + address, (string?)load["args"]!["id"]);
        Assert.Equal(address is null ? null : "param:id", (string?)read["where"]?["id"]);
        Assert.All(form["fields"]!.AsArray().Where(f => (bool?)f!["hidden"] != true).Select(f => (string)f!["name"]!).Except(asked), name => Assert.Contains(name, names));
    }

    /// <summary>The shipped definition files as a store (payload and title of each file), for the model engine's derived definitions.</summary>
    /// <summary>The model a form or a page stands in.</summary>
    private static readonly Lazy<Dictionary<(string, string), string>> ModelOf = new(() => PEMS.Tests.TestSupport.ShippedDefinitions.All(DefinitionSections.Model)
        .SelectMany(m => DefinitionSections.Expand(DefinitionSections.Model, m.Key, PEMS.Tests.TestSupport.ShippedDefinitions.ContainerPayload(DefinitionSections.Model, m.Key))
            .Definitions.Where(d => d.Kind is "form" or "page").Select(d => (Place: (d.Kind, d.Key), Model: m.Key)))
        .DistinctBy(d => d.Place).ToDictionary(d => d.Place, d => d.Model));

    private sealed class ShippedStore(List<(string Kind, string Key, string Text)> all) : PEMS.Application.Definitions.IDefinitionStore
    {
        private readonly List<PEMS.Application.Definitions.PublishedDefinition> definitions = all.Select(x =>
        {
            var file = JsonNode.Parse(x.Text)!.AsObject();
            return new PEMS.Application.Definitions.PublishedDefinition(x.Kind, x.Key, "core", 1, file["payload"]!.ToJsonString(), x.Kind + ":" + x.Key, file["title"]?.ToJsonString()) { Model = ModelOf.Value.GetValueOrDefault((x.Kind, x.Key)) };
        }).ToList();

        public Task<PEMS.Application.Definitions.PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult(definitions.FirstOrDefault(d => d.Kind == kind && d.Key == key));

        public Task<IReadOnlyList<PEMS.Application.Definitions.PublishedDefinition>> ListPublishedAsync(string kind, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<PEMS.Application.Definitions.PublishedDefinition>>(definitions.Where(d => d.Kind == kind).ToList());
    }
}
