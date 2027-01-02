using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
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
    private FirstRun Started(bool dataFolder = true) => new(new DataFolders(dataFolder ? _folder : null), new Env(_folder), NullLogger<FirstRun>.Instance);

    [Theory]
    [InlineData(true, FirstRunStep.Settings)]
    [InlineData(false, FirstRunStep.Finish)]   // no place to keep settings in
    public void The_steps_go_on_after_a_new_start_and_end(bool dataFolder, FirstRunStep first)
    {
        Assert.Null(Started(dataFolder).Now);

        Started(dataFolder).Begins();
        var run = Started(dataFolder);
        Assert.Equal(first, run.Now);
        run.GoesOn(first);
        run.GoesOn(first);   // a second click
        while (Started(dataFolder).Now is { } step) Started(dataFolder).GoesOn(step);
        Assert.Empty(Directory.GetFiles(_folder, "*", SearchOption.AllDirectories));
    }
}
