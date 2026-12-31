using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1362: the definition catalog is the one place an engine input is declared. The engines check their inputs against <c>inputs</c> of the catalog (<see cref="CatalogInputs"/>) and the
/// definition editor shows the same lines. This is the guard: every key an engine asks is declared and every declared key belongs to an engine part; every declared input is read by an
/// engine; every parameter a shipped action or data source uses is declared for its handler or provider; every line has its description in en and fa; and no allow-list of input names is
/// left in the engines beside the value lists named in <see cref="Stays"/>.
/// </summary>
public sealed partial class DefinitionCatalogInputsTests
{
    // The lists that stay in the engines: lists of VALUES an input may take (types, operators, measures, tags, folders), not of input names. "File.cs:Name".
    private static readonly HashSet<string> Stays = new(StringComparer.Ordinal)
    {
        "DefinitionEditorProviders.cs:Asked", "PageRenderer.Rights.cs:Buttons", "WhereWords.cs:Operators", "WhereWords.cs:Narrowing", "FileActions.cs:Folders", "OperationDefinitions.cs:ContextNames",
        "LayoutDefinitionPart.cs:Tags", "ModelAttachments.cs:NotLinks", "ModelDefinitionKind.cs:Types", "ModelOpenAccess.cs:None", "ModuleDataAppliers.cs:ApplierKinds",
        "ModuleDataAppliers.cs:SidebarKinds", "RecordFilter.cs:WhereOperators", "RecordAggregate.cs:Functions", "RecordAggregate.cs:Derived", "RecordRanks.cs:WhereOperators",
        "RecordReadColumns.cs:Measures", "RecordRollups.cs:Measures", "RecordShownColumns.cs:Measures", "ModelWorkflowProvider.cs:Parts", "StepsRowProvider.cs:ReadHandlers", "RowsPipelineStages.cs:Names", "RowsPipelineStages.cs:ComputeFunctions", "RowsPipelineStages.cs:MeasureFunctions",
        "RowsPipelineStages.cs:WindowFunctions", "RowsPipelineSeries.cs:Measures", "RowsPipelineBatches.cs:Each", "RowsPipelineBatches.cs:Kept",
    };

    // The one inline name pattern that stays: FileExportAction drops the paging values of a request at run time (not a check of a definition).
    private const int InlinePatternsThatStay = 1;

    private static readonly string Repo = Path.GetFullPath(Path.Combine(ShippedDefinitions.Folder, "..", "..", ".."));
    private static string Engines => Path.Combine(Repo, "PEMS.Web", "Definitions");
    private static bool HasSources => Directory.Exists(Engines);

    [GeneratedRegex(@"CatalogInputs\.Of\(""([^""]+)""\)")]
    private static partial Regex Asked();
    [GeneratedRegex(@"static\s+readonly\s+(?:HashSet<string>|IReadOnlySet<string>)\s+(\w+)")]
    private static partial Regex NamedSet();
    [GeneratedRegex(@"""([A-Za-z$][A-Za-z0-9$-]*)""")]
    private static partial Regex Quoted();
    [GeneratedRegex(@"\b[A-Z][A-Za-z0-9]*\b")]
    private static partial Regex Identifier();

