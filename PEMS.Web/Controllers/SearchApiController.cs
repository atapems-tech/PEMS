using Microsoft.AspNetCore.Mvc;
using PEMS.Application.Interfaces;
using PEMS.Web.Navigation;

namespace PEMS.Web.Controllers;

/// <summary>The one JSON endpoint of the global search, for every autocomplete, with the parameter type; no other controller makes its own.
/// GlobalSearchController is something else: the full page of results (/GlobalSearch?q=…).</summary>
public class SearchApiController : Controller
{
    private readonly IGlobalSearchService _searchService;
    private readonly CommandPaletteService _palette;

    public SearchApiController(IGlobalSearchService searchService, CommandPaletteService palette)
    {
        _searchService = searchService;
        _palette = palette;
    }

    // SCRUM-64 command palette: records of every module the user may open (access rule + row scope), max 5 per type.
    // GET /SearchApi/Palette?q=PI
    [HttpGet]
    public async Task<IActionResult> Palette(string? q, CancellationToken ct) =>
        Json(new { groups = await _palette.SearchAsync(q, 5, ct) });

    // SCRUM-64: the actions the user may run (each checked against the rule of its page), theme and language switches.
    // GET /SearchApi/PaletteActions?returnUrl=/current/page
    [HttpGet]
    public async Task<IActionResult> PaletteActions(string? returnUrl) =>
        Json(new { items = await _palette.ActionsAsync(Url, returnUrl, CommandPaletteService.ThemeOf(Request)) });

    // GET /SearchApi?type=Equipment&q=PI&page=1&pageSize=20&projectId=
    [HttpGet]
    public async Task<IActionResult> Index(string type, string q, int page = 1, int pageSize = 20, int? projectId = null)
    {
        if (string.IsNullOrWhiteSpace(type) || string.IsNullOrWhiteSpace(q))
            return Json(new { entityType = type, query = q, page, pageSize, totalCount = 0, hasMore = false, items = Array.Empty<object>() });

        try
        {
            var result = await _searchService.SearchAsync(type, q, page, pageSize, projectId);
            return Json(result);
        }
        catch (InvalidOperationException ex)
        {
            // نوع موجودیت ثبت‌نشده - طبق اصل "بدون شکست خاموش"، خطای صریح ۴۰۰ برمی‌گردد
            return BadRequest(new { error = ex.Message });
        }
    }

    // GET /SearchApi/Entities - فهرست تمام موجودیت‌های ثبت‌شده (برای تست/مستندسازی/UI انتخاب دامنه)
    [HttpGet]
    public async Task<IActionResult> Entities(CancellationToken ct) => Json(await _searchService.TypesAsync(ct));
}
