namespace PEMS.UI.Rendering;

/// <summary>Links a tag helper to the registry key it renders (ADR-0013), so the code graph and the drift tests see which component each tag stands
/// for.</summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false)]
public sealed class PemsFacadeAttribute(string key) : Attribute
{
    public string Key { get; } = key;
}
