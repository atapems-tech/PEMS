using System.Security.Cryptography;
using System.Text.Json;
using PEMS.Licensing.Crypto;
using PEMS.Licensing.Formats;

namespace PemsVendorTool.Core;

/// <summary>For the test environment of updates (docs/guidelines/05): <c>update-test keys &lt;folder&gt;</c> makes a developer's update key once and writes what a
/// development build needs to trust it, <c>sign &lt;folder&gt; &lt;program&gt;</c> signs a version with it, and <c>file &lt;folder&gt; &lt;from&gt; &lt;to&gt;</c>
/// puts the update file between two of them together. A program that is handed out trusts no <c>dev-</c> key, so nothing made here can reach a client.</summary>
public static class UpdateTestCommand
{
    public const string Name = "update-test";
    private const string KeyId = TrustedKeySet.DeveloperUpdates + "test";

    public static int Run(IReadOnlyList<string> args, TextWriter told)
    {
        switch (args)
        {
            case ["keys", var folder]: Keys(folder); break;
            case ["sign", var folder, var program]:
                using (var signer = Signer(folder)) ListSigner.SignFolder(program, signer);
                break;
            case ["file", var folder, var from, var to]: told.WriteLine(FileOf(folder, from, to)); break;
            default: told.WriteLine("update-test keys <folder> | sign <folder> <program> | file <folder> <from program> <to program>"); return 1;
        }
        return 0;
    }

    private static string WordsIn(string folder) => Path.Combine(folder, "passphrase.txt");

    private static void Keys(string folder)
    {
        if (File.Exists(WordsIn(folder))) return;
        Directory.CreateDirectory(folder);
        var words = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
        var key = VendorKeyStore.MakeUpdateKey(folder, KeyId, words, DateTimeOffset.UtcNow);
        File.WriteAllText(Path.Combine(folder, TrustedKeySet.DeveloperFile),
            JsonSerializer.Serialize(new { keys = new[] { new { key_id = key.KeyId, public_key = key.PublicKey } } }));
        File.WriteAllText(WordsIn(folder), words);
    }

    private static VendorSigner Signer(string folder)
        => VendorKeyStore.UnlockFile(VendorKeyStore.UpdateKeyFile(folder, KeyId), File.ReadAllText(WordsIn(folder)), KeyPurpose.Update);

    private static string FileOf(string folder, string from, string to)
    {
        using var signer = Signer(folder);
        var keys = new UpdateKeys([new TrustedKey(signer.KeyId, signer.PublicKey)]);
        ReadList Of(string program) => ProductFolder.ListOf(program, keys) is { Ok: true, Value: { } read } ? read : throw new InvalidOperationException($"{program} is not signed.");
        var (old, target) = (Of(from), Of(to).List);
        var difference = ListDifference.Between(old.List, target);
        var file = Path.Combine(folder, UpdateFile.NameOf(old.List.Product, target.Product));
        using (var output = File.Create(file))
            UpdateFile.Write(output, ListSigner.Sign(ProductListFile.ToBytes(UpdateFile.ListOf(old, target)), signer), File.ReadAllText(Path.Combine(to, ProductListFile.Signed)),
                difference.NewFiles.Concat(difference.ChangedFiles).Select(f => (f, Path.Combine(to, f.Path))));
        return UpdateFile.Read(file, keys).Refusal is { } refusal ? throw new InvalidOperationException($"{file}: {refusal.Problem} {refusal.Detail}") : file;
    }
}
