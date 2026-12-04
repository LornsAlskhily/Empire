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

    // Experience and rank before the fight, so a fight the player breaks off part-way
    // (which nobody won) can take back what its precomputed ending awarded.
    public int AttackerExperienceBefore { get; set; }
    public int DefenderExperienceBefore { get; set; }
    public bool AttackerWasElite { get; set; }
    public bool DefenderWasElite { get; set; }

    /// <summary>Puts both units' experience and rank back as they were before this fight.</summary>
    public void UndoPromotions()
    {
        Undo(Attacker, AttackerExperienceBefore, AttackerWasVeteran, AttackerWasElite);
        Undo(Defender, DefenderExperienceBefore, DefenderWasVeteran, DefenderWasElite);
    }

    private static void Undo(Unit unit, int experience, bool wasVeteran, bool wasElite)
    {
        if (unit == null) return;
        if (unit.IsElite && !wasElite)
        {
            unit.Attack--;      // the +1 Power and +1 Toughness that came with the promotion
            unit.Defense--;
        }
        unit.IsElite = wasElite;
        unit.IsVeteran = wasVeteran;
        unit.Experience = experience;
    }

    // What the Enterprise News Network was told about this fight, if a unit was lost in
    // it. A fight the player breaks off did not end that way: mark it Retracted.
    public NewsEvent News { get; set; }

    public Structure DefendingStructure { get; set; }
    public bool StructureDestroyed { get; set; }

    // Life removed from DefendingStructure by this attack (0 = the attack missed)
    public int DamageDealt { get; set; }

    public CombatResult()
    {
        Rounds = new List<CombatRound>();
    }
}