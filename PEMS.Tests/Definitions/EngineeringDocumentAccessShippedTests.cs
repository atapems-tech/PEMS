using System.Text.Json.Nodes;
using PEMS.Application.Common;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1133: who sees and changes an engineering document, its revisions, files and letters, now that the lists, the form and the freeze are definitions. A user without the right to view all disciplines
/// finds the documents of the own disciplines and those of none, in every list, count, filter and export; every write asks the right its button had. Spec tests over the shipped definitions. No database.
/// </summary>
public sealed class EngineeringDocumentAccessShippedTests
{
    private const string AllDisciplines = "EngineeringDocuments.ViewAllDisciplines";

    /// <summary>The branch of a reader who is no employee: such a user was never narrowed to a discipline.</summary>
    internal const string NoEmployee = """{"notExists":{"model":"organization.employee","employee":"id","where":{"id":{"ne":0}}}}""";

    private static JsonObject Source(string key) => ShippedDefinitions.Payload("data-source", key);

    private static JsonObject Action(string key) => ShippedDefinitions.Payload("action", key);

    private static JsonObject[] Steps(string action) => Action(action)["parameters"]!["steps"]!.AsArray().Select(s => s!.AsObject()).ToArray();

    [Theory]
    [InlineData("eng-docs-list", "discipline", "EngineeringDocuments.View")]
    [InlineData("eng-docs-counts", "discipline", "EngineeringDocuments.View")]
    [InlineData("document-register-list", "discipline", "DocumentRegister.View")]
    [InlineData("document-register-selected", "discipline", "DocumentRegister.View")]
    [InlineData("document-register-projects", "discipline", "DocumentRegister.View")]
    [InlineData("document-register-discipline-rows", "discipline", "DocumentRegister.View")]
    [InlineData("document-register-status-rows", "discipline", "DocumentRegister.View")]
    [InlineData("eng-doc-head", "discipline", "EngineeringDocuments.View")]
    [InlineData("eng-doc-status", "discipline", "EngineeringDocuments.View")]
    [InlineData("eng-doc-revisions", "document.discipline", "EngineeringDocuments.View")]
    [InlineData("eng-doc-files", "document.discipline", "EngineeringDocuments.View")]
    [InlineData("eng-doc-preview", "document.discipline", "EngineeringDocuments.View")]
    [InlineData("eng-doc-letters", "related-document.discipline", "EngineeringDocuments.View")]
    public void A_reader_of_one_discipline_finds_its_documents_and_those_of_none(string source, string field, string permission)
    {
        Assert.Equal(permission, (string?)Source(source)["permission"]);
        var where = Source(source)["parameters"]!["where"]!.AsObject();

        var narrow = RecordWhereWhen.Apply(where, null)!;
        var all = RecordWhereWhen.Apply(where, null, new HashSet<string> { AllDisciplines })!;

        var scope = narrow["$or"]!.AsArray().Select(b => b!.AsObject()).ToArray();
        Assert.Equal([$$"""{"{{field}}":"$userDisciplines"}""", $$"""{"{{field}}":null}"""], scope.Take(2).Select(b => b.ToJsonString()));
        Assert.Equal(NoEmployee, scope[2].ToJsonString());
        Assert.Equal(3, scope.Length);
        Assert.False(all.ContainsKey("$or"));
        Assert.True((bool)narrow["is-active"]!);
    }

