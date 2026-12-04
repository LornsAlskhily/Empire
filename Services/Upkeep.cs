using System;
using System.Collections.Generic;
using System.Linq;

/// <summary>
/// What it costs to keep units in the field, and who pays. The one place for the rates,
/// the free support each structure gives, and what happens when the bill cannot be met;
/// the engine, the window, the help screen and the AI all read it.
///
/// Until this existed nothing cost anything once it was built, so by the middle of a game
/// the stockpiles only grew and stopped mattering.
///
/// A city supports 3 army-type units and 1 mechanized unit for nothing, a base 2
/// army-type units, a mine nothing: the units homed there (Unit.HomeStructureId) fill
/// those places and the rest pay each turn. A start is one city, two armies and a tank,
/// so the opening costs nothing.
/// </summary>
public static class Upkeep
{
    public enum UnitClass { Army, Mechanized, Heavy }

    public const int CityArmySlots = 3, CityMechanizedSlots = 1, BaseArmySlots = 2, BaseMechanizedSlots = 0;

    // Per turn, for a unit no structure supports. Fractions build up from turn to turn.
    // These began at 0.5 / 1 / 2 gold and 0.25 / 0.5 oil. Played out over whole games
    // (--playthrough), at those rates every player's gold sat at zero from about round 70
    // and no city was taken in 400 rounds. At these, with the AI saving a share of its
    // income and city walls lowered, cities change hands and a human with a large army
    // still sees the bill reach their income.
    public const double ArmyGold = 0.2, MechanizedGold = 0.4, HeavyGold = 0.8;
    public const double MechanizedOil = 0.25, HeavyOil = 0.5;   // raised again with the market: oil should be something a fleet runs out of

    /// <summary>
    /// Developer aid only (the playthrough): with this set nothing is charged, so a game
    /// with upkeep can be compared with the same game without it. Never set in play.
    /// </summary>
    internal static bool Suspended;

    /// <summary>
    /// The AI keeps this share of its gold and oil income back from upkeep, so that it
    /// saves. Building until upkeep took the whole income left every computer player at
    /// zero gold for good: nothing to replace a loss with, and never the mass to take a
    /// city. Played out, no game ended.
    /// </summary>
    public const double AiSavingShare = 0.3;

    /// <summary>
    /// With this many turns of shortfall in hand (after paying for the unit), the AI
    /// builds past what its income keeps: a war chest is for spending. When the chest is
    /// gone AiBalanceBooks disbands what can no longer be paid for.
    /// </summary>
    public const int AiReserveTurns = 20;

    public static UnitClass ClassOf(Unit unit) => ClassOf(unit.GetType());

    public static UnitClass ClassOf(Type type) =>
        type == typeof(Army) || type == typeof(Spy) || type == typeof(Sapper) || type == typeof(Miner) ? UnitClass.Army
        : type == typeof(Bomber) || type == typeof(Carrier) || type == typeof(Battleship) || type == typeof(Submarine)
          || typeof(Satellite).IsAssignableFrom(type) ? UnitClass.Heavy
        : UnitClass.Mechanized;

    /// <summary>
    /// A machine burns oil to keep running only if it took oil to build. A tank, a gun or
    /// a patrol boat is built without any, so a player with no oil well can still field
    /// and move them; charging those oil would strand the second tank of every game.
    /// </summary>
    public static bool BurnsOil(Type type) =>
        UnitProductionOrder.GetCost(type).TryGetValue(ResourceType.Oil, out int oil) && oil > 0;

    public static (double Gold, double Oil) CostOf(Type type)
    {
        UnitClass kind = ClassOf(type);
        double gold = kind == UnitClass.Army ? ArmyGold : kind == UnitClass.Heavy ? HeavyGold : MechanizedGold;
        double oil = kind == UnitClass.Army || !BurnsOil(type) ? 0 : kind == UnitClass.Heavy ? HeavyOil : MechanizedOil;
        return (gold, oil);
    }

    public static (double Gold, double Oil) CostOf(Unit unit) => CostOf(unit.GetType());

