using PEMS.Licensing.Formats;

namespace PemsVendorTool.Core;

/// <summary>What an update would bring: the list of the target, what is different, the versions between with their changes, and the bytes of the new and
/// changed files.</summary>
public sealed record UpdatePlan(ProductList To, ListDifference Difference, IReadOnlyList<ProductList> Steps, long Bytes);

/// <summary>Puts update files together from the library, without a build (plan/adr/0018). The same choice gives the same bytes, so a file is not kept: it is
/// made again.</summary>
public sealed class UpdateBuilder(VersionLibrary library, VersionLedger versions, ClientLedger clients, TimeProvider time)
{
    /// <summary>The versions an installation of this version can go to in one step, the newest first.</summary>
    public IReadOnlyList<string> Targets(string from)
        => versions.Version(from) is null ? [] : VersionOrder.Next(library.ListOf(from).Parts, All().Where(v => v.Product != from)).Select(v => v.Product).ToList();

    public UpdatePlan Plan(string from, string to)
    {
        if (versions.Version(from) is null) throw new InvalidOperationException($"The library has no version {from}, so no update can start from it.");
        if (!Targets(from).Contains(to)) throw new InvalidOperationException($"An installation of {from} cannot go to {to} in one step.");
        var (old, target) = (library.ListOf(from), library.ListOf(to));
        var difference = ListDifference.Between(old, target);
        var steps = All().Where(v => VersionOrder.Compare(v.Product, from) > 0 && VersionOrder.Compare(v.Product, to) <= 0)
            .OrderByDescending(v => v.Product, Comparer<string>.Create(VersionOrder.Compare)).ToList();
        return new(target, difference, steps, difference.NewFiles.Concat(difference.ChangedFiles).Sum(f => f.Size));
    }

    /// <summary>Writes the signed file into <paramref name="folder"/>, checks it and enters the delivery; returns its path.</summary>
    /// <param name="decisions">What was chosen for the conflicts this installation reported.</param>
    public string Build(string customerRef, string from, string to, VendorSigner signer, string folder, string operatorName, bool free = false,
        IReadOnlyList<ConflictDecision>? decisions = null)
    {
        var plan = Plan(from, to);
        Refuse(ShippedContent.Foreign(plan.Difference.NewFiles.Concat(plan.Difference.ChangedFiles).Select(f => f.Path), BytesOf(plan.To), BytesOf(library.ListOf(from))));
        versions.Know(signer.KeyId, signer.PublicKey, operatorName, time.GetUtcNow());
        var content = ProductListFile.ToBytes(UpdateFile.ListOf(library.Read(from), plan.To, free, decisions));
        var file = Path.Combine(Directory.CreateDirectory(folder).FullName, UpdateFile.NameOf(from, to));
        using (var output = File.Create(file))
            UpdateFile.Write(output, ListSigner.Sign(content, signer), library.SignedListOf(to),
                plan.Difference.NewFiles.Concat(plan.Difference.ChangedFiles).Select(f => (f, library.PathOf(f))));
        if (UpdateFile.Read(file, versions.Keys()).Refusal is { } refusal) throw new InvalidOperationException($"The file is not right: {refusal.Problem} {refusal.Detail}");
        clients.DeliverMade(customerRef, to, Path.GetFileName(file), ProductFolder.HashOf(file), DateOnly.FromDateTime(time.GetLocalNow().DateTime),
            "made here to download", operatorName);
        return file;
    }

    /// <summary>Nothing is made that would bring data of the users.</summary>
    internal static void Refuse(IEnumerable<string> foreign)
    {
        if (string.Join(", ", foreign.Take(10)) is { Length: > 0 } found) throw new InvalidOperationException($"Not made, this is data of the users and no definition or value list of the product: {found}");
    }

    private Func<string, byte[]?> BytesOf(ProductList version)
    {
        var files = version.Files.ToDictionary(f => f.Path);
        return path => files.TryGetValue(path, out var file) ? File.ReadAllBytes(library.PathOf(file)) : null;
    }

    private IEnumerable<ProductList> All() => versions.Versions().Select(v => library.ListOf(v.Version));
}
