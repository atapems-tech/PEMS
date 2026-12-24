
namespace PEMS.Tests.Web;

/// <summary>
/// SCRUM-928: every link of the home "What requires your attention" grid opens a definition page (<c>/p/{key}</c>) whose page definition exists,
/// never a legacy MVC route (<c>/Permit</c>, <c>/WorkOrder</c>, <c>/Letter/MyReferrals</c>, <c>/EngineeringDocuments</c>).
/// </summary>
public class HomeAttentionLinksTests
{
    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "PEMS.Web", "PEMS.Web.csproj"))) dir = dir.Parent;
        Assert.NotNull(dir);
        return dir!.FullName;
    }

    [Fact]
    public void Every_attention_link_opens_an_existing_definition_page()
    {
        var root = Root();
        var rows = PEMS.Tests.TestSupport.ShippedDefinitions.Payload("data-source", "home-attention")["parameters"]!["rows"]!.AsArray();   // SCRUM-1087: the rows are data
        var urls = rows.Select(r => r!["columns"]!["url"]!.GetValue<string>().Trim('\'')).ToList();   // an expression: a text in single quotes
        Assert.True(urls.Count >= 6, "expected the six attention rows, found " + urls.Count);

        // SCRUM-1313: every shipped page, its own file or held in a container
        var pageKeys = PEMS.Tests.TestSupport.ShippedDefinitions.All("page", Path.Combine(root, "PEMS.Persistence", "Definitions", "System"))
            .SelectMany(f => f.Envelope["payload"]?["details"] is System.Text.Json.Nodes.JsonObject   // SCRUM-1241: a list page may hold its details page
                ? new[] { f.Key, f.Key + "-details" } : new[] { f.Key })
            .ToHashSet(StringComparer.Ordinal);

        foreach (var url in urls)
        {
            Assert.StartsWith("/p/", url);
            var key = url[3..].Split('?', 2)[0];
            Assert.True(pageKeys.Contains(key), $"'{url}' names no page definition '{key}'");
        }
    }
}
