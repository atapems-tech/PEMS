using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Web.Definitions;
using PEMS.Web.Navigation;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1258 (W2-C of SCRUM-1250, design §3.1a, §3.2, §3.4d): a published model with no screen of its own gets its list, detail and form, its save, delete and export actions, its option source
/// and a menu entry, all from its slugs; a written screen wins; a stored definition of the same key wins. Synthetic data only.
/// </summary>
public sealed class ModelDefaultsTests
{
    private const string ModelPayload = """
        { "titleField": "title",
          "fields": [
            { "slug": "title", "type": "text", "maxLength": 120, "required": true, "title": { "fa": "عنوان", "en": "Title" } },
            { "slug": "note", "type": "text", "multiline": true, "title": { "fa": "یادداشت", "en": "Note" } },
            { "slug": "score", "type": "decimal", "precision": 9, "scale": 2, "title": { "fa": "امتیاز", "en": "Score" } },
            { "slug": "kind", "type": "choice", "title": { "fa": "نوع", "en": "Kind" }, "choices": [ { "slug": "open", "title": { "fa": "باز", "en": "Open" } } ] },
            { "slug": "project", "type": "lookup", "target": "survey.project", "title": { "fa": "پروژه", "en": "Project" } } ] }
        """;

    private static PublishedDefinition Model(string key = "survey.question") => new("model", key, "core", 3, ModelPayload, "h1", """{ "fa": "پرسش", "en": "Question" }""");

    private static ModelInfo Info() => ModelInfo.From(Model())!;

    private sealed class Store(params PublishedDefinition[] definitions) : IDefinitionStore
    {
        public Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult(definitions.FirstOrDefault(d => d.Kind == kind && d.Key == key));
        public Task<IReadOnlyList<PublishedDefinition>> ListPublishedAsync(string kind, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<PublishedDefinition>>(definitions.Where(d => d.Kind == kind).ToList());
    }

    [Fact]
    public void A_model_says_how_it_offers_its_rows_and_a_choice_field_names_it_as_its_list()
    {
        Assert.Equal("""{"recordType":"survey.question","label":"title"}""", ModelDefaults.Options(Info())["parameters"]!.ToJsonString());
        const string State = """
            { "titleField": "title", "options": { "value": "code", "order": "-rank" }, "fields": [
                { "slug": "code", "type": "text" }, { "slug": "title", "type": "text" }, { "slug": "rank", "type": "number" },
                { "slug": "group", "type": "choice", "list": "survey.group" }, { "slug": "old", "type": "choice", "list": "survey-old" } ] }
            """;
        var info = ModelInfo.From(new("model", "survey.state", "core", 1, State, "h", """{ "fa": "وضعیت", "en": "State" }"""))!;
        Assert.Equal("""{"recordType":"survey.state","label":"title","value":"code","order":"-rank"}""", ModelDefaults.Options(info)["parameters"]!.ToJsonString());
        var form = (JsonArray)ModelDefaults.Form(info)["fields"]!;
        Assert.Equal(["survey.group.options", "survey-old.options"], form.Select(f => (string?)f!["optionsFrom"]).OfType<string>());
        Assert.Contains(new ModelDefinitionKind().References(State), r => r is { ToKind: "model", ToKey: "survey.group" });
        Assert.Contains(new ModelDefinitionKind().Validate(State.Replace("\"value\": \"code\"", "\"value\": \"none\"", StringComparison.Ordinal), new DefinitionLimits()),
            e => e.Pointer == "/options/value");
    }

    [Fact]
    public void A_written_form_lists_the_choices_of_the_model_where_its_input_offers_them()   // SCRUM-1499
    {
        const string Item = """
            { "fields": [
                { "slug": "origin", "type": "text", "choices": [ { "slug": "own", "title": { "fa": "خودی", "en": "Own" } } ] },
                { "slug": "unit", "type": "text", "newValues": true, "choices": [ { "slug": "kg", "title": { "fa": "کیلو", "en": "Kilo" } } ] },
                { "slug": "word", "type": "text", "choices": "used" }, { "slug": "who", "type": "user" } ] }
            """;
        var payload = JsonNode.Parse(Item)!.AsObject();
        payload["model"] = new JsonObject { ["module"] = "shop", ["slug"] = "item" };
        var lines = new ModelFieldLines(payload);
        var form = new JsonObject { ["fields"] = new JsonArray(new[] { "origin", "unit", "word", "who" }.Select(n => (JsonNode?)ModelFieldLines.Over(lines.FormField(n, ofModel: true), [])).ToArray()) };
        ModelDefaults.FillChoices(ModelInfo.From(new("model", "shop.item", "core", 1, Item, "h", """{ "fa": "قلم", "en": "Item" }"""))!, form);
        Assert.Equal([("select", "own", null), ("text", "kg", null), ("text", null, "shop.item.word.options"), ("text", null, null)],
            form["fields"]!.AsArray().Select(f => ((string?)f!["kind"], (string?)f["options"]?[0]!["value"], (string?)f["optionsFrom"])));
    }

