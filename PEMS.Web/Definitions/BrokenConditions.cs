using System.Collections.Concurrent;
using PEMS.Application.Expressions;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>A condition or a value of a definition that cannot be worked out (a text compared with a number, a division by zero) is a fault of the definition,
/// never the answer "no".</summary>
public static class BrokenConditions
{
    public static TranslatableText Text => EngineText("broken.conditionOrValueStepCould");

    private const int MostTold = 1000;
    private static readonly ConcurrentDictionary<string, bool> Seen = new(StringComparer.Ordinal);

    /// <summary>Writes a fault of a definition to the log where the caller goes on with its own answer. Each fault is written once a start, so a list with
    /// many rows does not fill the log.</summary>
    public static void Told(Exception fault)
    {
        var what = (fault as ExpressionException)?.Expression ?? fault.Message;
        if (Seen.Count < MostTold && Seen.TryAdd(what, true))
            Serilog.Log.ForContext("SourceContext", "PEMS.Web.Definitions.BrokenConditions").Warning(fault, "A definition is at fault: {What}", what);
    }

    public static void Log(IServiceProvider services, ExpressionException fault, string place, object? record)
        => services.GetService<ILoggerFactory>()?.CreateLogger("PEMS.Web.Definitions.BrokenConditions")
            .LogError(fault, "The expression {Expression} of {Place} could not be worked out for the record {Record}.", fault.Expression, place, record);

    public static ActionOutcome Refused(IServiceProvider services, ExpressionException fault, string place, object? record)
    {
        Log(services, fault, place, record);
        return ActionOutcome.Refused(Text);
    }
}
