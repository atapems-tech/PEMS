using System.Text.RegularExpressions;
using System.Xml.Linq;
using PEMS.Shared.Configuration;
using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Deployment;

/// <summary>One product version and one build date, written into the program by the build (SCRUM-1579).</summary>
public partial class ProductBuildTests
{
    private static readonly string Root = SupportedReleases.RepoRoot();

    [Fact]
    public void The_program_carries_the_version_of_the_repository_with_commit_and_date()
    {
        var written = XDocument.Load(Path.Combine(Root, "Directory.Build.props")).Descendants("Version").Single().Value;
        var build = ProductBuild.Of(typeof(PEMS.Web.Services.DefinitionPackages).Assembly);

        Assert.Equal(new Version(written), build.Version);
        Assert.NotNull(build.BuildDate);
        Assert.Matches("^[0-9a-f]{40}$", build.Commit);
    }

    [Fact]
    public void Only_the_script_of_a_release_builds_a_program_that_always_checks_its_licence()
    {
        Assert.False(ProductBuild.Of(typeof(PEMS.Web.Services.DefinitionPackages).Assembly).IsRelease);
        string Text(params string[] path) => File.ReadAllText(Path.Combine([Root, .. path]));
        Assert.Contains("-p:PemsRelease=true", Text("tools", "release", "Release.ps1"));
        Assert.DoesNotContain("PemsRelease", Text(".github", "workflows", "deploy-site.yml"));
        // and only there the key of a developer is left out, with the code that reads it
        Assert.Equal(2, Text("PEMS.Licensing", "PEMS.Licensing.csproj").Split("'$(PemsRelease)' != 'true'").Length - 1);
    }

    [Theory]
    [InlineData("typeof(X).Assembly.GetName().Version", true)]
    [InlineData("File.GetLastWriteTimeUtc(assembly.Location)", true)]
    [InlineData("AssemblyInformationalVersionAttribute", true)]
    [InlineData("File.GetLastWriteTimeUtc(f).Ticks", false)]
    public void The_pattern_finds_another_way_to_read_them(string code, bool found) => Assert.Equal(found, AnotherWay().IsMatch(code));

    [Fact]
    public void No_other_place_reads_a_version_or_a_build_date_of_a_program()
    {
        var places = Directory.GetDirectories(Root, "PEMS.*").Where(d => !d.EndsWith("Tests", StringComparison.Ordinal)).Append(Path.Combine(Root, "tools"))
            .SelectMany(d => Directory.EnumerateFiles(d, "*.cs", SearchOption.AllDirectories))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && Path.GetFileName(f) != "ProductBuild.cs")
            .Where(f => AnotherWay().IsMatch(File.ReadAllText(f))).Select(f => Path.GetRelativePath(Root, f));
        Assert.Empty(places);
    }

    [GeneratedRegex(@"GetName\(\)\.Version|GetLastWriteTime(Utc)?\([^)]*\.Location|InformationalVersionAttribute|FileVersionInfo")]
    private static partial Regex AnotherWay();
}
