using System.Reflection;
using Microsoft.AspNetCore.Mvc;

namespace PEMS.Tests.Security;

/// <summary>E23: every action of the program that writes (POST, PUT, DELETE, PATCH) validates the antiforgery token, by its own attribute or by the one of its controller. Who may run it is asked by the
/// definitions behind it; the sign-in is asked of every page by the filter in the start of the program.</summary>
public class CmmsEndpointSecurityTests
{
    private static bool Writes(MethodInfo m)
        => m.GetCustomAttributes().Any(a => a is HttpPostAttribute or HttpPutAttribute or HttpDeleteAttribute or HttpPatchAttribute);

    private static bool HasAntiforgery(MemberInfo m) => m.GetCustomAttributes().Any(a => a is ValidateAntiForgeryTokenAttribute or AutoValidateAntiforgeryTokenAttribute);

    [Fact]
    public void Every_action_that_writes_validates_the_antiforgery_token()
    {
        var writes = typeof(PEMS.Web.Controllers.HomeController).Assembly.GetTypes().Where(t => typeof(ControllerBase).IsAssignableFrom(t) && !t.IsAbstract)
            .SelectMany(t => t.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly).Where(Writes)).ToList();
        Assert.NotEmpty(writes);
        Assert.Empty(writes.Where(m => !HasAntiforgery(m) && !HasAntiforgery(m.DeclaringType!)).Select(m => $"{m.DeclaringType!.Name}.{m.Name}"));
    }
}