    [Fact]
    public void The_model_gives_its_titles_and_the_text_resources_win()
    {
        var info = Info();
        Assert.Equal(("survey.question", "/survey/question"), (info.Key, info.Address));
        Assert.Equal("Question", (string?)info.Title["en"]);
        Assert.Equal("عنوان", (string?)info.Field("title")!.Label["fa"]);
        var texts = ModelInfo.From(Model(), (key, language) => key == "survey.question.title" && language == "en" ? "Heading" : null)!;
        Assert.Equal(("Heading", "عنوان"), ((string?)texts.Field("title")!.Label["en"], (string?)texts.Field("title")!.Label["fa"]));
        Assert.Null(ModelInfo.From(Model("km-category")));
    }

    [Fact]
    public void The_list_shows_the_fields_with_open_edit_delete_new_and_export()
    {
        var page = ModelDefaults.ListPage(Info());
        var args = page["args"]!.AsObject();
        Assert.Equal(("entity-list", "survey.question.read"), ((string?)page["template"], (string?)page["permission"]));
        Assert.Equal(("/d/survey.question", "/survey/question/new", "/api/survey/question/export"), ((string?)args["url"], (string?)args["newUrl"], (string?)args["exportUrl"]));
        var keys = args["columns"]!.AsArray().Select(c => (string?)c!["key"]).ToList();
        Assert.Equal(new[] { "title", "score", "kind_label", "project_label", "_actions" }, keys);   // a multiline text stays out of the list
        var actions = args["columns"]!.AsArray().Last()!["actions"]!.AsArray().Select(a => (string?)a!["url"]).ToList();
        Assert.Equal(new[] { "/survey/question/{id}", "/survey/question/{id}/edit", "/a/survey.question.delete" }, actions);
    }

    [Fact]
    public void The_grid_reads_every_field_with_the_labels_of_lookups_and_choices()
    {
        var grid = ModelDefaults.Grid(Info(), null, new Dictionary<string, string?> { ["survey.project"] = "name" });
        var p = grid["parameters"]!.AsObject();
        Assert.Equal("survey.question", (string?)p["recordType"]);
        Assert.Contains("is-active", p["fields"]!.AsArray().Select(f => (string?)f));
        Assert.Equal("-created-at", (string?)p["sort"]![0]);
        Assert.Equal(new[] { "title", "note" }, p["search"]!.AsArray().Select(f => (string?)f));
        var lookups = p["lookups"]!.AsArray();
        Assert.Equal("name", (string?)lookups.Single(l => (string?)l!["field"] == "project")!["label"]);
        Assert.Null(lookups.Single(l => (string?)l!["field"] == "kind")!["label"]);
        Assert.Empty(new RecordGridProvider(null!).ValidateParameters(p));
    }

    [Fact]
    public void The_form_writes_the_fields_by_their_types_and_saves_through_one_action()
    {
        var form = ModelDefaults.Form(Info());
        Assert.Equal(("survey.question.save", "survey.question.write"), ((string?)form["actionKey"], (string?)form["permission"]));
        var fields = form["fields"]!.AsArray().Select(f => f!.AsObject()).ToDictionary(f => (string)f["name"]!);
        Assert.Equal(("text", 120, true), ((string?)fields["title"]["kind"], (int?)fields["title"]["maxLength"], (bool?)fields["title"]["required"]));
        Assert.Equal("textarea", (string?)fields["note"]["kind"]);
        Assert.Null(fields["note"]["span"]);
        Assert.Equal("0.01", (string?)fields["score"]["step"]);
        Assert.Equal("open", (string?)fields["kind"]["options"]![0]!["value"]);
        Assert.Equal("survey.project.options", (string?)fields["project"]["optionsFrom"]);
        Assert.NotNull(form["modes"]!["create"]);
        Assert.NotNull(form["modes"]!["edit"]);

        var save = ModelDefaults.SaveAction(Info());
        Assert.Equal(("record.save", "/survey/question/{id}"), ((string?)save["handler"], (string?)save["redirect"]));
        Assert.Empty(new RecordSaveAction(null!).ValidateParameters(save["parameters"]!.AsObject()));
        Assert.Equal("survey.question", (string?)ModelDefaults.ExportAction(Info())["parameters"]!["dataSource"]);
    }

    [Fact]
    public void A_screen_arranges_the_derived_screen()
    {
        var arrangement = ScreenArrangement.From(JsonNode.Parse("""{ "purpose": "list", "fields": ["kind", "title", "missing"], "sort": "title" }""")!.AsObject());
        var keys = ModelDefaults.ListPage(Info(), arrangement)["args"]!["columns"]!.AsArray().Select(c => (string?)c!["key"]).ToList();
        Assert.Equal(new[] { "kind_label", "title", "_actions" }, keys);
        Assert.Equal("title", (string?)ModelDefaults.Grid(Info(), arrangement)["parameters"]!["sort"]![0]);
    }

