using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Identity;
using PEMS.Domain.Common;

namespace PEMS.Persistence.Identity;

/// <summary>A user of the system, on ASP.NET Core Identity (table AspNetUsers). It does not replace the old PEMS.Domain.Entities.User: that table stays as it
/// is, so the existing migrations keep working.</summary>
public class ApplicationUser : IdentityUser<int>
{
    public string FullName { get; set; } = string.Empty;

    // Two properties of Identity, here again only for their mark
    [Secret]
    public override string? PasswordHash { get; set; }

    [Secret]
    public override string? SecurityStamp { get; set; }

    public int? EmployeeId { get; set; }

    public int? DisciplineId { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTime CreatedDate { get; set; } = Clock.Now;

    public DateTime? LastLoginDate { get; set; }

    // a user made with a default password (such as one made from an employee) must change it at the first sign-in
    public bool MustChangePassword { get; set; } = false;

    /// <summary>When the temporary password of an administrator reset ends (UTC). It counts only together with MustChangePassword; after it a sign-in with that
    /// password is refused and another administrator must reset again. null: no temporary password, or it was changed.</summary>
    public DateTime? TemporaryPasswordExpiresAt { get; set; }

    /// <summary>After an administrator reset the passkeys and the authenticator key are gone and the user must set up MFA again. The sign-in with MFA enforces
    /// that; until then this flag only keeps the state.</summary>
    public bool MfaEnrollmentRequired { get; set; }

    /// <summary>The language the user reads the program in (<c>fa</c>, <c>en</c>), kept at each sign-in and each change: what is written for them while they
    /// are away is in it. null: not known yet.</summary>
    [MaxLength(5)]
    public string? Language { get; set; }
}
