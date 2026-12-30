using PEMS.UI.Components;
using PEMS.UI.Manifest;

namespace PEMS.UI.Tests;

/// <summary>Batch 5: <c>page-filters</c> draws a GET form from a definition: both languages, the value selected, the reset link only for a path of this site.</summary>
public sealed class PageFiltersTests
{
    private static string Render(PageFiltersOptions options, string culture = "en")
        => UiTestRenderer.Instance.RenderAsync("page-filters", new Dictionary<string, object?> { ["Options"] = options }, new System.Globalization.CultureInfo(culture)).GetAwaiter().GetResult();

    private static PageFiltersOptions Sample()
        => System.Text.Json.JsonSerializer.Deserialize<PageFiltersOptions>(ComponentSamples.Get("page-filters")!.ToJsonString(), PEMS.UI.Abstractions.PemsJson.Options)!;

    [Fact]
    public void The_sample_renders_the_form_with_the_value_selected_in_both_languages()
    {
        var en = Render(Sample());
        var fa = System.Net.WebUtility.HtmlDecode(Render(Sample(), "fa"));
        Assert.Contains("<form method=\"get\"", en);
        Assert.Contains("<option value=\"2\" selected", en);
        Assert.Contains("type=\"date\"", en);
        Assert.Contains("href=\"/p/report\"", en);
        Assert.Contains("پروژه", fa);
        Assert.Contains("واحد ۲", fa);
    }

    [Fact]
    public void A_date_has_the_Jalali_picker_on_a_Persian_page_and_the_control_of_the_browser_on_an_English_one()   // SCRUM-1469
    {
        var date = new PageFilterField { Name = "from", Label = "From", Kind = "date", Value = "2025-03-20" };
        string Of(string culture) => System.Net.WebUtility.HtmlDecode(Render(Sample() with { Id = "report", Fields = [date] }, culture));
        var (fa, en) = (Of("fa"), Of("en"));
        var shown = System.Text.RegularExpressions.Regex.Match(fa, "<input[^>]*data-jdp[^>]*>").Value;
        Assert.All(new[] { "id=\"report-from\"", "value=\"1403/12/30\"", "data-jdp-only-date" }, part => Assert.Contains(part, shown));
        Assert.DoesNotContain("name=", shown);
        Assert.Matches("id=\"report-from-iso\" name=\"from\" type=\"hidden\" value=\"2025-03-20\"", fa);
        Assert.Matches("<input[^>]*name=\"from\" type=\"date\"[^>]*value=\"2025-03-20\"", en);
        Assert.DoesNotContain("data-jdp", en);
    }

    [Fact]
    public void A_reset_link_off_this_site_is_dropped()
    {
        var html = Render(Sample() with { ResetUrl = "https://evil.example/x" });
        Assert.DoesNotContain("evil.example", html);
        Assert.DoesNotContain("btn-outline-secondary", html);
    }

    [Fact]
    public void A_searched_select_asks_its_address_when_that_is_a_path_of_this_site()
    {
        var sample = Sample();
        string Of(string url) => Render(sample with { Fields = [sample.Fields.First(f => f.Kind == "select") with { SearchUrl = url }] });   // SCRUM-1384
        Assert.Contains("data-pems-select-url=\"/p/report/options/projectId\"", Of("/p/report/options/projectId"));
        Assert.DoesNotContain("evil.example", Of("//evil.example/x"));
        Assert.DoesNotContain("data-pems-select-url", Render(sample));
    }

    [Fact]
    public void A_select_may_name_its_own_all_choice_and_the_others_keep_the_bar_text()
    {
        // R4/R2 of the Typed Baseline: the baseline filters said "All projects", "All statuses"
        var sample = Sample();
        var own = sample.Fields.First(f => f.Kind == "select") with { AllText = PEMS.UI.Abstractions.TranslatableText.Of(("en", "All projects"), ("fa", "همه پروژه‌ها")) };
        var html = Render(sample with { Fields = [own, .. sample.Fields.Where(f => f.Kind != "select")] });
        Assert.Matches("<option value(=\"\")?>All projects</option>", html);
        Assert.Matches("<option value(=\"\")?>All</option>", Render(sample));
        var json = System.Text.Json.JsonSerializer.Deserialize<PageFilterField>("{\"name\":\"p\",\"label\":{\"en\":\"P\"},\"allText\":{\"en\":\"All P\"}}", PEMS.UI.Abstractions.PemsJson.Options)!;
        Assert.Equal("All P", json.AllText!.Texts["en"]);
    }
}
