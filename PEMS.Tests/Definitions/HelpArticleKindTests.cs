using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-985 (ADR-0017): the help-article kind (the sample of the harness): both languages required, a known type, stable codes, and the values the applier compares.</summary>
public sealed class HelpArticleKindTests
{
    private const string Sample = """
        { "code": "TL-PROC-01", "category": "tool-loans", "categoryTitle": { "fa": "امانت ابزار", "en": "Tool loans" }, "type": "Workflow", "order": 1, "roles": ["ToolLoans.StoreKeeper"],
          "title": { "fa": "روش اجرایی امانت ابزار", "en": "Tool loan procedure" },
          "summary": { "fa": "چگونه ابزار امانت گرفته و بازگردانده می‌شود.", "en": "How a tool is borrowed and returned." },
          "body": { "fa": "<h2>هدف</h2><p>...</p>", "en": "<h2>Purpose</h2><p>...</p>" },
          "keywords": { "fa": "امانت، ابزار", "en": "loan, tool" }, "related": ["TL-PROC-02"] }
        """;

    private static IReadOnlyList<DefinitionFieldError> Check(string payload) => new HelpArticleKind().Validate(payload, new DefinitionLimits());

    [Fact]
    public void The_sample_is_valid_and_points_to_its_related_articles()
    {
        Assert.Empty(Check(Sample));
        Assert.Contains(new HelpArticleKind().References(Sample), r => r.ToKind == "help-article" && r.ToKey == "TL-PROC-02");
    }

    [Fact]
    public void A_wrong_article_is_refused()
    {
        Assert.Contains(Check(Sample.Replace("\"en\": \"Tool loan procedure\"", "\"en\": \"\"")), e => e.Pointer == "/title");
        Assert.Contains(Check(Sample.Replace(", \"en\": \"<h2>Purpose</h2><p>...</p>\"", "")), e => e.Pointer == "/body");
        Assert.Contains(Check(Sample.Replace("\"Workflow\"", "\"Essay\"")), e => e.Pointer == "/type");
        Assert.Contains(Check(Sample.Replace("\"TL-PROC-01\"", "\"TL PROC 01\"")), e => e.Pointer == "/code");
        Assert.Contains(Check(Sample.Replace("\"order\": 1,", "\"order\": 1, \"logo\": \"x.png\",")), e => e.Pointer == "/logo");
    }

    [Fact]
    public void SCRUM_1137_category_order_and_visuals_are_accepted_and_checked()
    {
        const string visual = "\"visuals\": [ { \"type\": \"LifecycleDiagram\", \"order\": 0, \"definition\": { \"Nodes\": [], \"Edges\": [] }, " +
            "\"caption\": { \"fa\": \"چرخه\", \"en\": \"Lifecycle\" }, \"accessibility\": { \"fa\": \"نمودار چرخه\", \"en\": \"Lifecycle diagram\" } } ], ";
        var withBoth = Sample.Replace("\"order\": 1,", "\"order\": 1, \"categoryOrder\": 3, " + visual);
        Assert.Empty(Check(withBoth));
        Assert.Contains(Check(withBoth.Replace("\"categoryOrder\": 3", "\"categoryOrder\": \"three\"")), e => e.Pointer == "/categoryOrder");
        Assert.Contains(Check(withBoth.Replace("\"en\": \"Lifecycle\"", "\"en\": \"\"")), e => e.Pointer == "/visuals/0/caption");
        Assert.Contains(Check(withBoth.Replace("\"type\": \"LifecycleDiagram\",", "\"type\": \"LifecycleDiagram\", \"colour\": \"red\",")), e => e.Pointer == "/visuals/0/colour");
        Assert.Contains(Check(withBoth.Replace("\"definition\": { \"Nodes\": [], \"Edges\": [] }", "\"definition\": \"x\"")), e => e.Pointer == "/visuals/0/definition");
        // the visuals and the category order are not compared values: an article keeps its fingerprint
        Assert.Equal(HelpArticleKind.Values((JsonObject)JsonNode.Parse(Sample)!), HelpArticleKind.Values((JsonObject)JsonNode.Parse(withBoth)!));
    }

    [Fact]
    public void SCRUM_1232_a_bundle_holds_the_category_once_and_gives_the_same_articles()
    {
        var article = (JsonObject)JsonNode.Parse(Sample)!;
        var inner = (JsonObject)article.DeepClone();
        inner.Remove("category"); inner.Remove("categoryTitle");
        var second = (JsonObject)inner.DeepClone();
        second["code"] = "TL-PROC-02"; second["related"] = new JsonArray("TL-PROC-01");
        var bundle = new JsonObject { ["category"] = "tool-loans", ["categoryTitle"] = article["categoryTitle"]!.DeepClone(), ["categoryIcon"] = "bi-tools", ["articles"] = new JsonArray(inner, second) };
        var json = bundle.ToJsonString();

        Assert.Empty(Check(json));
        var articles = HelpArticleKind.Articles(bundle);
        Assert.Equal(new[] { "TL-PROC-01", "TL-PROC-02" }, articles.Select(a => a["code"]!.GetValue<string>()));
        Assert.All(articles, a => Assert.Equal("bi-tools", a["categoryIcon"]!.GetValue<string>()));
        // the article of the bundle compares equal to the same article in its own file, so a stored article is not rewritten
        Assert.Equal(HelpArticleKind.Values(article), HelpArticleKind.Values(articles[0]));
        Assert.Contains(new HelpArticleKind().References(json), r => r.ToKey == "TL-PROC-02");
        Assert.Contains(new HelpArticleKind().References(json), r => r.ToKey == "TL-PROC-01");
        // the one-article shape stays valid
        Assert.Single(HelpArticleKind.Articles(article));
        Assert.False(HelpArticleKind.IsBundle(article));
        // a bad article is pointed at inside the bundle; a repeated code and an unknown bundle property are refused
        Assert.Contains(Check(json.Replace("\"Workflow\"", "\"Essay\"")), e => e.Pointer == "/articles/0/type");
        Assert.Contains(Check(json.Replace("\"TL-PROC-02\",", "\"TL-PROC-01\",")), e => e.Pointer == "/articles/1/code" && e.Code == "duplicate-key");
        Assert.Contains(Check(json.Replace("\"categoryIcon\":", "\"logo\":\"x\",\"categoryIcon\":")), e => e.Pointer == "/logo");
        Assert.Contains(Check("{\"category\":\"tool-loans\",\"articles\":[]}"), e => e.Pointer == "/articles");
    }

    [Fact]
    public void The_applier_compares_every_text_per_language()
    {
        var values = HelpArticleKind.Values((JsonObject)JsonNode.Parse(Sample)!);
        Assert.Equal("Tool loan procedure", values["title.en"]);
        Assert.Equal("روش اجرایی امانت ابزار", values["title.fa"]);
        Assert.Equal("ToolLoans.StoreKeeper", values["roles"]);
        Assert.Equal("1", values["order"]);
        Assert.Equal("tool-loans", values["category"]);
    }
}
