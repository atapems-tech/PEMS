using System.Net;
using System.Text.Json;

namespace PEMS.Tests.Api;

/// <summary>What the API of a model answers, for a model with a form, one with a workflow and one that is only read, through the real pipeline.</summary>
public sealed class ModelApiTests : IAsyncLifetime
{
    private const string Items = "/api/v1/shop/item", Orders = "/api/v1/shop/order", Stock = "/api/v1/shop/stock";

    private ApiConformanceHost _host = null!;

    public async Task InitializeAsync() => _host = await ApiConformanceHost.StartAsync();
    public async Task DisposeAsync() => await _host.DisposeAsync();

    private static async Task<JsonElement> BodyAsync(HttpResponseMessage answer) => JsonDocument.Parse(await answer.Content.ReadAsStringAsync()).RootElement;

    private async Task<(JsonElement Row, string ETag)> ReadAsync(string url)
    {
        var answer = await _host.SendAsync("GET", url);
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        return (await BodyAsync(answer), answer.Headers.ETag!.ToString());
    }

    private async Task<JsonElement> RefusedAsync(HttpStatusCode status, string code, string method, string url, string? body = null, string? ifMatch = null)
    {
        var answer = await _host.SendAsync(method, url, body: body, ifMatch: ifMatch);
        var problem = await BodyAsync(answer);
        Assert.Equal((status, "urn:pems:problem:" + code), (answer.StatusCode, problem.GetProperty("type").GetString()));
        return problem;
    }

    private static string[] Allowed(JsonElement row) => row.GetProperty("allowedActions").EnumerateArray().Select(a => a.GetString()!).ToArray();

    [Fact]
    public async Task A_row_is_created_read_changed_and_deleted()
    {
        var created = await _host.SendAsync("POST", Items, body: """{"name":"Pen","note":"blue","price":2.5}""");
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var url = created.Headers.Location!.OriginalString;
        Assert.StartsWith(Items + "/", url);
        var (row, first) = await ReadAsync(url);
        Assert.StartsWith(created.Headers.ETag!.ToString().TrimEnd('"') + ".", first);   // the version, then the hash of what the read shows
        Assert.Equal(("Pen", "blue"), (row.GetProperty("name").GetString(), row.GetProperty("note").GetString()));
        Assert.Equal(["edit", "delete"], Allowed(row));

        var patched = await _host.SendAsync("PATCH", url, body: """{"name":"Pencil"}""", ifMatch: first);
        Assert.Equal(HttpStatusCode.OK, patched.StatusCode);
        Assert.Equal("blue", (await BodyAsync(patched)).GetProperty("note").GetString());   // what a patch does not name stays
        await RefusedAsync(HttpStatusCode.PreconditionFailed, "precondition-failed", "PUT", url, """{"name":"Other"}""", first);   // the version of before the patch

        var replaced = await _host.SendAsync("PUT", url, body: """{"name":"Pencil"}""", ifMatch: patched.Headers.ETag!.ToString());
        Assert.Equal(JsonValueKind.Null, (await BodyAsync(replaced)).GetProperty("note").ValueKind);   // a put empties it

        Assert.Equal(HttpStatusCode.NoContent, (await _host.SendAsync("DELETE", url, ifMatch: replaced.Headers.ETag!.ToString())).StatusCode);
        await RefusedAsync(HttpStatusCode.NotFound, "not-found", "GET", url);
    }

