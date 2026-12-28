using System.Runtime.CompilerServices;

namespace PEMS.UI.Tests;

/// <summary>A style sheet of the library with its parts, for the tests that hold a rule of a sheet whichever of its parts keeps it (SCRUM-1473).</summary>
internal static class StyleSheets
{
    private static string Here([CallerFilePath] string path = "") => path;

    /// <summary>The sheet and its parts as one text: <c>pems-ui.css</c> gives pems-ui.css, then every pems-ui-*.css.</summary>
    public static string Text(string sheet)
    {
        var folder = Path.Combine(Path.GetDirectoryName(Here())!, "..", "PEMS.UI", "wwwroot");
        var name = Path.GetFileNameWithoutExtension(sheet);
        var parts = Directory.GetFiles(folder, name + "-*.css").Order(StringComparer.Ordinal);
        return string.Join('\n', parts.Prepend(Path.Combine(folder, sheet)).Select(File.ReadAllText));
    }
}
