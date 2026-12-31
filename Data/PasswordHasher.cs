using System;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Isopoh.Cryptography.Argon2;

namespace GasAgencyManager.Data
{
    /// <summary>
    /// Password hashing and verification.
    /// New hashes use Argon2id. Legacy salted SHA-256 hashes remain verifiable
    /// so existing databases can upgrade on the next successful login.
    /// </summary>
    public static class PasswordHasher
    {
        // RFC 9106 / library defaults: 64 MiB memory, 3 iterations, 1 lane.
        public const int TimeCost = 3;
        public const int MemoryCostKiB = 65536;
        public const int Parallelism = 1;
        public const int HashLength = 32;

        private const int LegacySaltBytes = 16;
        private const int LegacyHashBytes = 32;

        private static readonly Regex Argon2idParams = new(
            @"^\$argon2id\$(?:v=\d+\$)?m=(\d+),t=(\d+),p=(\d+)\$",
            RegexOptions.CultureInvariant | RegexOptions.Compiled);

        public static (string SaltHex, string HashEncoded) HashPassword(string password)
        {
            var encoded = Argon2.Hash(
                password ?? string.Empty,
                timeCost: TimeCost,
                memoryCost: MemoryCostKiB,
                parallelism: Parallelism,
                type: Argon2Type.HybridAddressing,
                hashLength: HashLength);

            // Salt and parameters are stored inside the PHC-encoded Argon2id string.
            return (string.Empty, encoded);
        }

        public static bool VerifyPassword(string password, string saltHex, string storedHash)
        {
            password ??= string.Empty;
            storedHash ??= string.Empty;
            saltHex ??= string.Empty;

            if (IsArgon2Hash(storedHash))
            {
                try
                {
                    return Argon2.Verify(storedHash, password);
                }
                catch (Exception)
                {
                    return false;
                }
            }

            if (IsLegacySha256(saltHex, storedHash))
                return VerifyLegacySha256(password, saltHex, storedHash);

            return false;
        }

        public static bool NeedsRehash(string storedHash)
        {
            storedHash ??= string.Empty;
            if (!IsArgon2Hash(storedHash))
                return true;

            var match = Argon2idParams.Match(storedHash);
            if (!match.Success)
                return true;

            if (!int.TryParse(match.Groups[1].Value, out var memoryCost) ||
                !int.TryParse(match.Groups[2].Value, out var timeCost) ||
                !int.TryParse(match.Groups[3].Value, out var parallelism))
            {
                return true;
            }

            return memoryCost < MemoryCostKiB
                || timeCost < TimeCost
                || parallelism < Parallelism;
        }

        public static bool IsArgon2Hash(string storedHash) =>
            !string.IsNullOrEmpty(storedHash) &&
            storedHash.StartsWith("$argon2id$", StringComparison.Ordinal);

        public static bool IsLegacySha256(string saltHex, string storedHash)
        {
            if (!TryFromHex(saltHex, out var salt) || salt.Length != LegacySaltBytes)
                return false;
            if (!TryFromHex(storedHash, out var hash) || hash.Length != LegacyHashBytes)
                return false;
            return true;
        }

        /// <summary>
        /// Recreates the previous salted SHA-256 scheme so existing databases can still log in.
        /// </summary>
        private static (string SaltHex, string HashHex) HashLegacySha256(string password, byte[] salt)
        {
            using var sha = SHA256.Create();
            var pwBytes = Encoding.UTF8.GetBytes(password ?? string.Empty);
            var combined = new byte[salt.Length + pwBytes.Length];
            Buffer.BlockCopy(salt, 0, combined, 0, salt.Length);
            Buffer.BlockCopy(pwBytes, 0, combined, salt.Length, pwBytes.Length);
            var hash = sha.ComputeHash(combined);
            return (ToHex(salt), ToHex(hash));
        }

        private static bool VerifyLegacySha256(string password, string saltHex, string expectedHashHex)
        {
            if (!TryFromHex(saltHex, out var salt) || !TryFromHex(expectedHashHex, out var expected))
                return false;

            var (_, actualHashHex) = HashLegacySha256(password, salt);
            if (!TryFromHex(actualHashHex, out var actual) || actual.Length != expected.Length)
                return false;

            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }

        private static string ToHex(byte[] bytes)
        {
            var sb = new StringBuilder(bytes.Length * 2);
            foreach (var b in bytes) sb.Append(b.ToString("x2"));
            return sb.ToString();
        }

        private static bool TryFromHex(string hex, out byte[] bytes)
        {
            bytes = Array.Empty<byte>();
            if (string.IsNullOrWhiteSpace(hex) || hex.Length % 2 != 0)
                return false;

            try
            {
                var parsed = new byte[hex.Length / 2];
                for (int i = 0; i < parsed.Length; i++)
                    parsed[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
                bytes = parsed;
                return true;
            }
            catch (FormatException)
            {
                return false;
            }
        }
    }
}
