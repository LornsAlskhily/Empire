public class Submarine : SeaUnit
{
    /// <summary>Rounds a submarine can stay under before it must come up for air.</summary>
    public const int MaxAir = 4;

    /// <summary>
    /// Under water. A submerged submarine is not shown to other players and their units do
    /// not react to it, unless they have detected it (Game.IsSubmarineDetected). Change it
    /// through Game.Submerge / Game.Surface, which apply the air rule.
    /// </summary>
    public bool IsSubmerged { get; set; }

    /// <summary>
    /// Rounds of air left. One is used at the start of each round spent submerged; at zero
    /// the boat surfaces by itself. A round begun on the surface refills it.
    /// </summary>
    public int AirLeft { get; set; } = MaxAir;

    public Submarine()
    {
        MaxMovementPoints = 3;
        MovementPoints = MaxMovementPoints;
        MaxLife = 2;
        Life = MaxLife;
        Attack = 8;
        Defense = 2;
        IsSubmerged = false;
    }

    public override bool CanMoveOn(TerrainType terrain)
    {
        return terrain == TerrainType.Ocean || terrain == TerrainType.CoastalWater;
    }
}