using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Numbering;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250 (wave 2, batch A; P11): composed number patterns: the platform counter, a field of an own or looked-up row (also as a whole number), a tail, a code a named matcher finds,
/// and the handler <c>record.number</c>. A pattern that ends with <c>{seq:N}</c> is read as before.
/// </summary>
public sealed class RecordNumbersTests
{
    [Theory]
    [InlineData("{field:work-space.key}-{counter:WorkItem:{field:work-space.key}}")]
    [InlineData("{field:project.PlantCode}-{field:project.UnitCode}-{field:vendor.VendorCode}-{code:discipline}-{code:document-type}-{field:material-code}-{tail:mr.MRNumber:4:digits}-{counter:VdrDocument:VDRItem:{id}:3}-{field:revision-no:int}")]
    [InlineData("{tail:equipment.TagNo:6:upper}/{yyyy}{mm}")]
    [InlineData("{code:typology:document-kind}.{id}")]
    [InlineData("{code:discipline:discipline.Code|discipline-code-raw}-{id}")]   // the linked row's code, else the raw text
    [InlineData("INV-{jyyyy}-{seq:4}")]
    [InlineData("{field:project.ProjectCode:else:PRJ}-{code:document-type:document-type:letters:3:DOC}-{counter:Doc:{field:project}:{field:discipline:else:none}:4}")]
    public void A_pattern_of_the_tokens_is_accepted(string pattern) => Assert.Null(NumberTokens.Check(pattern));

    [Theory]
    [InlineData("")]
    [InlineData("FIXED-ONLY")]                                   // nothing that differs per record
    [InlineData("{yyyy}-{mm}")]
    [InlineData("A {field:x}")]                                  // a space
    [InlineData("{field:x")]                                     // not closed
    [InlineData("{field:a.b.c}")]                                // one level only
    [InlineData("{field:x:text}")]
    [InlineData("{tail:x:0:digits}")]
    [InlineData("{tail:x:4:lower}")]
    [InlineData("{tail:x:4}")]
    [InlineData("{counter:WorkItem}")]                           // a counter has a scope
    [InlineData("{counter:Work-Item:x}")]
    [InlineData("{counter:WorkItem:{tail:x:4:digits}}")]         // a scope holds fixed text, {id} and {field:..}
    [InlineData("{counter:WorkItem:{counter:A:b}}")]
    [InlineData("{seq:4}-{field:x}")]                            // the sequence stands at the end
    [InlineData("{seq:0}")]
    [InlineData("{code:}")]
    [InlineData("{code:discipline:a|b|c|d|e}")]
    [InlineData("{code:discipline:a|}")]
    [InlineData("{nope:x}")]
    [InlineData("{field:x:else:}")]                              // a fallback is letters and digits
    [InlineData("{field:x:else:A-B}")]
    [InlineData("{code:document-type:document-type:letters:0:DOC}")]
    [InlineData("{code:document-type:document-type:letters:3}")]
    [InlineData("{code:document-type:document-type:last:3:DOC}")]
    public void A_wrong_pattern_is_refused(string pattern) => Assert.NotNull(NumberTokens.Check(pattern));

    [Theory]
    [InlineData("MR-2026-000123", 4, "digits", "0123")]
    [InlineData("MR-12", 4, "digits", "0012")]
    [InlineData(null, 4, "digits", "0000")]
    [InlineData("no digits", 3, "digits", "000")]
    [InlineData("p-101 a", 6, "upper", "P-101A")]
    [InlineData("ab", 6, "upper", "0000AB")]
    [InlineData("", 2, "upper", "00")]
    public void A_tail_is_the_last_characters_left_padded_with_zero(string? text, int width, string mode, string expected) => Assert.Equal(expected, NumberTokens.Tail(text, width, mode));

    [Theory]
    [InlineData("03", "3")]
    [InlineData(" 12 ", "12")]
    [InlineData("", "0")]
    [InlineData(null, "0")]
    [InlineData("A1", "A1")]
    [InlineData(" B ", "B")]
    public void A_field_read_as_a_whole_number(string? text, string expected) => Assert.Equal(expected, NumberTokens.Int(text));

