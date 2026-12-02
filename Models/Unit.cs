public abstract class Unit
{
    public int UnitId { get; set; }
    public int OwnerId { get; set; }
    public TilePosition Position { get; set; }
    public double MovementPoints { get; set; }
    public double MaxMovementPoints { get; set; }
    public int Life { get; set; }
    public int MaxLife { get; set; }
    public int Attack { get; set; }
    public int Defense { get; set; }
    public bool IsVeteran { get; set; }
    public Orders CurrentOrders { get; set; }
    public bool IsSkippedThisTurn { get; set; }
    public bool IsOnSentry { get; set; }
    public bool IsSleeping { get; set; }

    // Sapper stance: while disrupting it is immobile, does not counter-attack, and cuts any
    // enemy supply line crossing its tile (auto-cleared when no line crosses it).
    public bool IsDisruptingSupply { get; set; }

    // The Transport or Carrier this unit is aboard, or null. A unit aboard is off the map
    // at (-1,-1) like any stored unit, stays in its owner's unit list, and is lost if the
    // vessel is (Game.PurgeLostCargo).
    public Unit CarriedBy { get; set; }

    public Unit()
    {
        CurrentOrders = new Orders();
        IsSkippedThisTurn = false;
        IsOnSentry = false;
        IsDisruptingSupply = false;
    }

    public abstract bool CanMoveOn(TerrainType terrain);

    public void WakeUp()
    {
        IsOnSentry = false;
        IsSleeping = false;
    }

    public string GetName()
    {
        return this.GetType().Name;
    }

    public void SkipThisTurn()
    {
        IsSkippedThisTurn = true;
    }

    public void Sleep()
    {
        IsSleeping = true;  // deep sleep: does NOT auto-wake on enemy sighting
    }

    public void SetSentry()
    {
        IsOnSentry = true;  // sentry: auto-wakes when enemies are spotted
    }

    public bool IsAsleep
    {
        get { return IsOnSentry || IsSleeping; }
    }

    // Legacy property names for backwards compatibility
    public int Power
    {
        get { return Attack; }
        set { Attack = value; }
    }

    public int MaxPower
    {
        get { return Attack; }
        set { Attack = value; }
    }

    public int Toughness
    {
        get { return Defense; }
        set { Defense = value; }
    }

    public int MaxToughness
    {
        get { return Defense; }
        set { Defense = value; }
    }

    public void AddExperience()
    {
        IsVeteran = true;
    }

    public bool CanEnterEnemyStructure(Tile tile)
    {
        if (tile.Structure == null)
            return true;
    
        // Can only enter enemy structures if they're destroyed...
        if (tile.Structure.OwnerId != OwnerId && tile.Structure.Life > 0)
        {
            // ...except Miners, which may enter an enemy mine to capture it.
            if (this is Miner && tile.Structure is Mine)
                return true;
            return false;
        }

        return true;
    }
}