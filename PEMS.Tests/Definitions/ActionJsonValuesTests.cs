using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;
using PEMS.Web.Controllers;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-620 / 772: a board or calendar posts JSON to /a/{key}; the action sees the same values a form post would give.</summary>
public sealed class ActionJsonValuesTests
{
    private static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement;

    [Fact]
    public void Scalars_become_text_arrays_of_scalars_are_joined_and_objects_are_ignored()
    {
        var values = ActionValues.FromJson(Parse("{\"id\":42,\"to\":\"Done\",\"flag\":true,\"none\":null,\"nested\":{\"a\":1},\"list\":[1,2]}")).Values;
        Assert.Equal("42", values["id"]);
        Assert.Equal("Done", values["to"]);
        Assert.Equal("true", values["flag"]);
        Assert.Null(values["none"]);
        Assert.DoesNotContain("nested", values.Keys);
        Assert.Equal("1,2", values["list"]);   // an array of scalars is one comma separated text (an id list or a list of text, SCRUM-824)
    }

    [Fact]
    public void The_antiforgery_token_and_the_return_url_are_not_values()
        => Assert.Empty(ActionValues.FromJson(Parse("{\"__RequestVerificationToken\":\"x\",\"returnUrl\":\"/a\"}")).Values);

    /// <summary>SCRUM-1514: a request that cannot be read whole is refused; it was read as "no values" and answered that the change was saved.</summary>
    [Theory]
    [InlineData("", null)]
    [InlineData("{\"id\":1}", null)]
    [InlineData("{\"id\":", 400)]
    [InlineData("[1,2]", 400)]
    [InlineData("large", 413)]
    [InlineData("names", 413)]
    [InlineData("list", 413)]
    public async Task A_body_that_cannot_be_read_whole_is_refused(string body, int? status)
    {
        var json = body switch
        {
            "large" => "{\"text\":\"" + new string('x', ActionValues.MaxBody) + "\"}",
            "names" => "{" + string.Join(",", Enumerable.Range(0, ActionValues.MaxNames + 1).Select(i => $"\"k{i}\":{i}")) + "}",
            "list" => "{\"ids\":[" + string.Join(",", Enumerable.Range(0, ActionValues.MaxListed + 1)) + "]}",
            _ => body,
        };
        var request = new DefaultHttpContext().Request;
        request.ContentType = "application/json";
        request.Body = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json));

        var posted = await ActionValues.ReadAsync(request, CancellationToken.None);

        Assert.Equal(status, posted.Refusal?.StatusCode);
    }

    [Fact]
    public void A_field_the_form_carries_but_the_browser_did_not_post_is_posted_empty()   // SCRUM-1270
    {
        var form = new FormCollection(new Dictionary<string, StringValues>
        {
            ["id"] = "7", ["note"] = "x", ["is-open"] = "true", ["__fields"] = new StringValues(["is-open", "is-urgent", "tags,flags"]),
            ["__RequestVerificationToken"] = "t", ["returnUrl"] = "/back",
        });
        var values = ActionValues.FromForm(form);
        Assert.Equal("true", values["is-open"]);       // checked: as posted
        Assert.True(values.ContainsKey("is-urgent"));   // unchecked: carried, empty, so a model change clears it
        Assert.Null(values["is-urgent"]);
        Assert.True(values.ContainsKey("tags") && values.ContainsKey("flags"));
        Assert.DoesNotContain("__fields", values.Keys);
        Assert.DoesNotContain("__RequestVerificationToken", values.Keys);
        Assert.DoesNotContain("returnUrl", values.Keys);
        Assert.Equal("x", values["note"]);
    }
}
