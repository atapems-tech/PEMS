using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Services;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1201: the operations of the generic definition editor over the real definition service and workbench (in-memory database): the draft as JSON, a value at a pointer, a single value set by
/// its type, a fa/en text set in one step, reset to shipped, and the rows of the difference from the shipped version. Synthetic definitions only.
/// </summary>
public sealed class DefinitionEditorOperationsTests
{
    private const string User = "tester";
    private const string Reference = "core:form:editor.form";

    private static async Task<(DefinitionDesigner Designer, DefinitionWorkbench Workbench, DefinitionService Service, int Id)> WorldAsync()
    {
        var w = new DefinitionTestWorld();
        var (service, _, db) = w.NewService();
        var id = await DefinitionTestWorld.PublishAsync(service, DefinitionTestWorld.CreateForm("editor.form"), User);
        Assert.True((await service.CreateDraftAsync(id, null, (await service.GetAsync(id)).Value!.Summary.Revision, User)).Success);
        var workbench = new DefinitionWorkbench(service, new DefinitionImpactService(db, []));
        return (new DefinitionDesigner(service, new NoTypeChanges()), workbench, service, id);
    }

    /// <summary>The form in the open draft of its screen.</summary>
    private static async Task<JsonObject> DraftAsync(DefinitionService service, int id)
        => (JsonObject)JsonNode.Parse((await service.GetDraftAsync(id)).Value!.PayloadJson)!["forms"]!["editor.form"]!["payload"]!;

    [Fact]
    public async Task The_draft_is_read_as_indented_json_and_the_published_version_when_there_is_no_draft()
    {
        var (_, workbench, service, id) = await WorldAsync();
        var row = Assert.Single(await workbench.DraftAsync(Reference));
        Assert.Equal((Reference, "form", "editor.form", "core", true), (row.Ref, row.Kind, row.Key, row.AppKey, row.IsDraft));
        Assert.Contains("\n", row.Payload);
        Assert.Contains("مورد", row.Payload);                                                       // Persian stays readable, not \u escapes
        Assert.Equal((await DraftAsync(service, id)).ToJsonString(), JsonNode.Parse(row.Payload)!.ToJsonString());

        Assert.True((await workbench.PublishAsync(Reference, User)).Success);
        Assert.False(Assert.Single(await workbench.DraftAsync(Reference)).IsDraft);
        Assert.Empty(await workbench.DraftAsync("core:form:missing"));
        Assert.Empty(await workbench.DraftAsync("bad reference"));
    }

    [Fact]
    public async Task A_value_is_read_with_its_type_its_text_and_both_languages()
    {
        var (designer, _, _, _) = await WorldAsync();
        var label = Assert.Single(await designer.ValueAsync(Reference, "/fields/0/label"));
        Assert.Equal((DefinitionValueTypes.Texts, "Tag", "تگ", "/fields/0"), (label.Type, label.TextEn, label.TextFa, label.Back));
        var name = Assert.Single(await designer.ValueAsync(Reference, "/fields/0/name"));
        Assert.Equal((DefinitionValueTypes.Text, "tag", "\"tag\""), (name.Type, name.Text, name.Value));
        var missing = Assert.Single(await designer.ValueAsync(Reference, "/fields/0/helpText"));
        Assert.Equal((DefinitionValueTypes.Empty, ""), (missing.Type, missing.Value));
    }

    [Fact]
    public async Task A_text_is_set_in_both_languages_at_once_and_other_languages_are_kept()
    {
        var (designer, _, service, id) = await WorldAsync();
        Assert.True((await designer.SetValueAsync(Reference, "/fields/0/label/de", "\"Etikett\"", User)).Success);
        var done = await designer.SetTextAsync(Reference, "/fields/0/label", " Tag number ", "شماره تگ", User);
        Assert.True(done.Success, done.Error);
        var label = (JsonObject)((JsonArray)(await DraftAsync(service, id))["fields"]!)[0]!["label"]!;
        Assert.Equal(("Tag number", "شماره تگ", "Etikett"), ((string)label["en"]!, (string)label["fa"]!, (string)label["de"]!));

        Assert.True((await designer.SetTextAsync(Reference, "/fields/0/helpText", "Help", "راهنما", User)).Success);   // a new text where there was none
        Assert.Equal("راهنما", (string)((JsonArray)(await DraftAsync(service, id))["fields"]!)[0]!["helpText"]!["fa"]!);

        var before = (await service.GetDraftAsync(id)).Value!.PayloadJson;
        var refused = await designer.SetTextAsync(Reference, "/fields/0/label", "Only English", " ", User);
        Assert.False(refused.Success);
        Assert.Contains("both English and Persian", refused.Error);
        Assert.Equal(before, (await service.GetDraftAsync(id)).Value!.PayloadJson);
    }

