using System.Security.Cryptography;
using System.Text;

namespace CalendarService.Services;

/// <summary>
/// AES-GCM encryption for stored provider tokens/passwords. The key is derived
/// from Jwt:Key (already a required deployment secret, 32+ chars), so no extra
/// key management is needed for a single-host deployment. Changing Jwt:Key
/// invalidates stored tokens — users simply reconnect.
/// </summary>
public class TokenProtector(IConfiguration configuration)
{
    private readonly byte[] _key = SHA256.HashData(Encoding.UTF8.GetBytes(
        (configuration["Jwt:Key"] ?? "dev") + ":calendar-sync"));

    public string Protect(string plaintext)
    {
        var nonce = RandomNumberGenerator.GetBytes(12);
        var cipher = new byte[plaintext.Length];
        var tag = new byte[16];
        using var aes = new AesGcm(_key, 16);
        aes.Encrypt(nonce, Encoding.UTF8.GetBytes(plaintext), cipher, tag);
        return Convert.ToBase64String(nonce.Concat(cipher).Concat(tag).ToArray());
    }

    public string? Unprotect(string? stored)
    {
        if (string.IsNullOrEmpty(stored)) return null;
        try
        {
            var all = Convert.FromBase64String(stored);
            var nonce = all[..12];
            var tag = all[^16..];
            var cipher = all[12..^16];
            var plain = new byte[cipher.Length];
            using var aes = new AesGcm(_key, 16);
            aes.Decrypt(nonce, cipher, tag, plain);
            return Encoding.UTF8.GetString(plain);
        }
        catch (CryptographicException)
        {
            return null; // key rotated or corrupt ciphertext -> caller treats as disconnected
        }
    }
}
