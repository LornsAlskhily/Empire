using static EmpireGame.MainWindow;

public class Game
{
    public Map Map { get; set; }
    public List<Player> Players { get; set; }
    public int CurrentPlayerIndex { get; set; }
    public int TurnNumber { get; set; }

    private int nextUnitId = 1;
    private int nextStructureId = 1;
    public Queue<AutomaticOrder> AutomaticOrdersQueue { get; set; }
    public Queue<string> ProductionMessages { get; set; }

    // ===================== Enterprise News Network =====================

    /// <summary>
    /// What has happened that might make the news ticker. The engine only records it;
    /// Services/NewsDesk decides what the human may know and writes the headline.
    /// </summary>
    /// A field, not a property, on purpose: it is passing news, not game state, and is
    /// not saved. A game loaded mid-turn simply has nothing waiting to be read.
    public readonly Queue<NewsEvent> News = new Queue<NewsEvent>();

    // ===================== Market =====================

    /// <summary>
    /// What the market itself holds of each traded resource: what players have sold to it
    /// and nobody has bought back. It counts toward how plentiful a resource is (and so
    /// its price), and it is all there is to buy. See Services/Market.cs.
    /// </summary>
    public Dictionary<ResourceType, int> MarketPool { get; } = new Dictionary<ResourceType, int>
    {
        [ResourceType.Steel] = Market.OpeningStock, [ResourceType.Oil] = Market.OpeningStock, [ResourceType.Uranium] = 2
    };

    public int MarketStock(ResourceType resource) => MarketPool.TryGetValue(resource, out int held) ? held : 0;

    /// <summary>
    /// The turn the ticker last had anything on it, real news or fluff. NewsDesk runs an
    /// item of fluff once NewsDesk.QuietGap turns have passed since.
    /// </summary>
    public int LastNewsTurn { get; set; }

    public void Report(NewsEvent item)
    {
        item.Turn = TurnNumber;
        News.Enqueue(item);
        while (News.Count > 400) News.Dequeue();   // nobody reading (a test, an AI-only stretch): do not grow without end
    }

    // How things stood when the news was last gathered. Not saved: after a load the
    // first gathering only takes stock.
    private Dictionary<int, (int Owner, string Name)> newsHoldings;
    private readonly Dictionary<int, bool> newsSieges = new Dictionary<int, bool>();
    private readonly HashSet<int> newsEliminated = new HashSet<int>();
    private bool newsDeficit;
    private Dictionary<ResourceType, double> newsPrices;
    private int newsPricesTurn;

    /// <summary>Market Watch runs when a price has moved by this share since it last ran, and no more often than MarketWatchGap turns.</summary>
    public const double MarketWatchMove = 0.2;
    public const int MarketWatchGap = 5;

    /// <summary>
    /// Adds the news that is a change of state, not a single act: a city or base that
    /// has changed hands or gone, a power eliminated, a siege on the human's structure
    /// begun or lifted, the human's upkeep failing or recovering. Structures are captured
    /// in half a dozen places in the window and the AI; comparing with last time finds
    /// every one of them without a line in any.
    /// </summary>
    public void GatherNews(int humanId)
    {
        var holdings = Players.SelectMany(p => p.Structures.Where(s => s is City || s is Base))
                              .GroupBy(s => s.StructureId).ToDictionary(g => g.Key, g => (g.First().OwnerId, g.First().GetName()));
        Player human = Players.FirstOrDefault(p => p.PlayerId == humanId);
        var sieges = (human?.Structures ?? new List<Structure>()).Where(s => s is City || s is Base)
                         .ToDictionary(s => s.StructureId, s => s.IsUnderFullSiege);

        if (newsHoldings != null)
        {
            foreach (var was in newsHoldings)
            {
                if (!holdings.TryGetValue(was.Key, out var now))
                    Report(new NewsEvent { Kind = NewsKind.StructureDestroyed, SubjectId = was.Value.Owner, Place = was.Value.Name });
                else if (now.Item1 != was.Value.Owner)
                    Report(new NewsEvent { Kind = NewsKind.StructureCaptured, ActorId = now.Item1, SubjectId = was.Value.Owner, Place = was.Value.Name });
            }

            foreach (var now in sieges)
            {
                bool before = newsSieges.TryGetValue(now.Key, out bool besieged) && besieged;
                if (now.Value != before && holdings.TryGetValue(now.Key, out var held))
                    Report(new NewsEvent { Kind = now.Value ? NewsKind.SiegeDeclared : NewsKind.SiegeLifted, SubjectId = humanId, Place = held.Item2 });
            }

            foreach (Player player in Players.Where(p => p.HasBeenEliminated && p.PlayerId != humanId && !newsEliminated.Contains(p.PlayerId)))
                Report(new NewsEvent { Kind = NewsKind.PlayerEliminated, SubjectId = player.PlayerId });

            if (human != null && human.InDeficit != newsDeficit)
                Report(new NewsEvent { Kind = human.InDeficit ? NewsKind.Deficit : NewsKind.Recovered, SubjectId = humanId });
        }

        // Market Watch: when prices have moved
        var prices = Market.Traded.ToDictionary(r => r, r => Market.SellPrice(this, r));
        if (newsPrices == null)
        {
            newsPrices = prices;
            newsPricesTurn = TurnNumber;
        }
        else if (TurnNumber - newsPricesTurn >= MarketWatchGap
                 && prices.Any(p => Math.Abs(p.Value - newsPrices[p.Key]) >= newsPrices[p.Key] * MarketWatchMove))
        {
            Report(new NewsEvent
            {
                Kind = NewsKind.MarketWatch,
                Prices = Market.Traded.Select(r => (r, prices[r], newsPrices[r])).ToList()
            });
            newsPrices = prices;
            newsPricesTurn = TurnNumber;
        }

        newsHoldings = holdings.ToDictionary(h => h.Key, h => (h.Value.Item1, h.Value.Item2));
        newsSieges.Clear();
        foreach (var now in sieges) newsSieges[now.Key] = now.Value;
        foreach (Player player in Players.Where(p => p.HasBeenEliminated)) newsEliminated.Add(player.PlayerId);
        newsDeficit = human?.InDeficit ?? false;
    }

    public Queue<(int playerId, Structure structure)> CompletedBases { get; set; }
    public Queue<(int playerId, TilePosition position)> CompletedBridges { get; set; }
    public Queue<CombatResult> PendingCombatReplays { get; set; }
    public Queue<(TilePosition asatPos, TilePosition targetPos, int asatOwnerId, int targetOwnerId)> PendingASATKills { get; }

    public bool HasSurrendered { get; set; }

    public Player CurrentPlayer => Players[CurrentPlayerIndex];

    public Game(int mapWidth, int mapHeight, int playerCount, int startingGold, int startingSteel, int startingOil)
    {
        Map = new Map(mapWidth, mapHeight);
        Players = new List<Player>();

        // Create ONLY the requested number of players
        for (int i = 0; i < playerCount; i++)
        {
            bool isAI = (i > 0); // First player (index 0) is human
            var player = new Player(i, $"Player {i}", isAI);
            player.Gold = startingGold;
            player.Steel = startingSteel;
            player.Oil = startingOil;
            Players.Add(player);
        }

        CurrentPlayerIndex = 0;
        TurnNumber = 1;
        AutomaticOrdersQueue = new Queue<AutomaticOrder>();
        ProductionMessages = new Queue<string>();
        CompletedBases = new Queue<(int, Structure)>();
        CompletedBridges = new Queue<(int, TilePosition)>();
        PendingCombatReplays = new Queue<CombatResult>();
        PendingASATKills = new Queue<(TilePosition, TilePosition, int, int)>();
    }

    // AI resource-income multiplier from the difficulty setting (1.0 = no advantage).
    public double AIIncomeMultiplier { get; set; } = 1.0;

    public void NextTurn()
    {
        CurrentPlayerIndex++;
        if (CurrentPlayerIndex >= Players.Count)
        {
            CurrentPlayerIndex = 0;
            TurnNumber++;

            // Process turn-based mechanics
            ProcessTurnMechanics();
        }

        // Update vision for current player
        CurrentPlayer.UpdateVision(Map);
    }

    private void ProcessTurnMechanics()
    {
        // Clean up destroyed mines and recompute supply lines before income is applied.
        RemoveDestroyedMines();
        UpdateSupplyLines();
        UpdateSiegeStatus();
        Market.Settle(this);   // the market sells part of its stock on, once a round

        foreach (var player in Players)
        {
            // Check sentry units BEFORE processing their turn
            CheckSentryUnits(player);

            // Calculate and apply resource income
            player.CalculateResourceIncome(Map, player.IsAI ? AIIncomeMultiplier : 1.0);

            // The market sells whatever is over the ceilings a player has set, before the
            // troops are paid: a surplus can meet the bill
            var (sold, earned) = Market.AutoSell(this, player);
            if (sold.Count > 0 && !player.IsAI)
                ProductionMessages.Enqueue($"🏦 Market: sold {Market.Describe(sold, earned)}.");

            // ...and pay for the units no structure keeps. Marks the ones that went unpaid.
            Upkeep.Charge(this, player);

            // Per-unit processing
            foreach (var unit in player.Units.ToList())
            {
                if (unit is AirUnit airUnit)
                {
                    bool flying = airUnit.IsInAir;
                    airUnit.ConsumeFuel();
                    if (flying && airUnit.Life <= 0)
                        Report(new NewsEvent { Kind = NewsKind.AircraftLost, SubjectId = player.PlayerId, SubjectUnit = airUnit.GetName() });

                    // An aircraft that ran dry used to vanish from the map with no word of it
                    if (flying && !player.IsAI)
                    {
                        string where = airUnit.Position.X >= 0 ? $" at ({airUnit.Position.X},{airUnit.Position.Y})" : " on its mission";
                        if (airUnit.Life <= 0)
                            ProductionMessages.Enqueue($"💀 {airUnit.GetName()}{where} ran out of fuel and crashed.");
                        else if (airUnit.Fuel == 1)
                            ProductionMessages.Enqueue($"⚠ {airUnit.GetName()}{where} has fuel for this round only. Land it now or it is lost.");
                    }
                }

                if (unit is Submarine submarine)
                    TickSubmarine(submarine, player);

                // Restore movement points
                unit.MovementPoints = unit.MaxMovementPoints;

                // Artillery gets its once-per-turn attack back
                if (unit is Artillery artilleryUnit)
                    artilleryUnit.HasAttackedThisTurn = false;

                // Unpaid upkeep. No oil: a machine stays where it is, except an aircraft in
                // the air, which a shortage must not drop out of the sky; that is worn down
                // instead. No gold: the unit loses a life, but never its last, so neglect
                // cripples a unit and it takes an enemy to finish it.
                bool airborne = unit is AirUnit flier && flier.IsInAir && unit.Position.X >= 0;
                if (unit.UnpaidOil && !airborne)
                    unit.MovementPoints = 0;
                if ((unit.UnpaidGold || (unit.UnpaidOil && airborne)) && unit.Life > 1)
                    unit.Life--;

                // A sapper disrupting a supply line is immobile.
                if (unit.IsDisruptingSupply)
                    unit.MovementPoints = 0;

                // Clear skip flag for new turn
                unit.IsSkippedThisTurn = false;

                // Process automated orders
                ProcessUnitOrders(unit);
            }

            // Process sapper building projects (once per player, not per unit)
            ProcessSapperBuilding(player);

            // Remove crashed/dead units after fuel consumption (once per player)
            RemoveDeadUnits(player);

            // Process structure healing (once per player)
            ProcessStructureHealing(player);

            // Process production queues (once per structure)
            foreach (var structure in player.Structures)
            {
                if (structure is Base baseStructure)
                {
                    baseStructure.Population += 1 + baseStructure.GrowthBonus; // bases grow 1/turn (+Housing)
                    ProcessProduction(baseStructure, player);
                }
                else if (structure is City city)
                {
                    city.Population += 2 + city.GrowthBonus; // cities grow 2/turn (+Housing)
                    ProcessProduction(city, player);
                }
                else if (structure is Mine mine)
                {
                    mine.Population += 0.5; // mines grow 0.5 populace/turn
                }
            }
        }

        // Process rehome-in-transit orders for all players
        foreach (var player in Players)
        {
            foreach (var order in player.RehomeTransitOrders.ToList())
            {
                order.TurnsRemaining--;

                if (order.TurnsRemaining <= 0)
                {
                    // Deliver units to destination (or nearest friendly structure if captured)
                    Structure dest = player.Structures.Contains(order.Destination)
                        ? order.Destination
                        : player.Structures.OfType<Base>().Cast<Structure>()
                              .Concat(player.Structures.OfType<City>())
                              .OrderBy(s => Math.Abs(s.Position.X - order.Destination.Position.X)
                                          + Math.Abs(s.Position.Y - order.Destination.Position.Y))
                              .FirstOrDefault();

                    if (dest != null)
                    {
                        foreach (var unit in order.Units)
                            DeliverRehomeUnit(unit, dest, player);

                        string unitWord = order.Units.Count == 1 ? "unit" : "units";
                        ProductionMessages.Enqueue(
                            $"♻ {order.Units.Count} {unitWord} arrived at {dest.GetName()} from {order.Source.GetName()}.");
                    }
                    else
                    {
                        // No base or city left to receive them — the convoy is lost.
                        // (Leaving them in player.Units with no tile made them invisible
                        // ghosts that blocked elimination forever.)
                        foreach (var unit in order.Units)
                        {
                            unit.Life = 0;
                            player.Units.Remove(unit);
                        }
                        ProductionMessages.Enqueue(
                            $"💀 {order.Units.Count} unit(s) in transit from {order.Source.GetName()} were lost — no friendly base remains.");
                    }

                    player.RehomeTransitOrders.Remove(order);
                }
                else
                {
                    int remaining = order.TurnsRemaining;
                    string turnWord = remaining == 1 ? "turn" : "turns";
                    string unitWord = order.Units.Count == 1 ? "unit" : "units";
                    ProductionMessages.Enqueue(
                        $"🚛 {order.Units.Count} {unitWord} in transit to {order.Destination.GetName()} — {remaining} {turnWord} remaining.");
                }
            }
        }

        // Move all orbiting and ASAT satellites once per full round
        foreach (var player in Players)
        {
            foreach (var unit in player.Units.ToList())
            {
                if (unit is OrbitingSatellite orbitSat && orbitSat.Position.X >= 0)
                    MoveOrbitingSatellite(orbitSat, player);
                else if (unit is ASATSatellite asatSat && asatSat.Position.X >= 0)
                    MoveASATSatellite(asatSat, player);
            }
        }

        // Check for ASAT intercepts after all satellite movement
        CheckASATIntercepts();
    }

    /// <summary>
    /// Takes a unit out of the game at its owner's wish, to stop paying for it (Upkeep).
    /// It goes the way a destroyed unit does, so storage places, cargo and orbit slots are
    /// released by the same code.
    /// </summary>
    public bool DisbandUnit(Unit unit)
    {
        Player owner = Players.FirstOrDefault(p => p.PlayerId == unit.OwnerId);
        if (owner == null || !owner.Units.Contains(unit)) return false;
        CancelAutomaticOrders(unit);
        unit.Life = 0;
        RemoveDeadUnits(owner);
        return true;
    }

