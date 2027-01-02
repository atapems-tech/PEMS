namespace PEMS.Application.Interfaces;

/// <summary>The licence of this installation, in the words and the days of its reader.</summary>
public sealed record LicenceStatusDto
{
    public required string State { get; init; }
    public string Reasons { get; init; } = "";
    public string? LicenceType { get; init; }
    public string? Edition { get; init; }
    public DateTime? LastDay { get; init; }
    public int? DaysLeft { get; init; }
    public DateTime? UpdatesUntil { get; init; }
    public string? Installation { get; init; }
    public string? Machine { get; init; }
    /// <summary>The version of the licence agreement and the day it was accepted in the installer.</summary>
    public string? Agreement { get; init; }
}

public sealed record LicenceApplyResult(bool Success, string? Error);

/// <summary>The licence page of the customer as operations: the state, the key to send and the upload of the licence.</summary>
public interface ILicencePageService
{
    [PEMS.Application.Common.PemsOperation("Licence", "Status", Roles = "SystemAdmin")]
    Task<LicenceStatusDto> StatusAsync(CancellationToken ct = default);

    /// <summary>The key of this installation as one line of text; it stays the same until a licence for it is installed.</summary>
    [PEMS.Application.Common.PemsOperation("Licence", "Key", Roles = "SystemAdmin")]
    Task<string> KeyAsync(CancellationToken ct = default);

    /// <summary>Success carries the key Lic_Applied (shown as the message); a refusal carries Lic_Fail_ plus the failure.</summary>
    [PEMS.Application.Common.PemsOperation("Licence", "Apply", Roles = "SystemAdmin")]
    Task<LicenceApplyResult> ApplyAsync(byte[] file, CancellationToken ct = default);
}
