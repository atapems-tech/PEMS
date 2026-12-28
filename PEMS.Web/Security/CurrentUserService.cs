using System.Security.Claims;
using PEMS.Persistence.Context;

namespace PEMS.Web.Security;

public class CurrentUserService : ICurrentUserService
{
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly PEMSDbContext _context;
    private bool _employeeIdRead;
    private int? _employeeId;


    public CurrentUserService(IHttpContextAccessor httpContextAccessor, PEMSDbContext context)
    {
        _httpContextAccessor = httpContextAccessor;
        _context = context;
    }


    private ClaimsPrincipal? User => _httpContextAccessor.HttpContext?.User;


    public bool IsAuthenticated =>
        User?.Identity?.IsAuthenticated ?? false;


    public int? UserId
    {
        get
        {
            var value = User?.FindFirstValue(ClaimTypes.NameIdentifier);

            return int.TryParse(value, out var id) ? id : null;
        }
    }


    public int? EmployeeId
    {
        get
        {
            if (_employeeIdRead) return _employeeId;
            _employeeIdRead = true;
            if (UserId is { } id) _employeeId = _context.Users.Where(u => u.Id == id).Select(u => u.EmployeeId).FirstOrDefault();
            return _employeeId;
        }
    }


    public string? UserName =>
        User?.Identity?.Name;


    public string? FullName =>
        User?.FindFirstValue("FullName") ?? UserName;


    public IReadOnlyList<string> Roles =>
        User?.FindAll(ClaimTypes.Role)
            .Select(x => x.Value)
            .ToList()
        ?? new List<string>();
}
