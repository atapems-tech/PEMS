using System.Text.Json;
using PEMS.Application.Definitions;
using PEMS.UI.Abstractions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-578: the form engine decides visible, required and read only by conditions, validates the post from the definition with messages in both languages, and refuses a bad definition at load.</summary>
public sealed class FormEngineTests
{
    private static readonly FormRequestContext Ctx = new("en", "demo", ["Admin"], "hamid");

    private static TranslatableText T(string en, string fa) => TranslatableText.Of(("en", en), ("fa", fa));

    private static FormDefinition Form(params FieldDescriptor[] fields) => new()
    {
        Id = "demo", Title = T("Demo", "نمونه"), SubmitLabel = T("Save", "ذخیره"), Fields = fields
    };

    private static FieldDescriptor F(string name, FieldKind kind = FieldKind.Text) => new() { Name = name, Label = T(name, name), Kind = kind };

    private static Dictionary<string, string?> V(params (string, string?)[] pairs) => pairs.ToDictionary(p => p.Item1, p => p.Item2);

    private static string En(TranslatableText t) => t.Resolve(new System.Globalization.CultureInfo("en"));
    private static string Fa(TranslatableText t) => t.Resolve(new System.Globalization.CultureInfo("fa"));

    // ---- conditions

    [Fact]
    public void Conditions_decide_visible_required_and_read_only_from_the_values()
    {
        var form = Form(F("kind", FieldKind.Select) with { Options = [new() { Value = "a", Label = "A" }, new() { Value = "b", Label = "B" }] },
            F("detail") with { Visible = "values.kind == 'b'", RequiredWhen = "values.kind == 'b'" },
            F("code") with { ReadOnlyWhen = "'Admin' in user.roles" });
        var a = FormEngine.Evaluate(form, V(("kind", "a")), Ctx);
        var b = FormEngine.Evaluate(form, V(("kind", "b")), Ctx);
        Assert.False(a["detail"].Visible);
        Assert.True(b["detail"].Visible && b["detail"].Required);
        Assert.True(a["code"].ReadOnly);   // the user is an Admin
        Assert.False(FormEngine.Evaluate(form, V(("kind", "b")), Ctx with { Roles = [] })["code"].ReadOnly);
    }

    [Fact]
    public void A_hidden_field_is_not_part_of_the_post_and_a_read_only_one_keeps_its_current_value()
    {
        var form = Form(F("flag", FieldKind.Switch), F("extra") with { Visible = "values.flag", Required = true }, F("locked") with { ReadOnlyWhen = "true" });
        var result = FormEngine.Validate(form, V(("flag", null), ("extra", "x"), ("locked", "hacked")), Ctx, new Dictionary<string, string?> { ["locked"] = "kept" });
        Assert.True(result.IsValid);                                   // the required field is hidden: not asked
        Assert.False(result.Values.ContainsKey("extra"));              // and its posted value is dropped
        Assert.Equal("kept", result.Values["locked"]);                 // the posted value of a read-only field is ignored
        Assert.Equal("false", result.Values["flag"]);
    }

    // ---- built-in checks and messages in both languages

    [Fact]
    public void A_required_field_that_is_empty_has_an_error_in_both_languages()
    {
        var result = FormEngine.Validate(Form(F("name") with { Required = true }), V(("name", "   ")), Ctx);
        Assert.False(result.IsValid);
        Assert.Equal("This field is required.", En(result.Errors["name"]));
        Assert.Equal("این فیلد الزامی است.", Fa(result.Errors["name"]));
    }

    [Fact]
    public void The_message_of_the_definition_replaces_the_built_in_one()
    {
        var f = F("name") with { Required = true, Messages = new FieldMessages { Required = T("Name please", "نام را بنویسید") } };
        var e = FormEngine.Validate(Form(f), V(("name", "")), Ctx).Errors["name"];
        Assert.Equal(("Name please", "نام را بنویسید"), (En(e), Fa(e)));
    }

