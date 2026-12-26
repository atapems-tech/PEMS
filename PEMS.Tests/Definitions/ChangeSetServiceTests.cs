using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Persistence.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1257 (W2-A of SCRUM-1250, design §3.4a): the pure parts of the check and the undo of a change set.</summary>
public sealed class ChangeSetServiceTests
{
    private static ChangeSetItem Item(string kind, string module, string? model, string slug)
        => new(1, kind, module, model, slug, 2, "draft", "{}", "", null, "editor", DateTime.UtcNow, null, null);

    [Fact]
    public void A_draft_hangs_on_its_module_and_a_screen_or_workflow_on_its_model()
    {
        Assert.Empty(ChangeSetService.Parents(Item("module", "survey", null, "survey")));
        Assert.Equal(new[] { ("module", "survey") }, ChangeSetService.Parents(Item("model", "survey", null, "question")));
        Assert.Equal(new[] { ("module", "survey"), ("model", "survey.question") }, ChangeSetService.Parents(Item("screen", "survey", "question", "board")));
        Assert.Equal(new[] { ("module", "survey") }, ChangeSetService.Parents(Item("screen", "survey", null, "home")));
        Assert.Equal(new[] { ("module", "survey"), ("model", "survey.question") }, ChangeSetService.Parents(Item("workflow", "survey", "question", "question-flow")));
    }

    [Fact]
    public void The_preview_also_names_the_pages_and_forms_a_draft_changes()
    {
        static ChangedDefinition Changed(string kind, string key, bool there) => new(kind, key, null, there ? new SectionedDefinition(kind, key, "{}", null, null, null, "/x/y/payload") : null);
        ChangedDefinition[] changed = [Changed("page", "items", true), Changed("form", "items", true), Changed("action", "items-save", true), Changed("page", "gone", false)];
        Assert.Equal(["/survey/home", "/p/items", "/f/items"], ChangeSetService.Addresses(Item("screen", "survey", null, "home"), true, changed));
        Assert.Equal(["/p/items", "/f/items"], ChangeSetService.Addresses(Item("screen", "survey", null, "home"), false, changed));   // a container headed by a page has no address of its own
    }

    [Fact]
    public void A_missing_reference_to_another_draft_of_the_set_does_not_count()
    {
        var members = new HashSet<(string Kind, string Key)> { ("model", "survey.question") };
        Assert.True(ChangeSetService.InSet("/references/model/survey.question", members));
        Assert.False(ChangeSetService.InSet("/references/model/survey.answer", members));
        Assert.False(ChangeSetService.InSet("/fields/0", members));
    }

    [Theory]
    [InlineData("module", "survey", null, "survey", "/survey")]
    [InlineData("model", "survey", null, "question", "/survey/question")]
    [InlineData("screen", "survey", "question", "board", "/survey/question/board")]
    [InlineData("screen", "survey", null, "home", "/survey/home")]
    [InlineData("workflow", "survey", "question", "question-flow", "/survey/question")]
    public void The_preview_names_the_address_once_published(string kind, string module, string? model, string slug, string address)
        => Assert.Equal(address, ChangeSetService.Address(Item(kind, module, model, slug)));

    [Fact]
    public void Undo_keeps_the_fields_the_set_added_as_retired_fields()
    {
        const string before = """{"fields":[{"slug":"title","type":"text","title":{"en":"Title","fa":"عنوان"}}]}""";
        const string mine = """{"fields":[{"slug":"title","type":"text","title":{"en":"Title","fa":"عنوان"}},{"slug":"score","type":"int","required":true,"title":{"en":"Score","fa":"امتیاز"}}]}""";
        var merged = JsonNode.Parse(ChangeSetService.RetireNewFields(before, mine)!)!["fields"]!.AsArray();
        Assert.Equal(2, merged.Count);
        Assert.Equal("score", (string?)merged[1]!["slug"]);
        Assert.True((bool)merged[1]!["retired"]!);
        Assert.Null(merged[1]!["required"]);
        Assert.Null(ChangeSetService.RetireNewFields(before, before));   // nothing added: a plain rollback
    }

    [Fact]
    public void Every_planned_change_has_a_note_in_both_languages()
    {
        foreach (var change in new[] { "create-schema", "create-table", "add-column", "add-index", "widen-column", "drop-index", "rename-column", "add-default", "fill-column" })
        {
            var note = ChangeSetService.SqlNote(change);
            Assert.NotEqual(change, note.En);
            Assert.NotEqual(note.En, note.Fa);
            Assert.Equal(note.Fa, note.In("fa-IR"));
        }
    }
}
