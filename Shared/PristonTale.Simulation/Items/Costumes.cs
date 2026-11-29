using System.Globalization;

namespace PristonTale.Simulation.Items;

// The costumes: the armours and robes of the costume block (DA1 and DA2 ordinals 31 to 65: party, Idas, Taless, Gaia and
// Iris, beach, wedding, Chinese, kimono, Korean and Santa outfits) and every premium costume (CA). They are worn in the
// costume slot over the armour, and what they roll adds to the armour's. CA1, CA5 and DA1 are armours (fighters), CA2,
// CA6 and DA2 robes (casters).
public static class Costumes
{
    private const int FirstBlockOrdinal = 31;
    private const int LastBlockOrdinal = 65;

    // The ordinals worn by men and by women, the others by either: of the costume block (to 55 the original's), of the
    // premium sets (CA1, CA2: party, Apus, Sirius, Cygnus, Aquila, Corvus, Caribbean) and of the outfits (CA5, CA6: hanbok,
    // tuxedo and dress, vampire and succubus, Santa, mechanic, fighting, school, battle and military, Hopy and Cupy).
    private static ReadOnlySpan<byte> BlockMen => [31, 32, 35, 36, 39, 40, 43, 44, 51, 54, 56, 58, 60, 62, 64];
    private static ReadOnlySpan<byte> BlockWomen => [33, 34, 37, 38, 41, 42, 45, 46, 52, 55, 57, 59, 61, 63, 65];
    private static ReadOnlySpan<byte> PremiumMen => [31, 32, 35, 43, 66, 67, 85, 86, 89, 90, 93, 94];
    private static ReadOnlySpan<byte> PremiumWomen => [33, 34, 37, 45, 68, 69, 87, 88, 91, 92, 95, 96];
    private static ReadOnlySpan<byte> OutfitMen => [1, 3, 4, 7, 9, 10, 15, 17, 18, 21, 22, 25, 26, 31, 32, 35, 36, 39, 40, 43, 44, 47];
    private static ReadOnlySpan<byte> OutfitWomen => [2, 5, 6, 8, 11, 12, 16, 19, 20, 23, 24, 27, 28, 33, 34, 37, 38, 41, 42, 45, 46, 48];

    // Allocates nothing, so frame code may call it.
    public static bool Is(ReadOnlySpan<char> key) =>
        IsPremium(key) || IsBodyFamily(key) && Ordinal(key) is >= FirstBlockOrdinal and <= LastBlockOrdinal;

    // The premium costumes (CA), which no armour ever was.
    public static bool IsPremium(ReadOnlySpan<char> key) => key.StartsWith("CA", StringComparison.OrdinalIgnoreCase);

    // The gender a body item asks of its wearer: true women, false men, null either.
    public static bool? ForWomen(ReadOnlySpan<char> key)
    {
        var ordinal = Ordinal(key);
        if (ordinal is < 0 or > byte.MaxValue)
        {
            return null;
        }

        if (IsBodyFamily(key))
        {
            return Gender(BlockMen, BlockWomen, (byte)ordinal);
        }

        if (Family(key, "CA1") || Family(key, "CA2"))
        {
            return Gender(PremiumMen, PremiumWomen, (byte)ordinal);
        }

        return Family(key, "CA5") || Family(key, "CA6") ? Gender(OutfitMen, OutfitWomen, (byte)ordinal) : null;
    }

    private static bool? Gender(ReadOnlySpan<byte> men, ReadOnlySpan<byte> women, byte ordinal) =>
        men.Contains(ordinal) ? false : women.Contains(ordinal) ? true : null;

    private static bool IsBodyFamily(ReadOnlySpan<char> key) => Family(key, "DA1") || Family(key, "DA2");

    private static bool Family(ReadOnlySpan<char> key, string family) => key.StartsWith(family, StringComparison.OrdinalIgnoreCase);

    private static int Ordinal(ReadOnlySpan<char> key) =>
        key.Length > 3 && int.TryParse(key[3..], NumberStyles.None, CultureInfo.InvariantCulture, out var ordinal) ? ordinal : -1;
}
