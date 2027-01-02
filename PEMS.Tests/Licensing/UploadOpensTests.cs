using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using PEMS.Licensing.Evaluation;
using PEMS.Licensing.Formats;
using PEMS.Web.Licensing;
using PEMS.Web.Services;

namespace PEMS.Tests.Licensing;

/// <summary>SCRUM-1580: with checking on, an uploaded licence opens the program with the next request, without a new start.</summary>
public sealed class UploadOpensTests : IDisposable
{
    private readonly VendorSide _vendor = new();
    private readonly CustomerInstall _install;
    private readonly LicenseStateHolder _state = new();
    private readonly LicenceChecker _checker;
    private readonly LicencePageService _page;

    public UploadOpensTests()
    {
        _install = new CustomerInstall(_vendor.Trusted);
        _checker = new LicenceChecker(_install.Manager, _state);
        _page = new LicencePageService(_install.Manager, _checker);
    }

    public void Dispose()
    {
        _install.Dispose();
        _vendor.Dispose();
    }

    private async Task<bool> PassesAsync()
    {
        var http = new DefaultHttpContext();
        (http.Request.Method, http.Request.Path, http.Response.Body) = ("POST", "/a/anything", new MemoryStream());
        var passed = false;
        await new LicenseGateMiddleware(_ => { passed = true; return Task.CompletedTask; }).InvokeAsync(http, _state);
        return passed;
    }

    [Fact]
    public async Task Blocked_then_uploaded_then_open_and_a_refused_file_changes_nothing()
    {
        await new LicenseStartupService(_install.Manager, _checker, NullLogger<LicenseStartupService>.Instance).StartAsync(default);
        Assert.Equal(LicenseState.ActivationRequired, _state.Current.State);
        Assert.False(await PassesAsync());

        var request = await _page.CreateRequestAsync(RequestTypes.Activation, "CUST-0001", "ORD-0001", null);
        var licence = _vendor.Issue(Encoding.UTF8.GetString(request.Bytes!));
        Assert.True((await _page.ApplyAsync(Encoding.UTF8.GetBytes(licence))).Success);
        Assert.True(await PassesAsync());

        var used = _state.Current;
        Assert.False((await _page.ApplyAsync("not a licence"u8.ToArray())).Success);
        Assert.Same(used, _state.Current);
        Assert.Equal(LicenseState.Active, (await _checker.CheckAsync(PEMS.Licensing.CheckReason.Periodic)).State);
    }
}
