using PEMS.Application.Interfaces;

namespace PEMS.Web.Security;

/// <summary>The older name of <see cref="ICurrentUserService"/> for the engine files that still ask for it; it goes with the last of them (SCRUM-1473).</summary>
public class CurrentUserContext(ICurrentUserService user) : ICurrentUserContext
{
    public int? UserId => user.UserId;
    public int? EmployeeId => user.EmployeeId;
    public IReadOnlyList<string> Roles => user.Roles;
}
