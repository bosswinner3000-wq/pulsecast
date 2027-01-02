using System.Security.Cryptography;

namespace PulseCast.App.Services;

/// <summary>
/// Windows DPAPI protector scoped to the current user. Failures throw; callers must
/// not fall back to writing plaintext.
/// </summary>
internal sealed class WindowsDpapiSecretProtector : ISecretProtector
{
    public byte[] Protect(byte[] plaintext)
    {
        ArgumentNullException.ThrowIfNull(plaintext);
        return ProtectedData.Protect(plaintext, optionalEntropy: null, DataProtectionScope.CurrentUser);
    }

    public byte[] Unprotect(byte[] protectedBytes)
    {
        ArgumentNullException.ThrowIfNull(protectedBytes);
        return ProtectedData.Unprotect(protectedBytes, optionalEntropy: null, DataProtectionScope.CurrentUser);
    }
}
