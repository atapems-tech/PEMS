using Microsoft.Extensions.Configuration;
using PEMS.Web.Configuration;
using PEMS.Web.Controllers;

namespace PEMS.Tests.Deployment;

/// <summary>SCRUM-188: what a person sets on the page or in the installer lies in the data folder and is what the next start reads.</summary>
public sealed class OwnSettingsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "pems-own-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private ConfigurationManager Started()
    {
        var configuration = new ConfigurationManager();
        configuration[DataFolders.Setting] = _root;
        configuration.AddPemsEnvFiles("Production", _root);
        return configuration;
    }

    [Fact]
    public void The_next_start_reads_what_was_given_and_keeps_the_rest()
    {
        var folders = new DataFolders(_root);
        Directory.CreateDirectory(folders.Settings!);
        File.WriteAllText(Path.Combine(folders.Settings!, "production.env"), "Email__Host=old\nEmail__Port=25\n");   // a file of a moved installation, later by name
        var own = new OwnSettings(folders, Started());
        Assert.False(own.Waits);

        own.Keep(new Dictionary<string, string> { ["Email:Host"] = "mail.example.com", ["Email:FromName"] = " 'PEMS' " }, new Dictionary<string, string> { ["Email:Password"] = "a=b #c" });
        own.Keep(new Dictionary<string, string> { ["Email:FromName"] = "'PEMS'" }, new Dictionary<string, string>());

        Assert.True(own.Waits);
        var next = Started();
        Assert.Equal(("mail.example.com", "25", "'PEMS'", "a=b #c"), (next["Email:Host"], next["Email:Port"], next["Email:FromName"], next["Email:Password"]));
        Assert.DoesNotContain(Directory.GetFiles(folders.Settings!), f => File.ReadAllText(f).Contains("a=b #c"));
        Assert.False(new OwnSettings(folders, next).Waits);
    }

    [Fact]
    public void A_value_of_two_lines_is_refused_so_it_cannot_name_another_setting()
        => Assert.Throws<ArgumentException>(() => new OwnSettings(new DataFolders(_root), Started())
            .Keep(new Dictionary<string, string> { ["Email:Host"] = "x\nLicensing__Enforce=false" }, new Dictionary<string, string>()));

    [Theory]
    [InlineData("https://pems.example.com", true)]
    [InlineData(" http://server:5080/ ", true)]
    [InlineData("pems.example.com", false)]
    [InlineData("https://pems.example.com/app", false)]
    [InlineData("ftp://pems.example.com", false)]
    [InlineData(null, false)]
    public void The_address_is_one_a_browser_opens(string? typed, bool good) => Assert.Equal(good, ServerSettingsController.AddressOf(typed) is not null);
}
