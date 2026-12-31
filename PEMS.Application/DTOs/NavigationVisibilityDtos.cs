namespace PEMS.Application.DTOs;

/// <summary>Has no permission or scope on purpose: it says only what is seen, never what is allowed (AccessControlService decides that).</summary>
public class NavigationVisibilityOverrideDto
{
    public int NavigationVisibilityOverrideId { get; set; }
    public int RoleId { get; set; }
    public string RoleName { get; set; } = string.Empty;
    public string ModuleKey { get; set; } = string.Empty;
    public string? ItemKey { get; set; }
    public bool IsVisible { get; set; }
    public string? Reason { get; set; }
    public string? ModifiedBy { get; set; }
    public DateTime? ModifiedDate { get; set; }
}
