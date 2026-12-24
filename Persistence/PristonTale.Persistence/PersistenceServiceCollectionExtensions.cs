using FluentMigrator.Runner;
using Microsoft.Extensions.DependencyInjection;
using PristonTale.Persistence.Abstractions;
using PristonTale.Persistence.Abstractions.Accounts;
using PristonTale.Persistence.Abstractions.Characters;
using PristonTale.Persistence.Abstractions.Clans;
using PristonTale.Persistence.Abstractions.Contacts;
using PristonTale.Persistence.Abstractions.GameMasters;
using PristonTale.Persistence.Abstractions.GameLogs;
using PristonTale.Persistence.Abstractions.Settings;
using PristonTale.Persistence.Abstractions.Warehouses;
using PristonTale.Persistence.Abstractions.WorldData;
using PristonTale.Persistence.Migrations;
using PristonTale.Persistence.Repositories;

namespace PristonTale.Persistence;

public static class PersistenceServiceCollectionExtensions
{
    // The repositories and the migration runner every provider shares; the provider registers its connection factory and
    // adds its migration processor through provider. wrap, when given, takes each repository (its interface and instance)
    // and returns what is registered for that interface (SQLite runs every call on threads of its own).
    public static IServiceCollection AddPristonRepositories(this IServiceCollection services, string connectionString,
        Func<IMigrationRunnerBuilder, IMigrationRunnerBuilder> provider, Func<Type, object, object>? wrap = null)
    {
        Add<IAccountRepository, DapperAccountRepository>();
        Add<ICharacterRepository, DapperCharacterRepository>();
        Add<IWorldDataRepository, DapperWorldDataRepository>();
        Add<IWarehouseRepository, DapperWarehouseRepository>();
        Add<IContactRepository, DapperContactRepository>();
        Add<IClanRepository, DapperClanRepository>();
        Add<PristonTale.Persistence.Abstractions.Castle.ICastleRepository, DapperCastleRepository>();
        Add<PristonTale.Persistence.Abstractions.Bellatra.IBellatraRepository, DapperBellatraRepository>();
        Add<IGameMasterRepository, DapperGameMasterRepository>();
        Add<IGameLogRepository, DapperGameLogRepository>();
        Add<IServerSettingsRepository, DapperServerSettingsRepository>();
        services.AddSingleton<IDatabaseMigrator, FluentMigratorDatabaseMigrator>();

        services.AddFluentMigratorCore()
            .ConfigureRunner(rb => provider(rb)
                .WithGlobalConnectionString(connectionString)
                .ScanIn(typeof(M013Baseline).Assembly).For.Migrations());

        return services;

        void Add<TService, TImplementation>() where TService : class where TImplementation : class, TService
        {
            if (wrap is null)
            {
                services.AddSingleton<TService, TImplementation>();
            }
            else
            {
                services.AddSingleton(provider => (TService)wrap(typeof(TService), ActivatorUtilities.CreateInstance<TImplementation>(provider)));
            }
        }
    }
}
