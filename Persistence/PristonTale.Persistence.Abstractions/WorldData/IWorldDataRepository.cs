namespace PristonTale.Persistence.Abstractions.WorldData;

public interface IWorldDataRepository
{
    [DatabaseRead]
    Task<IReadOnlyList<ItemTemplateRecord>> GetAllItemTemplatesAsync(string language = CatalogLanguages.English, CancellationToken ct = default);

    [DatabaseRead]
    Task<IReadOnlyList<ItemSetRecord>> GetAllItemSetsAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<ItemSetRecord>>([]);

    [DatabaseRead]
    Task<IReadOnlyList<MonsterRecord>> GetAllMonstersAsync(string language = CatalogLanguages.English, CancellationToken ct = default);

    [DatabaseRead]
    Task<IReadOnlyList<NpcRecord>> GetAllNpcsAsync(string language = CatalogLanguages.English, CancellationToken ct = default);

    // True when any item, monster or NPC name or NPC dialog line is stored in the language.
    [DatabaseRead]
    Task<bool> HasCatalogTextsAsync(string language, CancellationToken ct = default) => Task.FromResult(true);

    [DatabaseRead]
    Task<IReadOnlyList<FieldSpawnRecord>> GetAllFieldSpawnsAsync(CancellationToken ct = default);

    [DatabaseRead]
    Task<IReadOnlyList<MotionModelRecord>> GetAllMotionModelsAsync(CancellationToken ct = default);

    [DatabaseRead]
    Task<IReadOnlyList<MotionSlotRecord>> GetAllMotionSlotsAsync(CancellationToken ct = default);
}