    [Fact]
    public void Length_number_range_pattern_date_and_choice_checks()
    {
        var form = Form(F("a") with { MinLength = 3, MaxLength = 5 }, F("n", FieldKind.Number) with { Min = 1, Max = 10 }, F("p") with { Pattern = "[A-Z]{2}\\d+" },
            F("d", FieldKind.Date), F("s", FieldKind.Select) with { Options = [new() { Value = "x", Label = "X" }] });
        Assert.Equal(["a", "n", "p", "d", "s"], FormEngine.Validate(form, V(("a", "ab"), ("n", "11"), ("p", "ab1"), ("d", "2026-13-40"), ("s", "y")), Ctx).Errors.Keys.OrderBy(k => "anpds".IndexOf(k[0])));
        Assert.True(FormEngine.Validate(form, V(("a", "abcd"), ("n", "5"), ("p", "AB12"), ("d", "2026-11-18"), ("s", "x")), Ctx).IsValid);
        Assert.Equal("At most 5 characters.", En(FormEngine.Validate(form, V(("a", "abcdef")), Ctx).Errors["a"]));
        Assert.Equal("حداکثر ۵ نویسه مجاز است.".Replace('۵', '5'), Fa(FormEngine.Validate(form, V(("a", "abcdef")), Ctx).Errors["a"]));
    }

    [Fact]
    public void Date_time_fields_use_the_shared_validator()
    {
        var form = Form(F("meetingDate", FieldKind.DateTime));

        Assert.True(FormEngine.Validate(form, V(("meetingDate", "2026-10-27T13:45")), Ctx).IsValid);
        Assert.Contains("meetingDate", FormEngine.Validate(form, V(("meetingDate", "not-a-date-time")), Ctx).Errors.Keys);
    }

    [Fact]
    public void A_number_typed_with_persian_digits_is_the_same_number()
    {
        var form = Form(F("n", FieldKind.Number) with { Min = 10 });
        Assert.True(FormEngine.Validate(form, V(("n", "۱۵")), Ctx).IsValid);
        Assert.False(FormEngine.Validate(form, V(("n", "۵")), Ctx).IsValid);
        Assert.Equal(1234.5m, FormEngine.TryNumber("۱٬۲۳۴٫۵".Replace("٬", ","), out var n) ? n : -1);
    }

    [Fact]
    public void A_pattern_that_takes_too_long_is_a_failed_check_not_a_hang()
    {
        var form = Form(F("x") with { Pattern = "(a+)+$" });
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var result = FormEngine.Validate(form, V(("x", new string('a', 60) + "!")), Ctx);
        Assert.False(result.IsValid);
        Assert.True(sw.ElapsedMilliseconds < 3000);
    }

    // ---- rules

    [Fact]
    public void Field_rules_and_form_rules_show_their_message_on_the_named_field_or_on_the_form()
    {
        var form = Form(F("from", FieldKind.Number), F("to", FieldKind.Number) with { Rules = [new FieldRule { Expression = "values.to > 0", Message = T("Must be positive", "باید مثبت باشد") }] })
            with { Rules = [new FieldRule { Expression = "values.from <= values.to", Message = T("From is after to", "شروع بعد از پایان است"), Field = "from" }, new FieldRule { Expression = "values.from != 99", Message = T("99 is reserved", "۹۹ رزرو است") }] };
        var bad = FormEngine.Validate(form, V(("from", "5"), ("to", "-1")), Ctx);
        Assert.Equal("Must be positive", En(bad.Errors["to"]));
        Assert.Equal("From is after to", En(bad.Errors["from"]));
        var reserved = FormEngine.Validate(form, V(("from", "99"), ("to", "100")), Ctx);
        Assert.Empty(reserved.Errors);
        Assert.Equal("99 is reserved", En(reserved.FormErrors.Single()));
        Assert.True(FormEngine.Validate(form, V(("from", "1"), ("to", "2")), Ctx).IsValid);
    }

    // ---- the effective form

