using System.Security.Cryptography;
using System.Text.Json;

namespace PemsVendorTool.Core;

/// <summary>The faults the person at the tool can repair: their message is shown, any other fault is a fault of the tool.</summary>
public static class Fault
{
    public static bool IsTold(Exception e) => e is InvalidOperationException or ArgumentException or CryptographicException or JsonException or IOException
        or InvalidDataException or UnauthorizedAccessException;
}
