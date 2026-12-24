using System.Security.Cryptography;
using ITBS.Application.Abstractions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ITBS.Infrastructure.FileStorage;

public class StorageOptions
{
    public const string Section = "Storage";
    /// <summary>Dossier privé, hors de toute racine web.</summary>
    public string RootPath { get; set; } = "storage/documents";
    /// <summary>Clé AES-256 en Base64. Vide = clé générée et conservée dans RootPath/../keys (développement).</summary>
    public string? EncryptionKey { get; set; }
}

/// <summary>
/// Stockage privé des pièces justificatives, chiffrées au repos (AES-256-GCM).
/// Les fichiers portent un nom aléatoire et ne sont accessibles qu'à travers l'API après contrôle des droits.
/// </summary>
public class EncryptedFileStorage : IFileStorage
{
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private readonly string _root;
    private readonly byte[] _key;

    public EncryptedFileStorage(IOptions<StorageOptions> options, ILogger<EncryptedFileStorage> logger)
    {
        _root = Path.GetFullPath(options.Value.RootPath);
        Directory.CreateDirectory(_root);
        if (!string.IsNullOrWhiteSpace(options.Value.EncryptionKey))
        {
            _key = Convert.FromBase64String(options.Value.EncryptionKey);
        }
        else
        {
            var keyDir = Path.Combine(Path.GetDirectoryName(_root)!, "keys");
            Directory.CreateDirectory(keyDir);
            var keyFile = Path.Combine(keyDir, "storage.key");
            if (!File.Exists(keyFile))
            {
                File.WriteAllText(keyFile, Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));
                logger.LogWarning("Aucune clé de chiffrement configurée : une clé de développement a été générée. Configurez Storage:EncryptionKey en production.");
            }
            _key = Convert.FromBase64String(File.ReadAllText(keyFile).Trim());
        }
        if (_key.Length != 32) throw new InvalidOperationException("Storage:EncryptionKey doit être une clé AES-256 (32 octets en Base64).");
    }

    public async Task<string> SaveAsync(byte[] content, string extension, CancellationToken ct = default)
    {
        var key = $"{DateTime.UtcNow:yyyyMM}/{Guid.NewGuid():N}.{SafeExt(extension)}.enc";
        var path = Resolve(key);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var cipher = new byte[content.Length];
        var tag = new byte[TagSize];
        using (var aes = new AesGcm(_key, TagSize)) aes.Encrypt(nonce, content, cipher, tag);
        var output = new byte[NonceSize + TagSize + cipher.Length];
        nonce.CopyTo(output, 0);
        tag.CopyTo(output, NonceSize);
        cipher.CopyTo(output, NonceSize + TagSize);
        await File.WriteAllBytesAsync(path, output, ct);
        return key;
    }

    public async Task<byte[]> ReadAsync(string key, CancellationToken ct = default)
    {
        var path = Resolve(key);
        if (!File.Exists(path)) throw new FileNotFoundException("Le fichier de la pièce est introuvable sur le serveur.");
        var data = await File.ReadAllBytesAsync(path, ct);
        return Decrypt(data);
    }

    private byte[] Decrypt(byte[] data)
    {
        if (data.Length < NonceSize + TagSize) throw new CryptographicException("Fichier chiffré corrompu.");
        var nonce = data.AsSpan(0, NonceSize);
        var tag = data.AsSpan(NonceSize, TagSize);
        var cipher = data.AsSpan(NonceSize + TagSize);
        var plain = new byte[cipher.Length];
        using (var aes = new AesGcm(_key, TagSize)) aes.Decrypt(nonce, cipher, tag, plain);
        return plain;
    }

    public Task DeleteAsync(string key, CancellationToken ct = default)
    {
        var path = Resolve(key);
        if (File.Exists(path)) File.Delete(path);
        return Task.CompletedTask;
    }

    /// <summary>Empêche toute sortie du dossier racine (traversée de chemin).</summary>
    private string Resolve(string key)
    {
        var full = Path.GetFullPath(Path.Combine(_root, key));
        if (!full.StartsWith(_root, StringComparison.OrdinalIgnoreCase))
            throw new UnauthorizedAccessException("Chemin de stockage invalide.");
        return full;
    }

    private static string SafeExt(string ext) => new string(ext.Where(char.IsLetterOrDigit).Take(5).ToArray()).ToLowerInvariant();
}
