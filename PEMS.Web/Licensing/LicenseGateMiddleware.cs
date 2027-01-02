using PEMS.Licensing.Evaluation;
using PEMS.Persistence.Identity;
using PEMS.Web.Api;
using PEMS.Web.Security;

namespace PEMS.Web.Licensing;

/// <summary>Verification point V2 (design 7.1): decides each request from the state that is known, with no I/O. Without a usable licence only
/// <see cref="LicenceFreeSurfaces"/> answer; in the state Restricted everything can be read and exported and nothing is written. A browser is led to the
/// licence page when its user may open it, else it is told whom to ask; a program gets a problem body.</summary>
public sealed class LicenseGateMiddleware(RequestDelegate next)
{
    public const string LicencePage = "/p/license";

    public Task InvokeAsync(HttpContext context, LicenseStateHolder state, FirstRun firstRun)
    {
        var status = state.Current;
        return status.WritesAllowed || LicenceFreeSurfaces.IsFree(context.Request.Path.Value, firstRun.Now is not null)
            || status.State == LicenseState.Restricted && OnlyReads(context.Request) ? next(context) : RefuseAsync(context, status.State);
    }

    /// <summary>A stored action or form decides for itself (<c>ActionExecutor</c>): an export passes, a change is refused in the page.</summary>
    private static bool OnlyReads(HttpRequest request)
        => HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method) || request.Path.StartsWithSegments("/a") || request.Path.StartsWithSegments("/f");

    private static Task RefuseAsync(HttpContext context, LicenseState state)
    {
        if (!context.Request.Headers.Accept.ToString().Contains("text/html", StringComparison.OrdinalIgnoreCase))
        {
            var problem = ApiProblem.Licence(state.ToString());
            context.Response.StatusCode = problem.StatusCode!.Value;
            return context.Response.WriteAsJsonAsync(problem.Value, problem.Value!.GetType(), options: null, ApiProblem.ContentType, context.RequestAborted);
        }
        if (context.User.Identity?.IsAuthenticated == true && !context.User.IsInRole(SystemRoles.SystemAdmin))
            context.Response.StatusCode = StatusCodes.Status402PaymentRequired;   // the status page says whom to ask
        else context.Response.Redirect(context.Request.PathBase + LicencePage);
        return Task.CompletedTask;
    }
}