    [Fact]
    public void A_number_is_composed_from_its_parts_and_a_counter_scope_is_its_own_text()
    {
        var parts = NumberTokens.Parse("{field:project.PlantCode}-{code:discipline}-{tail:mr.MRNumber:4:digits}-{counter:VdrDocument:VDRItem:{id}:3}-{field:revision-no:int}/{jyyyy}", out _)!;
        Assert.Equal(new[] { "project.PlantCode", "discipline", "mr.MRNumber", "revision-no" }, NumberTokens.Paths(parts));
        var values = new Dictionary<string, string?> { ["project.PlantCode"] = "P1", ["mr.MRNumber"] = "MR-2026-000123", ["revision-no"] = "02" };
        var counter = parts.Single(p => p.Kind == "counter");
        Assert.Equal("VdrDocument", counter.Text);
        Assert.Equal("VDRItem:42", NumberTokens.Compose(counter.Scope!, DateTime.Today, "42", values.GetValueOrDefault, _ => null));   // the scope text the product's counter already has
        Assert.Equal("007", NumberTokens.Counter(counter, 7));
        Assert.Equal("1234", NumberTokens.Counter(counter, 1234));
        var number = NumberTokens.Compose(parts, new DateTime(2026, 12, 18), "42", values.GetValueOrDefault, p => p.Kind == "counter" ? NumberTokens.Counter(p, 7) : "EL");
        Assert.Equal("P1-EL-0123-007-2/1405", number);

        Assert.Equal(new[] { "discipline.Code", "discipline-code-raw" }, NumberTokens.Paths(NumberTokens.Parse("{code:discipline:discipline.Code|discipline-code-raw}-{id}", out _)!));

        // an unpadded counter per value of a lookup (the item key of a space)
        var item = NumberTokens.Parse("{field:work-space.key}-{counter:WorkItem:{field:work-space.key}}", out _)!;
        var space = new Dictionary<string, string?> { ["work-space.key"] = "TSK" };
        Assert.Equal("TSK", NumberTokens.Compose(item.Single(p => p.Kind == "counter").Scope!, DateTime.Today, null, space.GetValueOrDefault, _ => null));
        Assert.Equal("TSK-58", NumberTokens.Compose(item, DateTime.Today, null, space.GetValueOrDefault, p => NumberTokens.Counter(p, 58)));
    }

    // SCRUM-1250 (wave 2 letters): a number typed above the counter is skipped, not given twice (the rule record.create and record.number share with the letter service)
    [Theory]
    [InlineData("P-01", "EL", "1:5:Data sheet", "P-01-EL-DAT-0007")]    // the codes as they are stored: no letter or digit is dropped
    [InlineData("", "", "1:none:Data sheet", "PRJ-GEN-DAT-0007")]
    public void SCRUM_1118_a_field_and_a_code_have_a_fallback(string projectCode, string disciplineCode, string scope, string expected)
    {
        var parts = NumberTokens.Parse("{field:project.ProjectCode:else:PRJ}-{field:discipline.Code:else:GEN}-{code:document-type:document-type:letters:3:DOC}-{counter:Doc:{field:project}:{field:discipline:else:none}:{field:document-type}:4}", out _)!;
        var values = new Dictionary<string, string?> { ["project.ProjectCode"] = projectCode, ["discipline.Code"] = disciplineCode, ["document-type"] = "Data sheet", ["project"] = "1", ["discipline"] = disciplineCode.Length == 0 ? "" : "5" };
        var counter = parts.Single(p => p.Kind == "counter");
        var code = parts.Single(p => p.Kind == "code");
        Assert.Equal(scope, NumberTokens.Compose(counter.Scope!, DateTime.Today, null, values.GetValueOrDefault, _ => null));
        Assert.Equal(expected, NumberTokens.Compose(parts, DateTime.Today, null, values.GetValueOrDefault, p => p == code ? NumberTokens.Letters(values["document-type"], p.Width, p.Else!) : NumberTokens.Counter(p, 7)));
    }

    [Theory]
    [InlineData("Data sheet", "DAT")]
    [InlineData("3-D x", "DX")]
    [InlineData("12-34", "DOC")]
    [InlineData(null, "DOC")]
    public void SCRUM_1118_the_first_letters_of_a_text(string? text, string expected) => Assert.Equal(expected, NumberTokens.Letters(text, 3, "DOC"));

