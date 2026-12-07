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
        private static string outputFolder;

        public static bool Run(string folder)
        {
            Directory.CreateDirectory(folder);
            outputFolder = folder;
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
            Section("Each piece moves where its type should", PieceMovement);
            Section("Vehicles keep off mountains", VehiclesKeepOffMountains);
            Section("Who may attack whom", AttackRules);
            Section("Submarines: diving, air and detection", SubmarineRules);
            Section("Patrol boats in deep water", PatrolBoatDeepWater);
            Section("Next Unit leaves units on a route until last", RoutedUnitsComeLast);
            Section("A building sapper stands sentry", BuildingSapperStandsSentry);
            Section("Civic upgrades do what they say, and no more", CivicUpgradeEffects);
            Section("The AI buys civic upgrades", AiCivicUpgrades);
            Section("Civic upgrades say what they do", CivicUpgradesSayWhatTheyDo);
            Section("A unit on a route uses its whole move", RouteProgress);
            Section("Patrolling aircraft refuel", PatrolRefuelling);
            Section("A patrol visits each waypoint in turn", PatrolVisitsEachWaypoint);
            Section("Bombs hit by the size of the target", BombsHitByTargetSize);
            Section("Guns against walls", GunsAgainstWalls);
            Section("Suicide missions are spotted before take-off", MissionFuelWarnings);
            Section("The hydrogen bomb", HydrogenBombRules);
            Section("Upkeep and homes", UpkeepAndHomes);
            Section("The AI lives within its means", AiLivesWithinItsMeans);
            Section("Enterprise News Network", NewsNetwork);
            Section("ENN commentators", NewsCommentatorsSpeak);
            Section("Steel, oil and the market", SteelOilAndTheMarket);
            Section("The Start form remembers its choices", StartFormRemembers);
            Section("The title board", TitleBoardLooksLikeTheGame);
            Section("Aircraft fly in a straight line", AirPaths);
            Section("Experience, veterans and elites", ExperienceRules);
            Section("Supply lines through a tile", SupplyLineInfoOnTiles);
            Section("A destroyed mine is gone at once", DestroyedMineIsGoneAtOnce);
            Section("A map seed gives the same map again", SeededMaps);
            Section("Save and load", SaveRoundTrip);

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

        // ───────────────────────── the pieces ─────────────────────────

        private static Game OpenSea(int width = 14, int height = 8) => new Game(width, height, 2, 0, 0, 0);   // all Ocean

        private static void Round(Game game)
        {
            game.NextTurn();
            game.NextTurn();   // back to player 0: the round's mechanics run
            game.ProductionMessages.Clear();
        }

        // Every unit type in the game appears in exactly one row, so a new type that is
        // not given a row fails the first check.
        private static void PieceMovement()
        {
            TerrainType[] land = { TerrainType.Land, TerrainType.Plains, TerrainType.Forest, TerrainType.Hills };
            TerrainType[] water = { TerrainType.Ocean, TerrainType.CoastalWater };
            var foot = new[] { typeof(Army), typeof(Spy), typeof(Miner), typeof(Sapper) };
            var wheeled = new[] { typeof(Tank), typeof(Artillery), typeof(AntiAircraft) };
            var ships = new[] { typeof(Carrier), typeof(Battleship), typeof(Destroyer), typeof(Submarine), typeof(PatrolBoat), typeof(Transport) };
            var aircraft = new[] { typeof(Fighter), typeof(Bomber), typeof(Tanker) };
            var orbit = new[] { typeof(OrbitingSatellite), typeof(GeosynchronousSatellite), typeof(ASATSatellite) };

            var every = typeof(Unit).Assembly.GetTypes().Where(t => typeof(Unit).IsAssignableFrom(t) && !t.IsAbstract).ToList();
            var covered = foot.Concat(wheeled).Concat(ships).Concat(aircraft).Concat(orbit).ToList();
            Check(every.All(covered.Contains) && covered.Count == every.Count,
                $"all {every.Count} unit types are accounted for below" + (every.Except(covered).Any() ? ": missing " + string.Join(", ", every.Except(covered).Select(t => t.Name)) : ""));

            bool Enters(Type type, TerrainType terrain, bool bridge = false)
            {
                var unit = (Unit)Activator.CreateInstance(type);
                var tile = new Tile(new TilePosition(0, 0), terrain) { HasBridge = bridge };
                return unit.CanMoveOn(terrain) | bridge && tile.GetMovementCost(unit) < 1000;
            }

            Check(foot.All(t => land.All(x => Enters(t, x)) && Enters(t, TerrainType.Mountain) && !water.Any(x => Enters(t, x))),
                "Army, Spy, Miner and Sapper cross all land including mountains, and no water");
            Check(wheeled.All(t => land.All(x => Enters(t, x)) && !Enters(t, TerrainType.Mountain) && !water.Any(x => Enters(t, x))),
                "Tank, Artillery and Anti-Aircraft cross land but not mountains, and no water");
            Check(foot.Concat(wheeled).All(t => Enters(t, TerrainType.Ocean, bridge: true)), "every land unit can cross a bridge");
            Check(ships.All(t => water.All(x => Enters(t, x)) && !land.Any(x => Enters(t, x)) && !Enters(t, TerrainType.Mountain)),
                "every ship sails ocean and coastal water, and no land");
            Check(aircraft.All(t => land.Concat(water).Append(TerrainType.Mountain).All(x => Enters(t, x)
                    && new Tile(new TilePosition(0, 0), x).GetMovementCost((Unit)Activator.CreateInstance(t)) == 1.0)),
                "aircraft fly over everything at one movement point a tile");
            Check(orbit.All(t => ((Unit)Activator.CreateInstance(t)).MaxMovementPoints == 0),
                "satellites have no movement of their own: they follow their orbit");

            var slowOnHills = new Tile(new TilePosition(0, 0), TerrainType.Hills).GetMovementCost(new Army());
            Check(slowOnHills == 2.0 && new Tile(new TilePosition(0, 0), TerrainType.Forest).GetMovementCost(new Tank()) == 1.5,
                "rough ground costs land units more (hills 2, forest 1.5)");
        }

        private static void AttackRules()
        {
            Game game = OpenSea();
            bool May(Unit attacker, Unit defender) => game.CanAttack(attacker, defender, out _);

            var unarmed = new Unit[] { new Transport(), new Tanker(), new Sapper(), new Miner(), new OrbitingSatellite(), new GeosynchronousSatellite(), new ASATSatellite() };
            Check(unarmed.All(u => u.Attack == 0 && !May(u, new Army()) && !game.CanAttackStructure(u, out _)),
                "Transport, Tanker, Sapper, Miner and the satellites are unarmed: they attack neither units nor structures");

            var armed = new Unit[] { new Army(), new Tank(), new Artillery(), new AntiAircraft(), new Spy(), new Fighter(), new Bomber(),
                                     new Carrier(), new Battleship(), new Destroyer(), new PatrolBoat() };
            Check(armed.All(u => May(u, new Army()) && May(u, new Fighter()) && May(u, new Destroyer()) && game.CanAttackStructure(u, out _)),
                "every armed piece except the submarine may attack land units, aircraft, ships and structures");
            Check(armed.Append(new Submarine()).All(u => !May(u, new OrbitingSatellite())), "nothing but an ASAT touches a satellite");

            var sub = new Submarine();
            Check(May(sub, new Battleship()) && May(sub, new Transport()) && May(sub, new Submarine()), "a submarine attacks ships");
            Check(!May(sub, new Fighter()) && !May(sub, new Army()) && !game.CanAttackStructure(sub, out _),
                "a submarine cannot attack aircraft, troops on a bridge, or anything ashore");

            var under = new Submarine { IsSubmerged = true };
            Check(new Unit[] { new Destroyer(), new Battleship(), new PatrolBoat(), new Carrier(), new Submarine() }.All(u => May(u, under)),
                "ships can attack a submerged submarine");
            Check(new Unit[] { new Fighter(), new Bomber(), new Artillery(), new Army(), new AntiAircraft() }.All(u => !May(u, under) && May(u, new Submarine())),
                "aircraft and land units cannot, though they can attack one on the surface");
        }

        private static void SubmarineRules()
        {
            Game game = OpenSea();
            var sub = Place(game, new Submarine(), 0, 6, 4);

            Check(game.Submerge(sub, out _) && sub.IsSubmerged && sub.AirLeft == Submarine.MaxAir, "a submarine dives with a full tank of air");
            Check(!game.IsHiddenFrom(sub, 0), "its owner always sees it");
            Check(game.IsHiddenFrom(sub, 1), "the enemy does not, with nothing near it");

            var battleship = Place(game, new Battleship(), 1, 8, 4);       // two tiles away
            Check(game.IsHiddenFrom(sub, 1), "a battleship two tiles off does not find it");
            MoveTo(game, battleship, 7, 4);
            Check(!game.IsHiddenFrom(sub, 1), "anything alongside does");
            MoveTo(game, battleship, 11, 4);

            var destroyer = Place(game, new Destroyer(), 1, 9, 4);         // three tiles away
            Check(game.IsHiddenFrom(sub, 1), "a destroyer three tiles off is out of sonar range");
            MoveTo(game, destroyer, 8, 6);
            Check(!game.IsHiddenFrom(sub, 1), $"a destroyer within {Game.SonarRange} tiles hears it");
            MoveTo(game, destroyer, 13, 7);

            game.Surface(sub);
            Check(!game.IsHiddenFrom(sub, 1), "on the surface it is seen like any ship");
            game.Submerge(sub, out _);

            // A sentry is not woken by what it cannot see
            battleship.IsOnSentry = true;   // 5 tiles off, inside a battleship's view
            MoveTo(game, battleship, 10, 4);
            Round(game);
            Check(battleship.IsOnSentry, "an enemy on sentry is not woken by an undetected submarine in view");

            // Air: one round used above
            Check(sub.IsSubmerged && sub.AirLeft == Submarine.MaxAir - 1, "each round under water uses one round of air");
            Round(game); Round(game);
            Check(sub.IsSubmerged && sub.AirLeft == 1, "after three rounds it is still under, with one round left");
            Round(game);
            Check(!sub.IsSubmerged && sub.AirLeft == 0, $"after {Submarine.MaxAir} rounds it is out of air and comes up by itself");
            Check(!battleship.IsOnSentry, "and the sentry that can now see it wakes");
            Check(!game.Submerge(sub, out string why) && !sub.IsSubmerged && why != null, "it cannot dive again straight away");
            Round(game);
            Check(sub.AirLeft == Submarine.MaxAir && game.Submerge(sub, out _), "a round begun on the surface refills the air, and it can dive");

            // Coming up early keeps what is left, with no refill inside the round
            Round(game);
            game.Surface(sub);
            int kept = sub.AirLeft;
            game.Submerge(sub, out _);
            Check(kept == Submarine.MaxAir - 1 && sub.AirLeft == kept, "surfacing and diving in the same round does not refill the air");

            // Firing gives it away
            var target = Place(game, new Transport(), 1, 7, 5);
            Check(sub.IsSubmerged, "(still submerged before it fires)");
            game.CalculateCombat(sub, target, sub.Position);
            Check(!sub.IsSubmerged, "attacking brings a submarine to the surface");

            // In port
            Game port = TwoIslands();
            var yard = (Base)port.CreateStructure(typeof(Base), new TilePosition(3, 2), 0);
            port.Players[0].Structures.Add(yard);
            port.Map.GetTile(yard.Position).Structure = yard;
            var docked = new Submarine { UnitId = port.NextUnitId(), OwnerId = 0, Position = yard.Position, IsSubmerged = true, AirLeft = 1 };
            port.Players[0].Units.Add(docked);
            yard.Shipyard.Add(docked);
            Check(!port.Submerge(new Submarine { Position = new TilePosition(-1, -1) }, out _), "a submarine that is not at sea cannot dive");
            Round(port);
            Check(!docked.IsSubmerged && docked.AirLeft == Submarine.MaxAir, "a submarine in a shipyard is on the surface with full air");

            // The AI uses it
            Game ai = OpenSea();
            ai.Players[1].Personality = new AIPersonality("Test", AIPlaystyle.Balanced);
            var aiSub = Place(ai, new Submarine(), 1, 3, 3);
            foreach (Player p in ai.Players) p.UpdateVision(ai.Map);
            ai.CurrentPlayerIndex = 1;
            new AIController(ai).ExecuteAITurn(ai.Players[1]);
            Check(aiSub.IsSubmerged, "an AI submarine with full air travels submerged");

            // And does not act on a boat it has not found
            Game hunt = OpenSea();
            hunt.Players[1].Personality = new AIPersonality("Test", AIPlaystyle.Aggressive);
            var quarry = Place(hunt, new Submarine(), 0, 6, 4);
            hunt.Submerge(quarry, out _);
            var hunter = Place(hunt, new Battleship(), 1, 9, 4);   // in view, not alongside, no sonar
            foreach (Player p in hunt.Players) p.UpdateVision(hunt.Map);
            int before = quarry.Life;
            for (int turn = 0; turn < 3 && hunt.IsHiddenFrom(quarry, 1); turn++)
            {
                hunt.CurrentPlayerIndex = 1;
                new AIController(hunt).ExecuteAITurn(hunt.Players[1]);
                hunter.MovementPoints = hunter.MaxMovementPoints;
                if (hunt.IsHiddenFrom(quarry, 1))
                    Check(quarry.Life == before, $"AI turn {turn + 1}: the undetected submarine is not attacked");
            }
        }

        private static void PatrolBoatDeepWater()
        {
            var deep = new Tile(new TilePosition(0, 0), TerrainType.Ocean);
            var coast = new Tile(new TilePosition(0, 0), TerrainType.CoastalWater);
            Check(coast.GetMovementCost(new PatrolBoat()) == 1.0 && deep.GetMovementCost(new PatrolBoat()) == PatrolBoat.DeepWaterMoveCost,
                $"a patrol boat pays 1 a tile in coastal water and {PatrolBoat.DeepWaterMoveCost} in open ocean");
            Check(deep.GetMovementCost(new Destroyer()) == 1.0 && deep.GetMovementCost(new Submarine()) == 1.0, "other ships are not slowed");

            double RoundWin(TerrainType under)
            {
                Game game = OpenSea();
                game.Map.GetTile(new TilePosition(5, 3)).Terrain = under;
                var boat = Place(game, new PatrolBoat(), 1, 5, 3);
                var attacker = Place(game, new Destroyer(), 0, 4, 3);
                return game.EstimateCombat(attacker, boat, attacker.Position).RoundWin;
            }
            double atCoast = RoundWin(TerrainType.CoastalWater), inDeep = RoundWin(TerrainType.Ocean);
            Check(inDeep > atCoast + 0.02, $"a destroyer wins a round against it more often in open ocean ({inDeep:P0}) than at the coast ({atCoast:P0})");
        }

        private static void RoutedUnitsComeLast()
        {
            Game game = TwoIslands();
            Player me = game.Players[0];
            var routed = Place(game, new Tank(), 0, 1, 1);
            var free = Place(game, new Army(), 0, 2, 2);
            var asleep = Place(game, new Army(), 0, 1, 3);
            asleep.Sleep();

            Check(!game.HasPlannedRoute(routed), "a unit with no orders has no planned route");
            game.AddAutomaticOrder(routed, new TilePosition(3, 4), AutomaticOrderType.MoveTo);
            routed.MovementPoints = 0.5;   // moved as far as it could; not enough left for another tile
            Check(game.HasPlannedRoute(routed) && !game.HasPlannedRoute(free), "a waypoint gives it one");

            List<Unit> visit = game.UnitsToVisit(me);
            Check(visit.Count == 1 && visit[0] == free, "Next Unit offers the unit still waiting for an order, not the one on a route");

            free.SkipThisTurn();
            visit = game.UnitsToVisit(me);
            Check(visit.Count == 1 && visit[0] == routed, "with no other active unit left, it goes to the one on a route");

            game.CancelAutomaticOrders(routed);
            free.IsSkippedThisTurn = false;
            visit = game.UnitsToVisit(me);
            Check(!game.HasPlannedRoute(routed) && visit.Count == 2 && visit.Contains(routed) && visit.Contains(free),
                "cancelling the route puts it back among the units waiting for an order");

            free.CurrentOrders.Type = OrderType.Patrol;
            free.CurrentOrders.PatrolWaypoints.Add(new TilePosition(3, 3));
            free.CurrentOrders.PatrolWaypoints.Add(new TilePosition(0, 0));
            visit = game.UnitsToVisit(me);
            Check(game.HasPlannedRoute(free) && visit.Count == 1 && visit[0] == routed, "a unit on patrol counts as on a route too");
            free.CurrentOrders.Type = OrderType.None;
            free.CurrentOrders.PatrolWaypoints.Clear();

            game.AddAutomaticOrder(routed, new TilePosition(3, 4), AutomaticOrderType.MoveTo);
            routed.MovementPoints = 0;
            free.SkipThisTurn();
            Check(game.UnitsToVisit(me).Count == 0, "a unit with no movement at all is never offered, and neither is one asleep");
        }

        // Runs the automatic orders for one round, reporting every tile a unit steps onto
        private static void RunOrdersWatched(Game game, Func<System.Threading.Tasks.Task> step)
        {
            var orders = game.AutomaticOrdersQueue.ToList();
            game.AutomaticOrdersQueue.Clear();
            foreach (AutomaticOrder order in orders)
            {
                var (again, spotted) = game.ProcessAutomaticOrder(order, null, step).GetAwaiter().GetResult();
                if (again && !spotted) game.AutomaticOrdersQueue.Enqueue(order);
            }
        }

        private static void PatrolVisitsEachWaypoint()
        {
            string Visits(Unit unit, Game game, TilePosition start, TilePosition[] waypoints, int rounds)
            {
                var names = new Dictionary<TilePosition, string> { [start] = "S" };
                for (int i = 0; i < waypoints.Length; i++) names[waypoints[i]] = ((char)('A' + i)).ToString();
                var seen = new List<string>();

                var order = new AutomaticOrder(unit, start, AutomaticOrderType.Patrol) { CurrentWaypointIndex = 1 };
                order.PatrolWaypoints = Game.PatrolCircuit(start, waypoints);
                game.AddAutomaticOrder(order);

                System.Threading.Tasks.Task Step()
                {
                    if (names.TryGetValue(unit.Position, out string name) && (seen.Count == 0 || seen[seen.Count - 1] != name))
                        seen.Add(name);
                    return System.Threading.Tasks.Task.CompletedTask;
                }
                for (int round = 0; round < rounds && unit.Life > 0; round++)
                {
                    RunOrdersWatched(game, Step);
                    game.NextTurn(); game.NextTurn();
                    game.ProductionMessages.Clear();
                }
                return string.Join(" ", seen);
            }

            Check(Game.PatrolCircuit(new TilePosition(1, 1), new[] { new TilePosition(2, 2), new TilePosition(3, 3), new TilePosition(4, 4) }).Count == 4,
                "a patrol route is the start and each waypoint once, not out and back along itself");

            Game ground = Plain(40, 12);
            var army = Place(ground, new Army(), 0, 2, 2);
            string walked = Visits(army, ground, new TilePosition(2, 2),
                new[] { new TilePosition(6, 2), new TilePosition(6, 6), new TilePosition(2, 6) }, 18);
            Check(walked.StartsWith("A B C S A B C S"), $"an army given three waypoints visits each in turn and goes round again: {walked}");

            Game air = Plain(60, 12);
            var city = AddCity(air, 0, 2, 2);
            AddCity(air, 1, 59, 11);
            var fighter = Place(air, new Fighter(), 0, 3, 2);
            string flown = Visits(fighter, air, city.Position,
                new[] { new TilePosition(12, 2), new TilePosition(12, 9), new TilePosition(3, 9) }, 10);
            Check(flown.StartsWith("A B C S A B C S") && fighter.Life > 0,
                $"a fighter does the same, through its base each lap, and does not bounce between the first two: {flown}");

            Game far = Plain(60, 12);
            var home = AddCity(far, 0, 2, 2);
            AddCity(far, 1, 59, 11);
            var six = Place(far, new Fighter(), 0, 3, 2);
            var many = Enumerable.Range(0, 6).Select(i => new TilePosition(6 + 2 * i, i % 2 == 0 ? 2 : 6)).ToArray();
            string all = Visits(six, far, home.Position, many, 8);
            Check(all.StartsWith("A B C D E F S A"), $"six waypoints are flown in the order they were set: {all}");
        }

        private static void BombsHitByTargetSize()
        {
            Game game = Plain(30, 8);
            var city = AddCity(game, 1, 20, 3);
            var fort = game.CreateStructure(typeof(Base), new TilePosition(22, 3), 1);
            var mine = new Mine(ResourceType.Steel) { OwnerId = 1, Position = new TilePosition(24, 3) };
            var bomber = Place(game, new Bomber(), 0, 19, 3);
            var tank = Place(game, new Tank(), 0, 19, 4);

            Check(Game.BombHitChance(city) == 0.95 && Game.BombHitChance(fort) == 0.80 && Game.BombHitChance(mine) == 0.70,
                "a bomber hits a city 95% of the time, a base 80%, a mine 70%");

            const int drops = 6000;
            foreach (Structure target in new[] { city, fort, mine })
            {
                int hits = 0, least = int.MaxValue, most = 0;
                for (int i = 0; i < drops; i++)
                {
                    target.Life = target.MaxLife = 60;
                    game.AttackStructure(bomber, target);
                    int dealt = 60 - target.Life;
                    if (dealt > 0) { hits++; least = Math.Min(least, dealt); most = Math.Max(most, dealt); }
                }
                double rate = hits / (double)drops, want = Game.BombHitChance(target);
                Check(Math.Abs(rate - want) < 0.035 && least == 6 && most == 14,
                    $"{target.GetType().Name}: {drops} drops hit {rate:P1} (rule {want:P0}), each for {least} to {most}");
            }

            city.Life = city.MaxLife;
            var (bombHit, bombAverage, _) = game.EstimateStructureAttack(bomber, city);
            var (tankHit, _, _) = game.EstimateStructureAttack(tank, city);
            Check(bombHit == 0.95 && bombAverage > 9.5 && bombAverage < 10.5, $"the bomb sight quotes the same rule: hit {bombHit:P0}, about {bombAverage:0.0} damage");

            // One scale for everything that hits a structure: damage goes with Power, whatever carries it
            var armed = new Unit[] { new Army(), new AntiAircraft(), new Fighter(), new Destroyer(), new Tank(), new Artillery(), new Battleship(), new Bomber() };
            var averages = armed.Select(u => { city.Life = city.MaxLife; return (Unit: u, Average: game.EstimateStructureAttack(u, city).AverageDamage); }).ToList();
            bool inOrder = true;
            for (int i = 1; i < averages.Count; i++)
                inOrder &= averages[i].Unit.Attack < averages[i - 1].Unit.Attack || averages[i].Average >= averages[i - 1].Average;
            Check(inOrder && armed.All(u => Game.StructureDamage(50, u) == Math.Max(1, (int)Math.Round(u.Attack * 1.0)))
                  && Math.Abs(averages.Last().Average - averages.First(a => a.Unit is Battleship).Average) < 1e-9,
                "a hit's damage follows Power for every unit, bombs included: " + string.Join(", ", averages.Select(a => $"{a.Unit.GetName()} {a.Average:0.#}")));
            double bomberPerRun = 0.95 * averages.Last().Average, tankPerAttack = Game.StructureHitChance(new Tank(), city) * averages.First(a => a.Unit is Tank).Average;
            Check(bomberPerRun > 3 * tankPerAttack, $"a bombing run on a city is now worth {bomberPerRun:0.0} life on average, against a tank attack's {tankPerAttack:0.0}");
            Check(tankHit < 0.5, $"a tank driving at the same city still fights its defences ({tankHit:P0})");
        }

        private static void MissionFuelWarnings()
        {
            Game game = Plain(120, 8);
            Player me = game.Players[0];
            var city = AddCity(game, 0, 2, 3);
            AddCity(game, 1, 119, 7);
            var bomber = Place(game, new Bomber(), 0, 3, 3);
            var escort = Place(game, new Fighter(), 0, 3, 4);
            var near = new TilePosition(35, 3);   // 32 tiles: 4 rounds out, 5 back
            var far = new TilePosition(59, 3);    // 56 tiles: 7 rounds out, 8 back

            Game.MissionFuel check = game.BomberMissionFuel(bomber, near, me, false);
            Check(check.Returns && check.RoundsNeeded == 9 && check.Fuel == 16 && check.Home == city,
                $"a full bomber 32 tiles from its target comes back: needs {check.RoundsNeeded} rounds of fuel, has {check.Fuel}");

            bomber.Fuel = 6;
            check = game.BomberMissionFuel(bomber, near, me, false);
            Check(!check.Returns && check.RoundsNeeded == 9 && check.Fuel == 6, "the same run on 6 rounds of fuel is a suicide mission");
            Check(game.BomberMissionFuel(bomber, near, me, true).Returns, "with a tanker it is not");
            bomber.Fuel = bomber.MaxFuel;

            Game.MissionFuel bomberFar = game.BomberMissionFuel(bomber, far, me, false);
            Game.MissionFuel escortFar = game.EscortMissionFuel(escort, bomber, far, me, false);
            Check(bomberFar.Returns && !escortFar.Returns && escortFar.RoundsNeeded == 7 && escortFar.Fuel == 6,
                $"escorts are judged separately: at 56 tiles the bomber returns but a fighter with {escortFar.Fuel} rounds cannot fly the {escortFar.RoundsNeeded} out");
            Check(game.EscortMissionFuel(escort, bomber, near, me, false).Returns && game.EscortMissionFuel(escort, bomber, far, me, true).Returns,
                "the fighter is fine on the short run, and on the long one beside a tanker");

            Game nowhere = Plain(40, 6);
            var lost = Place(nowhere, new Bomber(), 0, 3, 3);
            Check(!nowhere.BomberMissionFuel(lost, new TilePosition(10, 3), nowhere.Players[0], false).Returns, "with no base or city to land at, no bomber comes back");

            // The warning against what the engine then does
            bool Flies(int fuel, out int left)
            {
                Game sky = Plain(120, 8);
                var base0 = AddCity(sky, 0, 2, 3);
                AddCity(sky, 1, 119, 7);
                var plane = Place(sky, new Bomber(), 0, 3, 3);
                plane.Fuel = fuel;
                bool predicted = sky.BomberMissionFuel(plane, far, sky.Players[0], false).Returns;
                plane.CurrentOrders.Type = OrderType.BombingRun;
                sky.AddAutomaticOrder(new AutomaticOrder(plane, far, AutomaticOrderType.BombingRun));
                for (int round = 0; round < 30 && plane.Life > 0 && plane.HomeBaseId == -1; round++)
                {
                    RunOrders(sky);
                    if (plane.HomeBaseId != -1) break;
                    sky.NextTurn(); sky.NextTurn();
                    sky.ProductionMessages.Clear();
                }
                left = plane.Fuel;
                bool home = plane.Life > 0 && plane.HomeBaseId == base0.StructureId;
                return predicted == home && home == (fuel >= 15);
            }
            Check(Flies(16, out _) && Flies(15, out _), "flown for real, a bomber the check passes (15 or 16 rounds for a 15-round trip) lands at home");
            Check(Flies(14, out _) && Flies(10, out _), "and one it warns about (14, 10) is lost on the way back");

            // A tanker keeps the formation fuelled
            Game tanked = Plain(120, 8);
            AddCity(tanked, 0, 2, 3);
            var thirsty = Place(tanked, new Bomber(), 0, 3, 3);
            thirsty.Fuel = 2;
            var wing = new Fighter { UnitId = tanked.NextUnitId(), OwnerId = 0, Position = new TilePosition(-1, -1), HomeBaseId = -1, Fuel = 1 };
            tanked.Players[0].Units.Add(wing);
            var run = new AutomaticOrder(thirsty, far, AutomaticOrderType.BombingRun) { HasTanker = true };
            run.Escorts.Add(wing);
            tanked.AddAutomaticOrder(run);
            RunOrders(tanked);
            Check(thirsty.Fuel == thirsty.MaxFuel && wing.Fuel == wing.MaxFuel, "a tanker on the mission tops up the bomber and its escorts each round");
        }

        private static void HydrogenBombRules()
        {
            Game game = Plain(30, 8);
            Player me = game.Players[0];
            var home = AddCity(game, 0, 2, 3);
            home.Population = 40;

            bool Refused(string because) =>
                !CivicUpgrades.CanBuyHydrogenBomb(me, home, out string why) && why.Contains(because) && !CivicUpgrades.BuyHydrogenBomb(me, home);

            me.AddResource(ResourceType.Uranium, CivicUpgrades.UraniumCostHydrogenBomb + 1);
            Check(Refused("High Technology"), "the hydrogen bomb cannot be bought without High Technology");
            me.HasHighTechnology = true;
            Check(Refused("Industry"), "nor without Industry at the structure");
            home.HasIndustry = true;
            me.SetResource(ResourceType.Uranium, CivicUpgrades.UraniumCostHydrogenBomb - 1);
            Check(Refused("uranium"), "nor without the uranium");
            me.SetResource(ResourceType.Uranium, CivicUpgrades.UraniumCostHydrogenBomb + 1);
            home.Population = CivicUpgrades.CostHydrogenBomb;
            Check(Refused("populace"), $"nor by a structure that would be emptied ({CivicUpgrades.CostHydrogenBomb} citizens, one must stay)");

            home.Population = 40;
            Check(CivicUpgrades.BuyHydrogenBomb(me, home) && me.HydrogenBombs == 1 && home.Population == 40 - CivicUpgrades.CostHydrogenBomb
                  && me.GetResource(ResourceType.Uranium) == 1,
                $"with all four it is bought for {CivicUpgrades.CostHydrogenBomb} citizens and {CivicUpgrades.UraniumCostHydrogenBomb} uranium");
            me.SetResource(ResourceType.Uranium, 20);
            Check(Refused("already hold"), "a second cannot be bought while the first is unused");

            // Dropped
            var target = AddCity(game, 1, 20, 3);
            var bomber = Place(game, new Bomber(), 0, 19, 3);
            bool always = true;
            for (int i = 0; i < 300; i++)
            {
                target.Life = target.MaxLife = 250;
                always &= game.DropHydrogenBomb(bomber, target).DamageDealt == Game.HydrogenBombDamage;
            }
            Check(always && Game.HydrogenBombDamage == 100, "dropped 300 times it never misses and always does 100 damage");

            target.MaxLife = 60; target.Life = 60;
            var garrison = Place(game, new Army(), 1, 20, 3);
            var order = new AutomaticOrder(bomber, target.Position, AutomaticOrderType.BombingRun) { HydrogenBomb = true };
            me.HydrogenBombs--;   // the window takes it at take-off
            game.AddAutomaticOrder(order);
            RunOrders(game);
            Check(target.Life == 0 && garrison.Life <= 0 && !game.Players[1].Units.Contains(garrison) && bomber.Life > 0,
                "on a bombing run it levels a full-strength city and destroys the unit defending it, with no fight");
            Check(me.HydrogenBombs == 0 && CivicUpgrades.CanBuyHydrogenBomb(me, home, out _), "once it is used the upgrade can be bought again");
        }


        private static void UpkeepAndHomes()
        {
            // A world with one city each, far apart, and a helper that places a unit with a home
            (Game game, Player me, City city) World()
            {
                Game game = Plain(40, 12);
                var city = (City)AddCity(game, 0, 5, 5);
                AddCity(game, 1, 38, 10);
                return (game, game.Players[0], city);
            }
            T Homed<T>(Game game, T unit, int x, int y, Structure home) where T : Unit
            {
                Place(game, unit, 0, x, y);
                unit.HomeStructureId = home?.StructureId ?? -1;
                return unit;
            }
            void Round(Game game) { game.NextTurn(); game.NextTurn(); }

            var (start, me, city) = World();
            var a1 = Homed(start, new Army(), 4, 5, city);
            Homed(start, new Army(), 4, 6, city);
            var tank = Homed(start, new Tank(), 6, 5, city);
            Upkeep.Report report = Upkeep.Assess(me);
            Check(report.Gold == 0 && report.Oil == 0 && report.Units.All(s => s.Supported && s.Home == city),
                "a fresh start (a city, two armies and a tank) costs nothing");

            Homed(start, new Army(), 4, 4, city);
            Check(Upkeep.Assess(me).Gold == 0, "a third army is still kept by the city");
            var fourth = Homed(start, new Army(), 5, 4, city);
            report = Upkeep.Assess(me);
            Check(report.Gold == Upkeep.ArmyGold && !report.For(fourth).Supported, $"a fourth pays {Upkeep.ArmyGold} gold a turn");

            var tank2 = Homed(start, new Tank(), 6, 6, city);
            report = Upkeep.Assess(me);
            Check(report.For(tank).Supported && report.For(tank2).Gold == Upkeep.MechanizedGold && report.For(tank2).Oil == 0,
                $"a second tank pays {Upkeep.MechanizedGold} gold and no oil (a tank takes no oil to build)");

            var fighter = Homed(start, new Fighter(), 7, 5, city);
            var bomber = Homed(start, new Bomber(), 7, 6, city);
            report = Upkeep.Assess(me);
            Check(report.For(fighter).Gold == Upkeep.MechanizedGold && report.For(fighter).Oil == Upkeep.MechanizedOil,
                $"a fighter pays {Upkeep.MechanizedGold} gold and {Upkeep.MechanizedOil} oil");
            Check(report.For(bomber).Supported && !report.For(tank).Supported && Upkeep.CostOf(typeof(Bomber)) == (Upkeep.HeavyGold, Upkeep.HeavyOil),
                $"the city's one machine place goes to the dearest to keep: the bomber ({Upkeep.HeavyGold} gold, {Upkeep.HeavyOil} oil) takes it from the tank");
            Check(Upkeep.ArmyGold < Upkeep.MechanizedGold && Upkeep.MechanizedGold < Upkeep.HeavyGold && Upkeep.MechanizedOil < Upkeep.HeavyOil,
                "foot units cost least to keep, heavy machines most");
            Check(report.Used[city] == (Upkeep.CityArmySlots, Upkeep.CityMechanizedSlots), "the city reports 3 of 3 armies and 1 of 1 machines kept");

            // A base, a mine-built miner, a lost home, a siege
            var fort = start.CreateStructure(typeof(Base), new TilePosition(12, 5), 0);
            me.Structures.Add(fort);
            start.Map.GetTile(fort.Position).Structure = fort;
            var kept = Homed(start, new Army(), 11, 5, fort);
            Homed(start, new Army(), 11, 6, fort);
            var third = Homed(start, new Army(), 13, 5, fort);
            var gun = Homed(start, new Artillery(), 13, 6, fort);
            var miner = Homed(start, new Miner(), 20, 5, null);
            report = Upkeep.Assess(me);
            Check(report.Used[fort] == (2, 0) && !report.For(third).Supported && !report.For(gun).Supported,
                "a base keeps two armies and no machine");
            Check(report.For(miner).Home == null && report.For(miner).Gold == Upkeep.ArmyGold, "a miner built at a mine has no home and pays");

            // Rehoming
            var mover = Homed(start, new Army(), 11, 4, city);       // homed at the full city, standing by the base
            start.DisbandUnit(third);
            Check(start.DisbandUnit(kept) && !me.Units.Contains(kept) && !start.Map.GetTile(new TilePosition(11, 5)).Units.Contains(kept)
                  && Upkeep.Assess(me).Used[fort] == (1, 0),
                "a disbanded unit is gone from the map and its place at home is free");
            bool paysBefore = !Upkeep.Assess(me).For(mover).Supported;
            bool can = start.CanSetHome(mover, out Structure offered, out _);
            start.SetHome(mover);
            Check(paysBefore && can && offered == fort && mover.HomeStructureId == fort.StructureId && Upkeep.Assess(me).For(mover).Supported,
                "a paying unit that rehomes to a base with a free place is kept for nothing");
            Check(!start.CanSetHome(miner, out _, out string farReason) && farReason != null, "a unit away from any city or base cannot rehome there");

            fort.IsUnderFullSiege = true;
            Check(!Upkeep.Assess(me).For(mover).Supported, "a structure under full siege keeps no one");
            fort.IsUnderFullSiege = false;

            me.Structures.Remove(city); start.Players[1].Structures.Add(city); city.OwnerId = 1;
            report = Upkeep.Assess(me);
            Check(report.For(a1).Home == null && !report.For(a1).Supported && report.For(a1).Gold == Upkeep.ArmyGold,
                "units whose home is captured have no home and pay until rehomed");

            // Paying, turn by turn
            var (pay, payer, bank) = World();
            int perGold = (int)Math.Round(1 / Upkeep.ArmyGold);    // how many unsupported armies one gold a turn keeps
            for (int i = 0; i < 3; i++) Homed(pay, new Army(), 3 + i, 3, bank);
            for (int i = 0; i < perGold; i++) Homed(pay, new Army(), 3 + i, 7, bank);
            payer.Gold = 10;
            Round(pay);
            Check(payer.Gold == 10 + 3 - 1, $"{perGold} unsupported armies cost exactly 1 gold a turn (10 + 3 income - 1 = {payer.Gold})");

            var (half, halfPayer, halfBank) = World();
            for (int i = 0; i < 4; i++) Homed(half, new Army(), 3 + i, 3, halfBank);   // one unsupported
            halfPayer.Gold = 10;
            Round(half);
            int afterOne = halfPayer.Gold;
            for (int i = 1; i < perGold; i++) Round(half);
            Check(afterOne == 12 && halfPayer.Gold == 10 + 3 * perGold - 1,
                $"one costs 1 gold every {perGold} turns, taken at the start (10, +3 a turn): {afterOne} after one, {halfPayer.Gold} after {perGold}");

            // Out of gold
            var (broke, poor, town) = World();
            const int horde = 30;                                   // far more than a city's 3 gold can keep
            var tanks = Enumerable.Range(0, horde).Select(i => Homed(broke, new Tank(), 8 + i % 15, 1 + i / 15, null)).ToList();
            foreach (Tank t in tanks) t.MaxLife = t.Life = 3;
            town.ProductionQueue.Enqueue(new UnitProductionOrder(typeof(Army), "Army"));
            poor.Gold = 0;
            Round(broke);
            int affordable = (int)Math.Floor(3 / Upkeep.MechanizedGold + 1e-9), short_ = horde - affordable;
            int unpaid = tanks.Count(t => t.UnpaidGold), hurt = tanks.Count(t => t.Life == 2);
            Check(poor.InDeficit && poor.Gold == 0 && unpaid == short_ && hurt == short_,
                $"{horde} homeless tanks on 3 gold of income: {affordable} are paid, {unpaid} go unpaid and each loses 1 life ({hurt} hurt)");
            Check(town.CurrentProductionProgress == 0, "nothing is built while upkeep goes unpaid");
            int warnings = broke.ProductionMessages.Count(m => m.Contains("Upkeep cannot be paid"));
            for (int i = 0; i < 4; i++) Round(broke);
            Check(tanks.All(t => t.Life >= 1) && tanks.Count(t => t.Life == 1) == short_,
                "an unpaid unit is worn down to 1 life and no further");
            Check(warnings == 1 && broke.ProductionMessages.Count(m => m.Contains("Upkeep cannot be paid")) == 1, "the player is told once, when the deficit begins");

            poor.Gold = 200;
            Round(broke);
            Check(!poor.InDeficit && tanks.All(t => !t.IsUnpaid) && town.CurrentProductionProgress > 0
                  && broke.ProductionMessages.Any(m => m.Contains("paid again")),
                "with the bill met again nobody goes unpaid and production resumes");

            // Out of oil
            var (dry, driver, port) = World();
            var ship = Homed(dry, new Destroyer(), 20, 2, null);
            var jet = Homed(dry, new Fighter(), 21, 2, null);
            var armour = Homed(dry, new Tank(), 22, 2, null);
            jet.MaxLife = jet.Life = 2;
            driver.Gold = 200; driver.Oil = 0;
            Round(dry);
            Check(ship.UnpaidOil && ship.MovementPoints == 0, "with no oil a ship cannot move");
            Check(jet.UnpaidOil && jet.MovementPoints == jet.MaxMovementPoints && jet.Life == 1,
                "an aircraft in the air keeps its movement and is worn down instead");
            Check(!armour.IsUnpaid && armour.MovementPoints == armour.MaxMovementPoints, "a tank, which burns no oil, is unaffected");

            // The warning the turn before
            var (tight, saver, vault) = World();
            for (int i = 0; i < horde; i++) Homed(tight, new Tank(), 8 + i % 15, 1 + i / 15, null);
            saver.Gold = (int)Math.Ceiling(horde * Upkeep.MechanizedGold) - 3;
            Round(tight);     // just enough with this turn's income: paid, but next turn cannot be
            bool warned = tight.ProductionMessages.Any(m => m.Contains("will outrun"));
            Round(tight);
            Check(warned && !saver.UpkeepWarned && saver.InDeficit && tight.ProductionMessages.Count(m => m.Contains("will outrun")) == 1,
                "the turn before the stockpile runs out the player is warned, once");

            // Homes for a game saved before there were any
            var (old, veteran, capital) = World();
            var far = old.CreateStructure(typeof(Base), new TilePosition(30, 5), 0);
            veteran.Structures.Add(far);
            var nearCapital = Place(old, new Army(), 0, 6, 6);
            var nearBase = Place(old, new Army(), 0, 29, 6);
            var parked = new Tank { UnitId = old.NextUnitId(), OwnerId = 0, Position = new TilePosition(-1, -1) };
            veteran.Units.Add(parked);
            ((Base)far).MotorPool.Add(parked);
            Upkeep.AssignMissingHomes(old);
            Check(nearCapital.HomeStructureId == capital.StructureId && nearBase.HomeStructureId == far.StructureId && parked.HomeStructureId == far.StructureId,
                "a save from before homes existed gives each unit the structure it is stored in, or its nearest");
            nearBase.HomeStructureId = capital.StructureId;
            Upkeep.AssignMissingHomes(old);
            Check(nearBase.HomeStructureId == capital.StructureId, "and a game that already has homes is left alone");

            // The AI does not build what it cannot keep
            var (lean, _, _) = World();
            Player rival = lean.Players[1];
            Structure rivalCity = rival.Structures[0];
            Check(Upkeep.AiCanSustain(lean, rival, rivalCity, typeof(Army)), "an AI city with free places builds an army");
            // It keeps a share of its income back: with places full, it adds armies only while
            // upkeep leaves AiSavingShare of its 3 gold unspent
            for (int i = 0; i < Upkeep.CityArmySlots; i++) Place(lean, new Army(), 1, 20 + i, 7).HomeStructureId = rivalCity.StructureId;
            rival.Gold = 3;   // enough to build one, no war chest
            int added = 0;
            while (added < 100 && Upkeep.AiCanSustain(lean, rival, rivalCity, typeof(Army)))
            {
                Place(lean, new Army(), 1, 20 + added % 18, 8).HomeStructureId = rivalCity.StructureId;
                added++;
            }
            double spent = Upkeep.Assess(rival).Gold;
            Check(added > 0 && spent <= 3 * (1 - Upkeep.AiSavingShare) + 1e-9 && spent + Upkeep.ArmyGold > 3 * (1 - Upkeep.AiSavingShare) + 1e-9,
                $"an AI with no war chest stops adding armies when upkeep reaches {1 - Upkeep.AiSavingShare:P0} of its income ({added} extra, {spent:0.#} of 3 gold)");

            for (int i = 0; i < 60; i++) { var extra = Place(lean, new Army(), 1, 20 + i % 18, 8 + i / 18); extra.HomeStructureId = rivalCity.StructureId; }
            Place(lean, new Tank(), 1, 36, 8).HomeStructureId = rivalCity.StructureId;   // its one machine place is taken
            rival.Gold = 5;
            Check(!Upkeep.AiCanSustain(lean, rival, rivalCity, typeof(Tank)), "an AI already paying more than it earns, with no reserve, does not add a tank");
            rival.Gold = 1000;
            Check(Upkeep.AiCanSustain(lean, rival, rivalCity, typeof(Tank)), "with a long reserve it does");

            // ...and sheds what it cannot pay for
            rival.Gold = 0;
            var outpost = lean.CreateStructure(typeof(Base), new TilePosition(30, 3), 1);
            rival.Structures.Add(outpost);
            int before = rival.Units.Count;
            int gone = Upkeep.AiBalanceBooks(lean, rival);
            Upkeep.Report books = Upkeep.Assess(rival);
            Check(books.Used[outpost] == (2, 0), "an AI short of money first rehomes paying units to a base with places free");
            Check(gone > 0 && rival.Units.Count == before - gone && Upkeep.TurnsUntilShort(lean, rival) > 1,
                $"then disbands until it can pay next turn's bill ({gone} of {before} units, bill now {books.Gold:0.#} on 4 income)");
        }

        private static void AiLivesWithinItsMeans()
        {
            var settings = new GameSettings { MapType = MapType.Continents, MapSize = 50, NumberOfOpponents = 3, InitialTileSize = 16, Seed = 4711 };
            Game game = Generated(settings);
            Check(game.Players.All(p => p.Units.Count > 0 && p.Units.All(u => u.HomeStructureId == p.Structures[0].StructureId) && Upkeep.Assess(p).Gold == 0),
                "in a generated game every player's starting units are homed at their city and cost nothing");

            int deficitTurns = 0, aiTurns = 0;
            for (int round = 0; round < 60; round++)
            {
                PlayRounds(game, 1);
                foreach (Player p in game.Players.Where(p => p.IsAI && p.Structures.Count > 0))
                {
                    aiTurns++;
                    if (p.InDeficit) deficitTurns++;
                }
            }
            var standing = game.Players.Where(p => p.IsAI && p.Structures.Count > 0).ToList();
            string state = string.Join("; ", standing.Select(p => $"{p.Name}: {p.Units.Count} units, {p.Gold} gold, bill {Upkeep.Assess(p).Gold:0.#}"));
            Check(standing.Count > 0 && deficitTurns <= aiTurns / 10 && standing.All(p => !p.InDeficit),
                $"after 60 rounds the AI players still build and are not stuck in deficit ({deficitTurns} of {aiTurns} AI turns short). {state}");
            Check(standing.Any(p => p.Units.Count > 4), "and they have grown beyond their starting force");
        }


        private static void NewsNetwork()
        {
            Game World()
            {
                var game = new Game(24, 8, 3, 0, 0, 0);
                for (int x = 0; x < 24; x++)
                    for (int y = 0; y < 8; y++)
                        game.Map.GetTile(new TilePosition(x, y)).Terrain = TerrainType.Plains;
                game.Players[0].Name = "Commander";
                game.Players[1].Name = "Napoleon";
                game.Players[2].Name = "Caesar";
                return game;
            }
            var random = new Random(11);
            List<string> Read(Game game) => NewsDesk.Compose(game, 0, random);

            // A battle lost, with the winner promoted
            Game game = World();
            game.Report(new NewsEvent { Kind = NewsKind.Battle, ActorId = 1, SubjectId = 0, ActorUnit = "Army", SubjectUnit = "Tank", Promotion = "Elite" });
            List<string> news = Read(game);
            Check(news.Count == 1 && news[0].Contains("the Commander has lost a battle to Napoleon") && news[0].Contains("1 tank lost")
                  && news[0].Contains("Napoleon's army was promoted to Elite"),
                $"a lost battle makes one headline naming loser, winner, the unit lost and the promotion: \"{(news.Count > 0 ? news[0] : "")}\"");
            Check(game.News.Count == 0 && Read(game).Count == 0, "and it is read once");

            // The same from a real fight
            CombatResult fight = null;
            Battleship ship = null;
            for (int attempt = 0; attempt < 50 && (fight == null || !fight.AttackerWon); attempt++)
            {
                game = World();
                ship = Place(game, new Battleship(), 0, 3, 3);
                var prey = Place(game, new Sapper(), 1, 4, 3);
                prey.Life = 1;
                fight = game.CalculateCombat(ship, prey, ship.Position);
            }
            news = Read(game);
            Check(fight.AttackerWon && fight.News != null && news.Count == 1 && news[0].Contains("the Commander has won a battle against Napoleon")
                  && news[0].Contains("1 sapper lost"),
                $"a fight the engine resolves reports itself: \"{(news.Count > 0 ? news[0] : "")}\"");

            game = World();
            var loser = Place(game, new Sapper(), 1, 4, 3);
            loser.Life = 1;
            CombatResult broken = null;
            for (int attempt = 0; attempt < 50 && (broken == null || !broken.AttackerWon); attempt++)
            {
                loser.Life = 1;
                game.News.Clear();
                broken = game.CalculateCombat(Place(game, new Battleship(), 0, 3, 3), loser, new TilePosition(3, 3));
            }
            broken.News.Retracted = true;   // what the combat window does when the player breaks off
            Check(Read(game).Count == 0, "a fight the player broke off makes no headline");

            // Several fights between the same two are one story
            game = World();
            game.Report(new NewsEvent { Kind = NewsKind.Battle, ActorId = 1, SubjectId = 0, ActorUnit = "Tank", SubjectUnit = "Tank" });
            game.Report(new NewsEvent { Kind = NewsKind.Battle, ActorId = 1, SubjectId = 0, ActorUnit = "Tank", SubjectUnit = "Army" });
            game.Report(new NewsEvent { Kind = NewsKind.Battle, ActorId = 1, SubjectId = 0, ActorUnit = "Tank", SubjectUnit = "Tank" });
            news = Read(game);
            Check(news.Count == 1 && news[0].Contains("3 battles") && news[0].Contains("2 tanks, 1 army lost"),
                $"three defeats by the same enemy in a turn are told as one: \"{(news.Count > 0 ? news[0] : "")}\"");

            // Fog of war
            game = World();
            game.Report(new NewsEvent { Kind = NewsKind.Battle, ActorId = 1, SubjectId = 2, ActorUnit = "Tank", SubjectUnit = "Army" });
            Check(Read(game).Count == 0, "a battle between two other powers is not reported");

            // World news, found by comparing with last time
            game = World();
            var mine = AddCity(game, 0, 3, 3);
            var theirs = AddCity(game, 2, 20, 5);
            theirs.CustomName = "Rome";
            var doomed = AddCity(game, 1, 12, 2);
            doomed.CustomName = "Paris";
            game.GatherNews(0);
            Check(Read(game).Count == 0, "the first look only takes stock");

            game.Players[2].Structures.Remove(theirs); game.Players[1].Structures.Add(theirs); theirs.OwnerId = 1;
            game.GatherNews(0);
            news = Read(game);
            Check(news.Count == 1 && news[0].Contains("Rome has fallen") && news[0].Contains("Napoleon") && news[0].Contains("Caesar"),
                $"one power taking another's city is world news: \"{(news.Count > 0 ? news[0] : "")}\"");

            game.Players[1].Structures.Remove(doomed);
            game.Players[2].HasBeenEliminated = true;
            game.GatherNews(0);
            news = Read(game);
            Check(news.Count == 2 && news.Any(n => n.Contains("Paris is no more")) && news.Any(n => n.Contains("the end of Caesar")),
                "so are a city destroyed and a power eliminated: " + string.Join(" | ", news));
            game.GatherNews(0);
            Check(Read(game).Count == 0, "none of it is reported twice");

            // The human's own troubles
            mine.CustomName = "Carthage";
            mine.IsUnderFullSiege = true;
            game.Players[0].InDeficit = true;
            game.GatherNews(0);
            news = Read(game);
            Check(news.Count == 2 && news.Any(n => n.Contains("Carthage is surrounded")) && news.Any(n => n.Contains("treasury is empty")),
                "a siege of the player's city and an empty treasury are reported: " + string.Join(" | ", news));
            mine.IsUnderFullSiege = false;
            game.Players[0].InDeficit = false;
            game.GatherNews(0);
            news = Read(game);
            Check(news.Count == 2 && news.Any(n => n.Contains("siege of Carthage has been lifted")) && news.Any(n => n.Contains("paying the troops again")),
                "and so is the end of each");

            // A hydrogen bomb, through the engine
            game = World();
            AddCity(game, 0, 2, 3);
            var target = AddCity(game, 1, 20, 3);
            target.CustomName = "Paris";
            var bomber = Place(game, new Bomber(), 0, 19, 3);
            game.AddAutomaticOrder(new AutomaticOrder(bomber, target.Position, AutomaticOrderType.BombingRun) { HydrogenBomb = true });
            RunOrders(game);
            news = Read(game);
            Check(news.Any(n => n.Contains("hydrogen bomb") && n.Contains("Paris") && n.Contains("the Commander")),
                "a hydrogen bomb is a special bulletin: " + string.Join(" | ", news));

            // An aircraft out of fuel
            game = World();
            AddCity(game, 0, 2, 3);
            AddCity(game, 1, 20, 3);
            var jet = Place(game, new Fighter(), 0, 10, 3);
            jet.Fuel = 1;
            game.NextTurn(); game.NextTurn(); game.NextTurn();
            news = Read(game);
            Check(jet.Life <= 0 && news.Any(n => n.Contains("out of fuel")), "an aircraft lost to fuel is reported: " + string.Join(" | ", news));

            // Fluff: after three turns with nothing on the ticker, and not before
            game = World();
            game.TurnNumber = 20;
            game.Report(new NewsEvent { Kind = NewsKind.Battle, ActorId = 1, SubjectId = 0, ActorUnit = "Army", SubjectUnit = "Army" });
            bool real = Read(game).Count == 1 && game.LastNewsTurn == 20;
            var quiet = new List<int>();
            for (int turn = 21; turn <= 32; turn++)
            {
                game.TurnNumber = turn;
                List<string> items = Read(game);
                if (items.Count > 0) quiet.Add(turn);
                if (Read(game).Count != 0) quiet.Add(-turn);   // a second look in the same turn must find nothing
            }
            Check(NewsDesk.QuietGap == 3 && real && quiet.SequenceEqual(new[] { 23, 26, 29, 32 }),
                $"after real news on turn 20, fluff runs once three turns have passed with none, and every three after: turns {string.Join(", ", quiet)}");

            game.TurnNumber = 34;
            game.Report(new NewsEvent { Kind = NewsKind.Battle, ActorId = 1, SubjectId = 0, ActorUnit = "Army", SubjectUnit = "Army" });
            news = Read(game);
            game.TurnNumber = 35;
            bool heldOff = Read(game).Count == 0;
            game.TurnNumber = 36;
            heldOff &= Read(game).Count == 0;
            game.TurnNumber = 37;
            Check(news.Count == 1 && heldOff && Read(game).Count == 1, "real news restarts the count: no fluff beside it, nor for three turns after");

            Game fresh = World();
            var early = new List<int>();
            for (int turn = 1; turn <= 4; turn++) { fresh.TurnNumber = turn; if (Read(fresh).Count > 0) early.Add(turn); }
            Check(early.SequenceEqual(new[] { 3 }), "a new game's first three turns are quiet before the first item");

            // The pool
            int own = NewsDesk.QuietItems.Length, guests = NewsCommentators.QuietLineCount;
            Check(own >= 30 && own <= 40 && NewsDesk.QuietItems.Distinct().Count() == own && NewsDesk.QuietItems.All(i => i.StartsWith("ENN")),
                $"the network has {own} items of fluff of its own, all different, and the commentators {guests} more");
            var run = new List<string>();
            for (int i = 0; i < 400; i++) run.Add(NewsDesk.Fluff(random));
            bool spaced = true;
            for (int i = 0; i < run.Count; i++)
                for (int back = 1; back <= 20 && i - back >= 0; back++)
                    spaced &= run[i] != run[i - back];
            int seen = run.Distinct().Count();
            Check(spaced && seen >= own + guests - 2, $"an item does not come round again within twenty, and over time they all run ({seen} of {own + guests} in 400)");
        }


        private static void StartFormRemembers()
        {
            string path = Path.Combine(outputFolder, "start-choices-test.json");
            if (File.Exists(path)) File.Delete(path);

            var plain = StartChoices.Load(path);
            Check(plain.CommanderName == "Commander" && plain.MapSize == 100 && plain.Opponents == 3 && plain.StartingGold == 10,
                "with no file the form's defaults are used");

            var personalities = AIPersonality.LoadPersonalities();
            string second = personalities[1].Name, last = personalities[personalities.Count - 1].Name;
            var chosen = new StartChoices
            {
                CommanderName = "Hannibal", MapType = (int)MapType.Pangea, MapSize = 50, Opponents = 2,
                Difficulty = (int)Difficulty.Hard, Resources = (int)ResourceAbundance.Scarce,
                StartingGold = 25, StartingSteel = 4, StartingOil = 2, TileSize = 16, AnimationDelay = 300,
                Opponent = new List<string> { last, second }
            };
            Check(chosen.Save(path) && File.Exists(path), "the choices are written to their file");
            StartChoices back = StartChoices.Load(path);
            Check(back.ToJson() == chosen.ToJson() && back.CommanderName == "Hannibal" && back.Opponent.SequenceEqual(new[] { last, second }),
                "and read back the same");

            // Through the real form: shown, then read out of the controls again
            var form = new StartGameForm(back, rememberTo: null);
            StartChoices shown = form.CurrentChoices();
            form.Close();
            Check(shown.CommanderName == "Hannibal" && shown.MapType == (int)MapType.Pangea && shown.MapSize == 50 && shown.Opponents == 2
                  && shown.Difficulty == (int)Difficulty.Hard && shown.Resources == (int)ResourceAbundance.Scarce
                  && shown.StartingGold == 25 && shown.StartingSteel == 4 && shown.StartingOil == 2 && shown.TileSize == 16,
                $"the Start form opens showing them: {shown.CommanderName}, map type {shown.MapType}, size {shown.MapSize}, {shown.Opponents} opponents, gold {shown.StartingGold}");
            Check(shown.Opponent[0] == last && shown.Opponent[1] == second, $"including which opponent is in which place ({shown.Opponent[0]}, {shown.Opponent[1]})");

            // From the settings a started game carries
            var settings = new GameSettings { CommanderName = "Scipio", MapSize = 75, NumberOfOpponents = 4, Seed = 99 };
            Check(StartChoices.From(settings).CommanderName == "Scipio" && StartChoices.From(settings).MapSize == 75
                  && !StartChoices.From(settings).ToJson().Contains("99"),
                "a game's settings can be remembered, and the map seed is not among them");

            // A file that cannot be trusted
            File.WriteAllText(path, "{ this is not json");
            Check(StartChoices.Load(path).CommanderName == "Commander", "a damaged file gives the defaults and no error");
            File.WriteAllText(path, "{ \"commanderName\": \"Cato\", \"mapSize\": \"huge\", \"opponents\": 5, \"opponent\": [\"Nobody\", 7] }");
            StartChoices partial = StartChoices.Load(path);
            Check(partial.CommanderName == "Cato" && partial.MapSize == 100 && partial.Opponents == 5,
                "a file with a wrong value keeps what is good and defaults the rest");
            var odd = new StartGameForm(new StartChoices { MapSize = 12345, Opponents = 40, MapType = 99, Opponent = new List<string> { "Nobody", "Nobody" } }, rememberTo: null);
            StartChoices fallback = odd.CurrentChoices();
            odd.Close();
            Check(fallback.MapSize == 100 && fallback.Opponents >= 1 && fallback.Opponents <= 7 && fallback.MapType >= 0 && fallback.Opponent[0] != null,
                "choices the form no longer offers leave its own defaults in place");
            File.Delete(path);
        }


        private static void NewsCommentatorsSpeak()
        {
            var all = NewsCommentators.All;
            Check(all.Count == 4 && all.Select(c => c.Name).SequenceEqual(new[] { "Biff Upton", "Carly Feeble", "Albert Sagen and Mindy Curie", "Gen. George Pattoff (Ret.)" }),
                "ENN has four commentators: " + string.Join("; ", all.Select(c => $"{c.Name}, {c.Title}")));

            var topics = Enum.GetValues(typeof(NewsCommentators.Topic)).Cast<NewsCommentators.Topic>().ToList();
            var random = new Random(5);
            Check(topics.All(t => NewsCommentators.Comment(t, random) != null), "somebody has something to say on every kind of story");
            Check(all.All(c => c.Lines.Count >= 8 && c.Lines.Values.All(lines => lines.Length > 0 && lines.All(l => !string.IsNullOrWhiteSpace(l)))
                              && c.Lines.ContainsKey(NewsCommentators.Topic.HydrogenBomb) && c.Lines.ContainsKey(NewsCommentators.Topic.QuietTurn)),
                "each covers at least eight kinds of story, the hydrogen bomb and the quiet turn among them");

            // Each line is credited to the one who said it
            bool credited = true;
            foreach (var who in all)
                foreach (var pair in who.Lines)
                    foreach (string line in pair.Value)
                    {
                        string remark = null;
                        for (int tries = 0; tries < 400 && (remark == null || !remark.Contains(line)); tries++)
                            remark = NewsCommentators.Comment(pair.Key, random);
                        credited &= remark != null && remark.Contains(line) && remark.StartsWith($"ENN {who.Title} {who.Name}");
                    }
            Check(credited, "every line they have can come up, and comes up credited to its speaker by name and beat");

            string again = null;
            bool repeated = false;
            for (int i = 0; i < 40; i++)
            {
                string remark = NewsCommentators.Comment(NewsCommentators.Topic.BattleLost, random);
                repeated |= remark == again;
                again = remark;
            }
            Check(!repeated, "the same remark is not heard twice running");

            // On air
            Game World()
            {
                var game = new Game(8, 8, 2, 0, 0, 0);
                game.Players[0].Name = "Commander";
                game.Players[1].Name = "Napoleon";
                return game;
            }
            bool Spoke(string headline) => all.Any(c => headline.Contains($"ENN {c.Title} {c.Name}"));
            int Voices(string headline) => all.Count(c => headline.Contains($"ENN {c.Title} {c.Name}"));

            var heard = new HashSet<string>();
            int withComment = 0, most = 0, bombs = 0, bombsCommented = 0;
            bool factsKept = true, oneEach = true;
            for (int turn = 0; turn < 400; turn++)
            {
                Game game = World();
                game.Report(new NewsEvent { Kind = NewsKind.Battle, ActorId = 1, SubjectId = 0, ActorUnit = "Army", SubjectUnit = "Tank" });
                game.Report(new NewsEvent { Kind = NewsKind.Battle, ActorId = 0, SubjectId = 1, ActorUnit = "Tank", SubjectUnit = "Army" });
                game.Report(new NewsEvent { Kind = NewsKind.SiegeDeclared, SubjectId = 0, Place = "Carthage" });
                game.Report(new NewsEvent { Kind = NewsKind.Deficit, SubjectId = 0 });
                game.Report(new NewsEvent { Kind = NewsKind.AircraftLost, SubjectId = 0, SubjectUnit = "Fighter" });
                List<string> news = NewsDesk.Compose(game, 0, random);
                int spoken = news.Count(Spoke);
                most = Math.Max(most, spoken);
                withComment += spoken;
                oneEach &= news.All(n => Voices(n) <= 1);
                factsKept &= news.Count == 5 && news[0].Contains("the Commander has lost a battle to Napoleon") && news[0].Contains("1 tank lost")
                             && news.Any(n => n.Contains("Carthage is surrounded"));
                foreach (string n in news)
                    foreach (var c in all)
                        if (n.Contains($"ENN {c.Title} {c.Name}")) heard.Add(c.Name);

                Game blast = World();
                blast.Report(new NewsEvent { Kind = NewsKind.HydrogenBomb, ActorId = 0, SubjectId = 1, Place = "Paris" });
                foreach (string n in NewsDesk.Compose(blast, 0, random)) { bombs++; if (Spoke(n)) bombsCommented++; }
            }
            Check(factsKept, "a comment is added after the headline, which still says what happened");
            Check(most == NewsDesk.MostComments && oneEach, $"no more than {NewsDesk.MostComments} commentators are heard in one turn's news, and one to a headline");
            Check(withComment > 300 && withComment < 800, $"they are heard often but not always ({withComment} comments on 2000 headlines over 400 turns)");
            Check(heard.Count == 4, "over time all four are heard: " + string.Join(", ", heard.OrderBy(n => n)));
            Check(bombs == 400 && bombsCommented == 400, "a hydrogen bomb always brings one of them on");

            // Quiet turns
            int quietVoices = 0, quietFiller = 0;
            for (int i = 0; i < 400; i++)
            {
                Game game = World();
                game.TurnNumber = 30;
                List<string> news = NewsDesk.Compose(game, 0, random);
                if (news.Count == 1 && Spoke(news[0])) quietVoices++; else if (news.Count == 1) quietFiller++;
            }
            Check(quietVoices > 50 && quietFiller > 200 && quietVoices + quietFiller == 400,
                $"a quiet stretch's item is sometimes a commentator's ({quietVoices}) and more often the network's own ({quietFiller})");
        }


        private static void CivicUpgradesSayWhatTheyDo()
        {
            Game game = Plain(20, 8);
            Player me = game.Players[0];
            var city = (City)AddCity(game, 0, 5, 4);
            AddCity(game, 1, 18, 6);
            city.Population = 400;
            var army = Place(game, new Army(), 0, 4, 4);
            var tank = Place(game, new Tank(), 0, 6, 4);

            double production = city.ProductionBonus, growth = city.GrowthBonus;
            int life = city.MaxLife, vision = city.VisionRange, gold = city.GoldBonus, armyLife = army.MaxLife, tankLife = tank.MaxLife;
            me.AddResource(ResourceType.Steel, 50);

            bool bought = CivicUpgrades.BuyIndustry(city) && CivicUpgrades.BuyFortify(me, city) && CivicUpgrades.BuyWatchtower(me, city)
                          && CivicUpgrades.BuyHousing(city) && CivicUpgrades.BuyTreasury(city)
                          && CivicUpgrades.BuyMilitary1(me, city) && CivicUpgrades.BuyMilitary2(me, city);
            Check(bought, "(set-up) every one-time upgrade can be bought by a rich city");

            Check(CivicUpgrades.EffectIndustry.Contains("12.5%") && Math.Abs(city.ProductionBonus - production - 0.125) < 1e-9,
                $"Industry says \"{CivicUpgrades.EffectIndustry}\" and adds exactly that");
            Check(CivicUpgrades.EffectFortify.Contains("+5") && city.MaxLife == life + 5, $"Fortify says \"{CivicUpgrades.EffectFortify}\" and does");
            Check(CivicUpgrades.EffectWatchtower.Contains("1 tile") && city.VisionRange == vision + 1, $"Watchtower says \"{CivicUpgrades.EffectWatchtower}\" and does");
            Check(CivicUpgrades.EffectHousing.Contains("+0.5") && Math.Abs(city.GrowthBonus - growth - 0.5) < 1e-9, $"Housing says \"{CivicUpgrades.EffectHousing}\" and does");
            Check(CivicUpgrades.EffectTreasury.Contains("+1 gold") && city.GoldBonus == gold + 1, $"Treasury says \"{CivicUpgrades.EffectTreasury}\" and does");
            Check(CivicUpgrades.EffectMilitary1.Contains("+1 life") && CivicUpgrades.EffectMilitary1.Contains("Army") && army.MaxLife == armyLife + 1,
                $"Military I says \"{CivicUpgrades.EffectMilitary1}\" and does");
            Check(CivicUpgrades.EffectMilitary2.Contains("+1 life") && CivicUpgrades.EffectMilitary2.Contains("Tank") && tank.MaxLife == tankLife + 1,
                $"Military II says \"{CivicUpgrades.EffectMilitary2}\" and does");
            Check(CivicUpgrades.EffectRepair.Contains(CivicUpgrades.RepairAmount.ToString()) && CivicUpgrades.EffectHydrogenBomb.Contains(Game.HydrogenBombDamage.ToString()),
                $"Repair and the hydrogen bomb quote the engine's own figures: \"{CivicUpgrades.EffectRepair}\"; \"{CivicUpgrades.EffectHydrogenBomb}\"");

            var every = new[]
            {
                CivicUpgrades.EffectIndustry, CivicUpgrades.EffectFortify, CivicUpgrades.EffectWatchtower, CivicUpgrades.EffectHousing,
                CivicUpgrades.EffectTreasury, CivicUpgrades.EffectMilitary1, CivicUpgrades.EffectMilitary2, CivicUpgrades.EffectHighTechnology,
                CivicUpgrades.EffectHydrogenBomb, CivicUpgrades.EffectConscript, CivicUpgrades.EffectRepair
            };
            Check(every.All(e => !string.IsNullOrWhiteSpace(e)) && every.Distinct().Count() == 11 && every.All(e => e.Length <= 60),
                "all eleven upgrades have a description, each different and short enough for its button");

            Check(NewsDesk.Welcome("Hannibal") == "Welcome Emperor Hannibal, your future is in your hands. This is ENN."
                  && NewsDesk.Welcome("  ").Contains("Emperor Commander"),
                "ENN's first words in a new game: \"" + NewsDesk.Welcome("Hannibal") + "\"");
        }


        private static void VehiclesKeepOffMountains()
        {
            // A ridge of mountains from top to bottom with one pass through it
            Game Ridge(out TilePosition pass)
            {
                Game game = Plain(21, 9);
                for (int y = 0; y < 9; y++)
                    if (y != 7) game.Map.GetTile(new TilePosition(10, y)).Terrain = TerrainType.Mountain;
                pass = new TilePosition(10, 7);
                return game;
            }
            bool Mountain(Game game, TilePosition at) => game.Map.GetTile(at).Terrain == TerrainType.Mountain;

            Game game = Ridge(out TilePosition gap);
            var peak = new TilePosition(10, 2);
            foreach (Unit vehicle in new Unit[] { new Tank(), new Artillery(), new AntiAircraft() })
            {
                Tile mountain = game.Map.GetTile(peak);
                Check(!mountain.CanUnitEnter(vehicle) && mountain.GetMovementCost(vehicle) == double.MaxValue,
                    $"a {vehicle.GetName()} cannot enter a mountain tile, whatever movement it has");
            }
            foreach (Unit walker in new Unit[] { new Army(), new Spy(), new Sapper(), new Miner() })
                Check(game.Map.GetTile(peak).CanUnitEnter(walker) && game.Map.GetTile(peak).GetMovementCost(walker) == 3,
                    $"a {walker.GetName()} still can, for 3 movement");

            Check(game.Map.GetTile(peak).GetAttackCost(new Tank()) == 3 && game.Map.GetTile(peak).GetAttackCost(new Army()) == 3
                  && game.Map.GetTile(new TilePosition(3, 3)).GetAttackCost(new Tank()) == 1,
                "a tank can still attack an enemy on a mountain, for the 3 movement the ground costs");
            game.Map.GetTile(new TilePosition(0, 0)).Terrain = TerrainType.Ocean;
            Check(game.Map.GetTile(new TilePosition(0, 0)).GetAttackCost(new Tank()) == double.MaxValue, "attacking out onto water is no easier than it was");
            game.Map.GetTile(new TilePosition(0, 0)).Terrain = TerrainType.Plains;

            // Routes go round
            var tank = Place(game, new Tank(), 0, 8, 2);
            List<TilePosition> route = game.Map.FindPath(tank.Position, new TilePosition(12, 2), tank);
            Check(route.Count > 0 && !route.Any(p => Mountain(game, p)) && route.Contains(gap),
                $"a tank's route across the ridge goes through the pass, {route.Count - 1} tiles, and touches no mountain");
            var army = Place(game, new Army(), 0, 8, 3);
            List<TilePosition> over = game.Map.FindPath(army.Position, new TilePosition(12, 3), army);
            Check(over.Count - 1 < route.Count - 1 && over.Any(p => Mountain(game, p)), $"an army's goes straight over it, {over.Count - 1} tiles");
            Check(game.Map.FindPath(tank.Position, peak, tank).Count == 0, "a tank has no route onto a mountain at all");

            game.AddAutomaticOrder(tank, new TilePosition(12, 2), AutomaticOrderType.MoveTo);
            bool onMountain = false;
            for (int round = 0; round < 12 && !tank.Position.Equals(new TilePosition(12, 2)); round++)
            {
                RunOrders(game);
                onMountain |= Mountain(game, tank.Position);
                game.NextTurn(); game.NextTurn();
            }
            Check(tank.Position.Equals(new TilePosition(12, 2)) && !onMountain, "sent across, it arrives without ever standing on one");

            // A route planned before the rule, straight over the top
            Game old = Ridge(out _);
            var stale = Place(old, new Tank(), 0, 9, 2);
            var order = new AutomaticOrder(stale, new TilePosition(11, 2), AutomaticOrderType.MoveTo) { PathIndex = 1 };
            order.CurrentPath.AddRange(new[] { new TilePosition(9, 2), new TilePosition(10, 2), new TilePosition(11, 2) });
            old.AddAutomaticOrder(order);
            bool climbed = false;
            for (int round = 0; round < 12 && !stale.Position.Equals(new TilePosition(11, 2)); round++)
            {
                RunOrders(old);
                climbed |= Mountain(old, stale.Position);
                old.NextTurn(); old.NextTurn();
            }
            Check(stale.Position.Equals(new TilePosition(11, 2)) && !climbed,
                "a tank holding an old route over a mountain plans another and still gets there");

            // Placed beside a structure
            Game walled = Plain(9, 9);
            var city = AddCity(walled, 0, 4, 4);
            for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++)
                    if ((dx != 0 || dy != 0) && !(dx == 1 && dy == 1))
                        walled.Map.GetTile(new TilePosition(4 + dx, 4 + dy)).Terrain = TerrainType.Mountain;
            Check(walled.FindAdjacentEmptyTile(city.Position, new Tank()).Equals(new TilePosition(5, 5)),
                "a tank leaving a city ringed by mountains is put on the one open tile beside it");
            walled.Map.GetTile(new TilePosition(5, 5)).Terrain = TerrainType.Mountain;
            Check(walled.FindAdjacentEmptyTile(city.Position, new Tank()).X == -1 && walled.FindAdjacentEmptyTile(city.Position, new Army()).X != -1,
                "with no open tile it is not put out at all, though an army is");

            // A structure on a mountain has a road in
            Game high = Plain(9, 9);
            high.Map.GetTile(new TilePosition(4, 4)).Terrain = TerrainType.Mountain;
            AddCity(high, 0, 4, 4);
            Check(high.Map.GetTile(new TilePosition(4, 4)).CanUnitEnter(new Tank()), "a city standing on a mountain can still be entered by a tank");
        }


        private static void DestroyedMineIsGoneAtOnce()
        {
            // A bomber beside an enemy mine with 1 life left. The bombs land 70% of the time,
            // so try until they do.
            bool hit = false, cleared = false, unlisted = false;
            for (int attempt = 0; attempt < 60 && !hit; attempt++)
            {
                Game game = Plain(12, 6);
                AddCity(game, 0, 1, 2);
                AddCity(game, 1, 10, 4);
                var site = new TilePosition(6, 2);
                var mine = new Mine(ResourceType.Steel) { StructureId = 900 + attempt, OwnerId = 1, Position = site, Life = 1 };
                game.Players[1].Structures.Add(mine);
                game.Map.GetTile(site).Structure = mine;

                var bomber = Place(game, new Bomber(), 0, 5, 2);
                game.AddAutomaticOrder(new AutomaticOrder(bomber, site, AutomaticOrderType.BombingRun));
                RunOrders(game);
                if (mine.Life > 0) continue;

                hit = true;
                cleared = game.Map.GetTile(site).Structure == null;
                unlisted = !game.Players[1].Structures.Contains(mine);
            }
            Check(hit && cleared && unlisted, "a mine bombed to nothing is off the map and out of its owner's list straight away");

            // The same through a computer player's own turn: whatever it destroys is gone by the end of it
            Game war = Plain(12, 6);
            AddCity(war, 0, 1, 2);
            AddCity(war, 1, 10, 4);
            var dead = new Mine(ResourceType.Oil) { StructureId = 990, OwnerId = 0, Position = new TilePosition(4, 4), Life = 0 };
            war.Players[0].Structures.Add(dead);
            war.Map.GetTile(dead.Position).Structure = dead;
            foreach (Player p in war.Players) p.UpdateVision(war.Map);
            war.CurrentPlayerIndex = 1;
            new AIController(war).ExecuteAITurn(war.Players[1]);
            Check(!war.Players[0].Structures.Contains(dead) && war.Map.GetTile(dead.Position).Structure == null,
                "a mine at 0 life does not outlast a computer player's turn");
        }


        private static void SteelOilAndTheMarket()
        {
            // ── what things cost ──
            var foot = new[] { typeof(Army), typeof(Miner), typeof(Spy) };
            var machines = UnitProductionOrder.Costs.Keys.Where(t => !foot.Contains(t) && t != typeof(Sapper)).ToList();
            int Cost(Type t, ResourceType r) => UnitProductionOrder.GetCost(t).TryGetValue(r, out int v) ? v : 0;
            Check(foot.All(t => Cost(t, ResourceType.Steel) == 0 && Cost(t, ResourceType.Oil) == 0 && Cost(t, ResourceType.Gold) >= 2),
                "Army, Miner and Spy are paid for in gold alone");
            Check(machines.Count == 15 && machines.All(t => Cost(t, ResourceType.Gold) <= 3 && Cost(t, ResourceType.Steel) >= 3 && Cost(t, ResourceType.Steel) > Cost(t, ResourceType.Gold)),
                "every machine costs more steel than gold, and at most 3 gold: " +
                string.Join(", ", new[] { typeof(Tank), typeof(Bomber), typeof(Battleship) }.Select(t => $"{t.Name} {Cost(t, ResourceType.Gold)}g {Cost(t, ResourceType.Steel)}s {Cost(t, ResourceType.Oil)}o")));
            Check(UnitProductionOrder.PointsToBuild(typeof(Army)) == 20 && UnitProductionOrder.PointsToBuild(typeof(Tank)) == 30
                  && UnitProductionOrder.PointsToBuild(typeof(Battleship)) == 90 && new UnitProductionOrder(typeof(Battleship), "Battleship").TotalCost == 90
                  && UnitProductionOrder.Effort.Count == UnitProductionOrder.Costs.Count,
                "build times are what they were (an army 20 points, a tank 30, a battleship 90), not read off the new gold prices");
            Check(!Upkeep.BurnsOil(typeof(Tank)) && !Upkeep.BurnsOil(typeof(Artillery)) && !Upkeep.BurnsOil(typeof(PatrolBoat))
                  && Upkeep.BurnsOil(typeof(Fighter)) && Upkeep.BurnsOil(typeof(Destroyer)) && Upkeep.BurnsOil(typeof(Battleship)),
                "tanks, guns and patrol boats still take no oil to build or to keep; aircraft and warships do");

            // ── steel for walls, towers and repairs ──
            (Game game, Player me, City city) World()
            {
                Game game = Plain(30, 10);
                var city = (City)AddCity(game, 0, 4, 4);
                AddCity(game, 1, 26, 6);
                city.Population = 200;
                return (game, game.Players[0], city);
            }
            var (g, me, home) = World();
            Check(!CivicUpgrades.BuyFortify(me, home) && !CivicUpgrades.BuyWatchtower(me, home) && home.Population == 200,
                "Fortify and Watchtower are refused without steel, and take no populace when they are");
            me.Steel = 20;
            home.Life = 10;
            bool built = CivicUpgrades.BuyFortify(me, home) && CivicUpgrades.BuyWatchtower(me, home) && CivicUpgrades.Repair(me, home, g.TurnNumber + 5);
            Check(built && me.Steel == 20 - CivicUpgrades.SteelCostFortify - CivicUpgrades.SteelCostWatchtower - CivicUpgrades.SteelCostRepair,
                $"with it they cost {CivicUpgrades.SteelCostFortify} and {CivicUpgrades.SteelCostWatchtower} steel, and a repair {CivicUpgrades.SteelCostRepair}");
            me.Steel = 0;
            home.Life = 10;
            Check(!CivicUpgrades.Repair(me, home, g.TurnNumber + 5) && home.Life == 10, "a repair is refused without steel");

            // ── the market ──
            (g, me, home) = World();
            Player rival = g.Players[1];
            me.Steel = 200;
            Check(!Market.CanSell(g, me, ResourceType.Steel, 10, out string why) && why.Contains("no Market") && Market.Sell(g, me, ResourceType.Steel, 10) == 0 && me.Steel == 200,
                "nothing can be sold without the Market upgrade");
            Check(CivicUpgrades.BuyMarket(me, home) && me.HasMarket && home.Population == 200 - CivicUpgrades.CostMarket && !CivicUpgrades.BuyMarket(me, home),
                $"the Market is bought once, for {CivicUpgrades.CostMarket} populace");

            // Scarcity. Two players; the market opens with 20 steel.
            double Supply() => Market.Supply(g, ResourceType.Steel);
            double plenty = Market.SellPrice(g, ResourceType.Steel);
            Check(Supply() == (200 + Market.OpeningStock) / 2.0 && Math.Abs(plenty - 0.5 * 80 / (40 + 110)) < 1e-9,
                $"a price follows what the world holds per player: 110 steel each makes it {plenty:0.000} gold");
            me.Steel = 20;
            double normal = Market.SellPrice(g, ResourceType.Steel);
            me.Steel = 0; g.MarketPool[ResourceType.Steel] = 0;
            double none = Market.SellPrice(g, ResourceType.Steel);
            me.Steel = 1000000;
            double glut = Market.SellPrice(g, ResourceType.Steel);
            Check(none > normal && normal > plenty && plenty > glut && none == 0.5 * Market.MostScarce && Math.Abs(glut - 0.5 * Market.LeastScarce) < 1e-9,
                $"scarcer is dearer: {none:0.00} with none in the world, {normal:0.00} with a little, {plenty:0.00} with plenty, never under {glut:0.00}");
            Check(Market.SellPrice(g, ResourceType.Uranium) > Market.SellPrice(g, ResourceType.Oil) && Market.SellPrice(g, ResourceType.Gold) == 0,
                "uranium is worth far more than oil, and gold is not traded");

            // Selling
            me.Steel = 200; g.MarketPool[ResourceType.Steel] = Market.OpeningStock; me.Gold = 0;
            double before = Market.SellPrice(g, ResourceType.Steel);
            double value = Market.Sell(g, me, ResourceType.Steel, 100);
            Check(me.Steel == 100 && g.MarketStock(ResourceType.Steel) == Market.OpeningStock + 100 && Math.Abs(value - before * 100) < 1e-9
                  && me.Gold == (int)Math.Floor(value) && Market.SellPrice(g, ResourceType.Steel) == before,
                $"selling 100 steel moves it to the market for {value:0.##} gold; the price does not move, since nothing left the world");
            double carried = value - Math.Floor(value);
            Market.Sell(g, me, ResourceType.Steel, 4);
            Check(me.Gold == (int)Math.Floor(value + before * 4 + 1e-9) && carried > 0, "fractions of a gold from small sales add up and are not lost");
            Check(!Market.CanSell(g, me, ResourceType.Steel, 5000, out _), "you cannot sell what you have not got");

            // Buying
            me.Gold = 50; me.Oil = 0;
            int price = Market.CostToBuy(g, ResourceType.Oil, 10);
            Check(price == (int)Math.Ceiling(Market.BuyPrice(g, ResourceType.Oil) * 10 - 1e-9) && Market.BuyPrice(g, ResourceType.Oil) == Market.SellPrice(g, ResourceType.Oil) * Market.BuySpread,
                $"buying costs {Market.BuySpread:0.#} times the selling price, in whole gold: 10 oil for {price}");
            Check(Market.Buy(g, me, ResourceType.Oil, 10) && me.Oil == 10 && me.Gold == 50 - price && g.MarketStock(ResourceType.Oil) == Market.OpeningStock - 10,
                "bought oil comes out of the market's stock");
            Check(!Market.CanBuy(g, me, ResourceType.Oil, 11, out string noStock) && noStock.Contains("holds only"), "the market cannot sell more than it holds");
            me.Gold = 0;
            Check(!Market.CanBuy(g, me, ResourceType.Oil, 1, out string noGold) && noGold.Contains("gold"), "nor to a player without the gold");

            double held = Market.SellPrice(g, ResourceType.Steel);
            me.Steel -= 80;   // built into tanks
            Check(Market.SellPrice(g, ResourceType.Steel) > held, "using a resource up is what makes it scarcer and dearer");

            // The market sells on
            (g, me, home) = World();
            g.MarketPool[ResourceType.Steel] = 1020;
            g.MarketPool[ResourceType.Oil] = Market.OpeningStock;
            Market.Settle(g);
            Check(g.MarketStock(ResourceType.Steel) == 1020 - 100 && g.MarketStock(ResourceType.Oil) == Market.OpeningStock,
                $"each round the market sells on {Market.SoldOnEachRound:P0} of what it holds above its opening stock, so a glut does not last for ever");
            for (int i = 0; i < 200; i++) Market.Settle(g);
            Check(g.MarketStock(ResourceType.Steel) == Market.OpeningStock, "and it never runs itself below what it opened with");

            // ── the automatic rule ──
            (g, me, home) = World();
            me.HasMarket = true;
            me.Steel = 100; me.Oil = 100; me.Gold = 0;
            me.MarketCeiling[ResourceType.Steel] = 40;
            double expected = Market.SellPrice(g, ResourceType.Steel) * 60;
            g.NextTurn(); g.NextTurn();
            Check(me.Steel == 40 && me.Oil == 100 && me.Gold == 3 + (int)Math.Floor(expected + 1e-9),
                $"with a ceiling of 40, the 60 steel over it is sold at the start of the turn (for {expected:0.#} gold); oil, with no ceiling, is left alone");
            Check(g.ProductionMessages.Any(m => m.Contains("Market: sold 60 steel for")), "and the player is told what was sold");
            g.NextTurn(); g.NextTurn();
            Check(me.Steel == 40 && g.ProductionMessages.Count(m => m.Contains("Market: sold")) == 1, "with nothing over the ceiling nothing is sold and nothing is said");

            var (h, broke, _) = World();
            broke.HasMarket = true;
            for (int i = 0; i < 30; i++) Place(h, new Tank(), 0, 6 + i % 15, 1 + i / 15);   // homeless: far more upkeep than a city's gold
            broke.Gold = 0; broke.Steel = 600;
            broke.MarketCeiling[ResourceType.Steel] = 0;
            h.NextTurn(); h.NextTurn();
            Check(!broke.InDeficit && broke.Steel == 0, "the surplus is sold before the troops are paid, so it can meet the bill");

            // ── the computer players ──
            (g, me, home) = World();
            rival = g.Players[1];
            rival.HasMarket = true;
            Market.AiSetCeilings(rival);
            Check(rival.MarketCeiling[ResourceType.Steel] == Market.AiCeiling(ResourceType.Steel) && rival.MarketCeiling.Count == Market.Traded.Length,
                "a computer player with a market sets a ceiling for each resource");
            rival.Gold = 100; rival.Steel = 0; rival.Oil = 50;
            Market.AiBuyShortfalls(g, rival);
            Check(rival.Steel > 0 && rival.Oil == 50 && rival.Gold < 100, $"short of steel with gold to spare, it buys some ({rival.Steel}) and leaves the oil it has enough of");
            rival.Gold = 20; rival.Steel = 0;
            Market.AiBuyShortfalls(g, rival);
            Check(rival.Steel == 0 && rival.Gold == 20, "it does not spend its last gold on it");

            // ── Market Watch ──
            (g, me, home) = World();
            g.TurnNumber = 10;
            g.GatherNews(0);
            List<string> news = NewsDesk.Compose(g, 0, new Random(2));
            bool quietAtFirst = !news.Any(n => n.Contains("Market Watch"));
            g.Players[1].Steel = 600;                    // a glut
            g.TurnNumber = 12;
            g.GatherNews(0);
            bool tooSoon = !NewsDesk.Compose(g, 0, new Random(2)).Any(n => n.Contains("Market Watch"));
            g.TurnNumber = 10 + Game.MarketWatchGap;
            g.GatherNews(0);
            news = NewsDesk.Compose(g, 0, new Random(2));
            string watch = news.FirstOrDefault(n => n.Contains("Market Watch")) ?? "";
            Check(quietAtFirst && tooSoon && watch.StartsWith("ENN Market Watch: steel ") && watch.Contains("down") && watch.Contains("Oil") && watch.Contains("steady") && watch.Contains("Uranium"),
                $"ENN reports when a price has moved, and no sooner than {Game.MarketWatchGap} turns after the last: \"{watch}\"");
            g.TurnNumber += Game.MarketWatchGap;
            g.GatherNews(0);
            Check(!NewsDesk.Compose(g, 0, new Random(2)).Any(n => n.Contains("Market Watch")), "with prices unmoved since, it says nothing more");
        }


        private static void GunsAgainstWalls()
        {
            Game game = Plain(30, 8);
            var city = AddCity(game, 0, 15, 4);
            AddCity(game, 1, 28, 6);
            var fort = game.CreateStructure(typeof(Base), new TilePosition(20, 4), 0);
            game.Players[0].Structures.Add(fort);

            double tankOnCity = Game.StructureHitChance(new Tank(), city), gunOnCity = Game.StructureHitChance(new Artillery(), city);
            double shipOnCity = Game.StructureHitChance(new Battleship(), city), armyOnCity = Game.StructureHitChance(new Army(), city);
            Check(armyOnCity < tankOnCity && tankOnCity < gunOnCity && gunOnCity < shipOnCity && tankOnCity > 0.4 && tankOnCity < 0.5 && armyOnCity < 0.2,
                $"more Power lands more often on a full-strength city: Army {armyOnCity:P0}, Tank {tankOnCity:P0}, Artillery {gunOnCity:P0}, Battleship {shipOnCity:P0}");
            Check(Game.StructureHitChance(new Tank(), fort) > tankOnCity, "a base's lower walls are easier to hit than a city's");
            city.Life = city.MaxLife / 4;
            Check(Game.StructureHitChance(new Tank(), city) > tankOnCity, "and a battered city easier than a whole one");
            city.Life = city.MaxLife;
            Check(Game.StructureHitChance(new Sapper(), city) == 0 && Game.StructureHitChance(new Transport(), city) == 0, "an unarmed unit cannot hit at all");

            Check(Game.StructureDamage(1, new Tank()) == 3 && Game.StructureDamage(100, new Tank()) == 7
                  && Game.StructureDamage(1, new Artillery()) == 5 && Game.StructureDamage(100, new Artillery()) == 11
                  && Game.StructureDamage(100, new Battleship()) == 14 && Game.StructureDamage(1, new Army()) == 1 && Game.StructureDamage(100, new Army()) == 1,
                "a hit does 0.6 to 1.4 times the attacker's Power: a Tank 3 to 7, Artillery 5 to 11, a Battleship up to 14, an Army 1");

            // Fought for real
            const int attacks = 6000;
            var enemyTank = Place(game, new Tank(), 1, 14, 4);
            int hits = 0, least = int.MaxValue, most = 0;
            long total = 0;
            for (int i = 0; i < attacks; i++)
            {
                city.Life = city.MaxLife;
                int dealt = city.MaxLife - (game.AttackStructure(enemyTank, city).DamageDealt > 0 ? city.Life : city.MaxLife);
                if (dealt > 0) { hits++; total += dealt; least = Math.Min(least, dealt); most = Math.Max(most, dealt); }
            }
            double rate = hits / (double)attacks, each = total / (double)Math.Max(1, hits);
            city.Life = city.MaxLife;   // the last attack may have landed; the odds wanted are for a whole city
            var (predicted, average, top) = game.EstimateStructureAttack(enemyTank, city);
            // 6000 trials at 45% vary by about 0.6 of a point (one standard deviation); 0.035 is over five of those
            Check(Math.Abs(rate - tankOnCity) < 0.035 && least == 3 && most == 7 && Math.Abs(each - average) < 0.15 && predicted == tankOnCity && top == 7,
                $"{attacks} tank attacks on a full city: {rate:P1} landed (rule {tankOnCity:P0}), for {least} to {most}, {each:0.0} on average; the odds shown before an attack say the same");
            Check(rate * each > 1.8, $"which is {rate * each:0.0} life an attack on average (it was about 0.2), enough to bring a city of {city.MaxLife} down");

            // The player is told as it goes
            game.ProductionMessages.Clear();
            city.Life = city.MaxLife;
            int rounds = 0;
            while (city.Life > 0 && rounds < 400) { game.AttackStructure(enemyTank, city); rounds++; }
            var said = game.ProductionMessages.ToList();
            Check(said.Count(m => m.Contains("has lost half its defences")) == 1 && said.Count(m => m.Contains("is close to falling")) <= 1
                  && said.Count(m => m.Contains("has no defences left")) == 1,
                $"worn down to nothing in {rounds} attacks, the owner is warned at half, at a quarter and at none, once each");
            int order = said.FindIndex(m => m.Contains("half its defences")), last = said.FindIndex(m => m.Contains("no defences left"));
            Check(order >= 0 && last > order, "in that order");

            game.ProductionMessages.Clear();
            Structure theirs = game.Players[1].Structures[0];
            var myTank = Place(game, new Tank(), 0, 27, 6);
            while (theirs.Life > 0) game.AttackStructure(myTank, theirs);
            Check(game.ProductionMessages.Count == 0, "a computer player's city falling says nothing to the human by this route");
        }


        private static void TitleBoardLooksLikeTheGame()
        {
            string Terrain(Game g) => string.Join("", Enumerable.Range(0, g.Map.Width * g.Map.Height)
                .Select(i => (int)g.Map.GetTile(new TilePosition(i % g.Map.Width, i / g.Map.Width)).Terrain));
            for (int seed = 1; seed <= 6; seed++)
            {
                Game board = TitleBoard.Build(seed);
                var tiles = Enumerable.Range(0, board.Map.Width * board.Map.Height)
                    .Select(i => board.Map.GetTile(new TilePosition(i % board.Map.Width, i / board.Map.Width))).ToList();
                double water = tiles.Count(t => t.Terrain == TerrainType.Ocean || t.Terrain == TerrainType.CoastalWater) / (double)tiles.Count;
                int kinds = tiles.Select(t => t.Terrain).Distinct().Count();
                int cities = board.Players.Sum(p => p.Structures.Count(s => s is City));
                int units = board.Players.Sum(p => p.Units.Count);
                bool allInView = tiles.All(t => board.Players[0].FogOfWar.TryGetValue(t.Position, out VisibilityLevel v) && v == VisibilityLevel.Visible);
                bool unitsWhereTheyMay = board.Players.SelectMany(p => p.Units).All(u => board.Map.GetTile(u.Position).CanUnitEnter(u) && board.Map.GetTile(u.Position).Units.Contains(u));
                Check(water > 0.1 && water < 0.75 && kinds >= 5 && cities >= 3 && units >= 8 && allInView && unitsWhereTheyMay,
                    $"title board {seed}: {water:P0} water, {kinds} kinds of ground, {cities} cities, {units} units, all in view and on ground they may stand on");
            }
            Check(Terrain(TitleBoard.Build(42)) == Terrain(TitleBoard.Build(42)) && Terrain(TitleBoard.Build(42)) != Terrain(TitleBoard.Build(43)),
                "the same seed gives the same board, another seed another");

            var picture = TitleBoard.Draw(7);
            Check(picture.PixelWidth == TitleBoard.Width * TitleBoard.TileSize && picture.PixelHeight == TitleBoard.Height * TitleBoard.TileSize && picture.IsFrozen,
                $"drawn by the game's renderer to {picture.PixelWidth}x{picture.PixelHeight}, and frozen so the splash and the form can share it");
            Check(TitleBoard.Picture != null && ReferenceEquals(TitleBoard.Picture, TitleBoard.Picture), "it is drawn once a run and kept");
        }

        private static void BuildingSapperStandsSentry()
        {
            Game game = TwoIslands();
            Player me = game.Players[0];
            var sapper = Place(game, new Sapper(), 0, 1, 1);
            var free = Place(game, new Army(), 0, 2, 2);

            Check(!sapper.IsOnSentry && game.UnitsToVisit(me).Contains(sapper), "an idle sapper is awake and offered by Next Unit");

            sapper.StartBuildingBase(sapper.Position);
            List<Unit> visit = game.UnitsToVisit(me);
            Check(sapper.IsOnSentry, "a sapper that starts building a base goes on sentry");
            Check(visit.Count == 1 && visit[0] == free, "Next Unit passes the building sapper by");

            sapper.WakeUp();
            Check(sapper.IsBuildingBase, "waking it (an enemy in view, or the Wake button) does not stop the build");

            sapper.ResetBuild();
            Check(!sapper.IsBuildingBase && !sapper.IsAsleep && game.UnitsToVisit(me).Contains(sapper),
                "cancelling the build wakes it and puts it back in the cycle");

            sapper.StartBuildingBridge(new TilePosition(1, 2));
            Check(sapper.IsOnSentry, "building a bridge puts it on sentry too");
            sapper.ResetBuild();

            sapper.StartBuildingBase(sapper.Position);
            TilePosition site = sapper.Position;
            game.ProcessSapperBuilding(me);
            Check(sapper.IsOnSentry && game.Map.GetTile(site).Structure == null, "it stays on sentry while the base is unfinished");
            game.ProcessSapperBuilding(me);
            Check(game.Map.GetTile(site).Structure is Base && !me.Units.Contains(sapper), "the base is still finished after two rounds, and the sapper is used up");
        }

        private static void CivicUpgradeEffects()
        {
            // Industry: +12.5%. One unit is rarely quicker; a queue is.
            int RoundsForTanks(bool industry)
            {
                Game game = TwoIslands();
                var city = (City)AddCity(game, 0, 1, 2);
                AddCity(game, 1, 10, 2);
                city.Population = 100;
                if (industry) CivicUpgrades.BuyIndustry(city);
                for (int i = 0; i < 5; i++) city.ProductionQueue.Enqueue(new UnitProductionOrder(typeof(Tank), "Tank"));
                game.Players[0].AddResource(ResourceType.Gold, 100);
                game.Players[0].AddResource(ResourceType.Steel, 100);
                int rounds = 0;
                while (city.MotorPool.Count < 5 && rounds < 40) { Round(game); rounds++; }
                return rounds;
            }
            int plain = RoundsForTanks(false), boosted = RoundsForTanks(true);
            Check(boosted < plain && boosted >= plain * 0.8, $"Industry: five Tanks take {boosted} rounds instead of {plain} (faster, by no more than a fifth)");

            Game g = TwoIslands();
            Player me = g.Players[0];
            var home = (City)AddCity(g, 0, 1, 2);
            AddCity(g, 1, 10, 2);
            home.Population = 200;

            int life = home.MaxLife, sight = home.VisionRange;
            me.AddResource(ResourceType.Steel, 60);   // walls, a tower and two repairs below all take steel
            CivicUpgrades.BuyFortify(me, home);
            CivicUpgrades.BuyWatchtower(me, home);
            Check(home.MaxLife == life + 5 && home.VisionRange == sight + 1, "Fortify adds 5 life and Watchtower 1 tile of sight");

            double gold = me.GetResourceIncome(g.Map)[ResourceType.Gold];
            CivicUpgrades.BuyTreasury(home);
            Check(me.GetResourceIncome(g.Map)[ResourceType.Gold] == gold + 1, "Treasury adds 1 gold a round");
            Check(!CivicUpgrades.BuyTreasury(home) && !CivicUpgrades.BuyFortify(me, home), "an upgrade cannot be bought twice at one structure");

            // Housing has to pay for itself in a reasonable time
            Game a = TwoIslands(), b = TwoIslands();
            var without = (City)AddCity(a, 0, 1, 2); AddCity(a, 1, 10, 2);
            var with = (City)AddCity(b, 0, 1, 2); AddCity(b, 1, 10, 2);
            without.Population = with.Population = 40;
            CivicUpgrades.BuyHousing(with);
            int even = 0;
            while (with.Population < without.Population && even < 200) { Round(a); Round(b); even++; }
            Check(even > 0 && even <= 30, $"Housing has paid for itself after {even} rounds (it was 60)");

            // Military I and II
            var army = Place(g, new Army(), 0, 2, 2);
            var tank = Place(g, new Tank(), 0, 2, 3);
            me.AddResource(ResourceType.Steel, 20);
            Check(!CivicUpgrades.BuyMilitary2(me, home), "Military II needs Military I first");
            CivicUpgrades.BuyMilitary1(me, home);
            CivicUpgrades.BuyMilitary2(me, home);
            Army drafted = CivicUpgrades.Conscript(g, me, home);
            Check(army.MaxLife == 3 && tank.MaxLife == 3 && drafted != null && drafted.MaxLife == 3 && new Army().MaxLife == 2,
                "Military I and II give existing and new Armies and Tanks one more life, and nothing else");
            Check(drafted.MovementPoints == 0, "a conscript cannot move on the round it is raised");

            // Nothing takes the last of the populace
            home.Population = CivicUpgrades.CostConscript;
            Check(CivicUpgrades.Conscript(g, me, home) == null && home.Population == CivicUpgrades.CostConscript, "no purchase may take a structure below 1 populace");

            // Repair
            home.Population = 100;
            home.Life = 10;
            home.LastAttackedTurn = g.TurnNumber;
            Check(!CivicUpgrades.Repair(me, home, g.TurnNumber) && home.Life == 10 && home.Population == 100, "Repair is refused while the structure is under attack, and costs nothing");
            Check(!CivicUpgrades.Repair(me, home, g.TurnNumber + 1), "and on the round after the hit");
            Check(CivicUpgrades.Repair(me, home, g.TurnNumber + 2) && home.Life == 10 + CivicUpgrades.RepairAmount,
                $"after that it restores {CivicUpgrades.RepairAmount} life, not all of it");
            home.Life = home.MaxLife - 3;
            CivicUpgrades.Repair(me, home, g.TurnNumber + 2);
            Check(home.Life == home.MaxLife, "and never past full");
        }

        private static void AiCivicUpgrades()
        {
            (Game game, Player ai, City city) Setup(AIPlaystyle style, double populace)
            {
                Game game = TwoIslands();
                AddCity(game, 0, 1, 2);
                var city = (City)AddCity(game, 1, 10, 2);
                city.Population = populace;
                Player ai = game.Players[1];
                ai.Personality = new AIPersonality("Test", style);
                ai.Steel = 20;   // walls and towers take steel as well as hands
                foreach (Player p in game.Players) p.UpdateVision(game.Map);
                game.CurrentPlayerIndex = 1;
                new AIController(game).ExecuteAITurn(ai);
                return (game, ai, city);
            }

            var saving = Setup(AIPlaystyle.Aggressive, 16);
            Check(saving.ai.Units.Count == 0 && saving.city.Population >= 12,
                "an Aggressive player short of its first upgrade saves its populace (it used to conscript it all away)");

            var rich = Setup(AIPlaystyle.Aggressive, 60);
            Check(rich.ai.HasMilitary1, "with enough populace it buys Military I");

            var builder = Setup(AIPlaystyle.Buildup, 60);
            Check(builder.city.HasHousing, "a Buildup player buys Housing");

            var defender = Setup(AIPlaystyle.Defensive, 60);
            Check(defender.city.HasFortifications, "a Defensive player fortifies");

            var done = Setup(AIPlaystyle.Aggressive, 30);
            done.ai.HasMilitary1 = done.ai.HasMilitary2 = true;
            done.city.HasIndustry = true;
            done.city.Population = 30;
            int before = done.ai.Units.Count;
            done.game.CurrentPlayerIndex = 1;
            new AIController(done.game).ExecuteAITurn(done.ai);
            Check(done.ai.Units.Count > before, "once it has its upgrades it spends spare populace on conscripts");
        }

        private static Game Plain(int width, int height)
        {
            var game = new Game(width, height, 2, 0, 0, 0);
            for (int x = 0; x < width; x++)
                for (int y = 0; y < height; y++)
                    game.Map.GetTile(new TilePosition(x, y)).Terrain = TerrainType.Plains;
            return game;
        }

        // Runs the human's automatic orders the way the window does at the start of a turn
        private static void RunOrders(Game game)
        {
            var orders = game.AutomaticOrdersQueue.ToList();
            game.AutomaticOrdersQueue.Clear();
            foreach (AutomaticOrder order in orders)
            {
                var (again, spotted) = game.ProcessAutomaticOrder(order, null, null).GetAwaiter().GetResult();
                if (again && !spotted) game.AutomaticOrdersQueue.Enqueue(order);
            }
        }

        private static void RouteProgress()
        {
            Game game = Plain(30, 6);
            var army = Place(game, new Army(), 0, 1, 2);
            foreach (Player p in game.Players) p.UpdateVision(game.Map);
            game.AddAutomaticOrder(army, new TilePosition(20, 2), AutomaticOrderType.MoveTo);
            RunOrders(game);
            Check(army.Position.X == 3 && army.MovementPoints == 0, $"on open ground an Army goes 2 tiles on the turn its route is set (at x={army.Position.X}, {army.MovementPoints} left)");
            var log = new List<string>();
            for (int round = 0; round < 4; round++)
            {
                int before = army.Position.X;
                Round(game);
                RunOrders(game);
                log.Add($"{army.Position.X - before} tiles, {army.MovementPoints} left");
            }
            Check(army.Position.X == 11, "and 2 tiles every round after: " + string.Join("; ", log));
            Check(game.RouteHoldReason(army) == null, "with nothing in its way there is no reason to report");

            // Friendly units on the road ahead
            Game road = Plain(30, 6);
            var walker = Place(road, new Army(), 0, 1, 2);
            Place(road, new Army(), 0, 2, 2).IsOnSentry = true;          // one of your own, standing on the route
            Place(road, new OrbitingSatellite(), 0, 3, 2);               // your satellite passing over it
            road.AddAutomaticOrder(walker, new TilePosition(20, 2), AutomaticOrderType.MoveTo);
            RunOrders(road);
            Check(walker.Position.X == 3 && walker.MovementPoints == 0,
                $"your own unit on the route, or your satellite over it, does not stop a routed unit (it used to; now at x={walker.Position.X} with {walker.MovementPoints} left)");

            Game full = Plain(30, 1);   // one tile wide: no way round
            var held = Place(full, new Army(), 0, 1, 0);
            for (int i = 0; i < Game.MaxUnitsPerTile; i++) Place(full, new Army(), 0, 3, 0);
            full.AddAutomaticOrder(held, new TilePosition(20, 0), AutomaticOrderType.MoveTo);
            RunOrders(full);
            string why = full.RouteHoldReason(held);
            Check(held.Position.X == 2 && held.MovementPoints == 1 && why != null && why.Contains("already holds"),
                $"a tile already holding {Game.MaxUnitsPerTile} of your units does, and the unit says so: \"{why}\"");

            // Ground it cannot afford this turn
            Game rough = Plain(30, 1);
            for (int x = 3; x < 30; x += 2) rough.Map.GetTile(new TilePosition(x, 0)).Terrain = TerrainType.Forest;
            var slow = Place(rough, new Army(), 0, 1, 0);
            rough.AddAutomaticOrder(slow, new TilePosition(20, 0), AutomaticOrderType.MoveTo);
            RunOrders(rough);
            why = rough.RouteHoldReason(slow);
            Check(slow.Position.X == 2 && slow.MovementPoints == 1 && why != null && why.Contains("Forest") && why.Contains("1.5"),
                $"stopped by ground it cannot afford this turn, it says which and what it costs: \"{why}\"");
        }

        private static void PatrolRefuelling()
        {
            (Game game, City city, Fighter fighter) Patrol(int farthestX, bool fullAirport)
            {
                Game game = Plain(70, 8);
                var city = (City)AddCity(game, 0, 2, 3);
                AddCity(game, 1, 69, 7);
                if (fullAirport)
                    for (int i = 0; i < City.MAX_AIRPORT_CAPACITY; i++)
                    {
                        var parked = new Fighter { UnitId = game.NextUnitId(), OwnerId = 0, Position = new TilePosition(-1, -1), HomeBaseId = city.StructureId };
                        game.Players[0].Units.Add(parked);
                        city.Airport.Add(parked);
                    }
                var fighter = Place(game, new Fighter(), 0, 3, 3);
                var order = new AutomaticOrder(fighter, city.Position, AutomaticOrderType.Patrol) { CurrentWaypointIndex = 1 };
                order.PatrolWaypoints = new List<TilePosition> { city.Position, new TilePosition(farthestX, 3), city.Position };
                game.AddAutomaticOrder(order);
                RunOrders(game);
                return (game, city, fighter);
            }

            int Fly(Game game, Fighter fighter, int rounds, out int lowest, out int refuels)
            {
                lowest = fighter.Fuel; refuels = 0;
                int flown = 0;
                for (; flown < rounds && fighter.Life > 0; flown++)
                {
                    game.NextTurn(); game.NextTurn();
                    game.ProductionMessages.Clear();
                    int before = fighter.Fuel;
                    lowest = Math.Min(lowest, before);
                    if (fighter.Life > 0) RunOrders(game);
                    if (fighter.Fuel > before) refuels++;
                }
                return flown;
            }

            var normal = Patrol(18, fullAirport: false);
            Fly(normal.game, normal.fighter, 20, out int low, out int topUps);
            Check(normal.fighter.Life > 0 && topUps >= 3 && normal.game.HasPlannedRoute(normal.fighter),
                $"a Fighter patrolling out and back to a city refuels there each time round ({topUps} times in 20 rounds, lowest fuel {low}) and keeps patrolling");

            var crowded = Patrol(18, fullAirport: true);
            Fly(crowded.game, crowded.fighter, 20, out low, out topUps);
            Check(crowded.fighter.Life > 0 && topUps >= 3 && crowded.city.Airport.Count == City.MAX_AIRPORT_CAPACITY,
                $"it does so even when the city's airport is full ({topUps} refuels): that used to end the patrol silently and the Fighter then ran dry");

            var tooFar = Patrol(55, fullAirport: false);
            Fly(tooFar.game, tooFar.fighter, 30, out low, out topUps);
            Check(tooFar.fighter.Life > 0 && low >= 1 && topUps >= 2,
                $"given a patrol longer than its fuel, it turns back to refuel instead of crashing (lowest fuel {low}, {topUps} refuels in 30 rounds)");

            // An aircraft with no orders does run dry, and now says so
            Game lost = Plain(20, 6);
            AddCity(lost, 0, 1, 1); AddCity(lost, 1, 18, 4);
            var stray = Place(lost, new Fighter(), 0, 10, 3);
            var said = new List<string>();
            for (int round = 0; round < 8 && stray.Life > 0; round++)
            {
                lost.NextTurn(); lost.NextTurn();
                said.AddRange(lost.ProductionMessages);
                lost.ProductionMessages.Clear();
            }
            Check(stray.Life <= 0 && !lost.Players[0].Units.Contains(stray), "(a Fighter left in the air with no orders still runs out of fuel)");
            Check(said.Any(m => m.Contains("fuel for this round only") && m.Contains("(10,3)")), "the player is warned the round before, with where it is");
            Check(said.Any(m => m.Contains("ran out of fuel and crashed") && m.Contains("(10,3)")), "and is told when it crashes (it used to vanish without a word)");
        }

        private static void AirPaths()
        {
            // Mountains and water in the way make no difference to an aircraft
            var map = new Map(40, 30);
            for (int x = 0; x < 40; x++)
                for (int y = 0; y < 30; y++)
                    map.GetTile(new TilePosition(x, y)).Terrain = (x + y) % 3 == 0 ? TerrainType.Mountain : (x * 7 + y) % 4 == 0 ? TerrainType.Ocean : TerrainType.Plains;

            var cases = new[]
            {
                (new TilePosition(2, 3), new TilePosition(30, 3)), (new TilePosition(5, 2), new TilePosition(5, 27)),
                (new TilePosition(1, 1), new TilePosition(25, 25)), (new TilePosition(3, 20), new TilePosition(36, 8)),
                (new TilePosition(30, 28), new TilePosition(4, 17)), (new TilePosition(10, 10), new TilePosition(11, 22)),
                (new TilePosition(7, 7), new TilePosition(7, 7))
            };
            bool shortest = true, connected = true, straight = true, ends = true;
            foreach (var (from, to) in cases)
                foreach (Unit plane in new Unit[] { new Fighter(), new Bomber(), new Tanker() })
                {
                    List<TilePosition> path = map.FindPath(from, to, plane);
                    int dx = to.X - from.X, dy = to.Y - from.Y, gap = Math.Max(Math.Abs(dx), Math.Abs(dy));
                    shortest &= path.Count == gap + 1;
                    ends &= path.Count > 0 && path[0].Equals(from) && path[path.Count - 1].Equals(to);
                    for (int i = 1; i < path.Count; i++)
                        connected &= Math.Max(Math.Abs(path[i].X - path[i - 1].X), Math.Abs(path[i].Y - path[i - 1].Y)) == 1;
                    // Distance of every tile from the true line through the two ends: never more than half a tile
                    double length = Math.Sqrt(dx * dx + dy * dy);
                    foreach (TilePosition tile in path)
                        if (length > 0)
                            straight &= Math.Abs(dy * (tile.X - from.X) - dx * (tile.Y - from.Y)) / length <= 0.5 + 1e-9;
                }
            Check(ends, "an aircraft's path starts where it is and ends on the target");
            Check(shortest, "it is as short as a path can be: one step for each tile of the larger gap");
            Check(connected, "every step is to a neighbouring tile");
            Check(straight, "no tile on it is more than half a tile off the straight line between the ends");

            List<TilePosition> tank = map.FindPath(new TilePosition(1, 1), new TilePosition(25, 25), new Tank());
            Check(tank.Count == 0 || tank.All(t => map.GetTile(t).Terrain == TerrainType.Plains || t.Equals(new TilePosition(1, 1))),
                "a ground unit still searches around what it cannot cross");
        }

        private static void ExperienceRules()
        {
            int Worth(Unit winner, Unit loser) => Game.ExperienceFor(winner, loser);

            var unarmed = new Unit[] { new Transport(), new Tanker(), new Sapper(), new Miner(), new OrbitingSatellite() };
            Check(unarmed.All(u => Worth(new Tank(), u) == 0 && Worth(new Army(), u) == 0), "destroying an unarmed unit is worth nothing");
            Check(Worth(new Tank(), new Tank()) == 1 && Worth(new Army(), new Army()) == 1, "an equal is worth 1");
            Check(Worth(new Tank(), new Army()) == 1 && Worth(new Battleship(), new PatrolBoat()) == 1, "a weaker armed unit is still worth 1");
            Check(Worth(new Army(), new Tank()) == 3 && Worth(new Destroyer(), new Battleship()) == 3, "a much stronger one is worth the most, 3");
            Check(Worth(new Tank(), new Artillery()) == 2 && Worth(new Fighter(), new Bomber()) == 3 && Worth(new Battleship(), new Bomber()) == 1,
                "strength is Power plus Toughness: Tank on Artillery 2, Fighter on Bomber 3, Battleship on Bomber 1");

            // Three kills of weaker units to veteran, six to elite
            var tank = new Tank();
            Game.AwardExperience(tank, new Army());
            Game.AwardExperience(tank, new Army());
            Check(tank.Experience == 2 && !tank.IsVeteran, "after two kills a unit is not yet a veteran (one kill used to be enough)");
            Game.AwardExperience(tank, new Sapper());
            Check(tank.Experience == 2, "an unarmed kill in between adds nothing");
            Game.AwardExperience(tank, new Army());
            Check(tank.Experience == Unit.VeteranAt && tank.IsVeteran && !tank.IsElite && tank.Attack == 5 && tank.Defense == 3, "the third makes it a veteran, with its stats unchanged");
            Game.AwardExperience(tank, new Army());
            Game.AwardExperience(tank, new Army());
            Check(!tank.IsElite, "five is not yet elite");
            Game.AwardExperience(tank, new Army());
            Check(tank.IsElite && tank.IsVeteran && tank.Attack == 6 && tank.Defense == 4 && tank.MaxLife == 2, "the sixth makes it elite: +1 Power and +1 Toughness, life unchanged");
            for (int i = 0; i < 5; i++) Game.AwardExperience(tank, new Battleship());
            Check(tank.Experience == Unit.EliteAt && tank.Attack == 6 && tank.Defense == 4, "experience stops at elite and the bonus is given once");

            var army = new Army();
            Game.AwardExperience(army, new Tank());
            Check(army.IsVeteran && army.Experience == 3, "one upset win can make a veteran at once");

            var old = new Army { IsVeteran = true };   // from a save made before experience existed
            Game.AwardExperience(old, new Army());
            Check(old.Experience == 4 && old.IsVeteran, "a veteran from an older save counts on from the veteran mark");

            // Through a real fight: only a kill counts, and both sides can earn
            int kills = 0, credited = 0, drawn = 0, creditedOnDraw = 0;
            for (int i = 0; i < 400; i++)
            {
                Game game = TwoIslands();
                Unit a = Place(game, new Tank(), 0, 2, 2), d = Place(game, new Tank(), 1, 3, 2);
                game.CalculateCombat(a, d, a.Position);
                if (a.Life > 0 && d.Life > 0) { drawn++; if (a.Experience + d.Experience > 0) creditedOnDraw++; }
                else if (a.Life > 0 || d.Life > 0) { kills++; if ((a.Life > 0 ? a : d).Experience == 1 && (a.Life > 0 ? d : a).Experience == 0) credited++; }
            }
            Check(kills > 50 && credited == kills, $"in {kills} Tank duels that ended in a kill, the survivor - attacker or defender - got 1 and the loser nothing");
            for (int i = 0; i < 200; i++)
            {
                Game game = OpenSea();
                Unit a = Place(game, new Battleship(), 0, 2, 2), d = Place(game, new Battleship(), 1, 3, 2);
                game.CalculateCombat(a, d, a.Position);
                if (a.Life > 0 && d.Life > 0) { drawn++; if (a.Experience + d.Experience > 0) creditedOnDraw++; }
            }
            Check(drawn > 20 && creditedOnDraw == 0, $"in {drawn} fights that ended with both alive, nobody got anything");

            // A fight the player breaks off takes back what its ending awarded
            Game undo = TwoIslands();
            Unit winner = Place(undo, new Tank { Experience = 5, IsVeteran = true }, 0, 2, 2);
            Unit loser = Place(undo, new Army { Life = 1 }, 1, 3, 2);
            CombatResult fight = null;
            for (int i = 0; i < 50 && !winner.IsElite; i++)
            {
                loser.Life = 1; winner.Life = winner.MaxLife; winner.Experience = 5;
                fight = undo.CalculateCombat(winner, loser, winner.Position);
            }
            Check(winner.IsElite && winner.Attack == 6, "(a veteran Tank at 5 goes elite on its next kill)");
            fight.UndoPromotions();
            Check(!winner.IsElite && winner.IsVeteran && winner.Experience == 5 && winner.Attack == 5 && winner.Defense == 3,
                "breaking the fight off puts its experience, rank and stats back");
        }

        private static void SupplyLineInfoOnTiles()
        {
            // The left island (x 0-3): a city at (0,2) and a steel mine at (3,2)
            Game game = TwoIslands();
            Player me = game.Players[0], foe = game.Players[1];
            Structure city = AddCity(game, 0, 0, 2);
            AddCity(game, 1, 10, 2);
            game.Map.GetTile(new TilePosition(3, 2)).Resource = ResourceType.Steel;
            var miner = Place(game, new Miner(), 0, 3, 2);
            Mine mine = game.BuildMine(miner, me);
            foreach (Player p in game.Players) p.UpdateVision(game.Map);

            Check(mine != null && mine.IsConnected && mine.SupplyPath.Count >= 3, "a mine with a land route to a city has a supply line");
            TilePosition onLine = mine.SupplyPath[1];
            var lines = game.SupplyLinesThrough(onLine, me);
            Check(lines.Count == 1 && lines[0].Mine == mine && lines[0].Destination == city && lines[0].Delivering && lines[0].YieldPerTurn == 1,
                "a tile on it reports the line: whose mine, steel at 1 a round, to which city, delivering");
            Check(game.SupplyLinesThrough(new TilePosition(9, 4), me).Count == 0, "a tile off it reports none");
            Check(game.SupplyLinesThrough(mine.Position, me).Count == 1 && game.SupplyLinesThrough(city.Position, me).Count == 1,
                "the mine's own tile and the city's are both ends of the line");

            Check(game.SupplyLinesThrough(onLine, foe).Count == 0, "an enemy who cannot see the mine is told nothing about the line");
            foe.FogOfWar[mine.Position] = VisibilityLevel.Visible;
            Check(game.SupplyLinesThrough(onLine, foe).Count == 1, "one who can see the mine is");

            var sapper = Place(game, new Sapper(), 1, onLine.X, onLine.Y);
            sapper.IsDisruptingSupply = true;
            game.UpdateSupplyLines();
            var cut = game.SupplyLinesThrough(onLine, me)[0];
            Check(!cut.Delivering && cut.CutBy == sapper, "a disrupting enemy sapper on the line cuts it, and is named as the cause");

            sapper.IsDisruptingSupply = false;
            var bystander = Place(game, new Army(), 1, onLine.X, onLine.Y);
            game.UpdateSupplyLines();
            Check(game.SupplyLinesThrough(onLine, me)[0].Delivering, "an enemy unit merely standing on the line does not cut it");

            city.IsUnderFullSiege = true;
            var besieged = game.SupplyLinesThrough(onLine, me)[0];
            Check(!besieged.Delivering && besieged.DestinationBesieged && besieged.CutBy == null, "a siege of the city at the far end stops delivery without cutting the line");
        }

        // ───────────────────────── map seed, save and load ─────────────────────────

        // These two build real generated games through the window's own start-up path.
        private static Game Generated(GameSettings settings) => new MainWindow(settings).PreviewGame;

        private static string MapFingerprint(Game game)
        {
            var text = new StringBuilder();
            for (int y = 0; y < game.Map.Height; y++)
                for (int x = 0; x < game.Map.Width; x++)
                {
                    Tile tile = game.Map.GetTile(new TilePosition(x, y));
                    text.Append((int)tile.Terrain).Append((int)tile.Resource);
                    if (tile.Structure != null) text.Append('s').Append(tile.Structure.OwnerId);
                    if (tile.Units.Count > 0) text.Append('u').Append(tile.Units[0].OwnerId);
                }
            return text.ToString();
        }

        private static void SeededMaps()
        {
            foreach (MapType mapType in Enum.GetValues(typeof(MapType)))
            {
                GameSettings Settings(int seed) => new GameSettings { MapType = mapType, MapSize = 50, NumberOfOpponents = 3, InitialTileSize = 16, Seed = seed };
                string first = MapFingerprint(Generated(Settings(4711)));
                string again = MapFingerprint(Generated(Settings(4711)));
                string other = MapFingerprint(Generated(Settings(4712)));
                Check(first == again, $"{mapType}: seed 4711 twice gives the same terrain, resources and starting places");
                Check(first != other, $"{mapType}: seed 4712 gives a different map");
            }

            var unseeded = new GameSettings { MapSize = 50, NumberOfOpponents = 2, InitialTileSize = 16 };
            string random = MapFingerprint(Generated(unseeded));
            Check(unseeded.Seed > 0, $"a game started without a seed records the one it chose ({unseeded.Seed})");
            var replay = new GameSettings { MapSize = 50, NumberOfOpponents = 2, InitialTileSize = 16, Seed = unseeded.Seed };
            Check(MapFingerprint(Generated(replay)) == random, "and that seed gives the same map back");
        }

        private static void PlayRounds(Game game, int rounds)
        {
            var ai = new AIController(game);
            for (int round = 0; round < rounds; round++)
            {
                game.NextTurn();
                while (game.CurrentPlayer.IsAI)
                {
                    ai.ExecuteAITurn(game.CurrentPlayer);
                    game.NextTurn();
                }
                // What the window drains at the end of every round
                game.ProductionMessages.Clear();
                game.PendingCombatReplays.Clear();
                game.News.Clear();          // read by the ticker (ShowNews); it is passing news and is not saved
                game.PendingASATKills.Clear();
                game.CompletedBases.Clear();
                game.CompletedBridges.Clear();
            }
        }

        private static void SaveRoundTrip()
        {
            var settings = new GameSettings
            {
                CommanderName = "Tester", MapType = MapType.Continents, MapSize = 50, NumberOfOpponents = 2,
                InitialTileSize = 16, Seed = 2026, Difficulty = Difficulty.Hard, StartingGold = 40
            };
            // The AI builds, moves and queues things for 40 rounds: a real game in progress.
            // The human seat is idle through them, and fights are not seeded, so now and then
            // the human's city is taken before the 40 are up. This test is about saving, not
            // about that; it needs the city, so it plays the opening again until it has one.
            Game game = Generated(settings);
            PlayRounds(game, 40);
            for (int again = 0; again < 12 && !game.Players[0].Structures.OfType<City>().Any(); again++)
            {
                game = Generated(settings);
                PlayRounds(game, 40);
            }

            // Then one of everything the AI may not have got round to, on the human's side
            var land = new List<TilePosition>();
            var sea = new List<TilePosition>();
            for (int y = 0; y < game.Map.Height; y++)
                for (int x = 0; x < game.Map.Width; x++)
                {
                    Tile tile = game.Map.GetTile(new TilePosition(x, y));
                    if (tile.Structure != null || tile.Units.Count > 0) continue;
                    if (tile.Terrain == TerrainType.Plains) land.Add(tile.Position);
                    if (tile.Terrain == TerrainType.Ocean) sea.Add(tile.Position);
                }
            Player human = game.Players[0];
            City home = human.Structures.OfType<City>().First();

            T Stored<T>(T unit) where T : Unit   // owned, but on no tile
            {
                unit.UnitId = game.NextUnitId();
                unit.OwnerId = 0;
                human.Units.Add(unit);
                return unit;
            }

            var ship = Place(game, new Transport(), 0, sea[0].X, sea[0].Y);
            var passenger = Stored(new Army { IsVeteran = true });
            passenger.CarriedBy = ship; passenger.Position = ship.Position; ship.LoadedUnits.Add(passenger);

            var carrier = Place(game, new Carrier(), 0, sea[1].X, sea[1].Y);
            var aboard = Stored(new Fighter());
            aboard.CarriedBy = carrier; aboard.Position = carrier.Position; carrier.DockedAircraft.Add(aboard);

            var inRepair = Stored(new Fighter()); inRepair.Position = home.Position; inRepair.Life = 1;
            home.Airport.Add(inRepair);
            home.UnitsBeingRepaired[inRepair] = 2;
            home.ProductionQueue.Clear();
            home.ProductionQueue.Enqueue(new UnitProductionOrder(typeof(Tank), "Tank"));
            home.ProductionQueue.Enqueue(new MainWindow.SatelliteProductionOrder(typeof(OrbitingSatellite), "Polar Satellite", OrbitType.Polar));
            home.CurrentProductionProgress = 7.5;

            var tank = Place(game, new Tank(), 0, land[0].X, land[0].Y);
            var escort = Place(game, new Army(), 0, land[0].X, land[0].Y);   // two on one tile: stacking order
            tank.CurrentOrders = new Orders { Type = OrderType.Patrol, TargetPosition = land[3], TargetUnit = escort };
            tank.CurrentOrders.PatrolWaypoints.Add(land[1]);
            tank.CurrentOrders.PatrolWaypoints.Add(land[2]);

            var sapper = Place(game, new Sapper(), 0, land[4].X, land[4].Y);
            sapper.IsBuildingBridge = true; sapper.BuildProgress = 2; sapper.BuildTarget = land[5];
            var sub = Place(game, new Submarine(), 0, sea[2].X, sea[2].Y);
            sub.IsSubmerged = true;
            var spy = Place(game, new Spy(), 0, land[6].X, land[6].Y);
            spy.IsRevealed = true;

            var bomber = Place(game, new Bomber(), 0, land[7].X, land[7].Y);
            var tanker = Place(game, new Tanker(), 0, land[8].X, land[8].Y);
            var order = new AutomaticOrder(bomber, land[9], AutomaticOrderType.BombingRun) { PathIndex = 1, HasTanker = true, TankerUnit = tanker, HydrogenBomb = true };
            order.CurrentPath.AddRange(new[] { land[7], land[8], land[9] });
            order.Escorts.Add(tanker);
            game.AutomaticOrdersQueue.Enqueue(order);

            var inTransit = Stored(new Army());
            human.RehomeTransitOrders.Add(new RehomeTransitOrder(new List<Unit> { inTransit }, home, home, 3) { TurnsRemaining = 2 });

            // A base with a ship in its yard, and a mine with a supply line back to the city
            var fort = (Base)game.CreateStructure(typeof(Base), land[10], 0);
            human.Structures.Add(fort);
            game.Map.GetTile(land[10]).Structure = fort;
            game.Map.GetTile(land[10]).OwnerId = 0;
            var docked = Stored(new Destroyer()); docked.Position = fort.Position;
            fort.Shipyard.Add(docked);
            fort.MotorPool.Add(Stored(new Tank { Position = fort.Position }));
            fort.ProductionQueue.Enqueue(new UnitProductionOrder(typeof(Destroyer), "Destroyer"));

            var mine = new Mine(ResourceType.Steel) { StructureId = game.IdCounters.NextStructure, OwnerId = 0, Position = land[11], IsConnected = true };
            game.IdCounters = (game.IdCounters.NextUnit, game.IdCounters.NextStructure + 1);
            mine.SupplyPath = new List<TilePosition> { land[11], land[12], home.Position };
            human.Structures.Add(mine);
            game.Map.GetTile(land[11]).Structure = mine;

            Tile bridge = game.Map.GetTile(sea[3]);
            bridge.HasBridge = true; bridge.BridgeName = "Test Bridge";

            human.LostStructures.Add(game.Players[1].Structures[0]);
            human.DeployedOrbitTypes.Add(OrbitType.Polar);
            human.UnitsLostToPlayer[1] = 3;
            human.AggressionLevelTowardsPlayer[2] = 4;
            human.ResourceAccumulators[ResourceType.Steel] = 0.75;
            human.HasMarket = true;
            human.MarketCeiling[ResourceType.Steel] = 40;
            human.MarketCeiling[ResourceType.Uranium] = 3;
            game.MarketPool[ResourceType.Oil] = 77;
            foreach (Player player in game.Players) player.UpdateVision(game.Map);

            var log = new MessageLog();
            log.AddMessage("=== Turn 12 begins ===", MessageType.Success);
            log.AddMessage("\U0001F4CD Waypoint set → (41,18).", MessageType.Info);

            // ── save, load, compare ──
            string before = GraphDump.Of(game);
            string json = SaveGame.ToJson(game, settings, log.Items, 24);
            string path = Path.Combine(outputFolder, "roundtrip.empire.json");
            File.WriteAllText(path, json);
            SaveGame.Loaded loaded = SaveGame.Load(path);
            string after = GraphDump.Of(loaded.Game);

            if (before != after)   // the report line is cut short; the whole of both goes beside it
            {
                File.WriteAllText(Path.Combine(outputFolder, "roundtrip_saved.txt"), before);
                File.WriteAllText(Path.Combine(outputFolder, "roundtrip_loaded.txt"), after);
            }

            int units = game.Players.Sum(p => p.Units.Count), structures = game.Players.Sum(p => p.Structures.Count);
            Check(units > 20 && structures >= 5, $"the game saved is a busy one ({units} units, {structures} structures, file {json.Length / 1024} KB)");
            Check(before == after, "every public property of every object reachable from the game is the same after loading" + FirstDifference(before, after));
            Check(loaded.Game.IdCounters == game.IdCounters, "unit and structure numbering carries on where it stopped");
            Check(SaveGame.ToJson(loaded.Game, loaded.Settings, loaded.Messages, loaded.TileSize) == json, "saving the loaded game gives the same file, character for character");

            Check(loaded.Settings.Seed == 2026 && loaded.Settings.CommanderName == "Tester" && loaded.Settings.Difficulty == Difficulty.Hard
                  && loaded.Settings.MapSize == 50 && loaded.TileSize == 24, "the settings, the seed and the zoom come back");
            Check(loaded.Messages.Count == 2 && loaded.Messages[0].IsDivider && loaded.Messages[1].IconKey == log.Items[1].IconKey
                  && loaded.Messages[1].Location.Equals(new TilePosition(41, 18)), "the message log comes back with its icons, dividers and places");

            // One object per unit, not a copy in each list that mentions it
            Game g = loaded.Game;
            bool shared = true;
            for (int y = 0; y < g.Map.Height; y++)
                for (int x = 0; x < g.Map.Width; x++)
                    foreach (Unit unit in g.Map.GetTile(new TilePosition(x, y)).Units)
                        shared &= g.Players[unit.OwnerId].Units.Any(u => ReferenceEquals(u, unit));
            Transport loadedShip = g.Players[0].Units.OfType<Transport>().First(t => t.LoadedUnits.Count > 0);
            shared &= ReferenceEquals(loadedShip.LoadedUnits[0].CarriedBy, loadedShip)
                      && g.Players[0].Units.Any(u => ReferenceEquals(u, loadedShip.LoadedUnits[0]));
            Check(shared, "a unit on the map, in its owner's list and aboard a ship is one object in all three");

            int newId = g.NextUnitId();
            Check(!g.Players.SelectMany(p => p.Units).Any(u => u.UnitId == newId), "a unit built after loading gets an id nothing else has");

            int turn = g.TurnNumber;
            PlayRounds(g, 3);
            Check(g.TurnNumber == turn + 3, "the loaded game plays on: three more rounds with the AI, no errors");

            bool refused = false;
            try { SaveGame.FromJson("{ \"format\": 99 }"); } catch (InvalidDataException) { refused = true; }
            Check(refused, "a file in a format this version does not know is refused with a message, not half-loaded");
        }

        private static string FirstDifference(string a, string b)
        {
            if (a == b) return "";
            string[] x = a.Split('\n'), y = b.Split('\n');
            for (int i = 0; i < Math.Min(x.Length, y.Length); i++)
                if (x[i] != y[i])
                {
                    string Cut(string line) => line.Length > 300 ? line.Substring(0, 300) + "..." : line;
                    return $"\n        line {i}\n        saved:  {Cut(x[i])}\n        loaded: {Cut(y[i])}";
                }
            return $" (lengths differ: {x.Length} lines against {y.Length})";
        }

        /// <summary>
        /// Writes out every public property and field of every object reachable from a game,
        /// by reflection, knowing nothing about how a save file is laid out. Two games whose
        /// dumps match are the same as far as any code outside the classes can tell. Units,
        /// structures and players are written once each and referred to elsewhere by the
        /// order they were first met, so the dump also shows which object a link points at.
        /// </summary>
        private sealed class GraphDump
        {
            private readonly StringBuilder text = new StringBuilder();
            private readonly Dictionary<object, string> tokens = new Dictionary<object, string>(ReferenceEqualityComparer.Instance);
            private readonly Queue<object> pending = new Queue<object>();

            public static string Of(Game game)
            {
                var dump = new GraphDump();
                dump.text.Append("game ").AppendLine(dump.Members(game, 0));
                for (int y = 0; y < game.Map.Height; y++)
                    for (int x = 0; x < game.Map.Width; x++)
                        dump.text.Append("tile ").AppendLine(dump.Members(game.Map.GetTile(new TilePosition(x, y)), 0));
                while (dump.pending.Count > 0)
                {
                    object next = dump.pending.Dequeue();
                    dump.text.Append(dump.tokens[next]).Append(' ').AppendLine(dump.Members(next, 0));
                }
                return dump.text.ToString();
            }

            private string Token(object item)
            {
                if (!tokens.TryGetValue(item, out string token))
                {
                    tokens[item] = token = $"<{item.GetType().Name} {tokens.Count}>";
                    pending.Enqueue(item);
                }
                return token;
            }

            private string Members(object target, int depth)
            {
                if (depth > 6) return "{too deep}";
                var parts = new List<string>();
                Type type = target.GetType();
                foreach (var property in type.GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)
                             .Where(p => p.CanRead && p.GetIndexParameters().Length == 0).OrderBy(p => p.Name, StringComparer.Ordinal))
                {
                    object value;
                    try { value = property.GetValue(target); }
                    catch (Exception ex) { parts.Add($"{property.Name}=!{(ex.InnerException ?? ex).GetType().Name}"); continue; }
                    parts.Add($"{property.Name}={Value(value, depth + 1)}");
                }
                foreach (var field in type.GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance).OrderBy(f => f.Name, StringComparer.Ordinal))
                    parts.Add($"{field.Name}={Value(field.GetValue(target), depth + 1)}");
                return "{" + string.Join("; ", parts) + "}";
            }

            private string Value(object value, int depth)
            {
                switch (value)
                {
                    case null: return "null";
                    case string s: return "\"" + s + "\"";
                    case double d: return d.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
                    case TilePosition p: return $"({p.X},{p.Y})";
                    case Type t: return t.Name;
                    case Delegate: return "delegate";
                    case Map: return "map";
                    case Unit or Structure or Player: return Token(value);
                    case System.Runtime.CompilerServices.ITuple tuple:
                        return "(" + string.Join(",", Enumerable.Range(0, tuple.Length).Select(i => Value(tuple[i], depth))) + ")";
                    case System.Collections.IDictionary dictionary:
                    {
                        var entries = new List<string>();
                        bool ordered = false;
                        foreach (System.Collections.DictionaryEntry entry in dictionary)
                        {
                            ordered |= entry.Key is Unit or Structure or Player;   // keep the order they were added in
                            entries.Add(Value(entry.Key, depth) + ":" + Value(entry.Value, depth));
                        }
                        if (!ordered) entries.Sort(StringComparer.Ordinal);
                        return "{" + string.Join(", ", entries) + "}";
                    }
                    case System.Collections.IEnumerable sequence:
                    {
                        var items = new List<string>();
                        foreach (object item in sequence) items.Add(Value(item, depth));
                        Type type = value.GetType();
                        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(HashSet<>)) items.Sort(StringComparer.Ordinal);
                        return "[" + string.Join(", ", items) + "]";
                    }
                }
                Type kind = value.GetType();
                if (kind.IsPrimitive || kind.IsEnum || value is IFormattable)
                    return Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture);
                return Members(value, depth);
            }
        }

        private static bool IsStored(Player player, Unit unit) =>
            player.Structures.OfType<City>().Any(c => c.Barracks.Contains(unit) || c.MotorPool.Contains(unit) || c.Airport.Contains(unit))
            || player.Structures.OfType<Base>().Any(b => b.Barracks.Contains(unit) || b.MotorPool.Contains(unit) || b.Airport.Contains(unit) || b.Shipyard.Contains(unit));
    }
}