    public static (int Armies, int Mechanized) FreeSlots(Structure structure) =>
        structure.IsUnderFullSiege ? (0, 0)     // a besieged structure can keep no one, as it earns nothing
        : structure is City ? (CityArmySlots, CityMechanizedSlots)
        : structure is Base ? (BaseArmySlots, BaseMechanizedSlots)
        : (0, 0);

    public sealed class UnitStatus
    {
        public Unit Unit;
        public Structure Home;      // null: no home, or its home is no longer its owner's
        public bool Supported;      // kept by its home for nothing
        public double Gold, Oil;    // what it costs a turn; 0 when supported
    }

    public sealed class Report
    {
        public List<UnitStatus> Units = new List<UnitStatus>();
        public double Gold, Oil;
        public Dictionary<Structure, (int Armies, int Mechanized)> Used = new Dictionary<Structure, (int, int)>();

        public UnitStatus For(Unit unit) => Units.FirstOrDefault(s => ReferenceEquals(s.Unit, unit));
        public double Of(ResourceType type) => type == ResourceType.Gold ? Gold : type == ResourceType.Oil ? Oil : 0;
    }

    /// <summary>
    /// Every living unit of a player with its home, whether that home keeps it, and what
    /// it costs otherwise. A structure's places go to its own homed units; among machines
    /// the dearest to keep takes the free place.
    /// </summary>
    public static Report Assess(Player player)
    {
        var report = new Report();
        var homes = player.Structures.Where(s => s is City || s is Base).ToDictionary(s => s.StructureId);
        foreach (Structure home in homes.Values) report.Used[home] = (0, 0);

        foreach (Unit unit in player.Units.Where(u => u.Life > 0))
        {
            homes.TryGetValue(unit.HomeStructureId, out Structure home);
            var (gold, oil) = CostOf(unit);
            report.Units.Add(new UnitStatus { Unit = unit, Home = home, Gold = gold, Oil = oil });
        }

        foreach (var group in report.Units.Where(s => s.Home != null).GroupBy(s => s.Home))
        {
            var (armySlots, mechanizedSlots) = FreeSlots(group.Key);
            int armies = 0, machines = 0;
            foreach (UnitStatus status in group.OrderByDescending(s => s.Gold + s.Oil).ThenBy(s => s.Unit.UnitId))
            {
                bool army = ClassOf(status.Unit) == UnitClass.Army;
                if (army ? armies < armySlots : machines < mechanizedSlots)
                {
                    status.Supported = true;
                    status.Gold = status.Oil = 0;
                    if (army) armies++; else machines++;
                }
            }
            report.Used[group.Key] = (armies, machines);
        }

        report.Gold = report.Units.Sum(s => s.Gold);
        report.Oil = report.Units.Sum(s => s.Oil);
        return report;
    }

