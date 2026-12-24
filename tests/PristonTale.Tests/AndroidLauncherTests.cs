using System.Net;
using System.Text;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using PristonTale.Application.Services;
using PristonTale.Application.World;
using PristonTale.Assets;
using PristonTale.Contracts.Characters;
using PristonTale.Persistence.Abstractions;
using PristonTale.Persistence.Abstractions.Accounts;
using PristonTale.Persistence.Abstractions.Characters;
using PristonTale.Persistence.Abstractions.Security;
using PristonTale.Persistence.Abstractions.Warehouses;
using PristonTale.Persistence.Sqlite;
using PristonTale.Server.Net;
using PristonTale.Simulation.Characters;
using PristonTale.Simulation.Items;
using PristonTale.WorldImport;

namespace PristonTale.Tests;

internal static class AndroidLauncherTests
{
    public static IEnumerable<(string, Func<Task>)> Cases()
    {
        yield return ("android launcher private world binds only to loopback and preserves desktop defaults", BindAsync);
        yield return ("android launcher account creation validates the original registration rules", RegistrationAsync);
        yield return ("android account transfer preserves characters and warehouse in a second migrated SQLite world", TransferAsync);
    }

    private static Task BindAsync()
    {
        using var socket = GameTcpServer.BindListener("127.0.0.1", 0);
        Assert.True(socket.LocalEndPoint is IPEndPoint endpoint && IPAddress.IsLoopback(endpoint.Address), "private world is not loopback-only");
        using var lan = GameTcpServer.BindListener("0.0.0.0", 0);
        Assert.True(lan.LocalEndPoint is IPEndPoint lanEndpoint && lanEndpoint.Address.Equals(IPAddress.Any), "LAN binding changed");
        using var desktop = GameTcpServer.BindListener(null, 0);
        Assert.True(desktop.LocalEndPoint is IPEndPoint desktopEndpoint && desktopEndpoint.Address.Equals(IPAddress.IPv6Any) && desktop.DualMode,
            "desktop dual-stack default changed");
        var rejected = false;
        try { using var invalid = GameTcpServer.BindListener("not-an-address", 0); }
        catch (InvalidOperationException) { rejected = true; }
        Assert.True(rejected, "an invalid address must not fall back to a public listener");
        return Task.CompletedTask;
    }

    private static Task RegistrationAsync()
    {
        Assert.True(AccountRegistration.IsValid("test_account-1", "password123"), "valid registration refused");
        Assert.True(!AccountRegistration.IsValid("ab", "password123"), "short account accepted");
        Assert.True(!AccountRegistration.IsValid("test account", "password123"), "space in account accepted");
        Assert.True(!AccountRegistration.IsValid("test_account", "short"), "short password accepted");
        Assert.True(!AccountRegistration.IsValid("test_account", "password\n123"), "control character accepted");
        return Task.CompletedTask;
    }

