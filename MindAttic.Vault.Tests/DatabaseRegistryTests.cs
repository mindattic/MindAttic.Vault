using System.Data.Common;
using Microsoft.Extensions.Configuration;
using MindAttic.Vault.Configuration;
using MindAttic.Vault.Databases;
using NUnit.Framework;

namespace MindAttic.Vault.Tests;

[TestFixture]
public class DatabaseRegistryTests
{
    private const string Secret = "s3cr3t-P@ss;word";

    private static DbConnectionStringBuilder Parse(string connectionString) => new() { ConnectionString = connectionString };

    private static DatabaseRegistry Registry(TempDirectory tmp) => new(tmp.Combine(DatabaseRegistry.Bucket));

    [Test]
    public void Sql_login_resolves_with_encryption_and_trust_from_the_entry()
    {
        using var tmp = new TempDirectory();
        var registry = Registry(tmp);
        registry.Set("Prose", new DatabaseEntry("100.64.0.7", "Prose") { Port = 1433, User = "mesh_omni", Password = Secret, TrustServerCertificate = true });

        var cs = Parse(registry.Resolve("Prose", "TestApp")!);

        Assert.That(cs["Server"], Is.EqualTo("100.64.0.7,1433"));
        Assert.That(cs["Database"], Is.EqualTo("Prose"));
        Assert.That(cs["User ID"], Is.EqualTo("mesh_omni"));
        Assert.That(cs["Password"], Is.EqualTo(Secret));
        Assert.That(cs["Encrypt"], Is.EqualTo("True"));
        Assert.That(cs["TrustServerCertificate"], Is.EqualTo("True"));
        Assert.That(cs["Connect Timeout"], Is.EqualTo(DatabaseRegistry.DefaultConnectTimeoutSeconds.ToString()));
        Assert.That(cs["Application Name"], Is.EqualTo("TestApp"));
        Assert.That(cs.ContainsKey("Integrated Security"), Is.False);
    }

    [Test]
    public void No_user_resolves_to_integrated_security_without_a_port()
    {
        using var tmp = new TempDirectory();
        var registry = Registry(tmp);
        registry.Set("Tickets", new DatabaseEntry("localhost", "Tickets") { ConnectTimeout = 5 });

        var cs = Parse(registry.Resolve("Tickets")!);

        Assert.That(cs["Server"], Is.EqualTo("localhost"));
        Assert.That(cs["Integrated Security"], Is.EqualTo("True"));
        Assert.That(cs.ContainsKey("User ID"), Is.False);
        Assert.That(cs.ContainsKey("Password"), Is.False);
        Assert.That(cs["TrustServerCertificate"], Is.EqualTo("False"));
        Assert.That(cs["Connect Timeout"], Is.EqualTo("5"));
        Assert.That(cs.ContainsKey("Application Name"), Is.True);
    }

    [Test]
    public void Server_certificate_replaces_trust_server_certificate()
    {
        using var tmp = new TempDirectory();
        var registry = Registry(tmp);
        registry.Set("Mesh", new DatabaseEntry("omni", "MindAttic.Mesh")
        {
            User = "mesh_me", Password = Secret, ServerCertificate = @"C:\certs\mssql.pem", TrustServerCertificate = true,
        });

        var cs = Parse(registry.Resolve("Mesh")!);

        Assert.That(cs["Server Certificate"], Is.EqualTo(@"C:\certs\mssql.pem"));
        Assert.That(cs.ContainsKey("TrustServerCertificate"), Is.False);
        Assert.That(cs["Encrypt"], Is.EqualTo("True"));
    }

    [Test]
    public void Names_are_case_insensitive_and_set_replaces_in_place()
    {
        using var tmp = new TempDirectory();
        var registry = Registry(tmp);
        registry.Set("Prose", new DatabaseEntry("a", "Prose"));
        registry.Set("PROSE", new DatabaseEntry("b", "Prose"));

        Assert.That(registry.Load(), Has.Count.EqualTo(1));
        Assert.That(registry.Get("prose")!.Host, Is.EqualTo("b"));
        Assert.That(Parse(registry.Resolve("pRoSe")!)["Server"], Is.EqualTo("b"));
        Assert.That(registry.Remove("PROSE"), Is.True);
        Assert.That(registry.Resolve("Prose"), Is.Null);
        Assert.That(registry.Remove("Prose"), Is.False);
    }

