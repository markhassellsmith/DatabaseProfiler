using DatabaseProfiler.App.Models;
using DatabaseProfiler.App.Services.Connections;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DatabaseProfiler.Tests;

[TestClass]
public sealed class SavedConnectionStoreTests
{
    private const string TestScopeId = "test-user-1";
    private const string OtherScopeId = "test-user-2";

    private string _tempDirectory = string.Empty;
    private string _profilesDirectoryPath = string.Empty;

    [TestInitialize]
    public void Initialize()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), "DatabaseProfiler.Tests", nameof(SavedConnectionStoreTests), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDirectory);
        _profilesDirectoryPath = Path.Combine(_tempDirectory, "profiles");
        Directory.CreateDirectory(_profilesDirectoryPath);
    }

    [TestCleanup]
    public void Cleanup()
    {
        if (Directory.Exists(_tempDirectory))
        {
            Directory.Delete(_tempDirectory, true);
        }
    }

    [TestMethod]
    public void SaveAndLoadProfile_RoundTripsEncryptedPayload()
    {
        var store = CreateStore();
        var payload = new SavedConnectionPayload
        {
            ProviderType = DatabaseProviderType.Oracle,
            AuthenticationMethod = AuthenticationMethod.SqlServer,
            ServerName = "192.168.56.101:1521/FREEPDB1",
            UserName = "SYSTEM",
            Password = "Oracle123"
        };

        var savedProfile = store.SaveNewProfile(TestScopeId, "Local Oracle", payload);

        var profiles = store.ListProfiles(TestScopeId);
        var loadedPayload = store.LoadPayload(TestScopeId, savedProfile.Id);

        Assert.AreEqual(1, profiles.Count);
        Assert.AreEqual("Local Oracle", profiles[0].Name);
        Assert.AreEqual(DatabaseProviderType.Oracle, loadedPayload.ProviderType);
        Assert.AreEqual(AuthenticationMethod.SqlServer, loadedPayload.AuthenticationMethod);
        Assert.AreEqual("192.168.56.101:1521/FREEPDB1", loadedPayload.ServerName);
        Assert.AreEqual("SYSTEM", loadedPayload.UserName);
        Assert.AreEqual("Oracle123", loadedPayload.Password);
    }

    [TestMethod]
    public void SaveNewProfile_DoesNotPersistPasswordAsPlainText()
    {
        var store = CreateStore();

        store.SaveNewProfile(TestScopeId, "Secure Profile", new SavedConnectionPayload
        {
            ProviderType = DatabaseProviderType.PostgreSql,
            AuthenticationMethod = AuthenticationMethod.SqlServer,
            ServerName = "localhost:5432/postgres",
            UserName = "postgres",
            Password = "SuperSecret!"
        });

        var profileFiles = Directory.EnumerateFiles(_profilesDirectoryPath, "*.dbpc", SearchOption.AllDirectories).ToArray();
        Assert.AreEqual(1, profileFiles.Length);

        var fileName = Path.GetFileName(profileFiles[0]);
        var fileText = File.ReadAllText(profileFiles[0]);

        Assert.IsTrue(fileText.StartsWith("dpapi-user:", StringComparison.Ordinal));
        Assert.IsFalse(fileName.Contains("Secure", StringComparison.OrdinalIgnoreCase));
        Assert.IsFalse(fileName.Contains("postgres", StringComparison.OrdinalIgnoreCase));
        Assert.IsFalse(fileText.Contains("SuperSecret!", StringComparison.Ordinal));
        Assert.IsFalse(fileText.Contains("postgres", StringComparison.Ordinal));
    }

    [TestMethod]
    public void LoadPayload_Throws_WhenDpapiEnvelopeIsInvalid()
    {
        var store = CreateStore();
        var profile = store.SaveNewProfile(TestScopeId, "Dpapi Broken", new SavedConnectionPayload
        {
            ProviderType = DatabaseProviderType.MySql,
            AuthenticationMethod = AuthenticationMethod.SqlServer,
            ServerName = "localhost:3306/mysql",
            UserName = "root",
            Password = "password"
        });

        var profileFilePath = Directory.EnumerateFiles(_profilesDirectoryPath, "*.dbpc", SearchOption.AllDirectories)
            .Single();

        File.WriteAllText(profileFilePath, "dpapi-user:not-base64");

        try
        {
            _ = store.LoadPayload(TestScopeId, profile.Id);
            Assert.Fail("Expected InvalidOperationException for invalid DPAPI envelope.");
        }
        catch (InvalidOperationException ex)
        {
            StringAssert.Contains(ex.Message, "could not be decrypted");
        }
    }

    [TestMethod]
    public void SaveNewProfile_ThrowsOnDuplicateName_IgnoringCase()
    {
        var store = CreateStore();

        store.SaveNewProfile(TestScopeId, "Dev SQL", new SavedConnectionPayload
        {
            ProviderType = DatabaseProviderType.SqlServer,
            AuthenticationMethod = AuthenticationMethod.WindowsTrustedPassThrough,
            ServerName = "."
        });

        try
        {
            store.SaveNewProfile(TestScopeId, "dev sql", new SavedConnectionPayload
            {
                ProviderType = DatabaseProviderType.SqlServer,
                AuthenticationMethod = AuthenticationMethod.WindowsTrustedPassThrough,
                ServerName = "."
            });

            Assert.Fail("Expected InvalidOperationException for duplicate saved connection name.");
        }
        catch (InvalidOperationException)
        {
        }
    }

    [TestMethod]
    public void LoadPayload_Throws_WhenEncryptedPayloadIsCorrupted()
    {
        var store = CreateStore();
        var profile = store.SaveNewProfile(TestScopeId, "Corrupt Me", new SavedConnectionPayload
        {
            ProviderType = DatabaseProviderType.MySql,
            AuthenticationMethod = AuthenticationMethod.SqlServer,
            ServerName = "localhost:3306/mysql",
            UserName = "root",
            Password = "password"
        });

        var profileFilePath = Directory.EnumerateFiles(_profilesDirectoryPath, "*.dbpc", SearchOption.AllDirectories)
            .Single();

        File.WriteAllText(profileFilePath, "not-valid-cipher-text");

        try
        {
            _ = store.LoadPayload(TestScopeId, profile.Id);
            Assert.Fail("Expected InvalidOperationException for corrupted encrypted payload.");
        }
        catch (InvalidOperationException ex)
        {
            StringAssert.Contains(ex.Message, "could not be decrypted");
        }
    }

    [TestMethod]
    public void UpdateProfile_UpdatesNameAndPayload()
    {
        var store = CreateStore();
        var profile = store.SaveNewProfile(TestScopeId, "Original", new SavedConnectionPayload
        {
            ProviderType = DatabaseProviderType.SqlServer,
            AuthenticationMethod = AuthenticationMethod.WindowsTrustedPassThrough,
            ServerName = "."
        });

        var updated = store.UpdateProfile(TestScopeId, profile.Id, "Updated", new SavedConnectionPayload
        {
            ProviderType = DatabaseProviderType.Oracle,
            AuthenticationMethod = AuthenticationMethod.SqlServer,
            ServerName = "192.168.56.101:1521/FREEPDB1",
            UserName = "SYSTEM",
            Password = "Oracle123"
        });

        var loaded = store.LoadPayload(TestScopeId, profile.Id);

        Assert.AreEqual("Updated", updated.Name);
        Assert.AreEqual(DatabaseProviderType.Oracle, loaded.ProviderType);
        Assert.AreEqual(AuthenticationMethod.SqlServer, loaded.AuthenticationMethod);
        Assert.AreEqual("192.168.56.101:1521/FREEPDB1", loaded.ServerName);
        Assert.AreEqual("SYSTEM", loaded.UserName);
        Assert.AreEqual("Oracle123", loaded.Password);
    }

    [TestMethod]
    public void UpdateProfile_ThrowsOnDuplicateName_IgnoringCase()
    {
        var store = CreateStore();
        _ = store.SaveNewProfile(TestScopeId, "First", new SavedConnectionPayload
        {
            ProviderType = DatabaseProviderType.SqlServer,
            AuthenticationMethod = AuthenticationMethod.WindowsTrustedPassThrough,
            ServerName = "."
        });

        var second = store.SaveNewProfile(TestScopeId, "Second", new SavedConnectionPayload
        {
            ProviderType = DatabaseProviderType.PostgreSql,
            AuthenticationMethod = AuthenticationMethod.SqlServer,
            ServerName = "localhost:5432/postgres",
            UserName = "postgres",
            Password = "pw"
        });

        try
        {
            store.UpdateProfile(TestScopeId, second.Id, "first", new SavedConnectionPayload
            {
                ProviderType = DatabaseProviderType.PostgreSql,
                AuthenticationMethod = AuthenticationMethod.SqlServer,
                ServerName = "localhost:5432/postgres",
                UserName = "postgres",
                Password = "pw"
            });

            Assert.Fail("Expected InvalidOperationException for duplicate saved connection name during update.");
        }
        catch (InvalidOperationException)
        {
        }
    }

    [TestMethod]
    public void DeleteProfile_RemovesProfile()
    {
        var store = CreateStore();
        var profile = store.SaveNewProfile(TestScopeId, "Delete Me", new SavedConnectionPayload
        {
            ProviderType = DatabaseProviderType.IBMDb2,
            AuthenticationMethod = AuthenticationMethod.SqlServer,
            ServerName = "db2server:25000/sample",
            UserName = "db2user",
            Password = "db2pass"
        });

        store.DeleteProfile(TestScopeId, profile.Id);

        var profiles = store.ListProfiles(TestScopeId);
        Assert.AreEqual(0, profiles.Count);
    }

    [TestMethod]
    public void ListProfiles_IsScopedPerUser()
    {
        var store = CreateStore();

        _ = store.SaveNewProfile(TestScopeId, "Scope One", new SavedConnectionPayload
        {
            ProviderType = DatabaseProviderType.SqlServer,
            AuthenticationMethod = AuthenticationMethod.WindowsTrustedPassThrough,
            ServerName = "."
        });

        _ = store.SaveNewProfile(OtherScopeId, "Scope Two", new SavedConnectionPayload
        {
            ProviderType = DatabaseProviderType.PostgreSql,
            AuthenticationMethod = AuthenticationMethod.SqlServer,
            ServerName = "localhost:5432/postgres",
            UserName = "postgres",
            Password = "pw"
        });

        var firstScopeProfiles = store.ListProfiles(TestScopeId);
        var secondScopeProfiles = store.ListProfiles(OtherScopeId);

        Assert.AreEqual(1, firstScopeProfiles.Count);
        Assert.AreEqual("Scope One", firstScopeProfiles[0].Name);

        Assert.AreEqual(1, secondScopeProfiles.Count);
        Assert.AreEqual("Scope Two", secondScopeProfiles[0].Name);
    }

    private SavedConnectionStore CreateStore()
    {
        var dataProtectionProvider = DataProtectionProvider.Create(new DirectoryInfo(Path.Combine(_tempDirectory, "keys")),
            options => options.SetApplicationName("DatabaseProfiler.Tests.SavedConnections"));

        var options = Options.Create(new SavedConnectionsOptions
        {
            ProfilesDirectoryPath = _profilesDirectoryPath
        });

        return new SavedConnectionStore(dataProtectionProvider, options);
    }
}
