using PristonTale.Application.World;
using PristonTale.Persistence.Abstractions.WorldData;

namespace PristonTale.Server.Hosting;

public sealed class WorldDataLoadService(
    WorldDataAppService worldData,
    WorldDataHolder holder,
    WorldDataLanguagesHolder localizedHolder,
    ILogger<WorldDataLoadService> logger,
    IConfiguration? configuration = null) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var data = await worldData.BuildAsync(CatalogLanguages.English, cancellationToken);
        if (configuration is not null && configuration.GetValue("Assets:RequireImportedCatalog", false)
            && (data.Items.All.Count == 0 || data.FieldSpawns.Count == 0))
        {
            throw new InvalidDataException("The world database has no imported item or field catalog.");
        }

        holder.Current = data;
        localizedHolder.Set(CatalogLanguages.English, data);
        // A language without any stored text reads the English catalog itself instead of a copy of it.
        foreach (var language in CatalogLanguages.Supported)
        {
            if (language != CatalogLanguages.English && await worldData.HasTextsAsync(language, cancellationToken))
            {
                localizedHolder.Set(language, await worldData.BuildAsync(language, cancellationToken));
            }
        }

        logger.LogInformation(
            "World catalogs loaded: {Items} items / {Monsters} monsters / {Npcs} npcs / {Fields} fields-with-spawns.",
            data.Items.All.Count, data.Monsters.All.Count, data.Npcs.All.Count, data.FieldSpawns.Count);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
