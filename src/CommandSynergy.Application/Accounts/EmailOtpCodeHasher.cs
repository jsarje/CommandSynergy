using System.Security.Cryptography;
using System.Text;
using CommandSynergy.Domain.Accounts;

namespace CommandSynergy.Application.Accounts;

/// <summary>
/// Computes keyed verification hashes for one-time email codes.
/// </summary>
public static class EmailOtpCodeHasher
{
    /// <summary>
    /// Computes a keyed digest bound to one challenge and normalized email address.
    /// </summary>
    /// <param name="key">The server-side key material.</param>
    /// <param name="challengeId">The challenge identifier.</param>
    /// <param name="emailAddress">The normalized email address.</param>
    /// <param name="code">The one-time code to protect.</param>
    /// <returns>The SHA-256 HMAC digest for verification.</returns>
    public static byte[] ComputeHash(ReadOnlySpan<byte> key, Guid challengeId, EmailAddress emailAddress, string code)
    {
        var material = Encoding.UTF8.GetBytes($"{challengeId:N}:{emailAddress.Value}:{code}");
        return HMACSHA256.HashData(key, material);
    }

    /// <summary>
    /// Checks a candidate code against its stored digest using a fixed-time comparison.
    /// </summary>
    /// <param name="key">The server-side key material.</param>
    /// <param name="challengeId">The challenge identifier.</param>
    /// <param name="emailAddress">The normalized email address.</param>
    /// <param name="code">The candidate one-time code.</param>
    /// <param name="expectedHash">The digest stored for the challenge.</param>
    /// <returns><see langword="true"/> when the candidate matches the stored digest.</returns>
    public static bool VerifyCode(
        ReadOnlySpan<byte> key,
        Guid challengeId,
        EmailAddress emailAddress,
        string code,
        ReadOnlySpan<byte> expectedHash)
    {
        if (expectedHash.Length != 32)
        {
            return false;
        }

        var actualHash = ComputeHash(key, challengeId, emailAddress, code);
        return CryptographicOperations.FixedTimeEquals(actualHash, expectedHash);
    }
}