    [Test]
    public void Save_and_load_round_trip_and_hand_written_strings_are_accepted()
    {
        using var tmp = new TempDirectory();
        var registry = Registry(tmp);
        registry.Save(new Dictionary<string, DatabaseEntry>
        {
            ["One"] = new("h1", "d1") { Port = 1500, IntegratedSecurity = true },
            ["Two"] = new("h2", "d2") { User = "u", Password = " padded " },
        });
        Assert.That(registry.Load().Keys, Is.EquivalentTo(new[] { "One", "Two" }));
        Assert.That(registry.Get("one")!.Port, Is.EqualTo(1500));
        Assert.That(registry.Get("two")!.Password, Is.EqualTo(" padded "));

        File.WriteAllText(Path.Combine(registry.Directory, "providers.json"), """
            { "Edited": { "host": "h", "port": "1444", "database": "d", "trustServerCertificate": "true", "user": "" },
              "Broken": { "host": "h" } }
            """);
        var loaded = registry.Load();
        Assert.That(loaded.Keys, Is.EquivalentTo(new[] { "Edited" }), "an entry without a database is skipped");
        Assert.That(loaded["Edited"].Port, Is.EqualTo(1444));
        Assert.That(loaded["Edited"].TrustServerCertificate, Is.True);
        Assert.That(loaded["Edited"].User, Is.Null);
    }

    [Test]
    public void Missing_registry_resolves_to_null()
    {
        using var tmp = new TempDirectory();
        Assert.That(Registry(tmp).Resolve("Nothing"), Is.Null);
        Assert.That(Registry(tmp).Load(), Is.Empty);
    }

    [Test]
    public void Password_never_appears_in_ToString_or_exception_text()
    {
        var entry = new DatabaseEntry("h", "d") { User = "u", Password = Secret };
        Assert.That(entry.ToString(), Does.Not.Contain(Secret));
        Assert.That(entry.ToString(), Does.Contain("***"));
        Assert.That((entry with { Port = 1 }).ToString(), Does.Not.Contain(Secret));

        var noUser = new DatabaseEntry("h", "d") { Password = Secret, IntegratedSecurity = false };
        var ex = Assert.Throws<InvalidOperationException>(() => DatabaseRegistry.BuildConnectionString("X", noUser));
        Assert.That(ex!.Message, Does.Not.Contain(Secret));

        var noHost = new DatabaseEntry("", "d") { User = "u", Password = Secret };
        var ex2 = Assert.Throws<InvalidOperationException>(() => DatabaseRegistry.BuildConnectionString("X", noHost));
        Assert.That(ex2!.Message, Does.Not.Contain(Secret));

        using var tmp = new TempDirectory();
        var ex3 = Assert.Throws<ArgumentException>(() => Registry(tmp).Set("X", noHost));
        Assert.That(ex3!.Message, Does.Not.Contain(Secret));
    }

    [Test]
    public void Configuration_projects_each_entry_as_a_connection_string_whatever_the_buckets()
    {
        using var tmp = new TempDirectory();
        var registry = Registry(tmp);
        registry.Set("Prose", new DatabaseEntry("100.64.0.7", "Prose") { User = "mesh_omni", Password = Secret });
        registry.Set("Tickets", new DatabaseEntry("localhost", "Tickets"));
        registry.Set("Incomplete", new DatabaseEntry("h", "d") { IntegratedSecurity = false });

        var config = new ConfigurationBuilder()
            .Add(new MindAtticConfigurationSource { RoamingRoot = tmp.Path, Buckets = new[] { "LLM" } })
            .Build();

        var prose = Parse(config.GetConnectionString("Prose")!);
        Assert.That(prose["Server"], Is.EqualTo("100.64.0.7"));
        Assert.That(prose["Password"], Is.EqualTo(Secret));
        Assert.That(config.GetConnectionString("tickets"), Does.Contain("Integrated Security"));
        Assert.That(config.GetConnectionString("Incomplete"), Is.Null);
    }

    /// <summary>A fake seal: the bytes reversed, so a test needs no DPAPI.</summary>
    private static byte[]? FakeUnprotect(byte[] sealedBytes) => sealedBytes.Reverse().ToArray();

    private static string WriteSealed(TempDirectory tmp, string login, string password, string file = "db-shared.json")
    {
        var path = tmp.Combine(file);
        var hex = Convert.ToHexString(System.Text.Encoding.UTF8.GetBytes(password).Reverse().ToArray()).ToLowerInvariant();
        File.WriteAllText(path, $$"""{ "Login": "{{login}}", "Protected": "{{hex}}" }""");
        return path;
    }

    [Test]
    public void Password_file_supplies_the_password_when_the_entry_has_none()
    {
        using var tmp = new TempDirectory();
        var file = WriteSealed(tmp, "MESHDB_OMNI_SHARED", Secret);
        var registry = new DatabaseRegistry(tmp.Combine(DatabaseRegistry.Bucket), FakeUnprotect);
        registry.Set("Shared", new DatabaseEntry("100.64.0.9", "Shared") { User = "meshdb_omni_shared", PasswordFile = file });

        Assert.That(registry.Get("Shared")!.PasswordFile, Is.EqualTo(file));
        Assert.That(Parse(registry.Resolve("Shared")!)["Password"], Is.EqualTo(Secret));
        Assert.That(registry.Warnings, Is.Empty);
        Assert.That(File.ReadAllText(Path.Combine(registry.Directory, "providers.json")), Does.Not.Contain(Secret));
    }

