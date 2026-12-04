public enum ResourceType
{
    None,
    Gold,
    Oil,
    Steel,
    Uranium
}

public class Tile
{
    public TilePosition Position { get; set; }
    public TerrainType Terrain { get; set; }
    public ResourceType Resource { get; set; }
    public int OwnerId { get; set; }
    public Structure Structure { get; set; }
    public List<Unit> Units { get; set; }
    public bool HasBridge { get; set; }
    public string BridgeName { get; set; }
    
    // Movement cost by terrain type
    public double GetMovementCost(Unit unit)
    {
        // Bridges make water crossable for land units
        if (HasBridge && unit is LandUnit)
        {
            return 1.0; // Normal movement cost across bridge
        }

        // Air units fly above terrain - always 1 movement point per tile
        if (unit is AirUnit)
            return 1.0;

        // Check if unit can traverse this terrain
        if (unit is LandUnit)
        {
            if (Terrain == TerrainType.Ocean || Terrain == TerrainType.CoastalWater)
                return double.MaxValue; // Can't cross water without bridge
            if (!LandUnitMayStand(unit))
                return double.MaxValue; // its own terrain rule: a vehicle and a mountain
        }
        else if (unit is SeaUnit)
        {
            if (Terrain != TerrainType.Ocean && Terrain != TerrainType.CoastalWater)
                return double.MaxValue; // Can't move on land
        }

        // A patrol boat is a coastal craft: open ocean costs it half as much again
        if (unit is PatrolBoat && Terrain == TerrainType.Ocean)
            return PatrolBoat.DeepWaterMoveCost;

        return TerrainCost;
    }

    // What the ground itself costs to cross, whoever is crossing
    private double TerrainCost => Terrain switch
    {
        TerrainType.Plains => 1.0,
        TerrainType.Land => 1.0,
        TerrainType.Forest => 1.5,
        TerrainType.Hills => 2.0,
        TerrainType.Mountain => 3.0,
        TerrainType.Ocean => 1.0,
        TerrainType.CoastalWater => 1.0,
        _ => 1.0
    };

    /// <summary>
    /// What it costs a unit to attack an enemy standing on this tile. An attack is paid
    /// for like a move onto the tile, with one difference: a land unit attacking onto land
    /// it may not itself enter (a tank and a mountain) pays what the ground costs. It can
    /// fire up at a mountain position; it cannot drive there, and after a win it stays
    /// where it was. Without this, keeping vehicles off mountains would also have made
    /// every unit on a mountain untouchable by them.
    /// </summary>
    public double GetAttackCost(Unit unit)
    {
        double cost = GetMovementCost(unit);
        bool water = Terrain == TerrainType.Ocean || Terrain == TerrainType.CoastalWater;
        return cost == double.MaxValue && unit is LandUnit && !water ? TerrainCost : cost;
    }
    
    // Keep old property for compatibility but mark it
    public int MovementCost => (int)GetMovementCost(null);
    
    // Defense bonus by terrain type (air units and satellites don't get terrain defense)
    public double GetDefenseBonus(Unit unit)
    {
        if (unit is AirUnit || unit is Satellite)
            return 1.0;
        
        return Terrain switch
        {
            TerrainType.Forest => 1.2,
            TerrainType.Hills => 1.3,
            TerrainType.Mountain => 1.5,
            _ => 1.0
        };
    }
    
    // Keep old property for compatibility
    public double DefenseBonus => GetDefenseBonus(null);
    
    public Tile(TilePosition position, TerrainType terrain)
    {
        Position = position;
        Terrain = terrain;
        Resource = ResourceType.None;  
        OwnerId = -1;
        Units = new List<Unit>();
    }
    
    /// <summary>
    /// The unit's own terrain rule (Unit.CanMoveOn), which is what keeps Tanks, Artillery
    /// and Anti-Aircraft off mountains. A city, base or mine on the tile waives it: there
    /// is a road in. Until this was asked here, nothing asked it at all. Every land unit
    /// could enter any land tile, a mountain cost a tank its whole 3 movement and no
    /// more, and tanks were deployed from motor pools straight onto mountains.
    /// </summary>
    private bool LandUnitMayStand(Unit unit) => Structure != null || unit.CanMoveOn(Terrain);

    public bool CanUnitEnter(Unit unit)
    {
        // Satellites can go anywhere (in orbit above terrain)
        if (unit is Satellite)
        {
            return true;
        }
        
        if (unit is LandUnit)
        {
            // Bridges make water crossable for land units
            if (HasBridge)
                return true;

            return Terrain != TerrainType.Ocean && Terrain != TerrainType.CoastalWater && LandUnitMayStand(unit);
        }
        else if (unit is SeaUnit)
        {
            return Terrain == TerrainType.Ocean || Terrain == TerrainType.CoastalWater;
        }
        else if (unit is AirUnit)
        {
            return true; // Air units can fly over anything
        }
        
        return false;
    }
    
    public bool IsCoastalWater(Map map)
    {
        if (Terrain != TerrainType.Ocean && Terrain != TerrainType.CoastalWater)
            return false;
        
        // Check if adjacent to land
        for (int dx = -1; dx <= 1; dx++)
        {
            for (int dy = -1; dy <= 1; dy++)
            {
                if (dx == 0 && dy == 0) continue;
                
                var neighborPos = new TilePosition(Position.X + dx, Position.Y + dy);
                if (map.IsValidPosition(neighborPos))
                {
                    var neighbor = map.GetTile(neighborPos);
                    if (neighbor.Terrain != TerrainType.Ocean && 
                        neighbor.Terrain != TerrainType.CoastalWater)
                    {
                        return true;
                    }
                }
            }
        }
        
        return false;
    }
}