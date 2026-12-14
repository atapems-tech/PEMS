using PEMS.Application.DTOs;
using PEMS.Persistence.Context;
using PEMS.Tests.TestSupport;
using PEMS.Web.Services;

namespace PEMS.Tests.Cmms;

public sealed class LetterDetailsOperationsTests
{
    [Fact]
    public async Task OnlyThePageHeadRecordsAView_AllAuxiliaryFragmentsAreReadOnly()
    {
        using var context = PemsDbContextFactory.CreateInMemory(
            $"LetterDetailsOperations_{nameof(OnlyThePageHeadRecordsAView_AllAuxiliaryFragmentsAreReadOnly)}");
        var letters = new FakeLetterService
        {
            DetailProvider = id => id == 7
                ? new LetterDetailDto
                {
                    Letter = new LetterDto
                    {
                        LetterId = 7,
                        LetterNumber = "LTR-7",
                        Subject = "Subject",
                        LetterType = "Internal",
                        Status = "Sent",
                        Priority = "Normal",
                        ConfidentialityLevel = "Internal",
                        LetterDate = new DateTime(2026, 12, 1)
                    }
                }
                : null,
            TimelineProvider = _ => []
        };
        var operations = new PEMS.Web.Functions.Correspondence.LetterDetailsFunctions(
            letters,
            compose: null!,
            tags: null!,
            notifications: null!,
            permissions: new FakePermissionService(),
            currentUser: new FakeCurrentUserService(),
            context: context);

        Assert.Single(await operations.HeadAsync(7));
        Assert.Single(await operations.ActionsAsync(7));
        await operations.RecipientsAsync(7);
        await operations.ReferralsAsync(7);
        await operations.AttachmentsAsync(7);
        await operations.StepsAsync(7);
        await operations.ReviewsAsync(7);
        await operations.TimelineAsync(7);
        await operations.TagsAsync(7);

        Assert.Equal(1, letters.RecordingDetailReads);
        Assert.Equal(8, letters.ReadOnlyDetailReads);
    }

    private static readonly PEMS.Web.Definitions.OperationCatalog Catalog = PEMS.Web.Definitions.OperationCatalog.Scan(typeof(PEMS.Application.Common.PemsOperationAttribute).Assembly);

    /// <summary>SCRUM-845: the conversation and the filtered timeline of the letter page keep the floor of the baseline details page.</summary>
    [Theory]
    [InlineData("Conversation")]
    [InlineData("Timeline")]
    [InlineData("Recipients")]
    [InlineData("Referrals")]
    public void TheLetterPageReadsKeepTheViewFloor(string action) => Assert.Equal("Correspondence.View", Catalog.Get("LetterDetail", action)!.Permission);

    /// <summary>SCRUM-845: without the cartable service the timeline still honours the order (newest first) and the conversation answers nothing.</summary>
    [Fact]
    public async Task TheTimelineHonoursTheOrder_AndTheConversationNeedsTheCartable()
    {
        using var context = PemsDbContextFactory.CreateInMemory($"LetterDetailsOperations_{nameof(TheTimelineHonoursTheOrder_AndTheConversationNeedsTheCartable)}");
        var letters = new FakeLetterService
        {
            DetailProvider = id => id == 7 ? new LetterDetailDto { Letter = new LetterDto { LetterId = 7, LetterNumber = "LTR-7", Subject = "S", LetterType = "Internal", Status = "Sent", Priority = "Normal", ConfidentialityLevel = "Internal", LetterDate = new DateTime(2026, 12, 1) } } : null,
            TimelineProvider = _ => [new LetterTimelineEventDto { EventDate = new DateTime(2026, 11, 1), EventType = "A", Description = "old" }, new LetterTimelineEventDto { EventDate = new DateTime(2026, 11, 2), EventType = "B", Description = "new" }]
        };
        var operations = new PEMS.Web.Functions.Correspondence.LetterDetailsFunctions(letters, compose: null!, tags: null!, notifications: null!, permissions: new FakePermissionService(), currentUser: new FakeCurrentUserService(), context: context);

        Assert.Equal(["old", "new"], (await operations.TimelineAsync(7)).Select(e => e.Description));
        Assert.Equal(["new", "old"], (await operations.TimelineAsync(7, order: "desc")).Select(e => e.Description));
        Assert.Empty(await operations.ConversationAsync(7));
    }
}