    [Test]
    public void Plain_password_wins_over_the_password_file()
    {
        using var tmp = new TempDirectory();
        var file = WriteSealed(tmp, "u", "sealed-one");
        var registry = new DatabaseRegistry(tmp.Combine(DatabaseRegistry.Bucket), FakeUnprotect);
        registry.Set("X", new DatabaseEntry("h", "d") { User = "u", Password = Secret, PasswordFile = file });

        Assert.That(Parse(registry.Resolve("X")!)["Password"], Is.EqualTo(Secret));
    }

    [Test]
    public void Password_file_path_expands_environment_variables()
    {
        using var tmp = new TempDirectory();
        WriteSealed(tmp, "u", Secret);
        var variable = "MINDATTIC_VAULT_TEST_" + Guid.NewGuid().ToString("N");
        Environment.SetEnvironmentVariable(variable, tmp.Path);
        try
        {
            var registry = new DatabaseRegistry(tmp.Combine(DatabaseRegistry.Bucket), FakeUnprotect);
            registry.Set("X", new DatabaseEntry("h", "d") { User = "u", PasswordFile = $"%{variable}%{Path.DirectorySeparatorChar}db-shared.json" });
            Assert.That(Parse(registry.Resolve("X")!)["Password"], Is.EqualTo(Secret));
        }
        finally { Environment.SetEnvironmentVariable(variable, null); }
    }

    [Test]
    public void Unusable_password_file_leaves_the_password_empty_and_warns_without_the_secret()
    {
        using var tmp = new TempDirectory();
        var otherLogin = WriteSealed(tmp, "someone_else", Secret, "other.json");
        var garbage = tmp.Combine("garbage.json");
        File.WriteAllText(garbage, "{ \"Login\": \"u\", \"Protected\": \"not hex\" }");
        var registry = new DatabaseRegistry(tmp.Combine(DatabaseRegistry.Bucket), FakeUnprotect);
        registry.Set("Other", new DatabaseEntry("h", "d") { User = "u", PasswordFile = otherLogin });
        registry.Set("Missing", new DatabaseEntry("h", "d") { User = "u", PasswordFile = tmp.Combine("nope.json") });
        registry.Set("Garbage", new DatabaseEntry("h", "d") { User = "u", PasswordFile = garbage });

        foreach (var name in new[] { "Other", "Missing", "Garbage" })
            Assert.That(Parse(registry.Resolve(name)!)["Password"], Is.EqualTo(""), name);
        Assert.That(registry.Warnings, Has.Count.EqualTo(3));
        Assert.That(registry.Warnings, Has.All.Not.Contain(Secret));

        var sealedElsewhere = new DatabaseRegistry(tmp.Combine(DatabaseRegistry.Bucket), _ => null);
        Assert.That(Parse(sealedElsewhere.Resolve("Other")!)["Password"], Is.EqualTo(""));
        File.WriteAllText(otherLogin, File.ReadAllText(otherLogin).Replace("someone_else", "u"));
        Assert.That(Parse(sealedElsewhere.Resolve("Other")!)["Password"], Is.EqualTo(""));
        Assert.That(sealedElsewhere.Warnings, Has.Count.EqualTo(2));
        Assert.That(sealedElsewhere.Warnings, Has.All.Not.Contain(Secret));
    }

    [Test]
    public void Configuration_projection_reads_the_password_file()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Ignore("DPAPI is Windows-only.");
            return;
        }
        using var tmp = new TempDirectory();
        var path = tmp.Combine("db-shared.json");
        var hex = Convert.ToHexString(System.Security.Cryptography.ProtectedData.Protect(
            System.Text.Encoding.UTF8.GetBytes(Secret), null, System.Security.Cryptography.DataProtectionScope.CurrentUser)).ToLowerInvariant();
        File.WriteAllText(path, $$"""{ "Login": "u", "Protected": "{{hex}}" }""");
        Registry(tmp).Set("Shared", new DatabaseEntry("h", "d") { User = "u", PasswordFile = path });

        var config = new ConfigurationBuilder().Add(new MindAtticConfigurationSource { RoamingRoot = tmp.Path }).Build();

        Assert.That(Parse(config.GetConnectionString("Shared")!)["Password"], Is.EqualTo(Secret));
    }

    [Test]
    public void Later_sources_still_override_the_projection_and_it_can_be_turned_off()
    {
        using var tmp = new TempDirectory();
        Registry(tmp).Set("Prose", new DatabaseEntry("h", "d"));

        var config = new ConfigurationBuilder()
            .Add(new MindAtticConfigurationSource { RoamingRoot = tmp.Path })
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Prose"] = "explicit" })
            .Build();
        Assert.That(config.GetConnectionString("Prose"), Is.EqualTo("explicit"));

        var off = new ConfigurationBuilder()
            .Add(new MindAtticConfigurationSource { RoamingRoot = tmp.Path, ProjectDatabases = false })
            .Build();
        Assert.That(off.GetConnectionString("Prose"), Is.Null);
    }
}
