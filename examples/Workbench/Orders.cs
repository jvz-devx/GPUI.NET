// Both comparison apps link this source, with their own formatting and filtering in CompareCore.cs.
#if CMP_ORDERS
namespace Compare;
#else
namespace WorkbenchExample;
#endif

/// <summary>100,000 deterministic synthetic orders; the row index is the grid's row key.</summary>
public sealed partial class Orders
{
    public const int Count = 100_000;
    static readonly string[] s_names = ["Northwind", "Contoso", "Fabrikam", "Tailspin", "Woodgrove", "Litware", "Proseware", "Adatum", "Wingtip", "Fourth Coffee"];
    static readonly string[] s_kinds = ["Traders", "Labs", "Foods", "Systems", "Supply", "Studio", "Partners", "Retail"];
    public static readonly string[] Regions = ["EMEA", "APAC", "AMER", "LATAM"];
    public static readonly string[] Statuses = ["open", "paid", "shipped", "returned"];

    public readonly string[] Customer = new string[Count];
    public readonly int[] Region = new int[Count];
    public readonly int[] Qty = new int[Count];
    public readonly int[] PriceCents = new int[Count];
    public readonly int[] Status = new int[Count];

    public Orders()
    {
        uint x = 2463534242;
        uint Next() { x ^= x << 13; x ^= x >> 17; x ^= x << 5; return x; }
        for (int i = 0; i < Count; i++)
        {
            Customer[i] = $"{s_names[Next() % s_names.Length]} {s_kinds[Next() % s_kinds.Length]} {i % 997 + 1}";
            Region[i] = (int)(Next() % Regions.Length);
            Qty[i] = 1 + (int)(Next() % 250);
            PriceCents[i] = 199 + (int)(Next() % 99_800);
            Status[i] = (int)(Next() % Statuses.Length);
        }
    }

    public static string Money(long cents) => (cents / 100m).ToString("#,0.00", System.Globalization.CultureInfo.InvariantCulture);
}
