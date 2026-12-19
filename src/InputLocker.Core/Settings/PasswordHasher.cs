using System;
using System.Security.Cryptography;
using System.Text;

namespace InputLocker.Core.Settings;

/// <summary>
/// PBKDF2-HMAC-SHA256 password hashing with a random per-hash salt and constant-time
/// verification. Hashes and salts are exposed as Base64 so they can be persisted as JSON
/// strings; the plaintext is never written to disk.
/// </summary>
public static class PasswordHasher
{
    private const int Iterations = 100_000;
    private const int SaltSize = 16;
    private const int HashSize = 32;

    /// <summary>Derive a fresh salted hash for <paramref name="plaintext"/>.</summary>
    public static (string Hash, string Salt) Hash(string plaintext)
    {
        ArgumentNullException.ThrowIfNull(plaintext);

        byte[] salt = RandomNumberGenerator.GetBytes(SaltSize);
        byte[] hash = Derive(plaintext, salt);

        return (Convert.ToBase64String(hash), Convert.ToBase64String(salt));
    }

    /// <summary>
    /// Verify <paramref name="candidate"/> against a stored hash and salt using a constant-time
    /// comparison. Returns false for malformed stored values rather than throwing.
    /// </summary>
    public static bool Verify(string candidate, string hash, string salt)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        ArgumentNullException.ThrowIfNull(hash);
        ArgumentNullException.ThrowIfNull(salt);

        byte[] expectedHash;
        byte[] saltBytes;
        try
        {
            expectedHash = Convert.FromBase64String(hash);
            saltBytes = Convert.FromBase64String(salt);
        }
        catch (FormatException)
        {
            return false;
        }

        if (expectedHash.Length != HashSize || saltBytes.Length != SaltSize)
            return false;

        byte[] actual = Derive(candidate, saltBytes);
        return CryptographicOperations.FixedTimeEquals(actual, expectedHash);
    }

    private static byte[] Derive(string plaintext, byte[] salt)
    {
        using var pbkdf2 = new Rfc2898DeriveBytes(
            plaintext, salt, Iterations, HashAlgorithmName.SHA256);
        return pbkdf2.GetBytes(HashSize);
    }
}
