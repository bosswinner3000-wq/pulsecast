using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using PulseCast.App.Services;

namespace PulseCast.App.Capture.Phone;

/// <summary>
/// Self-signed certificate for the local phone camera page. It is created on this PC and
/// reused, so a phone that accepted it is not asked again. The private key reaches disk
/// only as DPAPI ciphertext.
/// </summary>
internal sealed class LocalHttpsCertificate
{
    internal const string FileName = "pulsecast.phone-https.dpapi";

    // Apple rejects TLS server certificates valid for more than 825 days.
    internal static readonly TimeSpan Lifetime = TimeSpan.FromDays(800);
    private static readonly TimeSpan RenewBefore = TimeSpan.FromDays(7);

    private readonly string _path;
    private readonly ISecretProtector _protector;

    public LocalHttpsCertificate(string? directory = null, ISecretProtector? protector = null)
    {
        _path = Path.Combine(directory ?? AppDataPaths.DataDirectory, FileName);
        _protector = protector ?? new WindowsDpapiSecretProtector();
    }

    public X509Certificate2 LoadOrCreate(IPAddress address)
    {
        var existing = TryLoad();
        if (existing is not null)
        {
            if (existing.HasPrivateKey
                && existing.NotAfter.ToUniversalTime() > DateTime.UtcNow + RenewBefore
                && existing.MatchesHostname(address.ToString(), allowWildcards: false, allowCommonName: false))
            {
                return existing;
            }

            existing.Dispose();
        }

        var pfx = Create(address);
        try
        {
            TrySave(pfx);
            return Import(pfx);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(pfx);
        }
    }

    private X509Certificate2? TryLoad()
    {
        byte[]? pfx = null;
        try
        {
            if (!File.Exists(_path))
            {
                return null;
            }

            pfx = _protector.Unprotect(File.ReadAllBytes(_path));
            return Import(pfx);
        }
        catch (Exception ex) when (ex is CryptographicException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
        finally
        {
            if (pfx is not null)
            {
                CryptographicOperations.ZeroMemory(pfx);
            }
        }
    }

    private void TrySave(byte[] pfx)
    {
        var temp = $"{_path}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllBytes(temp, _protector.Protect(pfx));
            File.Move(temp, _path, overwrite: true);
        }
        catch (Exception ex) when (ex is CryptographicException or IOException or UnauthorizedAccessException)
        {
            // Keep using the certificate from memory for this run. Never write it unprotected.
            try { File.Delete(temp); }
            catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { }
        }
    }

    // Windows TLS needs a key held by the OS key store. Without PersistKeySet that
    // temporary copy is removed when the certificate is disposed.
    private static X509Certificate2 Import(byte[] pfx) =>
        X509CertificateLoader.LoadPkcs12(pfx, password: null, X509KeyStorageFlags.UserKeySet);

    private static byte[] Create(IPAddress address)
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest(
            "CN=PulseCast local phone camera",
            key,
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);
        var names = new SubjectAlternativeNameBuilder();
        names.AddIpAddress(address);
        request.CertificateExtensions.Add(names.Build());
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(
            X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
            new OidCollection { new Oid("1.3.6.1.5.5.7.3.1") }, false));

        var now = DateTimeOffset.UtcNow;
        using var created = request.CreateSelfSigned(now.AddDays(-1), now + Lifetime);
        return created.Export(X509ContentType.Pkcs12);
    }
}