    private static IEnumerable<string> SourceFiles(params string[] projects)
        => projects.Select(p => Path.Combine(Repo, p)).Where(Directory.Exists).SelectMany(d => Directory.EnumerateFiles(d, "*.cs", SearchOption.AllDirectories))
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar) && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar));

    private static JsonObject Entries => (JsonObject)DefinitionCatalog.Root["inputs"]!;

    [Fact]
    public void Every_key_an_engine_asks_is_declared_and_every_declared_key_belongs_to_an_engine_part()
    {
        if (!HasSources) return;   // the published test package has no sources; the repository run is the guard
        var sources = SourceFiles("PEMS.Web", "PEMS.Application").Select(File.ReadAllText).ToList();
        var asked = sources.SelectMany(s => Asked().Matches(s).Select(m => m.Groups[1].Value)).ToHashSet(StringComparer.Ordinal);
        Assert.True(asked.Count > 100, "The engines ask the catalog for their inputs.");
        foreach (var key in asked)
        {
            Assert.True(DefinitionCatalog.InputKeys.Contains(key), $"An engine asks for the inputs of '{key}', which the catalog does not declare.");
            Assert.Equal(key, CatalogInputs.Of(key).Key);
        }
        Assert.Throws<InvalidOperationException>(() => CatalogInputs.Of("no.such.part"));

        // a declared key is asked by an engine, or is included by one that is, or is the parameters of a handler or provider the engines register (its key is in the sources),
        // or is a union of two shapes a stored container may hold (no line of its own)
        var named = Regex.Matches(DefinitionCatalog.Root.ToJsonString(), "#/inputs/([A-Za-z0-9.:-]+)").Select(m => m.Groups[1].Value).ToHashSet(StringComparer.Ordinal);   // the shape of an input of another part
        var included = Entries.SelectMany(e => (e.Value?["include"] as JsonArray)?.Select(i => i!.ToString()) ?? []).ToHashSet(StringComparer.Ordinal);
        var registered = sources.SelectMany(s => Regex.Matches(s, @"""([a-z][A-Za-z0-9.-]*)""").Select(m => m.Groups[1].Value)).ToHashSet(StringComparer.Ordinal);
        var catalog = JsonNode.Parse(File.ReadAllText(Path.Combine(Repo, "PEMS.Application", "Definitions", "definition-catalog.json")))!["inputs"]!;   // as written, before the includes are added
        var orphans = DefinitionCatalog.InputKeys.Where(key => !asked.Contains(key) && !included.Contains(key) && !named.Contains(key)
            && !((key.StartsWith("action:", StringComparison.Ordinal) || key.StartsWith("source:", StringComparison.Ordinal)) && registered.Contains(key[7..]))
            && !(catalog[key] is JsonObject union && union["include"] is JsonArray && union["properties"] is null)).ToList();
        Assert.True(orphans.Count == 0, "The catalog declares inputs of a part no engine has: " + string.Join(", ", orphans));
    }

    [Fact]
    public void Every_declared_input_is_read_by_an_engine()
    {
        if (!HasSources) return;
        // an engine reads an input by its name (a quoted literal or a constant) or through a typed class whose property carries the name
        var sources = SourceFiles("PEMS.Web", "PEMS.Application", "PEMS.Persistence", "PEMS.Domain", "PEMS.UI", "PEMS.UI.Abstractions").Select(File.ReadAllText).ToList();
        var quoted = sources.SelectMany(s => Quoted().Matches(s).Select(m => m.Value.Trim('"'))).ToHashSet(StringComparer.Ordinal);
        var identifiers = sources.SelectMany(s => Identifier().Matches(s).Select(m => m.Value)).ToHashSet(StringComparer.Ordinal);
        var unread = new List<string>();
        foreach (var key in DefinitionCatalog.InputKeys)
            foreach (var name in CatalogInputs.Of(key))
                if (!quoted.Contains(name) && !identifiers.Contains(char.ToUpperInvariant(name[0]) + name[1..])) unread.Add($"{key}/{name}");
        Assert.True(unread.Count == 0, "The catalog declares inputs no engine reads: " + string.Join(", ", unread));
    }

    [Fact]
    public void Every_input_has_a_description_in_both_languages_and_a_known_type()
    {
        var types = new HashSet<string> { DefinitionValueTypes.Object, DefinitionValueTypes.List, DefinitionValueTypes.Text, DefinitionValueTypes.Texts, DefinitionValueTypes.Number, DefinitionValueTypes.YesNo, DefinitionValueTypes.Empty };
        Assert.True(DefinitionCatalog.InputKeys.Count > 150);
        foreach (var key in DefinitionCatalog.InputKeys)
        {
            Assert.False(string.IsNullOrWhiteSpace(DefinitionCatalog.Text(Entries[key]?["description"], "en")), $"{key}: en");
            Assert.False(string.IsNullOrWhiteSpace(DefinitionCatalog.Text(Entries[key]?["description"], "fa")), $"{key}: fa");
            foreach (var line in CatalogInputs.Of(key).Lines)
            {
                Assert.False(string.IsNullOrWhiteSpace(line.DescriptionEn), $"{key}/{line.Name}: en");
                Assert.False(string.IsNullOrWhiteSpace(line.DescriptionFa), $"{key}/{line.Name}: fa");
                Assert.NotEqual(line.DescriptionEn, line.DescriptionFa);
                Assert.Contains(line.Type, types);
            }
        }
        // an entry that includes another carries its lines once: a flow effect has its own inputs, the notify ones and the allocation ones
        var effect = CatalogInputs.Of("flow.effect");
        Assert.True(effect.Contains("kind") && effect.Contains("exceptActor") && effect.Contains("orphans"));
        Assert.Equal(effect.Count, effect.Distinct(StringComparer.Ordinal).Count());
        Assert.False(effect.Contains("Kind"));   // names are case sensitive
        Assert.Equal(new[] { "bogus" }, CatalogInputs.Of("gate").Unknown(new JsonObject { ["permission"] = "A.B", ["bogus"] = 1 }).ToArray());
    }

    [Fact]
    public void Every_parameter_a_shipped_action_or_data_source_uses_is_declared_for_its_handler_or_provider()
    {
        var undeclared = new SortedSet<string>(StringComparer.Ordinal);
        var seen = 0;
        void Walk(JsonNode? node)
        {
            switch (node)
            {
                case JsonObject o:
                    var prefix = o["handler"] is JsonValue h && h.GetValueKind() == System.Text.Json.JsonValueKind.String ? "action:" + h.GetValue<string>()
                        : o["provider"] is JsonValue p && p.GetValueKind() == System.Text.Json.JsonValueKind.String ? "source:" + p.GetValue<string>() : null;
                    if (prefix is not null)
                    {
                        seen++;
                        if (!DefinitionCatalog.InputKeys.Contains(prefix)) undeclared.Add(prefix);
                        else if (o["parameters"] is JsonObject parameters) foreach (var name in CatalogInputs.Of(prefix).Unknown(parameters)) undeclared.Add($"{prefix}/{name}");
                    }
                    // lookups as an object maps a column to a field path: a column named provider is no data provider
                    foreach (var (name, value) in o)
                        if (name != "lookups" || value is not JsonObject) Walk(value);
                    break;
                case JsonArray a:
                    foreach (var item in a) Walk(item);
                    break;
            }
        }
        foreach (var sections in ShippedDefinitions.Containers("model", "flow", "screen", "module")) Walk(sections);
        Assert.True(seen > 500, "The shipped definitions name handlers and providers.");
        Assert.True(undeclared.Count == 0, "A shipped definition uses a parameter the catalog does not declare (add its line to inputs of definition-catalog.json): " + string.Join(", ", undeclared));
    }

    [Fact]
    public void No_allow_list_of_input_names_is_left_in_the_engines()
    {
        if (!HasSources) return;
        var left = new SortedSet<string>(StringComparer.Ordinal);
        var inline = 0;
        foreach (var file in Directory.EnumerateFiles(Engines, "*.cs"))
        {
            var text = File.ReadAllText(file);
            foreach (Match m in NamedSet().Matches(text)) left.Add($"{Path.GetFileName(file)}:{m.Groups[1].Value}");
            inline += Regex.Matches(text, @"\.Key is not \(").Count;
        }
        var added = left.Except(Stays).ToList();
        Assert.True(added.Count == 0, "A list of names is back in an engine; declare the inputs in definition-catalog.json and ask CatalogInputs.Of (a list of values goes to Stays of this test): " + string.Join(", ", added));
        Assert.True(inline <= InlinePatternsThatStay, $"{inline} inline name patterns (.Key is not (...)) are in the engines; {InlinePatternsThatStay} stays. Ask CatalogInputs.Of instead.");
    }

    [Fact]
    public void An_unknown_input_is_still_refused_with_its_name()
    {
        var limits = new DefinitionLimits();
        var action = new ActionDefinitionPart([]).Validate("""{"kind":"handler","handler":"x","bogus":1}""", limits);
        Assert.Contains(action, e => e is { Code: "unknown-property", Pointer: "/bogus" } && e.Message.Contains("'bogus'", StringComparison.Ordinal));
        var source = new DataSourceDefinitionPart([]).Validate("""{"kind":"static","items":[{"value":"a","label":{"fa":"آ","en":"a"}}],"bogus":1}""", limits);
        Assert.Contains(source, e => e is { Code: "unknown-property", Pointer: "/bogus" });
        Assert.DoesNotContain(new ActionDefinitionPart([]).Validate("""{"kind":"handler","handler":"x","stepUp":{"resource":"Permit","action":"Close"},"redirectBack":true}""", limits), e => e.Code == "unknown-property");
        Assert.Contains(new ActionDefinitionPart([]).Validate("""{"kind":"handler","handler":"x","stepUp":{"resource":"Permit","action":"Close","more":1}}""", limits), e => e is { Code: "unknown-property", Pointer: "/stepUp/more" });
    }

    [Fact]
    public void The_editor_shows_the_inputs_of_the_handler_and_provider_of_the_edited_part()
    {
        IReadOnlyList<SchemaProperty> At(string kind, JsonObject document, string pointer, string culture = "en")
            => DefinitionSchemas.FromSchema(DefinitionCatalog.Root, DefinitionCatalog.SchemaFor(kind, document, stored: false), pointer, culture);

        // an action: its own properties, and under parameters the inputs of its handler with their descriptions
        var upload = new JsonObject { ["kind"] = "handler", ["handler"] = "file.upload", ["parameters"] = new JsonObject { ["field"] = "file" } };
        Assert.Equal(CatalogInputs.Of("action").ToArray(), At("action", upload, "/").Select(p => p.Name).ToArray());
        var shown = At("action", upload, "/parameters");
        Assert.Equal(CatalogInputs.Of("action:file.upload").ToArray(), shown.Select(p => p.Name).ToArray());
        Assert.All(shown, p => Assert.Equal("schema", p.Source));
        Assert.All(shown, p => Assert.False(string.IsNullOrWhiteSpace(p.Description)));
        Assert.NotEqual(shown.Single(p => p.Name == "profile").Description, At("action", upload, "/parameters", "fa").Single(p => p.Name == "profile").Description);
        // another handler shows its own inputs, not the union
        var export = new JsonObject { ["kind"] = "handler", ["handler"] = "file.export", ["parameters"] = new JsonObject() };
        Assert.Contains("dataSource", At("action", export, "/parameters").Select(p => p.Name));
        Assert.DoesNotContain("profile", At("action", export, "/parameters").Select(p => p.Name));
        Assert.Equal(new[] { "dataSource", "field", "suffix" }, At("action", new JsonObject { ["handler"] = "file.export", ["parameters"] = new JsonObject { ["fileNameFrom"] = new JsonObject() } }, "/parameters/fileNameFrom").Select(p => p.Name).ToArray());
        // the steps of action.steps: each step shows the inputs of its own handler
        var steps = new JsonObject { ["kind"] = "handler", ["handler"] = "action.steps", ["parameters"] = new JsonObject { ["steps"] = new JsonArray(
            new JsonObject { ["handler"] = "file.upload", ["parameters"] = new JsonObject() }, new JsonObject { ["handler"] = "file.export", ["parameters"] = new JsonObject() }) } };
        Assert.Equal(CatalogInputs.Of("action:action.steps.step").ToArray(), At("action", steps, "/parameters/steps/0").Select(p => p.Name).ToArray());
        Assert.Contains("profile", At("action", steps, "/parameters/steps/0/parameters").Select(p => p.Name));
        Assert.Contains("dataSource", At("action", steps, "/parameters/steps/1/parameters").Select(p => p.Name));
        // an unknown handler keeps the action's own properties (its parameters are learned from the published definitions, as before)
        Assert.Equal(CatalogInputs.Of("action").ToArray(), At("action", new JsonObject { ["handler"] = "not.registered", ["parameters"] = new JsonObject() }, "/").Select(p => p.Name).ToArray());
        Assert.Empty(At("action", new JsonObject { ["handler"] = "not.registered", ["parameters"] = new JsonObject() }, "/parameters"));

        // a data source: the inputs of its provider; a page: its instances by region
        var source = new JsonObject { ["kind"] = "provider", ["provider"] = "record-object", ["parameters"] = new JsonObject() };
        Assert.Equal(CatalogInputs.Of("source:record-object").ToArray(), At("data-source", source, "/parameters").Select(p => p.Name).ToArray());
        Assert.Equal(CatalogInputs.Of("page.instance").ToArray(), At("page", new JsonObject { ["regions"] = new JsonObject { ["main"] = new JsonArray(new JsonObject()) } }, "/regions/main/0").Select(p => p.Name).ToArray());
        // the short form: the inputs of what a part names stand on the part itself, also in a definition as it is stored
        var model = new JsonObject { ["actions"] = new JsonObject { ["send"] = new JsonObject { ["handler"] = "file.export" } } };
        var send = DefinitionSchemas.FromSchema(DefinitionCatalog.Root, DefinitionCatalog.SchemaFor("model", model, stored: true), "/actions/send", "en");
        Assert.Superset(new HashSet<string> { "handler", "dataSource" }, send.Select(p => p.Name).ToHashSet());
        Assert.DoesNotContain("profile", send.Select(p => p.Name));
        Assert.Contains("file.upload", send.Single(p => p.Name == "handler").Choices);
        // a text in each language is told from a map of texts, also when nothing is written yet
        var button = DefinitionSchemas.FromSchema(DefinitionCatalog.Root, DefinitionCatalog.Root["inputs"]!["definition-card.button"], "/", "en").ToDictionary(p => p.Name, p => p.Type);
        Assert.Equal((DefinitionValueTypes.Texts, DefinitionValueTypes.Object), (button["label"], button["values"]));
        // the catalog itself is not changed by the exact schema of a document
        Assert.Null(DefinitionCatalog.Root["inputs"]!["action"]!["properties"]!["parameters"]!["properties"]);
    }
}
