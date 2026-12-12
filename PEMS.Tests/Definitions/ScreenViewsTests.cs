using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.UI.Abstractions;
using PEMS.UI.Components;
using PEMS.UI.Manifest;
using PEMS.UI.Rendering;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1294 (E2 IB2 of SCRUM-1250): the <c>view</c> of a screen, a short, checked block that expands to the existing <c>data-view</c> and <c>pems-org-chart</c> inputs (default fa/en texts, the
/// model-view source of the screen, <c>workflow.move</c> for a board on a status, the screen's <c>view.move</c> otherwise, or a named action). The binding into the derived pages is A13.
/// Synthetic data only.
/// </summary>
public sealed class ScreenViewsTests
{
    private const string Ticket = """
        { "titleField": "title",
          "fields": [
            { "slug": "title", "type": "text", "maxLength": 120, "title": { "en": "Title", "fa": "عنوان" } },
            { "slug": "number", "type": "text", "maxLength": 20, "title": { "en": "Number", "fa": "شماره" } },
            { "slug": "planned-start", "type": "datetime", "title": { "en": "Planned start", "fa": "شروع برنامه" } },
            { "slug": "planned-finish", "type": "datetime", "title": { "en": "Planned finish", "fa": "پایان برنامه" } },
            { "slug": "assigned-team", "type": "lookup", "target": "desk.team", "title": { "en": "Team", "fa": "تیم" } },
            { "slug": "stage", "type": "status", "title": { "en": "Stage", "fa": "مرحله" } },
            { "slug": "priority", "type": "choice", "title": { "en": "Priority", "fa": "اولویت" },
              "choices": [ { "slug": "low", "title": { "en": "Low", "fa": "کم" } }, { "slug": "high", "title": { "en": "High", "fa": "زیاد" } } ] },
            { "slug": "parent", "type": "lookup", "target": "desk.ticket", "title": { "en": "Parent", "fa": "والد" } },
            { "slug": "team-lead", "type": "lookup", "target": "desk.team", "title": { "en": "Lead team", "fa": "تیم راهبر" } },
            { "slug": "is-overdue", "type": "bool", "title": { "en": "Overdue", "fa": "عقب‌افتاده" } } ] }
        """;

    private const string Team = """{ "titleField": "name", "fields": [ { "slug": "name", "type": "text", "maxLength": 80, "title": { "en": "Name", "fa": "نام" } } ] }""";

    private const string Flow = """
        { "slug": "review", "model": "ticket",
          "statuses": [
            { "slug": "open", "title": { "en": "Open", "fa": "باز" }, "initial": true },
            { "slug": "old", "title": { "en": "Old", "fa": "قدیمی" }, "retired": true },
            { "slug": "closed", "title": { "en": "Closed", "fa": "بسته" }, "final": true } ],
          "transitions": [ { "slug": "close", "title": { "en": "Close", "fa": "بستن" }, "from": [ "open" ], "to": "closed" } ] }
        """;

    private static ModelInfo Info() => ModelInfo.From(new PublishedDefinition("model", "desk.ticket", "core", 1, Ticket, "h1", """{ "en": "Ticket", "fa": "تیکت" }"""))!;

    private static JsonObject View(string json) => (JsonObject)JsonNode.Parse(json)!;

    private static IReadOnlyList<DefinitionFieldError> Validate(string screen) => new ScreenDefinitionKind().Validate(screen, new DefinitionLimits());

    /// <summary>The options the component gets (settings, then inputs), as the page renderer passes them.</summary>
    private static T Options<T>(JsonObject instance) => JsonSerializer.Deserialize<T>(ComponentSettings.Options(instance).ToJsonString(), PemsJson.Options)!;

    /// <summary>The page kind with the shipped components, so an expanded page is checked as a written one.</summary>
    private static PageDefinitionKind PageKind()
    {
        var provider = PEMS.UI.ServiceCollectionExtensions.AddPemsUi(new ServiceCollection()).BuildServiceProvider().CreateScope().ServiceProvider;
        return new PageDefinitionKind(provider.GetRequiredService<IPemsComponentRegistry>(), provider.GetRequiredService<ComponentManifestCatalog>());
    }

    private static JsonObject Part(JsonObject page, string component)
        => ((JsonArray)page["regions"]!["content"]!).OfType<JsonObject>().Single(i => (string?)i["component"] == component);

    [Fact]
    public void A_calendar_view_expands_to_a_data_view_with_default_texts_and_a_view_move()
    {
        var view = View("""
            { "kind": "calendar", "date": "planned-start", "end": "planned-finish", "lane": "assigned-team", "title": "number", "subtitle": "assigned-team.name", "badge": "priority",
              "flags": { "overdue": "is-overdue", "conflict": { "overlap": "assigned-team" } }, "calendar": "jalali", "span": "{{params.span}}" }
            """);
        var instance = ScreenViews.Instance(Info(), "desk.ticket.plan", view);

        Assert.Equal("data-view", (string?)instance["component"]);
        var options = Options<DataViewOptions>(instance);
        Assert.Equal("calendar", options.View);
        Assert.Equal("/d/desk.ticket.plan", options.Url);                     // the model-view source of the screen
        Assert.Equal("/a/desk.ticket.plan", options.MoveUrl);                 // its derived view.move action
        Assert.Equal(["version"], options.MoveFields);                         // a stale card is refused
        Assert.Equal("/desk/ticket/{id}", options.ItemUrl);
        Assert.Equal("jalali", options.Calendar);
        Assert.Equal("{{params.span}}", options.Span);
        Assert.True(options.Lanes);
        Assert.Equal(("number", "planned-start", "planned-finish", "assigned-team", "assigned-team.name", "priority_label", "flags"),
            (options.Fields.Title, options.Fields.Date, options.Fields.End, options.Fields.Group, options.Fields.Subtitle, options.Fields.Badge, options.Fields.Flags));
        Assert.Equal(["overdue", "conflict"], options.Flags.Select(f => f.Value));
        Assert.All(options.Flags, f => Assert.NotNull(f.DayCount));

        // the default texts of the shipped calendar and board pages, in both languages
        foreach (var text in new[] { options.Texts.Loading, options.Texts.Empty, options.Texts.Error, options.Texts.More, options.Texts.Today, options.Texts.Previous, options.Texts.Next,
                     options.Texts.Jalali, options.Texts.Gregorian, options.Texts.Uncategorized, options.Texts.MoreItems })
            Assert.All(DefaultTexts.Languages, language => Assert.False(string.IsNullOrWhiteSpace(DefaultTexts.In(text, language))));
        Assert.Equal("در حال بارگذاری", DefaultTexts.In(options.Texts.Loading, "fa"));
        Assert.Equal("+{0} more", DefaultTexts.In(options.Texts.MoreItems, "en"));

        // settings and inputs are where the shipped pages put them
        Assert.Equal("calendar", (string?)instance["settings"]!["view"]);
        Assert.Null(instance["inputs"]!["view"]);

        // the derived view.move action of the screen: day mode, the start, end and lane it moves, the write right
        var move = ScreenViews.MoveAction(Info(), view)!;
        Assert.Equal(("handler", "view.move", "desk.ticket.write"), ((string?)move["kind"], (string?)move["handler"], (string?)move["permission"]));
        var split = ModelInfo.From(new PublishedDefinition("model", "desk.ticket", "core", 1, Ticket.Replace("{ \"titleField\"", "{ \"rights\": [\"create\", \"edit\"], \"titleField\"", StringComparison.Ordinal), "h2",
            """{ "en": "Ticket", "fa": "تیکت" }"""))!;
        Assert.Equal(new[] { "create", "edit" }, split.Rights);
        Assert.Equal("desk.ticket.edit", (string?)ScreenViews.MoveAction(split, view)!["permission"]);   // SCRUM-1302 G-CE: a model with split rights moves with m.x.edit
        Assert.Equal(("desk.ticket", "planned-start", "planned-finish", "assigned-team", "day"),
            ((string?)move["parameters"]!["recordType"], (string?)move["parameters"]!["start"], (string?)move["parameters"]!["end"], (string?)move["parameters"]!["lane"], (string?)move["parameters"]!["mode"]));

        // the model-view source of the screen
        var source = ScreenViews.Source(Info(), view);
        Assert.Equal(("grid", "model-view", "desk.ticket.read"), ((string?)source["kind"], (string?)source["provider"], (string?)source["permission"]));
        Assert.Equal(("desk.ticket", "calendar"), ((string?)source["parameters"]!["recordType"], (string?)source["parameters"]!["view"]));
        Assert.Equal("assigned-team", (string?)source["parameters"]!["flags"]!["conflict"]!["overlap"]);
        Assert.Equal("planned-start", (string?)source["parameters"]!["flags"]!["conflict"]!["start"]);   // the window of the view, unless the flag names its own
        Assert.Equal(["assigned-team.name"], ((JsonArray)source["parameters"]!["paths"]!).Select(p => (string?)p));
    }

    [Fact]
    public void A_board_on_status_uses_workflow_move_and_the_model_view_source()
    {
        var flow = ModelFlow.Parse("desk.ticket", Flow);
        var options = Options<DataViewOptions>(ScreenViews.Instance(Info(), "desk.ticket.board", View("""{ "kind": "board", "group": "stage" }"""), flow));

        Assert.Equal("kanban", options.View);
        Assert.Equal("/d/desk.ticket.board", options.Url);
        Assert.Equal("/a/desk.ticket.move", options.MoveUrl);                 // workflow.move of the model
        Assert.Equal("allowed", options.AllowedField);                        // only the allowed targets can be dropped on
        Assert.Equal(["version"], options.MoveFields);
        Assert.Equal("stage", options.Fields.Group);                          // the raw status, not its label
        Assert.Equal("title", options.Fields.Title);                          // the model's title field by default
        Assert.Equal(["open", "closed"], options.Groups.Select(g => g.Value)); // the live statuses of the flow, in order
        Assert.Equal("بسته", DefaultTexts.In(options.Groups[1].Label, "fa"));
        Assert.Equal("Only allowed transitions are accepted.", DefaultTexts.In(options.Texts.InvalidMove, "en"));
        Assert.Null(ScreenViews.MoveAction(Info(), View("""{ "kind": "board", "group": "stage" }""")));   // no view.move of its own

        var workflowMove = ScreenViews.WorkflowMoveAction(Info());
        Assert.Equal(("handler", "workflow.move", "desk.ticket.read", "desk.ticket"),
            ((string?)workflowMove["kind"], (string?)workflowMove["handler"], (string?)workflowMove["permission"], (string?)workflowMove["parameters"]!["recordType"]));

        // a board on a choice field: its columns are the choices, moved by the screen's view.move in lane mode
        var choice = Options<DataViewOptions>(ScreenViews.Instance(Info(), "desk.ticket.by-priority", View("""{ "kind": "board", "group": "priority" }""")));
        Assert.Equal(["low", "high"], choice.Groups.Select(g => g.Value));
        Assert.Equal("/a/desk.ticket.by-priority", choice.MoveUrl);
        Assert.Null(choice.AllowedField);
        Assert.Equal("lane", (string?)ScreenViews.MoveAction(Info(), View("""{ "kind": "board", "group": "priority" }"""))!["parameters"]!["mode"]);
    }

    [Fact]
    public void A_view_with_a_move_action_uses_that_action_as_the_move_url()
    {
        // the work-order calendar before R12: its two operation.invoke actions stay the movers
        var view = View("""{ "kind": "calendar", "date": "planned-start", "end": "planned-finish", "move": { "action": "desk-move-day" } }""");
        var options = Options<DataViewOptions>(ScreenViews.Instance(Info(), "desk.ticket.plan", view));
        Assert.Equal("/a/desk-move-day", options.MoveUrl);
        Assert.Null(ScreenViews.MoveAction(Info(), view));                    // no derived view.move

        // move false: read only
        var readOnly = View("""{ "kind": "timeline", "date": "planned-start", "end": "planned-finish", "move": false }""");
        Assert.Null(Options<DataViewOptions>(ScreenViews.Instance(Info(), "desk.ticket.plan", readOnly)).MoveUrl);
        Assert.Null(ScreenViews.MoveAction(Info(), readOnly));

        Assert.Empty(Validate("""{ "purpose": "custom", "view": { "kind": "calendar", "date": "planned-start", "move": { "action": "desk-move-day" } } }"""));
        Assert.Contains(Validate("""{ "purpose": "custom", "view": { "kind": "calendar", "date": "planned-start", "move": { "action": "" } } }"""), e => e.Pointer == "/view/move/action");
        Assert.Contains(Validate("""{ "purpose": "custom", "view": { "kind": "tree", "parent": "parent", "title": "title", "move": false } }"""), e => e.Pointer == "/view/move");
    }

    [Fact]
    public async Task A_view_field_that_the_model_lacks_is_refused_at_its_pointer()
    {
        var (_, _, _, check) = await KindDesignerTests.CheckedWorldAsync(("model", "desk.ticket", Ticket), ("model", "desk.team", Team));

        Assert.Empty(await check.CheckAsync("core", "desk.ticket.plan", """
            { "purpose": "custom", "view": { "kind": "calendar", "date": "planned-start", "end": "planned-finish", "lane": "assigned-team", "subtitle": "assigned-team.name",
              "flags": { "overdue": "is-overdue", "conflict": { "overlap": "assigned-team", "except": { "priority": [ "low" ] } } }, "filters": [ "priority", "assigned-team" ] } }
            """));

        var found = await check.CheckAsync("core", "desk.ticket.plan", """
            { "purpose": "custom", "view": { "kind": "calendar", "date": "due-on", "subtitle": "assigned-team.code", "filters": [ "owner" ],
              "flags": { "conflict": { "overlap": "assignee", "except": { "state": [ "x" ] } } } } }
            """);
        Assert.Equal(["/view/date", "/view/subtitle", "/view/filters/0", "/view/flags/conflict/overlap", "/view/flags/conflict/except/state"], found.Select(e => e.Pointer));
        Assert.All(found, e => Assert.Equal("unknown-field", e.Code));

        // a field of the wrong type for its place
        var typed = await check.CheckAsync("core", "desk.ticket.plan", """{ "purpose": "custom", "view": { "kind": "calendar", "date": "title" } }""");
        Assert.Equal(("/view/date", "wrong-field-type"), (Assert.Single(typed).Pointer, typed[0].Code));

        // a name that is not a slug path is refused without the model
        Assert.Contains(Validate("""{ "purpose": "custom", "view": { "kind": "calendar", "date": "Planned Start" } }"""), e => e.Pointer == "/view/date");
        Assert.Contains(Validate("""{ "purpose": "custom", "view": { "kind": "calendar", "date": "assigned-team.name" } }"""), e => e.Pointer == "/view/date" && e.Code == "not-own-field");
    }

    [Fact]
    public async Task A_tree_parent_must_be_a_lookup_to_the_same_model()
    {
        var (_, _, _, check) = await KindDesignerTests.CheckedWorldAsync(("model", "desk.ticket", Ticket), ("model", "desk.team", Team));

        Assert.Empty(await check.CheckAsync("core", "desk.ticket.tree", """{ "purpose": "custom", "view": { "kind": "tree", "parent": "parent", "title": "title" } }"""));
        Assert.Empty(await check.CheckAsync("core", "desk.ticket.chart", """{ "purpose": "custom", "view": { "kind": "org-chart", "parent": "parent", "title": "title" } }"""));

        var toOther = await check.CheckAsync("core", "desk.ticket.tree", """{ "purpose": "custom", "view": { "kind": "tree", "parent": "team-lead", "title": "title" } }""");
        Assert.Equal(("/view/parent", "not-a-self-lookup"), (Assert.Single(toOther).Pointer, toOther[0].Code));
        var notLookup = await check.CheckAsync("core", "desk.ticket.chart", """{ "purpose": "custom", "view": { "kind": "org-chart", "parent": "number", "title": "title" } }""");
        Assert.Equal(("/view/parent", "not-a-self-lookup"), (Assert.Single(notLookup).Pointer, notLookup[0].Code));

        // a screen with a view cannot take a slug of the model's derived sources and actions (the view's source and mover are at its own key)
        Assert.Equal("view-slug-taken", Assert.Single(await check.CheckAsync("core", "desk.ticket.options", """{ "purpose": "custom", "view": { "kind": "tree", "parent": "parent", "title": "title" } }""")).Code);
        // a module screen has no model, so no view
        Assert.Contains(await check.CheckAsync("core", "desk.home", """{ "purpose": "dashboard", "page": { "layout": "dashboard" }, "view": { "kind": "cards" } }"""), e => e.Code == "module-screen-arrangement" && e.Pointer == "/view");
    }

    [Fact]
    public void An_org_chart_view_expands_to_rows_mode()
    {
        var instance = ScreenViews.Instance(Info(), "desk.ticket.chart", View("""{ "kind": "org-chart", "parent": "parent", "title": "title", "subtitle": "assigned-team", "badge": "priority" }"""));
        Assert.Equal("pems-org-chart", (string?)instance["component"]);
        var options = Options<OrgChartOptions>(instance);
        var rows = options.Rows!;
        Assert.Equal(("/d/desk.ticket.chart", "id", "parent", "title", "assigned-team_label", "priority_label", "/desk/ticket/{id}"),
            (rows.Url, rows.Id, rows.Parent, rows.Title, rows.Subtitle, rows.Badge, rows.ItemUrl));
        Assert.Equal("تیکت", DefaultTexts.In(rows.Kind!, "fa"));
        Assert.Equal("/desk/ticket", options.BackUrl);
        Assert.Equal("Ticket", DefaultTexts.In(options.Texts.ChartLabel, "en"));          // not the maintenance chart's texts
        Assert.Equal("Back to the list", DefaultTexts.In(options.Texts.Back, "en"));
        Assert.Null(options.TreeUrl);

        // a tree is the data-view tree, with all rows of the source on one page
        var tree = Options<DataViewOptions>(ScreenViews.Instance(Info(), "desk.ticket.tree", View("""{ "kind": "tree", "parent": "parent", "title": "title" }""")));
        Assert.Equal(("tree", "parent", 500, (string?)null), (tree.View, tree.Fields.Parent, tree.PageSize, tree.MoveUrl));
    }

    [Fact]
    public void An_org_chart_view_with_filter_and_summary_expands_to_those_rows_mode_inputs()
    {
        var view = View("""
            { "kind": "org-chart", "parent": "parent", "title": "title", "subtitle": "team-lead", "filter": "priority",
              "summary": { "vacant": "team-lead", "active": "is-overdue", "where": { "stage": "open" } } }
            """);
        var rows = Options<OrgChartOptions>(ScreenViews.Instance(Info(), "desk.ticket.chart", view)).Rows!;

        Assert.Equal("priority_label", rows.Filter);                                   // the filter's choices are the shown values of the rows
        Assert.Equal(("team-lead", "is-overdue"), (rows.Summary!.Vacant, rows.Summary.Active)); // empty raw value = vacant, false = inactive
        Assert.Equal("open", rows.Summary.Where!["stage"]);

        Assert.Empty(Validate(new JsonObject { ["purpose"] = "custom", ["view"] = view.DeepClone() }.ToJsonString()));
        Assert.Contains(Validate("""{ "view": { "kind": "org-chart", "parent": "parent", "title": "title", "summary": { "active": "is-overdue" } } }"""), e => e.Pointer == "/view/summary/vacant");
        Assert.Contains(Validate("""{ "view": { "kind": "org-chart", "parent": "parent", "title": "title", "summary": { "vacant": "team-lead", "count": "x" } } }"""), e => e.Pointer == "/view/summary/count");
        Assert.Contains(Validate("""{ "view": { "kind": "org-chart", "parent": "parent", "title": "title", "summary": { "vacant": "team-lead", "where": { "stage": 1 } } } }"""), e => e.Pointer == "/view/summary/where");
        Assert.Contains(Validate("""{ "view": { "kind": "tree", "parent": "parent", "title": "title", "filter": "priority" } }"""), e => e.Pointer == "/view/filter");   // a chart's key only
        Assert.Equal(["/view/filter", "/view/summary/vacant", "/view/summary/active", "/view/summary/where/stage"],
            ScreenFields.References((JsonObject)JsonNode.Parse("""{ "view": { "kind": "org-chart", "filter": "priority", "summary": { "vacant": "team-lead", "active": "is-overdue", "where": { "stage": "open" } } } }""")!, null).Select(r => r.Pointer));
    }

    [Fact]
    public void An_org_chart_view_without_them_expands_as_in_IB2()
    {
        var rows = Options<OrgChartOptions>(ScreenViews.Instance(Info(), "desk.ticket.chart", View("""{ "kind": "org-chart", "parent": "parent", "title": "title" }"""))).Rows!;
        Assert.Null(rows.Filter);
        Assert.Null(rows.Summary);
    }

    [Theory]
    [InlineData("board", "group")]
    [InlineData("calendar", "date")]
    [InlineData("timeline", "date")]
    [InlineData("gantt", "date")]
    [InlineData("tree", "parent")]
    [InlineData("tree", "title")]
    [InlineData("org-chart", "parent")]
    [InlineData("org-chart", "title")]
    public void Each_kind_names_its_required_fields(string kind, string field)
    {
        var full = new JsonObject { ["kind"] = kind, ["group"] = "priority", ["date"] = "planned-start", ["parent"] = "parent", ["title"] = "title" };
        foreach (var name in new[] { "group", "date", "parent", "title" })
            if (!ScreenFields.ViewKinds[kind].Allowed.Contains(name)) full.Remove(name);
        Assert.Empty(Validate(new JsonObject { ["purpose"] = "custom", ["view"] = full.DeepClone() }.ToJsonString()));

        full.Remove(field);
        var errors = Validate(new JsonObject { ["purpose"] = "custom", ["view"] = full }.ToJsonString());
        Assert.Equal(("/view/" + field, "required"), (Assert.Single(errors).Pointer, errors[0].Code));
    }

    [Theory]
    [InlineData("""{ "view": { "kind": "map" } }""", "/view/kind")]
    [InlineData("""{ "view": { } }""", "/view/kind")]
    [InlineData("""{ "view": "calendar" }""", "/view")]
    [InlineData("""{ "view": { "kind": "cards", "lane": "assigned-team" } }""", "/view/lane")]
    [InlineData("""{ "view": { "kind": "calendar", "date": "planned-start", "calendar": "lunar" } }""", "/view/calendar")]
    [InlineData("""{ "view": { "kind": "calendar", "date": "planned-start", "flags": { "late": "is-overdue" } } }""", "/view/flags/late")]
    [InlineData("""{ "view": { "kind": "calendar", "date": "planned-start", "flags": { "conflict": { } } } }""", "/view/flags/conflict/overlap")]
    [InlineData("""{ "view": { "kind": "cards", "filters": "priority" } }""", "/view/filters")]
    [InlineData("""{ "view": { "kind": "cards", "height": 0 } }""", "/view/height")]
    [InlineData("""{ "view": { "kind": "cards", "label": { "en": "x", "fa": "x" } } }""", "/view/label")]
    public void A_view_of_the_wrong_shape_is_refused(string screen, string pointer) => Assert.Contains(Validate(screen), e => e.Pointer == pointer);

    [Fact]
    public void A_custom_screen_with_a_view_builds_a_page_of_the_view_alone()
    {
        var page = ScreenViews.Page(Info(), "desk.ticket.plan", View("""{ "kind": "calendar", "date": "planned-start", "filters": [ "priority", "assigned-team" ] }"""));

        Assert.Equal(("detail-page", "desk.ticket.read"), ((string?)page["layout"], (string?)page["permission"]));
        Assert.Null(page["template"]);
        var content = (JsonArray)page["regions"]!["content"]!;
        Assert.Equal(["page-filters", "data-view"], content.Select(i => (string?)i!["component"]));

        // the filters: a choice is a select of its choices, a lookup a select fed by its model's rows; the view reads them from the page's query
        var filters = Options<PageFiltersOptions>(Part(page, "page-filters"));
        Assert.Equal(["priority", "assignedTeam"], filters.Fields.Select(f => f.Name));
        Assert.Equal(["low", "high"], filters.Fields[0].Options.Select(o => o.Value));
        Assert.Equal("/desk/ticket/plan", filters.ResetUrl);
        Assert.Equal("/d/desk.team", (string?)Part(page, "page-filters")["bindings"]!["filterOptions"]![0]!["source"]);
        Assert.Equal("/d/desk.ticket.plan?f.priority=opt:{{params.priority|url}}&f.assigned-team=opt:{{params.assignedTeam|url}}", Options<DataViewOptions>(Part(page, "data-view")).Url);

        // the page passes the page kind's own check
        Assert.Empty(PageKind().Validate(page.ToJsonString(), new DefinitionLimits()));
    }

    [Fact]
    public void A_list_screen_with_a_view_replaces_the_grid_and_keeps_the_buttons()
    {
        var list = ModelDefaults.ListPage(Info());
        var page = ScreenViews.Expand(Info(), "desk.ticket.cards", View("""{ "kind": "cards", "subtitle": "assigned-team" }"""), list);

        Assert.Null(page["template"]);
        Assert.Equal(("list-page", "desk.ticket.read"), ((string?)page["layout"], (string?)page["permission"]));
        var content = (JsonArray)page["regions"]!["content"]!;
        Assert.Equal("data-view", (string?)Assert.Single(content)!["component"]);   // no grid
        Assert.Equal("cards", Options<DataViewOptions>(Part(page, "data-view")).View);

        var toolbar = ((JsonArray)page["regions"]!["toolbar"]!).OfType<JsonObject>().ToList();
        var add = toolbar.Single(b => (string?)b["id"] == "new");
        Assert.Equal(("/desk/ticket/new", "desk.ticket.write"), ((string?)add["inputs"]!["href"], (string?)add["permission"]));
        Assert.Equal("/api/desk/ticket/export", (string?)toolbar.Single(b => (string?)b["id"] == "export")["inputs"]!["href"]);

        // the buttons the list screen leaves out stay out
        var bare = ScreenViews.Expand(Info(), "desk.ticket.cards", View("""{ "kind": "cards" }"""), ModelDefaults.ListPage(Info(), ScreenArrangement.From(View("""{ "buttons": [ "open" ] }"""))));
        Assert.Null(bare["regions"]!["toolbar"]);

        // a detail screen keeps its fields and gets the view as a section after them
        var detail = ScreenViews.Expand(Info(), "desk.ticket.details", View("""{ "kind": "tree", "parent": "parent", "title": "title" }"""), ModelDefaults.DetailPage(Info()));
        Assert.Equal("entity-details", (string?)detail["template"]);
        Assert.Equal("data-view", (string?)Assert.Single((JsonArray)detail["regions"]!["content"]!)!["component"]);

        Assert.Empty(PageKind().Validate(page.ToJsonString(), new DefinitionLimits()));
    }

    [Fact]
    public void A_screen_without_a_view_is_checked_as_before()
    {
        // parity: the view adds rules only to a screen that has one
        Assert.Empty(Validate("""{ "purpose": "list", "fields": [ "title" ], "sort": "-created-at" }"""));
        Assert.Empty(ScreenFields.References((JsonObject)JsonNode.Parse("""{ "purpose": "custom" }""")!, null));
    }

    // ---- SCRUM-1294 (IB6b): the preview of a record's file with its comment pins (synthetic desk models)

    /// <summary>The eng-doc shape: the newest pdf of the record, the pins of every file of the record.</summary>
    private static JsonObject DocPreview() => View("""
        { "kind": "preview",
          "file": { "model": "desk.file", "owner": "ticket", "where": { "extension": { "eq-ci": ".pdf" } }, "order": "-uploaded-at" },
          "pins": { "model": "desk.comment", "owner": "ticket", "page": "page-number", "x": "pin-x", "y": "pin-y", "label": "{comment-no}: {comment-text}", "note": "comment-text" },
          "save": { "permission": "owner-edit", "action": "desk-comment-pin" } }
        """);

    /// <summary>The VDR shape: the highest revision with a file, only the pins of that submission.</summary>
    private static JsonObject SubmissionPreview() => View("""
        { "kind": "preview",
          "file": { "model": "desk.submission", "owner": "ticket", "src": "attachment", "where": { "attachment": { "not": null } }, "order": "-revision-no" },
          "pins": { "model": "desk.comment", "owner": "ticket", "file": "submission", "page": "page-number", "x": "pin-x", "y": "pin-y", "label": "{comment-no}: {comment-text}", "note": "comment-text" },
          "save": { "permission": "owner-edit" } }
        """);

    private static Dictionary<string, object?> Row(params (string Key, object? Value)[] cells) => cells.ToDictionary(c => c.Key, c => c.Value, StringComparer.Ordinal);

    private static Dictionary<string, object?> Doc(int id, string extension, string uploaded) => Row(("id", id), ("ticket", 7), ("extension", extension), ("uploaded-at", uploaded));

    private static Dictionary<string, object?> Submission(int id, int revision, int? attachment, string uploaded)
        => Row(("id", id), ("ticket", 7), ("revision-no", revision), ("attachment", attachment), ("extension", ".docx"), ("uploaded-at", uploaded));

    private static Dictionary<string, object?> Pin(int id, int? page, int? submission, int no = 1)
        => Row(("id", id), ("ticket", 7), ("submission", submission), ("page-number", page), ("pin-x", 10.5m), ("pin-y", 20m), ("comment-no", no), ("comment-text", "Check the flange"));

    [Fact]
    public void The_newest_pdf_of_the_record_is_previewed()
    {
        var file = (JsonObject)DocPreview()["file"]!;
        var rows = new[] { Doc(1, ".pdf", "2026-01-01T09:00:00"), Doc(2, ".pdf", "2026-03-01T09:00:00"), Doc(3, ".docx", "2026-05-01T09:00:00") };
        Assert.Equal(2, ScreenViews.PreviewedFile(file, rows)!["id"]);   // a newer .docx is not previewed
        Assert.Null(ScreenViews.PreviewedFile(file, [Doc(3, ".docx", "2026-05-01T09:00:00")]));
    }

    [Fact]
    public void The_extension_filter_ignores_case()
        => Assert.Equal(4, ScreenViews.PreviewedFile((JsonObject)DocPreview()["file"]!, [Doc(1, ".pdf", "2026-01-01T09:00:00"), Doc(4, ".PDF", "2026-02-01T09:00:00")])!["id"]);

    [Fact]
    public void The_highest_revision_with_a_file_is_previewed_whatever_its_extension_or_upload_date()
    {
        var file = (JsonObject)SubmissionPreview()["file"]!;
        var rows = new[] { Submission(1, 0, 11, "2026-06-01T09:00:00"), Submission(2, 2, 12, "2026-01-01T09:00:00"), Submission(3, 3, null, "2026-07-01T09:00:00") };
        Assert.Equal(2, ScreenViews.PreviewedFile(file, rows)!["id"]);   // revision 3 has no file; revision 2 wins over a newer upload of revision 0
    }

    [Fact]
    public void Without_pins_file_the_pins_of_every_file_of_the_owner_show()
    {
        var pins = ScreenViews.Pins((JsonObject)DocPreview()["pins"]!, [Pin(1, 1, 21), Pin(2, 3, 22), Pin(3, null, 21)], previewedId: 21);
        Assert.Equal([1, 2], pins.Select(p => (int)p["id"]!));   // both files; a comment without a page is no pin
    }

    [Fact]
    public void With_pins_file_only_the_pins_of_the_previewed_submission_show()
    {
        var pins = ScreenViews.Pins((JsonObject)SubmissionPreview()["pins"]!, [Pin(1, 1, 2), Pin(2, 1, 1), Pin(3, 2, 2)], previewedId: 2);
        Assert.Equal([1, 3], pins.Select(p => (int)p["id"]!));   // the pin of the older revision is not shown
    }

    [Fact]
    public void Pins_carry_their_label()
    {
        var pin = Assert.Single(ScreenViews.Pins((JsonObject)DocPreview()["pins"]!, [Pin(1, 2, 21, no: 5)], 21));
        Assert.Equal((2, 10.5m, 20m, "5: Check the flange"), ((int)pin["page"]!, (decimal)pin["x"]!, (decimal)pin["y"]!, (string)pin["note"]!));
    }

    private static readonly Dictionary<string, string?> Posted = new() { ["id"] = null, ["fileId"] = "2", ["page"] = "3", ["x"] = "40.5", ["y"] = "12", ["note"] = "Torque value" };

    [Fact]
    public void The_save_sets_owner_and_submission_from_the_previewed_file()
    {
        var submission = Submission(2, 2, 12, "2026-01-01T09:00:00");
        var (values, refusal) = ScreenViews.PinSave(SubmissionPreview(), submission, submission, ownerEdit: true, Posted);
        Assert.Null(refusal);
        Assert.Equal(7, values!["ticket"]);
        Assert.Equal(2, values["submission"]);
        Assert.Equal(("3", "40.5", "12", "Torque value"), ((string?)values["page-number"], (string?)values["pin-x"], (string?)values["pin-y"], (string?)values["comment-text"]));
    }

    [Fact]
    public void A_file_that_is_not_the_previewed_file_of_the_owner_is_refused_on_save()
    {
        var older = Submission(1, 0, 11, "2026-06-01T09:00:00");
        var previewed = Submission(2, 2, 12, "2026-01-01T09:00:00");
        var (values, refusal) = ScreenViews.PinSave(SubmissionPreview(), older, previewed, ownerEdit: true, Posted);
        Assert.Null(values);
        Assert.Equal("A pin is placed only on the previewed file of the record.", DefaultTexts.In(refusal!, "en"));
        Assert.Equal(ScreenViews.PinOffPreview, ScreenViews.PinSave(SubmissionPreview(), null, previewed, ownerEdit: true, Posted).Refusal);   // an unknown file
    }

    [Fact]
    public void A_user_without_the_owner_edit_right_cannot_save_a_pin()
    {
        // the right is the record's write right (owner-edit), checked first; the pin model's own create right does not stand in for it
        var submission = Submission(2, 2, 12, "2026-01-01T09:00:00");
        var (values, refusal) = ScreenViews.PinSave(SubmissionPreview(), submission, submission, ownerEdit: false, Posted);
        Assert.Null(values);
        Assert.Equal(ScreenViews.PinNotAllowed, refusal);
        Assert.Equal("اجازه‌ی تغییر این رکورد را ندارید.", DefaultTexts.In(refusal!, "fa"));
    }

    [Fact]
    public void A_save_action_is_used_as_the_save_url()
    {
        var inputs = ScreenViews.Instance(Info(), "desk.ticket.files", DocPreview())["inputs"]!;
        Assert.Equal("/a/desk-comment-pin", (string?)inputs["saveUrl"]);
        Assert.Equal("/a/desk.ticket.files", (string?)ScreenViews.Instance(Info(), "desk.ticket.files", SubmissionPreview())["inputs"]!["saveUrl"]);   // no save action: the derived pin save
        var derived = ScreenViews.MoveAction(Info(), SubmissionPreview())!;   // the action at the screen's key
        Assert.Equal(("preview.pin", "desk.ticket.write", "desk.ticket"), ((string?)derived["handler"], (string?)derived["permission"], (string?)derived["parameters"]!["recordType"]));
        var split = ModelInfo.From(new PublishedDefinition("model", "desk.ticket", "core", 1, Ticket.Replace("{ \"titleField\"", "{ \"rights\": [\"create\", \"edit\"], \"titleField\"", StringComparison.Ordinal), "h2",
            """{ "en": "Ticket", "fa": "تیکت" }"""))!;
        Assert.Equal("desk.ticket.edit", (string?)ScreenViews.MoveAction(split, SubmissionPreview())!["permission"]);   // G-CE: owner-edit is m.x.edit with split rights
        Assert.Null(ScreenViews.MoveAction(Info(), DocPreview()));   // a named save action: nothing derived
        var readOnly = DocPreview();
        readOnly.Remove("save");
        Assert.Null(ScreenViews.Instance(Info(), "desk.ticket.files", readOnly)["inputs"]!["saveUrl"]);   // no save: read-only pins
        Assert.Empty(new PreviewPinAction(null!).ValidateParameters(derived["parameters"]!.AsObject()));
    }

    [Fact]
    public void The_view_expands_to_the_entity_file_preview_template_with_its_inputs()
    {
        var instance = ScreenViews.Instance(Info(), "desk.ticket.files", DocPreview());
        Assert.Equal("def:entity-file-preview", (string?)instance["component"]);
        var inputs = instance["inputs"]!;
        Assert.Equal(("desk-ticket-files-preview", "/d/desk.ticket.files?f.id={{params.id|url}}&f.part=file", "id", "src", "title", "/d/desk.ticket.files?f.id={{params.id|url}}&f.part=pins"),
            ((string?)inputs["id"], (string?)inputs["url"], (string?)inputs["idField"], (string?)inputs["srcField"], (string?)inputs["titleField"], (string?)inputs["annotationsUrl"]));
        Assert.Null(instance["settings"]);

        // the view's shape is checked: file is required, the save takes owner-edit only, the parts name fields by slug
        Assert.Empty(Validate(new JsonObject { ["purpose"] = "custom", ["view"] = DocPreview() }.ToJsonString()));
        Assert.Empty(Validate(new JsonObject { ["purpose"] = "custom", ["view"] = SubmissionPreview() }.ToJsonString()));
        Assert.Contains(Validate("""{ "view": { "kind": "preview", "pins": { "model": "desk.comment", "owner": "ticket", "page": "p", "x": "x", "y": "y" } } }"""), e => e.Pointer == "/view/file");
        Assert.Contains(Validate("""{ "view": { "kind": "preview", "file": { "model": "desk.file", "owner": "ticket" }, "save": { "permission": "pin-create" } } }"""), e => e.Pointer == "/view/save/permission");
        Assert.Contains(Validate("""{ "view": { "kind": "preview", "file": { "model": "desk", "owner": "Ticket", "where": { "extension": { "like": "%.pdf" } } } } }"""),
            e => e.Pointer == "/view/file/where");
        Assert.Equal(["/view/file/owner", "/view/file/order", "/view/file/where/extension", "/view/pins/owner", "/view/pins/page", "/view/pins/x", "/view/pins/y", "/view/pins/note"],
            ScreenFields.PreviewReferences(new JsonObject { ["view"] = DocPreview() }).Select(r => r.Pointer));
    }

    // ---- SCRUM-1294 (IB5): the files of a record (synthetic desk models)

    private static JsonObject Files() => View("""{ "kind": "attachments", "model": "desk.file", "owner": "owner", "name": "title", "file": "content" }""");

    [Fact]
    public void Files_of_a_record_list_newest_first_with_preview_links()
    {
        var rows = new[]
        {
            Row(("id", 1), ("title", "Survey.pdf"), ("content", "m/desk/file/a1.pdf"), ("created-at", new DateTime(2026, 1, 5, 9, 0, 0))),
            Row(("id", 2), ("title", null), ("content", "m/desk/file/b2.dwg"), ("created-at", new DateTime(2026, 2, 5, 9, 0, 0))),
            Row(("id", 3), ("title", "Note"), ("content", null), ("created-at", new DateTime(2026, 2, 5, 9, 0, 0))),
        };
        var files = ScreenViews.Attachments(rows, "desk.file", "title", "content");
        Assert.Equal([3, 2, 1], files.Select(f => (int)f["id"]!));   // newest first, the higher id first on the same time
        Assert.Equal("/a/desk.file.file?key=m%2Fdesk%2Ffile%2Fa1.pdf&id=1", (string?)files[2]["preview"]);
        Assert.Equal("b2.dwg", (string?)files[1]["name"]);   // no title: the stored file's name
        Assert.Null(files[0]["preview"]);   // no stored file, no link
        Assert.Equal("desk.ticket/7", ScreenViews.OwnerOf("desk.ticket", 7));   // the owner value of a reference field (A8)
    }

    [Fact]
    public void The_attachments_view_expands_to_a_related_table_of_its_source()
    {
        var instance = ScreenViews.Instance(Info(), "desk.ticket.files", Files());
        Assert.Equal("def:related-table", (string?)instance["component"]);
        Assert.Equal("/d/desk.ticket.files?f.id={{params.id|url}}", (string?)instance["inputs"]!["url"]);
        Assert.Equal("{raw.preview}", (string?)instance["inputs"]!["columns"]![0]!["href"]);
        var source = ScreenViews.Source(Info(), Files());
        Assert.Equal(("model-view", "attachments", "desk.file", "owner", "content"), ((string?)source["provider"], (string?)source["parameters"]!["view"], (string?)source["parameters"]!["model"],
            (string?)source["parameters"]!["owner"], (string?)source["parameters"]!["file"]));
        Assert.Empty(Validate(new JsonObject { ["purpose"] = "custom", ["view"] = Files() }.ToJsonString()));
        var errors = Validate("""{ "view": { "kind": "attachments", "model": "desk", "owner": "Owner" } }""").Select(e => e.Pointer).ToList();
        Assert.Contains("/view/model", errors);
        Assert.Contains("/view/owner", errors);
        Assert.Equal(["/view/owner", "/view/name", "/view/file"], ScreenFields.PreviewReferences(new JsonObject { ["view"] = Files() }).Select(r => r.Pointer));
    }

    [Fact]
    public void The_attachments_view_has_an_upload_button_to_the_file_form_with_the_owner_preset()
    {
        var upload = ScreenViews.UploadButton(Info(), Files())!;
        Assert.Equal(("button", "desk.ticket.write"), ((string?)upload["component"], (string?)upload["permission"]));   // owner-edit
        Assert.Equal("/desk/file/new?owner=desk.ticket%2F{{params.id|url}}", (string?)upload["inputs"]!["href"]);
        Assert.Equal(("Upload a file", "بارگذاری فایل"), ((string?)upload["inputs"]!["label"]!["en"], (string?)upload["inputs"]!["label"]!["fa"]));
        Assert.Null(ScreenViews.UploadButton(Info(), View("""{ "kind": "cards" }""")));   // only the attachments view
        var page = ScreenViews.Page(Info(), "desk.ticket.files", Files());
        var content = page["regions"]!["content"]!.AsArray().OfType<JsonObject>().ToList();
        Assert.Equal(["def:related-table", "button"], content.Select(c => (string?)c["component"]));   // the files, then the button
    }
}
