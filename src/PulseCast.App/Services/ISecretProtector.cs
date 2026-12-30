namespace PulseCast.App.Services;

/// <summary>
/// Protects and unprotects secret bytes. Implementations must never return plaintext
/// when protection fails.
/// </summary>
internal interface ISecretProtector
{
    byte[] Protect(byte[] plaintext);

    byte[] Unprotect(byte[] protectedBytes);
}
