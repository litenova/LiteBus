using System.Security.Cryptography;
using System.Text;
using LiteBus.Messaging.Abstractions;

namespace LiteBus.Samples.Documentation.Operations;

// <docs-snippet aes-gcm-payload-encryptor>
public sealed class AesGcmPayloadEncryptor : IContextualPayloadEncryptor
{
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private readonly byte[] _key;

    public AesGcmPayloadEncryptor(byte[] key)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (key.Length is not (16 or 24 or 32))
            throw new ArgumentException("AES-GCM requires a 128-, 192-, or 256-bit key.", nameof(key));

        _key = (byte[]) key.Clone();
    }

    public Task<string> EncryptAsync(string plaintext, CancellationToken cancellationToken = default)
        => Task.FromResult(Protect(plaintext, associatedData: ReadOnlySpan<byte>.Empty));

    public Task<string> DecryptAsync(string ciphertext, CancellationToken cancellationToken = default)
        => Task.FromResult(Unprotect(ciphertext, associatedData: ReadOnlySpan<byte>.Empty));

    public Task<string> EncryptAsync(
        string plaintext,
        PayloadProtectionContext context,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plaintext);
        ArgumentNullException.ThrowIfNull(context);
        return Task.FromResult(Protect(plaintext, BuildAssociatedData(context)));
    }

    public Task<string> DecryptAsync(
        string ciphertext,
        PayloadProtectionContext context,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(ciphertext);
        ArgumentNullException.ThrowIfNull(context);
        return Task.FromResult(Unprotect(ciphertext, BuildAssociatedData(context)));
    }

    private string Protect(string plaintext, ReadOnlySpan<byte> associatedData)
    {
        var plaintextBytes = Encoding.UTF8.GetBytes(plaintext);
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var ciphertext = new byte[plaintextBytes.Length];
        var tag = new byte[TagSize];

        using var aes = new AesGcm(_key, TagSize);
        aes.Encrypt(nonce, plaintextBytes, ciphertext, tag, associatedData);

        var combined = new byte[NonceSize + TagSize + ciphertext.Length];
        Buffer.BlockCopy(nonce, 0, combined, 0, NonceSize);
        Buffer.BlockCopy(tag, 0, combined, NonceSize, TagSize);
        Buffer.BlockCopy(ciphertext, 0, combined, NonceSize + TagSize, ciphertext.Length);

        return Convert.ToBase64String(combined);
    }

    private string Unprotect(string ciphertext, ReadOnlySpan<byte> associatedData)
    {
        var combined = Convert.FromBase64String(ciphertext);
        if (combined.Length < NonceSize + TagSize)
            throw new CryptographicException("Protected payload is truncated.");

        var nonce = combined.AsSpan(0, NonceSize);
        var tag = combined.AsSpan(NonceSize, TagSize);
        var cipherBytes = combined.AsSpan(NonceSize + TagSize);
        var plaintextBytes = new byte[cipherBytes.Length];

        using var aes = new AesGcm(_key, TagSize);
        aes.Decrypt(nonce, cipherBytes, tag, plaintextBytes, associatedData);

        return Encoding.UTF8.GetString(plaintextBytes);
    }

    private static byte[] BuildAssociatedData(PayloadProtectionContext context)
        => Encoding.UTF8.GetBytes($"{context.Axis}|{context.MessageId:N}|{context.ContractName}|{context.ContractVersion}|{context.TenantId ?? string.Empty}");
}
// </docs-snippet>
