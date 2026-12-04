using System;

// Single source of truth for civic upgrade costs and effects. Used by both the player
// UI (MainWindow) and the AI (AIController) so costs/effects never drift.
public static class CivicUpgrades
{
    // Housing was 30 for +0.5 populace a turn: sixty rounds before it had paid for itself,
    // so for most of a game buying it left the structure with fewer people, not more. At 15
    // it breaks even after thirty rounds.
    public const int CostIndustry = 15, CostFortify = 15, CostWatchtower = 12, CostHousing = 15,
                     CostTreasury = 30, CostMilitary1 = 40, CostMilitary2 = 40, CostConscript = 8,
                     CostRepair = 12, SteelCostMilitary2 = 10,
                     CostHighTechnology = 50, OilCostHighTechnology = 3,
                     CostHydrogenBomb = 15, UraniumCostHydrogenBomb = 4;

    /// <summary>
    /// Life one Repair restores. It used to restore everything at once: sixty life on a
    /// city, which heals one a round by itself, and could be bought in the middle of a
    /// siege, so a structure with people to spare could not be worn down.
    /// </summary>
    public const int RepairAmount = 20;

    // Spend populace if it can stay >= 1.
    private static bool SpendPop(Structure s, int cost)
    {
        if (s.Population - cost < 1) return false;
        s.Population -= cost;
        return true;
    }

    public static bool BuyIndustry(Structure s)
    {
        if (s.HasIndustry || !SpendPop(s, CostIndustry)) return false;
        s.HasIndustry = true;
        // +12.5% production. The previous 0.0125 (+1.25%) never changed any unit's
        // build time, since costs are multiples of 10 — the upgrade was a no-op.
        s.ProductionBonus += 0.125;
        return true;
    }

    public static bool BuyFortify(Structure s)
    {
        if (s.HasFortifications || !SpendPop(s, CostFortify)) return false;
        s.HasFortifications = true;
        s.MaxLife += 5;
        s.Heal(5);
        return true;
    }

    public static bool BuyWatchtower(Structure s)
    {
        if (s.HasWatchtower || !SpendPop(s, CostWatchtower)) return false;
        s.HasWatchtower = true;
        s.VisionRange += 1;
        return true;
    }

    public static bool BuyHousing(Structure s)
    {
        if (s.HasHousing || !SpendPop(s, CostHousing)) return false;
        s.HasHousing = true;
        s.GrowthBonus += 0.5;
        return true;
    }

    public static bool BuyTreasury(Structure s)
    {
        if (s.HasTreasury || !SpendPop(s, CostTreasury)) return false;
        s.HasTreasury = true;
        s.GoldBonus += 1;
        return true;
    }

    public static bool BuyMilitary1(Player p, Structure s)
    {
        if (p.HasMilitary1 || !SpendPop(s, CostMilitary1)) return false;
        p.HasMilitary1 = true;
        p.ArmyHealthBonus += 1;
        foreach (var u in p.Units)
            if (u is Army) { u.MaxLife += 1; u.Life = Math.Min(u.Life + 1, u.MaxLife); }
        return true;
    }

    public static bool BuyMilitary2(Player p, Structure s)
    {
        if (p.HasMilitary2 || !p.HasMilitary1) return false;
        if (p.GetResource(ResourceType.Steel) < SteelCostMilitary2) return false;
        if (!SpendPop(s, CostMilitary2)) return false;
        p.AddResource(ResourceType.Steel, -SteelCostMilitary2);
        p.HasMilitary2 = true;
        p.TankHealthBonus += 1;
        foreach (var u in p.Units)
            if (u is Tank) { u.MaxLife += 1; u.Life = Math.Min(u.Life + 1, u.MaxLife); }
        return true;
    }

    /// <summary>
    /// A damaged structure can be repaired once it is no longer under fire: the same
    /// "not attacked this round or last" rule its natural healing follows.
    /// </summary>
    public static bool CanRepair(Structure s, int currentTurn) =>
        s.Life < s.MaxLife && currentTurn - s.LastAttackedTurn > 1;

    public static bool Repair(Structure s, int currentTurn)
    {
        if (!CanRepair(s, currentTurn) || !SpendPop(s, CostRepair)) return false;
        s.Heal(RepairAmount);
        return true;
    }

    // Unlocks uranium visibility and mining empire-wide.
    public static bool BuyHighTechnology(Player p, Structure s)
    {
        if (p.HasHighTechnology) return false;
        if (p.GetResource(ResourceType.Oil) < OilCostHighTechnology) return false;
        if (!SpendPop(s, CostHighTechnology)) return false;
        p.AddResource(ResourceType.Oil, -OilCostHighTechnology);
        p.HasHighTechnology = true;
        return true;
    }

    /// <summary>
    /// One hydrogen bomb, for one bombing run (Game.DropHydrogenBomb). It needs High
    /// Technology, Industry at the structure that builds it, uranium and people, and is
    /// spent when a bomber takes off with it: the player holds one at most, and buys again.
    /// Uranium comes in at a quarter a round from each mine, so four is sixteen mine-rounds.
    /// </summary>
    public static bool CanBuyHydrogenBomb(Player p, Structure s, out string reason)
    {
        reason = p.HydrogenBombs > 0 ? "You already hold one. Use it before buying another."
               : !p.HasHighTechnology ? "Needs High Technology."
               : !s.HasIndustry ? "Needs Industry at this structure."
               : p.GetResource(ResourceType.Uranium) < UraniumCostHydrogenBomb ? $"Needs {UraniumCostHydrogenBomb} uranium."
               : s.Population - CostHydrogenBomb < 1 ? $"Needs {CostHydrogenBomb + 1} populace here."
               : null;
        return reason == null;
    }

    public static bool BuyHydrogenBomb(Player p, Structure s)
    {
        if (!CanBuyHydrogenBomb(p, s, out _) || !SpendPop(s, CostHydrogenBomb)) return false;
        p.AddResource(ResourceType.Uranium, -UraniumCostHydrogenBomb);
        p.HydrogenBombs = 1;
        return true;
    }

    public static Army Conscript(Game game, Player p, Structure s)
    {
        // Pass the unit so the terrain check applies — otherwise the conscript can be
        // placed on a water tile next to a coastal city
        var army = new Army { UnitId = game.NextUnitId(), OwnerId = p.PlayerId, MovementPoints = 0 };
        TilePosition pos = game.FindAdjacentEmptyTile(s.Position, army);
        if (pos.X == -1) return null;
        if (!SpendPop(s, CostConscript)) return null;
        army.Position = pos;
        army.HomeStructureId = s.StructureId;
        game.ApplyMilitaryUpgrades(army, p.PlayerId);
        game.Map.GetTile(pos).Units.Add(army);
        p.Units.Add(army);
        return army;
    }
}
