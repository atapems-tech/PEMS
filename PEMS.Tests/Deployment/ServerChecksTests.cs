using System.Net;
using System.Net.Sockets;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Configuration;
using PEMS.Application.Checks;
using PEMS.Persistence.Initialization;
using PEMS.UI.Abstractions;
using PEMS.Web.Checks;

namespace PEMS.Tests.Deployment;

/// <summary>SCRUM-187: what the checks of a server say, without a database and without changing anything.</summary>
public sealed class ServerChecksTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("pems-checks-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private sealed class Broken : IServerCheckGroup
    {
        public string Group => "server";
        public Task<IReadOnlyList<ServerCheck>> CheckAsync(CheckInput input, CancellationToken ct) => throw new InvalidDataException("no answer");
    }

    [Fact]
    public async Task A_group_that_fails_is_a_line_and_the_others_still_tell()
    {
        var input = new CheckInput(new ConfigurationBuilder().Build());
        var checks = await ServerChecks.RunAsync(input, default, [new Broken(), new FolderChecks()]);
        Assert.Equal([("unread", CheckState.Stop), ("folders.none", CheckState.Note)], checks.Select(c => (c.Key, c.State)));
    }

    [Fact]
    public void Before_the_installation_the_shipped_settings_are_read_and_the_answers_win()
    {
        var settings = CheckCommand.Settings(new Dictionary<string, string?> { ["OCR:TessDataPath"] = "own" });
        Assert.Equal(("own", "fas+eng"), (settings["OCR:TessDataPath"], settings["OCR:Languages"]));
    }

    [Fact]
    public void A_folder_is_judged_and_not_made()
    {
        var groups = new FolderChecks();
        var missing = Path.Combine(_folder, "data");
        Assert.Equal(CheckState.Good, Assert.Single(groups.Of(missing)).State);
        Assert.False(Directory.Exists(missing));
        Assert.Equal("folders.write", Assert.Single(groups.Of(_folder)).Key);
        Assert.Empty(Directory.EnumerateFileSystemEntries(_folder));
        Assert.Equal(CheckState.Stop, Assert.Single(groups.Of("data")).State);
    }

    [Fact]
    public void A_port_in_use_stops_and_the_addresses_come_from_the_settings()
    {
        using var taken = new TcpListener(IPAddress.Any, 0) { ExclusiveAddressUse = true };
        taken.Start();
        var port = ((IPEndPoint)taken.LocalEndpoint).Port;
        Assert.Equal(CheckState.Stop, new NetworkChecks().Port($"http://*:{port}").State);

        var settings = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["urls"] = "https://*:443;http://*:80" }).Build();
        Assert.Equal(["https://*:443", "http://*:80"], NetworkChecks.Addresses(settings));
    }

    [Theory]
    [InlineData(-1, CheckState.Stop)]
    [InlineData(10, CheckState.Note)]
    [InlineData(90, CheckState.Good)]
    public void A_certificate_is_told_before_it_ends(int days, CheckState expected)
        => Assert.Equal(expected, new NetworkChecks().Until(new DateTime(2030, 1, 1).AddDays(days), new DateTime(2030, 1, 1)).State);

    [Theory]
    [InlineData("http://localhost:5000", CheckState.Good)]
    [InlineData("http://pems.example.com", CheckState.Stop)]
    [InlineData("", CheckState.Stop)]
    public async Task The_address_of_the_users_needs_https(string address, CheckState expected)
        => Assert.Equal(expected, (await new NetworkChecks().AddressAsync(address, default)).State);

    [Fact]
    public void Clocks_and_space_have_their_borders()
    {
        var here = new DateTimeOffset(2030, 1, 1, 12, 0, 0, TimeSpan.Zero);
        var checks = new TimeChecks().Compare(here, here.AddSeconds(60).ToOffset(TimeSpan.FromHours(1)));
        Assert.Equal([CheckState.Note, CheckState.Note], checks.Select(c => c.State));
        Assert.Equal(CheckState.Stop, new TimeChecks().Compare(here, here.AddMinutes(10))[0].State);
        Assert.Equal(CheckState.Stop, MachineChecks.Space("server", "space.data", "D:", 10, 20).State);
        Assert.Equal(CheckState.Note, MachineChecks.Space("server", "space.data", "D:", null, 20).State);

        var facts = new DatabaseFacts { Database = "pems", Version = new Version(16, 0), Edition = "", Machine = "db-server", DataPath = "D:", SizeMb = 3000 };
        var away = new DatabaseServerChecks().Space(facts, "this-server");
        Assert.Equal(CheckState.Note, away.State);
        Assert.Contains("6000", away.ToDo!.ToString());
    }

    [Fact]
    public async Task The_command_gives_json_in_both_languages_and_tells_by_its_code_whether_something_stops()
    {
        var answers = Path.Combine(_folder, "answers.env");
        File.WriteAllText(answers, "ConnectionStrings__PEMSConnection=\nData__Directory=relative\nurls=http://*:0\nOllama__Url=\n");
        using var written = new StringWriter();
        Assert.Equal(CheckCommand.Stops, await CheckCommand.RunAsync(["check", "--json", answers], written));
        var json = JsonNode.Parse(written.ToString())!;
        Assert.Equal("stop", (string?)json["state"]);
        var folder = json["checks"]!.AsArray().Single(c => (string?)c!["key"] == "folders.path")!;
        Assert.Contains("full path", (string?)folder["found"]!["en"]);
        Assert.Contains("درایو", (string?)folder["toDo"]!["fa"]);

        Assert.Equal(CheckCommand.NotUnderstood, await CheckCommand.RunAsync(["check", Path.Combine(_folder, "none.env")], TextWriter.Null));
    }

    [Fact]
    public void Every_text_of_what_is_not_good_says_what_to_do()
    {
        var keys = DefaultTexts.Keys.Where(k => k.StartsWith(ServerCheck.Prefix, StringComparison.Ordinal)).ToHashSet();
        Assert.Empty(keys.Where(k => k.EndsWith(".stop", StringComparison.Ordinal) || k.EndsWith(".note", StringComparison.Ordinal)).Where(k => !keys.Contains(k + ".do")));
        foreach (var group in ServerChecks.Groups) Assert.Contains($"{ServerCheck.Prefix}group.{group.Group}", keys);
    }
}
