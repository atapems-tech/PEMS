using System.Diagnostics.CodeAnalysis;

namespace PEMS.UI.Abstractions;

/// <summary>The one rule for an address of this site: a path that starts with one slash.</summary>
public static class LocalAddress
{
    public static bool Is([NotNullWhen(true)] string? address)
        => address is not null && address.StartsWith('/') && !address.StartsWith("//", StringComparison.Ordinal)
            && !address.Any(c => c == '\\' || char.IsControl(c));

    /// <summary>The address, or null when it is not one of this site.</summary>
    public static string? OrNull(string? address) => Is(address) ? address : null;
}
