using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace EmpireGame
{
    /// <summary>
    /// Developer aid behind <c>Empire.exe --self-test &lt;folder&gt;</c>: checks engine rules on
    /// small hand-built maps, with no window, and writes the results to selftest.txt. The
    /// process exit code is 0 only if every check passed.
    /// </summary>
    /// <remarks>
    /// The project has no test framework; this is the place for a rule that can be checked
    /// without playing. Each check builds its own tiny game, so checks do not affect each other.
    /// </remarks>
    public static class EngineSelfTest
    {
        private static readonly StringBuilder report = new StringBuilder();
        private static int failures;

        public static bool Run(string folder)
        {
            Directory.CreateDirectory(folder);
            report.Clear();
            failures = 0;

            Section("Boarding a transport", Boarding);
            Section("Putting passengers ashore", Unloading);
            Section("Cargo is lost with the ship", Sinking);
            Section("Launching from a carrier", CarrierLaunch);
            Section("Land masses", Landmasses);
            Section("AI carries troops across water", AiCrossing);
            Section("Combat odds and fight length", CombatOdds);
            Section("AI moves are recorded for replay", AiMoveRecording);
            Section("Attack odds match real fights", OddsEstimate);
            Section("Message log", MessageLogRules);
            Section("Production carries its leftover forward", ProductionCarryOver);

            report.AppendLine();
            report.AppendLine(failures == 0 ? "ALL CHECKS PASSED" : $"{failures} CHECK(S) FAILED");
            File.WriteAllText(Path.Combine(folder, "selftest.txt"), report.ToString());
            return failures == 0;
        }

        // ───────────────────────── plumbing ─────────────────────────

        private static void Section(string title, Action body)
        {
            report.AppendLine(title);
            try { body(); }
            catch (Exception ex) { failures++; report.AppendLine($"  FAIL  threw {ex.GetType().Name}: {ex.Message}"); }
        }

        private static void Check(bool condition, string what)
        {
            if (!condition) failures++;
            report.AppendLine($"  {(condition ? "ok  " : "FAIL")}  {what}");
        }

        // Two islands, three tiles of water between them:  LLLL~~~~LLLL  (x 0-3 land, 4-7 water, 8-11 land)
        private static Game TwoIslands(int height = 6)
        {
            var game = new Game(12, height, 2, 0, 0, 0);
            for (int x = 0; x < 12; x++)
                for (int y = 0; y < height; y++)
                    game.Map.GetTile(new TilePosition(x, y)).Terrain = x <= 3 || x >= 8 ? TerrainType.Plains : TerrainType.Ocean;
            return game;
        }

        private static T Place<T>(Game game, T unit, int owner, int x, int y) where T : Unit
        {
            unit.UnitId = game.NextUnitId();
            unit.OwnerId = owner;
            unit.Position = new TilePosition(x, y);
            game.Players[owner].Units.Add(unit);
            game.Map.GetTile(unit.Position).Units.Add(unit);
            return unit;
        }

        private static Structure AddCity(Game game, int owner, int x, int y)
        {
            var position = new TilePosition(x, y);
            Structure city = game.CreateStructure(typeof(City), position, owner);
            game.Players[owner].Structures.Add(city);
            game.Map.GetTile(position).Structure = city;
            game.Map.GetTile(position).OwnerId = owner;
            return city;
        }

        private static void MoveTo(Game game, Unit unit, int x, int y)
        {
            game.Map.GetTile(unit.Position).Units.Remove(unit);
            unit.Position = new TilePosition(x, y);
            game.Map.GetTile(unit.Position).Units.Add(unit);
        }

        // ───────────────────────── checks ─────────────────────────

        private static void Boarding()
        {
            Game game = TwoIslands();
            var ship = Place(game, new Transport(), 0, 4, 2);
            var army = Place(game, new Army(), 0, 3, 2);
            var far = Place(game, new Army(), 0, 1, 2);
            var tired = Place(game, new Tank(), 0, 3, 3);
            tired.MovementPoints = 0;
            var enemy = Place(game, new Army(), 1, 3, 1);
            var plane = Place(game, new Fighter(), 0, 3, 4);

            Check(game.CanBoard(army, ship, out _), "a land unit beside its own transport may board");
            Check(!game.CanBoard(far, ship, out _), "a unit two tiles away may not");
            Check(!game.CanBoard(tired, ship, out _), "a unit with no movement left may not");
            Check(!game.CanBoard(enemy, ship, out _), "another player's unit may not");
            Check(!game.CanBoard(plane, ship, out _), "an aircraft may not");

            Check(game.BoardTransport(army, ship), "boarding succeeds");
            Check(ship.LoadedUnits.Contains(army) && army.CarriedBy == ship, "the unit is aboard and knows its ship");
            Check(army.Position.X == -1 && !game.Map.GetTile(new TilePosition(3, 2)).Units.Contains(army), "it has left the map");
            Check(army.MovementPoints == 0, "boarding ends its move");
            Check(game.Players[0].Units.Contains(army), "it is still in its owner's unit list");

            for (int i = 0; i < Transport.MAX_CAPACITY - 1; i++)
                game.BoardTransport(Place(game, new Army(), 0, 3, 2), ship);
            Check(ship.LoadedUnits.Count == Transport.MAX_CAPACITY, $"it holds {Transport.MAX_CAPACITY}");
            Check(!game.CanBoard(Place(game, new Army(), 0, 3, 2), ship, out _), "and no more than that");
        }

        private static void Unloading()
        {
            Game game = TwoIslands();
            var ship = Place(game, new Transport(), 0, 4, 2);
            var army = Place(game, new Army(), 0, 3, 2);
            var tank = Place(game, new Tank(), 0, 3, 3);
            game.BoardTransport(army, ship);
            game.BoardTransport(tank, ship);

            MoveTo(game, ship, 7, 2);
            Place(game, new Army(), 1, 8, 1);            // enemy unit on one shore tile
            AddCity(game, 1, 8, 3);                      // enemy city on another

            List<TilePosition> tiles = game.GetUnloadTiles(ship, army);
            Check(tiles.Count == 1 && tiles[0].Equals(new TilePosition(8, 2)), "only the free shore tile is offered (not the enemy unit's, not the enemy city's, not water)");
            Check(!game.UnloadFromTransport(ship, army, new TilePosition(8, 1)), "landing on an enemy unit is refused");
            Check(!game.UnloadFromTransport(ship, army, new TilePosition(6, 2)), "landing on water is refused");

            Check(game.UnloadFromTransport(ship, army, new TilePosition(8, 2)), "landing on the free tile succeeds");
            Check(army.Position.Equals(new TilePosition(8, 2)) && game.Map.GetTile(army.Position).Units.Contains(army), "the unit is on that tile");
            Check(army.CarriedBy == null && !ship.LoadedUnits.Contains(army), "and no longer aboard");
            Check(army.MovementPoints == 0, "it cannot move again this turn");
            Check(game.Map.GetTile(new TilePosition(8, 2)).OwnerId == 0, "the tile is claimed");
            Check(ship.LoadedUnits.Count == 1, "the other passenger is still aboard");
        }

        private static void Sinking()
        {
            Game game = TwoIslands();
            var ship = Place(game, new Transport(), 0, 4, 2);
            var a = Place(game, new Army(), 0, 3, 2);
            var b = Place(game, new Tank(), 0, 3, 3);
            var ashore = Place(game, new Army(), 0, 2, 2);
            game.BoardTransport(a, ship);
            game.BoardTransport(b, ship);

            // What combat does when a ship is destroyed
            ship.Life = 0;
            game.Map.GetTile(ship.Position).Units.Remove(ship);
            game.Players[0].Units.Remove(ship);
            game.PurgeLostCargo();

            Check(!game.Players[0].Units.Contains(a) && !game.Players[0].Units.Contains(b), "both passengers are removed from their owner");
            Check(a.Life == 0 && b.Life == 0, "and are dead");
            Check(game.Players[0].Units.Contains(ashore), "a unit that was not aboard is untouched");
            Check(game.ProductionMessages.Count == 2, "each loss is reported");

            game.PurgeLostCargo();
            Check(game.Players[0].Units.Count == 1, "running the purge again changes nothing");
        }

        private static void CarrierLaunch()
        {
            Game game = TwoIslands();
            var carrier = Place(game, new Carrier(), 0, 5, 2);
            var fighter = new Fighter { UnitId = game.NextUnitId(), OwnerId = 0, Position = new TilePosition(-1, -1), HomeBaseId = -2, Fuel = 1, CarriedBy = carrier };
            game.Players[0].Units.Add(fighter);
            carrier.DockedAircraft.Add(fighter);

            Check(game.LaunchFromCarrier(carrier, fighter), "a docked aircraft can be launched");
            Check(fighter.Position.X >= 0 && Math.Max(Math.Abs(fighter.Position.X - 5), Math.Abs(fighter.Position.Y - 2)) == 1, "it appears on a tile beside the carrier");
            Check(fighter.HomeBaseId == -1 && fighter.CarriedBy == null && !carrier.DockedAircraft.Contains(fighter), "it is airborne and off the carrier");
            Check(fighter.Fuel == fighter.MaxFuel, "it is refuelled");

            var bomber = new Bomber { UnitId = game.NextUnitId(), OwnerId = 0, Position = new TilePosition(-1, -1), HomeBaseId = -2, CarriedBy = carrier };
            game.Players[0].Units.Add(bomber);
            carrier.DockedAircraft.Add(bomber);
            carrier.Life = 0;
            game.Map.GetTile(carrier.Position).Units.Remove(carrier);
            game.Players[0].Units.Remove(carrier);
            game.PurgeLostCargo();
            Check(!game.Players[0].Units.Contains(bomber), "an aircraft still docked is lost with a sunk carrier");
            Check(game.Players[0].Units.Contains(fighter), "the one already launched is not");
        }

        private static void Landmasses()
        {
            Game game = TwoIslands();
            int[,] ids = game.ComputeLandmasses();
            Check(ids[0, 0] != 0 && ids[11, 0] != 0 && ids[0, 0] != ids[11, 0], "two islands are two land masses");
            Check(ids[5, 2] == 0, "water belongs to none");

            for (int x = 4; x <= 7; x++)
                game.Map.GetTile(new TilePosition(x, 0)).HasBridge = true;
            ids = game.ComputeLandmasses();
            Check(ids[0, 0] == ids[11, 0], "a bridge across joins them into one");
        }

        private static void AiCrossing()
        {
            Game game = TwoIslands();
            game.Players[1].Name = "AI";
            AddCity(game, 1, 1, 2);                 // the AI's island (left)
            AddCity(game, 0, 10, 2);                // the human's island (right)
            Place(game, new Army(), 1, 2, 1);
            Place(game, new Army(), 1, 2, 2);
            Place(game, new Tank(), 1, 2, 3);
            var ship = Place(game, new Transport(), 1, 4, 3);
            foreach (Player p in game.Players) p.UpdateVision(game.Map);

            int rightIsland = game.ComputeLandmasses()[10, 2];
            var ai = new AIController(game, AIPlaystyle.Balanced);

            int boardedOnTurn = 0, landedOnTurn = 0;
            for (int turn = 1; turn <= 14 && landedOnTurn == 0; turn++)
            {
                game.CurrentPlayerIndex = 1;
                ai.ExecuteAITurn(game.Players[1]);

                if (boardedOnTurn == 0 && ship.LoadedUnits.Count > 0) boardedOnTurn = turn;
                int[,] ids = game.ComputeLandmasses();
                if (game.Players[1].Units.Any(u => u is LandUnit && u.Position.X >= 0 && ids[u.Position.X, u.Position.Y] == rightIsland))
                    landedOnTurn = turn;

                game.NextTurn();    // wraps to player 0 and runs the end-of-round mechanics
                game.NextTurn();    // back to the AI
            }

            Check(boardedOnTurn > 0, boardedOnTurn > 0 ? $"its troops boarded the transport (turn {boardedOnTurn})" : "its troops boarded the transport");
            Check(landedOnTurn > 0, landedOnTurn > 0 ? $"and were put ashore on the enemy island (turn {landedOnTurn})" : "and were put ashore on the enemy island within 14 turns");
            Check(game.Players[1].Units.All(u => u.Position.X >= 0 || u.CarriedBy != null || IsStored(game.Players[1], u)),
                "no AI unit is left off the map without being aboard or in storage");
        }

        // Fights are random, so these are measured over many fights and checked against a
        // band around the expected value. Bands are wide enough that a correct build does
        // not fail by chance, and narrow enough that the old odds (about 60% and 64% for
        // the first and last below) fall outside them.
        private static void CombatOdds()
        {
            const int fights = 4000;

            (double firstRound, int longest, int unresolved, int flaggedWhileAlive, int promotedWithoutKill) Measure(
                Func<Unit> attackerOf, Func<Unit> defenderOf, bool atSea)
            {
                int won = 0, longest = 0, unresolved = 0, flagged = 0, promoted = 0;
                for (int i = 0; i < fights; i++)
                {
                    Game game = TwoIslands();
                    Unit attacker = Place(game, attackerOf(), 0, atSea ? 5 : 2, 2);
                    Unit defender = Place(game, defenderOf(), 1, atSea ? 6 : 3, 2);
                    CombatResult result = game.CalculateCombat(attacker, defender, attacker.Position);

                    if (result.Rounds[0].AttackerWon && !result.Rounds[0].Tie) won++;
                    longest = Math.Max(longest, result.Rounds.Count);
                    if (attacker.Life > 0 && defender.Life > 0)
                    {
                        unresolved++;
                        if (result.AttackerWon || result.DefenderWon) flagged++;
                        if (attacker.IsVeteran || defender.IsVeteran) promoted++;
                    }
                }
                return (won / (double)fights, longest, unresolved, flagged, promoted);
            }

            void Band(string what, double value, double low, double high) =>
                Check(value >= low && value <= high, $"{what}: {value:P0} of first rounds (expected {low:P0} to {high:P0})");

            var tankArmy = Measure(() => new Tank(), () => new Army(), false);
            Band("Tank attacking Army", tankArmy.firstRound, 0.74, 0.83);
            // Expected about 21%: the Tank also gets its +5 matchup bonus when it strikes back
            Band("Army attacking Tank", Measure(() => new Army(), () => new Tank(), false).firstRound, 0.16, 0.26);
            Band("Army attacking Army", Measure(() => new Army(), () => new Army(), false).firstRound, 0.44, 0.55);
            Band("Battleship attacking Patrol Boat", Measure(() => new Battleship(), () => new PatrolBoat(), true).firstRound, 0.86, 0.93);

            var slog = Measure(() => new Battleship(), () => new Battleship(), true);
            Check(slog.longest <= Game.MaxRoundsPerAttack && tankArmy.longest <= Game.MaxRoundsPerAttack,
                $"no fight runs past {Game.MaxRoundsPerAttack} rounds");
            Check(slog.unresolved > 0, $"evenly matched 3-life ships often break off with both afloat ({slog.unresolved} of {fights})");
            Check(slog.flaggedWhileAlive == 0, "a fight that breaks off names no winner");
            Check(slog.promotedWithoutKill == 0, "and promotes nobody to veteran");
        }

        // The replay can only be as good as the record: every change of position an AI unit
        // makes in a turn must appear in MovesThisTurn, in order, with no gaps.
        private static void AiMoveRecording()
        {
            Game game = TwoIslands();
            AddCity(game, 1, 1, 2);
            AddCity(game, 0, 10, 2);
            Place(game, new Army(), 1, 2, 1);
            Place(game, new Army(), 1, 2, 2);
            Place(game, new Tank(), 1, 2, 3);
            Place(game, new Transport(), 1, 4, 3);
            foreach (Player p in game.Players) p.UpdateVision(game.Map);

            var ai = new AIController(game, AIPlaystyle.Balanced);
            int turnsChecked = 0, totalMoves = 0;
            bool everyChangeRecorded = true, everyChainUnbroken = true, everyStepAdjacent = true;

            for (int turn = 1; turn <= 8; turn++)
            {
                var before = game.Players[1].Units.ToDictionary(u => u, u => u.Position);

                game.CurrentPlayerIndex = 1;
                ai.ExecuteAITurn(game.Players[1]);
                turnsChecked++;
                totalMoves += ai.MovesThisTurn.Count;

                foreach (var unit in before.Keys)
                {
                    var mine = ai.MovesThisTurn.Where(m => ReferenceEquals(m.Unit, unit)).ToList();
                    TilePosition start = before[unit], end = unit.Position;

                    // A unit that was on the map and is now somewhere else on it must have a record
                    if (start.X >= 0 && end.X >= 0 && !start.Equals(end) && mine.Count == 0)
                        everyChangeRecorded = false;

                    for (int i = 0; i < mine.Count; i++)
                    {
                        if (i > 0 && !mine[i].From.Equals(mine[i - 1].To)) everyChainUnbroken = false;
                        if (Math.Max(Math.Abs(mine[i].From.X - mine[i].To.X), Math.Abs(mine[i].From.Y - mine[i].To.Y)) != 1)
                            everyStepAdjacent = false;
                    }
                    if (mine.Count > 0 && start.X >= 0 && !mine[0].From.Equals(start)) everyChainUnbroken = false;
                    if (mine.Count > 0 && end.X >= 0 && !mine[mine.Count - 1].To.Equals(end)) everyChainUnbroken = false;
                }

                game.NextTurn();
                game.NextTurn();
            }

            Check(totalMoves > 0, $"moves were recorded ({totalMoves} over {turnsChecked} AI turns, including boarding, sailing and landing)");
            Check(everyChangeRecorded, "every unit that changed tile has a record");
            Check(everyChainUnbroken, "each unit's records run from where it started to where it ended, with no gap");
            Check(everyStepAdjacent, "every recorded step is to a neighbouring tile");
        }

        // The preview is only worth showing if it is right. For several matchups, fight the
        // real thing thousands of times and compare how often each ending happens with what
        // EstimateCombat said beforehand.
        private static void OddsEstimate()
        {
            const int fights = 6000;
            const double tolerance = 0.03;

            void Compare(string what, Func<Game, (Unit attacker, Unit defender)> setup)
            {
                Game first = TwoIslands();
                var (a0, d0) = setup(first);
                int lifeA = a0.Life, lifeD = d0.Life;
                bool veteranA = a0.IsVeteran, veteranD = d0.IsVeteran;
                Game.CombatOdds odds = first.EstimateCombat(a0, d0, a0.Position);
                Check(a0.Life == lifeA && d0.Life == lifeD && a0.IsVeteran == veteranA && d0.IsVeteran == veteranD,
                    $"{what}: estimating changes nothing");
                Check(Math.Abs(odds.DefenderDestroyed + odds.AttackerDestroyed + odds.BothDestroyed + odds.BrokenOff - 1) < 1e-9,
                    $"{what}: the four endings add up to 100%");

                int destroyed = 0, lost = 0, both = 0, brokenOff = 0;
                for (int i = 0; i < fights; i++)
                {
                    Game game = TwoIslands();
                    var (attacker, defender) = setup(game);
                    game.CalculateCombat(attacker, defender, attacker.Position);
                    if (attacker.Life <= 0 && defender.Life <= 0) both++;
                    else if (defender.Life <= 0) destroyed++;
                    else if (attacker.Life <= 0) lost++;
                    else brokenOff++;
                }

                bool close = Math.Abs(destroyed / (double)fights - odds.DefenderDestroyed) <= tolerance
                          && Math.Abs(lost / (double)fights - odds.AttackerDestroyed) <= tolerance
                          && Math.Abs(both / (double)fights - odds.BothDestroyed) <= tolerance
                          && Math.Abs(brokenOff / (double)fights - odds.BrokenOff) <= tolerance;
                Check(close, $"{what}: predicted destroy {odds.DefenderDestroyed:P0} / lose {odds.AttackerDestroyed:P0} / break off {odds.BrokenOff:P0}; "
                           + $"fought destroy {destroyed / (double)fights:P0} / lose {lost / (double)fights:P0} / break off {brokenOff / (double)fights:P0}");
            }

            Compare("Tank on Army", g => (Place(g, new Tank(), 0, 2, 2), Place(g, new Army(), 1, 3, 2)));
            Compare("Army on Tank", g => (Place(g, new Army(), 0, 2, 2), Place(g, new Tank(), 1, 3, 2)));
            Compare("Battleship on Battleship", g => (Place(g, new Battleship(), 0, 5, 2), Place(g, new Battleship(), 1, 6, 2)));
            Compare("Veteran Tank on Army in a city", g =>
            {
                Unit tank = Place(g, new Tank(), 0, 2, 2);
                tank.IsVeteran = true;
                AddCity(g, 1, 3, 2);
                return (tank, Place(g, new Army(), 1, 3, 2));
            });
            Compare("Artillery volley from three tiles", g => (Place(g, new Artillery(), 0, 0, 2), Place(g, new Army(), 1, 3, 2)));

            // Structures: the estimate against repeated real attacks on a fresh city
            Game cityGame = TwoIslands();
            Structure city = AddCity(cityGame, 1, 3, 2);
            Unit bomber = Place(cityGame, new Bomber(), 0, 2, 2);
            var (hitChance, average, _) = cityGame.EstimateStructureAttack(bomber, city);
            int hits = 0;
            long damageTotal = 0;
            for (int i = 0; i < fights; i++)
            {
                city.Life = city.MaxLife;
                int before = city.Life;
                cityGame.AttackStructure(bomber, city);
                if (city.Life < before) { hits++; damageTotal += before - city.Life; }
            }
            double foughtHit = hits / (double)fights;
            double foughtAverage = hits == 0 ? 0 : damageTotal / (double)hits;
            Check(Math.Abs(foughtHit - hitChance) <= tolerance && Math.Abs(foughtAverage - average) <= 0.25,
                $"Bomber on a full-strength city: predicted hit {hitChance:P0}, {average:0.0} damage; fought hit {foughtHit:P0}, {foughtAverage:0.0} damage");
        }

        private static void MessageLogRules()
        {
            var log = new MessageLog();
            log.AddMessage("\U0001F4A5 Enemy mine destroyed!", MessageType.Success);
            GameMessage blast = log.Items[0];
            Check(blast.Text == "Enemy mine destroyed!" && blast.IconKey == "Blast", "a leading emoji becomes an icon and leaves the text");
            Check(!blast.HasLocation, "a message with no coordinates has no location");

            log.AddMessage("\U0001F4CD Waypoint set \u2192 (41,18). Tank will advance over multiple turns.", MessageType.Info);
            GameMessage waypoint = log.Items[1];
            Check(waypoint.HasLocation && waypoint.Location.Value.Equals(new TilePosition(41, 18)), "coordinates written as (x,y) are picked up as the message's place");

            log.AddMessage("You captured Port Royal! (2 connected mine(s) also transferred)", MessageType.Success);
            Check(!log.Items[2].HasLocation, "other brackets are not mistaken for coordinates");

            log.AddMessage("=== Turn 7 begins ===", MessageType.Success);
            Check(log.Items[3].IsDivider && log.Items[3].Text == "Turn 7 begins", "a turn banner becomes a divider");

            log.AddMessage("\U0001F480 Fighter lost with the carrier.", MessageType.Production, inferType: true);
            log.AddMessage("\u26A0 Airport at Aldershot full.", MessageType.Production, inferType: true);
            log.AddMessage("Tank completed at Aldershot.", MessageType.Production, inferType: true);
            Check(log.Items[4].Type == MessageType.Error && log.Items[5].Type == MessageType.Warning && log.Items[6].Type == MessageType.Production,
                "engine messages take their kind from their emoji: a loss, a warning, and plain production");
        }

        // A city makes 8 points a turn and an Army costs 20: three turns make 24, so 4 are
        // left over. Two Armies in a row should take 3 + 2 turns, not 3 + 3.
        private static void ProductionCarryOver()
        {
            int RoundsToBuild(int armies, out double progressAfter, out City builtBy)
            {
                Game game = TwoIslands();
                var city = (City)AddCity(game, 0, 1, 2);
                AddCity(game, 1, 10, 2);
                for (int i = 0; i < armies; i++)
                    city.ProductionQueue.Enqueue(new UnitProductionOrder(typeof(Army), "Army"));

                int rounds = 0;
                while (city.Barracks.Count < armies && rounds < 20)
                {
                    game.NextTurn();   // to player 1
                    game.NextTurn();   // back to player 0: the round's production runs
                    rounds++;
                }
                progressAfter = city.CurrentProductionProgress;
                builtBy = city;
                return rounds;
            }

            int one = RoundsToBuild(1, out double afterOne, out City cityOne);
            Check(cityOne.ProductionPointsPerTurn == 8 && new UnitProductionOrder(typeof(Army), "Army").TotalCost == 20,
                "the figures this check assumes still hold (city 8 a turn, Army 20)");
            Check(one == 3, $"one Army takes 3 rounds (took {one})");
            Check(afterOne == 0, "with nothing else queued the leftover is dropped, not banked");

            int two = RoundsToBuild(2, out _, out _);
            Check(two == 5, $"two Armies take 5 rounds, the second starting 4 points ahead (took {two}; 6 means the leftover was lost)");

            int five = RoundsToBuild(5, out _, out _);
            Check(five == 13, $"five Armies take 13 rounds: 100 points at 8 a turn (took {five}; 15 without carry-over)");

            // Capture wipes the half-built unit
            Game captured = TwoIslands();
            var taken = (City)AddCity(captured, 1, 3, 2);
            taken.ProductionQueue.Enqueue(new UnitProductionOrder(typeof(Tank), "Tank"));
            taken.CurrentProductionProgress = 17;
            captured.ClearGarrisonOnCapture(taken, captured.Players[1]);
            Check(taken.CurrentProductionProgress == 0 && taken.ProductionQueue.Count == 0, "a captured city keeps none of the old owner's production");
        }

        private static bool IsStored(Player player, Unit unit) =>
            player.Structures.OfType<City>().Any(c => c.Barracks.Contains(unit) || c.MotorPool.Contains(unit) || c.Airport.Contains(unit))
            || player.Structures.OfType<Base>().Any(b => b.Barracks.Contains(unit) || b.MotorPool.Contains(unit) || b.Airport.Contains(unit) || b.Shipyard.Contains(unit));
    }
}
