using System.Text;
using PulseCast.App.Models;
using PulseCast.App.Services;
using Xunit;

namespace PulseCast.App.Tests;

[Collection("PulseCastConfigFile")]
public class StreamKeyStoreTests : IDisposable
{
    private readonly string _dir;

    public StreamKeyStoreTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "pulsecast-keys-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        StreamKeyStore.ResetForTests();
        StreamKeyStore.StorageDirectory = _dir;
    }

    public void Dispose()
    {
        StreamKeyStore.ResetForTests();
        try
        {
            if (Directory.Exists(_dir))
            {
                Directory.Delete(_dir, recursive: true);
            }

            var configPath = ConfigurationService.ConfigFilePath;
            if (File.Exists(configPath)) File.Delete(configPath);
            if (File.Exists(configPath + ".tmp")) File.Delete(configPath + ".tmp");
        }
        catch
        {
            // best effort
        }
    }

    [Fact]
    public void Preferences_SaveKeyFlags_DefaultOff()
    {
        var prefs = new StreamPreferences();
        Assert.False(prefs.SaveKeyForReuse);
        Assert.False(prefs.SaveAlsoKeyForReuse);
    }

    [Fact]
    public void SaveAndLoad_RoundTripsWithDpapi_AndCiphertextIsNotPlaintext()
    {
        const string key = "unit-test-stream-key-55";
        Assert.True(StreamKeyStore.TrySave(StreamKeySlot.Primary, key, out var error), error);
        Assert.True(string.IsNullOrEmpty(error));

        var path = StreamKeyStore.FilePath(StreamKeySlot.Primary);
        Assert.True(File.Exists(path));
        var blob = File.ReadAllBytes(path);
        Assert.DoesNotContain(key, Encoding.UTF8.GetString(blob), StringComparison.Ordinal);
        Assert.DoesNotContain(key, Encoding.Unicode.GetString(blob), StringComparison.Ordinal);

        var loaded = StreamKeyStore.TryLoad(StreamKeySlot.Primary);
        Assert.True(loaded.Found);
        Assert.Equal(key, loaded.Key);
        Assert.False(loaded.Unreadable);
    }

    [Fact]
    public void AlsoSlot_RoundTripsIndependently()
    {
        Assert.True(StreamKeyStore.TrySave(StreamKeySlot.Primary, "primary-secret", out _));
        Assert.True(StreamKeyStore.TrySave(StreamKeySlot.Also, "also-secret", out _));

        Assert.Equal("primary-secret", StreamKeyStore.TryLoad(StreamKeySlot.Primary).Key);
        Assert.Equal("also-secret", StreamKeyStore.TryLoad(StreamKeySlot.Also).Key);
        Assert.NotEqual(
            StreamKeyStore.FilePath(StreamKeySlot.Primary),
            StreamKeyStore.FilePath(StreamKeySlot.Also));
    }

    [Fact]
    public void EmptyKey_DeletesSavedBlob()
    {
        Assert.True(StreamKeyStore.TrySave(StreamKeySlot.Primary, "to-clear", out _));
        Assert.True(File.Exists(StreamKeyStore.FilePath(StreamKeySlot.Primary)));

        Assert.True(StreamKeyStore.TrySave(StreamKeySlot.Primary, string.Empty, out _));
        Assert.False(File.Exists(StreamKeyStore.FilePath(StreamKeySlot.Primary)));
        Assert.False(StreamKeyStore.TryLoad(StreamKeySlot.Primary).Found);
    }

    [Fact]
    public void Delete_RemovesEncryptedFile()
    {
        Assert.True(StreamKeyStore.TrySave(StreamKeySlot.Also, "also-to-delete", out _));
        StreamKeyStore.Delete(StreamKeySlot.Also);
        Assert.False(File.Exists(StreamKeyStore.FilePath(StreamKeySlot.Also)));
    }

    [Fact]
    public void CorruptBlob_IsUnreadable_AndDeleted_WithoutThrowing()
    {
        var path = StreamKeyStore.FilePath(StreamKeySlot.Primary);
        File.WriteAllBytes(path, "not-a-dpapi-blob"u8.ToArray());

        var loaded = StreamKeyStore.TryLoad(StreamKeySlot.Primary);
        Assert.False(loaded.Found);
        Assert.True(loaded.Unreadable);
        Assert.Equal(string.Empty, loaded.Key);
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void EncryptionFailure_DoesNotWritePlaintext()
    {
        StreamKeyStore.Protector = new FailingProtector();
        const string key = "must-never-hit-disk";

        Assert.False(StreamKeyStore.TrySave(StreamKeySlot.Primary, key, out var error));
        Assert.Contains("encrypt", error, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(key, error, StringComparison.Ordinal);

        var path = StreamKeyStore.FilePath(StreamKeySlot.Primary);
        Assert.False(File.Exists(path));
        foreach (var file in Directory.GetFiles(_dir))
        {
            var raw = File.ReadAllText(file);
            Assert.DoesNotContain(key, raw, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void ProtectorThatReturnsPlaintext_IsRejected()
    {
        StreamKeyStore.Protector = new EchoProtector();
        const string key = "echo-plaintext-key";
        Assert.False(StreamKeyStore.TrySave(StreamKeySlot.Primary, key, out var error));
        Assert.DoesNotContain(key, error, StringComparison.Ordinal);
        Assert.False(File.Exists(StreamKeyStore.FilePath(StreamKeySlot.Primary)));
    }

    [Fact]
    public void ShortKey_AccidentalCiphertextSubstring_IsStillSaved()
    {
        StreamKeyStore.Protector = new PrefixingProtector();
        const string key = "ab";
        Assert.True(key.Length < StreamKeyStore.MinPlaintextScanBytes);
        Assert.True(StreamKeyStore.TrySave(StreamKeySlot.Primary, key, out var error), error);
        var loaded = StreamKeyStore.TryLoad(StreamKeySlot.Primary);
        Assert.True(loaded.Found);
        Assert.Equal(key, loaded.Key);
    }

    [Fact]
    public void LongerKey_EmbeddedInCiphertext_IsRejected()
    {
        StreamKeyStore.Protector = new PrefixingProtector();
        const string key = "long-enough-key";
        Assert.True(Encoding.UTF8.GetByteCount(key) >= StreamKeyStore.MinPlaintextScanBytes);
        Assert.False(StreamKeyStore.TrySave(StreamKeySlot.Primary, key, out var error));
        Assert.Contains("encrypt", error, StringComparison.OrdinalIgnoreCase);
        Assert.False(File.Exists(StreamKeyStore.FilePath(StreamKeySlot.Primary)));
    }

    [Fact]
    public void TransientReadFailure_KeepsBlobForRetry()
    {
        const string key = "locked-for-retry";
        Assert.True(StreamKeyStore.TrySave(StreamKeySlot.Primary, key, out _));
        var path = StreamKeyStore.FilePath(StreamKeySlot.Primary);

        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var loaded = StreamKeyStore.TryLoad(StreamKeySlot.Primary);
            Assert.False(loaded.Found);
            Assert.True(loaded.Unreadable);
            Assert.True(File.Exists(path));
        }

        var afterUnlock = StreamKeyStore.TryLoad(StreamKeySlot.Primary);
        Assert.True(afterUnlock.Found);
        Assert.Equal(key, afterUnlock.Key);
    }

    [Fact]
    public void Delete_ReportsSuccessWhenFileRemoved()
    {
        Assert.True(StreamKeyStore.TrySave(StreamKeySlot.Primary, "delete-ok", out _));
        Assert.True(StreamKeyStore.Delete(StreamKeySlot.Primary));
        Assert.False(File.Exists(StreamKeyStore.FilePath(StreamKeySlot.Primary)));
    }

    [Fact]
    public void SavePreferences_NeverWritesStreamKeys_EvenWhenReuseFlagsAreOn()
    {
        ConfigurationService.Save(new StreamPreferences
        {
            ServerUrl = "rtmp://localhost/live",
            SaveKeyForReuse = true,
            SaveAlsoKeyForReuse = true
        });
        Assert.True(StreamKeyStore.TrySave(StreamKeySlot.Primary, "json-must-not-see-this", out _));

        var raw = File.ReadAllText(ConfigurationService.ConfigFilePath);
        Assert.DoesNotContain("json-must-not-see-this", raw, StringComparison.Ordinal);
        PersistedPreferencesAssertions.AssertNoPersistedStreamSecrets(raw);
        Assert.Contains("SaveKeyForReuse", raw, StringComparison.Ordinal);
    }

    [Fact]
    public void DiagnosticRedactor_DoesNotNeedKeyFiles_AndMasksKnownKeys()
    {
        const string key = "redact-me-please";
        var message = DiagnosticRedactor.Redact("failed with " + key, key);
        Assert.DoesNotContain(key, message, StringComparison.Ordinal);
    }

    private sealed class FailingProtector : ISecretProtector
    {
        public byte[] Protect(byte[] plaintext)
            => throw new InvalidOperationException("protect failed for " + Encoding.UTF8.GetString(plaintext));

        public byte[] Unprotect(byte[] protectedBytes)
            => throw new InvalidOperationException("unprotect failed");
    }

    private sealed class EchoProtector : ISecretProtector
    {
        public byte[] Protect(byte[] plaintext) => plaintext.ToArray();

        public byte[] Unprotect(byte[] protectedBytes) => protectedBytes.ToArray();
    }

    /// <summary>Ciphertext embeds plaintext as a substring but is not an exact copy.</summary>
    private sealed class PrefixingProtector : ISecretProtector
    {
        public byte[] Protect(byte[] plaintext)
        {
            var result = new byte[plaintext.Length + 2];
            result[0] = 0xA5;
            Buffer.BlockCopy(plaintext, 0, result, 1, plaintext.Length);
            result[^1] = 0x5A;
            return result;
        }

        public byte[] Unprotect(byte[] protectedBytes)
        {
            var plaintext = new byte[protectedBytes.Length - 2];
            Buffer.BlockCopy(protectedBytes, 1, plaintext, 0, plaintext.Length);
            return plaintext;
        }
    }
}
