namespace PEMS.Application.DTOs;

public class EffectivePermissionDto
{
    public string ResourceName { get; set; } = string.Empty;
    public string ActionName { get; set; } = string.Empty;
    public string PermissionName => $"{ResourceName}.{ActionName}";
    public bool Allowed { get; set; }
    public bool IsDestructive { get; set; }
    public string? Detail { get; set; }
}

/// <summary>How far a user is exposed to a segregation-of-duties policy: the user's roles hold both sides of an active policy. The page never shows this as
/// "clear" or "violation".</summary>
public class SoDExposureDto
{
    public string PermissionAName { get; set; } = string.Empty;
    public string PermissionBName { get; set; } = string.Empty;
    public string? PolicyDescription { get; set; }
    public bool UserHoldsBoth { get; set; }
}
