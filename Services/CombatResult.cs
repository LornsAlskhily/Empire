public class CombatResult
{
    public Unit Attacker { get; set; }
    public Unit Defender { get; set; }
    public TilePosition AttackerOriginalPosition { get; set; }
    public List<CombatRound> Rounds { get; set; }
    public bool AttackerWon { get; set; }
    public bool DefenderWon { get; set; }
    public bool AttackerEscaped { get; set; }
    
    public int AttackerInitialLife { get; set; }
    public int DefenderInitialLife { get; set; }

    // Veteran status as it stood before this fight was resolved
    public bool AttackerWasVeteran { get; set; }
    public bool DefenderWasVeteran { get; set; }

    public Structure DefendingStructure { get; set; }
    public bool StructureDestroyed { get; set; }

    // Life removed from DefendingStructure by this attack (0 = the attack missed)
    public int DamageDealt { get; set; }

    public CombatResult()
    {
        Rounds = new List<CombatRound>();
    }
}