    [Fact]
    public void The_counter_is_lifted_to_the_highest_number_the_field_holds()
    {
        var parts = NumberTokens.Parse("{field:dept}-{yyyy}-{counter:Letter:{field:dept}-{yyyy}:5}", out _)!;
        var counter = parts.Single(p => p.Kind == "counter");
        var values = new Dictionary<string, string?> { ["dept"] = "ENG" };
        var shape = NumberTokens.Compose(parts, new DateTime(2026, 5, 1), null, values.GetValueOrDefault, p => p == counter ? NumberTokens.CounterMark : null);
        Assert.Equal("ENG-2026-\u0001", shape);
        // 1..5 made by the counter, 6 typed by hand above it; other years, other departments and other shapes do not count
        string?[] held = ["ENG-2026-00001", "ENG-2026-00005", "ENG-2026-00006", "ENG-2025-00099", "OPS-2026-00500", "ENG-2026-00007x", "ENG-2026-", null];
        Assert.Equal(6, NumberTokens.CounterMax(shape, held));
        Assert.Equal(0, NumberTokens.CounterMax(shape, ["OPS-2026-00500"]));
        Assert.Equal("ENG-2026-%", NumberTokens.CounterLike(shape));
        Assert.Equal("A[[]B[%]C[_]D%", NumberTokens.CounterLike("A[B%C_D" + NumberTokens.CounterMark));
    }

    // the counter and the held numbers meet only through the max: the counter at 5 with 6 typed by hand gives 7 next, and a later hand-typed 8 is skipped the same way
    [Theory]
    [InlineData(5, new[] { 6 }, 7)]
    [InlineData(7, new[] { 8 }, 9)]
    [InlineData(9, new int[0], 10)]
    public void The_next_value_after_a_lift_is_above_every_held_number(int counterAt, int[] typed, int expectedNext)
    {
        var shape = "ENG-2026-" + NumberTokens.CounterMark;
        var held = typed.Select(n => "ENG-2026-" + n.ToString("D5")).Append("ENG-2026-" + counterAt.ToString("D5")).ToList<string?>();
        Assert.Equal(expectedNext, Math.Max(counterAt, NumberTokens.CounterMax(shape, held)) + 1);
    }

    private static string Model(string numbering, string more = "") => $$"""
        { "fields": [
            { "slug": "item-key", "type": "text", "numbering": "{{numbering}}", "title": { "fa": "کلید", "en": "Key" } },
            { "slug": "revision-no", "type": "text", "title": { "fa": "بازنگری", "en": "Revision" } },
            { "slug": "work-space", "type": "lookup", "target": "wq.space", "title": { "fa": "فضا", "en": "Space" } },
            { "slug": "owner", "type": "lookup", "target": "entity:W2Owner", "targetLabel": "Name", "title": { "fa": "مالک", "en": "Owner" } } {{more}} ] }
        """;

    public class W2Owner { public int W2OwnerId { get; set; } public string Name { get; set; } = ""; public string Code { get; set; } = ""; }

    private static IReadOnlyList<DefinitionFieldError> Validate(string numbering)
        => new ModelDefinitionKind(new EntityCatalog().Add<W2Owner>("W2OwnerId", b => b.Read("W2.Read").Readable("Name", "Code"))).Validate(Model(numbering), new DefinitionLimits());

    [Fact]
    public void A_model_field_takes_a_composed_pattern_and_an_old_pattern_is_unchanged()
    {
        Assert.Empty(Validate("{field:work-space.key}-{counter:WorkItem:{field:work-space.key}}"));
        Assert.Empty(Validate("{field:owner.Code}-{field:revision-no:int}-{counter:WorkItem:{field:owner.id}:4}"));   // a property of a platform entity, through its lookup
        Assert.Empty(Validate("WI-{jyyyy}-{seq:4}"));
        Assert.Empty(Validate("{field:work-space.key}-{seq:3}"));
        // the old rule stays for a {seq:N} pattern: its token reads a model, or the id of any lookup
        Assert.Contains(Validate("{field:owner.Code}-{seq:3}"), e => e.Pointer == "/fields/0/numbering");
        Assert.Contains(Validate("{field:nope.key}-{counter:WorkItem:x}"), e => e.Pointer == "/fields/0/numbering" && e.Message.Contains("'nope'", StringComparison.Ordinal));
        Assert.Contains(Validate("{field:revision-no.key}-{counter:WorkItem:x}"), e => e.Pointer == "/fields/0/numbering" && e.Message.Contains("not a lookup", StringComparison.Ordinal));
        Assert.Contains(Validate("{counter:WorkItem:{id}}"), e => e.Pointer == "/fields/0/numbering");   // a new record has no id yet
        Assert.Contains(Validate("{field:work-space.key} {seq:3}"), e => e.Pointer == "/fields/0/numbering");

        var type = ModelRecords.Parse("wq", "item", Model("{field:work-space.key}-{counter:WorkItem:{field:work-space.key}}"));
        Assert.Equal("{field:work-space.key}-{counter:WorkItem:{field:work-space.key}}", type.Field("item-key")!.Numbering);
        Assert.True(RecordNumbers.IsComposed(type.Field("item-key")!.Numbering));
        Assert.False(RecordNumbers.IsComposed("{field:work-space.key}-{seq:3}"));   // the insert's own counter by prefix, as before
        Assert.False(RecordNumbers.IsComposed("WI-{seq:4}"));
        Assert.False(RecordNumbers.IsComposed("not a pattern"));
        Assert.Null(ModelRecords.Parse("wq", "item", Model("not a pattern")).Field("item-key")!.Numbering);   // a pattern that does not validate is never read
    }

