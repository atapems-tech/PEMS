using System.Net;
using System.Text.Json;

namespace PEMS.Tests.Api;

/// <summary>A repeated create, a list by cursor and a read that changed nothing, through the real pipeline, for a made-up model and the definitions.</summary>
public sealed class ApiReplayAndCursorTests : IAsyncLifetime
{
    private const string Items = "/api/v1/shop/item", Definitions = "/api/v1/definitions", Disciplines = "/api/v1/disciplines";
    private const string Pen = """{"name":"Pen"}""";

    private ApiConformanceHost _host = null!;

    public async Task InitializeAsync() => _host = await ApiConformanceHost.StartAsync();
    public async Task DisposeAsync() => await _host.DisposeAsync();

    private static async Task<JsonElement> BodyAsync(HttpResponseMessage answer) => JsonDocument.Parse(await answer.Content.ReadAsStringAsync()).RootElement;

    private async Task<JsonElement> ListAsync(string url)
    {
        var answer = await _host.SendAsync("GET", url);
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        return await BodyAsync(answer);
    }

    private static string Definition(string key)
        => $$$"""{"kind":"screen","key":"{{{key}}}","appKey":"core","title":{"en":"Shop","fa":"فروشگاه"},"payload":{}}""";

    [Theory]
    [InlineData(Items, Pen)]
    [InlineData(Disciplines, """{"code":"pr","name":"Process"}""")]
    public async Task A_repeated_create_answers_as_the_first_and_makes_nothing(string url, string body)
    {
        var first = await _host.SendAsync("POST", url, body: body, key: "k1");
        var second = await _host.SendAsync("POST", url, body: body, key: "k1");
        Assert.Equal((HttpStatusCode.Created, HttpStatusCode.Created), (first.StatusCode, second.StatusCode));
        Assert.Equal((first.Headers.Location, first.Headers.ETag), (second.Headers.Location, second.Headers.ETag));
        Assert.Equal(await first.Content.ReadAsStringAsync(), await second.Content.ReadAsStringAsync());
        Assert.Equal("application/json", second.Content.Headers.ContentType?.MediaType);
        Assert.Equal(1, (await ListAsync(url)).GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task A_key_is_refused_for_another_request_and_while_the_first_one_runs()
    {
        await _host.SendAsync("POST", Items, body: Pen, key: "k1");
        var other = await _host.SendAsync("POST", Items, body: """{"name":"Ink"}""", key: "k1");
        Assert.Equal((HttpStatusCode.UnprocessableEntity, "idempotency-key-reuse"),
            (other.StatusCode, (await BodyAsync(other)).GetProperty("errors")[0].GetProperty("code").GetString()));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await _host.SendAsync("POST", "/api/v1/shop/order", body: Pen, key: "k1")).StatusCode);   // another address
        _host.Requests.StillRunning = true;
        var running = await _host.SendAsync("POST", Items, body: Pen, key: "k1");
        Assert.Equal((HttpStatusCode.Conflict, "urn:pems:problem:idempotency-key-running"), (running.StatusCode, (await BodyAsync(running)).GetProperty("type").GetString()));
    }

