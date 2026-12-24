using Microsoft.EntityFrameworkCore;
using PEMS.Application.Common;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Application.Organization;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Services;

namespace PEMS.Web.Functions.Correspondence;

public class LetterRoutingRuleService : ILetterRoutingRuleService
{
    private readonly PEMSDbContext _ctx;
    private readonly IOrganizationSubordinateResolver _org;
    private readonly ILetterReferralService? _referrals;

    public LetterRoutingRuleService(PEMSDbContext ctx, IOrganizationSubordinateResolver org, ILetterReferralService? referrals = null)
    {
        _ctx = ctx;
        _org = org;
        _referrals = referrals;
    }

    // ---------------------------------------------------------------- اجرا
    public async Task<int> ApplyToArrivedLetterAsync(int letterId)
    {
        try { return await ApplyCoreAsync(letterId); }
        catch { return 0; }   // خطا در قانون هرگز ارسال/ثبت نامه را نمی‌شکند
    }

    private async Task<int> ApplyCoreAsync(int letterId)
    {
        var letter = await _ctx.Letters.AsNoTracking().FirstOrDefaultAsync(l => l.LetterId == letterId && l.IsActive);
        if (letter == null || LetterAccessRules.PreSendStatuses.Contains(letter.Status)) return 0;

        // صاحبان ممکن: کاربرِ گیرنده (To/Cc؛ Bcc هم گیرنده است) یا گیرنده‌ی ثبت‌شده‌ی نامه‌ی وارده
        var employeeIds = await _ctx.LetterRecipients.AsNoTracking().Where(r => r.LetterId == letterId && r.EmployeeId != null).Select(r => r.EmployeeId!.Value).ToListAsync();
        if (letter.ReceiverEmployeeId.HasValue) employeeIds.Add(letter.ReceiverEmployeeId.Value);
        employeeIds.AddRange(await _ctx.LetterReferrals.AsNoTracking().Where(r => r.LetterId == letterId && r.ReferredToEmployeeId != null).Select(r => r.ReferredToEmployeeId!.Value).ToListAsync());
        employeeIds = employeeIds.Distinct().ToList();
        if (employeeIds.Count == 0) return 0;

        var owners = await _ctx.Users.AsNoTracking().Where(u => u.IsActive && u.EmployeeId != null && employeeIds.Contains(u.EmployeeId.Value))
            .Select(u => new { u.Id, u.EmployeeId, u.FullName }).ToListAsync();
        if (owners.Count == 0) return 0;
        var ownerIds = owners.Select(o => o.Id).ToList();

        var rules = await _ctx.LetterRoutingRules.Where(r => r.IsActive && ownerIds.Contains(r.OwnerUserId)).OrderBy(r => r.SortOrder).ToListAsync();
        if (rules.Count == 0) return 0;

        var facts = new LetterRoutingFacts(letter.LetterType, letter.Priority, letter.Category, letter.ProjectId, letter.DisciplineId, letter.Sender, letter.Subject);
        var applied = 0;
        foreach (var ownerGroup in rules.GroupBy(r => r.OwnerUserId))
        {
            // صاحب قانون باید خودش اجازه‌ی دیدن نامه را داشته باشد (محرمانگی)؛ کلاینت سطح بالا فرض نمی‌شود
            var canSee = await (await LetterVisibility.ApplyAsync(_ctx, _ctx.Letters.AsNoTracking().Where(l => l.LetterId == letterId), false, ownerGroup.Key)).AnyAsync();
            if (!canSee) continue;
            var owner = owners.First(o => o.Id == ownerGroup.Key);
            var matched = new List<LetterRoutingRule>();

            foreach (var rule in ownerGroup)
            {
                var cond = new LetterRoutingCondition(rule.MatchLetterType, rule.MatchPriority, rule.MatchCategory, rule.MatchProjectId,
                    rule.MatchDisciplineId, rule.MatchSenderContains, rule.MatchSubjectContains);
                if (!LetterRoutingRuleEvaluator.Matches(cond, facts)) continue;

                if (rule.ApplyTagId.HasValue
                    && await _ctx.Tags.AnyAsync(t => t.TagId == rule.ApplyTagId && t.IsActive && (t.OwnerUserId == null || t.OwnerUserId == owner.Id))
                    && !await _ctx.LetterTags.AnyAsync(t => t.LetterId == letterId && t.TagId == rule.ApplyTagId))
                    _ctx.LetterTags.Add(new LetterTag { LetterId = letterId, TagId = rule.ApplyTagId.Value, CreatedDate = DateTime.Now });

                if (rule.StarLetter && !await _ctx.LetterStars.AnyAsync(s => s.LetterId == letterId && s.ApplicationUserId == owner.Id))
                    _ctx.LetterStars.Add(new LetterStar { LetterId = letterId, ApplicationUserId = owner.Id });

                rule.MatchCount++;
                rule.LastMatchedDate = DateTime.Now;
                matched.Add(rule);
                applied++;
            }
            await _ctx.SaveChangesAsync();

            // ارجاع به زیردست فقط اگر هنوز زیردست سازمانی باشد (چارت ممکن است بعد از ذخیره‌ی قانون عوض شده باشد)
            var referRules = matched.Where(r => r.ReferToEmployeeId.HasValue).ToList();
            if (referRules.Count > 0 && _referrals != null && owner.EmployeeId.HasValue)
            {
                var subs = (await _org.GetSubordinatesAsync(owner.EmployeeId.Value)).Select(s => s.EmployeeId).ToHashSet();
                foreach (var r in referRules)
                {
                    var target = r.ReferToEmployeeId!.Value;
                    if (!subs.Contains(target)) continue;
                    if (await _ctx.LetterReferrals.AnyAsync(x => x.LetterId == letterId && x.ReferredToEmployeeId == target)) continue;
                    await _referrals.CreateAsync(letterId, target, null, r.ReferInstruction, null, owner.FullName + " (قانون خودکار)");
                }
            }
        }
        return applied;
    }
}
