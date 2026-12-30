using System.Globalization;
using System.Text.RegularExpressions;
using PEMS.UI.Abstractions;
using PEMS.UI.Components;

namespace PEMS.UI.Tests;

/// <summary>SCRUM-1419: the parts of a page something is worked on: the state bar, the side panel, the card list and the step diagram.</summary>
public sealed class WorkbenchComponentTests
{
    private static TranslatableText T(string en, string fa) => TranslatableText.Of(("en", en), ("fa", fa));

    private static string Render(string key, object options, string culture = "en")
        => System.Net.WebUtility.HtmlDecode(UiTestRenderer.Instance.RenderAsync(key, new Dictionary<string, object?> { ["Options"] = options }, new CultureInfo(culture)).GetAwaiter().GetResult());

    private static StateLink Tab(string key, string en) => new() { Key = key, Label = T(en, en), Url = "/p/x?part=" + key };

    private static StateBarOptions Bar(string? open) => new()
    {
        Id = "bar", Title = T("Purchase order", "سفارش خرید"), OpenTab = open, Tabs = [Tab("fields", "Fields"), Tab("list", "List")],
        Marks = [new() { Label = T("1 problem", "۱ اشکال"), Tone = Tone.Danger, Url = "/p/x?part=advanced" }],
        Links = [new() { Label = T("Publish", "انتشار"), Url = "/f/publish", Primary = true }],
        Notice = new() { Text = T("Published.", "منتشر شد."), Url = "/p/orders", UrlLabel = T("Open the page", "باز کردن صفحه") },
    };

    [Theory]
    [InlineData("list", "list")]
    [InlineData("", "fields")]          // nothing asked: the first one
    [InlineData("gone", "fields")]
    public void One_tab_is_open(string asked, string open)
    {
        var html = Render("state-bar", Bar(asked));
        Assert.Single(Regex.Matches(html, "aria-current=\"page\""));
        Assert.Matches($"class=\"nav-link active\"[^>]*href=\"/p/x\\?part={open}\"", html);
    }

    [Fact]
    public void The_bar_says_how_the_thing_stands_and_where_a_mark_and_the_notice_lead()
    {
        var html = Render("state-bar", Bar(null), "fa");
        Assert.Contains("سفارش خرید", html);
        Assert.Matches("<a href=\"/p/x\\?part=advanced\">.*۱ اشکال", html.ReplaceLineEndings(" "));
        Assert.Contains("href=\"/p/orders\"", html);
        Assert.Contains("href=\"/f/publish\"", html);
        Assert.Contains("btn-pems-solid", html);
        Assert.DoesNotContain("btn-pems-solid", Render("state-bar", Bar(null) with { Settled = true }));   // nothing waits: no button asks for attention
    }

    [Fact]
    public void The_side_panel_names_its_forms_and_the_parts_it_reads_again()
    {
        var html = Render("side-panel", new SidePanelOptions { Id = "panel", Title = T("Properties", "ویژگی‌ها"), Empty = T("Click a field.", "روی فیلد کلیک کنید."), Forms = ["field", "remove"], Refresh = ["bar", "fields"] });
        Assert.Contains("data-pems-side-panel=\"field remove\"", html);
        Assert.Contains("data-refresh=\"bar fields\"", html);
        Assert.Contains("Click a field.", html);
        Assert.Contains("role=\"status\"", html);
    }

    private static CardListOptions Cards(params CardItem[] items) => new() { Id = "cards", Label = T("Fields", "فیلدها"), Empty = T("Add the first one.", "نخستین را بیفزایید."), MoveUrl = "/a/move", Items = items };

    [Fact]
    public void Cards_are_opened_by_a_link_and_moved_by_hand_or_with_named_arrows()
    {
        var html = Render("card-list", Cards(new() { Key = "r|/fields|0", Title = T("Code", "کد"), Url = "/f/field?slug=code", Problem = T("No size", "بدون اندازه") }, new() { Key = "r|/fields|1", Title = T("Name", "نام"), Url = "/f/field?slug=name", Muted = true }));
        Assert.Contains("data-pems-card-list=\"/a/move\"", html);
        Assert.Contains("href=\"/f/field?slug=code\"", html);
        Assert.Contains("aria-label=\"Move later: Code\"", html);
        Assert.Contains("No size", html);
        Assert.Contains("pems-cards__item--muted", html);
        Assert.Equal(2, Regex.Matches(html, "<button[^>]*data-card-to=\"[^\"]*\"[^>]* disabled").Count);   // the first has no earlier place, the last no later one
    }

    [Fact]
    public void Cards_that_are_only_read_keep_their_order_and_an_empty_list_says_what_to_do()
    {
        var read = Render("card-list", Cards(new() { Key = "a", Title = T("A", "الف") }, new() { Key = "b", Title = T("B", "ب") }));
        Assert.DoesNotContain("data-card-to", read);
        Assert.DoesNotContain("data-pems-card-list=\"/a/move\"", read);
        Assert.Contains("Add the first one.", Render("card-list", Cards()));
        Assert.DoesNotContain("<details", read);
        var closed = Render("card-list", Cards(new CardItem() { Key = "a", Title = T("A", "الف") }) with { Collapsible = true });
        Assert.Contains("<summary class=\"pems-cards__heading\">Fields</summary>", closed);
        Assert.DoesNotContain("<details open", closed);
    }

