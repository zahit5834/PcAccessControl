using System.Security.Cryptography;
using System.Text;

namespace PcAccessControl.Shared;

public static class HmacSigner
{
    public static string ComputeBodySha256Hex(byte[]? bodyBytes)
    {
        if (bodyBytes is null || bodyBytes.Length == 0)
        {
            return Convert.ToHexString(SHA256.HashData(Array.Empty<byte>())).ToLowerInvariant();
        }

        return Convert.ToHexString(SHA256.HashData(bodyBytes)).ToLowerInvariant();
    }

    public static string BuildCanonicalString(
        string httpMethod,
        string pathAndQuery,
        long unixTimestampSeconds,
        string bodySha256Hex)
    {
        return $"{httpMethod.ToUpperInvariant()}\n{pathAndQuery}\n{unixTimestampSeconds}\n{bodySha256Hex}";
    }

    public static string ComputeSignatureHex(
        string secret,
        string httpMethod,
        string pathAndQuery,
        long unixTimestampSeconds,
        byte[]? bodyBytes)
    {
        var bodyHash = ComputeBodySha256Hex(bodyBytes);
        var canonical = BuildCanonicalString(httpMethod, pathAndQuery, unixTimestampSeconds, bodyHash);
        var keyBytes = Encoding.UTF8.GetBytes(secret);
        var dataBytes = Encoding.UTF8.GetBytes(canonical);
        using var hmac = new HMACSHA256(keyBytes);
        var sig = hmac.ComputeHash(dataBytes);
        return Convert.ToHexString(sig).ToLowerInvariant();
    }

    public static bool VerifySignatureHex(
        string secret,
        string httpMethod,
        string pathAndQuery,
        long unixTimestampSeconds,
        byte[]? bodyBytes,
        string providedHexSignature)
    {
        if (string.IsNullOrWhiteSpace(secret) || string.IsNullOrWhiteSpace(providedHexSignature))
        {
            return false;
        }

        var expected = ComputeSignatureHex(secret, httpMethod, pathAndQuery, unixTimestampSeconds, bodyBytes);
        var expectedBytes = Encoding.UTF8.GetBytes(expected);
        var providedBytes = Encoding.UTF8.GetBytes(providedHexSignature.Trim().ToLowerInvariant());

        return expectedBytes.Length == providedBytes.Length &&
               CryptographicOperations.FixedTimeEquals(expectedBytes, providedBytes);
    }
}