    [Fact]
    public async Task A_refused_create_gives_its_key_back()
    {
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await _host.SendAsync("POST", Items, body: """{"note":"x"}""", key: "k1")).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await _host.SendAsync("POST", Items, body: Pen, key: "k1")).StatusCode);
    }

    [Fact]
    public async Task A_create_of_a_definition_is_repeated_too()
    {
        var first = await _host.SendAsync("POST", Definitions, body: Definition("shop.one.list"), key: "k1");
        var second = await _host.SendAsync("POST", Definitions, body: Definition("shop.one.list"), key: "k1");
        Assert.Equal((first.StatusCode, first.Headers.Location), (second.StatusCode, second.Headers.Location));
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
    }

    [Theory]
    [InlineData("", "ABCDE")]
    [InlineData("&sort=-id", "EDCBA")]
    public async Task A_list_by_cursor_gives_every_row_once_also_while_rows_are_added(string sort, string expected)
    {
        foreach (var name in "ABCDE") _host.Shop.Add("shop.item", ("name", name.ToString()));
        var (seen, next) = ("", "&limit=2" + sort);
        for (var page = 0; next is not null && page < 10; page++)
        {
            var list = await ListAsync($"{Items}?fields=name{next}");
            Assert.False(list.TryGetProperty("total", out _));
            seen += string.Concat(list.GetProperty("items").EnumerateArray().Select(r => r.GetProperty("name").GetString()));
            next = list.GetProperty("next").GetString() is { } cursor ? "&limit=2&cursor=" + cursor : null;
            if (sort.Length > 0) _host.Shop.Add("shop.item", ("name", "new"));   // comes before the rows already read
        }
        Assert.Equal(expected, seen);
    }

    [Fact]
    public async Task The_definitions_go_by_cursor_and_a_list_without_one_says_so()
    {
        foreach (var key in new[] { "shop.a.list", "shop.b.list", "shop.c.list" })
            Assert.Equal(HttpStatusCode.Created, (await _host.SendAsync("POST", Definitions, body: Definition(key))).StatusCode);
        var first = await ListAsync(Definitions + "?limit=2&fields=key");
        var rest = await ListAsync($"{Definitions}?limit=2&fields=key&cursor={first.GetProperty("next").GetString()}");
        Assert.Equal(["shop.a.list", "shop.b.list", "shop.c.list"],
            first.GetProperty("items").EnumerateArray().Concat(rest.GetProperty("items").EnumerateArray()).Select(r => r.GetProperty("key").GetString()));
        Assert.Equal(JsonValueKind.Null, rest.GetProperty("next").ValueKind);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await _host.SendAsync("GET", Disciplines + "?limit=2")).StatusCode);
    }

    [Fact]
    public async Task An_export_goes_on_after_a_cursor_and_has_no_limit()
    {
        foreach (var name in "ABC") _host.Shop.Add("shop.item", ("name", name.ToString()));
        var cursor = (await ListAsync(Items + "?limit=1")).GetProperty("next").GetString();
        Assert.Equal(HttpStatusCode.OK, (await _host.SendAsync("GET", $"{Items}/export?cursor={cursor}")).StatusCode);
        Assert.Equal("gt:1", _host.Shop.Exported?.GetValueOrDefault("f.id"));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await _host.SendAsync("GET", Items + "/export?limit=5")).StatusCode);
    }

    [Fact]
    public async Task A_read_that_changed_nothing_is_304_without_a_body_for_a_row_and_a_list()
    {
        var row = $"{Items}/{_host.Shop.Add("shop.item", ("name", "Pen"))}";
        var discipline = $"{Disciplines}/{_host.Disciplines.Seed("ME", "Mechanical").DisciplineId}";
        foreach (var url in new[] { row, Items, discipline, Disciplines, Definitions })
        {
            var etag = (await _host.SendAsync("GET", url)).Headers.ETag!.ToString();
            var same = await _host.SendAsync("GET", url, ifNoneMatch: etag);
            Assert.Equal((HttpStatusCode.NotModified, etag, ""), (same.StatusCode, same.Headers.ETag!.ToString(), await same.Content.ReadAsStringAsync()));
        }

        var (before, list) = ((await _host.SendAsync("GET", row)).Headers.ETag!.ToString(), (await _host.SendAsync("GET", Items)).Headers.ETag!.ToString());
        Assert.Equal(HttpStatusCode.OK, (await _host.SendAsync("PATCH", row, body: """{"name":"Ink"}""", ifMatch: before)).StatusCode);   // a write takes the ETag of a read
        Assert.Equal(HttpStatusCode.OK, (await _host.SendAsync("GET", row, ifNoneMatch: before)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _host.SendAsync("GET", Items, ifNoneMatch: list)).StatusCode);
    }
}