    /// <summary>The answers of the disciplines and the history hold what the document itself may show: with the number of another document they are empty.</summary>
    [Fact]
    public void The_answers_and_the_history_of_a_document_follow_the_document()
    {
        const string OfRecord = "\"exists\":{\"model\":\"documents.item\",\"match\":{\"id\":\"record\"},\"where\":{\"is-active\":true}}";
        const string OwnRecord = """{"exists":{"model":"documents.item","match":{"id":"record"},"where":{"discipline":"$userDisciplines"}}}""";
        const string NoneRecord = """{"exists":{"model":"documents.item","match":{"id":"record"},"where":{"discipline":null}}}""";
        foreach (var (source, active, own, none) in new[]
        {
            ("eng-doc-idc", "\"document.is-active\":true", """{"document.discipline":"$userDisciplines"}""", """{"document.discipline":null}"""),
            ("eng-doc-history-steps", OfRecord, OwnRecord, NoneRecord),
            ("eng-doc-history-answers", OfRecord, OwnRecord, NoneRecord),
        })
        {
            Assert.Equal("EngineeringDocuments.View", (string?)Source(source)["permission"]);
            var where = Source(source)["parameters"]!["where"]!.AsObject();
            var narrow = RecordWhereWhen.Apply(where, null)!;
            Assert.Equal([own, none, NoEmployee], narrow["$or"]!.AsArray().Select(b => b!.ToJsonString()));
            Assert.Contains(active, narrow.ToJsonString());
            Assert.False(RecordWhereWhen.Apply(where, null, new HashSet<string> { AllDisciplines })!.ContainsKey("$or"));
        }
    }

    [Theory]
    [InlineData("document-pending")]
    [InlineData("document-history")]
    [InlineData("document-history-steps")]
    [InlineData("document-history-old")]
    [InlineData("eng-doc-outcomes-steps")]
    public void The_approval_page_and_its_figures_ask_the_view_right(string source)
        => Assert.Equal("EngineeringDocuments.View", (string?)Source(source)["permission"]);

    [Fact]
    public void A_filter_the_reader_gives_never_replaces_the_scope()
    {
        var where = Source("document-register-list")["parameters"]!["where"]!.AsObject();
        foreach (var asked in new[] { "7", "none" })
        {
            var narrow = RecordWhereWhen.Apply(where, name => name == "discipline" ? asked : null)!;
            Assert.Contains("\"$userDisciplines\"", narrow.ToJsonString());
        }
    }

    [Theory]
    [InlineData("eng-docs-export", "eng-docs-list", "EngineeringDocuments.View")]
    [InlineData("document-register-export", "document-register-list", "DocumentRegister.View")]
    [InlineData("document-register-export-selected", "document-register-selected", "DocumentRegister.View")]
    public void An_export_reads_the_source_of_its_list_so_it_holds_no_document_the_list_does_not_show(string action, string source, string permission)
    {
        Assert.Equal("file.export", (string?)Action(action)["handler"]);
        Assert.Equal(permission, (string?)Action(action)["permission"]);
        Assert.Equal(source, (string?)Action(action)["parameters"]!["dataSource"]);
        Assert.Null(Action(action)["parameters"]!["maxRows"]);   // SCRUM-1384: every row
    }

    [Theory]
    [InlineData("eng-doc-create", "create", "EngineeringDocuments.Create")]
    [InlineData("eng-doc-edit", "edit", "EngineeringDocuments.Edit")]
    [InlineData("eng-doc-delete", "delete", "EngineeringDocuments.Delete")]
    [InlineData("eng-doc-freeze", "freeze", "EngineeringDocuments.Freeze")]
    [InlineData("eng-doc-unfreeze", "unfreeze", "EngineeringDocuments.Unfreeze")]
    [InlineData("eng-doc-create-revision", "create", "EngineeringDocuments.Create")]
    public void A_change_passes_the_gate_of_its_button_before_anything_is_written(string action, string gate, string permission)
    {
        var first = Steps(action).First(s => ((string)s["handler"]!).StartsWith("record.", StringComparison.Ordinal));

        Assert.Equal(gate, (string?)first["parameters"]!["gate"]);
        Assert.Equal(permission, (string?)ShippedDefinitions.ContainerPayload("model", "documents.item")["access"]!["gates"]![gate]!["permission"]);
    }

    [Fact]
    public void A_file_is_deleted_only_with_the_edit_right_and_only_from_the_document_it_belongs_to()
    {
        Assert.Equal("EngineeringDocuments.Edit", (string?)Action("eng-doc-delete-attachment")["permission"]);
        var steps = Steps("eng-doc-delete-attachment");
        Assert.All(steps, s => Assert.Equal("EngineeringDocuments.Edit", (string?)s["parameters"]!["permission"]));
        Assert.Equal("document", (string?)steps[0]["parameters"]!["match"]!["document"]);
        Assert.Equal("step:f.id", (string?)steps[1]["values"]!["id"]);
    }

