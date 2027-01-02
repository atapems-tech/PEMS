using System.Globalization;
using System.Security.Cryptography;
using PEMS.Domain.Common;
using PEMS.Shared.Configuration;
using PEMS.Shared.Updates;
using PEMS.UI;
using PEMS.UI.Abstractions;
using PEMS.Web.Configuration;

namespace PEMS.Web.Installing;

/// <summary>Installs, repairs and removes one installation. The program lies in <c>versions\{version}</c> of the program folder; everything else lies in the
/// data folder. A step that fails takes back the steps before it. The data folder and the database are never deleted.</summary>
public sealed class Installation(InstallAnswers answers, IMachine machine, InstallLog log, string source, Version version)
{
    public const string InstanceVariable = "PEMS_INSTANCE", TestVariable = "PEMS_TEST";

    /// <summary>The name of the settings that are shipped with the program (env/production.env).</summary>
    public const string Settings = "production";

    private static readonly TimeSpan ReadyTime = TimeSpan.FromMinutes(20), WaitingTime = TimeSpan.FromMinutes(2), Quiet = TimeSpan.FromSeconds(15);
    private const int Stops = 5;

    private readonly DataFolders _data = new(answers.DataFolder);
    private bool _placed;   // the folder of the version is no longer the one that was there

    public TimeSpan Look { get; init; } = TimeSpan.FromSeconds(2);

    public static string AccountOf(string service) => $@"NT SERVICE\{service}";

    public string VersionFolder => Path.Combine(answers.ProgramFolder, InstalledNames.Versions, version.ToString());
    private string Record => Path.Combine(answers.ProgramFolder, InstalledNames.Record);
    private string Updater => InstalledNames.UpdaterOf(answers.Instance);
    private string Kept => VersionFolder + ".old";
    private string Rule => answers.Instance + " web server";

    /// <summary>A part of the work: what it is, and how it is taken back.</summary>
    private sealed record Step(TranslatableText What, Func<Task> Work, Func<Task>? Undo = null);

    public Task InstallAsync(CancellationToken ct)
    {
        if (machine.HasService(answers.Instance)) throw new InstallStop("install.fault.service", answers.Instance);
        if (machine.Installed().Select(InCommon).FirstOrDefault(what => what is not null) is { } common) throw new InstallStop(common);
        var before = Files().ToDictionary(f => f, f => File.Exists(f) ? File.ReadAllBytes(f) : null);
        List<Step> steps =
        [
            new(Text("copy", VersionFolder), CopyProgram, TakeProgramBack),
            new(Text("service", answers.Instance), () => MakeServiceAsync(ct), () => machine.DeleteServiceAsync(answers.Instance)),
            new(Text("data", _data.Root), MakeData),
            new(Text("settings"), WriteSettings, () => Restore(before)),
        ];
        if (answers.ServiceSignsIn)
            steps.Add(new(Text("database", answers.DatabaseName, answers.DatabaseServer),
                () => machine.OpenDatabaseAsync(answers.ConnectionString, AccountOf(answers.Instance), ct)));
        if (answers.Firewall)
            steps.Add(new(Text("port", answers.Port), () => machine.OpenPortAsync(Rule, answers.Port, ct), () => machine.ClosePortAsync(Rule)));
        steps.Add(new(Text("start"), () => StartAsync(ct)));
        steps.Add(new(Text("service", Updater), () => MakeUpdaterAsync(ct), () => machine.DeleteServiceAsync(Updater)));
        steps.Add(new(Text("menu", answers.MenuName), () =>
        {
            PutInMenu();
            File.WriteAllText(Record, answers.Record());
            return Task.CompletedTask;
        }, () => { machine.TakeFromMenu(answers.MenuName); return Task.CompletedTask; }));
        return AllOrNothingAsync(steps);
    }

    private static TranslatableText Text(string name, params object?[] with) => DefaultTexts.Format("install." + name, with);

    /// <summary>What this installation would have in common with another one of the server, in words; null when nothing.</summary>
    private TranslatableText? InCommon(InstallAnswers other)
    {
        static bool Same(string one, string two) => one.Equals(two, StringComparison.OrdinalIgnoreCase);
        if (Same(answers.Instance, other.Instance)) return null;   // what is left of this one
        var what = Same(answers.ProgramFolder, other.ProgramFolder) ? Text("common.program", other.ProgramFolder)
            : Same(answers.DataFolder, other.DataFolder) ? Text("common.data", other.DataFolder)
            : answers.Port == other.Port ? Text("common.port", other.Port)
            : Same(answers.DatabaseServer, other.DatabaseServer) && Same(answers.DatabaseName, other.DatabaseName) ? Text("common.database", other.DatabaseName) : null;
        return what is null ? null : Text("fault.common", other.Instance, what);
    }

    private void PutInMenu() => machine.PutInMenu(answers.MenuName, answers.Address!);

