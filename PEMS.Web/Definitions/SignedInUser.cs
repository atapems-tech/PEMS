using PEMS.Application.Interfaces;

namespace PEMS.Web.Definitions;

/// <summary>Who is signed in, resolved on the server only, never from the address: the employee linked to the user account, the user name and the application
/// user id.</summary>
public sealed record SignedInUser(int? EmployeeId, string? Name, int? Id = null)
{
    /// <summary>The signed-in user of the request the <paramref name="services"/> belong to; <paramref name="userName"/> is the request's user name.
    /// <see cref="Id"/> is the application user id.</summary>
    public static SignedInUser From(IServiceProvider services, string? userName)
    {
        var current = services.GetService(typeof(ICurrentUserContext)) as ICurrentUserContext;
        return new(current?.EmployeeId, string.IsNullOrEmpty(userName) ? null : userName, current?.UserId);
    }
}
