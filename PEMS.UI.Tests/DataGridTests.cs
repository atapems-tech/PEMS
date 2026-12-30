using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using PEMS.UI.Components;
using PEMS.UI.Manifest;

namespace PEMS.UI.Tests;

/// <summary>SCRUM-54: the grid component writes its frame and its configuration (columns, endpoint, every text in the language of the request); the script fills it from registered templates and uses logical CSS only.</summary>
public sealed class DataGridTests
{
    private static string Here([CallerFilePath] string p = "") => p;
    private static string Root() => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Here())!, ".."));
    private static string Read(params string[] parts) => File.ReadAllText(Path.Combine(new[] { Root() }.Concat(parts).ToArray()));

    private static DataGridOptions Sample()
    {
        var sample = ComponentSamples.Get("data-grid")!.ToJsonString();
        return System.Text.Json.JsonSerializer.Deserialize<DataGridOptions>(sample, PEMS.UI.Abstractions.PemsJson.Options)! with { Variant = "default" };
    }

    private static string Render(DataGridOptions options) => UiTestRenderer.Html<PemsDataGrid>(options);

    private static JsonObject Config(string html)
    {
        var start = html.IndexOf("data-config=\"", StringComparison.Ordinal) + "data-config=\"".Length;
        var json = System.Net.WebUtility.HtmlDecode(html[start..html.IndexOf('"', start)]);
        return (JsonObject)JsonNode.Parse(json)!;
    }

    [Fact]
    public void The_grid_is_one_element_with_its_configuration_and_its_whole_frame()
    {
        var html = Render(Sample());
        Assert.StartsWith("<div class=\"pems-grid\" id=\"items\" data-pems-grid=\"\" data-config=\"", html);
        var cfg = Config(html);
        Assert.Equal("/Items/Grid", (string?)cfg["url"]);
        Assert.Equal(4, ((JsonArray)cfg["columns"]!).Count);
        Assert.Equal("start", (string?)cfg["columns"]![0]!["pinned"]);
        Assert.True((bool)cfg["selectable"]!);
        Assert.Equal("items", (string?)cfg["viewsKey"]);
        Assert.Equal(100, (int)cfg["pageSize"]!);
        // the plain look: buttons with their texts, the search box in the toolbar, the filter row shown, no button for filters or counts
        foreach (var part in new[] { "data-act=\"columns\"", "aria-label=\"Columns\">Columns</button>", "data-slot=\"viewsBtn\"", "data-slot=\"scroller\"", "data-slot=\"bulk\"", "data-slot=\"pgSize\"" })
            Assert.Contains(part, html);
        Assert.Contains("<div class=\"pems-grid__filters\" role=\"row\" data-slot=\"filters\">", html);
        foreach (var none in new[] { "pems-grid__tool-icon", "pems-grid__search-wrap", "data-act=\"filters\"", "data-act=\"summary\"", "data-act=\"pageFilters\"", "\"pems-grid__pane\"" })
            Assert.DoesNotContain(none, html);
    }

    [Fact]
    public void In_the_looks_with_icon_tools_the_search_box_and_the_filter_row_wait_behind_their_buttons()
    {
        foreach (var look in new[] { "minimal", "embedded" })
        {
            var html = Render(Sample() with { Variant = look });
            foreach (var act in new[] { "searchToggle", "filters", "columns", "density", "views" }) Assert.Contains($"data-act=\"{act}\"", html);
            Assert.Contains("pems-grid__search-pop", html);
            Assert.Contains("<div class=\"pems-grid__filters\" role=\"row\" hidden data-slot=\"filters\">", html);
            Assert.Contains("title=\"Columns\" aria-label=\"Columns\"><i class=\"bi bi-layout-three-columns\" aria-hidden=\"true\"></i></button>", html);
        }
    }

    [Fact]
    public void A_list_of_one_row_is_a_strip_and_with_actions_a_bar()
    {
        var strip = Render(Sample() with { PageSize = 1 });
        Assert.Contains("class=\"pems-grid pems-grid--single-row\"", strip);
        var bar = Render(Sample() with { PageSize = 1, Variant = "toolbar", Columns = [new GridColumn { Key = "_actions", Type = "actions" }] });
        Assert.Contains("class=\"pems-grid pems-grid--single-row pems-grid--action-bar\"", bar);
        Assert.DoesNotContain("data-act=\"searchToggle\"", Render(Sample() with { PageSize = 1, Variant = "minimal" }));
    }

    [Fact]
    public void Every_text_of_the_configuration_follows_the_language_of_the_render()
    {
        var options = Sample();
        var fa = UiTestRenderer.Instance.RenderAsync("data-grid", new Dictionary<string, object?> { ["Options"] = options }, new System.Globalization.CultureInfo("fa")).GetAwaiter().GetResult();
        var en = UiTestRenderer.Instance.RenderAsync("data-grid", new Dictionary<string, object?> { ["Options"] = options }, new System.Globalization.CultureInfo("en")).GetAwaiter().GetResult();
        Assert.Contains("placeholder=\"Search\" aria-label=\"Search\"", en);
        Assert.Equal("Code", (string?)Config(en)["columns"]![0]!["header"]);
        Assert.Contains("placeholder=\"جستجو\"", System.Net.WebUtility.HtmlDecode(fa));
        Assert.Equal("کد", (string?)Config(fa)["columns"]![0]!["header"]);
        Assert.Equal("{0} ردیف", (string?)Config(fa)["texts"]!["rows"]);
        Assert.Contains("title=\"Previous page\"", en);
        Assert.Equal("صفحه {0} از {1}", (string?)Config(fa)["texts"]!["page"]);
        Assert.Equal("Close the selected items?", (string?)Config(en)["bulkActions"]![0]!["confirm"]);
    }

    [Fact]
    public void The_options_are_checked_by_the_manifest_so_a_definition_cannot_name_an_unknown_property()
    {
        var catalog = new ComponentManifestCatalog(new PEMS.UI.Rendering.PemsComponentRegistry());
        var ok = ComponentSamples.Get("data-grid")!.ToJsonString();
        Assert.True(catalog.Validate("data-grid", ok).IsValid);
        var bad = JsonNode.Parse(ok)!.AsObject();
        bad["nonsense"] = 1;
        Assert.False(catalog.Validate("data-grid", bad.ToJsonString()).IsValid);
        bad.Remove("nonsense"); bad.Remove("columns");
        Assert.False(catalog.Validate("data-grid", bad.ToJsonString()).IsValid);   // columns are required
    }

    [Fact]
    public void An_actions_column_carries_its_row_actions_in_the_configuration_in_the_language_of_the_render()
    {
        var sample = Sample();
        var withActions = sample with
        {
            Columns = [.. sample.Columns, new GridColumn
            {
                Key = "_actions", Header = PEMS.UI.Abstractions.TranslatableText.Of(("en", "Actions"), ("fa", "عملیات")), Type = "actions", Sortable = false, Filterable = false,
                Actions =
                [
                    new GridRowAction { Key = "edit", Label = PEMS.UI.Abstractions.TranslatableText.Of(("en", "Edit"), ("fa", "ویرایش")), Url = "/f/x-edit/{id}" },
                    new GridRowAction { Key = "del", Label = PEMS.UI.Abstractions.TranslatableText.Of(("en", "Delete"), ("fa", "حذف")), Url = "/a/x-delete", Method = "post", Tone = "danger", ShowWhen = "row.system == false",
                        Confirm = PEMS.UI.Abstractions.TranslatableText.Of(("en", "Delete?"), ("fa", "حذف شود؟")) }
                ]
            }]
        };
        var en = Config(Render(withActions));
        var column = ((JsonArray)en["columns"]!).Last()!;
        Assert.Equal("actions", (string?)column["type"]);
        Assert.Equal(("Edit", "get", "/f/x-edit/{id}"), (((string?)column["actions"]![0]!["label"])!, ((string?)column["actions"]![0]!["method"])!, ((string?)column["actions"]![0]!["url"])!));
        Assert.Equal(("bi-pencil", null), ((string?)column["actions"]![0]!["icon"], (string?)column["actions"]![1]!["icon"]));   // the standard icon of the key; "del" has none
        Assert.Equal(("post", "danger", "row.system == false", "Delete?"), (((string?)column["actions"]![1]!["method"])!, ((string?)column["actions"]![1]!["tone"])!, ((string?)column["actions"]![1]!["showWhen"])!, ((string?)column["actions"]![1]!["confirm"])!));
        Assert.Equal("ویرایش", (string?)((JsonArray)Config(RenderIn(withActions, "fa"))["columns"]!).Last()!["actions"]![0]!["label"]);
        var js = UiScripts.Read("pems-grid");
        foreach (var feature in new[] { "runRowAction", "application/json", "showWhen", "dg-row-button" }) Assert.Contains(feature, js);
        Assert.Contains("window.location.assign(body.redirect)", js);
        Assert.Contains("actions: c.actions", js);                                  // the column keeps its actions when the script copies the columns
        Assert.True(new ComponentManifestCatalog(new PEMS.UI.Rendering.PemsComponentRegistry()).Validate("data-grid", System.Text.Json.JsonSerializer.Serialize(withActions, PEMS.UI.Abstractions.PemsJson.Options)).IsValid);
    }

    private static string RenderIn(DataGridOptions options, string culture)
        => UiTestRenderer.Instance.RenderAsync("data-grid", new Dictionary<string, object?> { ["Options"] = options }, new System.Globalization.CultureInfo(culture)).GetAwaiter().GetResult();

    [Fact]
    public void Link_columns_and_explicit_action_icons_reach_the_client_configuration()
    {
        var options = Sample() with
        {
            Columns =
            [
                new GridColumn
                {
                    Key = "documentNo", Header = PEMS.UI.Abstractions.TranslatableText.Of(("en", "Document no")), Href = "/p/eng-doc-details?id={id}",
                    Actions = [new GridRowAction { Key = "view", Label = PEMS.UI.Abstractions.TranslatableText.Of(("en", "View")), Url = "/p/eng-doc-details?id={id}", Icon = "bi-eye" }]
                }
            ]
        };

        var column = (JsonObject)Config(Render(options))["columns"]![0]!;
        Assert.Equal("/p/eng-doc-details?id={id}", (string?)column["href"]);
        Assert.Equal("bi-eye", (string?)column["actions"]![0]!["icon"]);
    }

    [Fact]
    public void A_row_action_says_its_group_whether_it_opens_the_row_and_whether_its_page_opens_in_a_dialog()
    {
        var actions = System.Text.Json.JsonSerializer.Deserialize<List<GridRowAction>>("""
            [{ "key": "open", "url": "/p/x?id={id}" }, { "key": "open", "url": "/p/x?id={id}", "opensRow": false },
             { "key": "sheet", "url": "/p/y?id={id}", "opensRow": true, "inDialog": true, "group": { "en": "Files", "fa": "فایل‌ها" } }]
            """, PEMS.UI.Abstractions.PemsJson.Options)!;
        var written = (JsonArray)Config(RenderIn(Sample() with { Columns = [new GridColumn { Key = "_actions", Type = "actions", Actions = actions }] }, "fa"))["columns"]![0]!["actions"]!;
        Assert.Equal([true, null, true], written.Select(a => (bool?)a!["opensRow"]));
        Assert.Equal([null, null, true], written.Select(a => (bool?)a!["inDialog"]));
        Assert.Equal([null, null, "فایل‌ها"], written.Select(a => (string?)a!["group"]));
    }

    [Fact]
    public void A_column_names_the_row_property_of_its_second_line_and_a_column_without_one_stays_as_it_was()
    {
        var header = PEMS.UI.Abstractions.TranslatableText.Of(("en", "Title"));
        var options = Sample() with { Columns = [new GridColumn { Key = "title", Header = header, SubtitleKey = "project" }, new GridColumn { Key = "no", Header = header }] };
        var columns = (JsonArray)Config(Render(options))["columns"]!;
        Assert.Equal("project", (string?)columns[0]!["subtitleKey"]);
        Assert.Null((string?)columns[1]!["subtitleKey"]);
    }

    [Fact]
    public void A_list_that_says_no_look_is_an_embedded_one_and_a_minimal_one_fits_the_window()
    {
        var said = Sample();
        var plain = new DataGridOptions { Id = said.Id, Url = said.Url, Columns = said.Columns };
        Assert.Equal(("embedded", null), (plain.Variant, plain.Fit));
        Assert.Equal("viewport", (plain with { Variant = "minimal" }).Fit);
        Assert.Equal("content", (plain with { Variant = "minimal", Fit = "content" }).Fit);
    }

    [Fact]
    public void A_grid_writes_its_variant_only_when_it_has_one()
    {
        var plain = Render(Sample());
        Assert.DoesNotContain("data-pems-variant", plain);
        Assert.Null(Config(plain)["variant"]);
        var moded = Render(Sample() with { Variant = "collapsible" });
        Assert.Contains("data-pems-variant=\"collapsible\"", moded);
        Assert.Equal("collapsible", (string?)Config(moded)["variant"]);
    }

    [Fact]
    public void A_grid_without_a_type_is_the_baseline_grid_and_the_SCRUM_846_look_is_the_type_minimal()
    {
        // SCRUM-937, Typed Baseline: the declared height, no counts, no links of the page
        var plain = Config(Render(Sample()));
        Assert.Null(plain["fit"]);
        Assert.Null(plain["facets"]);
        var js = UiScripts.Read("pems-grid");
        Assert.Contains("fitViewport: cfg.fit === 'viewport'", js);
        // no screen or id exceptions in the shared script and sheet (G-05..G-08)
        foreach (var exception in new[] { "root.id === 'equipments'", "equipment-discipline-counts", "#eng-doc-op-summary", "querySelector('#nav')", "#actions:not", "'جدید'" }) Assert.DoesNotContain(exception, js);
        var css = UiScripts.Sheets("pems-grid*");
        Assert.DoesNotContain("#nav", css);
        Assert.Contains("[data-pems-variant=\"strip\"]", css);
        Assert.Contains(".pems-grid[data-pems-variant=\"minimal\"] .pems-grid__hcell { color: var(--grid-muted); font-size: .78rem; text-transform: uppercase; }", css);
        Assert.Contains(".pems-grid[data-pems-variant=\"facets\"] .pems-grid__cell", css);
        Assert.DoesNotContain(".pems-grid__summary-dock .pems-grid__cell:hover", css);
    }

    [Fact]
    public void Fit_and_facets_reach_the_client_configuration_and_docked_links_are_a_declared_input()
    {
        var options = Sample() with
        {
            Fit = "viewport",
            Facets = new GridFacets { Field = "disciplineName", Source = "/d/equipment-discipline-counts" },
            DockLinks = new GridDockLinks { From = "actions", Icons = ["bi-plus-lg", "bi-upload"] },
        };
        var config = Config(Render(options));
        Assert.Equal("viewport", (string?)config["fit"]);
        Assert.Equal(("disciplineName", "/d/equipment-discipline-counts"), ((string?)config["facets"]!["field"], (string?)config["facets"]!["source"]));
        Assert.Null(config["dockLinks"]);   // the page engine writes the links, the script knows nothing of them
        Assert.Equal("All", (string?)config["texts"]!["all"]);
        Assert.Equal("همه", (string?)Config(RenderIn(options, "fa"))["texts"]!["all"]);
        Assert.True(new ComponentManifestCatalog(new PEMS.UI.Rendering.PemsComponentRegistry()).Validate("data-grid", System.Text.Json.JsonSerializer.Serialize(options, PEMS.UI.Abstractions.PemsJson.Options)).IsValid);
    }

    [Fact]
    public void Every_grid_offers_Reset_columns_which_forgets_the_remembered_layout_and_keeps_the_query()
    {
        // SCRUM-929: the baseline lists had "Reset columns"; the shared grid puts it last in its Columns panel, in both languages
        Assert.Equal("Reset columns", (string?)Config(Render(Sample()))["texts"]!["resetColumns"]);
        Assert.Equal("بازنشانی ستون‌ها", (string?)Config(RenderIn(Sample(), "fa"))["texts"]!["resetColumns"]);
        var js = UiScripts.Read("pems-grid");
        Assert.Contains("g.defaults = { cols: Grid.layoutOf(g.cols)", js);                 // the definition's layout, taken before the remembered one is applied
        Assert.True(js.IndexOf("g.defaults = {", StringComparison.Ordinal) < js.IndexOf("var kept = Grid.store(g.stateKey);", StringComparison.Ordinal));
        Assert.Contains("window.localStorage.removeItem(g.stateKey)", js);
        Assert.Contains("function () { Grid.resetColumns(g); }", js);
        Assert.Contains("choice(g, g.T.resetColumns || 'Reset columns'", js);    // a button: keyboard reachable, RTL from the panel
    }

    [Fact]
    public void The_pager_has_the_baseline_First_Last_Rows_per_page_and_Showing_texts_in_each_language()
    {
        // SCRUM-937 re-audit: the baseline lists showed First, Previous, Next, Last, "Rows per page" and "Showing 1-20 of 57 records"
        var html = Render(Sample());
        Assert.Contains("data-act=\"firstPage\" data-slot=\"firstBtn\" title=\"First page\"", html);
        Assert.Contains("data-act=\"lastPage\" data-slot=\"lastBtn\" title=\"Last page\"", html);
        Assert.Contains(">Rows per page</span>", html);
        Assert.Equal("Showing {0}-{1} of {2} records", (string?)Config(html)["texts"]!["showing"]);
        Assert.Equal("نمایش {0} تا {1} از {2} رکورد", (string?)Config(RenderIn(Sample(), "fa"))["texts"]!["showing"]);
        var js = UiScripts.Read("pems-grid");
        Assert.Contains("firstPage: 1, lastPage: last", js);
        Assert.Contains("fmt(T.showing, number(", js);
    }

    [Fact]
    public void A_badge_column_may_map_each_value_to_a_tone_and_without_a_map_keeps_the_guess_from_the_word()
    {
        // SCRUM-942, SCRUM-943: the baseline inspections and permits coloured Alert, Normal and DueSoon by value, which no word guess can know
        var header = PEMS.UI.Abstractions.TranslatableText.Of(("en", "Status"), ("fa", "وضعیت"));
        var tones = new Dictionary<string, string> { ["Alert"] = "danger", ["DueSoon"] = "warning", ["Normal"] = "success" };
        var config = Config(Render(Sample() with { Columns = [new GridColumn { Key = "status", Header = header, Type = "badge", Tones = tones, ToneField = "statusKey" }, new GridColumn { Key = "plain", Header = header, Type = "badge" }] }));
        Assert.Equal("danger", (string?)config["columns"]![0]!["tones"]!["Alert"]);
        Assert.Equal("statusKey", (string?)config["columns"]![0]!["toneField"]);
        Assert.Null(config["columns"]![1]!["tones"]);
        var js = UiScripts.Read("pems-grid");
        Assert.Contains("tones: c.tones || null", js);
        Assert.DoesNotContain("badgeTone", js);   // SCRUM-1417: nothing is guessed from the words of a value
        Assert.Contains("toneField: c.toneField || null", js);
        Assert.Contains("/^(success|danger|warning|info|primary|accent|neutral)$/", js);   // unknown word: no colour
    }

    [Fact]
    public void A_list_draws_its_second_line_from_a_template_and_a_counts_button_folds_the_strip()
    {
        var js = UiScripts.Read("pems-grid");
        Assert.Contains("g.summary.hidden = !g.summary.hidden", js);
        Assert.Contains("data-pems-template=\"dg-subtitle\"", Read("PEMS.UI", "Components", "PemsScriptTemplates.razor"));
        Assert.Contains("'dg-subtitle'", js);
    }

    [Fact]
    public void The_script_builds_markup_only_from_registered_templates_and_the_sheet_uses_logical_properties()
    {
        var js = UiScripts.Read("pems-grid");
        Assert.DoesNotContain("createElement", js);
        Assert.DoesNotContain("innerHTML", js);
        Assert.DoesNotMatch("https?://", js);
        foreach (var name in new[] { "dg-hcell", "dg-fcell", "dg-row", "dg-cell", "dg-check", "dg-menu-item", "dg-menu-group", "dg-view-item", "dg-bulk-action", "dg-cell-actions", "dg-row-link", "dg-row-button", "dg-row-icon", "dg-row-more", "dg-view-option" })
        {
            Assert.Contains("'" + name + "'", js);
            Assert.Contains($"data-pems-template=\"{name}\"", Read("PEMS.UI", "Components", "PemsScriptTemplates.razor"));
        }
        foreach (var feature in new[] { "RequestVerificationToken", "allMatching", "viewsKey", "localStorage", "OVERSCAN", "pageSize" }) Assert.Contains(feature, js);
        foreach (var regression in new[] { "dg-menu-group", "logicalPage", "summary, details" }) Assert.Contains(regression, js);
        var css = UiScripts.Sheets("pems-grid*");
        Assert.DoesNotMatch(@"(margin|padding|border)-(left|right)\s*:|(?<![\w-])(left|right)\s*:", css);
        Assert.DoesNotMatch("#[0-9a-fA-F]{3,8}\\b", css);   // theme tokens only
        Assert.DoesNotContain(".pems-grid--single-row .pems-grid__scroller {\n    overflow: visible", css);
        Assert.Contains("overflow-x: auto !important", css);
    }

    [Fact]
    public void The_layout_loads_the_sheet_and_the_script_after_the_template_script()
    {
        var layout = Read("PEMS.Web", "Views", "Shared", "_Layout.cshtml");
        Assert.Contains("pems-grid.css", layout);
        Assert.True(layout.IndexOf("pems-template.js", StringComparison.Ordinal) < layout.IndexOf("pems-grid.js", StringComparison.Ordinal));
    }

    [Fact]
    public void A_page_may_write_only_the_texts_it_changes_and_the_rest_keep_their_defaults()
    {
        // R4/R2 of the Typed Baseline: a texts block with one text no longer fails for the eighteen it leaves out
        var json = "{\"empty\":{\"en\":\"No letters\",\"fa\":\"نامه‌ای نیست\"}}";
        var texts = System.Text.Json.JsonSerializer.Deserialize<GridTexts>(json, PEMS.UI.Abstractions.PemsJson.Options)!;
        Assert.Equal("No letters", texts.Empty.Texts["en"]);
        Assert.Equal(GridTexts.Default.Search, texts.Search);
        var config = Config(Render(Sample() with { Texts = texts }))["texts"]!;
        Assert.Equal("No letters", (string?)config["empty"]); Assert.Equal("Columns", (string?)config["columns"]);
    }

    [Fact]
    public void A_column_link_may_carry_another_value_of_the_row()
    {
        // R2 of the Typed Baseline: a column links with {raw.field} as a row action does (the title opens /p/letter-details?id={raw.letterId})
        var js = UiScripts.Read("pems-grid");
        Assert.Contains("Grid.actionUrl(g, { url: c.href.split('{value}').join(encodeURIComponent(String(v))) }, item)", js);
        Assert.Contains("if (!url) return null;", js);
    }

    [Fact]
    public void A_grid_without_settings_keeps_its_configuration_and_a_grid_with_them_carries_the_personal_choices()
    {
        // SCRUM-845 (R2 F-e, the baseline letters settings): reading pane, mark read on open, ask before the delete, page size; only a grid that declares them
        Assert.Null(Config(Render(Sample()))["settings"]);
        var options = Sample() with
        {
            Settings = new GridSettings { PreviewUrl = "/p/letter-details?id={raw.letterId}", Pane = "side", MarkReadAction = "read", ConfirmAction = "trash", Confirm = false, PageSizes = [50, 20, 0, 50] }
        };
        var s = Config(Render(options))["settings"]!;
        Assert.Equal("/p/letter-details?id={raw.letterId}", (string?)s["previewUrl"]);
        Assert.Equal(("side", "read", "trash"), ((string?)s["pane"], (string?)s["markReadAction"], (string?)s["confirmAction"]));
        Assert.True((bool)s["markRead"]!); Assert.False((bool)s["confirm"]!);
        Assert.Equal(new[] { 20, 50 }, ((JsonArray)s["pageSizes"]!).Select(n => (int)n!));
        Assert.Equal("Reading pane", (string?)s["texts"]!["readingPane"]);
        Assert.Equal("پنل خواندن", (string?)Config(RenderIn(options, "fa"))["settings"]!["texts"]!["readingPane"]);
        var html = Render(options);
        foreach (var part in new[] { "data-act=\"pane\"", "data-act=\"settings\"", "<div class=\"pems-grid__body\">", "<aside class=\"pems-grid__pane\" hidden", "<option value=\"20\">20</option>" })
            Assert.Contains(part, html);
        Assert.Contains("<option value=\"100\">100</option>", html);   // the size in use is always a choice
        Assert.True(new ComponentManifestCatalog(new PEMS.UI.Rendering.PemsComponentRegistry()).Validate("data-grid", System.Text.Json.JsonSerializer.Serialize(options, PEMS.UI.Abstractions.PemsJson.Options)).IsValid);
    }

    [Theory]
    [InlineData("https://evil.example/p/x")]
    [InlineData("//evil.example/p/x")]
    [InlineData("javascript:alert(1)")]
    public void The_reading_pane_shows_only_a_page_of_this_site_and_an_unknown_pane_is_off(string address)
    {
        var s = Config(Render(Sample() with { Settings = new GridSettings { PreviewUrl = address, Pane = "bottom" } }))["settings"]!;
        Assert.Null(s["previewUrl"]);
        Assert.Equal("off", (string?)s["pane"]);
    }

    [Fact]
    public void The_script_keeps_the_choices_per_user_and_builds_the_panel_from_templates()
    {
        var js = UiScripts.Read("pems-grid");
        Assert.Contains("g.prefsKey = 'PemsGrid.settings.' + g.root.id;", js);
        Assert.Contains("cfg.viewsKey + '.settings'", js);                                     // on the server: the saved views store, scope user
        Assert.Contains("Grid.postForm('/a/grid-view-save', { viewsKey: g.serverPrefsKey, name: 'settings', scope: 'user'", js);
        Assert.Contains("keepalive: true", js);                                              // mark read survives leaving the page
        Assert.Contains("a.key === g.S.confirmAction && g.prefs.confirm === false", js);
        Assert.Contains("!g.prefs.keys", js);
        var templates = Read("PEMS.UI", "Components", "PemsScriptTemplates.razor");
        foreach (var name in new[] { "dg-setting-select", "dg-setting-check" })
        {
            Assert.Contains("'" + name + "'", js);
            Assert.Contains($"data-pems-template=\"{name}\"", templates);
        }
    }

    [Fact]
    public void Wave1_fixes_emit_size_embedded_variant_ltr_rtl_pager_valid_tokens_focus_and_abort_guards()
    {
        var html = Render(Sample() with { Variant = "embedded", Size = "sm" });
        Assert.Contains("data-pems-variant=\"embedded\"", html);
        Assert.Contains("data-pems-size=\"sm\"", html);

        foreach (var part in new[] { "bi bi-chevron-double-left", "bi bi-chevron-double-right", "class=\"pems-grid__rows\" role=\"rowgroup\"" }) Assert.Contains(part, html);

        var css = UiScripts.Sheets("pems-grid*");
        Assert.DoesNotContain("var(--pems-border)", css);
        Assert.DoesNotContain("var(--pems-hover", css);
        Assert.Contains("[dir=\"rtl\"] .pems-grid__pg-btn > i", css);
        Assert.Contains("--_row-bg", css);
        Assert.Contains(".pems-grid__more.is-dropup .pems-grid__more-menu", css);
        Assert.Contains(".pems-grid[data-pems-variant=\"embedded\"]", css);
        Assert.Contains(".pems-grid[data-pems-size=\"sm\"]", css);

        var js = UiScripts.Read("pems-grid");
        Assert.Contains("AbortController", js);
        Assert.Contains("Grid.syncHeader(g)", js);
        Assert.Contains("is-dropup", js);
        Assert.Contains("Dom.day(v)", js);   // the calendar of the page, from pems-dom.js
    }
}
