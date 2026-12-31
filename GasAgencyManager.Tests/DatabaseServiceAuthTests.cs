using GasAgencyManager.Data;
using GasAgencyManager.Models;
using Microsoft.Data.Sqlite;

namespace GasAgencyManager.Tests;

public class DatabaseServiceAuthTests : IDisposable
{
    private readonly string _dbPath;
    private readonly DatabaseService _db;

    public DatabaseServiceAuthTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"gam-auth-{Guid.NewGuid():N}.db");
        _db = new DatabaseService($"Data Source={_dbPath}");
        _db.InitializeDatabase();
    }

    [Fact]
    public void EnsureDefaultUsers_StoresArgon2idHashes()
    {
        _db.EnsureDefaultUsers();

        var stored = ReadStoredHash("owner");
        Assert.True(PasswordHasher.IsArgon2Hash(stored.HashHex));
        Assert.False(PasswordHasher.NeedsRehash(stored.HashHex));
        var seedPassword = Environment.GetEnvironmentVariable("GAM_OWNER_PASSWORD");
        if (string.IsNullOrEmpty(seedPassword)) seedPassword = "CHANGE_ME";

        Assert.NotNull(_db.Authenticate("owner", seedPassword));
        Assert.Null(_db.Authenticate("owner", "wrong-password"));
    }

    [Fact]
    public void Authenticate_UpgradesLegacySha256HashOnSuccessfulLogin()
    {
        InsertLegacyUser("legacy-owner", "legacy-password", UserRole.Owner);

        var before = ReadStoredHash("legacy-owner");
        Assert.True(PasswordHasher.IsLegacySha256(before.SaltHex, before.HashHex));

        var user = _db.Authenticate("legacy-owner", "legacy-password");
        Assert.NotNull(user);
        Assert.Equal("legacy-owner", user!.Username);
        Assert.Equal(UserRole.Owner, user.Role);

        var after = ReadStoredHash("legacy-owner");
        Assert.True(PasswordHasher.IsArgon2Hash(after.HashHex));
        Assert.False(PasswordHasher.NeedsRehash(after.HashHex));
        Assert.NotNull(_db.Authenticate("legacy-owner", "legacy-password"));
        Assert.Null(_db.Authenticate("legacy-owner", "wrong-password"));
    }

    [Fact]
    public void Authenticate_DoesNotUpgradeLegacyHashWhenPasswordIsWrong()
    {
        InsertLegacyUser("legacy-manager", "legacy-password", UserRole.Manager);

        Assert.Null(_db.Authenticate("legacy-manager", "wrong-password"));

        var stored = ReadStoredHash("legacy-manager");
        Assert.True(PasswordHasher.IsLegacySha256(stored.SaltHex, stored.HashHex));
    }

    public void Dispose()
    {
        try
        {
            if (File.Exists(_dbPath)) File.Delete(_dbPath);
            var wal = _dbPath + "-wal";
            var shm = _dbPath + "-shm";
            if (File.Exists(wal)) File.Delete(wal);
            if (File.Exists(shm)) File.Delete(shm);
        }
        catch (IOException)
        {
            // Temp files are cleaned up by the OS if a handle is still open.
        }
    }

    private void InsertLegacyUser(string username, string password, UserRole role)
    {
        var (saltHex, hashHex) = PasswordHasherTests.CreateLegacySha256(password);
        using var connection = new SqliteConnection($"Data Source={_dbPath}");
        connection.Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "INSERT INTO Users (Username, PasswordSaltHex, PasswordHashHex, Role) VALUES (@u, @s, @h, @r);";
        cmd.Parameters.AddWithValue("@u", username);
        cmd.Parameters.AddWithValue("@s", saltHex);
        cmd.Parameters.AddWithValue("@h", hashHex);
        cmd.Parameters.AddWithValue("@r", (int)role);
        cmd.ExecuteNonQuery();
    }

    private (string SaltHex, string HashHex) ReadStoredHash(string username)
    {
        using var connection = new SqliteConnection($"Data Source={_dbPath}");
        connection.Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT PasswordSaltHex, PasswordHashHex FROM Users WHERE Username=@u;";
        cmd.Parameters.AddWithValue("@u", username);
        using var reader = cmd.ExecuteReader();
        Assert.True(reader.Read());
        return (reader.GetString(0), reader.GetString(1));
    }
}