    [Fact]
    public void A_list_and_a_detail_page_show_an_arranged_system_column_and_a_form_does_not()   // SCRUM-1274
    {
        var list = ScreenArrangement.From(JsonNode.Parse("""{ "fields": ["title", "created-at", "is-active", "row-version"], "sort": "-updated-at" }""")!.AsObject());
        var detail = ScreenArrangement.From(JsonNode.Parse("""{ "fields": ["title", "updated-at"] }""")!.AsObject());
        var columns = ModelDefaults.ListPage(Info(), list)["args"]!["columns"]!.AsArray();
        Assert.Equal(new[] { "title", "created-at", "is-active", "_actions" }, columns.Select(c => (string?)c!["key"]));
        Assert.Equal(("Created on", "تاریخ ثبت", "datetime"), ((string?)columns[1]!["header"]!["en"], (string?)columns[1]!["header"]!["fa"], (string?)columns[1]!["type"]));
        Assert.Equal("Updated on", (string?)ModelDefaults.DetailPage(Info(), detail)["args"]!["fields"]![1]!["label"]!["en"]);

        var grid = ModelDefaults.Grid(Info(), list, null, detail)["parameters"]!;
        Assert.Equal(new[] { "is-active", "created-at", "updated-at" }, grid["fields"]!.AsArray().Select(f => (string?)f).TakeLast(3));
        Assert.Equal("-updated-at", (string?)grid["sort"]![0]);
        Assert.Equal(new[] { "title" }, ModelDefaults.Form(Info(), list)["fields"]!.AsArray().Select(f => (string?)f!["name"]));
    }

    [Fact]
    public void A_screen_gives_its_own_texts_to_the_derived_screen()   // SCRUM-1270
    {
        var list = ScreenArrangement.From(JsonNode.Parse("""
            { "purpose": "list", "newLabel": { "fa": "پرسش تازه", "en": "Add a question" }, "openLabel": { "fa": "روند", "en": "Trend" } }
            """)!.AsObject());
        var args = ModelDefaults.ListPage(Info(), list)["args"]!;
        Assert.Equal("Add a question", (string?)args["newLabel"]!["en"]);
        var open = args["columns"]!.AsArray().Last()!["actions"]!.AsArray().First(a => (string?)a!["key"] == "open")!;
        Assert.Equal("Trend", (string?)open["label"]!["en"]);
        Assert.Equal("New", (string?)ModelDefaults.ListPage(Info())["args"]!["newLabel"]!["en"]);   // without, the generic one

        var form = ModelDefaults.Form(Info(), ScreenArrangement.From(JsonNode.Parse("""
            { "purpose": "form", "titles": { "create": { "fa": "پرسش تازه", "en": "New question" }, "edit": { "fa": "ویرایش: پرسش", "en": "Edit: question" } }, "openIn": "dialog" }
            """)!.AsObject()));
        Assert.Equal("New question", (string?)form["title"]!["en"]);
        Assert.Equal("Edit: question", (string?)form["modes"]![FormModes.Edit]!["title"]!["en"]);
        Assert.Equal("dialog", (string?)form["openIn"]);
        Assert.Null(ModelDefaults.Form(Info())["openIn"]);

        var kind = new ScreenDefinitionKind();
        Assert.Empty(kind.Validate("""{ "purpose": "form", "titles": { "create": { "fa": "الف", "en": "A" } }, "openIn": "page" }""", new DefinitionLimits()));
        Assert.Contains(kind.Validate("""{ "purpose": "list", "newLabel": { "en": "A" } }""", new DefinitionLimits()), e => e.Pointer == "/newLabel");
        Assert.Contains(kind.Validate("""{ "purpose": "form", "titles": { "view": { "fa": "الف", "en": "A" } } }""", new DefinitionLimits()), e => e.Pointer == "/titles/view");
        Assert.Contains(kind.Validate("""{ "purpose": "form", "openIn": "drawer" }""", new DefinitionLimits()), e => e.Pointer == "/openIn");
    }

    [Fact]
    public void A_short_title_heads_the_list_column_and_the_title_stays_everywhere_else()   // SCRUM-1270
    {
        var payload = ModelPayload.Replace("""{ "fa": "عنوان", "en": "Title" } }""", """{ "fa": "عنوان کامل پرسش", "en": "Title of the question" }, "shortTitle": { "fa": "عنوان", "en": "Title" } }""", StringComparison.Ordinal);
        var info = ModelInfo.From(new PublishedDefinition("model", "survey.question", "core", 3, payload, "h9", """{ "fa": "پرسش", "en": "Question" }"""))!;
        var header = ModelDefaults.ListPage(info)["args"]!["columns"]!.AsArray().First(c => (string?)c!["key"] == "title")!["header"]!;
        Assert.Equal(("Title", "عنوان"), ((string?)header["en"], (string?)header["fa"]));
        Assert.Equal("Title of the question", (string?)ModelDefaults.FormField(info.Field("title")!)!["label"]!["en"]);
        Assert.Equal("Title of the question", (string?)ModelDefaults.ExportAction(info)["parameters"]!["columns"]![0]!["header"]!["en"]);
        Assert.Null(Info().Field("title")!.ShortLabel);
        Assert.Empty(new ModelDefinitionKind().Validate(payload, new DefinitionLimits()).Where(e => e.Pointer.EndsWith("/shortTitle", StringComparison.Ordinal)));
        Assert.Contains(new ModelDefinitionKind().Validate(payload.Replace("""{ "fa": "عنوان", "en": "Title" } }""", "\"Title\" }", StringComparison.Ordinal), new DefinitionLimits()),
            e => e.Pointer == "/fields/0/shortTitle");
    }

