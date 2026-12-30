using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PEMS.Web.Navigation;
using PEMS.Web.Security;

namespace PEMS.Web.Controllers;

/// <summary>The counters of the sidebar (JSON). The user comes only from the cookie, never from a parameter. A counter of a module is computed only for who has
/// its permission (NavigationBadgeService); an unknown key is ignored.</summary>
[Authorize]
public class NavigationBadgeController : Controller
{
    private const int MaxKeys = 20;
    private readonly NavigationBadgeService _badges;
    private readonly ICurrentUserService _user;

    public NavigationBadgeController(NavigationBadgeService badges, ICurrentUserService user)
    {
        _badges = badges;
        _user = user;
    }

    [HttpGet]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Counts([FromQuery] string[]? keys)
    {
        var wanted = (keys ?? Array.Empty<string>()).Where(k => NavigationBadges.Find(k) != null).Distinct().Take(MaxKeys);
        var counts = await _badges.GetCountsAsync(wanted, _user.UserId, _user.EmployeeId, _user.Roles);
        return Json(counts);
    }
}
