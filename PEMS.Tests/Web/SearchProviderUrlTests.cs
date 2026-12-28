using System.Reflection;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Web;

/// <summary>
/// SCRUM-548: the help article results of the Ctrl+K palette and global search linked to <c>/Help/Article/{code}</c>, a 404,
/// because <c>HelpController.Article(string code)</c> reads the code from the query string. Every URL of a search
/// hit or a palette action must name an existing action, and a value in the path is only bound when that action has an <c>id</c> parameter.
/// </summary>
public class SearchProviderUrlTests
{
    private static readonly Regex Address = new(@"^(?<path>/[A-Za-z]+(?:/[A-Za-z0-9-]+)+)(?<id>/\{[^}]+\})?(?<query>\?.*)?$");

    /// <summary>SCRUM-1087: the addresses are data: the hits of the models that declare a search, and the actions of the palette (of a module or a model).</summary>
    public static IEnumerable<object[]> ShippedUrls()
    {
        foreach (var file in new[] { "model", "module" }.SelectMany(kind => Directory.EnumerateFiles(Path.Combine(ShippedDefinitions.Folder, kind), "*.json", SearchOption.AllDirectories)))
        {
            var payload = JsonNode.Parse(File.ReadAllText(file))!["payload"]!;
            var own = payload["model"] is { } model ? $"/{model["module"]}/{model["slug"]}/{{id}}" : null;
            IEnumerable<string> search = payload["search"]?["url"] is JsonArray several ? several.Select(n => n!.GetValue<string>()) : payload["search"]?["url"] is { } one ? [one.GetValue<string>()] : [];
            var actions = (payload["palette"] as JsonArray ?? []).Concat(payload["settings"]?["paletteActions"] as JsonArray ?? []).Select(a => a!["url"]!.GetValue<string>());
            foreach (var url in search.Concat(actions).Where(u => !u.StartsWith('{') && u != own))   // "{link}": the whole address is stored in the row; /m/x/{id} is the derived page of the model
            {
                var m = Address.Match(url);
                Assert.True(m.Success, $"{Path.GetFileName(file)}: {url} is no address of a page");
                yield return [Path.GetFileName(file), m.Groups["path"].Value, m.Groups["id"].Success, m.Groups["query"].Value];
            }
        }
    }

    [Theory]
    [MemberData(nameof(ShippedUrls))]
    public void EverySearchResultUrl_NamesAnActionThatBindsIt(string provider, string path, bool hasPathValue, string query)
    {
        if (path.StartsWith("/p/", StringComparison.Ordinal)) { Assert.True(PageKeys.Value.Contains(path[3..]), $"{provider}: '{path}' names no page definition"); return; }
        if (path.StartsWith("/f/", StringComparison.Ordinal)) { Assert.True(FormKeys.Value.Contains(path[3..]), $"{provider}: '{path}' names no form definition"); return; }

        // SCRUM-8b: an old address can be served by a route definition (a redirect to a page or form definition) instead of a controller action
        var sample = path.Trim('/') + (hasPathValue ? "/1" : "");
        if (PEMS.Tests.Definitions.ShippedRouteTable.Resolve(sample) is not null) return;   // SCRUM-1231: a route row or the naming rule

        var segments = path.Trim('/').Split('/');
        var controllers = typeof(PEMS.Web.Controllers.HomeController).Assembly.GetTypes()
            .Where(t => typeof(ControllerBase).IsAssignableFrom(t) && !t.IsAbstract).ToList();

        // /Controller/Action or /Area/Controller/Action
        var (area, controller, action) = segments.Length == 3 ? (segments[0], segments[1], segments[2]) : ((string?)null, segments[0], segments[1]);
        var type = controllers.FirstOrDefault(t => t.Name == controller + "Controller"
            && (area == null || string.Equals(t.GetCustomAttribute<AreaAttribute>()?.RouteValue, area, StringComparison.OrdinalIgnoreCase)));
        Assert.True(type != null, $"{provider}: no controller for {path}");

        var methods = type!.GetMethods(BindingFlags.Public | BindingFlags.Instance).Where(m => m.Name == action).ToList();
        Assert.True(methods.Count > 0, $"{provider}: {type.Name} has no action {action}");

        if (hasPathValue)
            Assert.True(methods.Any(m => m.GetParameters().Any(p => p.Name == "id")),
                $"{provider}: {path}/{{...}} puts a value in the path, but {type.Name}.{action} has no 'id' parameter to bind it");

        foreach (Match q in Regex.Matches(query, @"[?&](?<name>[A-Za-z]+)="))
            Assert.True(methods.Any(m => m.GetParameters().Any(p => string.Equals(p.Name, q.Groups["name"].Value, StringComparison.OrdinalIgnoreCase))),
                $"{provider}: {type.Name}.{action} has no parameter '{q.Groups["name"].Value}'");
    }

    private static readonly Lazy<HashSet<string>> FormKeys = new(() => ShippedDefinitions.All("form", ShippedDefinitions.Folder).Select(f => f.Key).ToHashSet(StringComparer.Ordinal));

    private static readonly Lazy<HashSet<string>> PageKeys = new(() => ShippedDefinitions.All("page", ShippedDefinitions.Folder)
        .SelectMany(f => f.Envelope["payload"]?["details"] is JsonObject ? new[] { f.Key, f.Key + "-details" } : new[] { f.Key }).ToHashSet(StringComparer.Ordinal));

    [Fact]
    public void TheScan_FindsTheSearchesAndTheActions()
        => Assert.True(ShippedUrls().Count() >= 24, "the scan found too few addresses");
}
