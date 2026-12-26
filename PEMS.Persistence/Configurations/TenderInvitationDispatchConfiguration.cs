using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

/// <summary>SCRUM-429: the tender invitation send log.</summary>
public sealed class TenderInvitationDispatchConfiguration() : Mapping<TenderInvitationDispatch>(builder =>
{
    builder.Length(256, x => x.ToAddress, x => x.ToName, x => x.QueuedByUserName, x => x.CreatedBy, x => x.ModifiedBy);
    builder.Length(400, x => x.Subject);
    builder.Length(20, x => x.Status);
    builder.Length(1000, x => x.LastError);

    builder.Restrict(x => x.Tender, x => x.Vendor);

    builder.HasIndex(x => new { x.TenderId, x.VendorId });
});
