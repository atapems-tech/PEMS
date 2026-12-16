using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1302 (A13 rest, for E2 IB5): the derived model form carries file and reference fields; a file is stored by file.upload with the field's settings. Synthetic data only.</summary>
public sealed class ModelFormInputsTests
{
    private const string Attachment = """
        { "fields": [
            { "slug": "name", "type": "text", "maxLength": 100, "title": { "fa": "نام", "en": "Name" } },
            { "slug": "document", "type": "file", "profile": "pdf", "maxFileMb": 20, "required": true, "title": { "fa": "سند", "en": "Document" } },
            { "slug": "owner", "type": "reference", "targets": ["desk.ticket"], "title": { "fa": "مالک", "en": "Owner" } } ] }
        """;

    private static ModelInfo Info() => ModelInfo.From(new PublishedDefinition(SlugKinds.Model, "docs.attachment", "core", 1, Attachment, "h", """{ "fa": "پیوست", "en": "Attachment" }"""))!;

    [Fact]
    public void The_derived_form_carries_the_file_and_the_hidden_owner()
    {
        var fields = ModelDefaults.Form(Info())["fields"]!.AsArray();
        var file = fields.Single(f => (string?)f!["name"] == "document")!;
        Assert.Equal("file", (string?)file["kind"]);
        var owner = fields.Single(f => (string?)f!["name"] == "owner")!;
        Assert.Equal(("text", true), ((string?)owner["kind"], (bool?)owner["hidden"]));
        // the save maps both, so the record engine stores the file and checks the owner
        var map = ModelDefaults.SaveAction(Info())["parameters"]!["map"]!.AsObject();
        Assert.Equal(("document", "owner"), ((string?)map["document"], (string?)map["owner"]));
    }

    [Fact]
    public void A_file_is_uploaded_with_the_field_settings_and_is_required_only_on_create()
    {
        var type = ModelRecords.Parse("docs", "attachment", Attachment);
        var create = RecordFormInputs.UploadParameters(type, type.Field("document")!, "document", update: false);
        Assert.Equal(("document", "pdf", "m/docs/attachment", 20, true),
            ((string?)create["field"], (string?)create["profile"], (string?)create["folder"], (int?)create["maxFileMb"], (bool?)create["required"]));
        Assert.False((bool?)RecordFormInputs.UploadParameters(type, type.Field("document")!, "document", update: true)["required"]);
    }

    [Fact]
    public void A_preset_owner_is_a_reference_value_of_a_listed_target()
    {
        var owner = ModelRecords.Parse("docs", "attachment", Attachment).Field("owner")!;
        Assert.Equal("desk.ticket/5", RecordValues.Convert(owner, "desk.ticket/5", null));
        Assert.Equal("NotConvertible", RecordValues.Convert(owner, "hr.person/5", null)?.GetType().Name); // EntityJson is internal (pitfall 25)
    }
}