    [Fact]
    public async Task A_written_form_lists_the_choices_of_the_model()   // SCRUM-1270
    {
        var screen = new PublishedDefinition("screen", "survey.question.form", "core", 1, """
            { "purpose": "form", "form": { "actionKey": "survey.question.save", "fields": [ { "name": "kind", "kind": "select", "required": true }, { "name": "title", "kind": "text" } ] } }
            """, "f1");
        var form = JsonNode.Parse((await new DerivedModelStore(new Store(Model(), screen)).GetPublishedAsync("form", "survey.question"))!.PayloadJson)!;
        var kind = form["fields"]!.AsArray().First(f => (string?)f!["name"] == "kind")!;
        Assert.Equal(new[] { "open" }, kind["options"]!.AsArray().Select(o => (string?)o!["value"]));
        Assert.Equal("Open", (string?)kind["options"]![0]!["label"]!["en"]);
        Assert.Null(form["fields"]!.AsArray().First(f => (string?)f!["name"] == "title")!["options"]);

        // a choice added to the model is offered at once
        var more = new PublishedDefinition("model", "survey.question", "core", 4,
            ModelPayload.Replace("""[ { "slug": "open", "title": { "fa": "باز", "en": "Open" } } ]""", """[ { "slug": "open", "title": { "fa": "باز", "en": "Open" } }, { "slug": "scale", "title": { "fa": "مقیاس", "en": "Scale" } } ]""", StringComparison.Ordinal),
            "h2", """{ "fa": "پرسش", "en": "Question" }""");
        var after = JsonNode.Parse((await new DerivedModelStore(new Store(more, screen)).GetPublishedAsync("form", "survey.question"))!.PayloadJson)!;
        Assert.Equal(new[] { "open", "scale" }, after["fields"]![0]!["options"]!.AsArray().Select(o => (string?)o!["value"]));

        // the screen never repeats the choices
        var model = JsonNode.Parse(ModelPayload)!.AsObject();
        Assert.Empty(ScreenFields.RepeatedChoices(JsonNode.Parse(screen.PayloadJson)!.AsObject(), model));
        var repeated = JsonNode.Parse("""
            { "purpose": "form", "form": { "fields": [ { "name": "kind", "kind": "select", "options": [ { "value": "open", "label": { "fa": "باز", "en": "Open" } } ] } ],
              "modes": { "edit": { "fields": { "kind": { "optionsFrom": "survey.kinds" } } } } } }
            """)!.AsObject();
        var errors = ScreenFields.RepeatedChoices(repeated, model);
        Assert.Contains(errors, e => e.Pointer == "/form/fields/0/options");
        Assert.Contains(errors, e => e.Pointer == "/form/modes/edit/fields/kind/optionsFrom");
    }

    [Fact]
    public void A_list_screen_names_the_buttons_it_offers()   // SCRUM-1270
    {
        var args = ModelDefaults.ListPage(Info(), ScreenArrangement.From(JsonNode.Parse("""{ "purpose": "list", "buttons": ["open", "delete"] }""")!.AsObject()))["args"]!;
        Assert.Null(args["newUrl"]);
        Assert.Null(args["exportUrl"]);
        Assert.Equal(new[] { "open", "delete" }, args["columns"]!.AsArray().Last()!["actions"]!.AsArray().Select(a => (string?)a!["key"]));
        var none = ModelDefaults.ListPage(Info(), ScreenArrangement.From(JsonNode.Parse("""{ "purpose": "list", "buttons": ["new"] }""")!.AsObject()))["args"]!;
        Assert.DoesNotContain(none["columns"]!.AsArray(), c => (string?)c!["key"] == "_actions");
        Assert.Equal("/survey/question/new", (string?)none["newUrl"]);

        var kind = new ScreenDefinitionKind();
        Assert.Empty(kind.Validate("""{ "purpose": "list", "buttons": ["new", "export", "open", "edit", "delete"] }""", new DefinitionLimits()));
        Assert.Contains(kind.Validate("""{ "purpose": "list", "buttons": ["print"] }""", new DefinitionLimits()), e => e.Pointer == "/buttons");
        Assert.Empty(kind.Validate("""{ "purpose": "form", "afterSave": "list" }""", new DefinitionLimits()));
        Assert.Contains(kind.Validate("""{ "purpose": "form", "afterSave": "home" }""", new DefinitionLimits()), e => e.Pointer == "/afterSave");
    }

