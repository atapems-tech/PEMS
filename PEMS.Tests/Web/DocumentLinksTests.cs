using System.Reflection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Domain.Entities;
using PEMS.Tests.TestSupport;
using PEMS.Web.Controllers;
using PEMS.Web.Helpers;

namespace PEMS.Tests.Web;

/// <summary>
/// SCRUM-538: a related document (Letter, MOC, Technical Query) can be any document type; the link always went to the
/// engineering document page, so a VDR document gave 404. DocumentRegister/Open chooses the page by the type.
/// </summary>
public class DocumentLinksTests
{
    [Fact]
    public void EachDocumentType_OpensItsOwnDetailsPage()
    {
        var targets = Shipped();
        Assert.Equal("/EngineeringDocuments/Details/4", DocumentLinks.Target(new EngineeringDocument { DocumentId = 4 }, targets));
        Assert.Equal("/VDR/Details/6", DocumentLinks.Target(new Document { DocumentId = 6, DocumentKind = "Vendor" }, targets));   // SCRUM-1250 (wave 2g): the vendor document is no entity any more, it is found by its kind
        Assert.Null(DocumentLinks.Target(new Document { DocumentId = 6, DocumentKind = "Unknown" }, targets));
        Assert.Equal("/Contract/Details/12", DocumentLinks.Target(new ContractDocument { DocumentId = 7, ContractId = 12 }, targets));
        Assert.Equal("/WorkOrder/Details/30", DocumentLinks.Target(new MaintenanceDocument { DocumentId = 8, EquipmentId = 21, WorkOrderId = 30 }, targets));
        Assert.Equal("/Equipment/Details/21", DocumentLinks.Target(new MaintenanceDocument { DocumentId = 9, EquipmentId = 21 }, targets));
        Assert.Null(DocumentLinks.Target(null, targets));
        Assert.Null(DocumentLinks.Target(new EngineeringDocument { DocumentId = 4 }, null));   // no registry, no guessed link
        Assert.Null(DocumentLinks.Target(new EngineeringDocument { DocumentId = 4 }, new Dictionary<string, System.Text.Json.Nodes.JsonNode>()));
    }

    [Fact]
    public void An_entry_may_name_a_model_page_and_a_when_property_skips_an_entry_without_a_value()
    {
        var targets = new Dictionary<string, System.Text.Json.Nodes.JsonNode>
        {
            ["kind:Vendor"] = System.Text.Json.Nodes.JsonNode.Parse("""{ "model": "vdr.item" }""")!,
            ["ContractDocument"] = System.Text.Json.Nodes.JsonNode.Parse("""[ { "address": "/a/{id}", "id": "ContractId", "when": "MissingProperty" }, { "address": "/b/{id}" } ]""")!,
        };
        Assert.Equal("/vdr/item/6", DocumentLinks.Target(new Document { DocumentId = 6, DocumentKind = "Vendor" }, targets));
        Assert.Equal("/b/7", DocumentLinks.Target(new ContractDocument { DocumentId = 7, ContractId = 12 }, targets));
    }

    private static IReadOnlyDictionary<string, System.Text.Json.Nodes.JsonNode> Shipped()
        => ModelLinksOf("documents.item").Concat(ModelLinksOf("vdr.item"))   // SCRUM-1250 (wave 3, E6): the models hold the page of their records, the module settings the types no model holds yet
            .Concat(PEMS.Tests.TestSupport.ShippedDefinitions.Payload("module", "core")["settings"]!["documentTargets"]!.AsObject().Select(p => KeyValuePair.Create(p.Key, p.Value!)))
            .ToDictionary(p => p.Key, p => p.Value);

    private static IEnumerable<KeyValuePair<string, System.Text.Json.Nodes.JsonNode>> ModelLinksOf(string model)
        => PEMS.Tests.TestSupport.ShippedDefinitions.Payload("model", model)["link"]!.AsObject().Select(p => KeyValuePair.Create(p.Key, p.Value!));

    [Fact]
    public void A_type_of_the_registry_that_names_no_document_type_of_the_product_is_a_typing_mistake()
    {
        var known = typeof(Document).Assembly.GetTypes().Where(t => typeof(Document).IsAssignableFrom(t)).Select(t => t.Name).ToHashSet();
        foreach (var type in Shipped().Keys.Where(k => !k.StartsWith("kind:", StringComparison.Ordinal))) Assert.Contains(type, known);
        Assert.Contains("kind:Vendor", Shipped().Keys);   // the vendor documents have no entity: their page is found by the kind
    }

    [Fact]
    public async Task Open_RedirectsByTheStoredType_AndIsNotFoundForAnUnknownId()
    {
        using var db = PemsDbContextFactory.CreateInMemory("doclinks_" + Guid.NewGuid().ToString("N"));
        db.Add(new Document { DocumentId = 6, DocumentNo = "QPC-IN-DS-003", DocumentKind = "Vendor" });
        db.Add(new EngineeringDocument { DocumentId = 1, DocumentNo = "PEMS-001-PR-DWG-0001" });
        await db.SaveChangesAsync();

        PEMS.Application.Definitions.IDefinitionStore store = new PEMS.Tests.TestSupport.StubDefinitionStore(
            new PEMS.Application.Definitions.PublishedDefinition("module", "core", "core", 1, PEMS.Tests.TestSupport.ShippedDefinitions.Payload("module", "core").ToJsonString(), "h"),
            new PEMS.Application.Definitions.PublishedDefinition("model", "documents.item", "core", 1, PEMS.Tests.TestSupport.ShippedDefinitions.Payload("model", "documents.item").ToJsonString(), "h2"),
            new PEMS.Application.Definitions.PublishedDefinition("model", "vdr.item", "core", 1, PEMS.Tests.TestSupport.ShippedDefinitions.Payload("model", "vdr.item").ToJsonString(), "h3"));
        // GET /x/document-open: the shipped definition over the provider link-to (SCRUM-1087)
        var services = new ServiceCollection().AddSingleton<PEMS.Web.Definitions.ILinkTarget, DocumentLinkTarget>().AddSingleton(db).AddSingleton(store).BuildServiceProvider();
        Task<string?> Open(int id) => PEMS.Web.Definitions.LinkToProvider.PathAsync(services, ShippedDefinitions.Payload("data-source", "document-open")["parameters"]!.AsObject(),
            new PEMS.Web.Definitions.DataSourceRequest("en", [], null, new Dictionary<string, string?>(), new Dictionary<string, string?> { ["id"] = id.ToString() }), CancellationToken.None);

        Assert.Equal("/VDR/Details/6", await Open(6));
        Assert.Equal("/EngineeringDocuments/Details/1", await Open(1));
        Assert.Null(await Open(999));
    }

    private static string Read(params string[] parts)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "PEMS.Web", "PEMS.Web.csproj"))) dir = dir.Parent;
        Assert.NotNull(dir);
        return File.ReadAllText(Path.Combine([dir!.FullName, .. parts]));
    }
}
