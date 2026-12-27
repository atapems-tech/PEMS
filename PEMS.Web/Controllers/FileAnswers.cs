using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using PEMS.UI.Abstractions;
using PEMS.Web.Definitions;

namespace PEMS.Web.Controllers;

/// <summary>What <c>GET /x/{key}</c> was asked: the parameters of the source definition, the user and the query of the address.</summary>
public sealed record FileAsked(IServiceProvider Services, JsonObject? Given, List<string> Roles, string? UserName, IQueryCollection Query, IUrlHelper Url,
    CancellationToken Ct)
{
    public static CultureInfo Culture => CultureInfo.CurrentUICulture;
    public JsonObject Parameters => Given ?? [];
    public DataSourceRequest Source => new(Culture.TwoLetterISOLanguageName, Roles, UserName, new Dictionary<string, string?>(), Query.Values());
}

/// <summary>How the source of each provider is answered. A provider that is not here does not answer at <c>/x</c> (a grid source is asked at <c>/d</c>).</summary>
public static class FileAnswers
{
    public delegate Task<IActionResult> Answer(FileAsked asked);

    private static readonly Dictionary<string, Answer> ByProvider = new(StringComparer.Ordinal)
    {
        ["operation-file"] = OperationAsync,
        ["pdf"] = PdfAnswer.AnswerAsync,
        [WorkbookProvider.ProviderKey] = WorkbookAsync,
        [RowsJsonProvider.ProviderKey] = RowsAsync,
        [ObjectJsonProvider.ProviderKey] = ObjectAsync,
        [LinkToProvider.ProviderKey] = LinkAsync,
        [CodeImageProvider.ProviderKey] = PictureAsync,
        [RecordObjectProvider.ProviderKey] = RecordAsync,
        [RowsTreeProvider.ProviderKey] = TreeAsync,
    };

    public static Answer? Of(string? provider) => provider is null ? null : ByProvider.GetValueOrDefault(provider);

    private static async Task<IActionResult> WorkbookAsync(FileAsked asked)
    {
        var (status, bytes, fileName) = await WorkbookProvider.RunAsync(asked.Services.GetRequiredService<DataSourceExecutor>(), asked.Parameters,
            asked.Query.Values(StringComparer.OrdinalIgnoreCase), FileAsked.Culture, asked.Roles, asked.UserName, asked.Ct);
        return status == DataStatus.Ok ? File(bytes, WorkbookProvider.ContentType, fileName) : NoFile(status);
    }

    private static async Task<IActionResult> RowsAsync(FileAsked asked)
    {
        var (rows, refused) = await RowsJsonProvider.ReadAsync(asked.Services, asked.Parameters, asked.Source, asked.Ct);
        return refused ? new ForbidResult() : rows is null ? new NotFoundResult() : new JsonResult(rows);
    }

    private static async Task<IActionResult> ObjectAsync(FileAsked asked)
    {
        var (whole, refused) = await ObjectJsonProvider.ReadAsync(asked.Services, asked.Parameters, asked.Source, asked.Ct);
        return refused ? new ForbidResult() : whole is null ? new NotFoundResult() : new JsonResult(whole);
    }

    private static async Task<IActionResult> LinkAsync(FileAsked asked)
        => Lead(asked, await LinkToProvider.PathAsync(asked.Services, asked.Parameters, asked.Source, asked.Ct));

    private static async Task<IActionResult> PictureAsync(FileAsked asked)
    {
        var (picture, refused) = await CodeImageProvider.ReadAsync(asked.Services, asked.Parameters, asked.Source, asked.Ct);
        if (picture is not { } drawn) return refused ? new ForbidResult() : new NotFoundResult();
        asked.Url.ActionContext.HttpContext.Response.Headers.ContentDisposition = $"inline; filename=\"{Regex.Replace(drawn.FileName, @"[^\w.\-]", "_")}\"";
        return File(drawn.Bytes, drawn.ContentType);
    }

    private static async Task<IActionResult> RecordAsync(FileAsked asked)
        => JsonOrForbid(asked.Given is null ? null : await RecordObjectProvider.ReadAsync(asked.Services, asked.Given, asked.Source, asked.Ct));

    private static async Task<IActionResult> TreeAsync(FileAsked asked)
        => JsonOrForbid(asked.Given is null ? null
            : await RowsTreeProvider.ReadAsync(asked.Services, asked.Given, asked.Source, asked.Query.Values(), asked.Ct));

    /// <summary>The answer of an operation: a file when it has Bytes, a redirect when it leads on, else JSON.</summary>
    private static async Task<IActionResult> OperationAsync(FileAsked asked)
    {
        var call = asked.Parameters.ToDictionary(p => p.Key, p => (string?)Str(p.Value) ?? p.Value?.ToJsonString(), StringComparer.Ordinal);
        var (refused, answer) = await InvokeAsync(asked, call);
        if (answer is null) return refused!;

        var failed = Of(answer, "Success") is false;
        if (Of(answer, "RedirectUrl") is string target) return failed ? new NotFoundResult() : Lead(asked, target);
        if (Of(answer, "Bytes") is not byte[] bytes) return new JsonResult(answer);
        if (failed) return new NotFoundResult();
        return File(bytes, Of(answer, "ContentType") as string ?? "application/octet-stream",
            call.GetValueOrDefault("disposition") == "inline" ? null : Of(answer, "FileName") as string);
    }

    /// <summary>The answer of an operation run with the rights of the user, or why there is none.</summary>
    public static async Task<(IActionResult? Refused, object? Answer)> InvokeAsync(FileAsked asked, Dictionary<string, string?> call)
    {
        OperationReader.Invoked invoked;
        try
        {
            invoked = await asked.Services.GetRequiredService<OperationReader>().InvokeAsync(call, FileAsked.Culture.TwoLetterISOLanguageName, asked.Roles,
                asked.UserName, asked.Ct, asked.Query.Values());
        }
        catch (UnauthorizedAccessException) { return (new ForbidResult(), null); }
        if (!invoked.Allowed) return (new ForbidResult(), null);
        return invoked.NoInput || invoked.Answer is null ? (new NotFoundResult(), null) : (null, invoked.Answer);
    }

    /// <summary>The answer for a file whose rows were not given: refused rows (more than a file may hold) say so.</summary>
    public static IActionResult NoFile(DataStatus status) => status switch
    {
        DataStatus.Forbidden => new ForbidResult(),
        DataStatus.Invalid => new BadRequestObjectResult(TranslatableText.Of(("en", "The file could not be made from these filters. Narrow them and try again."),
            ("fa", "با این فیلترها فایل ساخته نشد. فیلترها را محدودتر کنید و دوباره تلاش کنید.")).Resolve(FileAsked.Culture)),
        _ => new NotFoundResult(),
    };

    public static IActionResult File(byte[] bytes, string contentType, string? downloadName = null)
        => new FileContentResult(bytes, contentType) { FileDownloadName = downloadName };

    private static object? Of(object answer, string property) => answer.GetType().GetProperty(property)?.GetValue(answer);

    /// <summary>Only a path of this site is led to.</summary>
    private static IActionResult Lead(FileAsked asked, string? path)
        => path is not null && asked.Url.IsLocalUrl(path) ? new LocalRedirectResult(path) : new NotFoundResult();

    private static IActionResult JsonOrForbid(JsonNode? answer)
        => answer is null ? new ForbidResult() : new ContentResult { Content = answer.ToJsonString(), ContentType = "application/json; charset=utf-8" };
}