    private void RemoveDeadUnits(Player player)
    {
        // Create a list of units to remove
        var unitsToRemove = player.Units.Where(u => u.Life <= 0).ToList();

        // Remove dead units
        foreach (var unit in unitsToRemove)
        {
            if (unit is OrbitingSatellite orbitingSatellite)
                player.UnregisterOrbitingSatellite(orbitingSatellite.Orbit);

            // Remove from tile
            if (unit.Position.X >= 0 && unit.Position.Y >= 0)
            {
                var tile = Map.GetTile(unit.Position);
                tile.Units.Remove(unit);
            }

            // Remove from player's unit list
            player.Units.Remove(unit);

            // Remove from any structure storage list (hangar, barracks, motor pool,
            // shipyard) — a dead unit left in one permanently occupies a slot.
            foreach (var structure in player.Structures)
            {
                if (structure is Base b)
                {
                    if (unit is AirUnit a) b.Airport.Remove(a);
                    if (unit is LandUnit l) b.Barracks.Remove(l);
                    if (unit is SeaUnit s) b.Shipyard.Remove(s);
                    b.MotorPool.Remove(unit);
                }
                else if (structure is City c)
                {
                    if (unit is AirUnit a) c.Airport.Remove(a);
                    if (unit is LandUnit l) c.Barracks.Remove(l);
                    c.MotorPool.Remove(unit);
                }
            }

            // Aircraft docked on a carrier (HomeBaseId == -2)
            if (unit is AirUnit docked && docked.HomeBaseId == -2)
            {
                foreach (var carrier in player.Units.OfType<Carrier>())
                    carrier.DockedAircraft.Remove(docked);
            }

            // A sunk carrier takes its docked aircraft down with it
            if (unit is Carrier sunk)
            {
                foreach (var plane in sunk.DockedAircraft.ToList())
                {
                    plane.Life = 0;
                    player.Units.Remove(plane);
                    ProductionMessages.Enqueue($"💀 {plane.GetName()} lost with the carrier.");
                }
                sunk.DockedAircraft.Clear();
            }
        }

        // Passengers of anything that just sank (transports, and carriers whose aircraft
        // were docked through CarriedBy)
        PurgeLostCargo();
    }

    // When a base/city changes hands its garrison does not come along: the stored
    // units are destroyed and removed from the old owner's roster. Without this the
    // captor's panel lists enemy-owned units it can deploy, and the old owner keeps
    // ghost units that block elimination forever.
    public void ClearGarrisonOnCapture(Structure captured, Player oldOwner)
    {
        IEnumerable<Unit> stored = captured switch
        {
            Base b => b.Airport.Cast<Unit>().Concat(b.Barracks).Concat(b.MotorPool).Concat(b.Shipyard),
            City c => c.Airport.Cast<Unit>().Concat(c.Barracks).Concat(c.MotorPool),
            _ => Enumerable.Empty<Unit>()
        };

        foreach (var unit in stored.ToList())
        {
            unit.Life = 0;
            oldOwner?.Units.Remove(unit);
        }

        if (captured is Base cb)
        {
            cb.Airport.Clear(); cb.Barracks.Clear(); cb.MotorPool.Clear(); cb.Shipyard.Clear();
            cb.ProductionQueue.Clear();
            cb.CurrentProductionProgress = 0;   // the old owner's half-built unit does not pass to the captor
            cb.UnitsBeingRepaired.Clear();
        }
        else if (captured is City cc)
        {
            cc.Airport.Clear(); cc.Barracks.Clear(); cc.MotorPool.Clear();
            cc.ProductionQueue.Clear();
            cc.CurrentProductionProgress = 0;
            cc.UnitsBeingRepaired.Clear();
        }
    }

    // Drop any queued automatic order for a unit — used when it is parked, landed,
    // or otherwise taken off the map so a stale order can't run against (-1,-1).
    /// <summary>
    /// True while a unit has standing orders that move it by themselves: a waypoint, a
    /// patrol, a return to base or a bombing run.
    /// </summary>
    public bool HasPlannedRoute(Unit unit) =>
        IsOnPatrol(unit) || AutomaticOrdersQueue.Any(o => ReferenceEquals(o.Unit, unit));

    // A patrol is kept on the unit itself (CurrentOrders), not in the automatic order queue
    public static bool IsOnPatrol(Unit unit) =>
        unit.CurrentOrders != null && unit.CurrentOrders.Type == OrderType.Patrol && unit.CurrentOrders.PatrolWaypoints.Count > 0;

    /// <summary>
    /// The units "Next Unit" steps through, in order. A unit on a planned route has already
    /// been told what to do: it has moved as far as it can this turn and whatever movement
    /// it has left is not enough for its next step. So units still waiting for an order
    /// come first, and the ones on a route are offered only when no others are left.
    /// </summary>
    public List<Unit> UnitsToVisit(Player player)
    {
        List<Unit> movable = player.Units
            .Where(u => u.Position.X >= 0 && u.MovementPoints > 0 && !u.IsSkippedThisTurn && !u.IsAsleep)
            .ToList();
        List<Unit> waiting = movable.Where(u => !HasPlannedRoute(u)).ToList();
        return waiting.Count > 0 ? waiting : movable;
    }

    public void CancelAutomaticOrders(Unit unit)
    {
        if (AutomaticOrdersQueue.Count == 0) return;
        var keep = AutomaticOrdersQueue.Where(o => o.Unit.UnitId != unit.UnitId).ToList();
        AutomaticOrdersQueue = new Queue<AutomaticOrder>(keep);
    }
    private void MoveOrbitingSatellite(OrbitingSatellite satellite, Player player)
    {
        // Remove from current tile
        var currentTile = Map.GetTile(satellite.Position);
        currentTile.Units.Remove(satellite);

        // Get next position based on orbit type
        var nextPos = satellite.GetNextOrbitPosition(Map);
        // Move satellite to new position
        satellite.Position = nextPos;
        var newTile = Map.GetTile(nextPos);
        newTile.Units.Add(satellite);

        // Update vision for the player
        player.UpdateVision(Map);

        // Add delay for visual tracking (if needed in MainWindow)
        System.Threading.Thread.Sleep(100);
    }

    private void MoveASATSatellite(ASATSatellite satellite, Player player)
    {
        var currentTile = Map.GetTile(satellite.Position);
        currentTile.Units.Remove(satellite);
        var nextPos = satellite.GetNextOrbitPosition(Map);
        satellite.Position = nextPos;
        Map.GetTile(nextPos).Units.Add(satellite);
        player.UpdateVision(Map);
    }

    private void CheckASATIntercepts()
    {
        var kills = new List<(ASATSatellite asat, Unit target)>();

        foreach (var attackerPlayer in Players)
        {
            foreach (var asat in attackerPlayer.Units.OfType<ASATSatellite>().Where(s => s.Position.X >= 0).ToList())
            {
                if (asat.Life <= 0) continue;
                foreach (var targetPlayer in Players)
                {
                    if (targetPlayer.PlayerId == attackerPlayer.PlayerId) continue;
                    foreach (var enemySat in targetPlayer.Units.Where(u => u is Satellite && u.Position.X >= 0).ToList())
                    {
                        if (enemySat.Life <= 0) continue;
                        int dist = Math.Abs(asat.Position.X - enemySat.Position.X) +
                                   Math.Abs(asat.Position.Y - enemySat.Position.Y);
                        if (dist <= ASATSatellite.InterceptRange)
                        {
                            kills.Add((asat, enemySat));
                            asat.Life = 0;
                            enemySat.Life = 0;
                            break;
                        }
                    }
                    if (asat.Life <= 0) break;
                }
            }
        }

        foreach (var (asat, target) in kills)
            PendingASATKills.Enqueue((asat.Position, target.Position, asat.OwnerId, target.OwnerId));

        foreach (var player in Players)
            RemoveDeadUnits(player);
    }

    private void CheckSentryUnits(Player player)
    {
        foreach (var unit in player.Units)
        {
            // Only sentry units auto-wake; sleeping units stay asleep regardless
            if (!unit.IsOnSentry) continue;

            // Stored units are off-map — GetTilesInRadius((-1,-1)) would return real
            // tiles near the origin and wake them on enemies they can't see
            if (unit.Position.X < 0 || unit.Position.Y < 0) continue;

            int visionRange = GetUnitVisionRange(unit);
            var tilesInVision = Map.GetTilesInRadius(unit.Position, visionRange);

            foreach (var tile in tilesInVision)
            {
                // A submerged submarine nobody has detected wakes no one
                var enemyUnits = tile.Units.Where(u => u.OwnerId != player.PlayerId && !IsHiddenFrom(u, player.PlayerId)).ToList();
                if (enemyUnits.Count > 0 && Map.HasLineOfSight(unit.Position, tile.Position))
                {
                    unit.WakeUp();
                    break;
                }
            }
        }
    }

    // Delegates to the canonical vision table in Player so sentry wake-ups and
    // fog of war can never disagree about what a unit can see.
    private int GetUnitVisionRange(Unit unit) => Player.GetUnitVisionRange(unit);

    private void ProcessUnitOrders(Unit unit)
    {
        if (unit.CurrentOrders.Type == OrderType.Patrol &&
            unit.CurrentOrders.PatrolWaypoints.Count > 0)
        {
            ProcessPatrolOrder(unit);
        }
        else if (unit is Bomber bomber &&
                 unit.CurrentOrders.Type == OrderType.BombingRun)
        {
            // Process bomber movement along flight path
        }
    }

    private void ProcessPatrolOrder(Unit unit)
    {
        var waypoints = unit.CurrentOrders.PatrolWaypoints;

        // For aircraft at base, take off and start patrol
        if (unit is AirUnit airUnit && airUnit.HomeBaseId != -1)
        {
            Structure homeBase = null;
            foreach (var structure in Players[unit.OwnerId].Structures)
            {
                if (structure.StructureId == airUnit.HomeBaseId)
                {
                    homeBase = structure;
                    break;
                }
            }

            if (homeBase != null)
            {
                if (homeBase is Base baseStructure)
                {
                    baseStructure.Airport.Remove(airUnit);
                }
                else if (homeBase is City city)
                {
                    city.Airport.Remove(airUnit);
                }

                var adjacentPos = FindAdjacentEmptyTile(homeBase.Position);
                if (adjacentPos.X != -1)
                {
                    airUnit.Position = adjacentPos;
                    airUnit.HomeBaseId = -1;
                    airUnit.Fuel = airUnit.MaxFuel;

                    var tile = Map.GetTile(adjacentPos);
                    tile.Units.Add(airUnit);

                    return;
                }
            }
        }

        // Check if unit is at base position and should land
        if (unit is AirUnit patrolAircraft && patrolAircraft.HomeBaseId == -1)
        {
            // Check if current position is a base
            var currentTile = Map.GetTile(unit.Position);
            if (currentTile.Structure != null &&
                currentTile.Structure.OwnerId == unit.OwnerId &&
                (currentTile.Structure is Base || currentTile.Structure is City))
            {
                // We're at a base - check if this is the patrol start base
                if (currentTile.Structure.Position.Equals(waypoints[0]))
                {
                    // Land and refuel
                    if (currentTile.Structure is Base baseStructure &&
                        baseStructure.Airport.Count < Base.MAX_AIRPORT_CAPACITY)
                    {
                        currentTile.Units.Remove(patrolAircraft);

                        baseStructure.Airport.Add(patrolAircraft);
                        patrolAircraft.HomeBaseId = baseStructure.StructureId;
                        patrolAircraft.Fuel = patrolAircraft.MaxFuel;

                        // Next turn will take off and restart patrol
                        return;
                    }
                    else if (currentTile.Structure is City cityStructure &&
                             cityStructure.Airport.Count < City.MAX_AIRPORT_CAPACITY)
                    {
                        currentTile.Units.Remove(patrolAircraft);

                        cityStructure.Airport.Add(patrolAircraft);
                        patrolAircraft.HomeBaseId = cityStructure.StructureId;
                        patrolAircraft.Fuel = patrolAircraft.MaxFuel;

                        return;
                    }
                }
            }
        }

        // Find current position in patrol route
        int currentIndex = -1;
        int closestDistance = int.MaxValue;

        for (int i = 0; i < waypoints.Count; i++)
        {
            int distance = Math.Abs(unit.Position.X - waypoints[i].X) +
                          Math.Abs(unit.Position.Y - waypoints[i].Y);

            if (distance == 0)
            {
                currentIndex = i;
                break;
            }
            else if (distance < closestDistance)
            {
                closestDistance = distance;
                currentIndex = i;
            }
        }

        // Determine next waypoint in sequence
        int nextIndex = currentIndex + 1;

        // If at the end of the patrol route, loop back to start
        if (nextIndex >= waypoints.Count)
        {
            nextIndex = 0;
        }

        TilePosition nextWaypoint = waypoints[nextIndex];

        // Check for enemies in vision range before moving
        if (HasEnemyInVision(unit, Players[unit.OwnerId]))
        {
            unit.WakeUp();
            unit.CurrentOrders.Type = OrderType.None;
            unit.CurrentOrders.PatrolWaypoints.Clear();
            return;
        }

        // Calculate path to next waypoint
        var path = Map.FindPath(unit.Position, nextWaypoint, unit);

        if (path.Count > 1)
        {
            double movementLeft = unit.MovementPoints;
            int stepIndex = 1;

            while (stepIndex < path.Count && movementLeft >= 0.5)
            {
                var nextTile = Map.GetTile(path[stepIndex]);
                double cost = nextTile.GetMovementCost(unit);

                if (cost <= movementLeft && nextTile.CanUnitEnter(unit))
                {
                    var oldTile = Map.GetTile(unit.Position);
                    oldTile.Units.Remove(unit);

                    unit.Position = path[stepIndex];
                    movementLeft -= cost;

                    nextTile.Units.Add(unit);

                    // After moving, check if we landed on base
                    if (unit is AirUnit movedAircraft && movedAircraft.HomeBaseId == -1)
                    {
                        var movedTile = Map.GetTile(unit.Position);
                        if (movedTile.Structure != null &&
                            movedTile.Structure.OwnerId == unit.OwnerId &&
                            movedTile.Structure.Position.Equals(waypoints[0]))
                        {
                            // Landed on base - will land next iteration
                            unit.MovementPoints = movementLeft;
                            return;
                        }
                    }

                    // Check for enemies after moving
                    if (HasEnemyInVision(unit, Players[unit.OwnerId]))
                    {
                        unit.WakeUp();
                        unit.CurrentOrders.Type = OrderType.None;
                        unit.CurrentOrders.PatrolWaypoints.Clear();
                        break;
                    }

                    stepIndex++;
                }
                else
                {
                    break;
                }
            }

            unit.MovementPoints = movementLeft;
        }
    }

    private void ProcessProduction(Base baseStructure, Player player)
    {
        // Repairs must tick even when nothing is being built
        ProcessRepairs(baseStructure);

        if (baseStructure.ProductionQueue.Count == 0 || player.InDeficit)   // nothing is built while upkeep goes unpaid
            return;

        var currentOrder = baseStructure.ProductionQueue.Peek();
        baseStructure.CurrentProductionProgress += baseStructure.ProductionPointsPerTurn * (1 + baseStructure.ProductionBonus);

        if (baseStructure.CurrentProductionProgress >= currentOrder.TotalCost)
        {
            // Production complete - resources were already paid when queued
            var unit = CreateUnit(currentOrder.UnitType, baseStructure.Position, player.PlayerId);
            unit.HomeStructureId = baseStructure.StructureId;
            player.Units.Add(unit);

            // Handle satellite orbit type registration and message
            if (currentOrder is SatelliteProductionOrder satOrder && unit is OrbitingSatellite orbitSat)
            {
                orbitSat.Orbit = satOrder.OrbitType;
                player.RegisterOrbitingSatellite(satOrder.OrbitType);

                string orbitName = satOrder.OrbitType switch
                {
                    OrbitType.Horizontal => "Horizontal",
                    OrbitType.Vertical => "Vertical",
                    OrbitType.RightDiagonal => "Right Diagonal",
                    OrbitType.LeftDiagonal => "Left Diagonal",
                    _ => "Unknown"
                };
                ProductionMessages.Enqueue($"🛰️ Orbiting Satellite launched! ({orbitName} orbit)");
            }
            else if (unit is GeosynchronousSatellite geosyncSat)
            {
                // Set to invalid position so it's not rendered yet
                geosyncSat.Position = new TilePosition(-1, -1);
            }
            else if (unit is ASATSatellite)
            {
                ProductionMessages.Enqueue($"🛰️ ASAT Satellite launched into polar orbit!");
            }

            // Place unit in appropriate storage (check capacity)
            bool placed = false;

            // Orbiting satellites auto-deploy adjacent to base
            if (unit is OrbitingSatellite orbitingSat)
            {
                var adjacentPos = FindAdjacentEmptyTile(baseStructure.Position);
                if (adjacentPos.X != -1)
                {
                    orbitingSat.Position = adjacentPos;
                    var tile = Map.GetTile(adjacentPos);
                    tile.Units.Add(orbitingSat);
                    placed = true;
                }
            }
            else if (unit is ASATSatellite asatNew)
            {
                var adjacentPos = FindAdjacentEmptyTile(baseStructure.Position);
                if (adjacentPos.X != -1)
                {
                    asatNew.Position = adjacentPos;
                    Map.GetTile(adjacentPos).Units.Add(asatNew);
                    placed = true;
                }
            }
            // Geosync satellites need user to select location
            else if (unit is GeosynchronousSatellite)
            {
                // DO NOT PLACE ON MAP - user will select location
                // Position already set to (-1, -1)
                placed = true;
            }
            else if (unit is AirUnit airUnit)
            {
                if (baseStructure.Airport.Count < Base.MAX_AIRPORT_CAPACITY)
                {
                    baseStructure.Airport.Add(airUnit);
                    airUnit.HomeBaseId = baseStructure.StructureId;
                    placed = true;
                }
            }
            else if (unit is SeaUnit seaUnit)
            {
                if (baseStructure.Shipyard.Count < Base.MAX_SHIPYARD_CAPACITY)
                {
                    baseStructure.Shipyard.Add(seaUnit);
                    placed = true;
                }
            }
            else if (unit is Tank || unit is Artillery || unit is AntiAircraft)
            {
                baseStructure.MotorPool.Add(unit);
                placed = true;
            }
            else if (unit is Army || unit is Sapper || unit is Spy || unit is Miner)
            {
                if (baseStructure.Barracks.Count < Base.MAX_BARRACKS_CAPACITY)
                {
                    baseStructure.Barracks.Add(unit as LandUnit);
                    placed = true;
                }
            }

            // Mark storage units as off-map so they can't be accidentally moved
            if (placed && !(unit is OrbitingSatellite) && !(unit is ASATSatellite))
                unit.Position = new TilePosition(-1, -1);

            // If couldn't place in storage, put on adjacent tile
            if (!placed)
            {
                var adjacentPos = FindAdjacentEmptyTile(baseStructure.Position, unit);
                if (adjacentPos.X != -1)
                {
                    unit.Position = adjacentPos;
                    var tile = Map.GetTile(adjacentPos);
                    tile.Units.Add(unit);
                }
                else
                {
                    // No space at all - unit is lost
                    player.Units.Remove(unit);
                    if (unit is OrbitingSatellite lostSat)
                        player.UnregisterOrbitingSatellite(lostSat.Orbit); // free the orbit slot again
                    ProductionMessages.Enqueue($"⚠️ {currentOrder.DisplayName} at {baseStructure.GetName()} was lost — storage full and no open adjacent tile!");
                }
            }

            // Remove from queue; what was produced beyond the cost goes to the next item
            baseStructure.ProductionQueue.Dequeue();
            baseStructure.CurrentProductionProgress =
                LeftoverProduction(baseStructure.CurrentProductionProgress, currentOrder, baseStructure.ProductionQueue.Count);
        }
    }

