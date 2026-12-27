using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace PEMS.Tests.TestSupport;

/// <summary>The style sheets as the layouts load them, without comments. A test asks for the rule of a selector, not for the sheet that holds it.</summary>
public static class StyleSheets
{
    private static string Here([CallerFilePath] string path = "") => path;
    private static readonly string Root = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Here())!, "..", ".."));
    private static readonly Regex Link = new(@"href=""~/(?<place>css|_content/PEMS\.UI)/(?<name>[\w.-]+)\.css""");
    private static readonly Regex Colour = new(@"(?<name>--[\w-]+):\s*(?<value>[^;]+);");

    /// <summary>The layout of every page of the program.</summary>
    public static string Layout => LayoutText("_Layout");

    /// <summary>Every sheet of the program's pages, in the order its layout loads them.</summary>
    public static string Main => Loaded("_Layout");

    /// <summary>Every sheet of the sign-in frame.</summary>
    public static string SignIn => Loaded("_AuthLayout");

    /// <summary>Sheets of the component library as one text.</summary>
    public static string Text(params string[] sheets) => string.Join('\n', sheets.Select(s => Read(Path.Combine(Root, "PEMS.UI", "wwwroot", s))));

    /// <summary>The sheets of the data grid.</summary>
    public static string Grid => Text("pems-grid.css", "pems-grid-toolbar.css", "pems-grid-strips.css", "pems-grid-cells.css");

    /// <summary>The declarations a sheet text gives this very selector, alone or in a list, of all its rules, white space made one blank.</summary>
    public static string Rule(string css, string selector)
        => string.Join(' ', Rules(css).Where(r => r.Selector == selector).Select(r => r.Body));

    /// <summary>Every selector of a sheet text with the declarations of its rule.</summary>
    public static IEnumerable<(string Selector, string Body)> Rules(string css)
        => Regex.Matches(css, @"(?<selectors>[^{};]+)\{(?<body>[^{}]*)\}").SelectMany(m => Regex.Split(OneBlank(m.Groups["selectors"].Value), @",\s*(?![^(]*\))")
            .Select(s => (s, OneBlank(m.Groups["body"].Value))));

    /// <summary>The text with the colours of palette-tokens.css written as values (six digits), for the tests that compute with colours.</summary>
    public static string WithColours(string css)
    {
        var colours = Colour.Matches(Text("palette-tokens.css"))
            .ToDictionary(m => m.Groups["name"].Value, m => Regex.Replace(m.Groups["value"].Value, "^#(.)(.)(.)$", "#$1$1$2$2$3$3"));
        return Regex.Replace(css, @"var\((?<name>--[\w-]+)\)", m => colours.GetValueOrDefault(m.Groups["name"].Value, m.Value));
    }

    private static string LayoutText(string layout) => File.ReadAllText(Path.Combine(Root, "PEMS.Web", "Views", "Shared", layout + ".cshtml"));

    private static string Loaded(string layout) => string.Join('\n', Link.Matches(LayoutText(layout)).Select(m => m.Groups["place"].Value == "css"
        ? Read(Path.Combine(Root, "PEMS.Web", "wwwroot", "css", m.Groups["name"].Value + ".css"))
        : Text(m.Groups["name"].Value + ".css")));

    private static string Read(string file) => Regex.Replace(File.ReadAllText(file).Replace("\r\n", "\n"), @"/\*.*?\*/", "", RegexOptions.Singleline);

    private static string OneBlank(string text) => Regex.Replace(text, @"\s+", " ").Trim();
}
