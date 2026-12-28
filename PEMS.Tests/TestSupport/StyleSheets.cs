using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace PEMS.Tests.TestSupport;

/// <summary>The style sheets as the layouts load them, for the tests that hold a rule of a sheet whichever of its parts keeps it (SCRUM-1473).</summary>
public static class StyleSheets
{
    private static string Here([CallerFilePath] string path = "") => path;
    private static readonly string Root = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Here())!, "..", ".."));
    private static readonly Regex Link = new(@"href=""~/(?<place>css|_content/PEMS\.UI)/(?<name>[\w.-]+)\.css""");
    private static readonly Regex OwnColours = new(@"/\* Colours of this sheet[^*]*\*/\s*:root \{(?<body>[^}]*)\}");
    private static readonly Regex Colour = new(@"(?<name>--[\w-]+):\s*(?<value>[^;]+);");

    /// <summary>The layout of every page of the program.</summary>
    public static string Layout => LayoutText("_Layout.cshtml");

    private static string LayoutText(string layout) => File.ReadAllText(Path.Combine(Root, "PEMS.Web", "Views", "Shared", layout));

    /// <summary>A sheet and its parts as one text in the order a layout loads them: <c>admin.css</c> gives admin.css and admin-cards.css.</summary>
    public static string Text(string sheet)
    {
        var name = Path.GetFileNameWithoutExtension(sheet);
        foreach (var layout in new[] { "_Layout.cshtml", "_AuthLayout.cshtml" })
        {
            var parts = Link.Matches(LayoutText(layout))
                .Where(m => m.Groups["name"].Value == name || m.Groups["name"].Value.StartsWith(name + "-", StringComparison.Ordinal)).ToList();
            if (parts.Count > 0) return string.Join('\n', parts.Select(m => File.ReadAllText(FileOf(m))));
        }
        throw new FileNotFoundException("No layout loads the style sheet " + sheet);
    }

    /// <summary>
    /// The same text with the colours named by their use written as values (six digits), for the tests that compute with colours: those of
    /// palette-tokens.css and those at the head of a sheet. The tokens that change with the theme stay names.
    /// </summary>
    public static string WithColours(string sheet)
    {
        var css = Text(sheet);
        var named = string.Concat(OwnColours.Matches(css).Select(m => m.Groups["body"].Value));
        var colours = Colour.Matches(File.ReadAllText(Path.Combine(Root, "PEMS.UI", "wwwroot", "palette-tokens.css")) + named)
            .ToDictionary(m => m.Groups["name"].Value, m => Regex.Replace(m.Groups["value"].Value, "^#(.)(.)(.)$", "#$1$1$2$2$3$3"));
        return Regex.Replace(OwnColours.Replace(css, ""), @"var\((?<name>--[\w-]+)\)", m => colours.GetValueOrDefault(m.Groups["name"].Value, m.Value));
    }

    private static string FileOf(Match link)
        => link.Groups["place"].Value == "css"
            ? Path.Combine(Root, "PEMS.Web", "wwwroot", "css", link.Groups["name"].Value + ".css")
            : Path.Combine(Root, "PEMS.UI", "wwwroot", link.Groups["name"].Value + ".css");
}
