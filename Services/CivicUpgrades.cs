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
                     CostHydrogenBomb = 15, UraniumCostHydrogenBomb = 4,
                     CostMarket = 20,
                     // Walls, towers and repairs are built of something: steel, as well as hands
                     SteelCostFortify = 5, SteelCostWatchtower = 3, SteelCostRepair = 4;

    /// <summary>Steel to repair one point of a unit's life in a hangar or shipyard. It used to be free.</summary>
    public const int SteelPerLifeRepaired = 1;

    // What each upgrade does, in the words the player is shown: on its button, in its
    // tooltip and in the help screen. Kept here, beside the code that does it, and
    // checked against that code in --self-test, so the two cannot drift apart. The
    // buttons used to show a name and a price and nothing else.
    public const double IndustryProduction = 0.125, HousingGrowth = 0.5;
    public const int FortifyLife = 5, WatchtowerVision = 1, TreasuryGold = 1, MilitaryLife = 1;

    public static string EffectIndustry => $"+{IndustryProduction * 100:0.#}% production at this structure";
    public static string EffectFortify => $"+{FortifyLife} maximum life for this structure";
    public static string EffectWatchtower => $"This structure sees {WatchtowerVision} tile further";
    public static string EffectHousing => $"+{HousingGrowth:0.#} populace a turn here";
    public static string EffectTreasury => $"+{TreasuryGold} gold a turn from this structure";
    public static string EffectMilitary1 => $"+{MilitaryLife} life for every Army you have or build";
    public static string EffectMilitary2 => $"+{MilitaryLife} life for every Tank you have or build";
    public static string EffectHighTechnology => "Shows uranium on the map and lets you mine it";
    public static string EffectHydrogenBomb => $"One bombing run that cannot miss: {Game.HydrogenBombDamage} damage";
    public static string EffectConscript => "Raises an Army beside this structure at once";
    public static string EffectRepair => $"Restores up to {RepairAmount} life to this structure";
    public static string EffectMarket => "Trade steel, oil and uranium for gold; sell surplus by rule";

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
        s.ProductionBonus += IndustryProduction;
        return true;
    }

    public static bool BuyFortify(Player owner, Structure s)
    {
        if (s.HasFortifications) return false;
        if (owner.GetResource(ResourceType.Steel) < SteelCostFortify) return false;
        if (!SpendPop(s, CostFortify)) return false;
        owner.AddResource(ResourceType.Steel, -SteelCostFortify);
        s.HasFortifications = true;
        s.MaxLife += FortifyLife;
        s.Heal(FortifyLife);
        return true;
    }

    public static bool BuyWatchtower(Player owner, Structure s)
    {
        if (s.HasWatchtower) return false;
        if (owner.GetResource(ResourceType.Steel) < SteelCostWatchtower) return false;
        if (!SpendPop(s, CostWatchtower)) return false;
        owner.AddResource(ResourceType.Steel, -SteelCostWatchtower);
        s.HasWatchtower = true;
        s.VisionRange += WatchtowerVision;
        return true;
    }

    public static bool BuyHousing(Structure s)
    {
        if (s.HasHousing || !SpendPop(s, CostHousing)) return false;
        s.HasHousing = true;
        s.GrowthBonus += HousingGrowth;
        return true;
    }

    public static bool BuyTreasury(Structure s)
    {
        if (s.HasTreasury || !SpendPop(s, CostTreasury)) return false;
        s.HasTreasury = true;
        s.GoldBonus += TreasuryGold;
        return true;
    }

    public static bool BuyMilitary1(Player p, Structure s)
    {
        if (p.HasMilitary1 || !SpendPop(s, CostMilitary1)) return false;
        p.HasMilitary1 = true;
        p.ArmyHealthBonus += MilitaryLife;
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
        p.TankHealthBonus += MilitaryLife;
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

    public static bool Repair(Player owner, Structure s, int currentTurn)
    {
        if (!CanRepair(s, currentTurn)) return false;
        if (owner.GetResource(ResourceType.Steel) < SteelCostRepair) return false;
        if (!SpendPop(s, CostRepair)) return false;
        owner.AddResource(ResourceType.Steel, -SteelCostRepair);
        s.Heal(RepairAmount);
        return true;
    }

    /// <summary>
    /// The Market: once bought, the player may trade steel, oil and uranium for gold
    /// (Services/Market.cs) and set ceilings above which a resource is sold automatically.
    /// One for the whole empire.
    /// </summary>
    public static bool BuyMarket(Player p, Structure s)
    {
        if (p.HasMarket || !SpendPop(s, CostMarket)) return false;
        p.HasMarket = true;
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