    [Fact]
    public async Task Two_changes_of_one_row_at_the_same_time_keep_only_the_first()
    {
        var url = $"{Items}/{_host.Shop.Add("shop.item", ("name", "Pen"))}";
        var (_, etag) = await ReadAsync(url);
        var answers = await Task.WhenAll(_host.SendAsync("PATCH", url, body: """{"name":"A"}""", ifMatch: etag), _host.SendAsync("PATCH", url, body: """{"name":"B"}""", ifMatch: etag));
        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.PreconditionFailed], answers.Select(a => a.StatusCode).Order());
    }

    [Fact]
    public async Task A_body_is_judged_by_name_with_a_pointer()
    {
        var unknown = await RefusedAsync(HttpStatusCode.UnprocessableEntity, "validation", "POST", Items, """{"name":"Pen","colour":"red"}""");
        Assert.Equal("/colour", unknown.GetProperty("errors")[0].GetProperty("pointer").GetString());
        var missing = await RefusedAsync(HttpStatusCode.UnprocessableEntity, "validation", "POST", Items, """{"note":"x"}""");
        Assert.Equal("/name", missing.GetProperty("errors")[0].GetProperty("pointer").GetString());   // what the save itself refuses
    }

    [Fact]
    public async Task A_step_is_taken_from_the_status_it_leaves()
    {
        var url = $"{Orders}/{_host.Shop.Add("shop.order", ("name", "First"), ("status", "draft"))}";
        var (row, etag) = await ReadAsync(url);
        Assert.Contains("send", Allowed(row));
        await RefusedAsync(HttpStatusCode.NotFound, "not-found", "POST", url + "/actions/fly", "{}", etag);
        await RefusedAsync(HttpStatusCode.Conflict, "other-status", "POST", url + "/actions/close", "{}", etag);
        var sent = await _host.SendAsync("POST", url + "/actions/send", body: "{}", ifMatch: etag);
        Assert.Equal((HttpStatusCode.OK, "sent"), (sent.StatusCode, (await BodyAsync(sent)).GetProperty("status").GetString()));
        _host.Shop.StepOfOthers = "close";
        Assert.DoesNotContain("close", Allowed((await ReadAsync(url)).Row));
        await RefusedAsync(HttpStatusCode.Forbidden, "forbidden", "POST", url + "/actions/close", "{}", "*");
    }

    [Fact]
    public async Task A_delete_that_asks_to_confirm_the_sign_in_says_so_and_takes_the_answer()
    {
        var url = $"{Orders}/{_host.Shop.Add("shop.order", ("name", "First"), ("status", "draft"))}";
        var asked = await RefusedAsync(HttpStatusCode.Forbidden, "confirm-sign-in", "DELETE", url, ifMatch: "*");
        Assert.Equal("made-up", asked.GetProperty("options").GetProperty("challenge").GetString());
        Assert.Equal(HttpStatusCode.NoContent, (await _host.SendAsync("DELETE", url, body: """{"webAuthnAssertionJson":"{}"}""", ifMatch: "*")).StatusCode);
    }

    [Fact]
    public async Task A_model_that_is_only_read_has_a_list_a_row_and_an_export_and_nothing_else()
    {
        var id = _host.Shop.Add("shop.stock", ("name", "Shelf"));
        Assert.Empty(Allowed((await ReadAsync($"{Stock}/{id}")).Row));
        var file = await _host.SendAsync("GET", Stock + "/export");
        Assert.Equal((HttpStatusCode.OK, "rows.xlsx"), (file.StatusCode, file.Content.Headers.ContentDisposition?.FileName));
        await RefusedAsync(HttpStatusCode.NotFound, "not-found", "POST", Stock, """{"name":"x"}""");
        await RefusedAsync(HttpStatusCode.NotFound, "not-found", "PUT", $"{Stock}/{id}", """{"name":"x"}""", "*");
        await RefusedAsync(HttpStatusCode.NotFound, "not-found", "DELETE", $"{Stock}/{id}", ifMatch: "*");
        await RefusedAsync(HttpStatusCode.NotFound, "not-found", "GET", "/api/v1/shop/nothing");
    }

    [Fact]
    public async Task A_list_pages_and_keeps_the_fields_it_is_asked()
    {
        foreach (var name in new[] { "A", "B", "C" }) _host.Shop.Add("shop.item", ("name", name), ("note", "n"));
        var list = await BodyAsync(await _host.SendAsync("GET", Items + "?fields=name&page=2&pageSize=2"));
        Assert.Equal((2, 2, 3), (list.GetProperty("page").GetInt32(), list.GetProperty("pageSize").GetInt32(), list.GetProperty("total").GetInt32()));
        Assert.Equal(["""{"name":"C"}"""], list.GetProperty("items").EnumerateArray().Select(r => r.GetRawText()));
    }

    [Fact]
    public async Task The_document_has_the_models_and_operations_the_user_may_ask()
    {
        async Task<Dictionary<string, string[]>> PathsAsync()
        {
            using var doc = await _host.OpenApiAsync();
            return doc.RootElement.GetProperty("paths").EnumerateObject().Where(p => p.Name.StartsWith("/api/v1/shop/", StringComparison.Ordinal) || p.Name.Contains("{model}", StringComparison.Ordinal))
                .ToDictionary(p => p.Name, p => p.Value.EnumerateObject().Select(o => o.Name).Order(StringComparer.Ordinal).ToArray());
        }
        var paths = await PathsAsync();
        Assert.Equal([Items, Items + "/export", Items + "/{id}", Orders, Orders + "/export", Orders + "/{id}", Orders + "/{id}/actions/close", Orders + "/{id}/actions/send",
            Stock, Stock + "/export", Stock + "/{id}"], paths.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(["delete", "get", "patch", "put"], paths[Items + "/{id}"]);
        Assert.Equal(["get"], paths[Stock + "/{id}"]);

        using (var doc = await _host.OpenApiAsync())
        {
            var fields = doc.RootElement.GetProperty("components").GetProperty("schemas").GetProperty("shop.item").GetProperty("properties");
            Assert.Equal(50, fields.GetProperty("name").GetProperty("maxLength").GetInt32());
            Assert.Contains("number", fields.GetProperty("price").GetProperty("type").GetRawText());
            Assert.True(fields.GetProperty("id").GetProperty("readOnly").GetBoolean());
        }

        _host.Permissions.Denied.Add(("shop.item", "write"));
        _host.Permissions.Denied.Add(("shop.order", "read"));
        paths = await PathsAsync();
        Assert.Equal(["get"], paths[Items]);
        Assert.DoesNotContain(paths.Keys, p => p.StartsWith(Orders, StringComparison.Ordinal));
    }
}
