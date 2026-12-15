using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace ConsulensHub.Core.Modules.Cases;

/// <summary>
/// The Platform's key towards the Hub (API §7, SECURITY §12): kept only as SHA-256 hashes (hex), several at once for rotation.
/// Section "PlatformInbound": a server secret (environment variables), never in the repository. Without hashes the API answers 401 to everyone.
/// </summary>
public sealed class PlatformInboundOptions
{
    public const string SectionName = "PlatformInbound";

    public string[] KeyHashes { get; set; } = [];

    /// <summary>Addresses allowed to call (the Platform server). Empty = left to the IIS restriction (D-061).</summary>
    public string[] AllowedAddresses { get; set; } = [];

    public bool IsValidKey(string? presented)
    {
        if (string.IsNullOrEmpty(presented) || KeyHashes.Length == 0) return false;
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(presented));
        var valid = false;
        foreach (var expected in KeyHashes)
        {
            byte[] bytes;
            try { bytes = Convert.FromHexString(expected.Trim()); }
            catch (FormatException) { continue; }
            // Compare every configured key in constant time: no early exit tells which one almost matched.
            valid |= bytes.Length == hash.Length && CryptographicOperations.FixedTimeEquals(bytes, hash);
        }
        return valid;
    }

    public bool IsAllowedAddress(IPAddress? address)
    {
        if (AllowedAddresses.Length == 0) return true;
        if (address is null) return false;
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        return AllowedAddresses.Any(a => IPAddress.TryParse(a.Trim(), out var allowed) && allowed.Equals(address));
    }
}
