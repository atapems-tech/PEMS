using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using PEMS.UI.Components;
using PEMS.UI.Manifest;

namespace PEMS.UI.Tests;

/// <summary>SCRUM-54: the grid component writes its configuration (columns, endpoint, every text in the language of the request); the script builds all markup from registered templates and uses logical CSS only.</summary>
public sealed class DataGridTests
{
    private static string Here([CallerFilePath] string p = "") => p;
    private static string Root() => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Here())!, ".."));
    private static string Read(params string[] parts) => File.ReadAllText(Path.Combine(new[] { Root() }.Concat(parts).ToArray()));

    private static DataGridOptions Sample()
    {
        var sample = ComponentSamples.Get("data-grid")!.ToJsonString();
        return System.Text.Json.JsonSerializer.Deserialize<DataGridOptions>(sample, PEMS.UI.Abstractions.PemsJson.Options)!;
    }

    private static string Render(DataGridOptions options) => UiTestRenderer.Html<PemsDataGrid>(options);

    private static JsonObject Config(string html)
    {
        var start = html.IndexOf("data-config=\"", StringComparison.Ordinal) + "data-config=\"".Length;
        var json = System.Net.WebUtility.HtmlDecode(html[start..html.IndexOf('"', start)]);
        return (JsonObject)JsonNode.Parse(json)!;
    }

    [Fact]
    public void The_grid_is_one_element_with_its_configuration_and_nothing_else_the_script_builds_the_rest()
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
    }

    [Fact]
    public void Every_text_of_the_configuration_follows_the_language_of_the_render()
    {
        var options = Sample();
        var fa = UiTestRenderer.Instance.RenderAsync("data-grid", new Dictionary<string, object?> { ["Options"] = options }, new System.Globalization.CultureInfo("fa")).GetAwaiter().GetResult();
        var en = UiTestRenderer.Instance.RenderAsync("data-grid", new Dictionary<string, object?> { ["Options"] = options }, new System.Globalization.CultureInfo("en")).GetAwaiter().GetResult();
        Assert.Equal("Search", (string?)Config(en)["texts"]!["search"]);
        Assert.Equal("Code", (string?)Config(en)["columns"]![0]!["header"]);
        Assert.Equal("جستجو", (string?)Config(fa)["texts"]!["search"]);
        Assert.Equal("کد", (string?)Config(fa)["columns"]![0]!["header"]);
        Assert.Equal("{0} ردیف", (string?)Config(fa)["texts"]!["rows"]);
        Assert.Equal("Previous page", (string?)Config(en)["texts"]!["previous"]);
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
        // SCRUM-937, Typed Baseline: text toolbar buttons, the filter row shown, the plain search box, nothing docked, the declared height
        var plain = Config(Render(Sample()));
        Assert.Null(plain["fit"]);
        Assert.Null(plain["facets"]);
        Assert.Null(plain["dockLinks"]);
        var js = UiScripts.Read("pems-grid");
        Assert.Contains("if (g.look.iconTools) return;", js);
        Assert.Contains("if (!g.look.filterToggle) { el.filterRow.hidden = false;", js);
        Assert.Contains("if (!g.look.searchIcon)", js);
        Assert.Contains("if (g.singleRow || !host || !g.look.dock) return;", js);
        Assert.Contains("fitViewport: cfg.fit === 'viewport'", js);
        // no screen or id exceptions in the shared script and sheet (G-05..G-08)
        foreach (var exception in new[] { "root.id === 'equipments'", "equipment-discipline-counts", "#eng-doc-op-summary", "querySelector('#nav')", "#actions:not", "'جدید'" }) Assert.DoesNotContain(exception, js);
        var css = Read("PEMS.UI", "wwwroot", "pems-grid.css");
        Assert.DoesNotContain("#nav", css);
        Assert.Contains("[data-pems-variant=\"strip\"]", css);
        Assert.Contains(".pems-grid[data-pems-variant=\"minimal\"] .pems-grid__hcell { color: var(--grid-muted); font-size: .78rem; text-transform: uppercase; }", css);
        Assert.Contains(".pems-grid[data-pems-variant=\"facets\"] .pems-grid__cell", css);
        Assert.DoesNotContain(".pems-grid__summary-dock .pems-grid__cell:hover", css);
    }

    [Fact]
    public void Fit_facets_and_docked_links_are_declared_inputs_that_reach_the_client_configuration()
    {
        var options = Sample() with
        {
            Fit = "viewport",
            Facets = new GridFacets { Field = "disciplineName", Source = "/d/equipment-discipline-counts" },
            DockLinks = new GridDockLinks { From = "actions", To = "nav", Icons = ["plus", "excel"] },
        };
        var config = Config(Render(options));
        Assert.Equal("viewport", (string?)config["fit"]);
        Assert.Equal(("disciplineName", "/d/equipment-discipline-counts"), ((string?)config["facets"]!["field"], (string?)config["facets"]!["source"]));
        Assert.Equal(("actions", "nav", "nav"), ((string?)config["dockLinks"]!["from"], (string?)config["dockLinks"]!["to"], (string?)config["dockLinks"]!["nav"]));
        Assert.Equal("excel", (string?)config["dockLinks"]!["icons"]![1]);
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
        var en = Config(Render(Sample()))["texts"]!;
        Assert.Equal("First page", (string?)en["first"]); Assert.Equal("Last page", (string?)en["last"]);
        Assert.Equal("Showing {0}-{1} of {2} records", (string?)en["showing"]);
        Assert.Equal("نمایش {0} تا {1} از {2} رکورد", (string?)Config(RenderIn(Sample(), "fa"))["texts"]!["showing"]);
        var js = UiScripts.Read("pems-grid");
        Assert.Contains("firstPage: 1, lastPage: last", js);
        Assert.Contains("pgLabel: T.pageSize || ''", js);
        Assert.Contains("fmt(T.showing, number(", js);
        var templates = Read("PEMS.UI", "Components", "PemsScriptTemplates.razor");
        Assert.Contains("data-act=\"firstPage\" data-slot=\"firstBtn\"", templates);
        Assert.Contains("data-act=\"lastPage\" data-slot=\"lastBtn\"", templates);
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
    public void The_summary_button_has_a_text_in_each_language_and_the_script_shows_a_docked_strip_only_through_it()
    {
        var options = Sample();
        var fa = UiTestRenderer.Instance.RenderAsync("data-grid", new Dictionary<string, object?> { ["Options"] = options }, new System.Globalization.CultureInfo("fa")).GetAwaiter().GetResult();
        var en = UiTestRenderer.Instance.RenderAsync("data-grid", new Dictionary<string, object?> { ["Options"] = options }, new System.Globalization.CultureInfo("en")).GetAwaiter().GetResult();
        Assert.Equal("Summary counts", (string?)Config(en)["texts"]!["summary"]);
        Assert.Equal("خلاصه آمار", (string?)Config(fa)["texts"]!["summary"]);
        var js = UiScripts.Read("pems-grid");
        Assert.Contains("strip.hidden = true", js);
        Assert.Contains("g.summary.hidden = !g.summary.hidden", js);   // Typed Baseline 2026-12-02: only a strip of variant collapsible starts hidden (SCRUM-1024)
        Assert.Contains("minimal: { iconTools: true, filterToggle: true, searchIcon: true, dock: true }", js);
        Assert.Contains("summary: function (g, button)", js);
        Assert.Contains("isActionStrip(strip)", js);   // an action bar is never docked as the summary strip
        Assert.Contains("c.type === 'actions'", js);
        var templates = Read("PEMS.UI", "Components", "PemsScriptTemplates.razor");
        Assert.Contains("data-act=\"summary\"", templates);
        Assert.Contains("data-pems-template=\"dg-subtitle\"", templates);
        Assert.Contains("'dg-subtitle'", js);
    }

    [Fact]
    public void The_script_builds_markup_only_from_registered_templates_and_the_sheet_uses_logical_properties()
    {
        var js = UiScripts.Read("pems-grid");
        Assert.DoesNotContain("createElement", js);
        Assert.DoesNotContain("innerHTML", js);
        Assert.DoesNotMatch("https?://", js);
        foreach (var name in new[] { "dg-root", "dg-hcell", "dg-fcell", "dg-row", "dg-cell", "dg-check", "dg-menu-item", "dg-menu-group", "dg-view-item", "dg-bulk-action", "dg-cell-actions", "dg-row-link", "dg-row-button", "dg-row-icon", "dg-row-more", "dg-view-option" })
        {
            Assert.Contains("'" + name + "'", js);
            Assert.Contains($"data-pems-template=\"{name}\"", Read("PEMS.UI", "Components", "PemsScriptTemplates.razor"));
        }
        foreach (var feature in new[] { "RequestVerificationToken", "allMatching", "viewsKey", "localStorage", "OVERSCAN", "pageSize" }) Assert.Contains(feature, js);
        foreach (var regression in new[] { "dg-menu-group", "logicalPage", "summary, details" }) Assert.Contains(regression, js);
        var css = Read("PEMS.UI", "wwwroot", "pems-grid.css");
        Assert.DoesNotMatch(@"(margin|padding|border)-(left|right)\s*:|(?<![\w-])(left|right)\s*:", css);
        Assert.DoesNotMatch("#[0-9a-fA-F]{3,8}\\b", css);   // theme tokens only
        Assert.DoesNotContain(".pems-grid--single-row .pems-grid__scroller {\r\n    overflow: visible", css);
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
        Assert.Equal("No letters", (string?)config["empty"]); Assert.Equal("Search", (string?)config["search"]);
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
    public void The_script_keeps_the_choices_per_user_and_builds_the_panel_and_the_pane_from_templates()
    {
        var js = UiScripts.Read("pems-grid");
        Assert.Contains("g.prefsKey = 'PemsGrid.settings.' + g.root.id;", js);
        Assert.Contains("cfg.viewsKey + '.settings'", js);                                     // on the server: the saved views store, scope user
        Assert.Contains("Grid.postForm('/a/grid-view-save', { viewsKey: g.serverPrefsKey, name: 'settings', scope: 'user'", js);
        Assert.Contains("keepalive: true", js);                                              // mark read survives leaving the page
        Assert.Contains("a.key === g.S.confirmAction && g.prefs.confirm === false", js);
        Assert.Contains("!g.prefs.keys", js);
        var templates = Read("PEMS.UI", "Components", "PemsScriptTemplates.razor");
        foreach (var name in new[] { "dg-settings-btn", "dg-setting-select", "dg-setting-check", "dg-body", "dg-pane" })
        {
            Assert.Contains("'" + name + "'", js);
            Assert.Contains($"data-pems-template=\"{name}\"", templates);
        }
    }

    [Fact]
    public void A_grid_without_row_details_keeps_its_configuration_and_a_grid_with_them_names_the_items_and_their_columns()
    {
        // SCRUM-947 (R4, the baseline MRS import review): a count button per row opens the original Excel headers of the row under it
        Assert.Null(Config(Render(Sample()))["rowDetail"]);
        var options = Sample() with
        {
            RowDetail = new GridRowDetail
            {
                Key = "metadata",
                Columns =
                [
                    new GridDetailColumn { Key = "originalHeader", Header = PEMS.UI.Abstractions.TranslatableText.Of(("en", "Original Excel header"), ("fa", "سرستون اصلی اکسل")) },
                    new GridDetailColumn { Key = "canonicalField", Header = PEMS.UI.Abstractions.TranslatableText.Of(("en", "Canonical field"), ("fa", "فیلد استاندارد")) },
                    new GridDetailColumn { Key = "value", Header = PEMS.UI.Abstractions.TranslatableText.Of(("en", "Value"), ("fa", "مقدار")) }
                ]
            }
        };
        var d = Config(Render(options))["rowDetail"]!;
        Assert.Equal(("metadata", "metadata", "{0}"), ((string?)d["key"], (string?)d["column"], (string?)d["toggle"]));   // the button sits in the column of the same name
        Assert.Equal(new[] { "originalHeader", "canonicalField", "value" }, ((JsonArray)d["columns"]!).Select(c => (string?)c!["key"]));
        Assert.Equal("سرستون اصلی اکسل", (string?)Config(RenderIn(options, "fa"))["rowDetail"]!["columns"]![0]!["header"]);
        Assert.Equal("status", (string?)Config(Render(options with { RowDetail = options.RowDetail! with { Column = "status" } }))["rowDetail"]!["column"]);
        Assert.Null(Config(Render(options with { RowDetail = options.RowDetail! with { Columns = [] } }))["rowDetail"]);   // nothing to show: no button
        Assert.True(new ComponentManifestCatalog(new PEMS.UI.Rendering.PemsComponentRegistry()).Validate("data-grid", System.Text.Json.JsonSerializer.Serialize(options, PEMS.UI.Abstractions.PemsJson.Options)).IsValid);
    }

    [Fact]
    public void The_script_opens_a_row_detail_under_its_row_from_templates_and_keeps_the_scroll_window_right()
    {
        var js = UiScripts.Read("pems-grid");
        Assert.Contains("if (item && g.detail && c.key === g.detail.column) cell = Grid.detailCell(g, c, item, at);", js);
        Assert.Contains("(count * height + Grid.heightBefore(g, Infinity)) + 'px'", js);    // opened tables lengthen the list
        Assert.Contains("'translateY(' + (part.first * height + Grid.heightBefore(g, part.first)) + 'px)'", js);
        Assert.Contains("opened: {}", js);                                                       // a new search or sort closes them
        var templates = Read("PEMS.UI", "Components", "PemsScriptTemplates.razor");
        foreach (var name in new[] { "dg-detail-toggle", "dg-detail", "dg-detail-hcell", "dg-detail-row", "dg-detail-cell" })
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

        var templates = Read("PEMS.UI", "Components", "PemsScriptTemplates.razor");
        Assert.Contains("data-act=\"firstPage\" data-slot=\"firstBtn\"><i class=\"bi bi-chevron-double-left\"", templates);
        Assert.Contains("data-act=\"lastPage\" data-slot=\"lastBtn\"><i class=\"bi bi-chevron-double-right\"", templates);
        Assert.Contains("class=\"pems-grid__rows\" role=\"rowgroup\"", templates);

        var css = Read("PEMS.UI", "wwwroot", "pems-grid.css");
        Assert.DoesNotContain("var(--pems-border)", css);
        Assert.DoesNotContain("var(--pems-hover", css);
        Assert.Contains("[dir=\"rtl\"] .pems-grid__pg-btn > i", css);
        Assert.Contains("--_row-bg", css);
        Assert.Contains(".pems-grid__more.is-dropup .pems-grid__more-menu", css);
        Assert.Contains(".pems-grid[data-pems-variant=\"embedded\"]", css);
        Assert.Contains(".pems-grid[data-pems-size=\"sm\"]", css);

        var js = UiScripts.Read("pems-grid");
        Assert.Contains("embedded:", js);
        Assert.Contains("AbortController", js);
        Assert.Contains("Grid.syncHeader(g)", js);
        Assert.Contains("is-dropup", js);
        Assert.Contains("PERSIAN_DATE", js);
    }
}