    [Fact]
    public async Task The_derived_save_writes_only_what_the_forms_offer_in_each_mode()   // SCRUM-1270
    {
        static async Task<JsonObject?> Save(params PublishedDefinition[] screens)
            => await new DerivedModelStore(new Store([Model(), .. screens])).GetPublishedAsync("action", "survey.question.save") is { } d ? JsonNode.Parse(d.PayloadJson)!.AsObject() : null;

        // no form screen: the derived form shows every field, so the save writes every field in both modes and goes to the record
        var all = (await Save())!;
        Assert.Equal(new[] { "title", "note", "score", "kind", "project" }, all["parameters"]!["map"]!.AsObject().Select(p => p.Key));
        Assert.Null(all["parameters"]!["create"]);
        Assert.Equal("/survey/question/{id}", (string?)all["redirect"]);

        // a whole form that adds through another action and changes the note through the save: no create, the edit writes the note only, and afterSave goes to the list
        var whole = new PublishedDefinition("screen", "survey.question.form", "core", 1, """
            { "purpose": "form", "afterSave": "list", "form": { "fields": [ { "name": "title", "kind": "text" }, { "name": "note", "kind": "textArea" } ],
              "modes": { "create": { "actionKey": "survey.question.start" }, "edit": { "actionKey": "survey.question.save", "fields": { "title": null } } } } }
            """, "f1");
        var edit = (await Save(whole))!;
        Assert.False((bool)edit["parameters"]!["create"]!);
        Assert.Equal(new[] { "note" }, edit["parameters"]!["update"]!["map"]!.AsObject().Select(p => p.Key));
        Assert.Equal(new[] { "note" }, edit["parameters"]!["map"]!.AsObject().Select(p => p.Key));
        Assert.Equal("/survey/question", (string?)edit["redirect"]);
        Assert.Empty(new RecordSaveAction(null!).ValidateParameters(edit["parameters"]!.AsObject()));

        // an arranged form offers both modes with its fields
        var arranged = (await Save(new PublishedDefinition("screen", "survey.question.form", "core", 1, """{ "purpose": "form", "fields": ["title", "score"] }""", "f2")))!;
        Assert.Equal(new[] { "title", "score" }, arranged["parameters"]!["create"]!["map"]!.AsObject().Select(p => p.Key));
        Assert.Equal(new[] { "title", "score" }, arranged["parameters"]!["update"]!["map"]!.AsObject().Select(p => p.Key));

        // forms that post elsewhere only: the model has no derived save, so /a/m.x.save and the API's POST and PUT find none
        Assert.Null(await Save(new PublishedDefinition("screen", "survey.question.form", "core", 1, """
            { "purpose": "form", "form": { "actionKey": "survey.question.answer", "fields": [ { "name": "note", "kind": "textArea" } ] } }
            """, "f3")));
    }

    [Fact]
    public void Every_derived_button_carries_the_permission_of_the_action_it_calls()   // SCRUM-1270
    {
        var args = ModelDefaults.ListPage(Info())["args"]!;
        Assert.Equal("survey.question.write", (string?)args["newPermission"]);
        var actions = args["columns"]!.AsArray().Last()!["actions"]!.AsArray().ToDictionary(a => (string)a!["key"]!, a => (string?)a!["permission"]);
        Assert.Equal(new Dictionary<string, string?> { ["open"] = "survey.question.read", ["edit"] = "survey.question.write", ["delete"] = "survey.question.delete" }, actions);
        Assert.Equal("survey.question.write", (string?)ModelDefaults.DetailPage(Info())["args"]!["editPermission"]);
        // open leads to a whole detail page that names its own permission: the button carries that one
        var detail = ScreenArrangement.From(JsonNode.Parse("""{ "purpose": "detail", "page": { "layout": "detail-page", "permission": "survey.results.read" } }""")!.AsObject());
        var open = ModelDefaults.ListPage(Info(), null, null, detail)["args"]!["columns"]!.AsArray().Last()!["actions"]!.AsArray().First(a => (string?)a!["key"] == "open")!;
        Assert.Equal("survey.results.read", (string?)open["permission"]);
    }

    [Fact]
    public async Task A_form_screen_with_no_modes_leaves_the_model_without_a_derived_form_save_new_or_edit()   // SCRUM-1270
    {
        var noModes = new PublishedDefinition("screen", "survey.question.form", "core", 1, """{ "purpose": "form", "modes": [] }""", "m0");
        var store = new DerivedModelStore(new Store(Model(), noModes));
        Assert.Null(await store.GetPublishedAsync("action", "survey.question.save"));
        Assert.Null(await store.GetPublishedAsync("form", "survey.question"));
        Assert.Null(await store.GetPublishedAsync("form", "survey.question.form"));
        var list = JsonNode.Parse((await store.GetPublishedAsync("page", "survey.question"))!.PayloadJson)!["args"]!;
        Assert.Null(list["newUrl"]);
        Assert.Equal(new[] { "open", "delete" }, list["columns"]!.AsArray().Last()!["actions"]!.AsArray().Select(a => (string?)a!["key"]));
        Assert.Null(JsonNode.Parse((await store.GetPublishedAsync("page", "survey.question._detail"))!.PayloadJson)!["args"]!["editHref"]);

        // edit only: the save updates and refuses create, and the list has no new button
        var editOnly = new DerivedModelStore(new Store(Model(), new PublishedDefinition("screen", "survey.question.form", "core", 1, """{ "purpose": "form", "modes": ["edit"], "fields": ["note"] }""", "m1")));
        var save = JsonNode.Parse((await editOnly.GetPublishedAsync("action", "survey.question.save"))!.PayloadJson)!["parameters"]!;
        Assert.False((bool)save["create"]!);
        Assert.Equal(new[] { "note" }, save["update"]!["map"]!.AsObject().Select(p => p.Key));
        Assert.Null(JsonNode.Parse((await editOnly.GetPublishedAsync("page", "survey.question"))!.PayloadJson)!["args"]!["newUrl"]);

        var kind = new ScreenDefinitionKind();
        Assert.Empty(kind.Validate("""{ "purpose": "form", "modes": [] }""", new DefinitionLimits()));
        Assert.Contains(kind.Validate("""{ "purpose": "form", "modes": ["delete"] }""", new DefinitionLimits()), e => e.Pointer == "/modes");
    }

