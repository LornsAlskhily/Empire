public class PatrolBoat : SeaUnit
{
    // Out of coastal water (TerrainType.Ocean) a patrol boat is slower and easier to sink.
    // The unit panel always said so; until these were added nothing applied it.
    public const double DeepWaterMoveCost = 1.5;
    public const double DeepWaterToughness = 0.6;

    public PatrolBoat()
    {
        MaxMovementPoints = 4;
        MovementPoints = MaxMovementPoints;
        MaxLife = 1;
        Life = MaxLife;
        Attack = 2;
        Defense = 2;
    }

    public override bool CanMoveOn(TerrainType terrain)
    {
        return terrain == TerrainType.Ocean || terrain == TerrainType.CoastalWater;
    }
}