    /// <summary>
    /// Takes a turn's upkeep from the stockpile, straight after income. Stockpiles are whole
    /// numbers and the rates are not, so the part of a unit of gold or oil already taken but
    /// not yet used is kept as credit (Player.UpkeepCredit): one unsupported army takes 1
    /// gold every second turn. A stockpile never goes below zero: when stockpile and credit
    /// cannot cover the bill the cheapest units are paid first and the rest are marked
    /// unpaid for the turn (Unit.UnpaidGold / UnpaidOil), which the engine then acts on.
    /// A debt is not carried.
    /// </summary>
    public static void Charge(Game game, Player player)
    {
        foreach (Unit unit in player.Units) unit.UnpaidGold = unit.UnpaidOil = false;
        if (Suspended) { player.InDeficit = false; return; }

        Report report = Assess(player);
        bool wasShort = player.InDeficit;
        int unpaid = 0;

        foreach (ResourceType type in new[] { ResourceType.Gold, ResourceType.Oil })
        {
            double bill = report.Of(type);
            double credit = player.UpkeepCredit.TryGetValue(type, out double carried) ? carried : 0;
            double funds = player.GetResource(type) + credit;

            if (bill <= funds + 1e-9)
            {
                double after = Math.Max(0, funds - bill);
                int whole = (int)Math.Floor(after + 1e-9);
                player.SetResource(type, whole);
                player.UpkeepCredit[type] = after - whole;
                continue;
            }

            // Not enough: spend what there is on the cheapest units, and the rest go without
            double left = funds;
            foreach (UnitStatus status in report.Units.OrderBy(s => type == ResourceType.Gold ? s.Gold : s.Oil).ThenBy(s => s.Unit.UnitId))
            {
                double cost = type == ResourceType.Gold ? status.Gold : status.Oil;
                if (cost <= 0) continue;
                if (cost <= left + 1e-9) { left -= cost; continue; }
                if (type == ResourceType.Gold) status.Unit.UnpaidGold = true; else status.Unit.UnpaidOil = true;
            }
            player.SetResource(type, 0);
            player.UpkeepCredit[type] = 0;
        }

        unpaid = player.Units.Count(u => u.IsUnpaid);
        player.InDeficit = unpaid > 0;

        if (!player.IsAI)
        {
            if (player.InDeficit && !wasShort)
                game.ProductionMessages.Enqueue($"⚠ Upkeep cannot be paid: {unpaid} unit{(unpaid == 1 ? "" : "s")} went without this turn. Unpaid units lose 1 life a turn, machines without oil cannot move, and nothing is being built.");
            else if (!player.InDeficit && wasShort)
                game.ProductionMessages.Enqueue("✓ Upkeep is being paid again. Production has resumed.");
        }

        // One warning, the turn before the money runs out
        bool tight = !player.InDeficit && TurnsUntilShort(game, player, report) == 1;
        if (tight && !player.UpkeepWarned && !player.IsAI)
            game.ProductionMessages.Enqueue("⚠ Upkeep will outrun your stockpile next turn. Rehome units to a city or base with room, or build fewer.");
        player.UpkeepWarned = tight;
    }

    /// <summary>
    /// How many more turns the stockpiles cover the bill: 0 when already short, a large
    /// number when income keeps up.
    /// </summary>
    public static int TurnsUntilShort(Game game, Player player, Report report = null)
    {
        report ??= Assess(player);
        var income = player.GetResourceIncome(game.Map);
        double scale = player.IsAI ? game.AIIncomeMultiplier : 1.0;
        int turns = int.MaxValue;
        foreach (ResourceType type in new[] { ResourceType.Gold, ResourceType.Oil })
        {
            double net = (income.TryGetValue(type, out double earned) ? earned * scale : 0) - report.Of(type);
            if (net >= 0) continue;
            turns = Math.Min(turns, (int)Math.Floor(player.GetResource(type) / -net) + 1);
        }
        return turns;
    }

    /// <summary>
    /// The AI's bookkeeping at the start of its turn. First it rehomes: any unit that is
    /// paying moves, on paper, to a city or base of its owner's with a place free. Then,
    /// if it still cannot pay next turn's bill, it disbands paying units, foot units and
    /// the weakest first, until it can. A human does the same by hand (Set home, Disband);
    /// an AI that did neither sat in deficit for good, its army worn down to 1 life and
    /// its cities building nothing. Returns how many units it disbanded.
    /// </summary>
    public static int AiBalanceBooks(Game game, Player player)
    {
        if (Suspended) return 0;
        Report report = Assess(player);
        foreach (UnitStatus status in report.Units.Where(s => !s.Supported).OrderByDescending(s => s.Gold + s.Oil).ToList())
        {
            bool army = ClassOf(status.Unit) == UnitClass.Army;
            foreach (Structure home in report.Used.Keys.ToList())
            {
                var (armySlots, mechanizedSlots) = FreeSlots(home);
                var used = report.Used[home];
                if (!(army ? used.Armies < armySlots : used.Mechanized < mechanizedSlots)) continue;
                status.Unit.HomeStructureId = home.StructureId;
                report.Used[home] = army ? (used.Armies + 1, used.Mechanized) : (used.Armies, used.Mechanized + 1);
                break;
            }
        }

        // With no city or base left there is no production to protect and nothing to
        // rehome to: a remnant keeps what it has and fights on unpaid.
        if (report.Used.Count == 0) return 0;

        int disbanded = 0;
        for (int guard = 0; guard < 200; guard++)
        {
            report = Assess(player);
            if (TurnsUntilShort(game, player, report) > 1) break;
            UnitStatus spare = report.Units
                .Where(s => !s.Supported && !(s.Unit is Transport) && !(s.Unit is Carrier))
                .OrderBy(s => ClassOf(s.Unit) == UnitClass.Army ? 0 : 1).ThenBy(s => s.Unit.Life).ThenBy(s => s.Unit.UnitId)
                .FirstOrDefault();
            if (spare == null) break;
            game.DisbandUnit(spare.Unit);
            disbanded++;
        }
        return disbanded;
    }

