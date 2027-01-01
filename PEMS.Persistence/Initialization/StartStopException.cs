namespace PEMS.Persistence.Initialization;

/// <summary>Why a start does not open the program; each has a text of its own for everybody, <c>start.stopped.*</c>.</summary>
public enum StopReason { Failed, Folders, Database, NewerDatabase, UnknownTables, Restore }

/// <summary>A start that must not go on. The message is for the log and the administrator of the server, never for a visitor.</summary>
public sealed class StartStopException(StopReason reason, string message) : InvalidOperationException(message)
{
    public StopReason Reason { get; } = reason;
}
