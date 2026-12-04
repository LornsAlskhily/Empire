public class City : Structure
{
    public Queue<UnitProductionOrder> ProductionQueue { get; set; }
    public int ProductionPointsPerTurn { get; set; }
    public double CurrentProductionProgress { get; set; }
    
    // Unit storage with capacity limits
    public List<AirUnit> Airport { get; set; }
    public List<Unit> MotorPool { get; set; }
    public List<LandUnit> Barracks { get; set; }
    
    public const int MAX_BARRACKS_CAPACITY = 10;
    public const int MAX_AIRPORT_CAPACITY = 6;
    
    // Units being repaired
    public Dictionary<Unit, int> UnitsBeingRepaired { get; set; }
    
    public City()
    {
        MaxLife = 60;
        Life = MaxLife;
        VisionRange = 4;
        ProductionPointsPerTurn = 8;
        ProductionQueue = new Queue<UnitProductionOrder>();
        CurrentProductionProgress = 0;
        Airport = new List<AirUnit>();
        MotorPool = new List<Unit>();
        Barracks = new List<LandUnit>();
        UnitsBeingRepaired = new Dictionary<Unit, int>();
    }

    public override char GetSymbol() => 'C';

    /// <summary>
    /// What the walls add to the defender's roll at full life, before the garrison. It was 75:
    /// played out over whole games, nothing short of an army several times the size any
    /// player could keep took a city, and no game ended.
    /// </summary>
    public const int WallDefense = 50;

    public override int GetDefenseBonus()
    {
        // Barracks and motor-pool units garrison the city, raising its defense.
        // Capped so a stockpiled garrison can't make the city mathematically unkillable.
        int bonus = WallDefense;
        int garrisonCount = Math.Min(Barracks.Count + MotorPool.Count, Structure.MAX_GARRISON_BONUS_UNITS);
        bonus += garrisonCount * 3;
        return bonus;
    }
    
    public int GetAirportSpaceUsed()
    {
        int used = Airport.Count;
        // Count aircraft under construction
        foreach (var order in ProductionQueue)
        {
            if (order.UnitType == typeof(Fighter) || 
                order.UnitType == typeof(Bomber) || 
                order.UnitType == typeof(Tanker))
            {
                used++;
            }
        }
        return used;
    }
    
    public int GetBarracksSpaceUsed()
    {
        int used = Barracks.Count;
        // Count infantry units under construction
        foreach (var order in ProductionQueue)
        {
            if (order.UnitType == typeof(Army) ||
                order.UnitType == typeof(Sapper) ||
                order.UnitType == typeof(Spy) ||
                order.UnitType == typeof(Miner))
            {
                used++;
            }
        }
        return used;
    }
    
    public bool CanBuildUnit(Type unitType)
    {
        if (unitType == typeof(Fighter) || unitType == typeof(Bomber) || unitType == typeof(Tanker))
        {
            return GetAirportSpaceUsed() < MAX_AIRPORT_CAPACITY;
        }
        else if (unitType == typeof(Army) || unitType == typeof(Sapper) || unitType == typeof(Spy) || unitType == typeof(Miner))
        {
            return GetBarracksSpaceUsed() < MAX_BARRACKS_CAPACITY;
        }
        // Cities cannot build naval units
        else if (unitType == typeof(Carrier) || unitType == typeof(Battleship) || 
                 unitType == typeof(Destroyer) || unitType == typeof(Submarine) ||
                 unitType == typeof(PatrolBoat) || unitType == typeof(Transport))
        {
            return false;
        }
        return true; // Other units have no capacity limit
    }
}