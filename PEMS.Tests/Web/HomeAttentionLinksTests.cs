using System.Text.RegularExpressions;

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

    // the last string literal of each `new HomeAttentionRow(...)` call is its Url (the record is Name, Count, Url)
    private static readonly Regex AttentionUrl = new(@"new HomeAttentionRow\((?:[^;]*?)""(?<url>/[^""]*)""\)\);", RegexOptions.Singleline);

    [Fact]
    public void Every_attention_link_opens_an_existing_definition_page()
    {
        var root = Root();
        var source = File.ReadAllText(Path.Combine(root, "PEMS.Web", "Services", "HomeOperations.cs"));
        var urls = AttentionUrl.Matches(source).Select(m => m.Groups["url"].Value).ToList();
        Assert.True(urls.Count >= 6, "expected the six attention rows, found " + urls.Count);

        var pageDir = Path.Combine(root, "PEMS.Persistence", "Definitions", "System", "page");
        var pageKeys = Directory.EnumerateFiles(pageDir, "*.json", SearchOption.AllDirectories)
            .SelectMany(f => System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(f))?["payload"]?["details"] is System.Text.Json.Nodes.JsonObject   // SCRUM-1241: a list page may hold its details page
                ? new[] { Path.GetFileNameWithoutExtension(f), Path.GetFileNameWithoutExtension(f) + "-details" } : new[] { Path.GetFileNameWithoutExtension(f) })
            .ToHashSet(StringComparer.Ordinal);

        foreach (var url in urls)
        {
            Assert.StartsWith("/p/", url);
            var key = url[3..].Split('?', 2)[0];
            Assert.True(pageKeys.Contains(key), $"'{url}' names no page definition '{key}'");
        }
    }
}
