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
    /// <summary>Experience at which a unit becomes a veteran, and at which it becomes elite.</summary>
    public const int VeteranAt = 3, EliteAt = 6;

    /// <summary>
    /// Earned by destroying armed enemies (Game.AwardExperience): 1 to 3 a kill, more for a
    /// stronger opponent, nothing for an unarmed one. Stops at EliteAt.
    /// </summary>
    public int Experience { get; set; }

    /// <summary>Experience of VeteranAt or more: +5 on its combat roll.</summary>
    public bool IsVeteran { get; set; }

    /// <summary>
    /// Experience of EliteAt: the veteran bonus, and +1 Power and +1 Toughness, which were
    /// added to Attack and Defense when the unit was promoted.
    /// </summary>
    public bool IsElite { get; set; }

    public string RankName => IsElite ? "Elite" : IsVeteran ? "Veteran" : "Regular";
    public Orders CurrentOrders { get; set; }
    public bool IsSkippedThisTurn { get; set; }

    /// <summary>
    /// The city or base that keeps this unit (Upkeep): the one that built it, until it is
    /// rehomed. -1 for none. Not AirUnit.HomeBaseId, which only says which hangar an
    /// aircraft is parked in. A home that is no longer its owner's supports nothing.
    /// </summary>
    public int HomeStructureId { get; set; } = -1;

    // Set by Upkeep.Charge for the turn its owner could not pay for it
    public bool UnpaidGold { get; set; }
    public bool UnpaidOil { get; set; }
    public bool IsUnpaid => UnpaidGold || UnpaidOil;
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