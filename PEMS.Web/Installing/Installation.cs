using System.Globalization;
using System.Security.Cryptography;
using PEMS.Domain.Common;
using PEMS.Shared.Configuration;
using PEMS.Shared.Updates;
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

    private static readonly TimeSpan ReadyTime = TimeSpan.FromMinutes(20), WaitingTime = TimeSpan.FromMinutes(2);
    private const int Stops = 5;

    private readonly Stack<(string What, Func<Task> Undo)> _undo = new();
    private readonly DataFolders _data = new(answers.DataFolder);
    private bool _placed;   // the folder of the version is no longer the one that was there

    public TimeSpan Look { get; init; } = TimeSpan.FromSeconds(2);

    public static string AccountOf(string service) => $@"NT SERVICE\{service}";

    public string VersionFolder => Path.Combine(answers.ProgramFolder, InstalledNames.Versions, version.ToString());
    private string Record => Path.Combine(answers.ProgramFolder, InstalledNames.Record);
    private string Updater => InstalledNames.UpdaterOf(answers.Instance);
    private string Kept => VersionFolder + ".old";
    private string Rule => answers.Instance + " web server";

    public Task InstallAsync(CancellationToken ct) => AllOrNothingAsync(async () =>
    {
        if (machine.HasService(answers.Instance))
            throw new InvalidOperationException($"There is already a service {answers.Instance}: repair or remove it, or give this installation another name.");
        if (machine.Installed().Select(InCommon).FirstOrDefault(what => what is not null) is { } common) throw new InvalidOperationException(common);
        await StepAsync($"Copying the program to {VersionFolder}", CopyProgram, TakeProgramBack);
        await StepAsync($"Making the service {answers.Instance}", () => MakeServiceAsync(ct), () => machine.DeleteServiceAsync(answers.Instance));
        await StepAsync($"Making the data folder {_data.Root}", MakeData);
        var before = Files().ToDictionary(f => f, f => File.Exists(f) ? File.ReadAllBytes(f) : null);
        await StepAsync("Writing the settings", WriteSettings, () => Restore(before));
        if (answers.ServiceSignsIn)
            await StepAsync($"Giving the service the database {answers.DatabaseName} on {answers.DatabaseServer}, and a second one to try updates in",
                () => machine.OpenDatabaseAsync(answers.ConnectionString, AccountOf(answers.Instance), ct));
        if (answers.Firewall)
            await StepAsync($"Opening the port {answers.Port} in the firewall", () => machine.OpenPortAsync(Rule, answers.Port, ct),
                () => machine.ClosePortAsync(Rule));
        await StepAsync("Starting the program; the first start makes the tables and takes a few minutes", () => StartAsync(ct));
        await StepAsync($"Making the service {Updater}", () => MakeUpdaterAsync(ct), () => machine.DeleteServiceAsync(Updater));
        await StepAsync($"Putting {answers.MenuName} in the start menu", PutInMenu, () => { machine.TakeFromMenu(answers.MenuName); return Task.CompletedTask; });
        File.WriteAllText(Record, answers.Record());
    });

    /// <summary>What this installation would have in common with another one of the server, in words; null when nothing.</summary>
    private string? InCommon(InstallAnswers other)
    {
        static bool Same(string one, string two) => one.Equals(two, StringComparison.OrdinalIgnoreCase);
        if (Same(answers.Instance, other.Instance)) return null;   // what is left of this one
        var what = Same(answers.ProgramFolder, other.ProgramFolder) ? "the program folder " + other.ProgramFolder
            : Same(answers.DataFolder, other.DataFolder) ? "the data folder " + other.DataFolder
            : answers.Port == other.Port ? $"the port {other.Port}"
            : Same(answers.DatabaseServer, other.DatabaseServer) && Same(answers.DatabaseName, other.DatabaseName) ? "the database " + other.DatabaseName : null;
        return what is null ? null : $"The installation {other.Instance} has {what} already; each installation needs its own.";
    }

    private Task PutInMenu()
    {
        machine.PutInMenu(answers.MenuName, answers.Address!);
        return Task.CompletedTask;
    }

    /// <summary>The name of the product in the title of a page: a test installation says what it is.</summary>
    public static string TitleOf(IConfiguration settings) => settings[TestVariable] != "yes" ? "PEMS"
        : $"PEMS ({DefaultTexts.In(DefaultTexts.Text("installation.test"), CultureInfo.CurrentUICulture.TwoLetterISOLanguageName)})";

    /// <summary>The files of the program, the service and the rights as an installation makes them; settings, data and database stay.</summary>
    public Task RepairAsync(CancellationToken ct) => AllOrNothingAsync(async () =>
    {
        if (!Directory.Exists(VersionFolder))
            throw new InvalidOperationException($"Version {version} is not in {answers.ProgramFolder}; repair it with the installer of the version that is there.");
        if (machine.HasService(answers.Instance))
            await StepAsync($"Stopping the service {answers.Instance}", () => machine.StopServiceAsync(answers.Instance), () => StartAgain(answers.Instance));
        if (machine.HasService(Updater))   // it lies in the same folder
            await StepAsync($"Stopping the service {Updater}", () => machine.StopServiceAsync(Updater), () => StartAgain(Updater));
        await StepAsync("Copying the files of the program again", CopyProgram, TakeProgramBack);
        await StepAsync($"Making the service {answers.Instance}", async () =>
        {
            await machine.DeleteServiceAsync(answers.Instance);
            await MakeServiceAsync(ct);
        });
        await StepAsync("Setting the rights of the data folder", MakeData);
        await StepAsync("Starting the program", () => StartAsync(ct));
        await StepAsync($"Making the service {Updater}", async () =>
        {
            await machine.DeleteServiceAsync(Updater);
            await MakeUpdaterAsync(ct);
        });
        await StepAsync($"Putting {answers.MenuName} in the start menu", PutInMenu);
    });

    public async Task RemoveAsync()
    {
        log.Say($"Removing the service {answers.Instance}");
        await machine.DeleteServiceAsync(Updater);
        await machine.DeleteServiceAsync(answers.Instance);
        if (answers.Firewall) await machine.ClosePortAsync(Rule);
        machine.TakeFromMenu(answers.MenuName);
        File.Delete(Record);
        log.Say($"Your data stays: the folder {_data.Root} and the database {answers.DatabaseName} on {answers.DatabaseServer}. "
            + "Delete them yourself when nobody needs them.");
    }

    private async Task AllOrNothingAsync(Func<Task> work)
    {
        try
        {
            await work();
            DeleteFolder(Kept);
        }
        catch (Exception ex)
        {
            log.Say("It did not work: " + ex.Message);
            while (_undo.TryPop(out var step))
            {
                log.Say("Taking back: " + step.What);
                try { await step.Undo(); }
                catch (Exception undo) { log.Say("  This could not be taken back: " + undo.Message); }
            }
            throw;
        }
    }

    /// <summary>A step is taken back also when it failed half way.</summary>
    private async Task StepAsync(string what, Func<Task> work, Func<Task>? undo = null)
    {
        log.Say(what);
        if (undo is not null) _undo.Push((what, undo));
        await work();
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
        foreach (var folder in _data.All) Directory.CreateDirectory(folder);
        if (DatabaseAccount(answers.DatabaseServer) is { } database && !machine.Allow(_data.Backups!, database))
            log.Say($"  {database} is not known here, so a backup of the database goes to the backup folder of SQL Server.");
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
            log.Say($"  Install {PublicCertificateFile} as a trusted certificate on the computers of the users; it holds no key.");
        }
        var settings = answers.Settings();
        settings[ServerCertificate.PathSetting] = CertificateFile;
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
        var end = Clock.UtcNow + ReadyTime;
        var (shown, stopped, waiting) = ("", 0, TimeSpan.Zero);
        while (Clock.UtcNow < end)
        {
            await Task.Delay(Look, ct);
            var now = await machine.StateAsync(answers.Port, ct);
            if (now?.State == nameof(StartState.Ready)) return;
            if (now?.State == nameof(StartState.Stopped)) throw new InvalidOperationException(now.Value.Reason ?? "The program could not start.");
            if (now is null && machine.IsStopped(answers.Instance) && ++stopped == Stops)
                throw new InvalidOperationException($"The program ends by itself; the reason is in the newest file of {_data.Logs} or in the events of Windows.");
            waiting = now?.State == nameof(StartState.Waiting) ? waiting + Look : TimeSpan.Zero;
            if (waiting > WaitingTime) throw new InvalidOperationException("The service does not get into the database: " + now!.Value.Reason);
            if (now is { } state && state.State != shown) log.Say("  " + (shown = state.State));
        }
        throw new TimeoutException($"The program was not ready after {ReadyTime.TotalMinutes} minutes; its log is in {_data.Logs}.");
    }

    /// <summary>A program that was just stopped holds its files a moment longer.</summary>
    private void DeleteFolder(string folder)
    {
        for (var tries = 5; Directory.Exists(folder); tries--)
            try { Directory.Delete(folder, recursive: true); }
            catch (Exception ex) when (tries > 1 && ex is IOException or UnauthorizedAccessException)
            {
                log.Say($"  {folder} is still in use; once more.");
                Thread.Sleep(Look);
            }
    }
}
