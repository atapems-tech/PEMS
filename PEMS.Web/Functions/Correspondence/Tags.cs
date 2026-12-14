using Microsoft.Extensions.Localization;
using PEMS.Application.Interfaces;
using PEMS.Web.Definitions;
using PEMS.Web.Resources;
using PEMS.Web.Security;

namespace PEMS.Web.Functions.Correspondence;

// SCRUM-1320 (W1-D, area Tag): the tags page (SCRUM-754) as a named query and two named actions of the module correspondence (design: Tag goes to correspondence). The code moved unchanged
// from TagOperations over the same ITagService (W2 D deletes it): the viewer and the actor are the current user, the colour falls back to "secondary", and a refused delete says why
// (sub-tags, someone else's personal tag, not found: SCRUM-550). No permission of their own, as before.

/// <summary>One tag of the tags page: the colour is a Bootstrap colour name, <c>LetterCount</c> how many letters carry it.</summary>
public sealed record TagRow(int TagId, string Name, string Color, int LetterCount);

public static class TagWrites
{
    private static readonly string[] Colors = ["secondary", "primary", "success", "danger", "warning", "info", "dark"];

    public static async Task<List<TagRow>> ListAsync(ITagService service, int? userId)
        => (await service.GetAllAsync(userId)).Select(t => new TagRow(t.TagId, t.Name, t.Color, t.LetterCount)).ToList();

    public static async Task<NamedFunctionResult> CreateAsync(ITagService service, int? userId, string? name, string? color)
    {
        if (string.IsNullOrWhiteSpace(name)) return NamedFunctionResult.Refused("Name is required.", "نام الزامی است.");
        await service.CreateAsync(name.Trim(), Colors.Contains(color ?? "") ? color! : "secondary", userId);
        return NamedFunctionResult.Done;
    }

    public static async Task<NamedFunctionResult> DeleteAsync(ITagService service, int? userId, IStringLocalizer<SharedResource> localizer, int tagId)
    {
        var outcome = await service.DeleteAsync(tagId, userId);
        if (outcome == TagDeleteOutcome.Deleted) return NamedFunctionResult.Done;
        var key = outcome switch { TagDeleteOutcome.HasSubTags => "Tg_Err_HasSubTags", TagDeleteOutcome.NotOwner => "Tg_Err_NotOwner", _ => "Tg_Err_NotFound" };
        var text = localizer[key].Value;
        return NamedFunctionResult.Refused(text, text);
    }
}

/// <summary>The tags the current user sees (old Tag.List).</summary>
public sealed class TagsQuery : INamedQuery, ICodePermission
{
    public string Name => "correspondence.tags";
    public string? Permission(IReadOnlyDictionary<string, object?> input) => null;
    public async Task<(IReadOnlyList<IReadOnlyDictionary<string, object?>> Rows, int Total)> RunAsync(NamedQueryCall call, CancellationToken ct)
    {
        var rows = NamedRows.Rows(await TagWrites.ListAsync(call.Services.GetRequiredService<ITagService>(), call.Services.GetRequiredService<ICurrentUserService>().UserId));
        return (rows, rows.Count);
    }
}

/// <summary>A new tag of the current user (old Tag.Create).</summary>
public sealed class CreateTagAction : NamedCommand
{
    public override string Name => "correspondence.create-tag";
    protected override string? Right => null;
    public override Task<NamedFunctionResult> RunAsync(NamedFunctionCall call, CancellationToken ct)
        => TagWrites.CreateAsync(call.Services.GetRequiredService<ITagService>(), call.Services.GetRequiredService<ICurrentUserService>().UserId, Texts(call).GetValueOrDefault("name"), Texts(call).GetValueOrDefault("color"));
}

/// <summary>Deletes a tag the current user may delete (old Tag.Delete).</summary>
public sealed class DeleteTagAction : NamedCommand
{
    public override string Name => "correspondence.delete-tag";
    protected override string? Right => null;
    public override Task<NamedFunctionResult> RunAsync(NamedFunctionCall call, CancellationToken ct)
        => TagWrites.DeleteAsync(call.Services.GetRequiredService<ITagService>(), call.Services.GetRequiredService<ICurrentUserService>().UserId,
            call.Services.GetRequiredService<IStringLocalizer<SharedResource>>(), NamedArgs.Value<int>(Texts(call), "tagId"));
}
