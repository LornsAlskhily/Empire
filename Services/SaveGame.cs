using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace EmpireGame
{
    /// <summary>
    /// Writes a game to a JSON file and reads it back.
    /// </summary>
    /// <remarks>
    /// The game is a web of objects that point at each other: a unit is in its owner's list,
    /// on a tile, perhaps in a hangar, perhaps aboard a ship. A save cannot write objects
    /// inside objects without duplicating them, so every unit and structure is written once,
    /// in a flat list, and everything else refers to it by its position in that list.
    ///
    /// Two kinds of state are handled differently:
    ///   * Plain values (numbers, flags, names, enums, map positions) are found by
    ///     reflection: every public property with a getter and a setter of such a type is
    ///     saved and restored without being named here. A new property like that on a unit,
    ///     structure, player or the settings is covered the day it is added.
    ///   * Links and collections (who is where, what is queued, who is aboard what) are
    ///     written out explicitly below. A new one of those must be added by hand.
    /// The self-test (--self-test) saves a busy game, loads it, and compares every public
    /// property of the two, so a link that is not written here shows up as a failed check.
    ///
    /// Not saved: the queues that only exist while a turn is being resolved (production
    /// messages, pending combat replays, ASAT kills, bases and bridges waiting for a name).
    /// A game is saved on the player's turn, when those are empty.
    /// </remarks>
    public static class SaveGame
    {
        public const int FormatVersion = 1;
        public const string FileFilter = "Empire saved game (*.empire.json)|*.empire.json|All files (*.*)|*.*";

        /// <summary>Where saved games are kept: Documents\Empire Saves, created on first use.</summary>
        public static string SaveFolder
        {
            get
            {
                string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Empire Saves");
                Directory.CreateDirectory(folder);
                return folder;
            }
        }

        /// <summary>What a save file holds besides the game itself.</summary>
        public sealed class Loaded
        {
            public Game Game;
            public GameSettings Settings;
            public int TileSize;
            public List<GameMessage> Messages = new List<GameMessage>();
        }

        // ═════════════════════════ plain values, by reflection ═════════════════════════

        private static bool IsPlain(Type type) =>
            type == typeof(int) || type == typeof(double) || type == typeof(bool) || type == typeof(string)
            || type.IsEnum || type == typeof(TilePosition) || type == typeof(TilePosition?);

        private static IEnumerable<PropertyInfo> PlainProperties(object target) =>
            target.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(p => p.CanRead && p.CanWrite && p.GetIndexParameters().Length == 0
                            && p.GetSetMethod() != null && IsPlain(p.PropertyType))
                .OrderBy(p => p.Name, StringComparer.Ordinal);

        private static JsonNode Position(TilePosition position) => new JsonArray(position.X, position.Y);

        private static TilePosition Position(JsonNode node) => new TilePosition((int)node[0], (int)node[1]);

        private static JsonObject Plain(object target)
        {
            var bag = new JsonObject();
            foreach (PropertyInfo property in PlainProperties(target))
            {
                object value = property.GetValue(target);
                bag[property.Name] = value switch
                {
                    null => null,
                    int i => i,
                    double d => d,
                    bool b => b,
                    string s => s,
                    TilePosition p => Position(p),
                    Enum e => e.ToString(),
                    _ => throw new InvalidOperationException($"Unhandled plain type {property.PropertyType}")
                };
            }
            return bag;
        }

        private static void ApplyPlain(object target, JsonObject bag)
        {
            if (bag == null) return;
            foreach (PropertyInfo property in PlainProperties(target))
            {
                if (!bag.TryGetPropertyValue(property.Name, out JsonNode node))
                    continue;   // a save from before this property existed: keep the default

                Type type = property.PropertyType;
                object value;
                if (node == null) value = null;
                else if (type == typeof(int)) value = (int)node;
                else if (type == typeof(double)) value = (double)node;
                else if (type == typeof(bool)) value = (bool)node;
                else if (type == typeof(string)) value = (string)node;
                else if (type == typeof(TilePosition) || type == typeof(TilePosition?)) value = Position(node);
                else value = Enum.Parse(type, (string)node);

                if (value == null && type.IsValueType && Nullable.GetUnderlyingType(type) == null)
                    continue;
                property.SetValue(target, value);
            }
        }

        // A list that was null is written as null and comes back null
        private static JsonArray Positions(IEnumerable<TilePosition> positions)
        {
            if (positions == null) return null;
            var array = new JsonArray();
            foreach (TilePosition position in positions)
                array.Add(Position(position));
            return array;
        }

        private static List<TilePosition> Positions(JsonNode node) =>
            node == null ? null : node.AsArray().Select(Position).ToList();

        // ═════════════════════════ saving ═════════════════════════

        public static void Save(string path, Game game, GameSettings settings, IEnumerable<GameMessage> messages, int tileSize)
        {
            File.WriteAllText(path, ToJson(game, settings, messages, tileSize));
        }

        // Writing a JsonNode with options needs a resolver named, even though none is used
        private static readonly JsonSerializerOptions Indented = new JsonSerializerOptions
        {
            WriteIndented = true,
            TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver()
        };

        public static string ToJson(Game game, GameSettings settings, IEnumerable<GameMessage> messages, int tileSize)
        {
            var units = new Registry<Unit>();
            var structures = new Registry<Structure>();
            CollectEverything(game, units, structures);

            var root = new JsonObject
            {
                ["format"] = FormatVersion,
                ["tileSize"] = tileSize,
                ["settings"] = WriteSettings(settings),
                ["game"] = WriteGame(game, units, structures),
                ["log"] = WriteLog(messages)
            };
            return root.ToJsonString(Indented);
        }

        // Objects in the order they were first met; an object's number is its position.
        private sealed class Registry<T> where T : class
        {
            public readonly List<T> Items = new List<T>();
            private readonly Dictionary<T, int> index = new Dictionary<T, int>(ReferenceEqualityComparer.Instance);

            public void Add(T item)
            {
                if (item == null || index.ContainsKey(item)) return;
                index[item] = Items.Count;
                Items.Add(item);
            }

            public void AddAll(IEnumerable<T> items)
            {
                if (items == null) return;
                foreach (T item in items) Add(item);
            }

            public JsonNode Ref(T item) => item != null && index.TryGetValue(item, out int i) ? JsonValue.Create(i) : null;

            public JsonArray Refs(IEnumerable<T> items)
            {
                var array = new JsonArray();
                foreach (T item in items ?? Enumerable.Empty<T>())
                    if (item != null && index.TryGetValue(item, out int i)) array.Add(i);
                return array;
            }
        }

        // Every unit and structure the game can reach, wherever it is held.
        private static void CollectEverything(Game game, Registry<Unit> units, Registry<Structure> structures)
        {
            foreach (Player player in game.Players)
            {
                units.AddAll(player.Units);
                structures.AddAll(player.Structures);
            }

            for (int y = 0; y < game.Map.Height; y++)
                for (int x = 0; x < game.Map.Width; x++)
                {
                    Tile tile = game.Map.GetTile(new TilePosition(x, y));
                    structures.Add(tile.Structure);
                    units.AddAll(tile.Units);
                }

            foreach (Player player in game.Players)
            {
                structures.AddAll(player.LostStructures);
                foreach (RehomeTransitOrder order in player.RehomeTransitOrders)
                {
                    units.AddAll(order.Units);
                    structures.Add(order.Source);
                    structures.Add(order.Destination);
                }
            }

            foreach (AutomaticOrder order in game.AutomaticOrdersQueue)
            {
                units.Add(order.Unit);
                units.AddAll(order.Escorts);
                units.Add(order.TankerUnit);
            }

            // Storage and cargo can hold units that are in no other list; these loops grow
            // the registries while walking them, so they also pick up what those hold.
            for (int i = 0; i < structures.Items.Count; i++)
            {
                switch (structures.Items[i])
                {
                    case Base b:
                        units.AddAll(b.Airport); units.AddAll(b.MotorPool); units.AddAll(b.Barracks); units.AddAll(b.Shipyard);
                        units.AddAll(b.UnitsBeingRepaired.Keys);
                        break;
                    case City c:
                        units.AddAll(c.Airport); units.AddAll(c.MotorPool); units.AddAll(c.Barracks);
                        units.AddAll(c.UnitsBeingRepaired.Keys);
                        break;
                }
            }
            for (int i = 0; i < units.Items.Count; i++)
            {
                Unit unit = units.Items[i];
                units.Add(unit.CarriedBy);
                units.Add(unit.CurrentOrders?.TargetUnit);
                if (unit is Carrier carrier) units.AddAll(carrier.DockedAircraft);
                if (unit is Transport transport) units.AddAll(transport.LoadedUnits);
            }
        }

        private static JsonObject WriteSettings(GameSettings settings)
        {
            JsonObject node = Plain(settings);
            var personalities = new JsonArray();
            foreach (AIPersonality personality in settings.AIPersonalities ?? new List<AIPersonality>())
                personalities.Add(Plain(personality));
            node["AIPersonalities"] = personalities;
            return node;
        }

        private static JsonArray WriteLog(IEnumerable<GameMessage> messages)
        {
            var log = new JsonArray();
            // The last few hundred lines are plenty to pick the story back up
            foreach (GameMessage message in (messages ?? Enumerable.Empty<GameMessage>()).Reverse().Take(300).Reverse())
            {
                var entry = new JsonObject
                {
                    ["text"] = message.Text,
                    ["type"] = message.Type.ToString(),
                    ["icon"] = message.IconKey,
                    ["divider"] = message.IsDivider
                };
                if (message.Location.HasValue) entry["at"] = Position(message.Location.Value);
                log.Add(entry);
            }
            return log;
        }

        private static JsonObject WriteGame(Game game, Registry<Unit> units, Registry<Structure> structures)
        {
            JsonObject node = Plain(game);
            var pool = new JsonObject();
            foreach (var pair in game.MarketPool) pool[pair.Key.ToString()] = pair.Value;
            node["marketPool"] = pool;
            (int nextUnit, int nextStructure) = game.IdCounters;
            node["nextUnitId"] = nextUnit;
            node["nextStructureId"] = nextStructure;
            node["map"] = WriteMap(game.Map, units, structures);
            node["units"] = new JsonArray(units.Items.Select(u => (JsonNode)WriteUnit(u, units)).ToArray());
            node["structures"] = new JsonArray(structures.Items.Select(s => (JsonNode)WriteStructure(s, units)).ToArray());
            node["players"] = new JsonArray(game.Players.Select(p => (JsonNode)WritePlayer(p, game.Map, units, structures)).ToArray());
            node["automaticOrders"] = new JsonArray(game.AutomaticOrdersQueue.Select(o => (JsonNode)WriteAutomaticOrder(o, units)).ToArray());
            return node;
        }

        // One character per tile, row by row, keeps a 150 x 150 map to a few lines
        private static string Grid(Map map, Func<Tile, int> digit)
        {
            var text = new System.Text.StringBuilder(map.Width * map.Height);
            for (int y = 0; y < map.Height; y++)
                for (int x = 0; x < map.Width; x++)
                    text.Append((char)('0' + digit(map.GetTile(new TilePosition(x, y)))));
            return text.ToString();
        }

        private static JsonObject WriteMap(Map map, Registry<Unit> units, Registry<Structure> structures)
        {
            var owners = new JsonArray();
            var contents = new JsonArray();
            for (int y = 0; y < map.Height; y++)
                for (int x = 0; x < map.Width; x++)
                {
                    Tile tile = map.GetTile(new TilePosition(x, y));
                    owners.Add(tile.OwnerId);

                    // Only tiles that hold something get an entry
                    if (tile.Structure == null && tile.Units.Count == 0 && !tile.HasBridge) continue;
                    var entry = new JsonObject { ["at"] = Position(tile.Position) };
                    if (tile.Structure != null) entry["structure"] = structures.Ref(tile.Structure);
                    if (tile.Units.Count > 0) entry["units"] = units.Refs(tile.Units);     // in stacking order
                    if (tile.HasBridge) { entry["bridge"] = true; entry["bridgeName"] = tile.BridgeName; }
                    contents.Add(entry);
                }

            return new JsonObject
            {
                ["width"] = map.Width,
                ["height"] = map.Height,
                ["terrain"] = Grid(map, t => (int)t.Terrain),
                ["resource"] = Grid(map, t => (int)t.Resource),
                ["owner"] = owners,
                ["contents"] = contents
            };
        }

        private static JsonObject WriteUnit(Unit unit, Registry<Unit> units)
        {
            JsonObject node = Plain(unit);
            node["type"] = unit.GetType().Name;
            node["carriedBy"] = units.Ref(unit.CarriedBy);

            if (unit.CurrentOrders != null)
            {
                JsonObject orders = Plain(unit.CurrentOrders);
                orders["patrolWaypoints"] = Positions(unit.CurrentOrders.PatrolWaypoints);
                orders["targetUnit"] = units.Ref(unit.CurrentOrders.TargetUnit);
                node["orders"] = orders;
            }

            if (unit is Bomber bomber) node["flightPath"] = Positions(bomber.FlightPath);
            if (unit is Carrier carrier) node["docked"] = units.Refs(carrier.DockedAircraft);
            if (unit is Transport transport) node["loaded"] = units.Refs(transport.LoadedUnits);
            return node;
        }

        private static JsonArray WriteQueue(IEnumerable<UnitProductionOrder> queue)
        {
            var array = new JsonArray();
            foreach (UnitProductionOrder order in queue)
            {
                var cost = new JsonObject();
                foreach (var pair in order.Cost) cost[pair.Key.ToString()] = pair.Value;
                var entry = new JsonObject
                {
                    ["unitType"] = order.UnitType.Name,
                    ["displayName"] = order.DisplayName,
                    ["totalCost"] = order.TotalCost,
                    ["cost"] = cost
                };
                if (order is MainWindow.SatelliteProductionOrder satellite) entry["orbit"] = satellite.OrbitType.ToString();
                array.Add(entry);
            }
            return array;
        }

        private static JsonArray WriteRepairs(Dictionary<Unit, int> repairs, Registry<Unit> units)
        {
            var array = new JsonArray();
            foreach (var pair in repairs)
                array.Add(new JsonObject { ["unit"] = units.Ref(pair.Key), ["turns"] = pair.Value });
            return array;
        }

        private static JsonObject WriteStructure(Structure structure, Registry<Unit> units)
        {
            JsonObject node = Plain(structure);
            node["type"] = structure.GetType().Name;

            switch (structure)
            {
                case Base b:
                    node["airport"] = units.Refs(b.Airport);
                    node["motorPool"] = units.Refs(b.MotorPool);
                    node["barracks"] = units.Refs(b.Barracks);
                    node["shipyard"] = units.Refs(b.Shipyard);
                    node["queue"] = WriteQueue(b.ProductionQueue);
                    node["repairs"] = WriteRepairs(b.UnitsBeingRepaired, units);
                    break;
                case City c:
                    node["airport"] = units.Refs(c.Airport);
                    node["motorPool"] = units.Refs(c.MotorPool);
                    node["barracks"] = units.Refs(c.Barracks);
                    node["queue"] = WriteQueue(c.ProductionQueue);
                    node["repairs"] = WriteRepairs(c.UnitsBeingRepaired, units);
                    break;
                case Mine m:
                    node["supplyPath"] = Positions(m.SupplyPath);
                    break;
            }
            return node;
        }

        private static JsonObject Counts<TKey>(IDictionary<TKey, int> values)
        {
            var node = new JsonObject();
            foreach (var pair in values) node[pair.Key.ToString()] = pair.Value;
            return node;
        }

        private static JsonObject WritePlayer(Player player, Map map, Registry<Unit> units, Registry<Structure> structures)
        {
            JsonObject node = Plain(player);
            node["units"] = units.Refs(player.Units);
            node["structures"] = structures.Refs(player.Structures);
            node["lostStructures"] = structures.Refs(player.LostStructures);
            node["personality"] = player.Personality == null ? null : Plain(player.Personality);
            node["statistics"] = Plain(player.Statistics);
            node["stockpile"] = Counts(player.Stockpile);
            node["unitsLostTo"] = Counts(player.UnitsLostToPlayer);
            node["aggression"] = Counts(player.AggressionLevelTowardsPlayer);
            node["orbits"] = new JsonArray(player.DeployedOrbitTypes.OrderBy(o => o).Select(o => (JsonNode)o.ToString()).ToArray());

            var accumulators = new JsonObject();
            foreach (var pair in player.ResourceAccumulators) accumulators[pair.Key.ToString()] = pair.Value;
            node["accumulators"] = accumulators;
            var ceilings = new JsonObject();
            foreach (var pair in player.MarketCeiling) ceilings[pair.Key.ToString()] = pair.Value;
            node["marketCeiling"] = ceilings;
            var credit = new JsonObject();
            foreach (var pair in player.UpkeepCredit) credit[pair.Key.ToString()] = pair.Value;
            node["upkeepCredit"] = credit;

            // Fog of war as one digit per tile: 0 for a tile with no entry, otherwise the level + 1
            node["fog"] = Grid(map, t => player.FogOfWar.TryGetValue(t.Position, out VisibilityLevel level) ? (int)level + 1 : 0);

            var transit = new JsonArray();
            foreach (RehomeTransitOrder order in player.RehomeTransitOrders)
            {
                JsonObject entry = Plain(order);
                entry["units"] = units.Refs(order.Units);
                entry["source"] = structures.Ref(order.Source);
                entry["destination"] = structures.Ref(order.Destination);
                transit.Add(entry);
            }
            node["rehome"] = transit;
            return node;
        }

        private static JsonObject WriteAutomaticOrder(AutomaticOrder order, Registry<Unit> units)
        {
            JsonObject node = Plain(order);
            node["unit"] = units.Ref(order.Unit);
            node["currentPath"] = Positions(order.CurrentPath);
            node["patrolWaypoints"] = Positions(order.PatrolWaypoints);
            node["escorts"] = units.Refs(order.Escorts);
            node["tanker"] = units.Ref(order.TankerUnit);
            return node;
        }

        // ═════════════════════════ loading ═════════════════════════

        private static readonly Dictionary<string, Type> UnitTypes = ConcreteTypes<Unit>();
        private static readonly Dictionary<string, Type> StructureTypes = ConcreteTypes<Structure>();

        private static Dictionary<string, Type> ConcreteTypes<T>() =>
            typeof(T).Assembly.GetTypes().Where(t => typeof(T).IsAssignableFrom(t) && !t.IsAbstract).ToDictionary(t => t.Name);

        public static Loaded Load(string path) => FromJson(File.ReadAllText(path));

        public static Loaded FromJson(string json)
        {
            JsonObject root = JsonNode.Parse(json)?.AsObject() ?? throw new InvalidDataException("The file is empty.");
            int format = (int?)root["format"] ?? 0;
            if (format != FormatVersion)
                throw new InvalidDataException($"This save is format {format}; this version of Empire reads format {FormatVersion}.");

            var loaded = new Loaded { TileSize = (int?)root["tileSize"] ?? 32 };

            loaded.Settings = new GameSettings();
            JsonObject settings = root["settings"].AsObject();
            ApplyPlain(loaded.Settings, settings);
            loaded.Settings.AIPersonalities = settings["AIPersonalities"].AsArray()
                .Select(p => ReadPersonality(p.AsObject())).ToList();

            loaded.Game = ReadGame(root["game"].AsObject());

            foreach (JsonNode entry in root["log"]?.AsArray() ?? new JsonArray())
            {
                var message = new GameMessage((string)entry["text"], Enum.Parse<MessageType>((string)entry["type"]))
                {
                    IconKey = (string)entry["icon"],
                    IsDivider = (bool)entry["divider"]
                };
                if (entry["at"] != null) message.Location = Position(entry["at"]);
                loaded.Messages.Add(message);
            }
            return loaded;
        }

        private static AIPersonality ReadPersonality(JsonObject node)
        {
            var personality = new AIPersonality((string)node["Name"], Enum.Parse<AIPlaystyle>((string)node["Playstyle"]));
            ApplyPlain(personality, node);
            return personality;
        }

        private static List<T> Pick<T>(JsonNode refs, List<T> all) where T : class =>
            refs == null ? new List<T>() : refs.AsArray().Select(r => all[(int)r]).ToList();

        private static T One<T>(JsonNode reference, List<T> all) where T : class =>
            reference == null ? null : all[(int)reference];

        private static Game ReadGame(JsonObject node)
        {
            JsonObject mapNode = node["map"].AsObject();
            int width = (int)mapNode["width"], height = (int)mapNode["height"];
            JsonArray playerNodes = node["players"].AsArray();

            var game = new Game(width, height, playerNodes.Count, 0, 0, 0);
            ApplyPlain(game, node);
            if (node["marketPool"] is JsonObject savedPool)   // a save from before the market keeps the opening stock
            {
                game.MarketPool.Clear();
                foreach (var pair in savedPool) game.MarketPool[Enum.Parse<ResourceType>(pair.Key)] = (int)pair.Value;
            }
            game.IdCounters = ((int)node["nextUnitId"], (int)node["nextStructureId"]);

            // 1. Make every unit and structure, with its plain values; links come after,
            //    once everything they could point at exists.
            JsonArray unitNodes = node["units"].AsArray(), structureNodes = node["structures"].AsArray();
            var units = unitNodes.Select(u => (Unit)Activator.CreateInstance(UnitTypes[(string)u["type"]])).ToList();
            var structures = structureNodes.Select(MakeStructure).ToList();

            for (int i = 0; i < units.Count; i++)
                ReadUnit(units[i], unitNodes[i].AsObject(), units);
            for (int i = 0; i < structures.Count; i++)
                ReadStructure(structures[i], structureNodes[i].AsObject(), units);

            // 2. The map
            string terrain = (string)mapNode["terrain"], resource = (string)mapNode["resource"];
            JsonArray owners = mapNode["owner"].AsArray();
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    int i = y * width + x;
                    Tile tile = game.Map.GetTile(new TilePosition(x, y));
                    tile.Terrain = (TerrainType)(terrain[i] - '0');
                    tile.Resource = (ResourceType)(resource[i] - '0');
                    tile.OwnerId = (int)owners[i];
                }
            foreach (JsonNode entry in mapNode["contents"].AsArray())
            {
                Tile tile = game.Map.GetTile(Position(entry["at"]));
                tile.Structure = One(entry["structure"], structures);
                tile.Units.AddRange(Pick(entry["units"], units));
                if ((bool?)entry["bridge"] == true)
                {
                    tile.HasBridge = true;
                    tile.BridgeName = (string)entry["bridgeName"];
                }
            }

            // 3. Players
            for (int i = 0; i < playerNodes.Count; i++)
                ReadPlayer(game.Players[i], playerNodes[i].AsObject(), game.Map, units, structures);

            // 4. Orders that run across turns
            foreach (JsonNode entry in node["automaticOrders"].AsArray())
            {
                JsonObject o = entry.AsObject();
                var order = new AutomaticOrder(One(o["unit"], units), default, AutomaticOrderType.None);
                ApplyPlain(order, o);
                order.CurrentPath = Positions(o["currentPath"]);
                order.PatrolWaypoints = Positions(o["patrolWaypoints"]);
                order.Escorts = Pick(o["escorts"], units);
                order.TankerUnit = One(o["tanker"], units);
                game.AutomaticOrdersQueue.Enqueue(order);
            }

            // A game saved before units had homes (Upkeep)
            Upkeep.AssignMissingHomes(game);
            return game;
        }

        private static Structure MakeStructure(JsonNode node)
        {
            string type = (string)node["type"];
            // A mine takes its resource in its constructor
            return type == nameof(Mine)
                ? new Mine(Enum.Parse<ResourceType>((string)node["Resource"]))
                : (Structure)Activator.CreateInstance(StructureTypes[type]);
        }

        private static void ReadUnit(Unit unit, JsonObject node, List<Unit> units)
        {
            ApplyPlain(unit, node);
            unit.CarriedBy = One(node["carriedBy"], units);

            if (node["orders"] is JsonObject orders)
            {
                unit.CurrentOrders = new Orders();
                ApplyPlain(unit.CurrentOrders, orders);
                unit.CurrentOrders.PatrolWaypoints = Positions(orders["patrolWaypoints"]);
                unit.CurrentOrders.TargetUnit = One(orders["targetUnit"], units);
            }

            if (unit is Bomber bomber) bomber.FlightPath = Positions(node["flightPath"]);
            if (unit is Carrier carrier) carrier.DockedAircraft = Pick(node["docked"], units).Cast<AirUnit>().ToList();
            if (unit is Transport transport) transport.LoadedUnits = Pick(node["loaded"], units).Cast<LandUnit>().ToList();
        }

        private static Queue<UnitProductionOrder> ReadQueue(JsonNode node)
        {
            var queue = new Queue<UnitProductionOrder>();
            foreach (JsonNode entry in node?.AsArray() ?? new JsonArray())
            {
                Type unitType = UnitTypes[(string)entry["unitType"]];
                string displayName = (string)entry["displayName"];
                var cost = new Dictionary<ResourceType, int>();
                foreach (var pair in entry["cost"].AsObject())
                    cost[Enum.Parse<ResourceType>(pair.Key)] = (int)pair.Value;

                UnitProductionOrder order = entry["orbit"] != null
                    ? new MainWindow.SatelliteProductionOrder(unitType, displayName, Enum.Parse<OrbitType>((string)entry["orbit"]))
                    : new UnitProductionOrder(unitType, cost, displayName);
                order.Cost = cost;
                order.TotalCost = (int)entry["totalCost"];
                queue.Enqueue(order);
            }
            return queue;
        }

        private static Dictionary<Unit, int> ReadRepairs(JsonNode node, List<Unit> units)
        {
            var repairs = new Dictionary<Unit, int>();
            foreach (JsonNode entry in node?.AsArray() ?? new JsonArray())
                repairs[One(entry["unit"], units)] = (int)entry["turns"];
            return repairs;
        }

        private static void ReadStructure(Structure structure, JsonObject node, List<Unit> units)
        {
            ApplyPlain(structure, node);
            switch (structure)
            {
                case Base b:
                    b.Airport = Pick(node["airport"], units).Cast<AirUnit>().ToList();
                    b.MotorPool = Pick(node["motorPool"], units);
                    b.Barracks = Pick(node["barracks"], units).Cast<LandUnit>().ToList();
                    b.Shipyard = Pick(node["shipyard"], units).Cast<SeaUnit>().ToList();
                    b.ProductionQueue = ReadQueue(node["queue"]);
                    b.UnitsBeingRepaired = ReadRepairs(node["repairs"], units);
                    break;
                case City c:
                    c.Airport = Pick(node["airport"], units).Cast<AirUnit>().ToList();
                    c.MotorPool = Pick(node["motorPool"], units);
                    c.Barracks = Pick(node["barracks"], units).Cast<LandUnit>().ToList();
                    c.ProductionQueue = ReadQueue(node["queue"]);
                    c.UnitsBeingRepaired = ReadRepairs(node["repairs"], units);
                    break;
                case Mine m:
                    m.SupplyPath = Positions(node["supplyPath"]);
                    break;
            }
        }

        private static void ReadCounts<TKey>(JsonNode node, IDictionary<TKey, int> into, Func<string, TKey> key)
        {
            into.Clear();
            foreach (var pair in node?.AsObject() ?? new JsonObject())
                into[key(pair.Key)] = (int)pair.Value;
        }

        private static void ReadPlayer(Player player, JsonObject node, Map map, List<Unit> units, List<Structure> structures)
        {
            ApplyPlain(player, node);
            player.Units = Pick(node["units"], units);
            player.Structures = Pick(node["structures"], structures);
            player.LostStructures = Pick(node["lostStructures"], structures);
            player.Personality = node["personality"] is JsonObject personality ? ReadPersonality(personality) : null;
            ApplyPlain(player.Statistics, node["statistics"]?.AsObject());

            ReadCounts(node["stockpile"], player.Stockpile, Enum.Parse<ResourceType>);
            ReadCounts(node["unitsLostTo"], player.UnitsLostToPlayer, int.Parse);
            ReadCounts(node["aggression"], player.AggressionLevelTowardsPlayer, int.Parse);

            player.DeployedOrbitTypes = new HashSet<OrbitType>(
                (node["orbits"]?.AsArray() ?? new JsonArray()).Select(o => Enum.Parse<OrbitType>((string)o)));

            player.ResourceAccumulators.Clear();
            foreach (var pair in node["accumulators"]?.AsObject() ?? new JsonObject())
                player.ResourceAccumulators[Enum.Parse<ResourceType>(pair.Key)] = (double)pair.Value;
            player.MarketCeiling.Clear();
            foreach (var pair in node["marketCeiling"]?.AsObject() ?? new JsonObject())
                player.MarketCeiling[Enum.Parse<ResourceType>(pair.Key)] = (int)pair.Value;
            player.UpkeepCredit.Clear();
            foreach (var pair in node["upkeepCredit"]?.AsObject() ?? new JsonObject())
                player.UpkeepCredit[Enum.Parse<ResourceType>(pair.Key)] = (double)pair.Value;

            player.FogOfWar.Clear();
            string fog = (string)node["fog"];
            for (int y = 0; y < map.Height; y++)
                for (int x = 0; x < map.Width; x++)
                {
                    int digit = fog[y * map.Width + x] - '0';
                    if (digit > 0)
                        player.FogOfWar[new TilePosition(x, y)] = (VisibilityLevel)(digit - 1);
                }

            player.RehomeTransitOrders = new List<RehomeTransitOrder>();
            foreach (JsonNode entry in node["rehome"]?.AsArray() ?? new JsonArray())
            {
                JsonObject o = entry.AsObject();
                var order = new RehomeTransitOrder(Pick(o["units"], units), One(o["source"], structures), One(o["destination"], structures), 0);
                ApplyPlain(order, o);
                player.RehomeTransitOrders.Add(order);
            }
        }
    }
}
