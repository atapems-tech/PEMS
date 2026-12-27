using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Given = Microsoft.Extensions.Options.Options;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Identity;
using PEMS.Tests.Security;
using PEMS.Tests.TestSupport;
using PEMS.Web.Controllers;
using PEMS.Web.Security;

namespace PEMS.Tests.Web;

/// <summary>SCRUM-1370: the account pages are definitions; a wrong and a right post still reach the same Identity calls, with the same neutral answer for a wrong name and a wrong password.</summary>
public sealed class AccountPagesTests
{
    private const string Wrong = "Wrong@pass123";

    private sealed class SignIns(UserManager<ApplicationUser> users, IHttpContextAccessor http) : SignInManager<ApplicationUser>(users, http,
        new UserClaimsPrincipalFactory<ApplicationUser>(users, Given.Create(new IdentityOptions())), Given.Create(new IdentityOptions()), NullLogger<SignInManager<ApplicationUser>>.Instance,
        new AuthenticationSchemeProvider(Given.Create(new AuthenticationOptions())), new DefaultUserConfirmation<ApplicationUser>())
    {
        public (string User, string Password, bool Remember, bool Lockout)? Asked;
        public int Refreshed;

        public override async Task<Microsoft.AspNetCore.Identity.SignInResult> PasswordSignInAsync(string userName, string password, bool isPersistent, bool lockoutOnFailure)
        {
            Asked = (userName, password, isPersistent, lockoutOnFailure);
            return await UserManager.CheckPasswordAsync((await UserManager.FindByNameAsync(userName))!, password)
                ? Microsoft.AspNetCore.Identity.SignInResult.Success : Microsoft.AspNetCore.Identity.SignInResult.Failed;
        }

        public override Task RefreshSignInAsync(ApplicationUser user) { Refreshed++; return Task.CompletedTask; }
    }

    private sealed class Urls : IUrlHelper
    {
        public ActionContext ActionContext { get; } = new();
        public string? Action(UrlActionContext c) => "/Account/Login" + (c.Values?.GetType().GetProperty("returnUrl")?.GetValue(c.Values) is string back ? "?returnUrl=" + Uri.EscapeDataString(back) : "");
        public string? Content(string? contentPath) => contentPath;
        public bool IsLocalUrl(string? url) => !string.IsNullOrEmpty(url) && url[0] == '/' && !url.StartsWith("//");
        public string? RouteUrl(UrlRouteContext routeContext) => null;
        public string? Link(string? routeName, object? values) => null;
    }

    /// <summary>What runs after the answer is sent.</summary>
    private sealed class Sent : Microsoft.AspNetCore.Http.Features.HttpResponseFeature
    {
        private readonly List<Func<Task>> _after = [];
        public override void OnCompleted(Func<object, Task> callback, object state) => _after.Add(() => callback(state));
        public async Task CompleteAsync() { foreach (var run in _after) await run(); }
    }

