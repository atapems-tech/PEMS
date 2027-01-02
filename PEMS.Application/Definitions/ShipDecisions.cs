using PEMS.Licensing.Formats;

namespace PEMS.Application.Definitions;

/// <summary>What one install does about the places the client and the product both changed: the choices its update file brings, and what none of them
/// settles.</summary>
public sealed class ShipDecisions
{
    private readonly Lock _one = new();
    private IReadOnlyList<ConflictDecision> _made = [];
    private readonly Dictionary<string, UpdateConflict> _open = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ConflictDecision> _applied = new(StringComparer.Ordinal);
    private readonly List<string> _misfits = [], _kept = [];

    /// <summary>An open conflict ends the install: nothing of an update is left out in silence. Without an update the client's part stays and is told.</summary>
    public bool MustFit { get; private set; }

    public IReadOnlyList<UpdateConflict> Open { get { lock (_one) return [.. _open.Values.OrderBy(c => c.Place, StringComparer.Ordinal)]; } }
    public IReadOnlyList<ConflictDecision> Applied { get { lock (_one) return [.. _applied.Values.OrderBy(d => d.Place, StringComparer.Ordinal)]; } }

    /// <summary>Changes of the product that fit nowhere, each with the reason.</summary>
    public IReadOnlyList<string> Misfits { get { lock (_one) return [.. _misfits]; } }

    /// <summary>What only the client changed, and keeps.</summary>
    public IReadOnlyList<string> Kept { get { lock (_one) return [.. _kept]; } }

    public void Begin(IReadOnlyList<ConflictDecision> made, bool mustFit)
    {
        lock (_one)
        {
            (_made, MustFit) = (made, mustFit);
            _open.Clear();
            _applied.Clear();
            _misfits.Clear();
            _kept.Clear();
        }
    }

    /// <summary>The choice for a conflict; without one it stays open.</summary>
    public ConflictDecision? For(UpdateConflict conflict)
    {
        lock (_one)
        {
            if (_made.FirstOrDefault(d => d.IsFor(conflict)) is not { } decision)
            {
                if (!_applied.ContainsKey(conflict.Place)) _open[conflict.Place] = conflict;
                return null;
            }
            _open.Remove(conflict.Place);
            return _applied[conflict.Place] = decision;
        }
    }

    public void Tell(IEnumerable<string> misfits, IEnumerable<string> kept)
    {
        lock (_one)
        {
            _misfits.AddRange(misfits);
            _kept.AddRange(kept);
        }
    }

    /// <summary>Why this install must not go on; null when it may.</summary>
    public string? Refusal()
    {
        lock (_one)
            return MustFit && (_open.Count > 0 || _misfits.Count > 0)
                ? "Changed on both sides or not fitting: " + string.Join("; ", _open.Keys.Concat(_misfits).Take(10)) : null;
    }
}
