namespace PEMS.Web.Definitions;

/// <summary>
/// Work beside an action whose answer already stands: the log row of a refusal, a job after the commit, the audit of a confirmation. When it fails, the answer
/// stays as it is and the error is in the log of the program.
/// </summary>
public static class SideWork
{
    /// <summary>Does <paramref name="work"/>; false when it failed. <paramref name="what"/> names it in the log.</summary>
    public static async Task<bool> TryAsync(ILoggerFactory? logs, string what, Func<Task> work)
    {
        try
        {
            await work();
            return true;
        }
        catch (Exception fault)
        {
            Failed(logs, fault, what);
            return false;
        }
    }

    /// <summary>Logs that <paramref name="what"/> failed.</summary>
    public static void Failed(ILoggerFactory? logs, Exception fault, string what)
        => logs?.CreateLogger(typeof(SideWork)).LogError(fault, "{What} failed; the answer of the action stands.", what);
}
