public class Bomber : AirUnit
{
    public TilePosition? TargetPosition { get; set; }
    public List<TilePosition> FlightPath { get; set; }

    public Bomber()
    {
        MaxMovementPoints = 8;
        MovementPoints = MaxMovementPoints;
        MaxLife = 1;
        Life = MaxLife;
        MaxFuel = 16;
        Fuel = MaxFuel;
        HomeBaseId = -1;
        Attack = 10;
        Defense = 1;
        FlightPath = new List<TilePosition>();
    }

    public override bool CanMoveOn(TerrainType terrain)
    {
        return true;
    }

    // Mission range in TILES. Fuel burns once per turn (AirUnit.ConsumeFuel) and the
    // bomber flies MaxMovementPoints tiles per turn, so range = fuel-turns × tiles/turn.
    // Without a tanker, half the fuel is reserved for the return leg.
    // Single source of truth for the reticle, the target check, and the engine.
    public static int EffectiveRangeTiles(Bomber bomber, bool hasTanker)
    {
        int fuelTurns = hasTanker ? bomber.MaxFuel : bomber.MaxFuel / 2;
        return (int)(fuelTurns * bomber.MaxMovementPoints);
    }
}