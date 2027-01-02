using System.Security.Cryptography;
using System.Text;

namespace PulseCast.App.Services;

internal enum StreamKeySlot
{
    Primary,
    Also
}

internal readonly record struct StreamKeyLoadResult(bool Found, string Key, bool Unreadable)
{
    public static StreamKeyLoadResult Missing { get; } = new(false, string.Empty, false);

    public static StreamKeyLoadResult UnreadableBlob { get; } = new(false, string.Empty, true);
}

/// <summary>
/// Optional encrypted stream-key storage. Keys are never written as plaintext.
/// Files live beside <c>pulsecast.json</c> and contain DPAPI ciphertext only.
/// </summary>
internal static class StreamKeyStore
{
    internal const int MaxKeyBytes = 8192;

    /// <summary>
    /// Substring plaintext scans are skipped for shorter keys — short UTF-8 sequences
    /// can appear by chance inside valid ciphertext and must not reject a good save.
    /// Exact ciphertext==plaintext copies are always rejected.
    /// </summary>
    internal const int MinPlaintextScanBytes = 8;

    private static readonly object Gate = new();
    private static ISecretProtector _protector = new WindowsDpapiSecretProtector();
    private static string? _storageDirectoryOverride;

    internal static ISecretProtector Protector
    {
        get => _protector;
        set => _protector = value ?? new WindowsDpapiSecretProtector();
    }

    internal static string StorageDirectory
    {
        get => _storageDirectoryOverride ?? Path.GetDirectoryName(ConfigurationService.ConfigFilePath)
               ?? AppContext.BaseDirectory;
        set => _storageDirectoryOverride = string.IsNullOrWhiteSpace(value) ? null : value;
    }

    internal static string FilePath(StreamKeySlot slot) => Path.Combine(StorageDirectory, FileName(slot));

    internal static string FileName(StreamKeySlot slot)
        => slot == StreamKeySlot.Also
            ? "pulsecast.also.streamkey.dpapi"
            : "pulsecast.streamkey.dpapi";

    /// <summary>
    /// Encrypts and writes <paramref name="key"/>. Empty keys delete the saved blob.
    /// Returns false when encryption or the write fails. Never writes plaintext.
    /// </summary>
    public static bool TrySave(StreamKeySlot slot, string? key, out string error) => TrySave(slot, key, null, out error);

    /// <summary>Saves the key with the server it belongs to. A failure keeps the earlier pair.</summary>
    internal static bool TrySave(StreamKeySlot slot, string? key, StreamKeyTarget? target, out string error)
    {
        error = string.Empty;
        if (SafeMode.IsActive)
        {
            error = SafeMode.ReadOnlyNotice;
            return false;
        }

        var trimmed = key ?? string.Empty;
        if (trimmed.Length == 0)
        {
            if (!Delete(slot))
            {
                error = "Could not clear the saved stream key.";
                return false;
            }

            return true;
        }

        byte[]? plaintext = null;
        byte[]? protectedBytes = null;
        try
        {
            plaintext = Encoding.UTF8.GetBytes(trimmed);
            if (plaintext.Length > MaxKeyBytes)
            {
                error = "The stream key is too long to save.";
                return false;
            }

            protectedBytes = Protector.Protect(plaintext);
            if (protectedBytes is null || protectedBytes.Length == 0)
            {
                error = "Could not encrypt the stream key. It was not saved.";
                return false;
            }

            if (LooksUnencrypted(protectedBytes, plaintext))
            {
                error = "Could not encrypt the stream key. It was not saved.";
                TryDeleteFile(FilePath(slot));
                return false;
            }

            if (target is not null && !StreamKeyBinding.TryWrite(slot, StreamKeyBinding.Hash(protectedBytes), target))
            {
                error = "Could not save the stream key. It was not saved.";
                return false;
            }

            var path = FilePath(slot);
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var tempPath = path + ".tmp";
            lock (Gate)
            {
                File.WriteAllBytes(tempPath, protectedBytes);
                File.Move(tempPath, path, overwrite: true);
            }

            return true;
        }
        catch (Exception)
        {
            error = "Could not encrypt the stream key. It was not saved.";
            TryDeleteFile(FilePath(slot) + ".tmp");
            return false;
        }
        finally
        {
            Zero(plaintext);
            Zero(protectedBytes);
        }
    }

