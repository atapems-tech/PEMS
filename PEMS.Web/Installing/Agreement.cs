using System.Globalization;
using System.Text.RegularExpressions;
using PEMS.Domain.Common;
using PEMS.UI;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Installing;

/// <summary>The licence agreement: its two texts are shipped with the program (wwwroot/agreement), the installer shows them, and the settings of an
/// installation keep which version was accepted and when. It is a note for the people of the installation: nothing is checked by it and nothing is sent.</summary>
public static partial class Agreement
{
    public const string VersionSetting = "Agreement:Version", AcceptedSetting = "Agreement:AcceptedUtc";

    public static Dictionary<string, string> Accepted(string program, DateTime now) => new()
    {
        [VersionSetting] = VersionLine().Match(File.ReadAllText(Path.Combine(program, "wwwroot", "agreement", "agreement.en.txt"))).Groups[1].Value,
        [AcceptedSetting] = now.ToString("O", CultureInfo.InvariantCulture),
    };

    /// <summary>One line for the page of the licence; null where no installer asked.</summary>
    public static string? Line(IConfiguration settings)
        => settings[AcceptedSetting] is { Length: > 0 } at && DateTime.TryParse(at, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var when)
            ? DefaultTexts.Format("licence.agreement", settings[VersionSetting], PemsDates.Date(Clock.Local(when))).Resolve(CultureInfo.CurrentUICulture) : null;

    [GeneratedRegex(@"^Version ([\d.]+),", RegexOptions.Multiline)]
    private static partial Regex VersionLine();
}
