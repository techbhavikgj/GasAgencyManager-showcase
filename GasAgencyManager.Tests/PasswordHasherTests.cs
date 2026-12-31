using System.Security.Cryptography;
using System.Text;
using GasAgencyManager.Data;
using Isopoh.Cryptography.Argon2;

namespace GasAgencyManager.Tests;

public class PasswordHasherTests
{
    [Fact]
    public void HashPassword_ProducesArgon2idEncodingWithUniqueSalts()
    {
        var (_, first) = PasswordHasher.HashPassword("correct horse battery staple");
        var (_, second) = PasswordHasher.HashPassword("correct horse battery staple");

        Assert.StartsWith("$argon2id$", first);
        Assert.StartsWith("$argon2id$", second);
        Assert.Contains($"m={PasswordHasher.MemoryCostKiB}", first);
        Assert.Contains($"t={PasswordHasher.TimeCost}", first);
        Assert.Contains($"p={PasswordHasher.Parallelism}", first);
        Assert.NotEqual(first, second);
        Assert.False(PasswordHasher.NeedsRehash(first));
    }

    [Fact]
    public void VerifyPassword_AcceptsMatchingArgon2idHashAndRejectsWrongPassword()
    {
        var (saltHex, hash) = PasswordHasher.HashPassword("agency-secret");

        Assert.True(PasswordHasher.VerifyPassword("agency-secret", saltHex, hash));
        Assert.False(PasswordHasher.VerifyPassword("wrong-password", saltHex, hash));
    }

    [Fact]
    public void VerifyPassword_AcceptsLegacySaltedSha256Hashes()
    {
        var (saltHex, hashHex) = CreateLegacySha256("legacy-password");

        Assert.True(PasswordHasher.IsLegacySha256(saltHex, hashHex));
        Assert.True(PasswordHasher.NeedsRehash(hashHex));
        Assert.True(PasswordHasher.VerifyPassword("legacy-password", saltHex, hashHex));
        Assert.False(PasswordHasher.VerifyPassword("other-password", saltHex, hashHex));
    }

    [Fact]
    public void NeedsRehash_IsTrueForWeakerArgon2idParameters()
    {
        var weakHash = Argon2.Hash(
            "agency-secret",
            timeCost: 1,
            memoryCost: 8192,
            parallelism: 1,
            type: Argon2Type.HybridAddressing,
            hashLength: 32);

        Assert.True(PasswordHasher.VerifyPassword("agency-secret", string.Empty, weakHash));
        Assert.True(PasswordHasher.NeedsRehash(weakHash));
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("not-hex", "also-not-hex")]
    [InlineData("abcd", "$argon2i$v=19$m=65536,t=3,p=1$c2FsdHNhbHQ$aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    [InlineData("", "$argon2id$malformed")]
    public void VerifyPassword_RejectsUnknownOrMalformedStoredValues(string saltHex, string storedHash)
    {
        Assert.False(PasswordHasher.VerifyPassword("anything", saltHex, storedHash));
    }

    internal static (string SaltHex, string HashHex) CreateLegacySha256(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        using var sha = SHA256.Create();
        var pwBytes = Encoding.UTF8.GetBytes(password);
        var combined = new byte[salt.Length + pwBytes.Length];
        Buffer.BlockCopy(salt, 0, combined, 0, salt.Length);
        Buffer.BlockCopy(pwBytes, 0, combined, salt.Length, pwBytes.Length);
        return (Convert.ToHexString(salt).ToLowerInvariant(), Convert.ToHexString(sha.ComputeHash(combined)).ToLowerInvariant());
    }
}