    [Fact]
    public async Task Delete_and_export_are_derived_only_while_a_screen_offers_them()   // SCRUM-1270: the old engine's rule, a key no screen uses is not derived
    {
        static async Task<(bool Delete, bool Export)> Derived(params PublishedDefinition[] more)
        {
            var store = new DerivedModelStore(new Store([Model(), .. more]));
            return (await store.GetPublishedAsync("action", "survey.question.delete") is not null, await store.GetPublishedAsync("action", "survey.question.export") is not null);
        }
        PublishedDefinition ListScreen(string buttons) => new("screen", "survey.question.list", "core", 1, "{ \"purpose\": \"list\", \"buttons\": " + buttons + " }", "l" + buttons.Length);

        Assert.Equal((true, true), await Derived());   // no screen of its own: the derived list offers every button (the admin models)
        Assert.Equal((true, true), await Derived(new PublishedDefinition("screen", "survey.question.form", "core", 1, """{ "purpose": "form", "fields": ["title"] }""", "f")));   // the list at /m/x is derived whole
        Assert.Equal((false, false), await Derived(ListScreen("""["new", "open", "edit"]""")));
        Assert.Equal((true, false), await Derived(ListScreen("""["new", "edit", "delete"]""")));
        Assert.Equal((false, true), await Derived(ListScreen("""["export"]""")));

        // a written page of another model that posts to the delete (the question delete of the questionnaire's detail), or a whole list that exports through the API
        var detail = new PublishedDefinition("screen", "survey.questionnaire.detail", "core", 1, """
            { "purpose": "detail", "page": { "layout": "detail-page", "regions": { "content": [ { "id": "q", "component": "data-grid", "inputs": { "columns": [ { "key": "_actions", "type": "actions",
              "actions": [ { "key": "delete", "url": "/a/survey.question.delete", "method": "post" } ] } ] } } ] } } }
            """, "d");
        Assert.Equal((true, false), await Derived(ListScreen("[]"), detail));
        Assert.Equal((false, false), await Derived(ListScreen("[]"), new PublishedDefinition("screen", "survey.questionnaire.detail", "core", 1, """{ "purpose": "detail", "page": { "url": "/a/survey.question.delete-all" } }""", "d2")));
        var wholeList = new PublishedDefinition("screen", "survey.question.list", "core", 1, """
            { "purpose": "list", "page": { "layout": "list-page", "template": "entity-list", "args": { "exportUrl": "/api/survey/question/export" } } }
            """, "w");
        Assert.Equal((false, true), await Derived(wholeList));

        // the API runs these actions, so DELETE /api/m/x/{id} and GET /api/m/x/export find none either
        var store = new DerivedModelStore(new Store(Model(), ListScreen("""["new", "open"]""")));
        Assert.Null(await new ActionExecutor(store, new AllowAll(), [new RecordDeleteAction(null!)]).ResolveAsync("survey.question.delete"));
    }

    [Fact]
    public async Task The_offer_index_is_built_once_per_signature_and_again_after_a_publish()   // SCRUM-1277
    {
        var list = new PublishedDefinition("screen", "survey.question.list", "core", 1, """{ "purpose": "list", "buttons": ["new"] }""", "o1");
        var form = new PublishedDefinition("form", "survey.other", "core", 1, """{ "actionKey": "survey.question.export", "fields": [] }""", "o2");
        var cache = new DerivedModelStore.OfferCache();
        var store = new DerivedModelStore(new Store(Model(), list, form), offers: cache);
        for (var i = 0; i < 3; i++)
        {
            Assert.Null(await store.GetPublishedAsync("action", "survey.question.delete"));
            Assert.NotNull(await store.GetPublishedAsync("action", "survey.question.export"));   // a form names it as its actionKey
        }
        Assert.Equal(1, cache.Builds);

        // a publish changes the signature: the index is built again, and reads the new definitions
        var page = new PublishedDefinition("page", "survey.board", "core", 1, """{ "layout": "dashboard", "links": ["/a/a/survey.question.delete"] }""", "o3");
        var published = new DerivedModelStore(new Store(Model(), list, form, page), offers: cache);
        Assert.NotNull(await published.GetPublishedAsync("action", "survey.question.delete"));   // overlapping occurrences of /a/ are each read
        Assert.NotNull(await published.GetPublishedAsync("action", "survey.question.export"));
        Assert.Equal(2, cache.Builds);
    }

    [Fact]
    public async Task A_screen_that_cannot_be_read_fails_each_lookup_with_its_own_exception()   // SCRUM-1282
    {
        // a property written twice: the payload parses, reading it fails
        var broken = new PublishedDefinition("screen", "survey.question.list", "core", 1, """{ "purpose": "list", "purpose": "list" }""", "b1");
        var cache = new DerivedModelStore.OfferCache();
        var store = new DerivedModelStore(new Store(Model(), broken), offers: cache);
        var first = await Assert.ThrowsAnyAsync<ArgumentException>(() => store.GetPublishedAsync("action", "survey.question.delete"));
        var second = await Assert.ThrowsAnyAsync<ArgumentException>(() => store.GetPublishedAsync("action", "survey.question.delete"));
        Assert.NotSame(first, second);   // never the one stored exception, whose stack every request would write into
        Assert.Contains("survey.question", first.Message, StringComparison.Ordinal);
        Assert.NotNull(first.InnerException);
        Assert.Same(first.InnerException, second.InnerException);   // the fault itself, kept once in the index
        Assert.Equal(1, cache.Builds);
    }

