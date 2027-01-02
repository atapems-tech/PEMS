namespace PemsVendorTool.Core;

/// <summary>The signing key while the tool is at work: the passphrase is asked once, on the first page that signs, and the key is forgotten after half an
/// hour without a signature, by the button on the page Keys, and with the end of the tool.</summary>
public sealed class SigningKey(VendorKeyStore store, TimeProvider time) : IDisposable
{
    public static readonly TimeSpan Rest = TimeSpan.FromMinutes(30);

    private readonly Lock _lock = new();
    private VendorSigner? _signer;
    private DateTimeOffset _until;

    /// <summary>The name of the key that is open; null when the passphrase is needed.</summary>
    public string? Open
    {
        get
        {
            lock (_lock)
            {
                if (_signer is not null && time.GetUtcNow() >= _until) Forget();
                return _signer?.KeyId;
            }
        }
    }

    /// <summary>The key that is open, else the one named, which the passphrase opens. The signer belongs to this class: nobody else disposes it.</summary>
    public VendorSigner Use(string? keyId, string? passphrase)
    {
        lock (_lock)
        {
            if (Open is null)
            {
                if (string.IsNullOrEmpty(keyId)) throw new InvalidOperationException("Make the signing key on the page Keys first.");
                _signer = store.Unlock(keyId, passphrase ?? "");
            }
            _until = time.GetUtcNow() + Rest;
            return _signer!;
        }
    }

    public void Forget()
    {
        lock (_lock)
        {
            _signer?.Dispose();
            _signer = null;
        }
    }

    public void Dispose() => Forget();
}
