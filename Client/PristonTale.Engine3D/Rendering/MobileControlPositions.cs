namespace PristonTale.Engine3D.Rendering;

public readonly record struct MobileControlOffset(float X, float Y)
{
    public MobileControlOffset Validated() => new(ClientSettings.ValidMobileOffset(X), ClientSettings.ValidMobileOffset(Y));
}

public readonly record struct MobileControlPositions
{
    public MobileControlOffset Potion1 { get; init; }
    public MobileControlOffset Potion2 { get; init; }
    public MobileControlOffset Potion3 { get; init; }
    public MobileControlOffset Run { get; init; }
    public MobileControlOffset Inventory { get; init; }
    public MobileControlOffset Skills { get; init; }
    public MobileControlOffset Status { get; init; }
    public MobileControlOffset Quest { get; init; }
    public MobileControlOffset Party { get; init; }
    public MobileControlOffset System { get; init; }
    public MobileControlOffset Edit { get; init; }
    public MobileControlOffset Graphics { get; init; }
    public MobileControlOffset Telemetry { get; init; }
    public MobileControlOffset Target { get; init; }
    public MobileControlOffset Attack { get; init; }
    public MobileControlOffset Skill { get; init; }
    public MobileControlOffset Chat { get; init; }
    public MobileControlOffset Talk { get; init; }
    public MobileControlOffset Item { get; init; }
    public MobileControlOffset Loot { get; init; }
    public MobileControlOffset Map { get; init; }
    public MobileControlOffset Movement { get; init; }
    public MobileControlOffset Camera { get; init; }
    // The map is a HUD widget, not a shortcut or stick.
    public MobileControlOffset Minimap { get; init; }
    public const int Count = 23;

    public MobileControlOffset Get(int index) => index switch
    {
        0 => Potion1,
        1 => Potion2,
        2 => Potion3,
        3 => Run,
        4 => Inventory,
        5 => Skills,
        6 => Status,
        7 => Quest,
        8 => Party,
        9 => System,
        10 => Edit,
        11 => Graphics,
        12 => Telemetry,
        13 => Target,
        14 => Attack,
        15 => Skill,
        16 => Chat,
        17 => Talk,
        18 => Item,
        19 => Loot,
        20 => Map,
        21 => Movement,
        22 => Camera,
        _ => default
    };

    public MobileControlPositions With(int index, MobileControlOffset offset) => index switch
    {
        0 => this with { Potion1 = offset },
        1 => this with { Potion2 = offset },
        2 => this with { Potion3 = offset },
        3 => this with { Run = offset },
        4 => this with { Inventory = offset },
        5 => this with { Skills = offset },
        6 => this with { Status = offset },
        7 => this with { Quest = offset },
        8 => this with { Party = offset },
        9 => this with { System = offset },
        10 => this with { Edit = offset },
        11 => this with { Graphics = offset },
        12 => this with { Telemetry = offset },
        13 => this with { Target = offset },
        14 => this with { Attack = offset },
        15 => this with { Skill = offset },
        16 => this with { Chat = offset },
        17 => this with { Talk = offset },
        18 => this with { Item = offset },
        19 => this with { Loot = offset },
        20 => this with { Map = offset },
        21 => this with { Movement = offset },
        22 => this with { Camera = offset },
        _ => this
    };

    public MobileControlPositions Validated()
    {
        var result = this;
        for (var index = 0; index < Count; index++)
        {
            result = result.With(index, Get(index).Validated());
        }
        return result with { Minimap = Minimap.Validated() };
    }
}
