using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

public sealed class LetterApprovalStepConfiguration() : Mapping<LetterApprovalStep>(builder =>
{
    builder.PartOf(x => x.Letter);
    builder.HasIndex(x => new { x.LetterId, x.StepOrder }).IsUnique();
    builder.HasIndex(x => new { x.ApproverUserId, x.Status });
});

public sealed class LetterViewLogConfiguration() : Mapping<LetterViewLog>(builder =>
{
    builder.PartOf(x => x.Letter);
    builder.HasIndex(x => new { x.LetterId, x.UserId }).IsUnique();
});