    [Fact]
    public void The_effective_form_carries_the_evaluated_flags_and_the_hydrated_options()
    {
        var form = Form(F("kind", FieldKind.Select) with { OptionsFrom = "kinds" }, F("x") with { RequiredWhen = "values.kind == 'b'" });
        var options = new Dictionary<string, IReadOnlyList<FieldOption>> { ["kind"] = [new() { Value = "b", Label = "B" }] };
        var shown = FormEngine.Effective(form, FormEngine.Evaluate(form, V(("kind", "b")), Ctx), options);
        Assert.Single(shown.Fields[0].Options!);
        Assert.True(shown.Fields[1].Required);
        Assert.True(FormEngine.Validate(shown, V(("kind", "zzz"), ("x", "v")), Ctx).Errors.ContainsKey("kind"));   // a value that is not in the hydrated options is refused
    }

    [Fact]
    public void A_slug_is_frozen_while_its_condition_holds_or_always_when_it_says_so()
    {
        // SCRUM-1265: an edit form freezes the slug of a published item only; an unpublished item's slug keeps following its English name
        var form = Form(F("published"), F("slug") with { SlugFrom = "titleEn", SlugFrozenWhen = "values.published == 'true'" }, F("code") with { SlugFrozen = true }, F("titleEn"));
        var published = FormEngine.Effective(form, FormEngine.Evaluate(form, V(("published", "true")), Ctx), new Dictionary<string, IReadOnlyList<FieldOption>>());
        var draft = FormEngine.Effective(form, FormEngine.Evaluate(form, V(("published", "")), Ctx), new Dictionary<string, IReadOnlyList<FieldOption>>());
        Assert.True(published.Fields[1].SlugFrozen);
        Assert.False(draft.Fields[1].SlugFrozen);
        Assert.True(draft.Fields[2].SlugFrozen);   // a fixed slugFrozen stays
        Assert.Contains(Codes(Form(F("slug") with { SlugFrozenWhen = "values.published ==" })), c => c.EndsWith("@/fields/0/slugFrozenWhen"));
    }

    // ---- the definition is checked at load

    private static IReadOnlyList<string> Codes(FormDefinition f) => FormEngine.CheckDefinition(f).Select(e => e.Code + "@" + e.Pointer).ToList();

    [Fact]
    public void A_good_definition_has_no_findings()
        => Assert.Empty(FormEngine.CheckDefinition(Form(F("a") with { Visible = "values.b == 1", Rules = [new FieldRule { Expression = "values.a != ''", Message = T("x", "ی") }] }, F("b", FieldKind.Number))));

    [Fact]
    public void A_bad_expression_a_foreign_variable_a_missing_translation_and_an_unknown_rule_field_are_refused()
    {
        var bad = Form(F("a") with { Visible = "values.b ==", RequiredWhen = "page.title == 'x'", Label = TranslatableText.Of(("en", "A")) }) with
        {
            Rules = [new FieldRule { Expression = "values.a == 1", Message = T("m", "پ"), Field = "ghost" }]
        };
        var codes = Codes(bad);
        Assert.Contains(codes, c => c.EndsWith("@/fields/0/visible"));
        Assert.Contains(codes, c => c.EndsWith("@/fields/0/requiredWhen"));
        Assert.Contains("missing-translation@/fields/0/label", codes);
        Assert.Contains("unknown-field@/rules/0/field", codes);
    }

    [Fact]
    public void Options_come_from_one_place_and_a_choice_field_needs_them()
    {
        var overlap = Form(F("s", FieldKind.Select) with { OptionsFrom = "x", Options = [new() { Value = "a", Label = "A" }] });
        Assert.Contains("overlap@/fields/0/optionsFrom", Codes(overlap));
        Assert.Contains("required@/fields/0/options", Codes(Form(F("s", FieldKind.Select))));
        Assert.DoesNotContain(Codes(Form(F("s", FieldKind.Select) with { OptionsFrom = "x" })), c => c.Contains("options"));
    }