    /// <summary>
    /// Whether the AI should add a unit of this type at this structure: yes if the
    /// structure would keep it for nothing, or upkeep with it still leaves AiSavingShare
    /// of income unspent, or there is a war chest of AiReserveTurns of the shortfall to
    /// spend. Without this the AI builds until its build money is gone and then cannot
    /// keep what it built.
    /// </summary>
    public static bool AiCanSustain(Game game, Player player, Structure builder, Type type)
    {
        if (Suspended) return true;
        Report report = Assess(player);
        bool army = ClassOf(type) == UnitClass.Army;
        var (armySlots, mechanizedSlots) = FreeSlots(builder);
        report.Used.TryGetValue(builder, out var used);
        if (army ? used.Armies < armySlots : used.Mechanized < mechanizedSlots)
            return true;

        var (gold, oil) = CostOf(type);
        var income = player.GetResourceIncome(game.Map);
        double scale = player.IsAI ? game.AIIncomeMultiplier : 1.0;
        var price = UnitProductionOrder.GetCost(type);
        bool Covers(ResourceType resource, double bill, double extra)
        {
            if (extra <= 0) return true;
            double earnedNow = income.TryGetValue(resource, out double earned) ? earned * scale : 0;
            double net = earnedNow - bill - extra;
            double left = player.GetResource(resource) - (price.TryGetValue(resource, out int cost) ? cost : 0);
            if (net >= earnedNow * AiSavingShare) return true;              // still saving its share
            return left >= AiReserveTurns * Math.Max(1, -net);              // or spending a war chest
        }
        return Covers(ResourceType.Gold, report.Gold, gold) && Covers(ResourceType.Oil, report.Oil, oil);
    }

    /// <summary>
    /// For a game saved before units had homes: gives each unit the structure it is stored
    /// in, or else its owner's nearest city or base. Does nothing once any unit has a home.
    /// </summary>
    public static void AssignMissingHomes(Game game)
    {
        if (game.Players.Any(p => p.Units.Any(u => u.HomeStructureId != -1)))
            return;

        foreach (Player player in game.Players)
        {
            List<Structure> homes = player.Structures.Where(s => s is City || s is Base).ToList();
            if (homes.Count == 0) continue;

            foreach (Unit unit in player.Units)
            {
                Structure holder = homes.FirstOrDefault(s => Holds(s, unit));
                if (holder == null && unit.Position.X >= 0)
                    holder = homes.OrderBy(s => Math.Max(Math.Abs(s.Position.X - unit.Position.X), Math.Abs(s.Position.Y - unit.Position.Y))).First();
                unit.HomeStructureId = (holder ?? homes[0]).StructureId;
            }
        }
    }

    private static bool Holds(Structure structure, Unit unit) =>
        structure is City city ? city.Airport.Cast<Unit>().Concat(city.MotorPool).Concat(city.Barracks).Any(u => ReferenceEquals(u, unit))
        : structure is Base fort && fort.Airport.Cast<Unit>().Concat(fort.MotorPool).Concat(fort.Barracks).Concat(fort.Shipyard).Any(u => ReferenceEquals(u, unit));

    public static string Describe(double gold, double oil) =>
        oil > 0 ? $"{gold:0.##} gold, {oil:0.##} oil" : $"{gold:0.##} gold";
}