    private void ProcessProduction(City city, Player player)
    {
        // Repairs must tick even when nothing is being built
        ProcessRepairs(city);

        if (city.ProductionQueue.Count == 0 || player.InDeficit)   // nothing is built while upkeep goes unpaid
            return;

        var currentOrder = city.ProductionQueue.Peek();
        city.CurrentProductionProgress += city.ProductionPointsPerTurn * (1 + city.ProductionBonus);

        if (city.CurrentProductionProgress >= currentOrder.TotalCost)
        {
            // Production complete - resources were already paid when queued
            var unit = CreateUnit(currentOrder.UnitType, city.Position, player.PlayerId);
            unit.HomeStructureId = city.StructureId;
            player.Units.Add(unit);

            // Handle satellite orbit type registration and message
            if (currentOrder is SatelliteProductionOrder satOrder && unit is OrbitingSatellite orbitSat)
            {
                orbitSat.Orbit = satOrder.OrbitType;
                player.RegisterOrbitingSatellite(satOrder.OrbitType);

                string orbitName = satOrder.OrbitType switch
                {
                    OrbitType.Horizontal => "Horizontal",
                    OrbitType.Vertical => "Vertical",
                    OrbitType.RightDiagonal => "Right Diagonal",
                    OrbitType.LeftDiagonal => "Left Diagonal",
                    _ => "Unknown"
                };
                ProductionMessages.Enqueue($"🛰️ Orbiting Satellite launched! ({orbitName} orbit)");
            }
            else if (unit is GeosynchronousSatellite geosyncSat)
            {
                // Set to invalid position so it's not rendered yet
                geosyncSat.Position = new TilePosition(-1, -1);
            }
            else if (unit is ASATSatellite)
            {
                ProductionMessages.Enqueue($"🛰️ ASAT Satellite launched into polar orbit!");
            }

            // Place unit in appropriate storage (check capacity)
            bool placed = false;

            // Orbiting satellites auto-deploy adjacent to city
            if (unit is OrbitingSatellite orbitingSat)
            {
                var adjacentPos = FindAdjacentEmptyTile(city.Position);
                if (adjacentPos.X != -1)
                {
                    orbitingSat.Position = adjacentPos;
                    var tile = Map.GetTile(adjacentPos);
                    tile.Units.Add(orbitingSat);
                    placed = true;
                }
            }
            else if (unit is ASATSatellite asatNew)
            {
                var adjacentPos = FindAdjacentEmptyTile(city.Position);
                if (adjacentPos.X != -1)
                {
                    asatNew.Position = adjacentPos;
                    Map.GetTile(adjacentPos).Units.Add(asatNew);
                    placed = true;
                }
            }
            // Geosync satellites need user to select location
            else if (unit is GeosynchronousSatellite)
            {
                // DO NOT PLACE ON MAP - user will select location
                // Position already set to (-1, -1)
                placed = true;
            }
            else if (unit is AirUnit airUnit)
            {
                if (city.Airport.Count < City.MAX_AIRPORT_CAPACITY)
                {
                    city.Airport.Add(airUnit);
                    airUnit.HomeBaseId = city.StructureId;
                    placed = true;
                }
            }
            else if (unit is Tank || unit is Artillery || unit is AntiAircraft)
            {
                city.MotorPool.Add(unit);
                placed = true;
            }
            else if (unit is Army || unit is Sapper || unit is Spy || unit is Miner)
            {
                if (city.Barracks.Count < City.MAX_BARRACKS_CAPACITY)
                {
                    city.Barracks.Add(unit as LandUnit);
                    placed = true;
                }
            }

            // Mark storage units as off-map so they can't be accidentally moved
            if (placed && !(unit is OrbitingSatellite) && !(unit is ASATSatellite))
                unit.Position = new TilePosition(-1, -1);

            // If couldn't place in storage, put on adjacent tile
            if (!placed)
            {
                var adjacentPos = FindAdjacentEmptyTile(city.Position, unit);
                if (adjacentPos.X != -1)
                {
                    unit.Position = adjacentPos;
                    var tile = Map.GetTile(adjacentPos);
                    tile.Units.Add(unit);
                }
                else
                {
                    // No space at all - unit is lost
                    player.Units.Remove(unit);
                    if (unit is OrbitingSatellite lostSat)
                        player.UnregisterOrbitingSatellite(lostSat.Orbit); // free the orbit slot again
                    ProductionMessages.Enqueue($"⚠️ {currentOrder.DisplayName} at {city.GetName()} was lost — storage full and no open adjacent tile!");
                }
            }

            // Remove from queue; what was produced beyond the cost goes to the next item
            city.ProductionQueue.Dequeue();
            city.CurrentProductionProgress =
                LeftoverProduction(city.CurrentProductionProgress, currentOrder, city.ProductionQueue.Count);
        }
    }

    /// <summary>
    /// The production points left over when an item completes. They used to be thrown
    /// away: a city making 8 a turn spends 24 on a 20-point Army, and the extra 4 was lost
    /// every time. They now count toward the next item in the queue. With nothing queued
    /// there is nothing to put them toward, so they are dropped rather than banked.
    /// </summary>
    private static double LeftoverProduction(double progress, UnitProductionOrder completed, int stillQueued) =>
        stillQueued > 0 ? Math.Max(0, progress - completed.TotalCost) : 0;

    private void ProcessRepairs(Base baseStructure)
    {
        var completedRepairs = new List<Unit>();

        foreach (var kvp in baseStructure.UnitsBeingRepaired.ToList())
        {
            var unit = kvp.Key;
            if (unit.IsUnpaid) continue;   // no repairs for a unit that is not being paid for
            var turnsRemaining = kvp.Value - 1;

            if (turnsRemaining <= 0)
            {
                // Repair complete
                unit.Life = unit.MaxLife;
                completedRepairs.Add(unit);
            }
            else
            {
                baseStructure.UnitsBeingRepaired[unit] = turnsRemaining;
            }
        }

        foreach (var unit in completedRepairs)
        {
            baseStructure.UnitsBeingRepaired.Remove(unit);
        }
    }

    private void ProcessRepairs(City city)
    {
        var completedRepairs = new List<Unit>();

        foreach (var kvp in city.UnitsBeingRepaired.ToList())
        {
            var unit = kvp.Key;
            if (unit.IsUnpaid) continue;   // no repairs for a unit that is not being paid for
            var turnsRemaining = kvp.Value - 1;

            if (turnsRemaining <= 0)
            {
                // Repair complete
                unit.Life = unit.MaxLife;
                completedRepairs.Add(unit);
            }
            else
            {
                city.UnitsBeingRepaired[unit] = turnsRemaining;
            }
        }

        foreach (var unit in completedRepairs)
        {
            city.UnitsBeingRepaired.Remove(unit);
        }
    }

    public TilePosition FindAdjacentEmptyTile(TilePosition centerPos, Unit unitToPlace = null)
    {
        int[] dx = { -1, 0, 1, 0, -1, 1, -1, 1 };
        int[] dy = { 0, 1, 0, -1, -1, -1, 1, 1 };

        for (int i = 0; i < 8; i++)
        {
            var pos = new TilePosition(centerPos.X + dx[i], centerPos.Y + dy[i]);

            if (Map.IsValidPosition(pos))
            {
                var tile = Map.GetTile(pos);

                if (tile.Units.Count == 0 && tile.Structure == null &&
                    (unitToPlace == null || tile.CanUnitEnter(unitToPlace)))
                {
                    return pos;
                }
            }
        }

        return new TilePosition(-1, -1);
    }

    // The one allocator for unit ids. Every unit created outside CreateUnit (starting
    // forces, conscripts, miners built at a mine, debug spawns) must take its id from
    // here: automatic orders are keyed on UnitId, so units left at the default 0
    // cancelled each other's waypoints.
    public int NextUnitId() => nextUnitId++;

    // ───────────────────────── Submarines ─────────────────────────

    /// <summary>How close an enemy destroyer must be to hear a submerged submarine.</summary>
    public const int SonarRange = 2;

    /// <summary>
    /// Takes a submarine under. It needs air left: a boat that has just been forced up
    /// cannot go straight back down, it has to begin a round on the surface first.
    /// </summary>
    public bool Submerge(Submarine submarine, out string reason)
    {
        reason = null;
        if (submarine.IsSubmerged) return true;
        if (submarine.Position.X < 0 || submarine.CarriedBy != null) reason = "A submarine in port cannot submerge.";
        else if (submarine.AirLeft <= 0) reason = "No air left. The submarine must begin a round on the surface before it can dive again.";
        if (reason != null) return false;
        submarine.IsSubmerged = true;
        return true;
    }

    public void Surface(Submarine submarine) => submarine.IsSubmerged = false;

    // Once a round, before movement is restored.
    private void TickSubmarine(Submarine submarine, Player owner)
    {
        bool atSea = submarine.Position.X >= 0 && Map.GetTile(submarine.Position).Units.Contains(submarine);
        if (!atSea)
        {
            submarine.IsSubmerged = false;          // in a shipyard
            submarine.AirLeft = Submarine.MaxAir;
            return;
        }
        if (!submarine.IsSubmerged)
        {
            submarine.AirLeft = Submarine.MaxAir;   // a round begun on the surface refills the air
            return;
        }
        submarine.AirLeft--;
        if (submarine.AirLeft <= 0)
        {
            submarine.AirLeft = 0;
            submarine.IsSubmerged = false;
            if (!owner.IsAI)
                ProductionMessages.Enqueue($"⚠ Submarine at ({submarine.Position.X},{submarine.Position.Y}) is out of air and has surfaced.");
        }
    }

    /// <summary>
    /// Whether a player knows where a submerged enemy submarine is: one of their units or
    /// structures is next to it, or one of their destroyers is within sonar range.
    /// </summary>
    public bool IsSubmarineDetected(Submarine submarine, int viewerId)
    {
        Player viewer = Players.FirstOrDefault(p => p.PlayerId == viewerId);
        if (viewer == null) return false;

        int Distance(TilePosition other) =>
            Math.Max(Math.Abs(other.X - submarine.Position.X), Math.Abs(other.Y - submarine.Position.Y));

        foreach (Unit unit in viewer.Units)
        {
            if (unit.Position.X < 0 || unit is Satellite) continue;
            int distance = Distance(unit.Position);
            if (distance > SonarRange) continue;
            if (!Map.GetTile(unit.Position).Units.Contains(unit)) continue;   // stored, not on the map
            if (distance <= 1 || unit is Destroyer) return true;
        }
        foreach (Structure structure in viewer.Structures)
            if (!(structure is Mine) && Distance(structure.Position) <= 1) return true;
        return false;
    }

    /// <summary>
    /// True for an enemy unit this player must not be shown and whose presence their units
    /// must not act on: a submerged submarine they have not detected. Every place that
    /// looks for enemy units on a tile on behalf of a player asks this.
    /// </summary>
    public bool IsHiddenFrom(Unit unit, int viewerId) =>
        unit.OwnerId != viewerId && unit is Submarine { IsSubmerged: true } submarine && !IsSubmarineDetected(submarine, viewerId);

    // ───────────────────────── Who may attack whom ─────────────────────────

    /// <summary>
    /// Whether one unit may attack another at all, apart from range and movement. The
    /// player's attack, the odds card, the AI and a bomber's strike all ask this, so the
    /// rule cannot differ between them.
    /// </summary>
    public bool CanAttack(Unit attacker, Unit defender, out string reason)
    {
        reason = null;
        if (attacker.Attack <= 0)
            reason = $"{attacker.GetName()} is unarmed and cannot attack.";
        else if (defender is Satellite)
            reason = "Satellites can only be destroyed by an ASAT.";
        else if (defender is Submarine { IsSubmerged: true } && !(attacker is SeaUnit))
            reason = "Only ships can attack a submerged submarine.";
        else if (attacker is Submarine && !(defender is SeaUnit))
            reason = "A submarine's torpedoes only work against ships.";
        return reason == null;
    }

    /// <summary>Whether a unit may attack a base, city or mine at all.</summary>
    public bool CanAttackStructure(Unit attacker, out string reason)
    {
        reason = null;
        if (attacker.Attack <= 0)
            reason = $"{attacker.GetName()} is unarmed and cannot attack.";
        else if (attacker is Submarine)
            reason = "A submarine's torpedoes only work against ships.";
        return reason == null;
    }

    // Toughness as it counts in a fight: a patrol boat caught in open ocean is easier to sink.
    private double FightingToughness(Unit unit, TilePosition at)
    {
        Tile tile = Map.GetTile(at);
        if (unit is PatrolBoat && tile != null && tile.Terrain == TerrainType.Ocean)
            return unit.Defense * PatrolBoat.DeepWaterToughness;
        return unit.Defense;
    }

    /// <summary>
    /// The next unit and structure ids to hand out. Only a saved game reads or sets these:
    /// a loaded game must carry on numbering where the saved one stopped, or a new unit
    /// would share an id with an old one.
    /// </summary>
    internal (int NextUnit, int NextStructure) IdCounters
    {
        get => (nextUnitId, nextStructureId);
        set => (nextUnitId, nextStructureId) = value;
    }

    private Unit CreateUnit(Type unitType, TilePosition position, int ownerId)
    {
        var unit = (Unit)Activator.CreateInstance(unitType);
        unit.UnitId = NextUnitId();
        unit.Position = position;
        unit.OwnerId = ownerId;
        ApplyMilitaryUpgrades(unit, ownerId);
        return unit;
    }

    // Apply the owner's Military upgrades (extra HP) to a newly created unit.
    public void ApplyMilitaryUpgrades(Unit unit, int ownerId)
    {
        var owner = Players.FirstOrDefault(p => p.PlayerId == ownerId);
        if (owner == null) return;
        if (unit is Army && owner.ArmyHealthBonus > 0)
        {
            unit.MaxLife += owner.ArmyHealthBonus;
            unit.Life = unit.MaxLife;
        }
        else if (unit is Tank && owner.TankHealthBonus > 0)
        {
            unit.MaxLife += owner.TankHealthBonus;
            unit.Life = unit.MaxLife;
        }
    }

