using System.Text.Json.Nodes;
using PEMS.Application.Expressions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1080, SCRUM-1082: the letter templates and the correspondence report as definitions: who may do what, the tokens a template may hold, the preview with sample values, the parts of the report.</summary>
public sealed class LetterTemplateShippedTests
{
    private static JsonObject Template() => ShippedDefinitions.Payload("model", "correspondence.letter-template");

    private static JsonArray Rules() => ShippedDefinitions.ContainerPayload("model", "correspondence.letter-template")["rules"]!["validation"]!.AsArray();

    private static bool Refused(string subject, string? body, string? type = null)
    {
        var values = new Dictionary<string, object?> { ["name"] = "t", ["subject"] = subject, ["body"] = body, ["letter-type"] = type, ["priority"] = "Normal", ["confidentiality"] = "Internal" };
        return Rules().Any(r => ExpressionCompiler.Compile((string)r!["when"]!, ["values"]).EvaluateCondition(new ExpressionContext(new Dictionary<string, object?> { ["values"] = values }, new DateTime(2026, 12, 24))));
    }

    [Fact]
    public void A_template_is_kept_by_who_approves_letters_and_nobody_deletes_one()
    {
        var access = ShippedDefinitions.ContainerPayload("model", "correspondence.letter-template")["access"]!;
        Assert.Null(access["permissions"]);   // read for a model only: the right of a write stands on its action
        Assert.All(new[] { "create", "save", "activate", "deactivate" }, a => Assert.Equal("Correspondence.Approve", (string?)ShippedDefinitions.Payload("action", "letter-template-" + a)["permission"]));
        Assert.Contains("delete", ModelDerivedOff.Of(access.AsObject()));
        Assert.Equal("Correspondence.Approve", (string?)ShippedDefinitions.Payload("data-source", "letter-templates")["permission"]);
        Assert.Equal("Correspondence.Approve", (string?)ShippedDefinitions.Payload("data-source", "letter-template-preview")["permission"]);
        Assert.Equal("Correspondence.Create", (string?)ShippedDefinitions.Payload("data-source", "letter-compose-templates-opts")["permission"]);
        Assert.NotNull(Template()["fields"]);
    }

    [Fact]
    public void Only_the_known_tokens_are_saved()
    {
        Assert.False(Refused("Re {{ParentSubject}} {{ date }}", "<p>{{SenderName}}</p>"));
        Assert.False(Refused("Plain", null, "Incoming"));
        Assert.True(Refused("Re {{Bogus}}", null));
        Assert.True(Refused("Re", "<p>{{Other}}</p>"));
        // a word that is no choice is refused by the field itself
        Assert.All(new[] { "letter-type", "priority", "confidentiality" },
            slug => Assert.False((bool)Template()["fields"]!.AsArray().Single(f => (string?)f!["slug"] == slug)!["newValues"]!));
        Assert.Contains("{{SenderName}}", (string?)Rules()[^1]!["message"]!["en"]);
        Assert.Contains("{{SenderName}}", (string?)Rules()[^1]!["message"]!["fa"]);
    }

    [Fact]
    public void The_preview_shows_sample_values_and_leaves_an_unknown_token_as_typed()
    {
        var computed = ShippedDefinitions.Payload("data-source", "letter-template-preview")["parameters"]!["computed"]!.AsArray();
        string? Shown(string name, Dictionary<string, object?> row) => ExpressionCompiler.Compile((string)computed.Single(c => (string?)c!["name"] == name)!["expression"]!, ["row", "user"])
            .Evaluate(new ExpressionContext(new Dictionary<string, object?> { ["row"] = row, ["user"] = new Dictionary<string, object?> { ["name"] = "sara" } }, new DateTime(2026, 12, 24))) as string;
        var row = new Dictionary<string, object?> { ["subject"] = "Re {{ParentSubject}} - {{Bogus}} - {{LetterType}}", ["body"] = "<p>{{UserName}} / {{Counterparty}} / {{ParentNumber}}</p>", ["letter-type"] = null, ["name"] = "Reminder" };
        Assert.Equal("Re Reminder - {{Bogus}} - Outgoing", Shown("subjectText", row));
        Assert.Equal("<p>sara / CO-0001 / LTR-0001</p>", Shown("bodyText", row));
    }

    [Fact]
    public void Every_part_of_the_report_reads_the_same_filter_and_every_active_letter()
    {
        var parts = new[] { ("report-correspondence-letters", ""), ("report-correspondence-volume", ""), ("report-correspondence-chart-by-status-counts", ""), ("report-correspondence-chart-by-discipline-counts", ""),
            ("report-correspondence-top-senders-counts", ""), ("report-correspondence-top-tags-counts", "letter."), ("report-correspondence-referrals", "letter.") };
        foreach (var (key, path) in parts)
        {
            var parameters = ShippedDefinitions.Payload("data-source", key)["parameters"]!;
            Assert.Equal((key, "Correspondence.View"), (key, (string?)parameters["permission"]));   // SCRUM-1417: every letter, for who reads letters
            var where = parameters["where"]!;
            Assert.Equal(("param:projectId?", "param:disciplineId?"), ((string?)where[path + "project"], (string?)where[path + "discipline"]));
            Assert.Equal("""{"gte":"param:fromDate?","lte":"param:toDate?"}""", where[path + "letter-date"]!.ToJsonString());
            Assert.True((bool)where[path + "is-active"]!, key);
        }
    }
}
