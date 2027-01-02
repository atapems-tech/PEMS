namespace PEMS.Web.Installing;

/// <summary>What an installation changes on the server outside its own folders.</summary>
public interface IMachine
{
    /// <summary>The installations of this server, by the records the installer left.</summary>
    IReadOnlyList<InstallAnswers> Installed();

    bool HasService(string name);
    /// <param name="ofWindows">It runs as Windows itself, not with an account of its own: only for the updater, which writes the program folder.</param>
    Task MakeServiceAsync(string name, string program, IReadOnlyDictionary<string, string> environment, CancellationToken ct, bool ofWindows = false);
    /// <summary>Stops it first; nothing when it is not there.</summary>
    Task DeleteServiceAsync(string name);
    Task StopServiceAsync(string name);
    void StartService(string name);
    bool IsStopped(string name);

    /// <summary>Administrators and Windows everything, the accounts given may change files, nobody else anything.</summary>
    /// <param name="readers">all users of the server may read.</param>
    void Protect(string folder, IReadOnlyList<string> accounts, bool readers = false);
    /// <summary>One more account that may change the files of a folder; false when Windows does not know it.</summary>
    bool Allow(string folder, string account);
    /// <summary>The licence key pair of the installation, made when it is missing, and the account of the service may use it.</summary>
    void LetUseLicenceKey(string instance, string account);

    /// <summary>The database, made when it is missing, and the account of the service as its owner; by the rights of whoever installs.</summary>
    Task OpenDatabaseAsync(string connectionString, string account, CancellationToken ct);

    /// <summary>An entry of the start menu of all users, which opens the address.</summary>
    void PutInMenu(string name, Uri address);
    void TakeFromMenu(string name);

    Task OpenPortAsync(string rule, int port, CancellationToken ct);
    Task ClosePortAsync(string rule);

    /// <summary>The state the program tells this server about itself; null while it does not answer.</summary>
    Task<(string State, string? Reason)?> StateAsync(int port, CancellationToken ct);
}
