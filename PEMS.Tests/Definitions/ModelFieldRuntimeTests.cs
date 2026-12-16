using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Application.Grids;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1263 (follow-up of SCRUM-1259, design §3.1a): the formula of a model field is worked out by the record engine on every write, and the read and write roles of a field are enforced by the
/// engine (grids, detail, export and API read it as empty; a write that changes it is refused) and shown by the derived form (hidden, read-only). Synthetic data only.
/// </summary>
public sealed class ModelFieldRuntimeTests
{
    private const string Payload = """
        { "titleField": "title",
          "fields": [
            { "slug": "title", "type": "text", "maxLength": 120, "required": true, "title": { "fa": "عنوان", "en": "Title" } },
            { "slug": "qty", "type": "number", "title": { "fa": "تعداد", "en": "Quantity" } },
            { "slug": "unit-price", "type": "decimal", "title": { "fa": "قیمت واحد", "en": "Unit price" }, "read": ["Finance"], "write": ["Finance.Lead"] },
            { "slug": "total", "type": "decimal", "required": true, "formula": "values.qty * values['unit-price']", "title": { "fa": "جمع", "en": "Total" } } ] }
        """;

    private static RecordType Model() => ModelRecords.Parse("shop", "order-line", Payload);

    private static ModelInfo Info() => ModelInfo.From(new PublishedDefinition("model", "shop.order-line", "core", 1, Payload, "h1", """{ "fa": "ردیف سفارش", "en": "Order line" }"""))!;

    [Fact]
    public void A_formula_is_a_computed_field_and_the_roles_are_read()
    {
        var t = Model();
        Assert.Equal("values.qty * values['unit-price']", t.Field("total")!.Compute);
        Assert.Null(t.Field("qty")!.Compute);
        Assert.Equal(new[] { "Finance" }, t.Field("unit-price")!.ReadRoles);
        Assert.Equal(new[] { "Finance.Lead" }, t.Field("unit-price")!.WriteRoles);
    }

    [Fact]
    public void The_engine_works_the_formula_out_from_the_row()
    {
        var row = new Dictionary<string, object?>(StringComparer.Ordinal) { ["qty"] = 3, ["unit-price"] = 2.5m, ["total"] = 999m };
        Assert.Null(RecordComputed.Apply(Model(), row, "user1", new DateTime(2026, 12, 11)));
        Assert.Equal(7.5m, row["total"]);   // a posted value is replaced
    }

    [Fact]
    public void Field_roles_decide_who_reads_and_writes()
    {
        var price = Model().Field("unit-price")!;
        Assert.False(price.CanRead(["Staff"]));
        Assert.True(price.CanRead(["finance"]));          // roles compare without case, as the record type's roles
        Assert.False(price.CanWrite(["Finance"]));
        Assert.True(price.CanWrite(["Finance", "Finance.Lead"]));
        Assert.False(price.CanWrite(["Finance.Lead"]));   // writing needs reading
        Assert.Equal(new[] { "unit-price" }, Model().HiddenFrom(["Staff"]));
        Assert.Empty(Model().HiddenFrom(["Finance"]));
        Assert.True(Model().Field("qty")!.CanWrite([]));
    }

    private sealed class OneModel : IDefinitionStore
    {
        public Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult(kind == "model" && key == "shop.order-line" ? new PublishedDefinition(kind, key, appKey, 1, Payload, "h1") : null);
    }

    private sealed class Open : IDefinitionAccess
    {
        public Task<bool> CanOpenAsync(string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default) => Task.FromResult(true);
    }

