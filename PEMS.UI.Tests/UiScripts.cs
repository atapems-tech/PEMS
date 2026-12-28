using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace PEMS.UI.Tests;

/// <summary>The browser scripts and the style sheets of PEMS.UI as text, for the tests that hold a rule of a component whichever of its files keeps it.</summary>
internal static class UiScripts
{
    private static string Here([CallerFilePath] string path = "") => path;
    public static readonly string Root = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Here())!, ".."));
    private static readonly string Folder = Path.Combine(Root, "PEMS.UI", "wwwroot");

    /// <summary>The files of a component: <c>pems-grid</c> gives pems-grid.js and every pems-grid-*.js.</summary>
    public static IReadOnlyList<string> Files(string component)
        => Directory.EnumerateFiles(Folder, component + "*.js").Where(f => Path.GetFileName(f) == component + ".js" || Path.GetFileName(f).StartsWith(component + "-", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal).ToList();

    /// <summary>The scripts of a component as one text.</summary>
    public static string Read(string component) => string.Join('\n', Files(component).Select(File.ReadAllText));

    /// <summary>The document of every page; with "_Shell" the header, the menu and what they need.</summary>
    public static string Layout(string name = "_Layout") => File.ReadAllText(Path.Combine(Root, "PEMS.Web", "Views", "Shared", name + ".cshtml")).Replace("\r\n", "\n");

    /// <summary>Sheets as one text without comments; without a name every sheet of the library.</summary>
    public static string Sheets(string name = "*") => string.Join('\n', Directory.GetFiles(Folder, name + ".css").Order(StringComparer.Ordinal)
        .Select(f => Regex.Replace(File.ReadAllText(f).Replace("\r\n", "\n"), @"/\*.*?\*/", "", RegexOptions.Singleline)));
}
