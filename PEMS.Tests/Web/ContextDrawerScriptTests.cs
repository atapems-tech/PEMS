using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Web;

/// <summary>SCRUM-1250 (review of wave 2, finding 8): the context drawer sets the title, summary and related titles as text; only the content is parsed, as a finished HTML fragment.</summary>
public sealed class ContextDrawerScriptTests
{
    private static string Script() => File.ReadAllText(Path.Combine(SupportedReleases.RepoRoot(), "PEMS.Web", "wwwroot", "js", "views", "shared-context-drawer.js"));

    [Fact]
    public void Only_the_content_is_parsed_as_html()
    {
        var js = Script();
        Assert.Contains("PemsTemplate.html(root.querySelector('[data-slot=\"content\"]'), data.content)", js);
        Assert.Contains("title: data.title", js);
        Assert.Contains("summary: data.summary", js);
        Assert.Contains("link.textContent = r.title", js);
        Assert.DoesNotContain("data-slot=\"title\"", js);
        Assert.DoesNotContain("data-slot=\"summary\"", js);
        Assert.DoesNotContain("PemsTemplate.html(link", js);
        Assert.Equal(1, js.Split("PemsTemplate.html(").Length - 1);
    }
}