    [Fact]
    public async Task SCRUM_1301_the_aggregate_gate_refuses_a_hidden_field_as_the_query_does()   // before a row is read
    {
        var scopes = new ServiceCollection().AddSingleton<IDefinitionStore>(new OneModel()).AddSingleton(sp => new RecordTypeRegistry(sp.GetRequiredService<IDefinitionStore>()))
            .AddSingleton<IDefinitionAccess>(new Open()).BuildServiceProvider().GetRequiredService<IServiceScopeFactory>();
        var aggregate = new RecordAggregateProvider(scopes);
        GridDataRequest Request(string role, params (string Key, string Value)[] parameters)
        {
            var p = new Dictionary<string, string?> { ["recordType"] = "shop.order-line", ["measures"] = """[{"name":"lines","fn":"count"}]""" };
            foreach (var (k, v) in parameters) p[k] = v;
            return new(GridRequest.FromQuery([]), "en", [role], "x", p);
        }
        (string, string) Sum(string field) => ("measures", $$"""[{"name":"s","fn":"sum","field":"{{field}}"}]""");
        foreach (var hidden in new[] { Sum("unit-price"), ("groupBy", "unit-price"), ("filterable", """["unit-price"]""") })
        {
            Assert.False(await aggregate.MayAsync(Request("Staff", hidden), CancellationToken.None));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => aggregate.QueryAsync(Request("Staff", hidden), CancellationToken.None));
            Assert.True(await aggregate.MayAsync(Request("Finance", hidden), CancellationToken.None));
        }
        Assert.True(await aggregate.MayAsync(Request("Staff", Sum("qty"), ("groupBy", "title")), CancellationToken.None));
    }

    [Theory]
    [InlineData(null, null, true)]
    [InlineData("", null, true)]
    [InlineData(12.5, 12.50, true)]
    [InlineData(3, 3.0, true)]
    [InlineData("a", "a", true)]
    [InlineData("a", "b", false)]
    [InlineData("a", null, false)]
    [InlineData(true, true, true)]
    public void An_unchanged_value_is_the_same(object? a, object? b, bool same)
        => Assert.Equal(same, RecordWriteAction.Same(a is double d ? (decimal)d : a, b is double e ? (decimal)e : b));

    [Fact]
    public void The_model_kind_checks_the_formula()
    {
        static IReadOnlyList<DefinitionFieldError> Check(string field) => new ModelDefinitionKind().Validate("""{ "fields": [ """ + field + """ ] }""", new DefinitionLimits());
        const string T = """ "title": { "fa": "ف", "en": "F" } """;
        Assert.Empty(Check("""{ "slug": "a", "type": "number", "formula": "1 + 2", """ + T + "}"));
        Assert.Contains(Check("""{ "slug": "a", "type": "number", "formula": "1 +", """ + T + "}"), e => e.Pointer == "/fields/0/formula");
        Assert.Contains(Check("""{ "slug": "a", "type": "lookup", "target": "m.x", "formula": "1", """ + T + "}"), e => e.Pointer == "/fields/0/formula");
        Assert.Contains(Check("""{ "slug": "a", "type": "number", "formula": "1", "default": 2, """ + T + "}"), e => e.Pointer == "/fields/0/default");
        Assert.Contains(Check("""{ "slug": "a", "type": "number", "formula": "settings.max", """ + T + "}"), e => e.Pointer == "/fields/0/settings");
        Assert.Empty(Check("""{ "slug": "a", "type": "number", "formula": "settings.max", "settings": "shop.limits", """ + T + "}"));
        Assert.Contains(Check("""{ "slug": "a", "type": "number", "settings": "shop.limits", """ + T + "}"), e => e.Pointer == "/fields/0/settings");
    }

    [Fact]
    public void The_derived_form_hides_and_locks_by_role_and_never_writes_a_formula()
    {
        var info = Info();
        var total = ModelDefaults.FormField(info.Field("total")!)!;
        Assert.True((bool)total["readOnly"]!);
        Assert.Null(total["required"]);
        var price = ModelDefaults.FormField(info.Field("unit-price")!)!;
        Assert.Equal("'Finance' in user.roles", (string?)price["visible"]);
        Assert.Equal("not ('Finance.Lead' in user.roles)", (string?)price["readOnlyWhen"]);
        Assert.True(ExpressionCompiler.TryCompile((string)price["readOnlyWhen"]!, out _, out _, ["values", "user", "request"]));
        Assert.Equal("'it\\'s' in user.roles", ModelDefaults.AnyRole(["it's"]));
        var map = ModelDefaults.SaveAction(info)["parameters"]!["map"]!.AsObject();
        Assert.False(map.ContainsKey("total"));
        Assert.True(map.ContainsKey("unit-price"));
    }

    [Fact]
    public void The_derived_detail_edits_at_the_slug_address()
    {
        var args = ModelDefaults.DetailPage(Info())["args"]!.AsObject();
        Assert.Equal("/shop/order-line/{{params.id|url}}/edit", (string?)args["editHref"]);
        Assert.False(args.ContainsKey("editUrl"));
        var expanded = ComponentTemplate.ExpandRegions(EntityDetails(), args);
        var hrefs = expanded["header"]!.AsArray().OfType<JsonObject>().Select(b => (string?)b["inputs"]?["href"]).ToList();
        Assert.Contains("/shop/order-line/{{params.id|url}}/edit", hrefs);
        Assert.DoesNotContain(hrefs, h => h is not null && h.StartsWith("/{{", StringComparison.Ordinal));   // no edit button built from an empty editUrl
    }

    private static JsonObject EntityDetails()
        => JsonNode.Parse(RegisteredDefinitions.Get("component", "entity-details")!.PayloadJson)!.AsObject();
}