    private static StepDiagramOptions Flow() => new()
    {
        Id = "flow", Title = T("Statuses", "وضعیت‌ها"), Empty = T("Begin with the first.", "با نخستین آغاز کنید."), JoinUrl = "/f/step?from={from}&to={to}",
        Boxes =
        [
            new() { Key = "draft", Label = "Draft", First = true, Tone = "primary", Url = "/f/status?slug=draft", AddUrl = "/f/next?after=draft" },
            new() { Key = "review", Label = "In review", Url = "/f/status?slug=review", Tone = "red; x" },
            new() { Key = "done", Label = "Done", Final = true, Tone = "success", Url = "/f/status?slug=done", Problem = "Nothing leads here." },
        ],
        Steps =
        [
            new() { Key = "send", From = ["draft"], To = "review", Label = "Send", Url = "/f/step?slug=send" },
            new() { Key = "approve", From = ["review"], To = "done", Label = "Approve", Note = "Manager", Url = "/f/step?slug=approve" },
            new() { Key = "back", From = ["review"], To = "draft", Label = "Return" },
            new() { Key = "lost", From = ["review"], To = "nowhere", Label = "Lost" },
        ],
    };

    [Fact]
    public void Every_status_and_step_of_the_picture_is_a_link_to_its_form()
    {
        var html = Render("step-diagram", Flow());
        Assert.Matches("<a href=\"/f/status\\?slug=draft\"[^>]*pems-steps__link", html);
        Assert.Matches("<a href=\"/f/step\\?slug=approve\"[^>]*pems-steps__link", html);
        Assert.Contains("href=\"/f/next?after=draft\"", html);
        Assert.Contains("data-step-join=\"/f/step?from={from}&to={to}\"", html);
        Assert.Contains("aria-label=\"Approve: In review → Done. Manager\"", html);
        Assert.Contains("Done. Nothing leads here.", html);
        Assert.DoesNotContain("red; x", html);                       // only theme tones
        Assert.Equal(3, Regex.Matches(html, "data-step-line=").Count);   // a step to a box that is not there is not drawn
    }

    [Fact]
    public void The_same_flow_stands_beside_the_picture_as_a_list()
    {
        var list = Render("step-diagram", Flow()).Split("<details", 2)[1];
        Assert.Contains(">Send</a>", list);
        Assert.Contains("→ In review", list);
        Assert.Contains("Nothing leads here.", list);
    }

    [Fact]
    public void An_empty_picture_offers_the_way_to_begin()
    {
        var html = Render("step-diagram", Flow() with { Boxes = [], Steps = [], Start = new() { Label = T("Add the first status", "افزودن نخستین وضعیت"), Url = "/f/status?initial=true" } });
        Assert.DoesNotContain("<svg", html);
        Assert.Contains("Begin with the first.", html);
        Assert.Contains("href=\"/f/status?initial=true\"", html);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Boxes_follow_each_other_downwards_without_touching_and_the_direction_mirrors_them(bool rtl)
    {
        var placed = StepDiagramLayout.Compute(Flow(), rtl);
        var boxes = placed.Boxes.ToDictionary(b => b.Key);
        Assert.True(boxes["draft"].Y < boxes["review"].Y && boxes["review"].Y < boxes["done"].Y);
        var parts = placed.Boxes.Concat(placed.Steps.Select(s => s.Label)).ToList();
        foreach (var (a, b) in parts.SelectMany((a, i) => parts.Skip(i + 1).Select(b => (a, b))))
            Assert.True(a.Left + a.Width <= b.Left || b.Left + b.Width <= a.Left || a.Top + a.Height <= b.Top || b.Top + b.Height <= a.Top, $"{a.Key} lies on {b.Key}");
        Assert.All(parts, p => Assert.True(p.Left >= 0 && p.Top >= 0 && p.Left + p.Width <= placed.Width && p.Top + p.Height <= placed.Height, p.Key));
        var mirrored = StepDiagramLayout.Compute(Flow(), !rtl).Boxes.ToDictionary(b => b.Key);
        Assert.Equal(placed.Width - boxes["done"].X, mirrored["done"].X, 3);
    }

    [Fact]
    public void A_select_column_of_item_rows_gives_the_script_its_options_in_the_language_of_the_reader()
    {
        var field = new FieldDescriptor
        {
            Name = "rows", Label = T("Conditions", "شرط‌ها"), Kind = FieldKind.TextArea,
            ItemRows = new() { Columns = [new() { Key = "operator", Label = T("Is", "چگونه"), Kind = "select", Options = [new() { Value = "is", Label = T("is", "برابر است با") }] }] },
        };
        var html = System.Net.WebUtility.HtmlDecode(UiTestRenderer.Instance.RenderAsync("field", new Dictionary<string, object?> { ["Descriptor"] = field }, new CultureInfo("fa")).GetAwaiter().GetResult());
        Assert.Contains("\"kind\":\"select\"", html);
        Assert.Contains("\"value\":\"is\"", html);
        Assert.Contains("برابر است با", Regex.Unescape(html));
    }
}