    [Theory]
    [InlineData("number", "2", "2")]
    [InlineData("number", "2.5", "2.5")]
    [InlineData("yes-no", "Yes", "true")]
    [InlineData("yes-no", "0", "false")]
    [InlineData("text", "12", "\"12\"")]
    public async Task A_single_value_is_written_by_its_type_without_json(string type, string value, string json)
    {
        var (designer, _, service, id) = await WorldAsync();
        var done = await designer.SetScalarAsync(Reference, "/columns", value, type, User);
        Assert.True(done.Success, done.Error);
        Assert.Equal(json, (await DraftAsync(service, id))["columns"]!.ToJsonString());
    }

    [Theory]
    [InlineData("number", "two", "not a number")]
    [InlineData("yes-no", "maybe", "not yes or no")]
    [InlineData("colour", "red", "text, number, yes-no or empty")]
    public async Task A_value_that_does_not_fit_its_type_is_refused(string type, string value, string reason)
    {
        var (designer, _, service, id) = await WorldAsync();
        var before = (await service.GetDraftAsync(id)).Value!.PayloadJson;
        var result = await designer.SetScalarAsync(Reference, "/columns", value, type, User);
        Assert.False(result.Success);
        Assert.Contains(reason, result.Error);
        Assert.Equal(before, (await service.GetDraftAsync(id)).Value!.PayloadJson);
    }

    [Fact]
    public async Task Empty_removes_the_property_and_a_row_of_the_root_is_removed_by_its_row_id()
    {
        var (designer, _, service, id) = await WorldAsync();
        Assert.True((await designer.SetScalarAsync(Reference, "/columns", "2", "number", User)).Success);
        Assert.True((await designer.SetScalarAsync(Reference, "/columns", null, "empty", User)).Success);
        Assert.False((await DraftAsync(service, id)).ContainsKey("columns"));

        Assert.True((await designer.RemoveRowAsync(Reference + "|/|submitLabel", User)).Success);     // the root's rows ("/") were "//submitLabel" before
        Assert.False((await DraftAsync(service, id)).ContainsKey("submitLabel"));
    }

    [Fact]
    public async Task A_definition_the_product_does_not_ship_cannot_be_reset_to_shipped()
    {
        var (_, workbench, _, _) = await WorldAsync();
        Assert.True((await workbench.PublishAsync(Reference, User)).Success);
        Assert.False((await workbench.ResetToShippedAsync(Reference, User)).Success);
        Assert.False((await workbench.ResetToShippedAsync("core:form:missing", User)).Success);
    }

    [Fact]
    public void The_difference_from_shipped_is_one_row_per_pointer_with_the_state_of_the_definition()
    {
        var upstream = new DefinitionUpstream(true, true, 3, 2, 5,
            [new DefinitionDiffEntry("/fields/0/label/en", "changed", "\"Tag no.\"", "\"Tag\""), new DefinitionDiffEntry("/columns", "added", "2", null)], false);
        var rows = DefinitionUpstreamGridProvider.Rows("core:form:x", upstream).Cast<Dictionary<string, object?>>().ToList();
        Assert.Equal(2, rows.Count);
        Assert.Equal(("/fields/0/label/en", "changed", "\"Tag no.\"", "\"Tag\""), ((string)rows[0]["pointer"]!, (string)rows[0]["change"]!, (string)rows[0]["published"]!, (string)rows[0]["shipped"]!));
        Assert.Equal((true, true, (int?)3, (int?)5), ((bool)rows[0]["customized"]!, (bool)rows[0]["upstreamChanged"]!, (int?)rows[0]["shippedVersion"], (int?)rows[0]["publishedVersion"]));
        Assert.Equal("", rows[1]["shipped"]);
        Assert.Equal("/p/definition-editor?ref=core%3Aform%3Ax&pointer=%2Ffields%2F0%2Flabel", rows[0]["openUrl"]);
    }

    [Theory]
    [InlineData("Designer", "Value", "Definitions.View")]
    [InlineData("Designer", "SetScalar", "Definitions.Edit")]
    [InlineData("Designer", "SetText", "Definitions.Edit")]
    [InlineData("Definition", "Draft", "Definitions.View")]
    [InlineData("Definition", "ResetToShipped", "Definitions.Approve")]
    public void Each_editor_operation_is_in_the_catalog_with_its_permission(string model, string action, string permission)
    {
        var operation = OperationCatalog.Scan(typeof(PEMS.Application.Common.PemsOperationAttribute).Assembly).Get(model, action);
        Assert.NotNull(operation);
        Assert.Equal(permission, operation!.Permission);
    }
}