    [Fact]
    public void An_options_source_written_in_the_field_replaces_options_and_options_from()
    {
        var inline = System.Text.Json.Nodes.JsonNode.Parse("""{"kind":"provider","provider":"record-options","parameters":{"recordType":"x"}}""")!.AsObject();
        Assert.DoesNotContain(Codes(Form(F("s", FieldKind.Select) with { OptionsSource = inline })), c => c.Contains("options"));
        Assert.Contains("overlap@/fields/0/optionsSource", Codes(Form(F("s", FieldKind.Select) with { OptionsSource = inline, OptionsFrom = "x" })));
        Assert.Contains("overlap@/fields/0/optionsSource", Codes(Form(F("s", FieldKind.Text) with { OptionsSource = inline })));
        Assert.Contains("pattern@/fields/0/optionsSource/kind", Codes(Form(F("s", FieldKind.Select) with { OptionsSource = System.Text.Json.Nodes.JsonNode.Parse("""{"kind":"grid"}""")!.AsObject() })));
    }

    [Fact]
    public void A_remote_search_source_supports_single_and_multiple_selects_only()
    {
        Assert.Empty(Codes(Form(F("one", FieldKind.Select) with { SearchSource = "Employee" })));
        Assert.Empty(Codes(Form(F("many", FieldKind.MultiSelect) with { SearchSource = "Employee" })));
        Assert.Contains("overlap@/fields/0/searchSource", Codes(Form(F("bad") with { SearchSource = "Employee" })));
    }

    [Fact]
    public void Sections_reference_each_field_once_and_cancel_is_a_local_path()
    {
        var good = Form(F("a"), F("b")) with
        {
            StickyActions = true,
            CancelUrl = "/p/demo",
            CancelLabel = T("Cancel", "انصراف"),
            Sections = [new() { Key = "main", Title = T("Main", "اصلی"), Fields = ["a", "b"] }]
        };
        Assert.Empty(Codes(good));

        var bad = good with
        {
            CancelUrl = "https://example.test",
            Sections =
            [
                new() { Key = "Bad key", Title = T("One", "یک"), Fields = ["a", "ghost"] },
                new() { Key = "two", Title = T("Two", "دو"), Fields = ["a"] }
            ]
        };
        var codes = Codes(bad);
        Assert.Contains("pattern@/cancelUrl", codes);
        Assert.Contains("pattern@/sections/0/key", codes);
        Assert.Contains("unknown-field@/sections/0/fields", codes);
        Assert.Contains("duplicate@/sections/1/fields", codes);
    }

    [Fact]
    public void Form_regions_validate_keys_spans_breakpoints_and_section_placement()
    {
        var good = Form(F("a"), F("b")) with
        {
            Layout = new() { Breakpoint = "lg", Gap = 3, Regions = [new() { Key = "main", Span = 8 }, new() { Key = "aside", Span = 4 }] },
            Sections =
            [
                new() { Key = "one", Title = T("One", "یک"), Region = "main", Columns = 2, Presentation = FormSectionPresentation.Card, Fields = ["a"] },
                new() { Key = "two", Title = T("Two", "دو"), Region = "aside", Columns = 1, Fields = ["b"] }
            ]
        };
        Assert.Empty(Codes(good));

        var bad = good with
        {
            Layout = new() { Breakpoint = "wide", Gap = 6, Regions = [new() { Key = "main", Span = 8 }, new() { Key = "main", Span = 8 }] },
            Sections = [new() { Key = "one", Title = T("One", "یک"), Region = "missing", Columns = 3, Fields = ["a"] }]
        };
        var codes = Codes(bad);
        Assert.Contains("pattern@/layout/breakpoint", codes);
        Assert.Contains("range@/layout/gap", codes);
        Assert.Contains("duplicate@/layout/regions/1/key", codes);
        Assert.Contains("range@/layout/regions", codes);
        Assert.Contains("range@/sections/0/columns", codes);
        Assert.Contains("unknown-region@/sections/0/region", codes);
    }

    [Fact]
    public void A_form_without_fields_is_valid_only_when_it_has_an_action()
    {
        var kind = new FormDefinitionPart();
        var withAction = JsonSerializer.Serialize(Form() with { ActionKey = "generate" }, PemsJson.Options);
        var withoutAction = JsonSerializer.Serialize(Form(), PemsJson.Options);

        Assert.Empty(kind.Validate(withAction, new DefinitionLimits()));
        Assert.Contains(kind.Validate(withoutAction, new DefinitionLimits()), e => e.Pointer == "/fields" && e.Code == "required");
    }

