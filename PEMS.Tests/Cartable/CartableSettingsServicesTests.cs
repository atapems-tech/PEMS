using PEMS.Application.Common;
using PEMS.Application.DTOs;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Services;
using PEMS.Tests.TestSupport;
using PEMS.Web.Functions.Correspondence;

namespace PEMS.Tests.Cartable;

/// <summary>تفویض، قانون مسیریابی، مخاطبین/گروه‌ها، یادآور شخصی، تنظیمات و گزارش/SLA (چارت سازمانی: 1=مدیر ← 2=سرپرست ← 3،4=کارشناس).</summary>
public class CartableSettingsServicesTests
{
    private const int U1 = 101, U2 = 102, U3 = 103, U4 = 104, U5 = 105;
    private static int _seq = 9000;

    private static PEMSDbContext World(string name)
    {
        var ctx = LetterTestWorld.NewContext("CartableSet_" + name);
        ctx.Positions.AddRange(
            new Position { PositionId = 11, Title = "Manager", IsActive = true },
            new Position { PositionId = 12, Title = "Supervisor", ParentPositionId = 11, IsActive = true },
            new Position { PositionId = 13, Title = "Engineer", ParentPositionId = 12, IsActive = true },
            new Position { PositionId = 14, Title = "Engineer 2", ParentPositionId = 12, IsActive = true });
        void Hold(int pos, int emp) => ctx.EmployeeAssignments.Add(new EmployeeAssignment { PositionId = pos, EmployeeId = emp, IsPrimary = true, IsActive = true, StartDate = DateTime.Today.AddYears(-1) });
        Hold(11, 1); Hold(12, 2); Hold(13, 3); Hold(14, 4);
        ctx.SaveChanges();
        return ctx;
    }

    private static OrganizationSubordinateResolver Org(PEMSDbContext c) => new(c);

    private static Letter Sent(PEMSDbContext ctx, int author, int[] to, string subject = "S", string conf = "Internal", string priority = "Normal",
        string status = "Sent", bool responseRequired = false, DateTime? due = null, int? parent = null, DateTime? date = null, int? disciplineId = null)
    {
        var l = new Letter
        {
            LetterId = ++_seq, LetterType = "Internal", LetterNumber = "N-" + _seq, LetterDate = date ?? DateTime.Today, Subject = subject, Priority = priority,
            ConfidentialityLevel = conf, Status = status, RegisteredById = author, ParentLetterId = parent, IsActive = true,
            ResponseRequired = responseRequired, ResponseDueDate = due, DisciplineId = disciplineId
        };
        foreach (var e in to) l.Recipients.Add(new LetterRecipient { RecipientType = "To", EmployeeId = e });
        ctx.Letters.Add(l);
        ctx.SaveChanges();
        return l;
    }

    // ------------------------------------------------------------------ delegation
    [Fact]
    public async Task Delegation_GivesAViewOnlyDelegatedFolder_WhileItIsActive()
    {
        var ctx = World(nameof(Delegation_GivesAViewOnlyDelegatedFolder_WhileItIsActive));
        // the create, its rules and the revoke are data of the model correspondence.delegation (LetterSideModelsShippedTests); here the folder reads the rows it writes
        var row = new LetterDelegation { DelegatorUserId = U2, DelegateUserId = U3, FromDate = DateTime.Today, ToDate = DateTime.Today.AddDays(3), IsActive = true };
        ctx.LetterDelegations.Add(row);
        await ctx.SaveChangesAsync();

        var letterForDelegator = Sent(ctx, U1, new[] { 2 }, "for-2");
        var hidden = Sent(ctx, U1, new[] { 2 }, "secret", conf: "Restricted");
        var letters = new LetterService(ctx, sanitizer: null!, knowledgeBaseService: null!);

        // کاربر ۳ بدون تفویض کارتابل کاربر ۲ را نمی‌بیند؛ با تفویض، فقط نامه‌های قابل‌دیدن برای خودش (محرمانه نه)
        var mine = await letters.SearchAsync(null, null, null, null, null, null, null, null, null, null, 1, 100, false, U3, false, new LetterAdvancedFilter { Folder = LetterFolders.Delegated });
        Assert.Contains(mine.Items, i => i.LetterId == letterForDelegator.LetterId);
        Assert.DoesNotContain(mine.Items, i => i.LetterId == hidden.LetterId);

        row.IsActive = false;
        await ctx.SaveChangesAsync();
        var after = await letters.SearchAsync(null, null, null, null, null, null, null, null, null, null, 1, 100, false, U3, false, new LetterAdvancedFilter { Folder = LetterFolders.Delegated });
        Assert.Empty(after.Items);
    }

    [Fact]
    public async Task Delegation_ExpiredWindowGivesNothing()
    {
        var ctx = World(nameof(Delegation_ExpiredWindowGivesNothing));
        ctx.LetterDelegations.Add(new LetterDelegation { DelegatorUserId = U2, DelegateUserId = U3, FromDate = DateTime.Today.AddDays(-10), ToDate = DateTime.Today.AddDays(-5), IsActive = true });
        await ctx.SaveChangesAsync();
        Sent(ctx, U1, new[] { 2 });
        var letters = new LetterService(ctx, sanitizer: null!, knowledgeBaseService: null!);

        var r = await letters.SearchAsync(null, null, null, null, null, null, null, null, null, null, 1, 100, false, U3, false, new LetterAdvancedFilter { Folder = LetterFolders.Delegated });
        Assert.Empty(r.Items);
    }