    private sealed class AllowAll : IDefinitionAccess
    {
        public Task<bool> CanOpenAsync(string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default) => Task.FromResult(true);
    }

    [Fact]
    public async Task The_new_and_edit_buttons_and_addresses_follow_the_modes_the_form_offers()   // SCRUM-1270
    {
        // a derived form whose screen leaves create out: create is false (its address is not found), the list has no new button, the detail keeps edit
        var editOnly = new PublishedDefinition("screen", "survey.question.form", "core", 1, """{ "purpose": "form", "modes": ["edit"] }""", "e1");
        var store = new DerivedModelStore(new Store(Model(), editOnly));
        var form = JsonNode.Parse((await store.GetPublishedAsync("form", "survey.question"))!.PayloadJson)!;
        Assert.False(FormModes.Offers(form, FormModes.Create));
        Assert.True(FormModes.Offers(form, FormModes.Edit));
        Assert.Empty(FormModes.CheckShape(form));
        Assert.Null(JsonNode.Parse((await store.GetPublishedAsync("page", "survey.question"))!.PayloadJson)!["args"]!["newUrl"]);
        Assert.NotNull(JsonNode.Parse((await store.GetPublishedAsync("page", "survey.question._detail"))!.PayloadJson)!["args"]!["editHref"]);

        // a screen's own whole form with create only: no edit button in the list or the detail, and the form's edit mode is off
        var createOnly = new PublishedDefinition("screen", "survey.question.form", "core", 1, """
            { "purpose": "form", "form": { "actionKey": "survey.question.save", "fields": [ { "name": "title", "kind": "text" } ], "modes": { "edit": false } } }
            """, "c1");
        store = new DerivedModelStore(new Store(Model(), createOnly));
        var list = JsonNode.Parse((await store.GetPublishedAsync("page", "survey.question"))!.PayloadJson)!["args"]!;
        Assert.Equal("/survey/question/new", (string?)list["newUrl"]);
        Assert.DoesNotContain(list["columns"]!.AsArray().Last()!["actions"]!.AsArray(), a => (string?)a!["key"] == "edit");
        Assert.Null(JsonNode.Parse((await store.GetPublishedAsync("page", "survey.question._detail"))!.PayloadJson)!["args"]!["editHref"]);
        var save = JsonNode.Parse((await store.GetPublishedAsync("action", "survey.question.save"))!.PayloadJson)!["parameters"]!;
        Assert.False((bool)save["update"]!);   // the save follows: no form changes a row

        // the screen's modes hold for its own whole form too
        var wholeEditOnly = new PublishedDefinition("screen", "survey.question.form", "core", 1, """
            { "purpose": "form", "modes": ["edit"], "form": { "actionKey": "survey.question.save", "fields": [ { "name": "title", "kind": "text" } ] } }
            """, "w1");
        store = new DerivedModelStore(new Store(Model(), wholeEditOnly));
        Assert.False(FormModes.Offers(JsonNode.Parse((await store.GetPublishedAsync("form", "survey.question"))!.PayloadJson), FormModes.Create));
        Assert.Null(JsonNode.Parse((await store.GetPublishedAsync("page", "survey.question"))!.PayloadJson)!["args"]!["newUrl"]);
    }

    [Fact]
    public async Task A_save_refuses_the_mode_no_form_offers()   // SCRUM-1270
    {
        var parameters = JsonNode.Parse("""{ "recordType": "survey.question", "map": { "note": "note" }, "create": false, "update": { "map": { "note": "note" } } }""")!.AsObject();
        var created = await new RecordSaveAction(null!).ExecuteAsync(new ActionInvocation(new Dictionary<string, string?> { ["note"] = "x", ["title"] = "y" }, "en", ["Survey.Respondent"], "u1", parameters), default);
        Assert.False(created.Ok);
        Assert.NotNull(created.FormError);
        Assert.Contains(new RecordSaveAction(null!).ValidateParameters(JsonNode.Parse("""{ "recordType": "survey.question", "map": { "note": "note" }, "update": "yes" }""")!.AsObject()), e => e.Pointer == "/update");
    }

    [Fact]
    public async Task The_store_derives_what_is_not_stored_and_a_stored_definition_wins()
    {
        var storedPage = new PublishedDefinition("page", "survey.question", "core", 1, """{ "layout": "list-page" }""", "s1");
        var store = new DerivedModelStore(new Store(Model(), storedPage));
        Assert.Same(storedPage, await store.GetPublishedAsync("page", "survey.question"));
        Assert.Equal("entity-details", (string?)JsonNode.Parse((await store.GetPublishedAsync("page", "survey.question._detail"))!.PayloadJson)!["template"]);
        Assert.NotNull(await store.GetPublishedAsync("form", "survey.question"));
        Assert.NotNull(await store.GetPublishedAsync("data-source", "survey.question"));
        Assert.NotNull(await store.GetPublishedAsync("data-source", "survey.question.options"));
        foreach (var action in ModelDefaults.Actions) Assert.NotNull(await store.GetPublishedAsync("action", "survey.question." + action));
        Assert.Null(await store.GetPublishedAsync("page", "survey.other"));
        Assert.Null(await store.GetPublishedAsync("page", "survey.question.board"));   // no such screen
        Assert.Empty(await store.ListPublishedAsync("data-source"));                    // lists hold the stored definitions only
    }

