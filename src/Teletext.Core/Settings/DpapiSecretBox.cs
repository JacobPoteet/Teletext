using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;

namespace Teletext.Core.Settings;

/// <summary>Windows DPAPI for the current user: only the signed-in Windows account can open the secrets.</summary>
[SupportedOSPlatform("windows")]
public sealed class DpapiSecretBox : ISecretBox
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("Teletext settings");

    public string Seal(string plain) =>
        Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(plain), Entropy, DataProtectionScope.CurrentUser));

    public string Open(string sealedText)
    {
        try
        {
            return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(sealedText), Entropy, DataProtectionScope.CurrentUser));
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            return "";
        }
    }
}
