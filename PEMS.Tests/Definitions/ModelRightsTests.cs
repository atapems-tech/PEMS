using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1302 (G-CE): a model may give create and edit their own permissions; m.x.write stays the default for both. Synthetic data only.</summary>
public sealed class ModelRightsTests
{
    private const string Plain = """
        { "fields": [ { "slug": "amount", "type": "decimal", "write": ["Finance"], "title": { "fa": "مبلغ", "en": "Amount" } } ] }
        """;

    private static readonly string Split = Plain.Replace("{ \"fields\"", "{ \"rights\": [\"create\", \"edit\"], \"fields\"", StringComparison.Ordinal);

    private static ModelInfo Info(string payload) => ModelInfo.From(new PublishedDefinition(SlugKinds.Model, "shop.price", "core", 1, payload, "h", """{ "fa": "قیمت", "en": "Price" }"""))!;

    [Fact]
    public void A_model_that_declares_only_write_keeps_it_for_both()
    {
        var type = ModelRecords.Parse("shop", "price", Plain);
        Assert.Equal(("shop.price.write", "shop.price.write"), (type.CreatePermission, type.EditPermission));
        Assert.Equal(3, ModelPermissions.Of("shop.price", "Price", null, Plain).Count);
        Assert.Equal("shop.price.write", (string?)ModelDefaults.SaveAction(Info(Plain))["permission"]);
        Assert.Equal("shop.price.write", (string?)ModelDefaults.Form(Info(Plain))["permission"]);
    }

    [Fact]
    public void Split_rights_give_create_and_edit_their_own_permissions()
    {
        Assert.Empty(new ModelDefinitionKind().Validate(Split, new DefinitionLimits()));
        var type = ModelRecords.Parse("shop", "price", Split);
        Assert.Equal(("shop.price.create", "shop.price.edit"), (type.CreatePermission, type.EditPermission));
        Assert.Equal(["shop.price.read", "shop.price.write", "shop.price.delete", "shop.price.create", "shop.price.edit"], ModelPermissions.Of("shop.price", "Price", null, Split).Select(e => e.Name));
        var info = Info(Split);
        var list = ModelDefaults.ListPage(info)["args"]!;
        Assert.Equal("shop.price.create", (string?)list["newPermission"]);
        var edit = list["columns"]!.AsArray().Single(c => (string?)c!["key"] == "_actions")!["actions"]!.AsArray().Single(a => (string?)a!["key"] == "edit")!;
        Assert.Equal("shop.price.edit", (string?)edit["permission"]);
        Assert.Equal("shop.price.edit", (string?)ModelDefaults.DetailPage(info)["args"]!["editPermission"]);
        // the form and the save serve both verbs: the save checks create or edit per row
        Assert.Equal("shop.price.read", (string?)ModelDefaults.SaveAction(info)["permission"]);
        Assert.Equal("shop.price.read", (string?)ModelDefaults.Form(info)["permission"]);
    }

    [Fact]
    public void A_model_may_name_the_permissions_it_had_as_a_record_type()   // SCRUM-1420
    {
        const string payload = """
            { "permissions": { "read": "Shop.View", "create": "Shop.Add", "edit": "Shop.Admin", "delete": "Shop.Admin" },
              "fields": [ { "slug": "amount", "type": "decimal", "title": { "fa": "مبلغ", "en": "Amount" } } ] }
            """;
        Assert.Empty(new ModelDefinitionKind().Validate(payload, new DefinitionLimits()));
        var type = ModelRecords.Parse("shop", "price", payload);
        Assert.Equal(("Shop.View", "Shop.Add", "Shop.Admin", true), (type.ReadPermission, type.CreatePermission, type.EditPermission, type.StepsByRole));
        Assert.Empty(ModelPermissions.Of("shop.price", "Price", null, payload));   // no permission of its own in the matrix
        Assert.Equal(("Shop.View", "Shop.Admin"), (Info(payload).ReadPermission, Info(payload).DeletePermission));

        foreach (var wrong in new[] { payload.Replace("\"Shop.View\"", "\"view\"", StringComparison.Ordinal), payload.Replace("\"read\": \"Shop.View\", ", "", StringComparison.Ordinal),
                                      payload.Replace("{ \"permissions\"", "{ \"rights\": [\"create\"], \"permissions\"", StringComparison.Ordinal) })
            Assert.Contains(new ModelDefinitionKind().Validate(wrong, new DefinitionLimits()), e => e.Pointer == "/permissions");
    }

    [Fact]
    public void Field_write_roles_keep_working()
    {
        Assert.Equal(["Finance"], ModelRecords.Parse("shop", "price", Split).Field("amount")!.WriteRoles);
        Assert.NotNull(ModelDefaults.FormField(Info(Split).Field("amount")!)!["readOnlyWhen"]);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("[\"delete\"]")]
    [InlineData("[\"create\", \"create\"]")]
    [InlineData("\"create\"")]
    public void Bad_rights_are_refused(string rights)
    {
        var payload = Plain.Replace("{ \"fields\"", "{ \"rights\": " + rights + ", \"fields\"", StringComparison.Ordinal);
        Assert.Contains(new ModelDefinitionKind().Validate(payload, new DefinitionLimits()), e => e.Pointer == "/rights");
    }
}
