using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250 (docs-transmittal): light spec tests over the shipped definitions in place of the deleted transmittal and manufacturer data book services: the models parse, the flows
/// carry the steps the services had, and the screens read and write through the models. No database.
/// </summary>
public sealed class DocumentsServicesGoneShippedTests
{
    private static RecordType Type(string slug)
        => ModelRecords.Parse("documents", slug, ShippedDefinitions.Payload("model", "documents." + slug).ToJsonString());

    [Theory]
    [InlineData("mdb")]
    [InlineData("mdb-document")]
    [InlineData("transmittal")]
    [InlineData("transmittal-item")]
    [InlineData("transmittal-recipient")]
    public void The_models_parse_with_their_table(string slug)
        => Assert.NotEmpty(Type(slug).Fields);

    [Fact]
    public void The_two_services_are_gone_and_the_one_write_left_has_its_own_interface()
    {
        var web = typeof(PEMS.Web.Functions.Documents.DocumentPagesFunctions).Assembly;
        Assert.Null(web.GetType("PEMS.Web.Functions.Documents.ManufacturerDataBookService"));
        Assert.Equal(new[] { "CreateAsync" }, typeof(PEMS.Application.Interfaces.ITransmittalService).GetMethods().Select(m => m.Name).ToArray());
    }

    [Fact]
    public void The_transmittal_flow_sends_with_the_response_due_date_and_reissues_by_cloning_with_its_documents_and_recipients()
    {
        var flow = ShippedDefinitions.Load("workflow", "documents.transmittal")["payload"]!;
        var transitions = flow["transitions"]!.AsArray().ToDictionary(t => t!["slug"]!.GetValue<string>(), t => t!.AsObject());

        Assert.Equal(new[] { "send", "acknowledge", "cancel", "reissue" }, transitions.Keys.ToArray());
        Assert.Equal("draft", transitions["send"]["from"]![0]!.GetValue<string>());
        Assert.Contains("addWorkingDays", transitions["send"]["effects"]!.ToJsonString());
        var clone = transitions["reissue"]["effects"]![0]!;
        Assert.Equal("clone-record", clone["kind"]!.GetValue<string>());
        Assert.Equal("supersedes", clone["link"]!.GetValue<string>());
        Assert.Equal(2, clone["children"]!.AsArray().Count);
    }

    [Fact]
    public void The_mdb_flow_moves_planned_to_index_submitted_final_issued_and_delivered()
    {
        var flow = ShippedDefinitions.Load("workflow", "documents.mdb")["payload"]!;

        Assert.Equal(new[] { "submit-index", "issue-final", "deliver" }, flow["transitions"]!.AsArray().Select(t => t!["slug"]!.GetValue<string>()).ToArray());
        Assert.True(flow["statuses"]![0]!["initial"]!.GetValue<bool>());
    }

    [Fact]
    public void The_screens_keep_no_source_or_action_of_the_deleted_operations_and_the_models_own_them()
    {
        foreach (var key in new[] { "mdb-list", "mdb-head", "mdb-documents", "mdb-document-options-opts", "transmittal-list", "transmittal-head", "transmittal-documents-opts", "document-transmittals" })
            Assert.True(ShippedDefinitions.Exists("data-source", key), key);
        foreach (var key in new[] { "mdb-create", "mdb-add-document", "transmittal-mark-sent", "transmittal-cancel", "transmittal-reissue", "transmittal-acknowledge" })
            Assert.True(ShippedDefinitions.Exists("action", key), key);
        foreach (var screen in new[] { "mdb", "transmittals", "transmittal-details" })
        {
            var text = ShippedDefinitions.Load("page", screen).ToJsonString();
            Assert.DoesNotContain("\"model\":\"Mdb\"", text);
            Assert.DoesNotContain("\"model\":\"Transmittal\"", text);
            Assert.DoesNotContain("\"action\":\"MdbList\"", text);
        }
    }

    [Fact]
    public void The_documents_module_seeds_the_matrix_rows_the_permission_service_seeded()
    {
        var matrix = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(ShippedDefinitions.Folder, "module", "core", "documents.json")))!["payload"]!["permissions"]!["documents-defaults"]!["payload"]!["matrix"]!.AsArray();
        var modules = matrix.Select(r => r!["module"]!.GetValue<string>()).Distinct().ToHashSet();

        Assert.Equal(new[] { "DisciplineMaster", "DisciplineWorkspace", "EngineeringDocuments", "MDRImport", "OCRProcessing", "Transmittal" }, modules.OrderBy(m => m).ToArray());
        Assert.Equal(21, matrix.Count);   // 5 + 5 + 5 + 1 + 3 + 2 rows: one per role the C# seeds named
    }
}
