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
public sealed class LetterCartableFunctions(ILetterTagTreeService tags, ILetterUserSettingsService settings, ILetterDelegationService delegations, ILetterRoutingRuleService rules,
    ILetterContactService contacts, ILetterPersonalReminderService reminders, ICurrentUserService currentUser, IPermissionService permissions, IStringLocalizer<SharedResource> localizer, PEMSDbContext context)
{
    private int UserId => currentUser.UserId ?? 0;

    private async Task<bool> CanApproveAsync() => currentUser.Roles.Contains("SystemAdmin") || await permissions.HasPermissionAsync(currentUser.Roles, "Correspondence", "Approve");

    private string T(string? key) => string.IsNullOrEmpty(key) ? "" : (localizer[key].ResourceNotFound ? key : localizer[key].Value);

    private (bool Success, string? Error) Res(CartableOpResult r) => r.Success ? (true, null) : (false, T(r.ErrorKey));

    private (bool Success, string? Error) Res(TagTreeOpResult r) => r.Success ? (true, null) : (false, T(r.ErrorKey));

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

    [PEMS.Application.Common.PemsOperation("Cartable", "SaveTag")]
    public async Task<(bool Success, string? Error)> SaveTagAsync(int? tagId, string? name, string? color, int? parentTagId, bool personal, int sortOrder)
    {
        var org = await CanApproveAsync();
        return Res(tagId.HasValue
            ? await tags.UpdateAsync(tagId.Value, name ?? "", color, parentTagId, sortOrder, UserId, org)
            : await tags.CreateAsync(name ?? "", color, parentTagId, personal, UserId, org));
    }

    [PEMS.Application.Common.PemsOperation("Cartable", "DeleteTag")]
    public async Task<(bool Success, string? Error)> DeleteTagAsync(int id) => Res(await tags.DeactivateAsync(id, UserId, await CanApproveAsync()));

    [PEMS.Application.Common.PemsOperation("Cartable", "CreateDelegation")]
    public async Task<(bool Success, string? Error)> CreateDelegationAsync(int delegateUserId, DateTime fromDate, DateTime toDate, string? note)
        => Res(await delegations.CreateAsync(UserId, delegateUserId, fromDate, toDate, note));

    [PEMS.Application.Common.PemsOperation("Cartable", "SaveRule")]
    public async Task<(bool Success, string? Error)> SaveRuleAsync(LetterRoutingRuleDto rule) => Res(await rules.SaveAsync(rule, UserId));

    [PEMS.Application.Common.PemsOperation("Cartable", "SaveGroup")]
    public async Task<(bool Success, string? Error)> SaveGroupAsync(int? groupId, string? name, bool personal, List<int> employeeIds, List<int> partyIds)
        => Res(await contacts.SaveGroupAsync(groupId, name ?? "", personal, employeeIds, partyIds, UserId, await CanApproveAsync()));

    [PEMS.Application.Common.PemsOperation("Cartable", "AddReminder")]
    public async Task<(bool Success, string? Error)> AddReminderAsync(int letterId, DateTime remindAt, string? note)
        => Res(await reminders.AddAsync(letterId, remindAt, note, UserId, await CanApproveAsync()));

    [PEMS.Application.Common.PemsOperation("Cartable", "Settings")]
    public Task<PEMS.Application.Common.LetterUserSettingsRules.Settings> SettingsAsync() => settings.GetAsync(UserId);

    [PEMS.Application.Common.PemsOperation("Cartable", "Tag")]
    public async Task<List<CartableTagRow>> TagAsync(int id)
        => (await TagsAsync()).Where(t => t.TagId == id && t.CanEdit).Select(t => new CartableTagRow(t.TagId, t.TagId, t.Name, t.Color, t.ParentTagId, t.IsPersonal, t.SortOrder)).ToList();

    [PEMS.Application.Common.PemsOperation("Cartable", "Tags")]
    public async Task<List<LetterTagNodeDto>> TagsAsync()
    {
        var approve = await CanApproveAsync();
        return await tags.GetTreeAsync(UserId, approve, withCounts: true, approve);
    }

    [PEMS.Application.Common.PemsOperation("Cartable", "Delegations")]
    public async Task<CartableDelegationsAnswer> DelegationsAsync()
    {
        var (given, received) = await delegations.GetAsync(UserId);
        return new CartableDelegationsAnswer(given, received, await delegations.GetCandidatesAsync(UserId));
    }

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

    [PEMS.Application.Common.PemsOperation("Cartable", "Contacts")]
    public Task<List<LetterContactDto>> ContactsAsync(string? q = null) => contacts.SearchAsync(q);

    [PEMS.Application.Common.PemsOperation("Cartable", "Groups")]
    public async Task<List<LetterContactGroupDto>> GroupsAsync() => await contacts.GetGroupsAsync(UserId, await CanApproveAsync());

    [PEMS.Application.Common.PemsOperation("Cartable", "Group")]
    public async Task<List<CartableGroupRow>> GroupAsync(int id)
        => (await GroupsAsync()).Where(g => g.LetterContactGroupId == id && g.CanEdit)
            .Select(g => new CartableGroupRow(g.LetterContactGroupId, g.LetterContactGroupId, g.Name, g.IsPersonal,
                string.Join(",", g.Members.Where(m => m.EmployeeId.HasValue).Select(m => m.EmployeeId!.Value)),
                string.Join(",", g.Members.Where(m => m.CorrespondentPartyId.HasValue).Select(m => m.CorrespondentPartyId!.Value)))).ToList();

    [PEMS.Application.Common.PemsOperation("Cartable", "Reminders")]
    public Task<List<LetterReminderDto>> RemindersAsync(bool includeDone = false) => reminders.GetAsync(UserId, includeDone);
}