    [Fact]
    public async Task A_written_screen_wins_over_the_derived_one()
    {
        var screen = new PublishedDefinition("screen", "survey.question.list", "core", 1, """{ "purpose": "list", "fields": ["title"] }""", "c1");
        var board = new PublishedDefinition("screen", "survey.question.board", "core", 1, """{ "purpose": "dashboard", "page": { "layout": "dashboard" } }""", "c2");
        var store = new DerivedModelStore(new Store(Model(), screen, board));
        var list = JsonNode.Parse((await store.GetPublishedAsync("page", "survey.question"))!.PayloadJson)!;
        Assert.Equal(new[] { "title", "_actions" }, list["args"]!["columns"]!.AsArray().Select(c => (string?)c!["key"]));
        var whole = JsonNode.Parse((await store.GetPublishedAsync("page", "survey.question.board"))!.PayloadJson)!;
        Assert.Equal(("dashboard", "survey.question.read"), ((string?)whole["layout"], (string?)whole["permission"]));
    }

    [Theory]
    [InlineData("/survey/question", "/p/survey.question")]
    [InlineData("/survey/question/", "/p/survey.question")]
    [InlineData("/survey/question/new", "/f/survey.question")]
    [InlineData("/survey/question/7", "/p/survey.question._detail?id=7")]
    [InlineData("/survey/question/7/edit", "/f/survey.question/7")]
    [InlineData("/survey/question/board", "/p/survey.question.board")]
    [InlineData("/survey/question/entry", "/f/survey.question.entry")]
    [InlineData("/survey/home", "/p/survey.home")]
    [InlineData("/survey/question/9/delete", null)]
    [InlineData("/survey/question/missing", null)]
    [InlineData("/survey/other", null)]
    public async Task A_slug_address_goes_to_the_generic_host(string path, string? expected)
    {
        var models = new HashSet<string> { "survey.question" };
        var screens = new Dictionary<string, bool> { ["survey.question.board"] = false, ["survey.question.entry"] = true, ["survey.home"] = false };
        var segments = ModelAddresses.Segments(path);
        Assert.NotNull(segments);
        var target = await ModelAddresses.RewriteAsync(segments!, key => Task.FromResult(models.Contains(key)),
            key => Task.FromResult(screens.TryGetValue(key, out var form) ? (true, form) : (false, false)));
        Assert.Equal(expected, target);
    }

    [Theory]   // SCRUM-1250: a model that names its detail page opens it at /m/x/{id}; its other addresses do not change
    [InlineData("/moc/change/12", "/p/moc.change-details?id=12")]
    [InlineData("/moc/change/12?tab=files", "/p/moc.change-details?id=12&tab=files")]
    [InlineData("/moc/change", "/p/moc.change")]
    [InlineData("/moc/change/12/edit", "/f/moc.change/12")]
    public async Task A_model_that_names_its_detail_page_opens_it_at_its_record_address(string path, string expected)
    {
        var at = path.IndexOf('?');
        var segments = ModelAddresses.Segments(at < 0 ? path : path[..at]);
        var target = await ModelAddresses.RewriteAsync(segments!, key => Task.FromResult(key == "moc.change"), _ => Task.FromResult((false, false)),
            at < 0 ? null : path[at..], detailPage: key => Task.FromResult<string?>(key == "moc.change" ? "/p/moc.change-details?id={id}" : null));
        Assert.Equal(expected, target);
        Assert.Equal("/p/moc.change-details?id={id}", ModelAddresses.DetailPageOf("""{ "detailPage": "/p/moc.change-details?id={id}" }"""));
        Assert.Null(ModelAddresses.DetailPageOf("""{ "fields": [] }"""));
    }

    [Theory]
    [InlineData("/p/survey.question")]
    [InlineData("/api/survey/question")]
    [InlineData("/admin/model")]
    [InlineData("/account/login")]
    [InlineData("/Home/Index")]
    [InlineData("/survey")]
    [InlineData("/css/site.css")]
    [InlineData("/survey/new")]
    public void Reserved_and_other_paths_are_never_slug_addresses(string path) => Assert.Null(ModelAddresses.Segments(path));

    [Fact]
    public void A_screen_is_a_form_by_its_purpose_or_its_own_form()
    {
        Assert.True(ModelAddresses.IsForm("""{ "purpose": "form" }"""));
        Assert.True(ModelAddresses.IsForm("""{ "purpose": "custom", "form": { "fields": [] } }"""));
        Assert.False(ModelAddresses.IsForm("""{ "purpose": "list" }"""));
        Assert.False(ModelAddresses.IsForm("not json"));
    }
}