    /// <summary>The name of the product in the title of a page: a test installation says what it is.</summary>
    public static string TitleOf(IConfiguration settings) => settings[TestVariable] != "yes" ? "PEMS"
        : $"PEMS ({DefaultTexts.In(DefaultTexts.Text("installation.test"), CultureInfo.CurrentUICulture.TwoLetterISOLanguageName)})";

    /// <summary>The files of the program, the service and the rights as an installation makes them; settings, data and database stay.</summary>
    public Task RepairAsync(CancellationToken ct)
    {
        if (!Directory.Exists(VersionFolder)) throw new InstallStop("install.fault.version", version, answers.ProgramFolder);
        // the updater lies in the same folder
        var steps = new[] { answers.Instance, Updater }.Where(machine.HasService)
            .Select(service => new Step(Text("stop", service), () => machine.StopServiceAsync(service), () => StartAgain(service))).ToList();
        steps.AddRange(
        [
            new(Text("copy", VersionFolder), CopyProgram, TakeProgramBack),
            new(Text("service", answers.Instance), async () =>
            {
                await machine.DeleteServiceAsync(answers.Instance);
                await MakeServiceAsync(ct);
            }),
            new(Text("data", _data.Root), MakeData),
            new(Text("start"), () => StartAsync(ct)),
            new(Text("service", Updater), async () =>
            {
                await machine.DeleteServiceAsync(Updater);
                await MakeUpdaterAsync(ct);
            }),
            new(Text("menu", answers.MenuName), () => { PutInMenu(); return Task.CompletedTask; }),
        ]);
        return AllOrNothingAsync(steps);
    }

    public async Task RemoveAsync()
    {
        log.Begins(1, 1, Text("remove", answers.Instance));
        await machine.DeleteServiceAsync(Updater);
        await machine.DeleteServiceAsync(answers.Instance);
        if (answers.Firewall) await machine.ClosePortAsync(Rule);
        machine.TakeFromMenu(answers.MenuName);
        File.Delete(Record);
        log.Say("install.removed", _data.Root, answers.DatabaseName, answers.DatabaseServer);
    }

    /// <summary>A step is taken back also when it failed half way.</summary>
    private async Task AllOrNothingAsync(List<Step> steps)
    {
        var done = 0;
        try
        {
            foreach (var step in steps)
            {
                log.Begins(++done, steps.Count, step.What);
                await step.Work();
            }
            DeleteFolder(Kept);
        }
        catch
        {
            foreach (var step in steps.Take(done).Reverse().Where(s => s.Undo is not null))
            {
                log.Say("install.takeBack", step.What);
                try { await step.Undo!(); }
                catch (Exception undo) { log.Say("install.notBack", undo.Message); }
            }
            throw;
        }
    }