    [Fact]
    public void The_record_number_handler_checks_its_parameters()
    {
        var handler = new RecordNumberAction(null!);
        Assert.Equal("record.number", handler.Key);
        JsonObject P(string more) => JsonNode.Parse($$"""{ "recordType": "vdr.item" {{more}} }""")!.AsObject();
        Assert.Empty(handler.ValidateParameters(P("""
            , "into": ["document-number", "document-no"],
              "pattern": "{field:project.PlantCode}-{code:discipline}-{tail:mr.MRNumber:4:digits}-{counter:VdrDocument:VDRItem:{id}:3}-{field:revision-no:int}",
              "require": { "mr": { "fa": "این مدرک به MR وصل نیست.", "en": "This document is not linked to an MR." }, "project.PlantCode": { "fa": "پروژه کد پلنت ندارد.", "en": "The project has no plant code." } }
            """)));
        Assert.Empty(handler.ValidateParameters(P(""", "into": ["a"], "pattern": "{id}", "scheme": "Order" """)));   // SCRUM-1069: an administrator's scheme first, the pattern without one
        Assert.Contains(handler.ValidateParameters(P(""", "into": ["a"], "pattern": "{id}", "scheme": "no spaces" """)), e => e.Pointer == "/scheme");
        Assert.Contains(handler.ValidateParameters(P(""", "pattern": "{id}" """)), e => e.Pointer == "/into");
        Assert.Contains(handler.ValidateParameters(P(""", "into": ["a", "a"], "pattern": "{id}" """)), e => e.Pointer == "/into");
        Assert.Contains(handler.ValidateParameters(P(""", "into": ["a"] """)), e => e.Pointer == "/pattern");
        Assert.Contains(handler.ValidateParameters(P(""", "into": ["a"], "pattern": "X-{seq:4}" """)), e => e.Pointer == "/pattern");
        Assert.Contains(handler.ValidateParameters(P(""", "into": ["a"], "pattern": "{nope}" """)), e => e.Pointer == "/pattern");
        Assert.Contains(handler.ValidateParameters(P(""", "into": ["a"], "pattern": "{id}", "require": { "mr": "text" } """)), e => e.Pointer == "/require");
        Assert.Contains(handler.ValidateParameters(P(""", "into": ["a"], "pattern": "{id}", "require": { "a.b.c": { "fa": "x", "en": "y" } } """)), e => e.Pointer == "/require");
    }

    [Fact]
    public void The_code_matchers_are_one_engine_and_the_lists_are_module_data()
    {
        // wave 2g: no matcher class per list; the engine registers the one matcher and the shipped module settings name the lists
        var registered = File.ReadAllText(Path.Combine(Root(), "PEMS.Web", "Definitions", "EngineRegistrations.Model.cs"));
        foreach (var name in new[] { "ICodeListMatcher, PEMS.Persistence.Services.CodeListMatcher", "RecordNumberAction" }) Assert.Contains(name, registered, StringComparison.Ordinal);
        Assert.DoesNotContain("NumberCodeMatcher", registered, StringComparison.Ordinal);
        var lists = (System.Text.Json.Nodes.JsonObject)PEMS.Tests.TestSupport.ShippedDefinitions.Payload("module", "core")["settings"]!["codeMatchers"]!;
        Assert.Equal(new[] { "discipline", "document-type", "typology" }, lists.Select(l => l.Key).Order(StringComparer.Ordinal));
    }

    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "AGENTS.md"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("repository root not found");
    }
}
