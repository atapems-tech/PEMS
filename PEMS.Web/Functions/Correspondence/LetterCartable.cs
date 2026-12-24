using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using PEMS.Application.Common;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.Web.Security;
using PEMS.Web.Resources;
using PEMS.Web.Services;

namespace PEMS.Web.Functions.Correspondence;

/// <summary>SCRUM-714: the writes of the personal correspondence cartable over its services (the rules and texts of LetterCartableController).</summary>
public sealed class LetterCartableFunctions(ILetterUserSettingsService settings, ILetterRoutingRuleService rules,
    ICurrentUserService currentUser, IStringLocalizer<SharedResource> localizer, PEMSDbContext context)
{
    private int UserId => currentUser.UserId ?? 0;

    private string T(string? key) => string.IsNullOrEmpty(key) ? "" : (localizer[key].ResourceNotFound ? key : localizer[key].Value);

    private (bool Success, string? Error) Res(CartableOpResult r) => r.Success ? (true, null) : (false, T(r.ErrorKey));

    [PEMS.Application.Common.PemsOperation("Cartable", "SaveSettings")]
    public async Task<(bool Success, string? Error)> SaveSettingsAsync(string? view, string? density, string? hiddenColumns, int frozenColumns, bool openPreviewPane, bool confirmTrash, bool markReadOnOpen, int pageSize)
    {
        await settings.SaveAsync(UserId, new LetterUserSettingsRules.Settings
        {
            View = view ?? "flat", Density = density ?? "normal",
            HiddenColumns = (hiddenColumns ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList(),
            FrozenColumns = frozenColumns, OpenPreviewPane = openPreviewPane, ConfirmTrash = confirmTrash, MarkReadOnOpen = markReadOnOpen, PageSize = pageSize
        });
        return (true, null);
    }

    [PEMS.Application.Common.PemsOperation("Cartable", "SaveRule")]
    public async Task<(bool Success, string? Error)> SaveRuleAsync(LetterRoutingRuleDto rule) => Res(await rules.SaveAsync(rule, UserId));

    [PEMS.Application.Common.PemsOperation("Cartable", "Settings")]
    public Task<PEMS.Application.Common.LetterUserSettingsRules.Settings> SettingsAsync() => settings.GetAsync(UserId);

    [PEMS.Application.Common.PemsOperation("Cartable", "Rules")]
    public async Task<CartableRulesAnswer> RulesAsync()
    {
        var projects = await context.Projects.Where(p => p.IsActive).OrderBy(p => p.ProjectName).Select(p => new CartableLookup(p.ProjectId, p.ProjectName)).Take(300).ToListAsync();
        var disciplines = await context.Disciplines.Where(d => d.IsActive).OrderBy(d => d.Name).Select(d => new CartableLookup(d.DisciplineId, d.Name)).ToListAsync();
        return new CartableRulesAnswer(await rules.GetAsync(UserId), new CartableRuleLookups(projects, disciplines));
    }

    [PEMS.Application.Common.PemsOperation("Cartable", "Rule")]
    public async Task<List<LetterRoutingRuleDto>> RuleAsync(int id)
        => (await rules.GetAsync(UserId)).Where(r => r.LetterRoutingRuleId == id).ToList();
}
