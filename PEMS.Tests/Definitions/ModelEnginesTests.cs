using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1260 (design §3.1, §3.1a): the record engines that served only the record types of schema mod serve a model [m].[x] too: save rules, global search, daily reminders, rollups, the
/// choices of a model as its reference data, staged import, the action conventions and createFrom. Synthetic data only.
/// </summary>
public sealed class ModelEnginesTests
{
    private const string Order = """
        { "titleField": "title",
          "fields": [
            { "slug": "title", "type": "text", "maxLength": 120, "title": { "fa": "عنوان", "en": "Title" } },
            { "slug": "due-date", "type": "date", "title": { "fa": "سررسید", "en": "Due date" } },
            { "slug": "owner", "type": "user", "title": { "fa": "مسئول", "en": "Owner" } },
            { "slug": "size", "type": "choice", "title": { "fa": "اندازه", "en": "Size" },
              "choices": [ { "slug": "small", "title": { "fa": "کوچک", "en": "Small" } }, { "slug": "large", "title": { "fa": "بزرگ", "en": "Large" } } ] },
            { "slug": "identity-key", "type": "text", "maxLength": 200, "title": { "fa": "کلید", "en": "Key" } },
            { "slug": "line-total", "type": "decimal", "title": { "fa": "جمع ردیف‌ها", "en": "Lines total" },
              "rollup": { "recordType": "shop.order-line", "parent": "order", "measure": "sum", "field": "amount" } } ],
          "rules": [ { "when": "values['due-date'] != null and values.title == ''", "message": { "fa": "عنوان لازم است.", "en": "A title is needed." }, "field": "title" } ],
          "search": { "fields": ["title"] },
          "reminders": [ { "name": "due-soon", "when": "values['due-date'] != null", "to": ["owner"], "title": { "fa": "سررسید {title}", "en": "{title} is due" },
                           "message": { "fa": "سررسید {due-date}", "en": "Due on {due-date}" } } ] }
        """;

    private const string Line = """
        { "fields": [
            { "slug": "order", "type": "lookup", "target": "shop.order", "title": { "fa": "سفارش", "en": "Order" } },
            { "slug": "amount", "type": "decimal", "title": { "fa": "مبلغ", "en": "Amount" } } ] }
        """;

    private static RecordType Model() => ModelRecords.Parse("shop", "order", Order);

    [Fact]
    public void The_model_kind_takes_rules_search_reminders_and_rollups()
    {
        Assert.Empty(new ModelDefinitionKind().Validate(Order, new DefinitionLimits()));
        var bad = Order.Replace("\"field\": \"title\" }", "\"field\": \"nope\" }", StringComparison.Ordinal);
        Assert.Contains(new ModelDefinitionKind().Validate(bad, new DefinitionLimits()), e => e.Pointer == "/rules/0/field");
        var badRollup = Order.Replace("\"type\": \"decimal\", \"title\": { \"fa\": \"جمع", "\"type\": \"text\", \"title\": { \"fa\": \"جمع", StringComparison.Ordinal);
        Assert.Contains(new ModelDefinitionKind().Validate(badRollup, new DefinitionLimits()), e => e.Pointer == "/fields/5/rollup");
    }

