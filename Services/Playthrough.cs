using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace EmpireGame
{
    /// <summary>
    /// Developer aid: plays whole games from the first turn to the last without the window
    /// and audits the state of the game after every player's turn, to find inconsistencies
    /// a single rule check does not: a unit in two places, a structure two players both
    /// list, an aircraft flying on no fuel, a message with a hole in it.
    ///
    ///   Empire.exe --playthrough &lt;folder&gt;
    ///
    /// The human seat is played here by the same decision code the computer players use,
    /// with a few things only a human can do added on top (buying and dropping a hydrogen
    /// bomb). Everything goes through the engine, so this exercises the rules, the upkeep,
    /// the news and the engine's messages for a human player. It does NOT exercise the
    /// window: clicks, the panels, the combat dialog, and the move, attack and capture code
    /// that lives in MainWindow are not run.
    ///
    /// Each anomaly is reported once, with the turn it was first seen and how often it
    /// recurred. An anomaly is a question, not a verdict: read the code before believing it.
    /// </summary>
    public static class Playthrough
    {
        private sealed class Finding
        {
            public string Text;
            public int FirstRound, Count;
            public string Example;
        }

        private sealed class GameLog
        {
            public readonly StringBuilder Text = new StringBuilder();
            public readonly Dictionary<string, Finding> Findings = new Dictionary<string, Finding>();
            public readonly List<string> Messages = new List<string>();
            public readonly Dictionary<string, int> Tally = new Dictionary<string, int>();
            public readonly Dictionary<Unit, (TilePosition At, string When)> LastSeen = new Dictionary<Unit, (TilePosition, string)>();
            public int Round;

            public void Count(string what, int by = 1) => Tally[what] = (Tally.TryGetValue(what, out int n) ? n : 0) + by;

            public void Flag(string kind, string detail)
            {
                if (!Findings.TryGetValue(kind, out Finding finding))
                    Findings[kind] = finding = new Finding { Text = kind, FirstRound = Round, Example = detail };
                finding.Count++;
            }
        }

        public static void Run(string folder)
        {
            Directory.CreateDirectory(folder);
            var summary = new StringBuilder();
            // The last two repeat the first two with upkeep switched off, to tell what
            // upkeep changed about how a game goes from what was already so.
            var cases = new (MapType Map, int Size, int Opponents, int Seed, Difficulty Level, bool NoUpkeep)[]
            {
                (MapType.Continents, 50, 3, 1001, Difficulty.Normal, false),
                (MapType.Pangea, 50, 3, 1002, Difficulty.Normal, false),
                (MapType.Islands, 50, 2, 1003, Difficulty.Hard, false),
                (MapType.Archipelago, 50, 2, 1004, Difficulty.Normal, false),
                (MapType.PeninsulaAndIslands, 75, 4, 1005, Difficulty.Easy, false),
                (MapType.Continents, 50, 3, 1001, Difficulty.Normal, true),
                (MapType.Pangea, 50, 3, 1002, Difficulty.Normal, true),
            };

            int number = 0;
            foreach (var one in cases)
            {
                number++;
                var settings = new GameSettings
                {
                    CommanderName = "Hannibal", MapType = one.Map, MapSize = one.Size, NumberOfOpponents = one.Opponents,
                    Seed = one.Seed, Difficulty = one.Level, InitialTileSize = 16
                };
                Upkeep.Suspended = one.NoUpkeep;
                GameLog log;
                try { log = Play(settings, 400); }
                finally { Upkeep.Suspended = false; }
                File.WriteAllText(Path.Combine(folder, $"game{number}_{one.Map}.txt"), log.Text.ToString());
                File.WriteAllLines(Path.Combine(folder, $"game{number}_{one.Map}_messages.txt"), log.Messages);

                summary.AppendLine($"GAME {number}: {one.Map} {one.Size}x{one.Size}, {one.Opponents} opponents, {one.Level}, seed {one.Seed}{(one.NoUpkeep ? "  ** UPKEEP OFF **" : "")}");
                summary.AppendLine("  " + string.Join("  ", log.Tally.OrderBy(t => t.Key).Select(t => $"{t.Key}: {t.Value}")));
                summary.AppendLine(log.Text.ToString().Split('\n').LastOrDefault(l => l.StartsWith("RESULT")) ?? "RESULT: (none)");
                if (log.Findings.Count == 0) summary.AppendLine("  no anomalies");
                foreach (Finding finding in log.Findings.Values.OrderBy(f => f.FirstRound))
                    summary.AppendLine($"  [{finding.Count,5}x, first round {finding.FirstRound,3}] {finding.Text}\n           e.g. {finding.Example}");
                summary.AppendLine();
            }
            File.WriteAllText(Path.Combine(folder, "playthrough.txt"), summary.ToString());
        }

        private static GameLog Play(GameSettings settings, int mostRounds)
        {
            var log = new GameLog();
            Game game = new MainWindow(settings).PreviewGame;
            Player human = game.Players[0];
            human.Personality ??= new AIPersonality(settings.CommanderName, AIPlaystyle.Balanced);
            var brain = new AIController(game);
            var random = new Random(settings.Seed);

            log.Text.AppendLine($"{settings.MapType} {settings.MapSize}x{settings.MapSize}, seed {settings.Seed}. Players: " +
                                string.Join(", ", game.Players.Select(p => $"{p.Name}{(p.IsAI ? "" : " (the human seat)")}")));
            log.Messages.Add(NewsDesk.Welcome(settings.CommanderName));
            Audit(game, log, "at the start");

            string result = null;
            try
            {
                for (log.Round = 1; log.Round <= mostRounds && result == null; log.Round++)
                {
                    // One full round: every seat in turn. NextTurn runs the round's mechanics
                    // when it wraps back to the first seat.
                    for (int seat = 0; seat < game.Players.Count; seat++)
                    {
                        Player player = game.CurrentPlayer;
                        bool alive = player.Structures.Count > 0 || player.Units.Count > 0;
                        if (alive)
                        {
                            if (!player.IsAI) HumanOnly(game, player, log, random);
                            brain.ExecuteAITurn(player);
                            if (!player.IsAI) RunOrders(game, log);
                        }
                        Drain(game, log, player);
                        Audit(game, log, $"after {player.Name}'s turn");
                        game.NextTurn();
                    }
                    Drain(game, log, human);
                    Audit(game, log, "after the round's mechanics");

                    if (log.Round % 10 == 0) log.Text.AppendLine(Standing(game, log.Round));

                    var standing = game.Players.Where(p => p.Structures.Any(s => s is City || s is Base)).ToList();
                    if (standing.Count <= 1)
                        result = $"RESULT: over in round {log.Round}. " + (standing.Count == 1 ? $"{standing[0].Name} holds the last cities." : "Nobody holds a city.");
                }
            }
            catch (Exception ex)
            {
                log.Flag("EXCEPTION: " + ex.GetType().Name + ": " + ex.Message, ex.StackTrace?.Split('\n').FirstOrDefault(l => l.Contains(".cs:"))?.Trim() ?? "(no source line)");
                log.Text.AppendLine(ex.ToString());
                result = $"RESULT: stopped by an exception in round {log.Round}.";
            }

            log.Text.AppendLine(Standing(game, Math.Min(log.Round, mostRounds)));
            log.Text.AppendLine(result ?? $"RESULT: not over after {mostRounds} rounds. " + Standing(game, mostRounds));
            return log;
        }

        private static string Standing(Game game, int round) =>
            $"round {round,3}: " + string.Join(" | ", game.Players.Select(p =>
                $"{p.Name}: {p.Structures.Count(s => s is City)}c {p.Structures.Count(s => s is Base)}b {p.Structures.Count(s => s is Mine)}m, " +
                $"{p.Units.Count}u, gold {p.Gold} steel {p.Steel} oil {p.Oil}{(p.HasMarket ? " M" : "")}{(p.InDeficit ? " DEFICIT" : "")}{(p.HasBeenEliminated ? " (out)" : "")}"))
            + " || market: " + string.Join(", ", Market.Traded.Select(r => $"{Market.Name(r)} {game.MarketStock(r)} @ {Market.SellPrice(game, r):0.00}"));

        // ───────────────────────── the human seat ─────────────────────────

        // What only a human does in the window: the hydrogen bomb. Bought when it can be,
        // and dropped by a bomber that can reach an enemy city or base this turn.
        private static void HumanOnly(Game game, Player human, GameLog log, Random random)
        {
            foreach (Structure maker in human.Structures.Where(s => s is City || s is Base).ToList())
                if (CivicUpgrades.BuyHydrogenBomb(human, maker))
                    log.Messages.Add($"[round {log.Round}] (human) bought a hydrogen bomb at {maker.GetName()}");

            if (human.HydrogenBombs <= 0) return;
            foreach (Bomber bomber in human.Units.OfType<Bomber>().Where(b => b.Position.X >= 0 && b.MovementPoints >= b.MaxMovementPoints).ToList())
            {
                Structure target = game.Players.Where(p => p != human).SelectMany(p => p.Structures.Where(s => s is City || s is Base))
                    .Where(s => Math.Max(Math.Abs(s.Position.X - bomber.Position.X), Math.Abs(s.Position.Y - bomber.Position.Y)) <= bomber.MaxMovementPoints)
                    .OrderByDescending(s => s.Life).FirstOrDefault();
                if (target == null) continue;

                human.HydrogenBombs--;
                bomber.CurrentOrders.Type = OrderType.BombingRun;
                game.AddAutomaticOrder(new AutomaticOrder(bomber, target.Position, AutomaticOrderType.BombingRun) { HydrogenBomb = true });
                log.Messages.Add($"[round {log.Round}] (human) hydrogen bomb run on {target.GetName()} ({target.Life}/{target.MaxLife})");
                RunOrders(game, log);
                return;
            }
        }

        // The automatic orders, as the window runs them at the start of the human's turn
        private static void RunOrders(Game game, GameLog log)
        {
            var orders = game.AutomaticOrdersQueue.ToList();
            game.AutomaticOrdersQueue.Clear();
            foreach (AutomaticOrder order in orders)
            {
                var (again, spotted) = game.ProcessAutomaticOrder(order, null, null).GetAwaiter().GetResult();
                if (again && !spotted) game.AutomaticOrdersQueue.Enqueue(order);
            }
        }

        // What the window drains: engine messages, the news, the replays and the naming queues
        private static void Drain(Game game, GameLog log, Player player)
        {
            while (game.ProductionMessages.Count > 0)
            {
                string message = game.ProductionMessages.Dequeue();
                log.Messages.Add($"[round {log.Round}] {message}");
                CheckText(message, log, "engine message");
            }
            game.GatherNews(0);
            foreach (string headline in NewsDesk.Compose(game, 0))
            {
                log.Messages.Add($"[round {log.Round}] ENN> {headline}");
                CheckText(headline, log, "headline");
                if (headline.Contains("has fallen")) log.Count("cities/bases captured");
                if (headline.Contains("is no more")) log.Count("cities/bases destroyed");
                if (headline.Contains("the end of")) log.Count("powers eliminated");
                if (headline.Contains("has lost") || headline.Contains("has won")) log.Count("human battle headlines");
                if (headline.Contains("treasury is empty")) log.Count("human deficits");
            }
            game.PendingCombatReplays.Clear();
            game.PendingASATKills.Clear();
            game.CompletedBases.Clear();
            game.CompletedBridges.Clear();

            // A geosynchronous satellite waits off the map for its owner to station it
            foreach (Player owner in game.Players)
                foreach (GeosynchronousSatellite waiting in owner.Units.OfType<GeosynchronousSatellite>().Where(s => s.Position.X < 0 && s.Life > 0).ToList())
                {
                    Structure near = owner.Structures.FirstOrDefault();
                    if (near == null) continue;
                    waiting.Position = near.Position;
                    game.Map.GetTile(near.Position).Units.Add(waiting);
                }
        }

        private static void CheckText(string text, GameLog log, string what)
        {
            if (string.IsNullOrWhiteSpace(text)) { log.Flag($"An empty {what}", "(empty)"); return; }
            foreach (string bad in new[] { "{", "}", "(-1,-1)", "(-1, -1)", "System.", "null", "NaN", "  " })
                if (text.Contains(bad))
                    log.Flag($"A {what} containing \"{bad}\"", text);
            if (text.Contains("an unknown power")) log.Flag($"A {what} about \"an unknown power\"", text);
            if (text.Contains("City (")) log.Flag($"A {what} naming a city by its coordinates, not a name", text);
        }

        // ───────────────────────── the audit ─────────────────────────

        private static string Where(Unit unit) => unit.Position.X < 0 ? "off the map" : $"({unit.Position.X},{unit.Position.Y})";

        private static void Audit(Game game, GameLog log, string when)
        {
            void Flag(string kind, string detail) => log.Flag(kind, $"round {log.Round}, {when}: {detail}");

            var unitIds = new HashSet<int>();
            var structureIds = new HashSet<int>();
            var seenUnits = new HashSet<Unit>();
            var missionUnits = new HashSet<Unit>(game.AutomaticOrdersQueue.SelectMany(o => o.Escorts.Concat(new[] { o.TankerUnit })).Where(u => u != null));

            // Structures
            foreach (Player player in game.Players)
                foreach (Structure s in player.Structures)
                {
                    string name = $"{player.Name}'s {s.GetType().Name} {s.GetName()}";
                    if (!structureIds.Add(s.StructureId)) Flag("Two structures share an id, or one is in two players' lists", name);
                    if (s.OwnerId != player.PlayerId) Flag("A structure is listed by a player who is not its owner", name);
                    // A city or base at 0 life is not gone: it has been beaten down and stands
                    // open until someone walks in and takes it. A mine at 0 is destroyed, and
                    // should have been removed the moment it was.
                    if (s.Life <= 0 && s is Mine) Flag("A destroyed mine is still on the map and in its owner's list", name);
                    if (s.Life > s.MaxLife) Flag("A structure has more life than its maximum", $"{name} {s.Life}/{s.MaxLife}");
                    Tile tile = game.Map.GetTile(s.Position);
                    if (tile == null || !ReferenceEquals(tile.Structure, s)) Flag("A structure is not on the tile it says it is on", name);
                    else if (tile.OwnerId != s.OwnerId && !(s is Mine)) Flag("A city or base stands on a tile owned by someone else", $"{name}, tile owner {tile.OwnerId}");
                    if (s.Population < 1) Flag("A structure's populace is below 1", $"{name}: {s.Population}");

                    if (s is City city)
                    {
                        if (city.Airport.Count > City.MAX_AIRPORT_CAPACITY) Flag("An airport holds more than its capacity", $"{name}: {city.Airport.Count}");
                        if (city.Barracks.Count > City.MAX_BARRACKS_CAPACITY) Flag("A barracks holds more than its capacity", $"{name}: {city.Barracks.Count}");
                        Stored(city.Airport.Cast<Unit>().Concat(city.MotorPool).Concat(city.Barracks), s, player, name);
                        foreach (AirUnit parked in city.Airport)
                            if (parked.HomeBaseId != s.StructureId) Flag("An aircraft in a hangar does not record that hangar", $"{parked.GetName()} in {name}, HomeBaseId {parked.HomeBaseId}");
                    }
                    else if (s is Base fort)
                    {
                        if (fort.Airport.Count > Base.MAX_AIRPORT_CAPACITY) Flag("An airport holds more than its capacity", $"{name}: {fort.Airport.Count}");
                        if (fort.Barracks.Count > Base.MAX_BARRACKS_CAPACITY) Flag("A barracks holds more than its capacity", $"{name}: {fort.Barracks.Count}");
                        if (fort.Shipyard.Count > Base.MAX_SHIPYARD_CAPACITY) Flag("A shipyard holds more than its capacity", $"{name}: {fort.Shipyard.Count}");
                        if (fort.Shipyard.Count > 0 && !fort.HasShipyard) Flag("Ships are stored at a base with no shipyard", name);
                        Stored(fort.Airport.Cast<Unit>().Concat(fort.MotorPool).Concat(fort.Barracks).Concat(fort.Shipyard), s, player, name);
                        foreach (AirUnit parked in fort.Airport)
                            if (parked.HomeBaseId != s.StructureId) Flag("An aircraft in a hangar does not record that hangar", $"{parked.GetName()} in {name}, HomeBaseId {parked.HomeBaseId}");
                    }
                }

            void Stored(IEnumerable<Unit> units, Structure s, Player player, string name)
            {
                foreach (Unit unit in units)
                {
                    if (!player.Units.Contains(unit)) Flag("A stored unit is not in its owner's unit list", $"{unit.GetName()} in {name}");
                    if (unit.OwnerId != player.PlayerId) Flag("A structure stores another player's unit", $"{unit.GetName()} (owner {unit.OwnerId}) in {name}");
                    if (unit.Position.X >= 0) Flag("A stored unit also has a position on the map", $"{unit.GetName()} in {name} at {Where(unit)}");
                    if (!seenUnits.Add(unit)) Flag("A unit is stored in two places", $"{unit.GetName()} in {name}");
                }
            }

            var storedSomewhere = new HashSet<Unit>(seenUnits);

            // Units
            foreach (Player player in game.Players)
            {
                var transit = new HashSet<Unit>(player.RehomeTransitOrders.SelectMany(o => o.Units));
                foreach (Unit unit in player.Units)
                {
                    string name = $"{player.Name}'s {unit.GetName()} #{unit.UnitId}";
                    if (!unitIds.Add(unit.UnitId)) Flag("Two units share an id, or one is in two players' lists", name);
                    if (unit.OwnerId != player.PlayerId) Flag("A unit is listed by a player who is not its owner", name);
                    if (unit.Life <= 0) Flag("A dead unit is still in its owner's list", $"{name} at {Where(unit)}");
                    if (unit.Life > unit.MaxLife) Flag("A unit has more life than its maximum", $"{name} {unit.Life}/{unit.MaxLife}");
                    if (unit.MovementPoints > unit.MaxMovementPoints + 1e-9 || unit.MovementPoints < -1e-9)
                        Flag("A unit's movement is outside 0 to its maximum", $"{name}: {unit.MovementPoints}/{unit.MaxMovementPoints}");
                    if (unit.Experience > Unit.EliteAt || (unit.IsElite && !unit.IsVeteran)) Flag("A unit's experience and rank disagree", $"{name}: {unit.Experience}, veteran {unit.IsVeteran}, elite {unit.IsElite}");
                    if (unit.IsUnpaid && !player.InDeficit) Flag("A unit is marked unpaid while its owner is not in deficit", name);

                    if (unit.Position.X >= 0)
                    {
                        Tile tile = game.Map.GetTile(unit.Position);
                        if (tile == null) { Flag("A unit is at a position off the edge of the map", $"{name} at {Where(unit)}"); continue; }
                        if (!tile.Units.Contains(unit)) Flag("A unit has a map position but is not on that tile", $"{name} at {Where(unit)}");
                        if (storedSomewhere.Contains(unit)) continue;   // reported above
                        if (unit.CarriedBy != null) Flag("A unit aboard a vessel also has a position on the map", $"{name} at {Where(unit)}");
                        if (!(unit is AirUnit) && !(unit is Satellite) && !unit.CanMoveOn(tile.Terrain) && !tile.HasBridge && tile.Structure == null)
                        {
                            string before = log.LastSeen.TryGetValue(unit, out var seen)
                                ? (seen.At.X < 0 ? $"off the map {seen.When}" : $"at ({seen.At.X},{seen.At.Y}) on {game.Map.GetTile(seen.At).Terrain} {seen.When}")
                                : "not seen before";
                            bool moved = !log.LastSeen.TryGetValue(unit, out var prior) || !prior.At.Equals(unit.Position);
                            if (moved)
                                Flag($"A {unit.GetName()} stands on {tile.Terrain}, which its own CanMoveOn rule says it cannot enter", $"{name} at {Where(unit)}; it was {before}");
                        }
                        if (unit is LandUnit && tile.Structure != null && tile.Structure.OwnerId != unit.OwnerId && !(tile.Structure is Mine))
                            Flag("A land unit stands on an enemy city or base that still belongs to the enemy", $"{name} on {tile.Structure.GetName()} at {Where(unit)}");
                        if (unit is AirUnit flier)
                        {
                            if (flier.HomeBaseId >= 0) Flag("An aircraft on the map still records a hangar", $"{name} at {Where(unit)}, HomeBaseId {flier.HomeBaseId}");
                            if (flier.Fuel <= 0) Flag("An aircraft is in the air with no fuel", $"{name} at {Where(unit)}");
                            if (flier.Fuel > flier.MaxFuel) Flag("An aircraft has more fuel than its tanks hold", $"{name}: {flier.Fuel}/{flier.MaxFuel}");
                        }
                    }
                    else
                    {
                        bool carried = unit.CarriedBy != null;
                        bool waiting = unit is GeosynchronousSatellite;
                        if (!storedSomewhere.Contains(unit) && !carried && !transit.Contains(unit) && !missionUnits.Contains(unit) && !waiting)
                            Flag("A unit is off the map and in no hangar, barracks, vessel, convoy or mission", name);
                        if (carried)
                        {
                            Unit vessel = unit.CarriedBy;
                            bool aboard = vessel is Transport ship ? ship.LoadedUnits.Contains(unit) : vessel is Carrier carrier && carrier.DockedAircraft.Contains(unit);
                            if (!aboard) Flag("A unit says it is aboard a vessel that does not list it", $"{name} aboard {vessel.GetName()} #{vessel.UnitId}");
                            if (vessel.Life <= 0 || !player.Units.Contains(vessel)) Flag("A unit is aboard a vessel that no longer exists", name);
                        }
                    }

                    if (unit is Submarine sub && (sub.AirLeft < 0 || sub.AirLeft > Submarine.MaxAir)) Flag("A submarine's air is outside 0 to its maximum", $"{name}: {sub.AirLeft}");
                    if (unit is Sapper sapper && (sapper.IsBuildingBase || sapper.IsBuildingBridge) &&
                        Math.Max(Math.Abs(sapper.Position.X - sapper.BuildTarget.X), Math.Abs(sapper.Position.Y - sapper.BuildTarget.Y)) > 1)
                        Flag("A sapper is building something it is no longer next to", $"{name} at {Where(unit)}, building at ({sapper.BuildTarget.X},{sapper.BuildTarget.Y})");
                }

                foreach (ResourceType resource in ResourceRegistry.Currencies)
                    if (player.GetResource(resource) < 0) Flag("A stockpile is below zero", $"{player.Name}: {resource} {player.GetResource(resource)}");

                var orbits = player.Units.OfType<OrbitingSatellite>().Where(s => s.Life > 0).Select(s => s.Orbit).ToList();
                if (orbits.Count != orbits.Distinct().Count()) Flag("Two orbiting satellites share an orbit", player.Name);
                if (!new HashSet<OrbitType>(orbits).SetEquals(player.DeployedOrbitTypes))
                    Flag("The orbits a player has registered do not match the satellites it has", $"{player.Name}: registered {string.Join("/", player.DeployedOrbitTypes)}, flying {string.Join("/", orbits)}");

                bool hasAnything = player.Structures.Count > 0 || player.Units.Count > 0;
                if (player.HasBeenEliminated && hasAnything)
                    Flag("A player marked eliminated still has units or structures", $"{player.Name}: {player.Structures.Count} structures, {player.Units.Count} units");
                if (player.IsAI && !player.HasBeenEliminated && !hasAnything && game.TurnNumber > 3)
                    Flag("A computer player with nothing left is not marked eliminated", player.Name);
            }

            // Tiles
            for (int x = 0; x < game.Map.Width; x++)
                for (int y = 0; y < game.Map.Height; y++)
                {
                    Tile tile = game.Map.GetTile(new TilePosition(x, y));
                    if (tile.Structure != null && !game.Players.Any(p => p.Structures.Contains(tile.Structure)))
                        Flag("A tile holds a structure that no player lists", $"{tile.Structure.GetType().Name} {tile.Structure.GetName()} at ({x},{y})");
                    if (tile.Units.Count == 0) continue;

                    foreach (Unit unit in tile.Units)
                    {
                        Player owner = game.Players.FirstOrDefault(p => p.PlayerId == unit.OwnerId);
                        if (owner == null || !owner.Units.Contains(unit)) Flag("A tile holds a unit that its owner does not list", $"{unit.GetName()} #{unit.UnitId} (owner {unit.OwnerId}) at ({x},{y})");
                        if (unit.Position.X != x || unit.Position.Y != y) Flag("A tile holds a unit whose own position is elsewhere", $"{unit.GetName()} #{unit.UnitId} on ({x},{y}) says {Where(unit)}");
                    }
                    if (tile.Units.Count != tile.Units.Distinct().Count()) Flag("A tile lists the same unit twice", $"({x},{y})");

                    var ground = tile.Units.Where(u => !(u is Satellite) && !(u is AirUnit)).ToList();
                    if (ground.Select(u => u.OwnerId).Distinct().Count() > 1)
                    {
                        // Tell apart the cases a spy explains (it walks among the enemy) from the ones nothing explains
                        var owners = ground.GroupBy(u => u.OwnerId).ToList();
                        bool spyExplains = owners.Count(g => g.Any(u => !(u is Spy))) <= 1;
                        string who = string.Join(", ", ground.Select(u => $"{u.GetName()} of player {u.OwnerId}"));
                        Flag(spyExplains ? "A spy shares a tile with another player's units (is that meant?)"
                                         : "Units of two players, neither side all spies, stand on one tile", $"({x},{y}): {who}");
                    }
                    foreach (var group in tile.Units.Where(u => !(u is Satellite)).GroupBy(u => u.OwnerId))
                        if (group.Count() > Game.MaxUnitsPerTile)
                            Flag($"More than {Game.MaxUnitsPerTile} of one player's units share a tile", $"({x},{y}): {group.Count()} of player {group.Key}: " + string.Join(", ", group.Select(u => u.GetName())));
                }

            foreach (Player player in game.Players)
                foreach (Unit unit in player.Units)
                    log.LastSeen[unit] = (unit.Position, when);

            // Orders
            foreach (AutomaticOrder order in game.AutomaticOrdersQueue)
            {
                Player owner = game.Players.FirstOrDefault(p => p.PlayerId == order.Unit.OwnerId);
                if (order.Unit.Life <= 0 || owner == null || !owner.Units.Contains(order.Unit))
                    Flag("An order is queued for a unit that no longer exists", $"{order.OrderType} for {order.Unit.GetName()} #{order.Unit.UnitId}");
            }
        }
    }
}
