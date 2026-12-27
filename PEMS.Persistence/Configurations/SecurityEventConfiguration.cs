using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

public sealed class SecurityEventConfiguration() : Mapping<SecurityEvent>(builder =>
{
    builder.Length(64, x => x.EventType, x => x.FailureReason, x => x.IpAddress);
    builder.Length(32, x => x.Method);
    builder.Length(16, x => x.Result);
    builder.Length(256, x => x.ActorUserName, x => x.TargetUserName);

    builder.HasIndex(x => x.OccurredAtUtc);
    builder.HasIndex(x => new { x.Method, x.Result });
    // صف ارسال به SIEM (SCRUM-212): رویدادهای هنوز ارسال‌نشده
    builder.HasIndex(x => x.ForwardedToSiemAt);
});
