using PristonTale.Simulation.Characters;
using PristonTale.Contracts.Characters;

namespace PristonTale.Simulation.Items;

public static class ItemClassRestrictions
{
    private const JobBitCode Casters = JobBitCode.Magician | JobBitCode.Priestess | JobBitCode.Shaman;
    private const JobBitCode Fighters = JobBitCode.Mechanician | JobBitCode.Fighter | JobBitCode.Archer
        | JobBitCode.Pikeman | JobBitCode.Atalanta | JobBitCode.Knight | JobBitCode.Assassin | JobBitCode.MartialArtist;
    private static readonly JobBitCode Female = Enum.GetValues<PlayerClass>().Where(static c => ClassProfiles.Of(c).Female)
        .Aggregate((JobBitCode)0, static (mask, c) => mask | JobBits.Of(c));
    private const JobBitCode All = Casters | Fighters;

    // The daggers, phantoms and vambraces belong to the Assassin, the Shaman and the Martial Artist, who uses no other weapon.
    private static readonly (string Family, JobBitCode Owner)[] ClassWeapons =
        [("WD1", JobBitCode.Assassin), ("WN1", JobBitCode.Shaman), ("WV1", JobBitCode.MartialArtist)];

    // The classes whose body armour is a robe.
    public static bool WearsRobe(PlayerClass playerClass) => (JobBits.Of(playerClass) & Casters) != 0;

    public static uint AllowedJobs(string key)
    {
        if (ItemEquipmentMetadata.TryGet(key, out _, out var slot) && slot == EquipmentSlot.Weapon)
        {
            foreach (var (family, owner) in ClassWeapons)
            {
                if (key.StartsWith(family, StringComparison.OrdinalIgnoreCase))
                {
                    return (uint)owner;
                }
            }

            return (uint)(All & ~JobBitCode.MartialArtist);
        }

        if (key.StartsWith("OM1", StringComparison.OrdinalIgnoreCase))
        {
            return (uint)Casters;
        }

        bool armor = ItemCodes.InFamily(key, ArmourFamilies);
        bool robe = ItemCodes.InFamily(key, RobeFamilies);
        if (!armor && !robe)
        {
            return 0;
        }

        var allowed = armor ? Fighters : Casters;
        return (uint)(Costumes.ForWomen(key) switch
        {
            true => allowed & Female,
            false => allowed & ~Female,
            null => allowed
        });
    }

    // The body armours and the robes, costumes (Costumes) included.
    private static readonly string[] ArmourFamilies = ["DA1", "CA1", "CA5"];
    private static readonly string[] RobeFamilies = ["DA2", "CA2", "CA6"];
}
