extern alias VendorTool;
using PEMS.Licensing.Crypto;
using VendorTool::PemsVendorTool.Core;

namespace PEMS.Tests.Licensing;

/// <summary>SCRUM-1589: the key of the test environment is a developer's one, made once.</summary>
public sealed class UpdateTestCommandTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("pems-update-test-").FullName;
    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void The_key_is_made_once_and_only_a_development_build_may_trust_it()
    {
        Assert.Equal(0, UpdateTestCommand.Run(["keys", _folder], TextWriter.Null));
        var trusted = File.ReadAllText(Path.Combine(_folder, TrustedKeySet.DeveloperFile));
        Assert.Contains("\"dev-test\"", trusted);
        Assert.NotNull(Assert.Single(new VendorKeyStore(_folder).List()));   // the pages of a vendor tool with this folder sign licences with the same key
        Assert.Equal(0, UpdateTestCommand.Run(["keys", _folder], TextWriter.Null));
        Assert.Equal(trusted, File.ReadAllText(Path.Combine(_folder, TrustedKeySet.DeveloperFile)));
        Assert.Equal(1, UpdateTestCommand.Run([], TextWriter.Null));
    }
}
