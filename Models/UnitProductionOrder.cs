using System;
using System.Collections.Generic;

public class UnitProductionOrder
{
    public Type UnitType { get; set; }
    public int TotalCost { get; set; }
    public string DisplayName { get; set; }

    // Per-resource cost for this order (dynamic — keyed by ResourceType).
    public Dictionary<ResourceType, int> Cost { get; set; }

    // Convenience facades over the cost map so existing call sites keep working.
    public int GoldCost => Cost.TryGetValue(ResourceType.Gold, out var v) ? v : 0;
    public int SteelCost => Cost.TryGetValue(ResourceType.Steel, out var v) ? v : 0;
    public int OilCost => Cost.TryGetValue(ResourceType.Oil, out var v) ? v : 0;

    // Compact helper for the three current currencies.
    private static Dictionary<ResourceType, int> C(int gold, int steel, int oil) =>
        new Dictionary<ResourceType, int>
        {
            { ResourceType.Gold, gold },
            { ResourceType.Steel, steel },
            { ResourceType.Oil, oil },
        };

    // Resource-agnostic cost: list only the resources a unit actually uses. Adding a new
    // resource (e.g. Uranium) needs no change here — just add a pair to the units that use it.
    //   e.g. Price((ResourceType.Gold, 14), (ResourceType.Steel, 7), (ResourceType.Uranium, 2))
    private static Dictionary<ResourceType, int> Price(params (ResourceType type, int amount)[] items)
    {
        var d = new Dictionary<ResourceType, int>();
        foreach (var (type, amount) in items)
            d[type] = amount;
        return d;
    }

    // Canonical build-cost table — the single source of truth, read by both the player
    // build menu and the AI. Update unit costs here only.
    //
    // People are paid for in gold; machines mostly in steel and oil. It used to be gold
    // for everything (a tank 3 gold and 2 steel, a battleship 9 gold, 5 steel, 3 oil), so
    // gold alone decided what could be built and steel and oil piled up past a thousand
    // each in a played-out game. Now gold limits foot units, and mines limit machines.
    // The oil column also decides upkeep: a machine burns oil each turn only if it takes
    // oil to build (Upkeep.BurnsOil), which is why tanks, guns and patrol boats take none.
    public static readonly Dictionary<Type, Dictionary<ResourceType, int>> Costs =
        new Dictionary<Type, Dictionary<ResourceType, int>>
        {
            { typeof(Army),                    C(2, 0, 0) },
            { typeof(Miner),                   C(2, 0, 0) },
            { typeof(Tank),                    C(1, 5, 0) },
            { typeof(Artillery),               C(1, 6, 0) },
            { typeof(Sapper),                  C(3, 2, 0) },
            { typeof(AntiAircraft),            C(1, 3, 0) },
            { typeof(Spy),                     C(3, 0, 0) },
            { typeof(Fighter),                 C(1, 5, 3) },
            { typeof(Bomber),                  C(2, 10, 6) },
            { typeof(Tanker),                  C(1, 3, 4) },
            { typeof(PatrolBoat),              C(1, 4, 0) },
            { typeof(Destroyer),               C(1, 6, 3) },
            { typeof(Submarine),               Price((ResourceType.Gold,2),(ResourceType.Steel,7),(ResourceType.Oil,4),(ResourceType.Uranium,1)) },
            { typeof(Carrier),                 C(2, 14, 8) },
            { typeof(Battleship),              C(2, 16, 8) },
            { typeof(Transport),               C(1, 4, 3) },
            { typeof(OrbitingSatellite),       Price((ResourceType.Gold,2),(ResourceType.Steel,5),(ResourceType.Oil,3),(ResourceType.Uranium,1)) },
            { typeof(ASATSatellite),           Price((ResourceType.Gold,2),(ResourceType.Steel,8),(ResourceType.Oil,5),(ResourceType.Uranium,2)) },
            { typeof(GeosynchronousSatellite), Price((ResourceType.Gold,3),(ResourceType.Steel,9),(ResourceType.Oil,6),(ResourceType.Uranium,1)) },
        };

    // How much work a unit is to build, in tens of production points. Build time used to
    // be read off the gold price (gold x 10), which was the same thing while everything
    // was priced in gold. With the gold prices of machines cut, it has to be its own
    // table or a battleship would be built as fast as an army. These are the old gold
    // prices, so every unit takes exactly as long to build as it did.
    public static readonly Dictionary<Type, int> Effort = new Dictionary<Type, int>
    {
        { typeof(Army), 2 }, { typeof(Miner), 2 }, { typeof(Tank), 3 }, { typeof(Artillery), 4 }, { typeof(Sapper), 3 },
        { typeof(AntiAircraft), 2 }, { typeof(Spy), 3 }, { typeof(Fighter), 4 }, { typeof(Bomber), 6 }, { typeof(Tanker), 3 },
        { typeof(PatrolBoat), 2 }, { typeof(Destroyer), 3 }, { typeof(Submarine), 6 }, { typeof(Carrier), 8 }, { typeof(Battleship), 9 },
        { typeof(Transport), 3 }, { typeof(OrbitingSatellite), 5 }, { typeof(ASATSatellite), 8 }, { typeof(GeosynchronousSatellite), 9 },
    };

    /// <summary>Production points a unit takes to build.</summary>
    public static int PointsToBuild(Type unitType) => (Effort.TryGetValue(unitType, out int effort) ? effort : 2) * 10;

    // Populace consumed to build a people-unit (0 for machines). Never drops a structure below 1.
    public static int PopulationCost(Type unitType) =>
        unitType == typeof(Army) || unitType == typeof(Spy) ? 4 :
        unitType == typeof(Miner) ? 2 : 0;

    // Canonical cost for a unit type as a fresh map (empty if not listed).
    public static Dictionary<ResourceType, int> GetCost(Type unitType) =>
        Costs.TryGetValue(unitType, out var c)
            ? new Dictionary<ResourceType, int>(c)
            : new Dictionary<ResourceType, int>();

    // Primary constructor: explicit per-resource cost map.
    public UnitProductionOrder(Type unitType, Dictionary<ResourceType, int> cost, string displayName)
    {
        UnitType = unitType;
        Cost = cost ?? new Dictionary<ResourceType, int>();
        DisplayName = displayName;
        TotalCost = PointsToBuild(unitType);
    }

    // Cost-table-driven constructor: pulls the canonical cost for the unit type.
    public UnitProductionOrder(Type unitType, string displayName)
        : this(unitType, GetCost(unitType), displayName)
    {
    }

    // Backward compatibility: explicit gold/steel/oil amounts.
    public UnitProductionOrder(Type unitType, int goldCost, int steelCost, int oilCost, string displayName)
        : this(unitType, C(goldCost, steelCost, oilCost), displayName)
    {
    }

    // Backward compatibility: cost expressed in production points.
    public UnitProductionOrder(Type unitType, int cost, string displayName)
        : this(unitType, C(cost / 10, 0, 0), displayName)
    {
    }
}
