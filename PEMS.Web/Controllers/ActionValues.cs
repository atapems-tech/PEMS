using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Controllers;

/// <summary>The values a request posts to an action or to the API of a model, read in one way: the fields of a form, or the scalars of a JSON object as text.
/// A body that cannot be read whole is refused with its reason, never cut: a change with values left out would answer that it was saved.</summary>
public static class ActionValues
{
    public const int MaxBody = 65536, MaxNames = 100, MaxListed = 500;

    /// <summary>What was read, or the answer that refuses the request.</summary>
    public sealed record Posted(Dictionary<string, string?> Values, JsonResult? Refusal = null);

    public static async Task<Posted> ReadAsync(HttpRequest request, CancellationToken ct)
    {
        if (!request.HasJsonContentType()) return request.HasFormContentType ? new(FromForm(await request.ReadFormAsync(ct))) : None();
        if (request.ContentLength > MaxBody) return TooLarge();
        using var body = new MemoryStream();
        await request.Body.CopyToAsync(body, ct);
        if (body.Length == 0) return None();
        if (body.Length > MaxBody) return TooLarge();
        body.Position = 0;
        try
        {
            using var document = await JsonDocument.ParseAsync(body, cancellationToken: ct);
            return FromJson(document.RootElement);
        }
        catch (JsonException) { return Refused(StatusCodes.Status400BadRequest, "request.notValid"); }
    }

    /// <summary>The scalars of the object as text, and a list of scalars as one comma separated text; an object inside it is no value.</summary>
    public static Posted FromJson(JsonElement body)
    {
        if (body.ValueKind != JsonValueKind.Object) return Refused(StatusCodes.Status400BadRequest, "request.notValid");
        var values = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var p in body.EnumerateObject())
        {
            if (p.Name is "__RequestVerificationToken" or "returnUrl" || p.Value.ValueKind == JsonValueKind.Object) continue;
            if (p.Value.ValueKind == JsonValueKind.Array && p.Value.GetArrayLength() > MaxListed) return TooMany();
            values[p.Name] = p.Value.ValueKind == JsonValueKind.Array
                ? string.Join(",", p.Value.EnumerateArray().Where(e => e.ValueKind is JsonValueKind.String or JsonValueKind.Number).Select(Text)) : Text(p.Value);
        }
        return values.Count > MaxNames ? TooMany() : new(values);
    }

    /// <summary>Every posted field as text. A field the form lists in <c>__fields</c> (<see cref="PEMS.UI.Components.PemsField.CarriedFields"/>) and the
    /// browser did not post (an unchecked box, no box of a list checked) is posted empty, so a change of a model row clears it; a field the form does not
    /// carry is kept (RecordWriteAction.Apply).</summary>
    public static Dictionary<string, string?> FromForm(IFormCollection form)
    {
        const string carried = PEMS.UI.Components.PemsField.CarriedFields;
        var values = form.Where(p => p.Key is not ("__RequestVerificationToken" or "returnUrl" or carried))
            .ToDictionary(p => p.Key, p => (string?)p.Value.ToString(), StringComparer.Ordinal);
        if (form.TryGetValue(carried, out var names))
            foreach (var name in names.SelectMany(n => (n ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)))
                values.TryAdd(name, null);
        return values;
    }

    private static string? Text(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString(),
        JsonValueKind.Number => value.GetRawText(),
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        _ => null,
    };

    private static Posted None() => new([]);
    private static Posted TooLarge() => Refused(StatusCodes.Status413PayloadTooLarge, "request.tooLarge", MaxBody / 1024);
    private static Posted TooMany() => Refused(StatusCodes.Status413PayloadTooLarge, "request.tooMany", MaxNames, MaxListed);

    private static Posted Refused(int status, string text, params object?[] args)
        => new([], new JsonResult(new { ok = false, error = DefaultTexts.Format(text, args).Resolve(CultureInfo.CurrentUICulture) }) { StatusCode = status });
}
