using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1070: who may read and write the part catalogue, as the engine reads it. A model has no permission names of another kind: it opens a verb to everyone and the row access, the gate or the
/// permission of the action decides; a verb it does not open asks its own right, which no role holds. The rights are those of the deleted services. No database.
/// </summary>
public sealed class PartCatalogueAccessShippedTests
{
    private const string Admin = "PartCatalogue.Admin", Create = "PartCatalogue.Create", Any = "PartCatalogue.Create|PartCatalogue.View|PartCatalogue.Review|PartCatalogue.Approve|PartCatalogue.Admin";

    private static readonly string[] Files = Directory.EnumerateFiles(ShippedDefinitions.Folder, "*.json", SearchOption.AllDirectories)
        .Where(f => Path.GetFileName(f) is var name && (name.StartsWith("part-catalogue", StringComparison.Ordinal) || name.StartsWith("core.pc-", StringComparison.Ordinal))).ToArray();

    private static readonly string[] Models = Files.Where(f => Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(f))) == "model").Select(f => Path.GetFileNameWithoutExtension(f)).Where(k => k.StartsWith("part-catalogue.", StringComparison.Ordinal) && k != "part-catalogue.limits").Distinct().ToArray();

    private static RecordType Type(string key) => ModelRecords.Parse("part-catalogue", key["part-catalogue.".Length..], ShippedDefinitions.Payload("model", key).ToJsonString());

    private sealed class Grants(params (string Role, string Permission)[] grants) : IDefinitionAccess
    {
        public Task<bool> CanOpenAsync(string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default)
            => Task.FromResult(permission is null || grants.Any(g => g.Permission == permission && roles.Contains(g.Role)));
    }

    private static readonly IServiceProvider Services = new ServiceCollection().AddSingleton<IDefinitionAccess>(new Grants(("Keeper", Admin), ("Asker", Create))).BuildServiceProvider();

    private static async Task<string?> RowsAsync(string model, string role)
        => RecordRowAccess.Condition((await RecordAccess.RowsForAsync(Services, Type(model), null, [role], default))!, [role], "sara", _ => "@p");

    public static TheoryData<string> AdminOnly => new() { "part-catalogue.approver", "part-catalogue.commodity-responsible", "part-catalogue.responsibility", "part-catalogue.position", "part-catalogue.responsibility-position" };

    [Theory]
    [MemberData(nameof(AdminOnly))]
    public async Task An_administration_list_gives_its_rows_to_the_administrator_only(string model)
    {
        Assert.Null(Type(model).ReadPermission);
        Assert.Null(await RowsAsync(model, "Keeper"));             // every row
        Assert.Equal("1 = 0", await RowsAsync(model, "Asker"));    // none
        Assert.Equal("1 = 0", await RowsAsync(model, "Nobody"));
    }

    [Fact]
    public void The_child_rows_of_a_request_follow_the_request()
    {
        foreach (var child in new[] { "request-approval", "request-attachment", "request-attribute", "request-equipment", "request-note", "request-step" })
        {
            var access = ShippedDefinitions.Payload("model", "part-catalogue." + child)["rowAccess"]!;
            Assert.Equal("none", access["default"]!.GetValue<string>());
            Assert.Equal("request", Assert.Single(access["rules"]!.AsArray())!["from"]!.GetValue<string>());
        }
    }

    [Fact]
    public void No_model_offers_an_address_of_its_own_and_every_model_is_read_without_a_right_of_its_own()
    {
        Assert.Equal(26, Models.Length);
        foreach (var model in Models)
        {
            var off = ModelDerivedOff.Of(ShippedDefinitions.Payload("model", model).AsObject()).ToList();
            Assert.Equal(ModelDerivedOff.Verbs.Order(StringComparer.Ordinal), off.Order(StringComparer.Ordinal));   // the rows come through the sources of the module only, each with its right
            Assert.Null(Type(model).ReadPermission);
        }
    }

    [Fact]
    public void My_work_and_the_search_open_the_page_of_a_request()
        => Assert.Equal("/p/pc-request-details?id={id}", ShippedDefinitions.Payload("model", "part-catalogue.request")["detailPage"]!.GetValue<string>());

    /// <summary>The actions of a container, those its lists and forms give included.</summary>
    private static JsonObject Actions(string file)
        => ShippedDefinitions.Members(Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(file)))!, Path.GetFileNameWithoutExtension(file))["actions"] as JsonObject ?? [];

    /// <summary>The right of the model a write step asks.</summary>
    private static IEnumerable<string?> Asked(RecordType type, string handler) => handler switch
    {
        "record.create" or "record.import" => [type.CreatePermission],
        "record.save" => [type.CreatePermission, type.EditPermission],
        "record.update" or "record.number" => [type.EditPermission],
        "record.delete" => [type.DeletePermission],
        "workflow.transition" => [ModelOpenAccess.StepPermission(type, "submit")],
        _ => [],
    };

    [Fact]
    public void Every_action_names_the_right_of_the_old_service_and_no_step_asks_a_right_nobody_holds()
    {
        string[] byAnyone = ["pc-request-execute", "pc-request-retry-routing", "pc-request-add-note", "pc-request-attachment"];   // the gate, the candidates or the row access decide further
        var actions = 0;
        var problems = new List<string>();
        foreach (var file in Files)
            foreach (var (key, action) in Actions(file))
            {
                actions++;
                var payload = action!["payload"]!.AsObject();
                var right = key.StartsWith("pc-admin-", StringComparison.Ordinal) ? Admin : byAnyone.Contains(key) ? Any : Create;
                if (payload["permission"]?.GetValue<string>() != right) problems.Add($"{key} asks {payload["permission"]} and not {right}");
                var steps = payload["parameters"]?["steps"] is JsonArray list ? list.OfType<JsonObject>() : [payload];
                foreach (var step in steps)
                    if (step["parameters"]?["recordType"]?.GetValue<string>() is { } model && model.StartsWith("part-catalogue.", StringComparison.Ordinal))
                        problems.AddRange(Asked(Type(model), step["handler"]!.GetValue<string>()).OfType<string>().Select(p => $"{key} asks {p}, which no role holds"));
            }
        Assert.Equal(25, actions);
        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    [Fact]
    public void A_model_opens_only_the_verbs_an_action_of_the_module_uses()
    {
        var used = Files.SelectMany(f => Actions(f).Select(a => a.Value!["payload"]!.AsObject()))
            .SelectMany(p => p["parameters"]?["steps"] is JsonArray list ? list.OfType<JsonObject>() : [p])
            .Select(s => (Model: s["parameters"]?["recordType"]?.GetValue<string>() ?? "", Handler: s["handler"]!.GetValue<string>())).ToHashSet();
        bool Uses(string model, params string[] handlers) => handlers.Any(h => used.Contains((model, h)));
        foreach (var model in Models)
        {
            var open = Type(model).Everyone;
            if (open.Contains(ModelOpenAccess.Create)) Assert.True(Uses(model, "record.create", "record.import", "record.save"), model + " create");
            if (open.Contains(ModelOpenAccess.Edit)) Assert.True(Uses(model, "record.update", "record.number", "record.save"), model + " edit");
            if (open.Contains(ModelOpenAccess.Delete)) Assert.True(Uses(model, "record.delete"), model + " delete");
            if (open.Contains(ModelOpenAccess.Steps)) Assert.True(Uses(model, "workflow.transition"), model + " steps");
        }
    }
}