    [Fact]
    public void Columns_span_pattern_and_ranges_are_checked()
    {
        var f = Form(F("a") with { Span = 3, Pattern = "([", Min = 5, Max = 1 }) with { Columns = 3 };
        var codes = Codes(f);
        Assert.Contains("range@/columns", codes);
        Assert.Contains("invalid-pattern@/fields/0/pattern", codes);
        Assert.Contains("range@/fields/0/min", codes);
    }

    [Fact]
    public void The_definition_survives_a_json_round_trip_with_every_new_property()
    {
        var json = """
        {"id":"d","title":{"en":"D","fa":"د"},"submitLabel":{"en":"S","fa":"ذ"},"actionKey":"act","permission":"Admin.Create","columns":2,"stickyActions":true,"cancelUrl":"/p/demo","cancelLabel":{"en":"Cancel","fa":"انصراف"},
         "layout":{"breakpoint":"lg","gap":3,"regions":[{"key":"main","span":12}]},
         "sections":[{"key":"main","title":{"en":"Main","fa":"اصلی"},"region":"main","columns":2,"presentation":"card","fields":["a"]}],
         "fields":[{"name":"a","label":{"en":"A","fa":"ا"},"visible":"true","requiredWhen":"false","readOnlyWhen":"false","minLength":1,"min":1,"max":9,"pattern":"x","span":2,"optionsFrom":"src",
                    "rules":[{"expression":"true","message":{"en":"m","fa":"پ"}}],"messages":{"required":{"en":"r","fa":"ا"}}}],
         "rules":[{"expression":"true","message":{"en":"m","fa":"پ"},"field":"a"}]}
        """;
        var form = JsonSerializer.Deserialize<FormDefinition>(json, PemsJson.Options)!;
        Assert.Equal(("act", "Admin.Create", 2), (form.ActionKey, form.Permission, form.Columns));
        Assert.Equal("src", form.Fields[0].OptionsFrom);
        Assert.Equal(2, form.Fields[0].Span);
        Assert.Single(form.Fields[0].Rules!);
        Assert.Equal("r", En(form.Fields[0].Messages!.Required!));
        Assert.Equal("a", form.Rules![0].Field);
        Assert.True(form.StickyActions);
        Assert.Equal("/p/demo", form.CancelUrl);
        Assert.Equal("main", form.Sections![0].Key);
        Assert.Equal("main", form.Sections[0].Region);
        Assert.Equal(2, form.Sections[0].Columns);
        Assert.Equal(FormSectionPresentation.Card, form.Sections[0].Presentation);
        Assert.Equal(12, form.Layout!.Regions[0].Span);
    }

    [Theory]
    [InlineData("5", "5")]
    [InlineData("0.5", "0.5")]
    [InlineData("true", "true")]
    [InlineData("\"Normal\"", "Normal")]
    [InlineData("null", null)]
    public void A_form_field_takes_the_same_default_as_its_model_field(string written, string? read)
        => Assert.Equal(read, JsonSerializer.Deserialize<FieldDescriptor>(
            $$"""{"name":"a","label":{"en":"A","fa":"ا"},"default":{{written}}}""", PemsJson.Options)!.Default);

    [Fact]
    public void A_form_type_takes_the_same_name_check_as_a_component_type()   // SCRUM-936
    {
        var kind = new FormDefinitionPart();
        string With(string? type) => JsonSerializer.Serialize(Form(F("a")) with { ActionKey = "generate", Variant = type }, PemsJson.Options);
        Assert.Empty(kind.Validate(With("compact"), new DefinitionLimits()));
        Assert.Empty(kind.Validate(With(null), new DefinitionLimits()));
        Assert.Contains(kind.Validate(With("Strategy Edit"), new DefinitionLimits()), e => e.Pointer == "/variant" && e.Code == "pattern");
    }
}
