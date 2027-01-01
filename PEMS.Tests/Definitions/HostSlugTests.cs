using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using PEMS.Web.Api.V1;
using PEMS.Web.Controllers;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-767: the slug of a host comes from the address and from nowhere else. A parameter without a source takes a posted field of its name before the address, so the 17 shipped forms
/// with a field "key" (the definition editor, task spaces and sprints, KPI targets) were sent to the form that the value names.
/// </summary>
public class HostSlugTests
{
    public static TheoryData<Type> Hosts => [typeof(PageHostController), typeof(FormHostController), typeof(FormOptionsController), typeof(PageOptionsController), typeof(ActionHostController), typeof(DataHostController), typeof(FileHostController), typeof(ModelApiController)];

    [Theory]
    [MemberData(nameof(Hosts))]
    public void Every_slug_of_a_host_is_read_from_the_address_only(Type host)
    {
        var actions = host.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly).Where(m => m.ReturnType == typeof(Task<IActionResult>)).ToList();
        Assert.NotEmpty(actions);
        var prefix = host.GetCustomAttribute<RouteAttribute>()!.Template;
        foreach (var action in actions)
        {
            var templates = action.GetCustomAttributes<HttpMethodAttribute>().Select(a => a.Template ?? "").Append(prefix);
            var slugs = templates.SelectMany(t => Regex.Matches(t, "{(\\w+)[^}?]*}").Select(m => m.Groups[1].Value)).ToHashSet(StringComparer.Ordinal);   // an optional {id?} is a value, no slug
            foreach (var parameter in action.GetParameters().Where(p => slugs.Contains(p.Name!)))
                Assert.True(parameter.GetCustomAttribute<FromRouteAttribute>() is not null, $"{host.Name}.{action.Name}: \"{parameter.Name}\" is in the address, but a posted field of that name wins. Add [FromRoute].");
        }
    }
}
