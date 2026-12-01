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
        var operations = new LetterDetailsOperations(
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
}
