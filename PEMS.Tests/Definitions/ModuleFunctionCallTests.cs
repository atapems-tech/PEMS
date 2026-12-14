using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1321 (W1-S): the shapes the area conversion adds are accepted by the definition checks (function.call, the computed-options provider, a form loaded from a named query), and every
/// shipped definition that calls a function or reads a query names one the home registers, with the permission its code declares (pitfall 33). No database: names and checks only.
/// </summary>
public sealed class ModuleFunctionCallTests
{
    private static readonly IServiceScopeFactory NoScope = new ServiceCollection().BuildServiceProvider().GetRequiredService<IServiceScopeFactory>();

    private static IReadOnlyList<INamedQuery> Queries()
        => [.. EngineRegistrations.ModuleQueryTypes(typeof(EngineRegistrations).Assembly, EngineRegistrations.FunctionNamespace).Select(t => (INamedQuery)Activator.CreateInstance(t)!)];

    private static IReadOnlyList<INamedFunction> Functions()
        => [.. EngineRegistrations.ModuleFunctionTypes(typeof(EngineRegistrations).Assembly, EngineRegistrations.FunctionNamespace).Select(t => (INamedFunction)Activator.CreateInstance(t)!)];

    [Fact]
    public void Function_call_accepts_a_function_with_field_literal_and_context_arguments_and_a_guard()
    {
        var action = new FunctionCallAction(NoScope);
        var ok = JsonNode.Parse("""{"function":"shop.post","args":{"qty":"field:qty","movement":"literal:receive","ip":"context:ip"},"guard":{"resource":"Shop","action":"Approve","resourceId":"field:id","mode":"strict"}}""")!.AsObject();
        Assert.Empty(action.ValidateParameters(ok));
        Assert.NotEmpty(action.ValidateParameters(JsonNode.Parse("""{"args":{"qty":"field:qty"}}""")!.AsObject()));
        Assert.NotEmpty(action.ValidateParameters(JsonNode.Parse("""{"function":"shop.post","args":{"qty":"query:qty"}}""")!.AsObject()));
    }

    [Fact]
    public void A_form_may_load_its_values_from_a_named_query_but_not_with_a_model_too()
    {
        var kind = new FormDefinitionKind();
        var limits = new DefinitionLimits();
        // train 7: a form the kind can read (fields have a label and a kind), so the load is what the check looks at
        const string Fields = """ "id":"shop-order","title":{"en":"Order","fa":"سفارش"},"submitLabel":{"en":"Save","fa":"ذخیره"},"fields":[{"name":"id","label":{"en":"Id","fa":"شناسه"}}] """;
        Assert.Empty(kind.Validate("{" + Fields + """, "load":{"query":"shop.order","args":{"id":"param:id"}}}""", limits));
        Assert.Contains(kind.Validate("{" + Fields + """, "load":{"query":"shop.order","model":"Shop","action":"One"}}""", limits), e => e.Pointer == "/load/query");
    }

    [Fact]
    public void Every_shipped_function_call_and_computed_source_names_a_registered_function_or_query()
    {
        var functions = Functions().Select(f => f.Name).ToHashSet(StringComparer.Ordinal);
        var queries = Queries().ToDictionary(q => q.Name, StringComparer.Ordinal);
        var options = new ComputedOptionsProvider(NoScope, queries.Values);
        var unknown = new List<string>();
        foreach (var file in Directory.GetFiles(ShippedFolder(), "*.json", SearchOption.AllDirectories))
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            foreach (var member in Members(doc.RootElement))
            {
                if (member.TryGetProperty("handler", out var h) && h.GetString() == "function.call")
                {
                    var name = member.GetProperty("parameters").GetProperty("function").GetString()!;
                    if (!functions.Contains(name)) unknown.Add(Path.GetFileName(file) + ": function " + name);
                }
                if (member.TryGetProperty("provider", out var p) && p.GetString() is "computed" or "computed-options")
                {
                    var name = member.GetProperty("parameters").GetProperty("query").GetString()!;
                    if (!queries.ContainsKey(name)) unknown.Add(Path.GetFileName(file) + ": query " + name);
                    if (p.GetString() == "computed-options")
                        Assert.Empty(options.ValidateParameters(JsonNode.Parse(member.GetProperty("parameters").GetRawText())!.AsObject()));
                }
                if (member.TryGetProperty("load", out var load) && load.ValueKind == JsonValueKind.Object && load.TryGetProperty("query", out var q) && !queries.ContainsKey(q.GetString()!))
                    unknown.Add(Path.GetFileName(file) + ": load " + q.GetString());
            }
        }
        Assert.Empty(unknown);
    }

    [Fact]
    public void Each_function_and_query_of_the_home_declares_its_permission_in_code()
    {
        Assert.All(Functions(), f => Assert.IsAssignableFrom<ICodePermission>(f));
        Assert.All(Queries(), q => Assert.IsAssignableFrom<ICodePermission>(q));
        var post = Assert.IsAssignableFrom<ICodePermission>(Functions().Single(f => f.Name == "warehouse.post-inventory"));
        Assert.Equal("MaterialItem.Create", post.Permission(new Dictionary<string, object?> { ["movement"] = "receive" }));
        Assert.Equal("MaterialItem.Edit", post.Permission(new Dictionary<string, object?> { ["movement"] = "adjust" }));
        Assert.Equal("MaterialItem.Edit", post.Permission(new Dictionary<string, object?> { ["movement"] = "transfer" }));
    }

    [Fact]
    public void A_missing_or_unfit_argument_is_refused_with_the_words_of_the_old_operation()
    {
        var input = new Dictionary<string, object?> { ["id"] = "", ["qty"] = "x", ["note"] = null, ["flag"] = null };
        Assert.True(Assert.Throws<NamedArgException>(() => NamedArgs.Get<int>(input, "id")).Missing);
        Assert.False(Assert.Throws<NamedArgException>(() => NamedArgs.Get<decimal>(input, "qty")).Missing);
        Assert.Null(NamedArgs.Get<string?>(input, "note"));
        Assert.False(NamedArgs.Get<bool>(input, "flag"));
        Assert.Null(NamedArgs.Get<int?>(input, "id", null));
    }

    private static IEnumerable<JsonElement> Members(JsonElement container)
    {
        if (!container.TryGetProperty("payload", out var payload) || payload.ValueKind != JsonValueKind.Object) yield break;
        foreach (var section in payload.EnumerateObject())
        {
            if (section.Value.ValueKind != JsonValueKind.Object) continue;
            foreach (var member in section.Value.EnumerateObject())
                if (member.Value.ValueKind == JsonValueKind.Object && member.Value.TryGetProperty("payload", out var p) && p.ValueKind == JsonValueKind.Object)
                    yield return p;
        }
    }

    private static string ShippedFolder()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "PEMS.Persistence", "Definitions", "System"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "PEMS.Persistence", "Definitions", "System");
    }
}
