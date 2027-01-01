using System.Security.Cryptography;
using System.Text.Json;

namespace PemsVendorTool.Core;

/// <summary><c>sign &lt;folder or package&gt; --key &lt;key file&gt;</c>: signs the list of a release or package. The
/// passphrase is asked, never an argument.</summary>
public static class SignCommand
{
    public const string Name = "sign";

    /// <summary>0 when it was signed, 1 when not; the reason goes to <paramref name="told"/>.</summary>
    public static int Run(IReadOnlyList<string> args, Func<string> passphrase, TextWriter told)
    {
        if (args is not [var target, "--key", var key])
        {
            told.WriteLine("No key was given, so nothing is signed. Use: sign <release folder or package.zip> --key <key file>");
            return 1;
        }
        if (!File.Exists(key)) { told.WriteLine($"The key file does not exist: {key}"); return 1; }
        if (!File.Exists(target) && !Directory.Exists(target)) { told.WriteLine($"There is no folder or package: {target}"); return 1; }
        try
        {
            using var signer = VendorKeyStore.UnlockFile(key, passphrase());
            if (Directory.Exists(target)) ListSigner.SignFolder(target, signer);
            else
            {
                var signed = target.Replace(".unsigned.zip", ".zip", StringComparison.OrdinalIgnoreCase);
                File.WriteAllBytes(signed, ListSigner.SignPackage(File.ReadAllBytes(target), signer));
                target = signed;
            }
            told.WriteLine($"Signed with {signer.KeyId}: {target}");
            return 0;
        }
        catch (Exception e) when (e is InvalidOperationException or CryptographicException or JsonException or IOException or InvalidDataException)
        {
            told.WriteLine(e.Message);
            return 1;
        }
    }

    /// <summary>Reads the passphrase without showing it.</summary>
    public static string AskPassphrase()
    {
        Console.Write("Passphrase of the key: ");
        if (Console.IsInputRedirected) return Console.ReadLine() ?? "";
        var typed = new System.Text.StringBuilder();
        for (var key = Console.ReadKey(true); key.Key != ConsoleKey.Enter; key = Console.ReadKey(true))
            if (key.Key == ConsoleKey.Backspace) typed.Length = Math.Max(0, typed.Length - 1);
            else typed.Append(key.KeyChar);
        Console.WriteLine();
        return typed.ToString();
    }
}
