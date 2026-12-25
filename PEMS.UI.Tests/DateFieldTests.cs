using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace PEMS.UI.Tests;

/// <summary>SCRUM-225 / #206: the date field posts the Gregorian ISO date whatever calendar the person sees; Jalali pages get the picker pair, the others the native input.</summary>
public sealed class DateFieldTests
{
    private static string Here([CallerFilePath] string p = "") => p;
    private static string Root() => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Here())!, ".."));
    private static string Read(params string[] parts) => File.ReadAllText(Path.Combine(new[] { Root() }.Concat(parts).ToArray()));

    [Theory]
    [InlineData("2025-03-20", "1403/12/30")]
    [InlineData("2025-03-21", "1404/01/01")]
    [InlineData("2024-03-19", "1402/12/29")]
    [InlineData("2024-03-20", "1403/01/01")]
    [InlineData("2029-03-20", "1408/01/01")]
    public void Dates_around_nowruz_and_the_leap_year_convert_the_way_the_browser_does(string iso, string jalali)
        => Assert.Equal(jalali + " 00:00", DateTimeText.Jalali(iso));

    [Fact]
    public void The_layouts_load_the_library_the_script_and_the_style_once_and_carry_the_invalid_text()
    {
        foreach (var layout in new[] { "_Layout.cshtml", "_LayoutEmbed.cshtml" })
        {
            var html = Read("PEMS.Web", "Views", "Shared", layout);
            foreach (var file in new[] { "lib/jalalidatepicker/jalalidatepicker.min.js", "lib/jalalidatepicker/jalalidatepicker.min.css", "_content/PEMS.UI/pems-date.js", "_content/PEMS.UI/pems-date.css" })
                Assert.Equal(1, Regex.Matches(html, Regex.Escape(file)).Count);
            Assert.True(html.IndexOf("jalalidatepicker.min.js", StringComparison.Ordinal) < html.IndexOf("pems-date.js", StringComparison.Ordinal), "the library loads before the script");
            Assert.Contains("data-pems-date-invalid=\"@Localizer[\"Date_Invalid\"]\"", html);
        }
        Assert.Contains("name=\"Date_Invalid\"", Read("PEMS.Web", "Resources", "SharedResource.resx"));
        Assert.Contains("name=\"Date_Invalid\"", Read("PEMS.Web", "Resources", "SharedResource.fa.resx"));
    }

    [Fact]
    public void The_script_is_safe_to_ship_it_falls_back_to_the_native_input_and_has_no_inline_handlers()
    {
        var js = Read("PEMS.UI", "wwwroot", "pems-date.js");
        Assert.Contains("function fallback()", js);
        Assert.Contains("setAttribute('type', isTime(visible) ? 'datetime-local' : 'date')", js);   // SCRUM-543: the date-time pair falls back to datetime-local
        Assert.Contains("Intl.DateTimeFormat('en-u-ca-persian-nu-latn'", js);   // the browser's own calendar, no calendar code of our own
        Assert.DoesNotContain("onclick=", js);
        Assert.DoesNotContain("innerHTML", js);
        Assert.DoesNotContain("https://", js.Replace("https://github.com", ""));  // offline
        Assert.DoesNotContain("#", Regex.Replace(Read("PEMS.UI", "wwwroot", "pems-date.css"), @"/\*.*?\*/", "", RegexOptions.Singleline));   // tokens only, no literal colours
        Assert.True(File.Exists(Path.Combine(Root(), "PEMS.Web", "wwwroot", "lib", "jalalidatepicker", "LICENSE")), "the vendored library keeps its licence file");
    }

    // ---- SCRUM-543: date and time (time="true")

    [Theory]
    [InlineData("2025-03-20T14:30", "2025-03-20T14:30", "1403/12/30 14:30")]
    [InlineData("2025-03-21 08:05:59", "2025-03-21T08:05", "1404/01/01 08:05")]
    [InlineData("2025-03-21", "2025-03-21T00:00", "1404/01/01 00:00")]
    [InlineData("2025-03-21T08:05:00.1234567", "2025-03-21T08:05", "1404/01/01 08:05")]
    [InlineData("not a date", "", "")]
    public void Date_times_convert_to_iso_and_jalali_text(string input, string iso, string jalali)
    {
        Assert.Equal(iso, DateTimeText.Iso(input));
        Assert.Equal(jalali, DateTimeText.Jalali(input));
    }

    [Fact]
    public void The_script_turns_the_time_panel_on_only_for_date_time_fields_and_offers_value_helpers()
    {
        var js = Read("PEMS.UI", "wwwroot", "pems-date.js");
        Assert.Contains("v.setAttribute('data-jdp-only-date', '')", js);   // date-only fields keep their date-only picker
        Assert.Contains("time: anyTime", js);
        Assert.Contains("function syncDateTime(", js);
        Assert.Contains("value: value, setValue: setValue", js);
    }
}
