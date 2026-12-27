using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// The parts of a phase access: its phases, its parts, its messages, and the answer to who may do what.

/// <summary>What a phase lets a user do with a part of a record.</summary>
public enum PhaseLevel { Hidden, Read, Edit, Correct }

/// <summary>A text of the definition in its two languages.</summary>
public sealed record PhaseText(string En, string Fa)
{
    internal static PhaseText Parse(JsonNode? node) => new(Str((node as JsonObject)?["en"]) ?? "", Str((node as JsonObject)?["fa"]) ?? "");
    internal static PhaseText Of((string En, string Fa) text) => new(text.En, text.Fa);
    public string In(bool persian) => persian ? Fa : En;
}

public sealed record RecordPhase(string Key, PhaseText Title, string? Status, string? Stage, bool Final, bool Default);

public sealed record PhasePart(string Key, PhaseText Title, string Permission, IReadOnlyDictionary<string, PhaseLevel> Access, PhaseLevel Default)
{
    public PhaseLevel In(string phase) => Access.TryGetValue(phase, out var level) ? level : Default;
}

public sealed record PhaseFlag(IReadOnlySet<string> Phases, string Permission);
public sealed record PhaseMessage(string Code, PhaseText Text);
public sealed record PhaseLog(Type Entity, IReadOnlyDictionary<string, string> Map);
public sealed record PhaseDenial(string Resource, string Action, string Reason);

/// <summary>Who asks, from the session of the server (never from a posted value).</summary>
public sealed record PhaseCaller(int? UserId, string? UserName, int? EmployeeId, IReadOnlyList<string> Roles, string? IpAddress = null);

/// <summary>The answer for one change. <see cref="HttpStatus"/>: 403 a permission, 404 no such record, 400 the phase or a reason. <see cref="Phase"/> is null
/// when the record has none.</summary>
public sealed record PhaseDecision(bool Allowed, string Code, PhaseText Message, string? Phase, int HttpStatus)
{
    public TranslatableText Text => Msg(Message.En, Message.Fa);

    /// <summary>The stage of the running workflow of the record; null when it has none or it has ended (phase.check returns it, so a rule can ask for a running
    /// workflow).</summary>
    public string? Stage { get; init; }
}

/// <summary>What a page may show of one record for one user: its phase, the access and the controls of each part, and the named flags.</summary>
public sealed record PhasePage(RecordPhase Phase, string? Status, string? Stage, IReadOnlyDictionary<string, PhaseLevel> Access,
    IReadOnlyDictionary<string, bool> Controls,
    IReadOnlyDictionary<string, bool> Flags, bool CanCorrect)
{
    public bool Shows(string part) => Controls.TryGetValue(part, out var shows) && shows;
    public PhaseLevel LevelOf(string part) => Access.TryGetValue(part, out var level) ? level : PhaseLevel.Hidden;
    public bool Flag(string name) => Flags.TryGetValue(name, out var on) && on;
}