    public Structure CreateStructure(Type structureType, TilePosition position, int ownerId)
    {
        var structure = (Structure)Activator.CreateInstance(structureType);
        structure.StructureId = nextStructureId++;
        structure.Position = position;
        structure.OwnerId = ownerId;

        var owner = Players.FirstOrDefault(p => p.PlayerId == ownerId);

        if (structureType == typeof(City))
        {
            // Cities get a commander-themed name
            if (owner != null)
                structure.CustomName = EmpireGame.Services.CommanderCityNames.NextCityName(owner);
        }
        else if (structureType == typeof(Base))
        {
            // Bases: "Base (X,Y), <nearest city> Command"
            structure.CustomName = GenerateBaseName(position);
        }

        return structure;
    }

    /// <summary>
    /// Generates a base name from its map coordinates and the nearest city on the map.
    /// Format: "Base (X,Y), <city> Command"
    /// </summary>
    public string GenerateBaseName(TilePosition position)
    {
        string nearestCityName = null;
        int bestDist = int.MaxValue;

        foreach (var player in Players)
            foreach (var s in player.Structures)
                if (s is City city && !string.IsNullOrWhiteSpace(city.CustomName))
                {
                    int d = Math.Abs(s.Position.X - position.X) + Math.Abs(s.Position.Y - position.Y);
                    if (d < bestDist) { bestDist = d; nearestCityName = city.CustomName; }
                }

        // Also check unowned cities on the map
        for (int x = 0; x < Map.Width; x++)
            for (int y = 0; y < Map.Height; y++)
            {
                var tile = Map.GetTile(new TilePosition(x, y));
                if (tile.Structure is City c && !string.IsNullOrWhiteSpace(c.CustomName))
                {
                    int d = Math.Abs(x - position.X) + Math.Abs(y - position.Y);
                    if (d < bestDist) { bestDist = d; nearestCityName = c.CustomName; }
                }
            }

        string cityPart = nearestCityName != null ? $", {nearestCityName} Command" : "";
        return $"Base ({position.X},{position.Y}){cityPart}";
    }

    public void RevealEntireMap()
    {
        HasSurrendered = true;

        foreach (var player in Players)
        {
            for (int x = 0; x < Map.Width; x++)
            {
                for (int y = 0; y < Map.Height; y++)
                {
                    var pos = new TilePosition(x, y);
                    player.FogOfWar[pos] = VisibilityLevel.Visible;
                }
            }
        }
    }

    public async Task<(bool shouldContinue, bool enemySpotted)> ProcessAutomaticOrder(AutomaticOrder order, Action<Unit> updateVisionCallback, Func<Task> renderCallback)
    {
        bool enemySpotted = false;

        if (order.Unit.Life <= 0)
        {
            return (false, false);
        }

        var owner = Players.FirstOrDefault(p => p.PlayerId == order.Unit.OwnerId);
        if (owner == null)
            return (false, false);

        // A unit that has since been parked/landed/stored is off the map — its
        // order is void. Map.GetTile returns null for (-1,-1), so this must come
        // before any tile access.
        var unitTile = Map.GetTile(order.Unit.Position);
        if (unitTile == null || !unitTile.Units.Contains(order.Unit))
            return (false, false);

        // Handle patrol orders differently
        if (order.OrderType == AutomaticOrderType.Patrol)
        {
            return await ProcessPatrolOrder(order, owner, updateVisionCallback, renderCallback);
        }

        // Handle bombing run orders
        if (order.OrderType == AutomaticOrderType.BombingRun)
        {
            return await ProcessBombingRunOrder(order, owner, updateVisionCallback, renderCallback);
        }

        // Regular movement orders (ReturnToBase, etc.)

        // Already at the destination (e.g. RTB issued while sitting on the base tile):
        // a one-tile path would never enter the move loop, so land here and finish.
        if (order.Unit.Position.Equals(order.Destination))
        {
            if (order.OrderType == AutomaticOrderType.ReturnToBase)
                HandleAircraftLanding(order.Unit);
            return (false, false);
        }

        if (order.CurrentPath.Count == 0 || order.PathIndex >= order.CurrentPath.Count)
        {
            order.CurrentPath = Map.FindPath(order.Unit.Position, order.Destination, order.Unit);
            order.PathIndex = 1;

            if (order.CurrentPath.Count == 0)
            {
                return (false, false);
            }
        }

        while (order.PathIndex < order.CurrentPath.Count && order.Unit.MovementPoints >= 0.5)
        {
            var nextTile = Map.GetTile(order.CurrentPath[order.PathIndex]);
            double cost = nextTile.GetMovementCost(order.Unit);

            // A path kept from before can lead over ground the unit may no longer enter (a
            // route saved when vehicles could climb mountains). No waiting will ever afford
            // it: forget the path, and the next pass plans another way round.
            if (cost == double.MaxValue)
            {
                order.CurrentPath.Clear();
                order.PathIndex = 0;
                return (true, false);
            }

            if (cost <= order.Unit.MovementPoints)
            {
                // The path is cached across turns and ignores units, so an enemy may have
                // moved onto the next tile (or it may hold a standing enemy structure).
                // Stepping there put both sides on one tile with no combat: halt and hand
                // the unit back to the player instead. Aircraft are exempt: they overfly
                // ground units, and one returning to base on low fuel must not be stopped.
                bool enemyAhead = !(order.Unit is AirUnit) && (nextTile.Units.Any(u => u.OwnerId != order.Unit.OwnerId && !(u is Satellite))
                    || (nextTile.Structure != null && nextTile.Structure.OwnerId != order.Unit.OwnerId
                        && nextTile.Structure.Life > 0 && !order.Unit.CanEnterEnemyStructure(nextTile)));
                if (enemyAhead)
                {
                    order.Unit.WakeUp();
                    return (false, true);
                }

                bool isDestination = order.CurrentPath[order.PathIndex].Equals(order.Destination);
                bool occupied = TileIsFullFor(order.Unit, nextTile);

                if (occupied)
                {
                    order.PathIndex = order.CurrentPath.Count;
                    break;
                }

                // In ProcessAutomaticOrder, after moving the unit:
                var oldTile = Map.GetTile(order.Unit.Position);
                oldTile.Units.Remove(order.Unit);

                order.Unit.Position = order.CurrentPath[order.PathIndex];
                nextTile.Units.Add(order.Unit);

                // NEW: Claim tile ownership
                nextTile.OwnerId = order.Unit.OwnerId;

                order.Unit.MovementPoints -= cost;
                order.PathIndex++;

                updateVisionCallback?.Invoke(order.Unit);

                if (renderCallback != null)
                {
                    await renderCallback();
                }

                if (HasEnemyInVision(order.Unit, owner))
                {
                    enemySpotted = true;
                    order.Unit.WakeUp();
                    return (false, enemySpotted);
                }

                if (order.Unit.Position.Equals(order.Destination))
                {
                    if (order.OrderType == AutomaticOrderType.ReturnToBase)
                    {
                        HandleAircraftLanding(order.Unit);
                    }
                    return (false, enemySpotted);
                }
            }
            else
            {
                break;
            }
        }

        return (true, enemySpotted);
    }

    private async Task<(bool shouldContinue, bool enemySpotted)> ProcessPatrolOrder(AutomaticOrder order, Player owner, Action<Unit> updateVisionCallback, Func<Task> renderCallback)
    {
        bool enemySpotted = false;

        if (order.PatrolWaypoints.Count == 0)
            return (false, false);

        // An aircraft does not fly its patrol until the tanks are dry. When it has only
        // enough fuel left to reach the nearest base or city with a round to spare, it
        // goes there, refuels, and picks the patrol up again.
        if (order.Unit is AirUnit thirsty && !order.RefuelDetour)
        {
            Structure haven = NearestRefuelPoint(thirsty, owner);
            if (haven != null)
            {
                int distance = Math.Max(Math.Abs(thirsty.Position.X - haven.Position.X), Math.Abs(thirsty.Position.Y - haven.Position.Y));
                int roundsHome = (int)Math.Ceiling(distance / thirsty.MaxMovementPoints);
                if (distance > 0 && thirsty.Fuel <= roundsHome + 1)
                {
                    order.RefuelDetour = true;
                    order.CurrentPath = Map.FindPath(thirsty.Position, haven.Position, thirsty);
                    order.PathIndex = 1;
                    if (!owner.IsAI)
                        ProductionMessages.Enqueue($"⛽ {thirsty.GetName()} on patrol is low on fuel and is making for {haven.GetName()} to refuel.");
                }
            }
        }

        // Main movement loop - continue until out of movement points
        while (order.Unit.MovementPoints >= 0.5)
        {
            // Recalculate path if needed
            if (order.CurrentPath.Count == 0 || order.PathIndex >= order.CurrentPath.Count)
            {
                TilePosition nextWaypoint = order.PatrolWaypoints[order.CurrentWaypointIndex];

                order.CurrentPath = Map.FindPath(order.Unit.Position, nextWaypoint, order.Unit);
                order.PathIndex = 1;

                if (order.CurrentPath.Count == 0)
                {
                    return (false, false);
                }
            }

            // Move along current path
            bool movedThisTurn = false;
            while (order.PathIndex < order.CurrentPath.Count && order.Unit.MovementPoints >= 0.5)
            {
                var nextTile = Map.GetTile(order.CurrentPath[order.PathIndex]);
                double cost = nextTile.GetMovementCost(order.Unit);

                if (cost <= order.Unit.MovementPoints)
                {
                    bool occupied = TileIsFullFor(order.Unit, nextTile);

                    if (occupied)
                    {
                        order.PathIndex = order.CurrentPath.Count;
                        return (true, false);
                    }

                    // In ProcessAutomaticOrder, after moving the unit:
                    var oldTile = Map.GetTile(order.Unit.Position);
                    oldTile.Units.Remove(order.Unit);

                    order.Unit.Position = order.CurrentPath[order.PathIndex];
                    nextTile.Units.Add(order.Unit);

                    // NEW: Claim tile ownership
                    nextTile.OwnerId = order.Unit.OwnerId;

                    order.Unit.MovementPoints -= cost;
                    order.PathIndex++;
                    movedThisTurn = true;

                    updateVisionCallback?.Invoke(order.Unit);

                    if (renderCallback != null)
                    {
                        await renderCallback();
                    }

                    // An aircraft making for fuel does not stop to report a sighting
                    if (!order.RefuelDetour && HasEnemyInVision(order.Unit, owner))
                    {
                        enemySpotted = true;
                        order.Unit.WakeUp();
                        return (false, enemySpotted);
                    }

                    // The end of a refuelling detour
                    if (order.RefuelDetour && order.PathIndex >= order.CurrentPath.Count)
                    {
                        order.RefuelDetour = false;
                        Tile havenTile = Map.GetTile(order.Unit.Position);
                        if (order.Unit is AirUnit refuelling && havenTile.Structure != null && havenTile.Structure.OwnerId == refuelling.OwnerId
                            && (havenTile.Structure is Base || havenTile.Structure is City))
                            HandleAircraftPatrolRefuel(refuelling, havenTile.Structure);
                        order.CurrentPath.Clear();
                        order.PathIndex = 0;
                        break;
                    }

                    // Check if we've reached the current waypoint
                    TilePosition currentWaypoint = order.PatrolWaypoints[order.CurrentWaypointIndex];
                    if (order.Unit.Position.Equals(currentWaypoint))
                    {
                        // SPECIAL HANDLING FOR AIRCRAFT AT BASE
                        if (order.Unit is AirUnit airUnit)
                        {
                            var tile = Map.GetTile(airUnit.Position);

                            // Check if this waypoint is a base/city
                            if (tile.Structure != null &&
                                tile.Structure.OwnerId == airUnit.OwnerId &&
                                (tile.Structure is Base || tile.Structure is City))
                            {
                                // Land, refuel, and take off
                                bool landedSuccessfully = HandleAircraftPatrolRefuel(airUnit, tile.Structure);

                                if (!landedSuccessfully)
                                {
                                    // Airport full, can't continue patrol
                                    return (false, false);
                                }
                                order.RefuelDetour = false;

                                // Aircraft has been refueled and is back on the map
                                // Update the position since it was moved during land/takeoff
                            }
                        }

                        // Move to next waypoint. The route is [start, WP…, start], so after
                        // wrapping, index 0 is the tile we're standing on — skip any waypoint
                        // that equals the current position or the patrol stalls forever.
                        for (int guard = 0; guard < order.PatrolWaypoints.Count; guard++)
                        {
                            order.CurrentWaypointIndex++;
                            if (order.CurrentWaypointIndex >= order.PatrolWaypoints.Count)
                                order.CurrentWaypointIndex = 0;

                            if (!order.PatrolWaypoints[order.CurrentWaypointIndex].Equals(order.Unit.Position))
                                break;
                        }

                        order.CurrentPath.Clear();
                        order.PathIndex = 0;
                        break;
                    }
                }
                else
                {
                    return (true, false);
                }
            }

            if (!movedThisTurn)
            {
                break;
            }
        }

        return (true, enemySpotted);
    }

    // Where an aircraft can take on fuel: the nearest of its owner's bases and cities, by
    // straight flight.
    private Structure NearestRefuelPoint(AirUnit aircraft, Player owner) =>
        owner.Structures.Where(st => st is Base || st is City)
             .OrderBy(st => Math.Max(Math.Abs(st.Position.X - aircraft.Position.X), Math.Abs(st.Position.Y - aircraft.Position.Y)))
             .FirstOrDefault();

    // A patrolling aircraft that reaches one of its owner's bases or cities touches down,
    // refuels and goes straight up again. It is never put away, so it needs no room in the
    // hangar: this used to refuse when the airport was full, which ended the patrol
    // without a word and left the aircraft circling until its fuel ran out.
    private bool HandleAircraftPatrolRefuel(AirUnit airUnit, Structure structure)
    {
        airUnit.Fuel = airUnit.MaxFuel;

        // Back into the air beside the structure, when there is a free tile there
        if (airUnit.Position.Equals(structure.Position))
        {
            TilePosition beside = FindAdjacentEmptyTileForTakeoff(structure.Position);
            if (beside.X != -1)
            {
                Map.GetTile(airUnit.Position).Units.Remove(airUnit);
                airUnit.Position = beside;
                Map.GetTile(beside).Units.Add(airUnit);
            }
        }
        airUnit.HomeBaseId = -1;
        return true;
    }

    private TilePosition FindAdjacentEmptyTileForTakeoff(TilePosition centerPos)
    {
        int[] dx = { -1, 0, 1, 0, -1, 1, -1, 1 };
        int[] dy = { 0, 1, 0, -1, -1, -1, 1, 1 };

        for (int i = 0; i < 8; i++)
        {
            var pos = new TilePosition(centerPos.X + dx[i], centerPos.Y + dy[i]);

            if (Map.IsValidPosition(pos))
            {
                var tile = Map.GetTile(pos);

                // Aircraft can fly over any terrain — restricting takeoff to land tiles
                // trapped whole air wings at island and coastal bases
                if (tile.Units.Count == 0 && tile.Structure == null)
                {
                    return pos;
                }
            }
        }

        return new TilePosition(-1, -1);
    }

    // Automatic order processing methods continue below...
    // (Include all the patrol and automatic order methods from your original file)