    private Task CopyProgram()
    {
        var (made, from) = (VersionFolder + ".new", Path.GetFullPath(source).TrimEnd(Path.DirectorySeparatorChar));
        if (from.Equals(VersionFolder, StringComparison.OrdinalIgnoreCase)) return Task.CompletedTask;   // a repair by the installed program itself
        if (!Directory.Exists(answers.ProgramFolder))
        {
            Directory.CreateDirectory(answers.ProgramFolder);
            machine.Protect(answers.ProgramFolder, [], readers: true);
        }
        DeleteFolder(made);
        Directory.CreateDirectory(made);
        foreach (var folder in Directory.EnumerateDirectories(from, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(made, Path.GetRelativePath(from, folder)));
        foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
            File.Copy(file, Path.Combine(made, Path.GetRelativePath(from, file)));
        DeleteFolder(Kept);
        if (Directory.Exists(VersionFolder)) Directory.Move(VersionFolder, Kept);
        _placed = true;
        Directory.Move(made, VersionFolder);
        return Task.CompletedTask;
    }

    private async Task TakeProgramBack()
    {
        if (machine.HasService(answers.Instance)) await machine.StopServiceAsync(answers.Instance);
        DeleteFolder(VersionFolder + ".new");
        if (_placed) DeleteFolder(VersionFolder);
        if (Directory.Exists(Kept)) Directory.Move(Kept, VersionFolder);
    }

    private Task StartAgain(string service)
    {
        if (machine.HasService(service)) machine.StartService(service);
        return Task.CompletedTask;
    }

    private Task MakeServiceAsync(CancellationToken ct)
        => machine.MakeServiceAsync(answers.Instance, Path.Combine(VersionFolder, InstalledNames.Program), new Dictionary<string, string>(Names())
        {
            [EnvFiles.EnvNameVariable] = Settings, ["ASPNETCORE_ENVIRONMENT"] = Environments.Production,
            [DataFolders.Setting.Replace(":", "__")] = _data.Root!,
        }, ct);

    private Dictionary<string, string> Names()
    {
        var names = new Dictionary<string, string> { [InstanceVariable] = answers.Instance };
        if (answers.IsTest) names[TestVariable] = "yes";
        return names;
    }

    private async Task MakeUpdaterAsync(CancellationToken ct)
    {
        await machine.MakeServiceAsync(Updater, Path.Combine(VersionFolder, InstalledNames.Updater), Names(), ct, ofWindows: true);
        machine.StartService(Updater);
    }

    private Task MakeData()
    {
        Directory.CreateDirectory(_data.Root!);
        machine.Protect(_data.Root!, [AccountOf(answers.Instance)]);
        machine.LetUseLicenceKey(answers.Instance, AccountOf(answers.Instance));
        foreach (var folder in _data.All) Directory.CreateDirectory(folder);
        if (DatabaseAccount(answers.DatabaseServer) is { } database && !machine.Allow(_data.Backups!, database))
            log.Say("install.sqlBackup", database);
        return Task.CompletedTask;
    }

    /// <summary>The account SQL Server runs as, when it is on this machine: it writes the backups itself.</summary>
    public static string? DatabaseAccount(string server)
    {
        var name = server.Split(',')[0].Split('\\');
        var here = new[] { ".", "(local)", "localhost", "127.0.0.1", Environment.MachineName }.Contains(name[0].Trim(), StringComparer.OrdinalIgnoreCase);
        return !here ? null : AccountOf(name.Length > 1 ? "MSSQL$" + name[1].Trim() : "MSSQLSERVER");
    }

    private string CertificateFile => Path.Combine(_data.Secrets!, "server.pfx");
    private string PublicCertificateFile => Path.Combine(_data.Settings!, "server.cer");

    /// <summary>The files the settings are written to.</summary>
    private string[] Files() => [Path.Combine(_data.Settings!, EnvFiles.OwnName + ".env"), Path.Combine(_data.Secrets!, EnvFiles.OwnName + ".secrets.env"),
        CertificateFile, PublicCertificateFile];

    private Task WriteSettings()
    {
        var password = answers.CertificatePassword ?? "";
        if (answers.Certificate == InstallAnswers.Own)
            File.WriteAllBytes(CertificateFile, ServerCertificate.Read(answers.CertificateFile!, answers.CertificatePassword));
        else
        {
            password = RandomNumberGenerator.GetHexString(40);
            var (file, open) = ServerCertificate.Make(answers.Address!.IdnHost, password);
            File.WriteAllBytes(CertificateFile, file);
            File.WriteAllBytes(PublicCertificateFile, open);
            log.Say("install.trust", PublicCertificateFile);
        }
        var settings = answers.Settings();
        settings[ServerCertificate.PathSetting] = CertificateFile;
        foreach (var (key, value) in Agreement.Accepted(source, Clock.UtcNow)) settings[key] = value;
        // the files take the rights of their folder, so the account of the service can read and change them
        new OwnSettings(_data, new ConfigurationManager()).Keep(settings, new Dictionary<string, string>
        {
            ["ConnectionStrings:" + DatabaseStart.Connection] = answers.ConnectionString, [ServerCertificate.PasswordSetting] = password,
        }, File.WriteAllText);
        return Task.CompletedTask;
    }

    private static Task Restore(Dictionary<string, byte[]?> before)
    {
        foreach (var (file, content) in before)
            if (content is null) File.Delete(file);
            else File.WriteAllBytes(file, content);
        return Task.CompletedTask;
    }

    private async Task StartAsync(CancellationToken ct)
    {
        machine.StartService(answers.Instance);
        var (begun, said) = (Clock.UtcNow, Clock.UtcNow);
        var (shown, stopped, waiting) = ("", 0, TimeSpan.Zero);
        while (Clock.UtcNow - begun < ReadyTime)
        {
            await Task.Delay(Look, ct);
            var now = await machine.StateAsync(answers.Port, ct);
            if (now?.State == nameof(StartState.Ready)) return;
            if (now?.State == nameof(StartState.Stopped))
                throw now.Value.Reason is { } reason ? new InstallStop(TranslatableText.Literal(reason)) : new InstallStop("start.stopped.Failed");
            if (now is null && machine.IsStopped(answers.Instance) && ++stopped == Stops) throw new InstallStop("install.fault.ends", _data.Logs);
            waiting = now?.State == nameof(StartState.Waiting) ? waiting + Look : TimeSpan.Zero;
            if (waiting > WaitingTime) throw new InstallStop("install.fault.database", now!.Value.Reason);
            if (now is { } state && state.State != shown) log.Say(DefaultTexts.Find("start." + (shown = state.State).ToLowerInvariant()) ?? TranslatableText.Literal(shown));
            if (Clock.UtcNow - said < Quiet) continue;
            log.Show(Text("soFar", PemsDates.Length(Clock.UtcNow - begun)));
            said = Clock.UtcNow;
        }
        throw new InstallStop("install.fault.late", ReadyTime.TotalMinutes, _data.Logs);
    }

    /// <summary>A program that was just stopped holds its files a moment longer.</summary>
    private void DeleteFolder(string folder)
    {
        for (var tries = 5; Directory.Exists(folder); tries--)
            try { Directory.Delete(folder, recursive: true); }
            catch (Exception ex) when (tries > 1 && ex is IOException or UnauthorizedAccessException)
            {
                log.Say("install.inUse", folder);
                Thread.Sleep(Look);
            }
    }
}