    /// <summary>
    /// True when a blob exists or its presence cannot be determined. Unlike
    /// <see cref="File.Exists"/>, an access or I/O error does not read as "missing".
    /// </summary>
    public static bool MayExist(StreamKeySlot slot)
    {
        try
        {
            return (File.GetAttributes(FilePath(slot)) & FileAttributes.Directory) == 0;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return false;
        }
        catch (Exception)
        {
            return true;
        }
    }

    public static StreamKeyLoadResult TryLoad(StreamKeySlot slot)
    {
        var path = FilePath(slot);
        if (!MayExist(slot))
        {
            return StreamKeyLoadResult.Missing;
        }

        byte[]? protectedBytes = null;
        byte[]? plaintext = null;
        try
        {
            protectedBytes = File.ReadAllBytes(path);
            if (protectedBytes.Length == 0)
            {
                Delete(slot);
                return StreamKeyLoadResult.UnreadableBlob;
            }

            plaintext = Protector.Unprotect(protectedBytes);
            if (plaintext is null || plaintext.Length == 0)
            {
                Delete(slot);
                return StreamKeyLoadResult.UnreadableBlob;
            }

            var key = Encoding.UTF8.GetString(plaintext);
            if (string.IsNullOrEmpty(key))
            {
                Delete(slot);
                return StreamKeyLoadResult.UnreadableBlob;
            }

            return new StreamKeyLoadResult(true, key, false);
        }
        catch (IOException)
        {
            // Transient read failure — keep the blob for a later retry.
            return StreamKeyLoadResult.UnreadableBlob;
        }
        catch (UnauthorizedAccessException)
        {
            return StreamKeyLoadResult.UnreadableBlob;
        }
        catch (Exception)
        {
            Delete(slot);
            return StreamKeyLoadResult.UnreadableBlob;
        }
        finally
        {
            Zero(plaintext);
            Zero(protectedBytes);
        }
    }

    /// <summary>
    /// Deletes the encrypted blob and any leftover <c>.tmp</c> write for <paramref name="slot"/>.
    /// Returns false when either file could not be removed (callers should surface that).
    /// </summary>
    public static bool Delete(StreamKeySlot slot)
    {
        if (SafeMode.IsActive)
        {
            return !MayExist(slot);
        }

        var cleared = TryDeleteFile(FilePath(slot));
        var tempCleared = TryDeleteFile(FilePath(slot) + ".tmp");
        if (cleared) StreamKeyBinding.Delete(slot);
        return cleared && tempCleared;
    }

    public static void DeleteAll()
    {
        Delete(StreamKeySlot.Primary);
        Delete(StreamKeySlot.Also);
    }

    internal static void ResetForTests()
    {
        Protector = new WindowsDpapiSecretProtector();
        StorageDirectory = null!;
        DeleteAll();
    }

    private static bool LooksUnencrypted(byte[] protectedBytes, byte[] plaintext)
    {
        if (protectedBytes.AsSpan().SequenceEqual(plaintext))
        {
            return true;
        }

        // Short keys can appear by chance inside larger ciphertext; only scan longer needles.
        return plaintext.Length >= MinPlaintextScanBytes
               && ContainsPlaintext(protectedBytes, plaintext);
    }

    private static bool ContainsPlaintext(byte[] haystack, byte[] needle)
    {
        if (needle.Length == 0 || haystack.Length < needle.Length)
        {
            return false;
        }

        for (var i = 0; i <= haystack.Length - needle.Length; i++)
        {
            var match = true;
            for (var j = 0; j < needle.Length; j++)
            {
                if (haystack[i + j] != needle[j])
                {
                    match = false;
                    break;
                }
            }

            if (match)
            {
                return true;
            }
        }

        return false;
    }

    private static bool TryDeleteFile(string path)
    {
        try
        {
            File.Delete(path);
            return true;
        }
        catch (FileNotFoundException)
        {
            return true;
        }
        catch (DirectoryNotFoundException)
        {
            return true;
        }
        catch (Exception)
        {
            // Callers never log key material; surface via Delete's bool.
            return false;
        }
    }

    private static void Zero(byte[]? buffer)
    {
        if (buffer is { Length: > 0 })
        {
            CryptographicOperations.ZeroMemory(buffer);
        }
    }
}