    [Fact]
    public void A_model_parses_its_rules_search_reminders_and_rollups_and_opens_its_detail()
    {
        var t = Model();
        Assert.Single(t.Rules!);
        Assert.Equal("/shop/order/{id}", t.Search!.Url);
        Assert.Equal("/shop/order/{id}", Assert.Single(t.Reminders!).Url);
        Assert.Equal("shop.order-line", t.Field("line-total")!.Rollup!.RecordType);
        Assert.Equal("Due on 2026-12-31", RecordReminders.Fill("Due on {due-date}", new Dictionary<string, object?> { ["due-date"] = new DateTime(2026, 12, 31) }, System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public void A_rollup_of_a_model_totals_its_child_model_by_slug()
    {
        var parent = Model();
        var child = ModelRecords.Parse("shop", "order-line", Line);
        var types = new Dictionary<string, RecordType>(StringComparer.Ordinal) { [parent.Key] = parent, [child.Key] = child };
        Assert.Empty(RecordRollups.Problems(parent, types));
        var sql = RecordRollups.RefreshSql(parent, parent.Field("line-total")!, child, [], [7], null);
        Assert.Contains("c.[order] = p.[id]", sql, StringComparison.Ordinal);
        Assert.Contains("SUM(c.[amount])", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("[Id]", sql, StringComparison.Ordinal);
        Assert.Contains("IS NULL", RecordRollups.RefreshSql(parent, parent.Field("line-total")!, child, [], null, null, onlyEmpty: true), StringComparison.Ordinal);
    }

    [Fact]
    public void A_choice_of_a_model_takes_one_of_its_choices()
    {
        var size = Model().Field("size")!;
        Assert.Equal("small", RecordValues.Convert(size, "small", null));
        Assert.Equal("NotConvertible", RecordValues.Convert(size, "huge", null)?.GetType().Name);
        Assert.Null(RecordValues.Convert(size, "", null));
        // SCRUM-1270: a value a row already holds stays valid outside the choices (a choice removed later, a customer's value list code); the other limits still hold
        Assert.Equal("huge", RecordValues.ConvertHeld(size, "huge", null));
        Assert.Equal("NotConvertible", RecordValues.ConvertHeld(size, new string('x', 101), null)?.GetType().Name);
        Assert.True(RecordWriteAction.Same("huge", "huge"));
    }

    [Fact]
    public void Staged_import_keeps_a_models_identity_key_and_respects_field_roles()
    {
        Assert.Equal("identity-key", StagedImportStageAction.IdentityField(Model()));
        var guarded = ModelRecords.Parse("shop", "price", """{ "fields": [ { "slug": "amount", "type": "decimal", "write": ["Finance"], "title": { "fa": "مبلغ", "en": "Amount" } } ] }""");
        Assert.Null(StagedImportStageAction.IdentityField(guarded));
        Assert.True(StagedImportStageAction.Locked(guarded, ["amount"], ["Staff"]));
        Assert.False(StagedImportStageAction.Locked(guarded, ["amount", null, "other"], ["Finance"]));
    }

    [Theory]
    [InlineData("shop.order.create", "shop.order", "create")]
    [InlineData("shop.order-line.toggle", "shop.order-line", "toggle")]
    [InlineData("audit-item-create", "audit-item", "create")]
    public void A_model_key_has_the_action_conventions(string key, string type, string verb)
    {
        Assert.True(ActionConventions.TryParse(key, out var t, out var v));
        Assert.Equal(type, t);
        Assert.Equal(verb, v);
    }

    [Theory]
    [InlineData("shop.create")]
    [InlineData("shop.order.save")]
    [InlineData("Shop.order.create")]
    public void Other_keys_have_no_convention(string key) => Assert.False(ActionConventions.TryParse(key, out _, out _));

    [Fact]
    public void CreateFrom_may_copy_from_a_template_model()
        => Assert.Empty(new RecordCreateFromAction(null!).ValidateParameters(JsonNode.Parse("""
            { "recordType": "shop.order-line", "parent": "order", "source": { "recordType": "shop.template-line", "order": "sort-order" }, "map": { "amount": "amount" } }
            """)!.AsObject()).Where(e => e.Pointer.StartsWith("/source", StringComparison.Ordinal) || e.Pointer == "/parent"));

    [Fact]
    public void The_derived_form_shows_a_rollup_read_only_and_never_saves_it()
    {
        var info = ModelInfo.From(new PublishedDefinition("model", "shop.order", "core", 1, Order, "h1", """{ "fa": "سفارش", "en": "Order" }"""))!;
        Assert.True((bool)ModelDefaults.FormField(info.Field("line-total")!)!["readOnly"]!);
        Assert.False(ModelDefaults.SaveAction(info)["parameters"]!["map"]!.AsObject().ContainsKey("line-total"));
    }
}
