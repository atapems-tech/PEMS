using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1258 (W2-C of SCRUM-1250, design §3.4d): a model names its permissions by its slugs: read, write and one per transition of its workflow. Synthetic data only.</summary>
public sealed class ModelPermissionsTests
{
    private const string Workflow = """
        { "slug": "approval", "model": "question",
          "statuses": [ { "slug": "draft", "title": { "en": "Draft", "fa": "پیش‌نویس" }, "initial": true }, { "slug": "done", "title": { "en": "Done", "fa": "انجام‌شده" }, "final": true } ],
          "transitions": [ { "slug": "finish", "title": { "en": "Finish", "fa": "پایان" }, "from": [ "draft" ], "to": "done" },
                           { "slug": "write", "title": { "en": "Same as write", "fa": "تکراری" }, "from": [ "draft" ], "to": "done" },
                           { "slug": "Bad Slug", "from": [ "draft" ], "to": "done" } ] }
        """;

    [Fact]
    public void A_model_has_read_write_and_one_permission_per_transition()
    {
        var entries = ModelPermissions.Of("survey.question", "Question", Workflow);
        Assert.Equal(new[] { "survey.question.read", "survey.question.write", "survey.question.finish" }, entries.Select(e => e.Name));
        Assert.All(entries, e => Assert.Equal("survey.question", e.Resource));
        Assert.Equal(new[] { "read", "write", "finish" }, entries.Select(e => e.Action));
        Assert.Contains("Question", entries[2].Description);
    }

    [Fact]
    public void A_model_without_a_workflow_has_read_and_write_and_a_record_type_has_none()
    {
        Assert.Equal(2, ModelPermissions.Of("survey.question", null, null).Count);
        Assert.Equal(2, ModelPermissions.Of("survey.question", null, "not json").Count);
        Assert.Empty(ModelPermissions.Of("km-category", null, null));
    }

    [Fact]
    public void The_title_of_a_model_is_read_in_english_then_persian()
    {
        Assert.Equal("Question", ModelPermissions.TitleEn("""{ "fa": "پرسش", "en": "Question" }"""));
        Assert.Equal("پرسش", ModelPermissions.TitleEn("""{ "fa": "پرسش" }"""));
        Assert.Null(ModelPermissions.TitleEn(null));
    }
}
