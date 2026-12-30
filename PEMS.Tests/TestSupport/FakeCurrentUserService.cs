using PEMS.Web.Security;

namespace PEMS.Tests.TestSupport;

/// <summary>
/// A simple ICurrentUserService for tests of controllers that ask for a right.
/// </summary>
public class FakeCurrentUserService : ICurrentUserService
{
    public int? UserId { get; set; }
    public int? EmployeeId { get; set; }
    public string? UserName { get; set; }
    public string? FullName { get; set; }
    public bool IsAuthenticated { get; set; } = true;
    public IReadOnlyList<string> Roles { get; set; } = new List<string>();
}
