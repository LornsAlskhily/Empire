using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;

namespace EmpireGame
{
    /// <summary>
    /// What the player last chose on the Start Game dialog, kept in a small file beside the
    /// saved games so the dialog opens the way it was left. Until this existed every game
    /// began from "Commander", Continents, 100x100 and three opponents, whatever had been
    /// picked the time before.
    ///
    /// The map seed is deliberately not kept: remembered, every new game would be the same
    /// map until the player noticed and cleared the box.
    ///
    /// Reading never fails: a missing, damaged or half-understood file gives the defaults
    /// for whatever it could not supply. A settings file must not be able to stop the game
    /// from starting.
    /// </summary>
    public class StartChoices
    {
        public string CommanderName = "Commander";
        public int MapType = (int)EmpireGame.MapType.Continents;
        public int MapSize = 100;
        public int Opponents = 3;
        public int Difficulty = (int)EmpireGame.Difficulty.Normal;
        public int Resources = (int)ResourceAbundance.Normal;
        public int StartingGold = 10, StartingSteel = 0, StartingOil = 0;
        public int TileSize = 32;
        public int AnimationDelay = 300;
        public List<string> Opponent = new List<string>();   // the personality chosen for each opponent place, by name

        public static string DefaultPath => Path.Combine(SaveGame.SaveFolder, "start-choices.json");

        private static readonly JsonSerializerOptions Indented =
            new JsonSerializerOptions { WriteIndented = true, TypeInfoResolver = new DefaultJsonTypeInfoResolver() };

        public static StartChoices From(GameSettings settings) => new StartChoices
        {
            CommanderName = settings.CommanderName,
            MapType = (int)settings.MapType,
            MapSize = settings.MapSize,
            Opponents = settings.NumberOfOpponents,
            Difficulty = (int)settings.Difficulty,
            Resources = (int)settings.ResourceAbundance,
            StartingGold = settings.StartingGold,
            StartingSteel = settings.StartingSteel,
            StartingOil = settings.StartingOil,
            TileSize = settings.InitialTileSize,
            AnimationDelay = settings.AnimationDelay,
            Opponent = (settings.AIPersonalities ?? new List<AIPersonality>()).Select(p => p.Name).ToList()
        };

        public string ToJson()
        {
            var node = new JsonObject
            {
                ["commanderName"] = CommanderName,
                ["mapType"] = MapType,
                ["mapSize"] = MapSize,
                ["opponents"] = Opponents,
                ["difficulty"] = Difficulty,
                ["resources"] = Resources,
                ["startingGold"] = StartingGold,
                ["startingSteel"] = StartingSteel,
                ["startingOil"] = StartingOil,
                ["tileSize"] = TileSize,
                ["animationDelay"] = AnimationDelay
            };
            var names = new JsonArray();
            foreach (string name in Opponent) names.Add(name);
            node["opponent"] = names;
            return node.ToJsonString(Indented);
        }

        public static StartChoices FromJson(string json)
        {
            var choices = new StartChoices();
            JsonObject node;
            try { node = JsonNode.Parse(json) as JsonObject; }
            catch (JsonException) { return choices; }
            if (node == null) return choices;

            // Each value by itself: one that is missing or of the wrong kind keeps its default
            int Whole(string key, int fallback)
            {
                try { return node[key] is JsonValue value && value.TryGetValue(out int number) ? number : fallback; }
                catch (Exception) { return fallback; }
            }

            try
            {
                if (node["commanderName"] is JsonValue name && name.TryGetValue(out string text) && !string.IsNullOrWhiteSpace(text))
                    choices.CommanderName = text.Trim();
            }
            catch (Exception) { }

            choices.MapType = Whole("mapType", choices.MapType);
            choices.MapSize = Whole("mapSize", choices.MapSize);
            choices.Opponents = Whole("opponents", choices.Opponents);
            choices.Difficulty = Whole("difficulty", choices.Difficulty);
            choices.Resources = Whole("resources", choices.Resources);
            choices.StartingGold = Math.Max(0, Whole("startingGold", choices.StartingGold));
            choices.StartingSteel = Math.Max(0, Whole("startingSteel", choices.StartingSteel));
            choices.StartingOil = Math.Max(0, Whole("startingOil", choices.StartingOil));
            choices.TileSize = Whole("tileSize", choices.TileSize);
            choices.AnimationDelay = Whole("animationDelay", choices.AnimationDelay);

            if (node["opponent"] is JsonArray names)
                foreach (JsonNode entry in names)
                {
                    try { choices.Opponent.Add(entry is JsonValue value && value.TryGetValue(out string who) ? who : null); }
                    catch (Exception) { choices.Opponent.Add(null); }
                }
            return choices;
        }

        /// <summary>The choices in the file, or the defaults when it is not there or cannot be read.</summary>
        public static StartChoices Load(string path = null)
        {
            try
            {
                path ??= DefaultPath;
                return File.Exists(path) ? FromJson(File.ReadAllText(path)) : new StartChoices();
            }
            catch (Exception)
            {
                return new StartChoices();
            }
        }

        /// <summary>Writes the file. False when it could not be written; the game goes on regardless.</summary>
        public bool Save(string path = null)
        {
            try
            {
                File.WriteAllText(path ?? DefaultPath, ToJson());
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }
    }
}
