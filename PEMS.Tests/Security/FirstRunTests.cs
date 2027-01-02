using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using PEMS.Licensing;
using PEMS.Web.Configuration;
using PEMS.Web.Security;

namespace PEMS.Tests.Security;

/// <summary>SCRUM-129: the steps of a new installation go on where they stopped, and an installation in use never sees them.</summary>
public sealed class FirstRunTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "pems-first-run-" + Guid.NewGuid().ToString("N"));

    private sealed class Env(string root) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Production";
        public string ApplicationName { get; set; } = "PEMS.Tests";
        public string ContentRootPath { get; set; } = root;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    /// <summary>The setup as a new start of the program finds it.</summary>
    private FirstRun Started(bool licence) => new(new DataFolders(_folder), new Env(_folder),
        new LicensingSettings(licence, _folder, 6, 24, 5, 30, 72, "/host/etc/machine-id", "1.0.0", "2026-10-31"), NullLogger<FirstRun>.Instance);

    [Fact]
    public void The_steps_go_on_after_a_new_start_and_end()
    {
        Assert.Null(Started(licence: true).Now);

        Started(licence: true).Begins();
        var run = Started(licence: true);
        Assert.Equal(FirstRunStep.Licence, run.Now);
        run.GoesOn(FirstRunStep.Licence);
        run.GoesOn(FirstRunStep.Licence);   // a second click
        while (Started(licence: true).Now is { } step) Started(licence: true).GoesOn(step);
        Assert.Empty(Directory.GetFiles(_folder, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public void A_licence_that_is_not_checked_is_no_step()
    {
        var run = Started(licence: false);
        run.Begins();
        Assert.DoesNotContain(FirstRunStep.Licence, run.Steps);
        Assert.NotEqual(FirstRunStep.Licence, run.Now);
        Assert.NotNull(run.Now);
    }
}