    private static async Task TransferAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), $"priston-android-transfer-{Guid.NewGuid():N}");
        var catalog = Path.Combine(root, "GameServer");
        var source = Path.Combine(root, "source.db");
        var destination = Path.Combine(root, "destination.db");
        const string password = "source-password123";
        const string destinationPassword = "destination-password123";
        try
        {
            Directory.CreateDirectory(Path.Combine(catalog, "OpenItem"));
            Directory.CreateDirectory(Path.Combine(catalog, "Monster"));
            Directory.CreateDirectory(Path.Combine(catalog, "Field"));
            await File.WriteAllBytesAsync(Path.Combine(catalog, "OpenItem", "WA101.txt"), Cp949.Encoding.GetBytes("*코드 WA101\n*Name \"Hand Axe\"\n"));
            await File.WriteAllBytesAsync(Path.Combine(catalog, "Monster", "Wolf.inf"), Cp949.Encoding.GetBytes("*이름 \"Wolf\"\n*Name \"WOLF\"\n*모델 \"wolf.ini\"\n"));
            await File.WriteAllBytesAsync(Path.Combine(catalog, "Field", "den.ase.spm"), Cp949.Encoding.GetBytes("*출연자 \"Wolf\" 10\n"));

            await using var sourceWorld = await CreateWorldAsync(source, catalog);
            await using var targetWorld = await CreateWorldAsync(destination, catalog);
            var sourceAccounts = sourceWorld.GetRequiredService<IAccountRepository>();
            var targetAccounts = targetWorld.GetRequiredService<IAccountRepository>();
            LocalAccountTransfer.CreateAccount(source, "source_account", password);
            var account = await sourceAccounts.FindByUserIdAsync("source_account") ?? throw new InvalidOperationException("Account creation did not persist.");
            Assert.True(PasswordHasher.Verify(password, account.PasswordHash), "local registration did not use the official password hash");
            var sourceCharacters = sourceWorld.GetRequiredService<ICharacterRepository>();
            var bag = CharacterJson.Write(new SavedItems(1, [new SavedItem(Guid.NewGuid(), ItemCodes.Parse("WA101"), 1, 0, null, 0, 0, 0)], Revision: 7));
            var stored = await sourceCharacters.CreateAsync(CharacterRecordFactory.NewStarter(new CharacterClassRegistry(), account.Id, "TransferHero", 0, PlayerClass.Fighter, 3)
                with { Money = 1234, Inventory = bag });
            var warehouse = new WarehouseRecord(account.Id, 4321, 1,
                CharacterJson.Write(new SavedItems(1, [new SavedItem(Guid.NewGuid(), ItemCodes.Parse("WA101"), 1, 0, null, 0, 0, 0)])));
            Assert.True(await sourceWorld.GetRequiredService<IWarehouseRepository>().SaveWithCharacterAsync(stored, warehouse, 0), "could not seed the warehouse through the official repository");

            Assert.Throws<InvalidOperationException>(() => LocalAccountTransfer.Export(source, "source_account", "wrong-password"), "an invalid password exported an account");
            var backup = LocalAccountTransfer.Export(source, "source_account", password);
            var text = Encoding.UTF8.GetString(backup);
            Assert.True(!text.Contains(password, StringComparison.Ordinal) && !text.Contains(account.PasswordHash, StringComparison.Ordinal), "the backup included account credentials");
            Assert.True(LocalAccountTransfer.Import(destination, backup, "target_account", destinationPassword) == 1, "the imported character count changed");
            var importedAccount = await targetAccounts.FindByUserIdAsync("target_account") ?? throw new InvalidOperationException("The imported account is absent.");
            Assert.True(PasswordHasher.Verify(destinationPassword, importedAccount.PasswordHash), "import did not use the new password");
            var imported = await targetWorld.GetRequiredService<ICharacterRepository>().FindByNameForAccountAsync(importedAccount.Id, stored.Name);
            Assert.True(imported is not null && imported.Money == stored.Money && imported.Inventory == stored.Inventory && imported.Equipment == stored.Equipment,
                "the character inventory, equipment or money changed during transfer");
            var importedWarehouse = await targetWorld.GetRequiredService<IWarehouseRepository>().FindAsync(importedAccount.Id);
            Assert.True(importedWarehouse is not null && importedWarehouse.Items == warehouse.Items && importedWarehouse.Money == warehouse.Money
                && importedWarehouse.Revision == warehouse.Revision, "the warehouse changed during transfer");
            Assert.Throws<InvalidOperationException>(() => LocalAccountTransfer.Import(destination, backup, "duplicate_account", destinationPassword), "a duplicate character was imported");
            Assert.True(await targetAccounts.FindByUserIdAsync("duplicate_account") is null, "a refused transfer left an account behind");
            Assert.True(await sourceCharacters.FindByNameForAccountAsync(account.Id, stored.Name) is not null, "export removed the source character");
            var journal = Path.Combine(root, "save-journal");
            Directory.CreateDirectory(journal);
            await File.WriteAllTextAsync(Path.Combine(journal, "pending.json"), "{}");
            Assert.Throws<InvalidOperationException>(() => LocalAccountTransfer.RequireNoPendingSaves(journal), "a pending save journal allowed account transfer");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    private static async Task<ServiceProvider> CreateWorldAsync(string database, string catalog)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddPristonSqlite(database);
        var provider = services.BuildServiceProvider();
        try
        {
            await provider.GetRequiredService<IDatabaseMigrator>().MigrateAsync();
            await new Importer(provider.GetRequiredService<IDbConnectionFactory>(), catalog).RunAsync();
            return provider;
        }
        catch
        {
            await provider.DisposeAsync();
            throw;
        }
    }
}
