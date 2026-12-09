using System.Runtime.CompilerServices;
using PEMS.UI.Abstractions;

namespace PEMS.UI.Tests;

/// <summary>SCRUM-578: the form component keeps today's markup for a plain form and adds the grid, the hidden cells, the errors of the form and the rules for the browser only when a definition asks for them.</summary>
public sealed class FormEngineRenderTests
{
    private static string Here([CallerFilePath] string p = "") => p;
    private static string Root() => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Here())!, ".."));

    private static TranslatableText T(string en, string fa) => TranslatableText.Of(("en", en), ("fa", fa));

    private static FormDefinition Form(int columns = 1, params FieldDescriptor[] fields) => new()
    {
        Id = "f", Title = T("Form", "فرم"), SubmitLabel = T("Save", "ذخیره"), Fields = fields, Columns = columns, Action = "/post"
    };

    private static FieldDescriptor F(string name) => new() { Name = name, Label = T(name, name) };

    private static string Render(FormDefinition def, FormState? state = null, string? rules = null)
        => UiTestRenderer.Instance.RenderAsync("form", new Dictionary<string, object?> { ["Definition"] = def, ["State"] = state ?? FormState.Empty, ["RequestToken"] = "tok", ["RulesJson"] = rules }, new System.Globalization.CultureInfo("en")).GetAwaiter().GetResult();

    [Fact]
    public void A_plain_form_has_no_grid_no_cells_and_no_rules()
    {
        var html = Render(Form(1, F("a"), F("b")));
        Assert.DoesNotContain("pems-form__grid", html);
        Assert.DoesNotContain("pems-form__cell", html);
        Assert.DoesNotContain("data-pems-rules", html);
        Assert.DoesNotContain("pems-form__errors", html);
    }

    [Fact]
    public void Two_columns_write_the_grid_and_a_wide_field_spans_both()
    {
        var html = Render(Form(2, F("a"), F("b") with { Span = 2 }));
        Assert.Contains("class=\"pems-form__grid\"", html);
        Assert.Contains("pems-form__cell pems-form__cell--span\" data-field=\"b\"", html);
        Assert.Contains("class=\"pems-form__cell\" data-field=\"a\"", html);
    }

    [Fact]
    public void Sections_group_fields_and_the_sticky_action_bar_keeps_cancel_and_submit_actions()
    {
        var def = Form(2, F("hidden") with { Hidden = true }, F("a"), F("b") with { Span = 2 }) with
        {
            Sections = [new() { Key = "main", Title = T("Main", "اصلی"), Fields = ["a", "b"] }],
            StickyActions = true,
            CancelUrl = "/p/list",
            CancelLabel = T("Cancel", "انصراف"),
            SubmitActions = [new() { Key = "draft", Label = T("Save draft", "ذخیره پیش‌نویس"), ActionKey = "save-draft" }]
        };

        var html = Render(def);
        Assert.Contains("<fieldset class=\"pems-form-section\">", html);
        Assert.Contains("<legend class=\"pems-form-section__title\">Main</legend>", html);
        Assert.Contains("pems-actionbar pems-actionbar--sticky", html);
        Assert.Contains("href=\"/p/list\"", html);
        Assert.Contains("name=\"__submit\" value=\"draft\"", html);
        Assert.Contains("data-field=\"hidden\"", html);
    }

    [Fact]
    public void Region_layout_composes_registered_grid_and_card_capabilities_without_changing_plain_sections()
    {
        var def = Form(2, F("a"), F("b"), F("c")) with
        {
            Layout = new()
            {
                Breakpoint = "lg",
                Gap = 3,
                Regions = [new() { Key = "main", Span = 8 }, new() { Key = "aside", Span = 4 }]
            },
            Sections =
            [
                new() { Key = "main-card", Title = T("Main", "اصلی"), Region = "main", Columns = 2, Presentation = FormSectionPresentation.Card, Fields = ["a", "b"] },
                new() { Key = "aside-card", Title = T("Aside", "کناری"), Region = "aside", Columns = 1, Presentation = FormSectionPresentation.Card, Fields = ["c"] }
            ]
        };

        var html = Render(def);
        Assert.Contains("class=\"row g-3\"", html);
        Assert.Contains("class=\"col-12 col-lg-8\"", html);
        Assert.Contains("class=\"col-12 col-lg-4\"", html);
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(html, "content-card pems-form-section-card").Count);
        Assert.Contains("pems-form-section pems-form-section--card", html);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(html, "pems-form__grid").Cast<System.Text.RegularExpressions.Match>());
    }

    [Fact]
    public void Consecutive_tab_sections_share_one_tab_strip_and_the_other_sections_stay_as_they_were()
    {
        // SCRUM-1015 (R3 TB-06, the baseline help article English and Persian tabs)
        var def = Form(1, F("code"), F("titleEn"), F("titleFa"), F("note")) with
        {
            Sections =
            [
                new() { Key = "head", Title = T("Head", "سر"), Fields = ["code"] },
                new() { Key = "en", Title = T("English", "انگلیسی"), Presentation = FormSectionPresentation.Tab, Fields = ["titleEn"] },
                new() { Key = "fa", Title = T("Persian", "فارسی"), Presentation = FormSectionPresentation.Tab, Fields = ["titleFa"] },
                new() { Key = "tail", Title = T("Tail", "ته"), Fields = ["note"] }
            ]
        };
        var html = Render(def);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(html, "data-pems-section-tabs").Cast<System.Text.RegularExpressions.Match>());
        Assert.Contains("data-bs-target=\"#f-section-en\"", html);
        Assert.Contains("data-bs-target=\"#f-section-fa\"", html);
        Assert.Matches("class=\"nav-link active\"[^>]*data-bs-target=\"#f-section-en\"|data-bs-target=\"#f-section-en\"[^>]*class=\"nav-link active\"|class=\"nav-link active\"[^>]*id=\"f-section-en-tab\"", html);
        Assert.Matches("class=\"tab-pane active\"[^>]*id=\"f-section-en\"", html);
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(html, "pems-form-section pems-form-section--tab").Count);
        Assert.Contains("pems-form-section__title visually-hidden", html);   // the tab names the section
        Assert.True(html.IndexOf("titleEn", StringComparison.Ordinal) > html.IndexOf("name=\"code\"", StringComparison.Ordinal));
        Assert.True(html.IndexOf("name=\"note\"", StringComparison.Ordinal) > html.IndexOf("titleFa", StringComparison.Ordinal));
        Assert.DoesNotContain("data-pems-section-tabs", Render(def with { Sections = [.. def.Sections!.Select(s => s with { Presentation = FormSectionPresentation.Plain })] }));
    }

    [Fact]
    public void The_tab_of_the_first_section_with_an_error_is_open_and_the_form_script_opens_a_closed_tab_for_the_browser_check()
    {
        var def = Form(1, F("titleEn"), F("titleFa")) with
        {
            Sections =
            [
                new() { Key = "en", Title = T("English", "انگلیسی"), Presentation = FormSectionPresentation.Tab, Fields = ["titleEn"] },
                new() { Key = "fa", Title = T("Persian", "فارسی"), Presentation = FormSectionPresentation.Tab, Fields = ["titleFa"] }
            ]
        };
        var html = Render(def, new FormState { Errors = new Dictionary<string, TranslatableText> { ["titleFa"] = T("Required", "لازم است") } });
        Assert.Matches("class=\"tab-pane active\"[^>]*id=\"f-section-fa\"", html);
        Assert.DoesNotMatch("class=\"tab-pane active\"[^>]*id=\"f-section-en\"", html);
        var js = File.ReadAllText(Path.Combine(Root(), "PEMS.UI", "wwwroot", "pems-form.js"));
        Assert.Contains("document.addEventListener('invalid', function (e) {", js);
        Assert.Contains("closest('[data-pems-section-tabs] .tab-pane:not(.active)')", js);
    }

    [Fact]
    public void A_field_with_a_visible_condition_is_a_cell_and_is_hidden_while_the_condition_is_false()
    {
        var def = Form(1, F("a"), F("b") with { Visible = "values.a == 'x'" });
        var hidden = Render(def, new FormState { Hidden = ["b"] });
        Assert.Matches("data-field=\"b\"[^>]*hidden", hidden);
        Assert.DoesNotMatch("data-field=\"b\"[^>]*hidden", Render(def));
    }

    [Fact]
    public void The_errors_of_the_form_and_the_rules_for_the_browser_are_written_when_given()
    {
        var html = Render(Form(1, F("a")), new FormState { FormErrors = [T("The dates do not match.", "تاریخ‌ها نمی‌خوانند.")] }, "{\"fields\":[]}");
        Assert.Contains("role=\"alert\"", html);
        Assert.Contains("The dates do not match.", html);
        Assert.Contains("data-pems-rules=", html);
    }

    [Fact]
    public void Side_panels_are_tabs_bound_to_their_fields_after_the_fields_or_in_their_layout_region()
    {
        var files = new FormPanel { Key = "files", Title = T("Documents", "اسناد"), Kind = "files", Field = "scan", Empty = T("No file yet.", "هنوز پرونده‌ای نیست.") };
        var thread = new FormPanel { Key = "thread", Title = T("Thread", "رشته"), Field = "senderId", Source = "/d/party-letters?f.partyId=eq:{value}", LabelField = "subject", SubField = "number", Href = "/p/letter?id={id}" };
        var plain = Form(1, F("scan") with { Kind = FieldKind.File }, F("senderId")) with { Panels = [files, thread] };

        var html = System.Net.WebUtility.HtmlDecode(Render(plain));
        Assert.Contains("data-pems-form-panels", html);
        Assert.Contains("data-bs-target=\"#f-panel-files\"", html);
        Assert.Contains("id=\"f-panel-thread\"", html);
        Assert.Contains("data-pems-panel=\"files\" data-pems-panel-field=\"scan\"", html);
        Assert.Contains("data-pems-panel-source=\"/d/party-letters?f.partyId=eq:{value}\" data-pems-panel-label=\"subject\" data-pems-panel-sub=\"number\" data-pems-panel-href=\"/p/letter?id={id}\"", html);
        Assert.Contains("No file yet.", html);
        Assert.True(html.IndexOf("data-pems-form-panels", StringComparison.Ordinal) > html.IndexOf("name=\"senderId\"", StringComparison.Ordinal));
        Assert.DoesNotContain("data-pems-form-panels", Render(Form(1, F("a"))));   // a form without panels keeps its markup

        var sided = plain with
        {
            Layout = new() { Regions = [new() { Key = "main", Span = 8 }, new() { Key = "side", Span = 4 }] },
            Sections = [new() { Key = "main", Title = T("Main", "اصلی"), Region = "main", Fields = ["scan", "senderId"] }],
            PanelsRegion = "side"
        };
        var inRegion = Render(sided);
        var side = inRegion.IndexOf("col-12 col-lg-4", StringComparison.Ordinal);
        Assert.True(side > 0 && inRegion.IndexOf("data-pems-form-panels", StringComparison.Ordinal) > side);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(inRegion, "data-pems-form-panels").Cast<System.Text.RegularExpressions.Match>());
    }

    [Fact]
    public void The_panels_script_builds_no_markup_from_strings_and_reads_only_local_addresses()
    {
        var js = File.ReadAllText(Path.Combine(Root(), "PEMS.UI", "wwwroot", "pems-form-panels.js"));
        Assert.DoesNotContain("innerHTML", js);
        Assert.DoesNotContain("insertAdjacentHTML", js);
        Assert.DoesNotMatch("https?://", js);
        Assert.Contains("URL.revokeObjectURL", js);
        foreach (var layout in new[] { "_Layout.cshtml", "_LayoutEmbed.cshtml" })
            Assert.Contains("pems-form-panels.js", File.ReadAllText(Path.Combine(Root(), "PEMS.Web", "Views", "Shared", layout)));
    }

    [Fact]
    public void An_item_rows_textarea_carries_its_columns_and_texts_for_the_script_and_keeps_its_name()
    {
        var items = F("items") with
        {
            Kind = FieldKind.TextArea,
            ItemRows = new()
            {
                Columns = [new() { Key = "description", Label = T("Description", "شرح") }, new() { Key = "part", Label = T("Part", "قطعه"), Kind = "lookup", Source = "/d/mr-part-lookup?q={q}", ValueField = "partNumber", Fill = new Dictionary<string, string> { ["description"] = "description" } }]
            }
        };
        var html = System.Net.WebUtility.HtmlDecode(Render(Form(1, items)));
        Assert.Contains("<textarea", html);
        Assert.Contains("name=\"items\"", html);
        Assert.Contains("\"key\":\"part\",\"label\":\"Part\",\"kind\":\"lookup\"", html);
        Assert.Contains("\"add\":\"Add item\"", html);
        Assert.Contains("(not catalogued)", html);
        Assert.DoesNotContain("data-pems-item-rows", Render(Form(1, F("notes") with { Kind = FieldKind.TextArea })));   // a plain textarea is unchanged
    }

    [Fact]
    public void The_item_rows_script_builds_no_markup_from_strings_keeps_the_line_format_and_reads_only_local_addresses()
    {
        var js = File.ReadAllText(Path.Combine(Root(), "PEMS.UI", "wwwroot", "pems-item-rows.js"));
        Assert.DoesNotContain("innerHTML", js);
        Assert.DoesNotContain("insertAdjacentHTML", js);
        Assert.DoesNotMatch("https?://", js);
        Assert.Contains("join(' | ')", js);
        foreach (var layout in new[] { "_Layout.cshtml", "_LayoutEmbed.cshtml" })
            Assert.Contains("pems-item-rows.js", File.ReadAllText(Path.Combine(Root(), "PEMS.Web", "Views", "Shared", layout)));
    }

    [Fact]
    public void A_reload_select_is_marked_for_the_form_script_and_other_selects_are_not()
    {
        var template = F("templateId") with { Kind = FieldKind.Select, Reload = true, Options = [new() { Value = "7", Label = T("RFI", "استعلام") }] };
        var html = Render(Form(1, template, F("category") with { Kind = FieldKind.Select, Options = [new() { Value = "a", Label = T("A", "الف") }] }));
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(html, "data-pems-reload").Cast<System.Text.RegularExpressions.Match>());
        Assert.Matches("name=\"templateId\"[^>]*data-pems-reload", html);
        var js = File.ReadAllText(Path.Combine(Root(), "PEMS.UI", "wwwroot", "pems-form.js"));
        Assert.Contains("data-pems-reload", js);
        Assert.Contains("searchParams.set(field.name, field.value)", js);
    }

    [Fact]
    public void A_first_line_suggestion_is_written_on_its_text_area_and_the_script_asks_only_when_that_line_changes()
    {
        // R4: the part request free text is the first line of the attributes text area
        var area = new FieldDescriptor { Name = "attributes", Label = T("Attributes", "مشخصات"), Kind = FieldKind.TextArea, Suggest = new() { Source = "/d/pc-class-suggestions?text={value}", Fill = new Dictionary<string, string> { ["technicalClassId"] = "id" }, FirstLine = true } };
        var html = System.Net.WebUtility.HtmlDecode(Render(Form(1, area, F("technicalClassId"))));
        Assert.Matches("<textarea[^>]*name=\"attributes\"[^>]*data-pems-watch", html);
        Assert.Contains("\"firstLine\":true", html);
        Assert.DoesNotContain("firstLine", System.Net.WebUtility.HtmlDecode(Render(Form(1, F("partName") with { Suggest = area.Suggest! with { FirstLine = false } }, F("technicalClassId")))));
        var js = File.ReadAllText(Path.Combine(Root(), "PEMS.UI", "wwwroot", "pems-field-watch.js"));
        Assert.Contains("if (firstLine) { var now = current(); if (now === lastLine) return; lastLine = now; }", js);
    }

    [Fact]
    public void A_suggestion_and_a_check_are_written_on_their_field_only_and_the_script_reads_local_sources_without_markup_strings()
    {
        // SCRUM-947 (R4): the technical-class suggestion and the duplicate check of the part request form
        var name = F("partName") with { Suggest = new() { Source = "/d/technical-classes?q={value}", Fill = new Dictionary<string, string> { ["classCode"] = "code" }, LabelField = "title" } };
        var mpn = F("mpn") with { Check = new() { Source = "/d/part-duplicates?mpn={value}&maker={maker}", Columns = ["code", "matchKind"], ToneField = "matchKind", Tones = new Dictionary<string, string> { ["exact"] = "danger" } } };
        var html = System.Net.WebUtility.HtmlDecode(Render(Form(1, name, F("classCode"), mpn, F("maker"))));
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(html, "data-pems-watch").Count);
        Assert.Matches("name=\"partName\"[^>]*data-pems-watch", html);
        Assert.Contains("\"fill\":{\"classCode\":\"code\"}", html);
        Assert.Contains("\"ambiguous\":\"{0} matches: choose one\"", html);
        Assert.Contains("\"tones\":{\"exact\":\"danger\"}", html);
        Assert.DoesNotContain("data-pems-watch", Render(Form(1, F("partName"))));   // a field without them is unchanged
        var js = File.ReadAllText(Path.Combine(Root(), "PEMS.UI", "wwwroot", "pems-field-watch.js"));
        Assert.DoesNotContain("innerHTML", js);
        Assert.DoesNotMatch("https?://", js);
        Assert.Contains("href.indexOf('/d/') === 0", js);
        Assert.Contains("if (mine !== seq) return;", js);   // a late answer for older text is dropped
        foreach (var layout in new[] { "_Layout.cshtml", "_LayoutEmbed.cshtml" })
            Assert.Contains("pems-field-watch.js", File.ReadAllText(Path.Combine(Root(), "PEMS.Web", "Views", "Shared", layout)));
    }

    [Fact]
    public void The_watch_item_rows_and_panel_templates_are_rendered_only_where_used_and_the_scripts_build_no_elements()
    {
        // SCRUM-1022: the three scripts clone server templates (pems-template.js) instead of document.createElement
        var watch = F("partName") with { Suggest = new() { Source = "/d/technical-classes?q={value}", Fill = new Dictionary<string, string> { ["classCode"] = "code" } } };
        var rows = F("items") with { Kind = FieldKind.TextArea, ItemRows = new() { Columns = [new() { Key = "description", Label = T("Description", "شرح") }] } };
        var panel = new FormPanel { Key = "files", Title = T("Documents", "اسناد"), Kind = "files", Field = "scan" };
        var html = Render(Form(1, watch, rows, F("scan") with { Kind = FieldKind.File }) with { Panels = [panel] });
        foreach (var name in new[] { "fw-box", "fw-suggest", "fw-pick", "fw-check", "fw-note", "fw-lines", "fw-line", "ir-box", "ir-head", "ir-row", "ir-cell", "ir-lookup", "ir-flag", "panel-file", "panel-pdf", "panel-image", "panel-rows", "panel-row", "panel-link" })
            Assert.Contains($"data-pems-template=\"{name}\"", html);
        Assert.DoesNotContain("data-pems-template", Render(Form(1, F("partName"), F("notes") with { Kind = FieldKind.TextArea })));   // no feature: the output is unchanged
        foreach (var script in new[] { "pems-field-watch.js", "pems-item-rows.js", "pems-form-panels.js" })
        {
            var js = File.ReadAllText(Path.Combine(Root(), "PEMS.UI", "wwwroot", script));
            Assert.DoesNotContain("createElement", js);
            Assert.Contains("PemsTemplate.clone", js);
        }
    }

    [Fact]
    public void A_form_that_saves_each_change_says_so_to_the_form_script_and_the_others_do_not()
    {
        // SCRUM-893 (TB-05b): the baseline permission matrix saved each tick at once
        var auto = new FormAutoSave { Submit = "save", Saved = T("Saved {0}", "ذخیره {0}"), Failed = T("Not saved", "ذخیره نشد") };
        Assert.Contains("data-pems-autosave-change", Render(Form(1, F("cells")) with { AutoSave = auto with { OnChange = true } }));
        Assert.DoesNotContain("data-pems-autosave-change", Render(Form(1, F("cells")) with { AutoSave = auto }));
        var js = File.ReadAllText(Path.Combine(Root(), "PEMS.UI", "wwwroot", "pems-form.js"));
        Assert.Contains("form.hasAttribute('data-pems-autosave-change')", js);
        Assert.Contains("if (onChange && state.changes !== at) soon();", js);   // a change made during a save is saved right after it
    }

    private static string RenderButton(string culture)
        => UiTestRenderer.Instance.RenderAsync("action-button", new Dictionary<string, object?> { ["Options"] = System.Text.Json.JsonSerializer.Deserialize<PEMS.UI.Components.ActionButtonOptions>(PEMS.UI.Manifest.ComponentSamples.Get("action-button")!.ToJsonString(), PemsJson.Options) }, new System.Globalization.CultureInfo(culture)).GetAwaiter().GetResult();

    [Fact]
    public void The_action_button_posts_the_values_to_the_action_host_with_the_token_and_asks_first()
    {
        var html = System.Net.WebUtility.HtmlDecode(RenderButton("en"));
        Assert.Contains("action=\"/a/department-create\"", html);
        Assert.Contains("name=\"__RequestVerificationToken\" value=\"t\"", html);
        Assert.Contains("name=\"id\" value=\"12\"", html);
        Assert.Contains("name=\"returnUrl\" value=\"/Department\"", html);
        Assert.Contains("data-pems-confirm=\"Create it?\"", html);
        Assert.Contains("btn btn-success", html);
        Assert.Contains("Create</button>", html);
        Assert.Contains("ایجاد", System.Net.WebUtility.HtmlDecode(RenderButton("fa")));
        Assert.True(new PEMS.UI.Manifest.ComponentManifestCatalog(new PEMS.UI.Rendering.PemsComponentRegistry()).Validate("action-button", PEMS.UI.Manifest.ComponentSamples.Get("action-button")!.ToJsonString()).IsValid);
    }

    [Fact]
    public void The_rules_script_is_loaded_after_the_expression_engine_and_changes_no_markup_by_itself()
    {
        var js = File.ReadAllText(Path.Combine(Root(), "PEMS.UI", "wwwroot", "pems-form-rules.js"));
        Assert.DoesNotContain("createElement", js);
        Assert.DoesNotContain("innerHTML", js);
        Assert.DoesNotMatch("https?://", js);
        var layout = File.ReadAllText(Path.Combine(Root(), "PEMS.Web", "Views", "Shared", "_Layout.cshtml"));
        Assert.True(layout.IndexOf("pems-expr.js", StringComparison.Ordinal) < layout.IndexOf("pems-form-rules.js", StringComparison.Ordinal));
        var css = File.ReadAllText(Path.Combine(Root(), "PEMS.UI", "wwwroot", "pems-views.css"));
        Assert.DoesNotMatch(@"(margin|padding|border)-(left|right)\s*:|(?<![\w-])(left|right)\s*:", css);
    }
}