    // ------------------------------------------------------------------ routing rules
    private static LetterRoutingRuleService Rules(PEMSDbContext ctx) => new(ctx, Org(ctx), new RecordingReferrals(ctx));

    private static async Task StoreAsync(PEMSDbContext ctx, LetterRoutingRule rule)
    {
        ctx.LetterRoutingRules.Add(rule);
        await ctx.SaveChangesAsync();
    }

    private sealed class RecordingReferrals : PEMS.Application.Interfaces.ILetterReferralService
    {
        private readonly PEMSDbContext _ctx;
        public RecordingReferrals(PEMSDbContext ctx) => _ctx = ctx;
        public Task<int> CreateAsync(int letterId, int? employee, int? dept, string? instructions, DateTime? due, string? by)
        {
            var r = new LetterReferral { LetterId = letterId, ReferredToEmployeeId = employee, Instructions = instructions, ReferredByName = by, Status = "Pending", ReferredDate = DateTime.Now };
            _ctx.LetterReferrals.Add(r); _ctx.SaveChanges();
            return Task.FromResult(r.LetterReferralId);
        }
        public Task<List<LetterReferralDto>> GetForLetterAsync(int letterId) => throw new NotImplementedException();
        public Task<List<LetterDto>> GetMyReferralsAsync(int applicationUserId, bool openOnly = true) => throw new NotImplementedException();
        public Task MarkReadAsync(int referralId, int applicationUserId) => throw new NotImplementedException();
        public Task CompleteAsync(int referralId, string? responseNote) => throw new NotImplementedException();
    }

    [Fact]
    public async Task RoutingRule_AppliesTagStarAndReferralToSubordinate_OnlyWhenMatching()
    {
        var ctx = World(nameof(RoutingRule_AppliesTagStarAndReferralToSubordinate_OnlyWhenMatching));
        ctx.Tags.Add(new Tag { TagId = 1, Name = "Urgent-inbox" });
        await ctx.SaveChangesAsync();
        var svc = Rules(ctx);
        await StoreAsync(ctx, new LetterRoutingRule { Name = "urgent", MatchPriority = "Urgent", ApplyTagId = 1, StarLetter = true, ReferToEmployeeId = 3, ReferInstruction = "بررسی شود", OwnerUserId = U2 });

        var normal = Sent(ctx, U1, new[] { 2 }, priority: "Normal");
        Assert.Equal(0, await svc.ApplyToArrivedLetterAsync(normal.LetterId));
        Assert.Empty(ctx.LetterTags); Assert.Empty(ctx.LetterStars); Assert.Empty(ctx.LetterReferrals);

        var urgent = Sent(ctx, U1, new[] { 2 }, priority: "Urgent");
        Assert.Equal(1, await svc.ApplyToArrivedLetterAsync(urgent.LetterId));
        Assert.Equal(urgent.LetterId, Assert.Single(ctx.LetterTags).LetterId);
        Assert.Equal(U2, Assert.Single(ctx.LetterStars).ApplicationUserId);
        var referral = Assert.Single(ctx.LetterReferrals);
        Assert.Equal(3, referral.ReferredToEmployeeId);
        Assert.Equal("بررسی شود", referral.Instructions);
        Assert.Equal(1, ctx.LetterRoutingRules.Single().MatchCount);

        // اجرای دوباره، ارجاع/برچسب/ستاره‌ی تکراری نمی‌سازد
        await svc.ApplyToArrivedLetterAsync(urgent.LetterId);
        Assert.Single(ctx.LetterTags); Assert.Single(ctx.LetterStars); Assert.Single(ctx.LetterReferrals);
    }

    [Fact]
    public async Task RoutingRule_DoesNotRunForPreSendOrInvisibleOrNotRecipient_AndNeverThrows()
    {
        var ctx = World(nameof(RoutingRule_DoesNotRunForPreSendOrInvisibleOrNotRecipient_AndNeverThrows));
        var svc = Rules(ctx);
        await StoreAsync(ctx, new LetterRoutingRule { Name = "all urgent", MatchPriority = "Urgent", StarLetter = true, OwnerUserId = U2 });

        var draft = Sent(ctx, U1, new[] { 2 }, priority: "Urgent", status: "Draft");
        var otherRecipient = Sent(ctx, U1, new[] { 5 }, priority: "Urgent");
        Assert.Equal(0, await svc.ApplyToArrivedLetterAsync(draft.LetterId));          // پیش‌ازارسال
        Assert.Equal(0, await svc.ApplyToArrivedLetterAsync(otherRecipient.LetterId)); // گیرنده نیست
        Assert.Equal(0, await svc.ApplyToArrivedLetterAsync(-1));                      // وجود ندارد
        Assert.Empty(ctx.LetterStars);
    }

    [Fact]
    public async Task RoutingRule_RespectsConfidentialityOfOwner()
    {
        var ctx = World(nameof(RoutingRule_RespectsConfidentialityOfOwner));
        var svc = Rules(ctx);
        await StoreAsync(ctx, new LetterRoutingRule { Name = "mark", MatchPriority = "Urgent", StarLetter = true, OwnerUserId = U2 });
        // کاربر ۲ گیرنده‌ی نامه‌ی محرمانه است → می‌بیند → اجرا می‌شود (گیرنده بودن اجازه‌ی دیدن می‌دهد)
        var secret = Sent(ctx, U1, new[] { 2 }, priority: "Urgent", conf: "Restricted");
        Assert.Equal(1, await svc.ApplyToArrivedLetterAsync(secret.LetterId));
    }
}