    private sealed class Temp : ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();
        public void SaveTempData(HttpContext context, IDictionary<string, object> values) { }
    }

    private static (AccountController Controller, SignIns SignIns) Account(RecoveryTestWorld w, ApplicationUser? user = null)
    {
        var http = user is null ? new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity()) } : RecoveryTestWorld.SignedIn(user);
        var signIns = new SignIns(w.Users, new HttpContextAccessor { HttpContext = http });
        var controller = new AccountController(signIns, w.Users, NullLogger<AccountController>.Instance, (IWebAuthnService)null!, new RecoveryTestWorld.PassThroughLocalizer(), CodePagesRig.Pages())
        {
            ControllerContext = new ControllerContext { HttpContext = http }, Url = new Urls(), TempData = new TempDataDictionary(http, new Temp())
        };
        return (controller, signIns);
    }

    [Fact]
    public async Task The_sign_in_page_keeps_the_way_back_and_offers_both_languages()
    {
        var w = RecoveryTestWorld.Create("acc_page");
        var html = CodePagesRig.Html(await Account(w).Controller.Login("/p/tasks?tab=mine"));
        Assert.Contains("action=\"/Account/Login\"", html);
        Assert.Contains("name=\"ReturnUrl\" value=\"/p/tasks?tab=mine\"", html);
        foreach (var culture in new[] { "fa", "en" })
            Assert.Contains($"/Culture/SetCulture?culture={culture}&returnUrl=" + Uri.EscapeDataString("/Account/Login?returnUrl=" + Uri.EscapeDataString("/p/tasks?tab=mine")), html);
        foreach (var href in new[] { "/Account/ForgotPassword", "/AccountRecovery" }) Assert.Contains($"href=\"{href}\"", html);
    }

    [Theory]
    [InlineData("https", true)]
    [InlineData("http", false)]
    public async Task The_sign_in_page_says_secure_connection_only_on_one(string scheme, bool said)
    {
        var controller = Account(RecoveryTestWorld.Create("acc_secure")).Controller;
        controller.Request.Scheme = scheme;
        var html = CodePagesRig.Html(await CodePagesRig.In("en", () => controller.Login()));
        Assert.Equal(said, html.Contains("Encrypted Connection", StringComparison.Ordinal));
        Assert.Contains("System Support", html);
    }

    [Fact]
    public async Task The_current_user_knows_the_employee_of_the_account()
    {
        var w = RecoveryTestWorld.Create("acc_employee");
        var user = await w.AddUser("worker", admin: false);
        user.EmployeeId = 41;
        await w.Ctx.SaveChangesAsync();
        Assert.Equal(41, new CurrentUserService(new HttpContextAccessor { HttpContext = RecoveryTestWorld.SignedIn(user) }, w.Ctx).EmployeeId);
        Assert.Null(new CurrentUserService(new HttpContextAccessor { HttpContext = new DefaultHttpContext() }, w.Ctx).EmployeeId);
    }

    [Fact]
    public async Task A_wrong_name_and_a_wrong_password_get_the_same_answer_without_the_password()
    {
        var w = RecoveryTestWorld.Create("acc_wrong");
        await w.AddUser("worker", false);
        var answers = new List<string>();
        foreach (var name in new[] { "worker", "nobody" })
        {
            var html = CodePagesRig.Html(await Account(w).Controller.Login(CodePagesRig.Post(("UserName", name), ("Password", Wrong), ("RememberMe", "true"))));
            Assert.DoesNotContain(Wrong, html);
            Assert.Contains($"value=\"{name}\"", html);
            Assert.Contains("Login_Err_Invalid", html);
            answers.Add(html.Replace(name, "X"));
        }
        Assert.Equal(answers[0], answers[1]);
    }

    [Fact]
    public async Task An_empty_post_asks_for_both_values_and_signs_nobody_in()
    {
        var (controller, signIns) = Account(RecoveryTestWorld.Create("acc_empty"));
        var html = CodePagesRig.Html(await CodePagesRig.In("en", () => controller.Login(CodePagesRig.Post())));
        Assert.Contains("Username is required.", html);
        Assert.Contains("Password is required.", html);
        Assert.Null(signIns.Asked);
    }

    [Theory]
    [InlineData("/p/tasks", true)]
    [InlineData("https://evil.example/", false)]
    [InlineData("//evil.example/", false)]
    public async Task A_right_post_signs_in_with_lockout_counting_and_goes_back_only_inside_this_site(string back, bool followed)
    {
        var w = RecoveryTestWorld.Create("acc_right");
        await w.AddUser("worker", false);
        var (controller, signIns) = Account(w);
        var answer = await controller.Login(CodePagesRig.Post(("UserName", " worker "), ("Password", RecoveryTestWorld.OldPassword), ("RememberMe", "true"), ("ReturnUrl", back)));
        Assert.Equal(("worker", RecoveryTestWorld.OldPassword, true, true), signIns.Asked);
        if (followed) Assert.Equal(back, Assert.IsType<RedirectResult>(answer).Url);
        else Assert.Equal("Home", Assert.IsType<RedirectToActionResult>(answer).ControllerName);
    }

    [Fact]
    public async Task A_new_password_is_set_only_with_the_right_current_one_and_none_comes_back()
    {
        var w = RecoveryTestWorld.Create("acc_change");
        var user = await w.AddUser("worker", false);
        var (controller, signIns) = Account(w, user);
        var refused = CodePagesRig.Html(await controller.ChangePassword(CodePagesRig.Post(("CurrentPassword", Wrong), ("NewPassword", RecoveryTestWorld.NewPassword), ("ConfirmPassword", RecoveryTestWorld.NewPassword))));
        Assert.DoesNotContain(Wrong, refused);
        Assert.DoesNotContain(RecoveryTestWorld.NewPassword, refused);
        Assert.Contains("pems-form__errors", refused);
        Assert.Equal(0, signIns.Refreshed);

        (controller, signIns) = Account(w, user);
        Assert.IsType<RedirectToActionResult>(await controller.ChangePassword(CodePagesRig.Post(("CurrentPassword", RecoveryTestWorld.OldPassword), ("NewPassword", RecoveryTestWorld.NewPassword), ("ConfirmPassword", RecoveryTestWorld.NewPassword))));
        Assert.Equal(1, signIns.Refreshed);
        Assert.True(await w.Users.CheckPasswordAsync((await w.Users.FindByIdAsync(user.Id.ToString()))!, RecoveryTestWorld.NewPassword));
    }

    [Fact]
    public async Task Forgot_password_gives_one_neutral_answer_whatever_is_sent()
    {
        var w = RecoveryTestWorld.Create("acc_forgot");
        var admin = await w.AddUser("admin", true);
        await w.AddUser("worker", false);
        var answers = new List<string>();
        foreach (var email in new[] { "worker@t.local", "nobody@t.local", "" })
        {
            var controller = Account(w).Controller;
            var sent = new Sent();
            controller.HttpContext.Features.Set<Microsoft.AspNetCore.Http.Features.IHttpResponseFeature>(sent);
            answers.Add(CodePagesRig.Html(await controller.ForgotPassword(CodePagesRig.Post(("Email", email)), w.Events)));
            await sent.CompleteAsync();
        }
        Assert.Single(answers.Distinct());
        // SCRUM-1417: what the page says is true: the administrator is told, for the account that exists
        var told = Assert.Single(w.Notes.Sent);
        Assert.Equal((admin.Id, "/p/users"), (told.UserId, told.Link));
        Assert.Contains("worker", told.Message);
        Assert.DoesNotContain("<form", answers[0]);
        var asked = CodePagesRig.Html(await Account(w).Controller.ForgotPassword());
        Assert.Contains("<form", asked);
        Assert.Contains("type=\"email\"", asked);   // the browser checks the shape of the address
    }

    [Fact]
    public async Task The_access_denied_page_shows_the_reason_it_was_given_as_plain_text()
    {
        var w = RecoveryTestWorld.Create("acc_denied");
        Assert.DoesNotContain("role=\"alert\"", CodePagesRig.Html(await Account(w).Controller.AccessDenied()));
        var controller = Account(w).Controller;
        controller.TempData["Error"] = "Only the <b>owner</b> may open {{params.reason}}";
        var html = CodePagesRig.Markup(await controller.AccessDenied());
        Assert.Contains("Only the &lt;b&gt;owner&lt;/b&gt; may open", html);
        Assert.DoesNotContain("<b>owner</b>", html);
    }

    [Theory]
    [InlineData(typeof(AccountController), nameof(AccountController.Login))]
    [InlineData(typeof(AccountController), nameof(AccountController.ChangePassword))]
    [InlineData(typeof(AccountController), nameof(AccountController.ForgotPassword))]
    [InlineData(typeof(AccountRecoveryController), "Index")]
    [InlineData(typeof(RecoveryCodesController), "Generate")]
    [InlineData(typeof(BreakGlassController), "Index")]
    public void Every_post_checks_the_antiforgery_token(Type controller, string action)
    {
        var post = controller.GetMethods().Single(m => m.Name == action && m.IsDefined(typeof(HttpPostAttribute), false));
        Assert.True(post.IsDefined(typeof(ValidateAntiForgeryTokenAttribute), false));
    }

    [Fact]
    public void The_same_actions_are_open_without_signing_in_as_before()
    {
        var open = typeof(AccountController).GetMethods().Where(m => m.IsDefined(typeof(AllowAnonymousAttribute), false)).Select(m => m.Name).Distinct().Order(StringComparer.Ordinal);
        Assert.Equal(["AccessDenied", "ForgotPassword", "Login", "Logout"], open);
        Assert.False(typeof(AccountController).IsDefined(typeof(AllowAnonymousAttribute), false));
        Assert.True(typeof(RecoveryCodesController).IsDefined(typeof(AuthorizeAttribute), false));
    }
}