    private bool HasEnemyInVision(Unit unit, Player owner)
    {
        int visionRange = GetUnitVisionRange(unit);
        var tilesInVision = Map.GetTilesInRadius(unit.Position, visionRange);

        foreach (var tile in tilesInVision)
        {
            // Check if tile is visible and has line of sight
            if (owner.FogOfWar.ContainsKey(tile.Position) &&
                owner.FogOfWar[tile.Position] == VisibilityLevel.Visible &&
                Map.HasLineOfSight(unit.Position, tile.Position))
            {
                // Check for enemy units
                foreach (var otherUnit in tile.Units)
                {
                    if (otherUnit.OwnerId != owner.PlayerId)
                    {
                        return true;
                    }
                }

                // Check for enemy structures
                if (tile.Structure != null && tile.Structure.OwnerId != owner.PlayerId)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private async Task<(bool shouldContinue, bool enemySpotted)> ProcessBombingRunOrder(
        AutomaticOrder order, Player owner, Action<Unit> updateVisionCallback, Func<Task> renderCallback)
    {
        if (!(order.Unit is Bomber bomber))
            return (false, false);

        // Fuel burns once per TURN (AirUnit.ConsumeFuel), and each turn the bomber flies
        // MaxMovementPoints tiles — so range in tiles is fuel-turns × tiles-per-turn.
        // Without a tanker only half the fuel is available for the outbound leg.
        int effectiveRange = Bomber.EffectiveRangeTiles(bomber, order.HasTanker);

        // A tanker keeps the formation topped up. It used to do nothing but lengthen the
        // permitted range, so a bomber sent past half its fuel with one still ran dry.
        if (order.HasTanker && (order.TankerUnit == null || order.TankerUnit.Life > 0))
        {
            bomber.Fuel = bomber.MaxFuel;
            foreach (var escort in order.Escorts.OfType<AirUnit>().Where(e => e.Life > 0))
                escort.Fuel = escort.MaxFuel;
        }

        // Build path on first call
        if (order.CurrentPath.Count == 0 || order.PathIndex >= order.CurrentPath.Count)
        {
            order.CurrentPath = Map.FindPath(bomber.Position, order.Destination, bomber);
            order.PathIndex = 1;
            if (order.CurrentPath.Count == 0 || order.CurrentPath.Count - 1 > effectiveRange)
            {
                // Mission aborted — bring the escorts and tanker home instead of
                // leaving them stranded off-map burning fuel.
                ProductionMessages.Enqueue($"📻 Bombing run aborted — target unreachable. Escorts returning to base.");
                ReturnMissionAircraft(order, owner, bomber.Position);
                bomber.CurrentOrders.Type = OrderType.None;
                return (false, false);
            }
        }

        // Move toward target, consuming movement points
        while (order.PathIndex < order.CurrentPath.Count && bomber.MovementPoints >= 0.5)
        {
            var nextPos = order.CurrentPath[order.PathIndex];
            var nextTile = Map.GetTile(nextPos);
            double cost = nextTile.GetMovementCost(bomber);

            if (cost > bomber.MovementPoints) break;

            Map.GetTile(bomber.Position).Units.Remove(bomber);
            bomber.Position = nextPos;
            nextTile.Units.Add(bomber);
            bomber.MovementPoints -= cost;
            order.PathIndex++;

            updateVisionCallback?.Invoke(bomber);
            if (renderCallback != null) await renderCallback();

            // If we've reached the target — bomb it
            if (bomber.Position.Equals(order.Destination))
            {
                var targetTile = Map.GetTile(order.Destination);
                var liveEscorts = order.Escorts.Where(e => e.Life > 0).ToList();
                string targetCoords = $"({order.Destination.X},{order.Destination.Y})";

                ProductionMessages.Enqueue($"📻 {EmpireGame.Services.Chatter.BombingRunOnTarget(targetCoords)}");

                // A hydrogen bomb leaves no defenders to fight: every enemy unit a bomb can
                // reach on the tile is destroyed outright
                if (order.HydrogenBomb)
                {
                    foreach (var caught in targetTile.Units.Where(u => u.OwnerId != bomber.OwnerId && CanAttack(bomber, u, out _)).ToList())
                    {
                        caught.Life = 0;
                        targetTile.Units.Remove(caught);
                        Players.FirstOrDefault(p => p.PlayerId == caught.OwnerId)?.Units.Remove(caught);
                    }
                    ProductionMessages.Enqueue($"☢️ Hydrogen bomb detonated at {targetCoords}.");
                    Report(new NewsEvent
                    {
                        Kind = NewsKind.HydrogenBomb, ActorId = bomber.OwnerId,
                        SubjectId = targetTile.Structure != null && targetTile.Structure.OwnerId != bomber.OwnerId ? targetTile.Structure.OwnerId : -1,
                        Place = targetTile.Structure?.GetName() ?? targetCoords
                    });
                }

                // Engage enemy units: escorts absorb hits first, then bomber
                // Satellites pass overhead and a submerged submarine is out of a bomb's reach
                foreach (var defender in targetTile.Units.Where(u => u.OwnerId != bomber.OwnerId && CanAttack(bomber, u, out _)).ToList())
                {
                    if (liveEscorts.Count > 0)
                    {
                        var escort = liveEscorts[0];
                        ProductionMessages.Enqueue($"🛡 {EmpireGame.Services.Chatter.EscortShielding(escort.GetName())}");
                        // Escorts fly off-map with the bomber at (-1,-1). CalculateCombat
                        // reads the defender's tile, so give the escort the bomber's position
                        // for the duration of the engagement.
                        escort.Position = bomber.Position;
                        var escortResult = CalculateCombat(defender, escort, defender.Position);
                        PendingCombatReplays.Enqueue(escortResult);
                        if (escort.Life <= 0)
                        {
                            ProductionMessages.Enqueue($"💀 {EmpireGame.Services.Chatter.EscortDown(escort.GetName())}");
                            targetTile.Units.Remove(escort);
                            Players.FirstOrDefault(p => p.PlayerId == escort.OwnerId)?.Units.Remove(escort);
                            liveEscorts.RemoveAt(0);
                        }
                        else
                        {
                            escort.Position = new TilePosition(-1, -1); // back in formation, off-map
                        }
                        if (defender.Life <= 0)
                        {
                            targetTile.Units.Remove(defender);
                            Players.FirstOrDefault(p => p.PlayerId == defender.OwnerId)?.Units.Remove(defender);
                        }
                    }
                    else
                    {
                        var combatResult = CalculateCombat(bomber, defender, bomber.Position);
                        PendingCombatReplays.Enqueue(combatResult);
                        if (defender.Life <= 0)
                        {
                            targetTile.Units.Remove(defender);
                            Players.FirstOrDefault(p => p.PlayerId == defender.OwnerId)?.Units.Remove(defender);
                        }
                        if (bomber.Life <= 0) break;
                    }
                }

                // Bomb enemy structure on the tile
                if (bomber.Life > 0 && targetTile.Structure != null && targetTile.Structure.OwnerId != bomber.OwnerId)
                {
                    var structResult = order.HydrogenBomb
                        ? DropHydrogenBomb(bomber, targetTile.Structure)
                        : AttackStructure(bomber, targetTile.Structure);
                    PendingCombatReplays.Enqueue(structResult);
                    string struck = targetTile.Structure.GetType().Name;
                    ProductionMessages.Enqueue(structResult.StructureDestroyed
                        ? $"💥 {EmpireGame.Services.Chatter.StructureDestroyed(struck)}"
                        : structResult.DamageDealt == 0
                        ? $"💣 The bombs missed the {struck} at {targetCoords} ({BombHitChance(targetTile.Structure):P0} chance of a hit)."
                        : $"💣 {struck} at {targetCoords} hit for {structResult.DamageDealt}: {targetTile.Structure.Life}/{targetTile.Structure.MaxLife} HP");
                    RemoveDestroyedMines();   // a mine bombed flat is gone at once, not at the end of the round
                }

                bomber.CurrentOrders.Type = OrderType.None;

                // Queue RTB to nearest friendly base/city
                var homeBase = owner.Structures
                    .Where(s => s is Base || s is City)
                    .OrderBy(s => Math.Abs(s.Position.X - bomber.Position.X) + Math.Abs(s.Position.Y - bomber.Position.Y))
                    .FirstOrDefault();

                if (bomber.Life > 0 && homeBase != null)
                {
                    ProductionMessages.Enqueue($"📻 {EmpireGame.Services.Chatter.BombingRunRTB()}");
                    AddAutomaticOrder(bomber, homeBase.Position, AutomaticOrderType.ReturnToBase);
                }

                // Return surviving escorts and tanker to the nearest friendly base
                ReturnMissionAircraft(order, owner, bomber.Position);

                return (false, false);
            }
        }

        return (order.PathIndex < order.CurrentPath.Count, false);
    }

    // Bring a bombing run's escorts and tanker home to the nearest friendly base/city
    // and land them properly so they hangar and refuel. Used on mission completion AND
    // on abort — an aircraft left off-map with a stale HomeBaseId is invisible and
    // either never burns fuel or burns it until it silently crashes.
    public void ReturnMissionAircraft(AutomaticOrder order, Player owner, TilePosition nearPosition)
    {
        var homeBase = owner.Structures
            .Where(s => s is Base || s is City)
            .OrderBy(s => Math.Abs(s.Position.X - nearPosition.X) + Math.Abs(s.Position.Y - nearPosition.Y))
            .FirstOrDefault();

        var aircraft = order.Escorts.Where(e => e.Life > 0).ToList();
        if (order.TankerUnit != null && order.TankerUnit.Life > 0)
            aircraft.Add(order.TankerUnit);

        if (aircraft.Count == 0) return;

        if (homeBase == null)
        {
            // Nowhere to land — the flight is lost
            foreach (var a in aircraft)
            {
                a.Life = 0;
                owner.Units.Remove(a);
                ProductionMessages.Enqueue($"💀 {a.GetName()} had no base to return to and was lost.");
            }
            return;
        }

        var baseTile = Map.GetTile(homeBase.Position);
        foreach (var a in aircraft)
        {
            a.Position = homeBase.Position;
            if (a is AirUnit air) air.HomeBaseId = -1;
            if (!baseTile.Units.Contains(a))
                baseTile.Units.Add(a);
            ProductionMessages.Enqueue(a is Tanker
                ? "⛽ Tanker returned from mission."
                : $"✈ {a.GetName()} returned from escort mission.");
            HandleAircraftLanding(a);
        }
    }

    private void HandleAircraftLanding(Unit unit)
    {
        if (!(unit is AirUnit airUnit))
            return;

        var tile = Map.GetTile(airUnit.Position);

        if (tile.Structure == null || tile.Structure.OwnerId != airUnit.OwnerId)
            return;

        // Try to land at base
        if (tile.Structure is Base baseStructure)
        {
            if (baseStructure.Airport.Count < Base.MAX_AIRPORT_CAPACITY)
            {
                tile.Units.Remove(airUnit);
                baseStructure.Airport.Add(airUnit);
                airUnit.HomeBaseId = baseStructure.StructureId;
                airUnit.Fuel = airUnit.MaxFuel;
                // Hangared aircraft are off-map, like every other stored unit. Left on
                // the base tile's coordinates it stayed in the Next Unit cycle and could
                // be flown out while still listed in the airport.
                airUnit.Position = new TilePosition(-1, -1);
                ProductionMessages.Enqueue($"🛬 {airUnit.GetName()} landed and refueled at {baseStructure.GetName()}.");
            }
            else
            {
                ProductionMessages.Enqueue($"⚠ {airUnit.GetName()} circling — airport full at {baseStructure.GetName()}!");
            }
        }
        else if (tile.Structure is City city)
        {
            if (city.Airport.Count < City.MAX_AIRPORT_CAPACITY)
            {
                tile.Units.Remove(airUnit);
                city.Airport.Add(airUnit);
                airUnit.HomeBaseId = city.StructureId;
                airUnit.Fuel = airUnit.MaxFuel;
                airUnit.Position = new TilePosition(-1, -1); // off-map while hangared (see Base branch)
                ProductionMessages.Enqueue($"🛬 {airUnit.GetName()} landed and refueled at {city.GetName()}.");
            }
            else
            {
                ProductionMessages.Enqueue($"⚠ {airUnit.GetName()} circling — airport full at {city.GetName()}!");
            }
        }
    }

    public void AddAutomaticOrder(Unit unit, TilePosition destination, AutomaticOrderType orderType)
    {
        // Remove any existing automatic orders for this unit
        CancelAutomaticOrders(unit);

        // Add the new order
        var newOrder = new AutomaticOrder(unit, destination, orderType);
        AutomaticOrdersQueue.Enqueue(newOrder);
    }

    public void AddAutomaticOrder(AutomaticOrder order)
    {
        // Remove any existing automatic orders for this unit
        var newQueue = new Queue<AutomaticOrder>();
        foreach (var existing in AutomaticOrdersQueue)
        {
            if (existing.Unit.UnitId != order.Unit.UnitId)
                newQueue.Enqueue(existing);
        }
        AutomaticOrdersQueue = newQueue;
        AutomaticOrdersQueue.Enqueue(order);
    }
    // ===================== Combat =====================

    /// <summary>
    /// How much one point of Attack or Defense is worth against the 1-100 roll. At 1, a
    /// Tank attacking an Army won a round about 60% of the time and a Battleship against a
    /// Patrol Boat about 64%: the stats printed on the units barely mattered and life
    /// decided everything. At 5 those are about 79% and 90%, an Army attacking a Tank wins
    /// about a quarter of its rounds, and equal units are still even. The situational
    /// bonuses (veteran, matchup, terrain, structure) are NOT multiplied; they were sized
    /// for a 100-point roll and stay worth roughly one to two stat points.
    /// </summary>
    public const int StatWeight = 5;

    /// <summary>
    /// The most rounds one attack runs. A fight used to continue until a unit was destroyed
    /// unless the player retreated by hand; now it breaks off, both sides keeping their
    /// damage and the attacker staying where it is. A result can therefore have both units
    /// alive and neither AttackerWon nor DefenderWon set - callers must allow for that.
    /// </summary>
    public const int MaxRoundsPerAttack = 3;

    /// <summary>The fixed numbers of one fight: what each side adds to its roll, and the special cases.</summary>
    public readonly struct CombatTerms
    {
        public CombatTerms(int attackerOffset, int defenderOffset, bool ranged, bool defenderAnswers, int rangedDamage)
        {
            AttackerOffset = attackerOffset;
            DefenderOffset = defenderOffset;
            Ranged = ranged;
            DefenderAnswers = defenderAnswers;
            RangedDamage = rangedDamage;
        }

        /// <summary>Added to the attacker's 1-100 roll to give its score.</summary>
        public int AttackerOffset { get; }
        /// <summary>Added to the defender's 1-100 roll to give its score.</summary>
        public int DefenderOffset { get; }
        /// <summary>An artillery volley from more than one tile away: one round, always hits.</summary>
        public bool Ranged { get; }
        /// <summary>False when the defender neither rolls nor strikes back.</summary>
        public bool DefenderAnswers { get; }
        /// <summary>Life a ranged volley removes.</summary>
        public int RangedDamage { get; }
    }

    public CombatTerms GetCombatTerms(Unit attacker, Unit defender, TilePosition attackerPosition)
    {
        Tile defenderTile = Map.GetTile(defender.Position);

        // Chebyshev distance: adjacency is 8-directional everywhere else in the game, so a
        // diagonal neighbor is a melee attack, not a ranged volley.
        bool ranged = attacker is Artillery
            && Math.Max(Math.Abs(attackerPosition.X - defender.Position.X),
                        Math.Abs(attackerPosition.Y - defender.Position.Y)) > 1;

        int attackerOffset = attacker.Attack * StatWeight
                           + (attacker.IsVeteran ? 5 : 0)
                           + GetAttackBonus(attacker, defender)
                           - (int)Math.Round(FightingToughness(defender, defender.Position) * StatWeight);

        int defenderOffset = defender.Attack * StatWeight
                           + (defender.IsVeteran ? 5 : 0)
                           + GetTerrainDefenseBonus(defenderTile.Terrain)
                           + (defenderTile.Structure != null ? 10 : 0)
                           + GetAttackBonus(defender, attacker)
                           - (int)Math.Round(FightingToughness(attacker, attackerPosition) * StatWeight);

        // A ranged volley does 2, less 1 for defensive terrain and 1 for a structure, never under 1
        int rangedDamage = 2;
        if (GetTerrainDefenseBonus(defenderTile.Terrain) > 0) rangedDamage--;
        if (defenderTile.Structure != null) rangedDamage--;
        rangedDamage = Math.Max(1, rangedDamage);

        return new CombatTerms(attackerOffset, defenderOffset, ranged, !ranged && !defender.IsDisruptingSupply, rangedDamage);
    }

    /// <summary>What an attack is likely to do, worked out exactly rather than by trial.</summary>
    public sealed class CombatOdds
    {
        /// <summary>Chances for a single round, from the attacker's side.</summary>
        public double RoundWin, RoundTie, RoundLoss;

        /// <summary>
        /// How the whole attack ends. These four add up to 1. "Broken off" is both units
        /// still alive when the round limit is reached (or the target surviving a volley).
        /// </summary>
        public double DefenderDestroyed, AttackerDestroyed, BothDestroyed, BrokenOff;

        public bool Ranged;
        public int RangedDamage;
    }

    /// <summary>
    /// The odds of an attack, without fighting it or changing anything. Uses the same
    /// terms as <see cref="CalculateCombat"/> and follows the same rounds, so it is the
    /// true distribution of that method's results.
    /// </summary>
    public CombatOdds EstimateCombat(Unit attacker, Unit defender, TilePosition attackerPosition)
    {
        CombatTerms terms = GetCombatTerms(attacker, defender, attackerPosition);
        var odds = new CombatOdds { Ranged = terms.Ranged, RangedDamage = terms.RangedDamage };

        if (terms.Ranged)
        {
            odds.RoundWin = 1;
            bool kills = defender.Life - terms.RangedDamage <= 0;
            odds.DefenderDestroyed = kills ? 1 : 0;
            odds.BrokenOff = kills ? 0 : 1;
            return odds;
        }

        if (!terms.DefenderAnswers)
        {
            odds.RoundWin = 1;
        }
        else
        {
            // Both rolls are 1-100 and independent: count the 10,000 pairs
            int wins = 0, ties = 0;
            int lead = terms.AttackerOffset - terms.DefenderOffset;
            for (int a = 1; a <= 100; a++)
                for (int d = 1; d <= 100; d++)
                {
                    int difference = a - d + lead;
                    if (difference > 0) wins++;
                    else if (difference == 0) ties++;
                }
            odds.RoundWin = wins / 10000.0;
            odds.RoundTie = ties / 10000.0;
            odds.RoundLoss = 1 - odds.RoundWin - odds.RoundTie;
        }

        // Follow every way the rounds can go, carrying the probability of each (attacker
        // life, defender life) pair forward.
        var alive = new Dictionary<(int attackerLife, int defenderLife), double> { [(attacker.Life, defender.Life)] = 1.0 };
        for (int round = 0; round < MaxRoundsPerAttack && alive.Count > 0; round++)
        {
            var next = new Dictionary<(int, int), double>();
            foreach (var state in alive)
            {
                (int attackerLife, int defenderLife) = state.Key;
                Settle(attackerLife, defenderLife - 1, state.Value * odds.RoundWin);
                Settle(attackerLife - 1, defenderLife, state.Value * odds.RoundLoss);
                Settle(attackerLife - 1, defenderLife - 1, state.Value * odds.RoundTie);
            }
            alive = next;

            void Settle(int attackerLife, int defenderLife, double chance)
            {
                if (chance <= 0) return;
                if (attackerLife <= 0 && defenderLife <= 0) odds.BothDestroyed += chance;
                else if (defenderLife <= 0) odds.DefenderDestroyed += chance;
                else if (attackerLife <= 0) odds.AttackerDestroyed += chance;
                else next[(attackerLife, defenderLife)] = (next.TryGetValue((attackerLife, defenderLife), out double sofar) ? sofar : 0) + chance;
            }
        }
        odds.BrokenOff = alive.Values.Sum();
        return odds;
    }

    /// <summary>
    /// The odds of one attack on a base, city or mine: the chance it does any damage, and
    /// the average and most it does when it does. Mirrors <see cref="AttackStructure"/>.
    /// </summary>
    public (double HitChance, double AverageDamage, int MostDamage) EstimateStructureAttack(Unit attacker, Structure structure)
    {
        if (attacker is Bomber)
        {
            // A bomber hits by the size of its target (BombHitChance); what lands does StructureDamage
            int worst = 0;
            long sum = 0;
            for (int roll = 1; roll <= 100; roll++)
            {
                int dealt = Math.Min(structure.Life, StructureDamage(roll, attacker));
                sum += dealt;
                worst = Math.Max(worst, dealt);
            }
            return (BombHitChance(structure), sum / 100.0, worst);
        }

        // Everything else: see StructureHitChance and StructureDamage
        double chance = StructureHitChance(attacker, structure);
        if (chance <= 0) return (0, 0, 0);
        int most = 0;
        long total = 0;
        for (int roll = 1; roll <= 100; roll++)
        {
            int dealt = Math.Min(structure.Life, StructureDamage(roll, attacker));
            total += dealt;
            most = Math.Max(most, dealt);
        }
        return (chance, total / 100.0, most);
    }

    public CombatResult CalculateCombat(Unit attacker, Unit defender, TilePosition attackerOriginalPosition)
    {
        var result = new CombatResult
        {
            Attacker = attacker,
            Defender = defender,
            AttackerOriginalPosition = attackerOriginalPosition,
            AttackerInitialLife = attacker.Life,
            DefenderInitialLife = defender.Life,
            // Veterancy is awarded below, before the fight is shown; the combat window
            // needs the pre-fight state to draw the icons and to undo it on a retreat.
            AttackerWasVeteran = attacker.IsVeteran,
            DefenderWasVeteran = defender.IsVeteran,
            AttackerExperienceBefore = attacker.Experience,
            DefenderExperienceBefore = defender.Experience,
            AttackerWasElite = attacker.IsElite,
            DefenderWasElite = defender.IsElite
        };

        // Firing gives a submarine's position away: it is on the surface from here on
        if (attacker is Submarine firing)
            Surface(firing);

        var random = new Random();

        // Every number that shapes the fight comes from GetCombatTerms, which the odds
        // preview (EstimateCombat) uses too, so what the player is shown beforehand is
        // computed from exactly what is rolled against here.
        CombatTerms terms = GetCombatTerms(attacker, defender, attackerOriginalPosition);
        bool isArtilleryRangedAttack = terms.Ranged;

        while (attacker.Life > 0 && defender.Life > 0 && result.Rounds.Count < MaxRoundsPerAttack)
        {
            var round = new CombatRound();

            // Attacker's score
            int attackerRoll = random.Next(1, 101);
            round.AttackerRoll = attackerRoll;
            round.AttackerScore = attackerRoll + terms.AttackerOffset;

            // Defender's score. Against a ranged artillery volley, or when it is a sapper
            // disrupting a supply line, the defender does not roll or strike back.
            if (terms.DefenderAnswers)
            {
                int defenderRoll = random.Next(1, 101);
                round.DefenderRoll = defenderRoll;
                round.DefenderScore = defenderRoll + terms.DefenderOffset;
            }
            else
            {
                round.DefenderRoll = 0;
                round.DefenderScore = 0;
            }

            // Determine winner of this round
            if (isArtilleryRangedAttack)
            {
                // Artillery always hits. Damage is reduced by defensive terrain and
                // structures, but is never less than 1.
                defender.Life = Math.Max(0, defender.Life - terms.RangedDamage);
                round.AttackerWon = true;
                round.Tie = false;
            }
            else if (defender.IsDisruptingSupply)
            {
                // A disrupting sapper is defenseless — it cannot counter-attack, so it just
                // takes a hit each round until destroyed.
                defender.Life--;
                round.AttackerWon = true;
                round.Tie = false;
            }
            else if (round.AttackerScore > round.DefenderScore)
            {
                defender.Life--;
                round.AttackerWon = true;
                round.Tie = false;
            }
            else if (round.DefenderScore > round.AttackerScore)
            {
                attacker.Life--;
                round.AttackerWon = false;
                round.Tie = false;
            }
            else
            {
                // Tie - both take damage
                attacker.Life--;
                defender.Life--;
                round.Tie = true;
            }

            round.AttackerLifeAfter = attacker.Life;
            round.DefenderLifeAfter = defender.Life;

            result.Rounds.Add(round);

            // Ranged artillery fires a single volley and cannot be counter-attacked,
            // so it never enters repeated rounds.
            if (isArtilleryRangedAttack)
                break;
        }

        // Determine overall winner. A win requires the opponent to actually be
        // destroyed — a ranged artillery volley, or a fight that reached the round
        // limit, can end with both sides alive, in which case neither flag is set.
        if (defender.Life <= 0 && attacker.Life > 0)
        {
            result.AttackerWon = true;
            AwardExperience(attacker, defender);
        }
        else if (attacker.Life <= 0 && defender.Life > 0)
        {
            result.DefenderWon = true;
            AwardExperience(defender, attacker);
        }

        // A fight that cost a unit is news (ENN). The window retracts it if the player
        // breaks the fight off before the end shown here.
        if (result.AttackerWon || result.DefenderWon)
        {
            Unit winner = result.AttackerWon ? attacker : defender, loser = result.AttackerWon ? defender : attacker;
            bool wasVeteran = result.AttackerWon ? result.AttackerWasVeteran : result.DefenderWasVeteran;
            bool wasElite = result.AttackerWon ? result.AttackerWasElite : result.DefenderWasElite;
            result.News = new NewsEvent
            {
                Kind = NewsKind.Battle, ActorId = winner.OwnerId, SubjectId = loser.OwnerId,
                ActorUnit = winner.GetType().Name, SubjectUnit = loser.GetType().Name,
                Promotion = winner.IsElite && !wasElite ? "Elite" : winner.IsVeteran && !wasVeteran ? "Veteran" : null
            };
            Report(result.News);
        }
        else if (attacker.Life <= 0 && defender.Life <= 0)
        {
            result.News = new NewsEvent { Kind = NewsKind.Battle, SubjectId = attacker.OwnerId, ActorUnit = defender.GetType().Name, SubjectUnit = attacker.GetType().Name };
            Report(result.News);
        }

        return result;
    }

    /// <summary>
    /// What destroying an enemy is worth. Nothing for an unarmed one (Transport, Tanker,
    /// Sapper, Miner, a satellite). Otherwise 1 to 3: one more than the difference in
    /// strength, where strength is Power plus Toughness. Power alone would have made a
    /// Bomber or Artillery piece - high Power, 1 Toughness, 1 life, among the easiest kills
    /// in the game - worth the most, and would have given a strong unit nothing for
    /// anything but its equals.
    /// </summary>
    public static int ExperienceFor(Unit winner, Unit loser)
    {
        if (loser.Attack <= 0) return 0;
        int difference = (loser.Attack + loser.Defense) - (winner.Attack + winner.Defense);
        return Math.Clamp(difference + 1, 1, 3);
    }

    /// <summary>
    /// Adds the experience for a kill and applies any promotion: veteran at
    /// Unit.VeteranAt, elite at Unit.EliteAt with +1 Power and +1 Toughness.
    /// </summary>
    public static void AwardExperience(Unit winner, Unit loser)
    {
        int gained = ExperienceFor(winner, loser);
        if (gained == 0) return;

        // A unit marked veteran without the experience to match (an older save) counts
        // from the veteran mark
        if (winner.IsVeteran && winner.Experience < Unit.VeteranAt)
            winner.Experience = Unit.VeteranAt;

        winner.Experience = Math.Min(Unit.EliteAt, winner.Experience + gained);
        if (winner.Experience >= Unit.VeteranAt)
            winner.IsVeteran = true;
        if (winner.Experience >= Unit.EliteAt && !winner.IsElite)
        {
            winner.IsElite = true;
            winner.Attack++;
            winner.Defense++;
        }
    }

    // ===================== Cargo: transports and carriers =====================

    private static readonly TilePosition Aboard = new TilePosition(-1, -1);

    private static bool AreAdjacent(TilePosition a, TilePosition b) =>
        Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y)) <= 1;

    /// <summary>Whether a land unit can board a transport right now, and if not, why.</summary>
    public bool CanBoard(Unit unit, Transport transport, out string reason)
    {
        reason = null;
        if (!(unit is LandUnit)) reason = "Only land units can board a transport.";
        else if (unit.OwnerId != transport.OwnerId) reason = "That transport is not yours.";
        else if (unit.Position.X < 0 || transport.Position.X < 0) reason = "Both the unit and the transport must be on the map.";
        else if (!AreAdjacent(unit.Position, transport.Position)) reason = "Move next to the transport to board it.";
        else if (!transport.CanLoad()) reason = $"The transport is full ({transport.LoadedUnits.Count}/{Transport.MAX_CAPACITY}).";
        else if (unit.MovementPoints <= 0) reason = "No movement points left to board this turn.";
        else if (unit.IsDisruptingSupply) reason = "A sapper disrupting a supply line cannot move.";
        else if (unit is Sapper sapper && (sapper.IsBuildingBase || sapper.IsBuildingBridge)) reason = "This sapper is building; cancel the build first.";
        return reason == null;
    }

    /// <summary>Puts a land unit aboard. Boarding ends the unit's move for the turn.</summary>
    public bool BoardTransport(Unit unit, Transport transport)
    {
        if (!CanBoard(unit, transport, out _))
            return false;

        Map.GetTile(unit.Position).Units.Remove(unit);
        CancelAutomaticOrders(unit);
        unit.Position = Aboard;
        unit.MovementPoints = 0;
        unit.CarriedBy = transport;
        transport.LoadedUnits.Add((LandUnit)unit);
        return true;
    }

    /// <summary>
    /// The tiles next to a transport where one of its passengers may land: ground the unit
    /// can stand on, with no enemy unit and no structure that is not its owner's. Tiles
    /// with no unit on them come first.
    /// </summary>
    public List<TilePosition> GetUnloadTiles(Transport transport, Unit unit)
    {
        var tiles = new List<TilePosition>();
        if (transport.Position.X < 0)
            return tiles;

        foreach (var (dx, dy) in EightDirections)
        {
            var position = new TilePosition(transport.Position.X + dx, transport.Position.Y + dy);
            Tile tile = Map.GetTile(position);
            if (tile == null || !tile.CanUnitEnter(unit)) continue;
            if (tile.Units.Any(u => u.OwnerId != unit.OwnerId && !(u is Satellite))) continue;
            if (tile.Structure != null && tile.Structure.OwnerId != unit.OwnerId) continue;
            tiles.Add(position);
        }
        return tiles.OrderBy(p => Map.GetTile(p).Units.Count(u => !(u is Satellite))).ToList();
    }

    /// <summary>Lands a passenger on a tile next to the transport. It cannot move again this turn.</summary>
    public bool UnloadFromTransport(Transport transport, LandUnit unit, TilePosition target)
    {
        if (!transport.LoadedUnits.Contains(unit) || !GetUnloadTiles(transport, unit).Contains(target))
            return false;

        transport.LoadedUnits.Remove(unit);
        unit.CarriedBy = null;
        unit.Position = target;
        unit.MovementPoints = 0;

        Tile tile = Map.GetTile(target);
        tile.Units.Add(unit);
        tile.OwnerId = unit.OwnerId;
        return true;
    }

    /// <summary>
    /// Sends a docked aircraft up from its carrier onto a free neighbouring tile, refuelled.
    /// False if every neighbouring tile is taken.
    /// </summary>
    public bool LaunchFromCarrier(Carrier carrier, AirUnit aircraft)
    {
        if (!carrier.DockedAircraft.Contains(aircraft) || carrier.Position.X < 0)
            return false;

        TilePosition position = FindAdjacentEmptyTile(carrier.Position, aircraft);
        if (position.X == -1)
            return false;

        carrier.DockedAircraft.Remove(aircraft);
        aircraft.CarriedBy = null;
        aircraft.HomeBaseId = -1;      // airborne
        aircraft.Fuel = aircraft.MaxFuel;
        aircraft.Position = position;
        Map.GetTile(position).Units.Add(aircraft);
        return true;
    }

    /// <summary>
    /// Removes every unit whose transport or carrier has been destroyed. Combat removes a
    /// sunk ship from the map in several places (the player's attack, the AI's, turn
    /// processing); calling this afterwards is what keeps its passengers from living on as
    /// units that are on no tile, can never be reached, and block their owner's elimination.
    /// </summary>
    public void PurgeLostCargo()
    {
        foreach (Player player in Players)
        {
            foreach (Unit unit in player.Units.ToList())
            {
                Unit vessel = unit.CarriedBy;
                if (vessel == null) continue;
                if (vessel.Life > 0 && player.Units.Contains(vessel)) continue;

                unit.Life = 0;
                unit.CarriedBy = null;
                player.Units.Remove(unit);
                if (vessel is Transport transport && unit is LandUnit passenger) transport.LoadedUnits.Remove(passenger);
                if (vessel is Carrier carrier && unit is AirUnit plane) carrier.DockedAircraft.Remove(plane);
                ProductionMessages.Enqueue($"💀 {unit.GetName()} lost with the {vessel.GetName()}.");
            }
        }
    }

    /// <summary>
    /// Numbers the land masses: tiles a land unit can walk between share a number, water
    /// is 0. Bridges count as land. Used to tell whether somewhere can be reached on foot.
    /// </summary>
    public int[,] ComputeLandmasses()
    {
        var ids = new int[Map.Width, Map.Height];
        int next = 0;
        var queue = new Queue<TilePosition>();

        bool Walkable(Tile tile) =>
            tile.HasBridge || (tile.Terrain != TerrainType.Ocean && tile.Terrain != TerrainType.CoastalWater);

        for (int x = 0; x < Map.Width; x++)
            for (int y = 0; y < Map.Height; y++)
            {
                if (ids[x, y] != 0 || !Walkable(Map.GetTile(new TilePosition(x, y)))) continue;

                ids[x, y] = ++next;
                queue.Enqueue(new TilePosition(x, y));
                while (queue.Count > 0)
                {
                    TilePosition current = queue.Dequeue();
                    foreach (var (dx, dy) in EightDirections)
                    {
                        var neighbour = new TilePosition(current.X + dx, current.Y + dy);
                        Tile tile = Map.GetTile(neighbour);
                        if (tile == null || ids[neighbour.X, neighbour.Y] != 0 || !Walkable(tile)) continue;
                        ids[neighbour.X, neighbour.Y] = next;
                        queue.Enqueue(neighbour);
                    }
                }
            }
        return ids;
    }

    // ===================== Mining & supply lines =====================

    private static readonly (int dx, int dy)[] EightDirections =
    {
        (-1,-1),(0,-1),(1,-1),(-1,0),(1,0),(-1,1),(0,1),(1,1)
    };

    private static readonly HashSet<TerrainType> SupplyTerrain = new HashSet<TerrainType>
    {
        TerrainType.Land, TerrainType.Plains, TerrainType.Forest, TerrainType.Hills, TerrainType.Mountain
    };

    // All structures must draw from the same allocator as CreateStructure —
    // a second, non-advancing ID scheme produced duplicate StructureIds, which
    // corrupts HomeBaseId lookups (aircraft stuck in hangars, patrol duplication).
    private int NextStructureId() => nextStructureId++;

    // Build a mine on the miner's tile, consuming the miner. Returns the mine or null.
    public Mine BuildMine(Miner miner, Player player)
    {
        var tile = Map.GetTile(miner.Position);
        if (tile == null) return null;
        if (!ResourceRegistry.IsMineable(tile.Resource)) return null; // not a resource tile
        if (tile.Structure != null) return null;                       // tile already occupied

        var mine = new Mine(tile.Resource)
        {
            StructureId = NextStructureId(),
            OwnerId = player.PlayerId,
            Position = miner.Position
        };
        tile.Structure = mine;
        tile.OwnerId = player.PlayerId;
        player.Structures.Add(mine);

        // The miner is consumed building the mine.
        tile.Units.Remove(miner);
        player.Units.Remove(miner);

        UpdateSupplyLines();
        return mine;
    }

    // BFS over land terrain (ignoring units) to the mine owner's nearest Base/City.
    private List<TilePosition> FindSupplyPath(Mine mine)
    {
        var start = mine.Position;
        var visited = new HashSet<TilePosition> { start };
        var cameFrom = new Dictionary<TilePosition, TilePosition>();
        var queue = new Queue<TilePosition>();
        queue.Enqueue(start);

        while (queue.Count > 0)
        {
            var cur = queue.Dequeue();
            var curTile = Map.GetTile(cur);

            if (!cur.Equals(start) && curTile.Structure != null &&
                curTile.Structure.OwnerId == mine.OwnerId &&
                (curTile.Structure is Base || curTile.Structure is City))
            {
                var path = new List<TilePosition>();
                var node = cur;
                while (!node.Equals(start)) { path.Add(node); node = cameFrom[node]; }
                path.Add(start);
                path.Reverse();
                return path;
            }

            foreach (var d in EightDirections)
            {
                var np = new TilePosition(cur.X + d.dx, cur.Y + d.dy);
                if (!Map.IsValidPosition(np) || visited.Contains(np)) continue;
                var nt = Map.GetTile(np);
                bool isGoal = nt.Structure != null && nt.Structure.OwnerId == mine.OwnerId &&
                              (nt.Structure is Base || nt.Structure is City);
                if (!SupplyTerrain.Contains(nt.Terrain) && !isGoal) continue;
                visited.Add(np);
                cameFrom[np] = cur;
                queue.Enqueue(np);
            }
        }
        return new List<TilePosition>();
    }

    // A Full Siege is declared when all 4 cardinal tiles adjacent to a city/base
    // are occupied by enemy units. The besieged structure earns no resources.
    public void UpdateSiegeStatus()
    {
        var cardinals = new (int dx, int dy)[] { (0,-1),(0,1),(-1,0),(1,0) };

        foreach (var player in Players)
        {
            foreach (var structure in player.Structures)
            {
                if (!(structure is Base || structure is City)) continue;

                bool allBlocked = true;
                foreach (var (dx, dy) in cardinals)
                {
                    var pos = new TilePosition(structure.Position.X + dx, structure.Position.Y + dy);
                    if (!Map.IsValidPosition(pos)) continue; // off-map edge — don't count against siege

                    var tile = Map.GetTile(pos);
                    bool hasEnemy = tile.Units.Any(u => u.OwnerId != player.PlayerId && !(u is Satellite));
                    if (!hasEnemy) { allBlocked = false; break; }
                }

                bool wasSieged = structure.IsUnderFullSiege;
                structure.IsUnderFullSiege = allBlocked;

                if (allBlocked && !wasSieged)
                    ProductionMessages.Enqueue($"🔴 FULL SIEGE declared on {structure.GetName()}! No resources will be earned while surrounded.");
                else if (!allBlocked && wasSieged)
                    ProductionMessages.Enqueue($"🟢 Siege of {structure.GetName()} has been broken!");
            }
        }
    }

    // Recompute every mine's supply path + connectivity, and auto-stop any disrupting sapper
    // that is no longer sitting on an enemy supply line.
    /// <summary>How many of one player's units may share a tile. Satellites, in orbit, are not counted.</summary>
    public const int MaxUnitsPerTile = 3;

    // Whether a tile has no room for one more of the mover's side. A unit moved by hand
    // may join up to two others; a unit on a route or patrol was stopped by ANY friendly
    // unit on the tile ahead - including a satellite passing over it - and so sat with
    // movement it could not use while the route was perfectly passable.
    private static bool TileIsFullFor(Unit mover, Tile tile) =>
        tile.Units.Count(u => u.OwnerId == mover.OwnerId && !ReferenceEquals(u, mover) && !(u is Satellite)) >= MaxUnitsPerTile;

    /// <summary>
    /// Why a unit on a waypoint route has stopped short this turn with movement left, in
    /// words for the player; null when it has not, or has no such route.
    /// </summary>
    public string RouteHoldReason(Unit unit)
    {
        AutomaticOrder order = AutomaticOrdersQueue.FirstOrDefault(o =>
            ReferenceEquals(o.Unit, unit) && (o.OrderType == AutomaticOrderType.MoveTo || o.OrderType == AutomaticOrderType.ReturnToBase));
        if (order == null || unit.Position.X < 0 || unit.MovementPoints <= 0) return null;

        List<TilePosition> path = Map.FindPath(unit.Position, order.Destination, unit);
        if (path.Count < 2) return "No way through to the destination from here.";

        Tile next = Map.GetTile(path[1]);
        double cost = next.GetMovementCost(unit);
        if (cost > unit.MovementPoints)
            return $"Next tile is {next.Terrain}: costs {cost:0.#} movement, {unit.MovementPoints:0.#} left. It moves on next turn.";
        if (TileIsFullFor(unit, next))
            return $"Waiting: the tile ahead already holds {MaxUnitsPerTile} of your units.";
        if (next.Units.Any(u => u.OwnerId != unit.OwnerId && !(u is Satellite)))
            return "An enemy is on the tile ahead.";
        return null;
    }

    /// <summary>One mine's supply line as it concerns a particular tile.</summary>
    public sealed class SupplyLineInfo
    {
        public Mine Mine;

        /// <summary>The base or city the line runs to; null when the mine has no land route to one.</summary>
        public Structure Destination;

        /// <summary>The enemy sapper disrupting the line, if that is why it is cut.</summary>
        public Unit CutBy;

        /// <summary>The destination is under full siege, so nothing is delivered though the line is whole.</summary>
        public bool DestinationBesieged;

        public bool Delivering => Mine.IsConnected && !DestinationBesieged;
        public double YieldPerTurn => ResourceRegistry.Get(Mine.Resource).YieldPerTurn;
    }

    /// <summary>
    /// The supply lines that cross a tile, as far as a player knows them: their own, and
    /// those of any enemy mine they can see at the moment. (A line is known by its mine;
    /// an enemy line whose mine is out of sight is not reported.)
    /// </summary>
    public List<SupplyLineInfo> SupplyLinesThrough(TilePosition tile, Player viewer)
    {
        var lines = new List<SupplyLineInfo>();
        foreach (Player owner in Players)
            foreach (Mine mine in owner.Structures.OfType<Mine>())
            {
                if (mine.SupplyPath == null || !mine.SupplyPath.Contains(tile)) continue;
                bool known = owner == viewer
                    || (viewer.FogOfWar.TryGetValue(mine.Position, out VisibilityLevel seen) && seen == VisibilityLevel.Visible);
                if (!known) continue;
                lines.Add(DescribeSupplyLine(mine));
            }
        return lines;
    }

    /// <summary>A mine's own supply line: where it goes and whether it is delivering.</summary>
    public SupplyLineInfo DescribeSupplyLine(Mine mine)
    {
        var info = new SupplyLineInfo { Mine = mine };
        if (mine.SupplyPath == null || mine.SupplyPath.Count == 0) return info;

        info.Destination = Map.GetTile(mine.SupplyPath[mine.SupplyPath.Count - 1])?.Structure;
        info.DestinationBesieged = info.Destination != null && info.Destination.IsUnderFullSiege;
        if (!mine.IsConnected)
            info.CutBy = Players.Where(p => p.PlayerId != mine.OwnerId).SelectMany(p => p.Units)
                                .FirstOrDefault(u => u.IsDisruptingSupply && mine.SupplyPath.Contains(u.Position));
        return info;
    }

    public void UpdateSupplyLines()
    {
        var mines = new List<Mine>();
        foreach (var p in Players)
            foreach (var s in p.Structures)
                if (s is Mine m) { m.SupplyPath = FindSupplyPath(m); mines.Add(m); }

        foreach (var m in mines)
        {
            if (m.SupplyPath == null || m.SupplyPath.Count == 0) { m.IsConnected = false; continue; }
            var pathSet = new HashSet<TilePosition>(m.SupplyPath);
            bool cut = Players.Where(p => p.PlayerId != m.OwnerId)
                              .SelectMany(p => p.Units)
                              .Any(u => u.IsDisruptingSupply && pathSet.Contains(u.Position));
            m.IsConnected = !cut;
        }

        // Auto-stop disrupting sappers not on any enemy mine's path.
        foreach (var p in Players)
            foreach (var u in p.Units)
                if (u.IsDisruptingSupply &&
                    !mines.Any(m => m.OwnerId != u.OwnerId && m.SupplyPath.Contains(u.Position)))
                    u.IsDisruptingSupply = false;
    }

    // Remove mines reduced to 0 HP (military destroyed them — no husk, no capture).
    public void RemoveDestroyedMines()
    {
        foreach (var p in Players)
        {
            var dead = p.Structures.OfType<Mine>().Where(m => m.Life <= 0).ToList();
            foreach (var m in dead)
            {
                p.Structures.Remove(m);
                var tile = Map.GetTile(m.Position);
                if (tile != null && tile.Structure == m) tile.Structure = null;
            }
        }
    }

    // ===================== Bombs =====================

    /// <summary>Life a hydrogen bomb takes from the structure it is dropped on. It never misses.</summary>
    public const int HydrogenBombDamage = 100;

    /// <summary>
    /// The chance a bomber's load lands on a structure: the bigger the target, the easier
    /// it is to hit. A bomber used to roll against the structure's defence like a tank
    /// driving at it, and missed a city about as often as it hit one.
    /// </summary>
    public static double BombHitChance(Structure structure) =>
        structure is City ? 0.95 : structure is Base ? 0.80 : 0.70;   // a mine, or anything smaller

    // What a load that lands does is StructureDamage, the same scale every other unit's
    // hit on a structure uses: 0.6 to 1.4 times Power, so 6 to 14 for a Bomber (Power 10),
    // 10 on average. It had its own scale of 1 to 7, set when a tank's hit did 1; once a
    // tank did 3 to 7 a bomber with twice the Power was doing less than one. Walls and a
    // garrison do not stop a bomb: defence plays no part in whether or how hard it lands.

    // One strike on a structure, by bomb or by gun: a roll to hit, and if it lands a second
    // roll for the damage. Shared by every way of attacking a structure, so the replay the
    // player is shown and the warnings they are given cannot differ between them.
    private CombatResult StrikeStructure(Unit attacker, Structure structure, double hitChance, Func<int, int> damageForRoll)
    {
        var result = new CombatResult { Attacker = attacker, Defender = null, DefendingStructure = structure, Rounds = new List<CombatRound>() };
        var round = new CombatRound();
        int lifeBefore = structure.Life;

        round.AttackerRoll = Random.Shared.Next(1, 101);
        bool hit = round.AttackerRoll <= (int)Math.Round(hitChance * 100);
        if (hit)
        {
            round.DefenderRoll = Random.Shared.Next(1, 101);
            int damage = damageForRoll(round.DefenderRoll);
            structure.Life = Math.Max(0, structure.Life - damage);
            result.DamageDealt = lifeBefore - structure.Life;
            structure.LastAttackedTurn = TurnNumber;   // suppress healing for this turn and next
        }
        round.AttackerWon = hit;
        round.AttackerScore = hit ? 100 : 0;
        round.DefenderScore = hit ? 0 : 100;
        round.AttackerLifeAfter = attacker.Life;
        round.DefenderLifeAfter = structure.Life;

        result.Rounds.Add(round);
        result.AttackerWon = structure.Life <= 0;
        result.StructureDestroyed = structure.Life <= 0;
        WarnIfFailing(structure, lifeBefore);
        return result;
    }

    // A human whose city or base is being worn down is told as it passes half its life,
    // and again at a quarter. A string of "-1"s floating over a city was easy to shrug
    // off; this says how far it has gone.
    private void WarnIfFailing(Structure structure, int lifeBefore)
    {
        if (!(structure is City || structure is Base) || structure.Life >= lifeBefore) return;
        Player owner = Players.FirstOrDefault(p => p.PlayerId == structure.OwnerId);
        if (owner == null || owner.IsAI) return;

        double before = lifeBefore / (double)structure.MaxLife, now = structure.Life / (double)structure.MaxLife;
        if (structure.Life <= 0)
            ProductionMessages.Enqueue($"🔴 {structure.GetName()} has no defences left. The next enemy to walk in takes it.");
        else if (before > 0.25 && now <= 0.25)
            ProductionMessages.Enqueue($"🔴 {structure.GetName()} is close to falling: {structure.Life}/{structure.MaxLife}. Relieve it now.");
        else if (before > 0.5 && now <= 0.5)
            ProductionMessages.Enqueue($"⚠ {structure.GetName()} has lost half its defences: {structure.Life}/{structure.MaxLife}.");
    }

    // ===================== Guns against walls =====================

    /// <summary>
    /// The chance a unit's attack on a structure lands. More Power hits more often; the
    /// structure's defence (its walls and garrison, fading as it is damaged) hits back
    /// against that. A Tank on a full-strength city lands about 45 in 100; Artillery 66;
    /// a Battleship 80; an Army 17.
    ///
    /// It replaces a roll-off, attacker's d100 + Power against defender's d100 + defence,
    /// under which a Tank (Power 5) hit a city (defence 50) about 15 times in 100, and
    /// then nearly always for 1 of its 60 life. A city under attack by tanks lost a point
    /// or two a turn and healed it back: there was nothing to be alarmed about.
    /// </summary>
    public static double StructureHitChance(Unit attacker, Structure structure)
    {
        if (attacker.Attack <= 0) return 0;
        double defense = structure.GetDefenseBonus() * (structure.Life / (double)Math.Max(1, structure.MaxLife));
        return Math.Clamp(0.30 + 0.07 * attacker.Attack - 0.004 * defense, 0.10, 0.95);
    }

    /// <summary>
    /// What a hit that lands does, from one d100 roll: between 0.6 and 1.4 times the
    /// attacker's Power, at least 1. A Tank does 3 to 7, Artillery 5 to 11, a Battleship
    /// 6 to 14, an Army 1.
    /// </summary>
    public static int StructureDamage(int roll, Unit attacker) =>
        Math.Max(1, (int)Math.Round(attacker.Attack * (0.6 + 0.8 * roll / 100.0)));

    /// <summary>A hydrogen bomb on a structure: a certain hit for HydrogenBombDamage.</summary>
    public CombatResult DropHydrogenBomb(Unit bomber, Structure structure) =>
        StrikeStructure(bomber, structure, 1.0, _ => HydrogenBombDamage);

    // ===================== Mission fuel =====================

    /// <summary>Whether an aircraft sent on a bombing run comes back, and the sums behind it.</summary>
    public struct MissionFuel
    {
        public bool Returns;
        public int RoundsNeeded;   // rounds of fuel the trip takes
        public int Fuel;           // rounds of fuel it has for it
        public Structure Home;     // where it would land; null when there is nowhere
    }

    private static int Tiles(TilePosition a, TilePosition b) => Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));

    /// <summary>
    /// The bomber flies out, bombs, then makes for its owner's base or city nearest the
    /// target. Fuel burns one a round and it must land with some left, so it needs as many
    /// rounds of fuel as the two legs take. A tanker fills it up on the way, leaving a full
    /// tank for the leg home.
    /// </summary>
    public MissionFuel BomberMissionFuel(Bomber bomber, TilePosition target, Player owner, bool tanker)
    {
        Structure home = owner.Structures.Where(s => s is Base || s is City)
                              .OrderBy(s => Tiles(s.Position, target)).FirstOrDefault();
        int roundsOut = Math.Max(1, (int)Math.Ceiling(Tiles(bomber.Position, target) / bomber.MaxMovementPoints));
        int roundsBack = home == null ? 0 : Math.Max(1, (int)Math.Ceiling(Tiles(target, home.Position) / bomber.MaxMovementPoints));
        var check = new MissionFuel { Home = home };
        if (tanker) { check.RoundsNeeded = roundsBack; check.Fuel = bomber.MaxFuel; }
        else        { check.RoundsNeeded = roundsOut + roundsBack; check.Fuel = bomber.Fuel; }
        check.Returns = home != null && check.Fuel >= check.RoundsNeeded;
        return check;
    }

    /// <summary>
    /// An escort flies at the bomber's pace and is brought home when the bombs have fallen,
    /// so it needs fuel for the outward leg only, and none at all beside a tanker.
    /// </summary>
    public MissionFuel EscortMissionFuel(AirUnit escort, Bomber bomber, TilePosition target, Player owner, bool tanker)
    {
        Structure home = owner.Structures.Where(s => s is Base || s is City)
                              .OrderBy(s => Tiles(s.Position, target)).FirstOrDefault();
        int roundsOut = Math.Max(1, (int)Math.Ceiling(Tiles(bomber.Position, target) / bomber.MaxMovementPoints));
        var check = new MissionFuel { Home = home, RoundsNeeded = tanker ? 0 : roundsOut, Fuel = escort.Fuel };
        check.Returns = home != null && check.Fuel >= check.RoundsNeeded;
        return check;
    }

    // ===================== Patrols =====================

    public const int MaxPatrolWaypoints = 8;

    /// <summary>
    /// The route of a patrol: the start, then each waypoint in the order it was set. The
    /// patrol goes round it and round again (the engine wraps from the last waypoint to
    /// the start). It used to be flown out and back along itself and took two waypoints at
    /// most, so a unit given A, B went A, B, A, start and looked as if it never left A and B.
    /// </summary>
    public static List<TilePosition> PatrolCircuit(TilePosition start, IEnumerable<TilePosition> waypoints)
    {
        var route = new List<TilePosition> { start };
        route.AddRange(waypoints);
        return route;
    }

    public CombatResult AttackStructure(Unit attacker, Structure structure)
    {
        if (attacker is Bomber)
            return StrikeStructure(attacker, structure, BombHitChance(structure), roll => StructureDamage(roll, attacker));

        return StrikeStructure(attacker, structure, StructureHitChance(attacker, structure), roll => StructureDamage(roll, attacker));
    }
    private int GetAttackBonus(Unit attacker, Unit defender)
    {
        int bonus = 0;

        // Tank vs Army
        if (attacker is Tank && defender is Army)
            bonus += 5;

        // Fighter vs Bomber
        if (attacker is Fighter && defender is Bomber)
            bonus += 5;

        // Destroyer vs Submarine
        if (attacker is Destroyer && defender is Submarine)
            bonus += 5;

        // Submarine vs large ships
        if (attacker is Submarine && (defender is Carrier || defender is Battleship))
            bonus += 3;

        // Anti-Aircraft vs Air units
        if (attacker is AntiAircraft && defender is AirUnit)
            bonus += 8;

        // Artillery vs structures
        if (attacker is Artillery)
        {
            var defenderTile = Map.GetTile(defender.Position);
            if (defenderTile.Structure != null)
                bonus += 5;
        }

        // Bomber vs structures
        if (attacker is Bomber)
        {
            var defenderTile = Map.GetTile(defender.Position);
            if (defenderTile.Structure != null)
                bonus += 5;
        }

        return bonus;
    }

    /// <summary>
    /// What a defender on this terrain adds to its roll in combat. This, not
    /// Tile.GetDefenseBonus, is the terrain bonus the fights use.
    /// </summary>
    public static int GetTerrainDefenseBonus(TerrainType terrain)
    {
        return terrain switch
        {
            TerrainType.Mountain => 10,
            TerrainType.Hills => 5,
            TerrainType.Forest => 3,
            TerrainType.CoastalWater => 2,
            _ => 0
        };
    }

    public bool IsPlayerEliminated(Player player)
    {
        // Count units on the map
        int unitsOnMap = player.Units.Count;

        // Count units in storage at structures
        int unitsInStorage = 0;
        foreach (var structure in player.Structures)
        {
            if (structure is Base baseStructure)
            {
                unitsInStorage += baseStructure.Airport.Count;
                unitsInStorage += baseStructure.Barracks.Count;
                unitsInStorage += baseStructure.MotorPool.Count;
                unitsInStorage += baseStructure.Shipyard.Count;
            }
            else if (structure is City city)
            {
                unitsInStorage += city.Airport.Count;
                unitsInStorage += city.Barracks.Count;
                unitsInStorage += city.MotorPool.Count;
            }
        }

        int totalUnits = unitsOnMap + unitsInStorage;

        // A player is eliminated only if they have no bases/cities AND no units anywhere.
        // Mines don't count — a lone remote mine can't produce anything or win.
        int productiveStructures = player.Structures.Count(s => s is Base || s is City);
        return productiveStructures == 0 && totalUnits == 0;
    }

    // Vehicles are LandUnits but live in the motor pool, not the barracks
    public static bool IsMotorPoolUnit(Unit unit) =>
        unit is Tank || unit is Artillery || unit is AntiAircraft;

    /// <summary>
    /// Whether a unit can make a city or base its home from where it stands: it must be on
    /// or beside one of its owner's. Gives the structure, nearest first.
    /// </summary>
    public bool CanSetHome(Unit unit, out Structure home, out string reason)
    {
        home = null;
        reason = null;
        Player owner = Players.FirstOrDefault(p => p.PlayerId == unit.OwnerId);
        if (owner == null || unit.Position.X < 0) { reason = "The unit must be on the map."; return false; }
        home = owner.Structures.Where(s => (s is City || s is Base) && s.StructureId != unit.HomeStructureId
                                           && Tiles(s.Position, unit.Position) <= 1)
                    .OrderBy(s => Tiles(s.Position, unit.Position)).FirstOrDefault();
        if (home == null) reason = "Move onto or beside one of your cities or bases (other than its present home) to rehome there.";
        return home != null;
    }

    public bool SetHome(Unit unit)
    {
        if (!CanSetHome(unit, out Structure home, out _)) return false;
        unit.HomeStructureId = home.StructureId;
        return true;
    }

    private void DeliverRehomeUnit(Unit unit, Structure dest, Player player)
    {
        unit.HomeStructureId = dest.StructureId;   // its new home keeps it from now on (Upkeep)
        // Stored units are off-map at (-1,-1), same as production/park/land. A stored
        // unit with a real position looks deployable to the AI and the Next-Unit cycle.
        var stored = new TilePosition(-1, -1);

        if (unit is AirUnit airUnit)
        {
            int maxAir = dest is Base ? Base.MAX_AIRPORT_CAPACITY : City.MAX_AIRPORT_CAPACITY;
            var airport = dest is Base db ? db.Airport.Cast<AirUnit>() : ((City)dest).Airport.Cast<AirUnit>();
            if (airport.Count() < maxAir)
            {
                if (dest is Base db2) db2.Airport.Add(airUnit);
                else if (dest is City dc2) dc2.Airport.Add(airUnit);
                airUnit.HomeBaseId = dest.StructureId;
                airUnit.Fuel = airUnit.MaxFuel;
                airUnit.Position = stored;
            }
            else
            {
                // Airport full — circle over the base, airborne (burns fuel, can land later)
                airUnit.Position = dest.Position;
                airUnit.HomeBaseId = -1;
                Map.GetTile(dest.Position).Units.Add(airUnit);
                ProductionMessages.Enqueue($"⚠ Airport at {dest.GetName()} full — {airUnit.GetName()} is circling overhead.");
            }
        }
        else if (IsMotorPoolUnit(unit))
        {
            unit.Position = stored;
            if (dest is Base db) db.MotorPool.Add(unit);
            else if (dest is City dc) dc.MotorPool.Add(unit);
        }
        else if (unit is LandUnit landUnit)
        {
            int maxBar = dest is Base ? Base.MAX_BARRACKS_CAPACITY : City.MAX_BARRACKS_CAPACITY;
            var barracks = dest is Base db ? db.Barracks.Cast<LandUnit>() : ((City)dest).Barracks.Cast<LandUnit>();
            if (barracks.Count() < maxBar)
            {
                landUnit.Position = stored;
                if (dest is Base db2) db2.Barracks.Add(landUnit);
                else if (dest is City dc2) dc2.Barracks.Add(landUnit);
            }
            else
            {
                landUnit.Position = dest.Position;
                Map.GetTile(dest.Position).Units.Add(landUnit);
                ProductionMessages.Enqueue($"⚠ Barracks at {dest.GetName()} full — {landUnit.GetName()} deployed outside.");
            }
        }
        else
        {
            unit.Position = stored;
            if (dest is Base db) db.MotorPool.Add(unit);
            else if (dest is City dc) dc.MotorPool.Add(unit);
        }
    }

    public void CheckForEliminatedPlayers()
    {
        // Don't check for elimination in the first few turns - players need time to establish
        if (TurnNumber <= 3)
            return;

        foreach (var player in Players.ToList())
        {
            // Only check AI players for automatic elimination
            if (player.IsAI && IsPlayerEliminated(player) && !player.HasBeenEliminated)
            {
                player.HasBeenEliminated = true;
                ProductionMessages.Enqueue($"💀 {player.Name} has been eliminated from the game!");
            }
        }
    }

    public void ProcessSapperBuilding(Player player)
    {
        foreach (var unit in player.Units.OfType<Sapper>().ToList())
        {
            if (unit.IsBuildingBase || unit.IsBuildingBridge)
            {
                unit.ProgressBuild();

                if (unit.IsBuildComplete())
                {
                    if (unit.IsBuildingBase)
                    {
                        CompleteBuildBase(unit, player);
                    }
                    else if (unit.IsBuildingBridge)
                    {
                        CompleteBuildBridge(unit, player);
                    }
                }
            }
        }
    }

    private void CompleteBuildBase(Sapper sapper, Player player)
    {
        var tile = Map.GetTile(sapper.BuildTarget);

        if (tile.Structure == null)
        {
            var newBase = CreateStructure(typeof(Base), sapper.BuildTarget, player.PlayerId) as Base;

            // Check if near coast for naval production
            bool hasWater = HasAdjacentWater(sapper.BuildTarget);
            newBase.CanProduceNaval = hasWater;
            newBase.HasShipyard = hasWater;

            player.Structures.Add(newBase);
            tile.Structure = newBase;
            tile.OwnerId = player.PlayerId;

            // Queue the base for naming
            CompletedBases.Enqueue((player.PlayerId, newBase));

            // Remove the sapper from the game (it's destroyed)
            var sapperTile = Map.GetTile(sapper.Position);
            sapperTile.Units.Remove(sapper);
            player.Units.Remove(sapper);
        }

        sapper.ResetBuild();
    }

    private void CompleteBuildBridge(Sapper sapper, Player player)
    {
        var tile = Map.GetTile(sapper.BuildTarget);
        tile.HasBridge = true;

        // Queue the bridge for naming
        CompletedBridges.Enqueue((player.PlayerId, sapper.BuildTarget));

        // Remove the sapper from the game (it's destroyed)
        var sapperTile = Map.GetTile(sapper.Position);
        sapperTile.Units.Remove(sapper);
        player.Units.Remove(sapper);

        sapper.ResetBuild();
    }

    private bool HasAdjacentWater(TilePosition pos)
    {
        int[] dx = { -1, 0, 1, 0, -1, 1, -1, 1 };
        int[] dy = { 0, 1, 0, -1, -1, -1, 1, 1 };

        for (int i = 0; i < 8; i++)
        {
            var checkPos = new TilePosition(pos.X + dx[i], pos.Y + dy[i]);
            if (Map.IsValidPosition(checkPos))
            {
                var tile = Map.GetTile(checkPos);
                if (tile.Terrain == TerrainType.Ocean || tile.Terrain == TerrainType.CoastalWater)
                {
                    return true;
                }
            }
        }
        return false;
    }

    public Unit GetBottomUnitInStack(TilePosition position)
    {
        var tile = Map.GetTile(position);
        if (tile.Units.Count == 0)
            return null;

        // Sappers are always at the bottom (attacked last)
        var sapper = tile.Units.FirstOrDefault(u => u is Sapper);
        if (sapper != null)
            return sapper;

        // Otherwise return the first unit
        return tile.Units.First();
    }

    private void ProcessStructureHealing(Player player)
    {
        foreach (var structure in player.Structures)
        {
            // No healing if attacked this turn or last turn
            if (TurnNumber - structure.LastAttackedTurn <= 1)
                continue;

            structure.TurnsSinceLastHeal++;

            if (structure is Base && structure.TurnsSinceLastHeal >= 2 && structure.Life < structure.MaxLife)
            {
                structure.Heal(1);
                structure.TurnsSinceLastHeal = 0;
            }
            else if (structure is City && structure.TurnsSinceLastHeal >= 2 && structure.Life < structure.MaxLife)
            {
                structure.Heal(2);
                structure.TurnsSinceLastHeal = 0;
            }
        }
    }

    /// <summary>
    /// Transfers any mines whose supply path was connected to <paramref name="capturedStructure"/>
    /// from <paramref name="oldOwner"/> to <paramref name="newOwner"/>.
    /// Returns the number of mines transferred.
    /// </summary>
    public int TransferConnectedMines(Structure capturedStructure, Player oldOwner, Player newOwner)
    {
        if (oldOwner == null || newOwner == null) return 0;

        var minesToTransfer = oldOwner.Structures
            .OfType<Mine>()
            .Where(m => m.SupplyPath != null
                     && m.SupplyPath.Count > 0
                     && m.SupplyPath[m.SupplyPath.Count - 1].Equals(capturedStructure.Position))
            .ToList();

        foreach (var mine in minesToTransfer)
        {
            oldOwner.Structures.Remove(mine);
            mine.OwnerId = newOwner.PlayerId;
            newOwner.Structures.Add(mine);

            // Transfer tile ownership too
            var tile = Map.GetTile(mine.Position);
            if (tile != null) tile.OwnerId = newOwner.PlayerId;
        }

        return minesToTransfer.Count;
    }
}