    [Theory]
    [InlineData("documents.item")]
    [InlineData("documents.revision")]
    [InlineData("documents.idc-referral")]
    [InlineData("documents.import-step")]
    public void The_models_offer_no_read_or_change_of_their_own_and_show_rows_only_with_the_view_right(string model)
    {
        var access = ShippedDefinitions.ContainerPayload("model", model)["access"]!;

        Assert.Superset(new HashSet<string> { "read", "create", "edit", "delete", "export", "toggle", "transition" }, ModelDerivedOff.Of(access.AsObject()).ToHashSet());
        Assert.Equal("none", (string?)access["rowAccess"]!["default"]);
        Assert.Equal("EngineeringDocuments.View", (string?)Assert.Single(access["rowAccess"]!["rules"]!.AsArray())!["permission"]);
    }

    [Fact]
    public void Every_step_and_source_is_accepted_by_the_part_it_names()
    {
        var handlers = ShippedKinds.ActionHandlers().GroupBy(h => h.Key).ToDictionary(g => g.Key, g => g.First());
        foreach (var action in new[] { "eng-doc-create", "eng-doc-edit", "eng-doc-delete", "eng-doc-freeze", "eng-doc-unfreeze", "eng-doc-create-revision", "eng-doc-delete-attachment" })
        {
            Assert.Empty(ShippedKinds.StepsHandler().ValidateParameters((JsonObject)Action(action)["parameters"]!).Select(e => $"{action}{e.Pointer}: {e.Message}"));
            foreach (var step in Steps(action))
                Assert.Empty(handlers[(string)step["handler"]!].ValidateParameters(step["parameters"] as JsonObject).Select(e => $"{action}/{(string?)step["as"]}{e.Pointer}: {e.Message}"));
        }
        foreach (var source in new[] { "eng-docs-list", "document-register-list", "document-register-selected", "eng-doc-edit-row", "eng-doc-revisions", "document-revisions", "eng-doc-head", "eng-doc-status", "eng-doc-history-steps", "eng-doc-history-answers", "eng-doc-idc", "document-pending", "document-history-steps", "document-history-old", "eng-doc-outcomes-steps", "eng-doc-files", "eng-doc-preview", "eng-doc-letters", "eng-doc-incoming-letters" })
            Assert.Empty(new RecordGridProvider(null!).ValidateParameters(Source(source)["parameters"] as JsonObject).Select(e => $"{source}{e.Pointer}: {e.Message}"));
    }

    [Theory]
    [InlineData("document-revisions")]
    [InlineData("document-revisions-documents-filter")]
    public void The_revision_page_asks_the_view_right_which_its_queries_did_not(string source)
    {
        Assert.Equal("EngineeringDocuments.View", (string?)Source(source)["permission"]);
        Assert.Equal("EngineeringDocuments.View", (string?)Source(source)["parameters"]!["permission"]);
    }

    [Fact]
    public void No_operation_of_the_documents_is_left()
    {
        var operations = OperationCatalog.Scan(typeof(PemsOperationAttribute).Assembly);

        foreach (var (model, action) in new[] { ("DocumentPage", "RegisterList"), ("DocumentPage", "EngDocsList"), ("EngDocForm", "Create"), ("DocumentPage", "ReviewHead"), ("DocumentPage", "TransmittalCreate"), ("EngDocDetail", "Files"), ("EngDocDetail", "Head"), ("EngineeringDocument", "Freeze"), ("EngineeringDocument", "CreateRevision"),
            ("EngineeringDocument", "Approve"), ("DocumentWorkflow", "Approve"), ("EngineeringIntelligence", "ApproveClassification") })
            Assert.Null(operations.Get(model, action));
    }
}
