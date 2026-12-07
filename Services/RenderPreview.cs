using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows.Media.Imaging;

namespace EmpireGame
{
    /// <summary>
    /// Developer aid behind <c>Empire.exe --render-preview &lt;folder&gt;</c>. Renders a small hand-made
    /// map that contains every terrain, a coastline, a bridge, all three fog levels and a sample of
    /// units and structures through the real <see cref="MapRenderer"/>, and writes PNGs, so map
    /// drawing can be inspected without playing a game. Also times full renders of a 100x100 map.
    /// No window is shown.
    /// </summary>
    public static class RenderPreview
    {
        private static readonly int[] TileSizes = { 16, 32, 64 };

        public static void Run(string folder)
        {
            Directory.CreateDirectory(folder);
            var report = new StringBuilder();

            foreach (int tileSize in TileSizes)
            {
                Game game = BuildSampleGame();
                var renderer = new MapRenderer(game, tileSize);
                Save(renderer.RenderMap(game.Players[0]), Path.Combine(folder, $"map_{tileSize}.png"));

                if (tileSize == 32)
                {
                    renderer.ShowGrid = false;
                    Save(renderer.RenderMap(game.Players[0]), Path.Combine(folder, "map_32_nogrid.png"));
                }
            }

            SaveCombatWindow(Path.Combine(folder, "combat_window.png"));
            SaveIconSheet(Path.Combine(folder, "icons.png"));
            SaveStartForm(Path.Combine(folder, "start_form.png"), new StartChoices());
            SaveStartForm(Path.Combine(folder, "start_form_7.png"), new StartChoices { Opponents = 7 });   // the tallest it gets
            SaveSplash(Path.Combine(folder, "splash.png"));
            SaveMarketWindow(Path.Combine(folder, "market_window.png"));
            SaveMainWindow(Path.Combine(folder, "window_structure.png"), showStructure: true);
            SaveMainWindow(Path.Combine(folder, "window_unit.png"), showStructure: false);
            SaveMainWindow(Path.Combine(folder, "window_bombsight.png"), showStructure: false, bombSight: true);
            SaveMainWindow(Path.Combine(folder, "window_deficit.png"), showStructure: false, deficit: true);

            report.AppendLine(TimeRenders());
            File.WriteAllText(Path.Combine(folder, "timing.txt"), report.ToString());
        }

        /// <summary>
        /// Generates real games across map types, sizes and player counts and reports how
        /// far apart the players' starting cities are, to starts.txt. Distance is in tiles,
        /// the larger of the x and y gaps. "lost" counts starting cities that are in a
        /// player's list but no longer on the map (another start was placed on top).
        /// </summary>
        public static void MeasureStarts(string folder)
        {
            Directory.CreateDirectory(folder);
            const int gamesPerCase = 12;
            var report = new StringBuilder();
            report.AppendLine("map type            size  players   closest pair: min / median    under 8 tiles   lost cities");

            foreach (MapType mapType in Enum.GetValues(typeof(MapType)))
                foreach (int size in new[] { 50, 100 })
                    foreach (int opponents in new[] { 1, 3, 7 })
                    {
                        var closest = new System.Collections.Generic.List<int>();
                        int lost = 0, failed = 0;
                        for (int run = 0; run < gamesPerCase; run++)
                        {
                            try
                            {
                                var settings = new GameSettings { MapType = mapType, MapSize = size, NumberOfOpponents = opponents, InitialTileSize = 16 };
                                Game game = new MainWindow(settings).PreviewGame;

                                var cities = new System.Collections.Generic.List<TilePosition>();
                                foreach (Player player in game.Players)
                                    foreach (Structure s in player.Structures)
                                    {
                                        cities.Add(s.Position);
                                        if (!ReferenceEquals(game.Map.GetTile(s.Position).Structure, s)) lost++;
                                    }

                                int best = int.MaxValue;
                                for (int a = 0; a < cities.Count; a++)
                                    for (int b = a + 1; b < cities.Count; b++)
                                        best = Math.Min(best, Math.Max(Math.Abs(cities[a].X - cities[b].X), Math.Abs(cities[a].Y - cities[b].Y)));
                                closest.Add(best);
                            }
                            catch (Exception)
                            {
                                failed++;
                            }
                        }

                        closest.Sort();
                        string spread = closest.Count == 0 ? "n/a" : $"{closest[0],3} / {closest[closest.Count / 2],3}";
                        int near = closest.FindAll(d => d < 8).Count;
                        report.AppendLine($"{mapType,-20}{size,4}  {opponents + 1,7}   {spread,24}    {near,2} of {closest.Count,2}        {lost,3}" +
                                          (failed > 0 ? $"   ({failed} games failed to start)" : ""));
                    }

            File.WriteAllText(Path.Combine(folder, "starts.txt"), report.ToString());
        }

        // The splash screen, fully faded in
        private static void SaveSplash(string path)
        {
            var window = new SplashWindow();
            window.ShowStill();
            var root = (System.Windows.FrameworkElement)window.Content;
            var size = new System.Windows.Size(window.Width, window.Height);
            root.Measure(size);
            root.Arrange(new System.Windows.Rect(size));
            root.UpdateLayout();
            var target = new RenderTargetBitmap((int)size.Width, (int)size.Height, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
            target.Render(root);
            Save(target, path);
            window.Close();
        }

        // The market window for a player with a mixed stockpile and one automatic rule set
        private static void SaveMarketWindow(string path)
        {
            var game = new Game(6, 6, 2, 0, 0, 0);
            Player player = game.Players[0];
            player.HasMarket = true;
            player.Gold = 37; player.Steel = 86; player.Oil = 12;
            player.SetResource(ResourceType.Uranium, 3);
            game.Players[1].Steel = 140; game.Players[1].Oil = 20;
            game.MarketPool[ResourceType.Steel] = 64; game.MarketPool[ResourceType.Oil] = 31;
            player.MarketCeiling[ResourceType.Steel] = 40;
            Place(game, new Army(), 0, 1, 1);
            Place(game, new Army(), 1, 4, 4);

            var window = new MarketWindow(game, player, null);
            var root = (System.Windows.FrameworkElement)window.Content;
            root.Measure(new System.Windows.Size(window.Width - 16, double.PositiveInfinity));
            var size = new System.Windows.Size(window.Width - 16, Math.Ceiling(root.DesiredSize.Height));
            root.Arrange(new System.Windows.Rect(size));
            root.UpdateLayout();

            var target = new RenderTargetBitmap((int)size.Width, (int)size.Height, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
            var backdrop = new System.Windows.Media.DrawingVisual();
            using (var context = backdrop.RenderOpen())
                context.DrawRectangle(window.Background, null, new System.Windows.Rect(size));
            target.Render(backdrop);
            target.Render(root);
            Save(target, path);
            window.Close();
        }

        // The Start Game dialog laid out off-screen at the size of its client area: the
        // window is 500 wide, and the frame takes about 16 of that. Its button row was once
        // wider than the room it had, which nothing but a look at the form would show.
        private static void SaveStartForm(string path, StartChoices choices)
        {
            var window = new StartGameForm(choices, rememberTo: null);   // given choices, never the player's own file
            var root = (System.Windows.FrameworkElement)window.Content;
            var size = new System.Windows.Size(window.Width - 16, window.Height - 39);
            root.Measure(size);
            root.Arrange(new System.Windows.Rect(size));
            root.UpdateLayout();

            var target = new RenderTargetBitmap((int)size.Width, (int)size.Height, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
            var backdrop = new System.Windows.Media.DrawingVisual();
            using (var context = backdrop.RenderOpen())
                context.DrawRectangle(window.Background, null, new System.Windows.Rect(size));
            target.Render(backdrop);
            target.Render(root);
            Save(target, path);
            window.Close();
        }

        // The combat window laid out off-screen, frozen after the second round of a made-up
        // fight. A layout check only: the animations cannot be seen in a still.
        private static void SaveCombatWindow(string path)
        {
            var game = new Game(4, 4, 2, 0, 0, 0);
            game.Players[0].Name = "Commander";
            game.Players[1].Name = "Rival";
            var attacker = Place(game, new Tank(), 0, 1, 1);
            var defender = Place(game, new Army(), 1, 2, 1);
            attacker.MaxLife = attacker.Life = 4;
            defender.MaxLife = defender.Life = 5;

            var result = new CombatResult
            {
                Attacker = attacker,
                Defender = defender,
                AttackerInitialLife = 4,
                DefenderInitialLife = 5,
                AttackerOriginalPosition = attacker.Position
            };
            result.Rounds.Add(new CombatRound { AttackerRoll = 71, AttackerScore = 78, DefenderRoll = 40, DefenderScore = 44, AttackerWon = true, AttackerLifeAfter = 4, DefenderLifeAfter = 4 });
            result.Rounds.Add(new CombatRound { AttackerRoll = 22, AttackerScore = 29, DefenderRoll = 88, DefenderScore = 92, AttackerWon = false, AttackerLifeAfter = 3, DefenderLifeAfter = 4 });

            var window = new CombatWindow(result, game.Players);
            window.ShowRoundForPreview(1);

            var root = (System.Windows.FrameworkElement)window.Content;
            var size = new System.Windows.Size(window.Width, window.Height);
            root.Measure(size);
            root.Arrange(new System.Windows.Rect(size));
            root.UpdateLayout();

            var target = new RenderTargetBitmap((int)size.Width, (int)size.Height, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
            target.Render(root);
            Save(target, path);
            window.Close();
        }

        // The whole main window with a small game in progress, laid out off-screen: the
        // message log with one message of each kind, the resource chips, and an info panel.
        private static void SaveMainWindow(string path, bool showStructure, bool bombSight = false, bool deficit = false)
        {
            var settings = new GameSettings { MapSize = 50, NumberOfOpponents = 1, InitialTileSize = bombSight ? 32 : 24, CommanderName = "Commander", Seed = 7 };
            var window = new MainWindow(settings);
            if (bombSight) window.PrepareBombSightPreview(reachForPreview: 8);
            else if (deficit) window.PrepareDeficitPreview();
            else window.PrepareForPreview(showStructure);

            var size = new System.Windows.Size(1600, 1000);
            var root = (System.Windows.FrameworkElement)window.Content;
            root.Measure(size);
            root.Arrange(new System.Windows.Rect(size));
            root.UpdateLayout();

            // Let queued work run (the pass that swaps emoji in the panels for icons), then
            // lay out again.
            System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
            root.UpdateLayout();

            var target = new RenderTargetBitmap((int)size.Width, (int)size.Height, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
            var backdrop = new System.Windows.Media.DrawingVisual();
            using (var context = backdrop.RenderOpen())
                context.DrawRectangle(new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(15, 20, 30)), null, new System.Windows.Rect(size));
            target.Render(backdrop);
            target.Render(root);
            Save(target, path);

            // The civic upgrades list is far down a scrolling panel and does not show in the
            // window still, so it gets one of its own
            if (showStructure)
            {
                System.Windows.FrameworkElement list = window.PreviewCivicUpgrades;
                int width = (int)Math.Ceiling(list.ActualWidth) + 24, height = (int)Math.Ceiling(list.ActualHeight) + 24;
                if (width > 24 && height > 24)
                {
                    var picture = new System.Windows.Media.DrawingVisual();
                    using (var context = picture.RenderOpen())
                    {
                        context.DrawRectangle(new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(22, 30, 46)), null, new System.Windows.Rect(0, 0, width, height));
                        context.DrawRectangle(new System.Windows.Media.VisualBrush(list) { Stretch = System.Windows.Media.Stretch.None }, null,
                            new System.Windows.Rect(12, 12, list.ActualWidth, list.ActualHeight));
                    }
                    var civic = new RenderTargetBitmap(width, height, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                    civic.Render(picture);
                    Save(civic, Path.Combine(Path.GetDirectoryName(path), "civic_upgrades.png"));
                }
            }
        }

        // Every icon in Themes/Icons.xaml on one sheet, with its key underneath.
        private static void SaveIconSheet(string path)
        {
            var icons = new System.Collections.Generic.List<(string name, System.Windows.Media.Geometry shape)>();
            foreach (System.Windows.ResourceDictionary dictionary in System.Windows.Application.Current.Resources.MergedDictionaries)
                foreach (object key in dictionary.Keys)
                    if (key is string name && name.StartsWith("Icon.") && dictionary[key] is System.Windows.Media.Geometry shape)
                        icons.Add((name.Substring(5), shape));
            icons.Sort((a, b) => string.CompareOrdinal(a.name, b.name));

            const int columns = 9, cell = 92, glyph = 44;
            int rows = (icons.Count + columns - 1) / columns;
            var visual = new System.Windows.Media.DrawingVisual();
            using (System.Windows.Media.DrawingContext context = visual.RenderOpen())
            {
                context.DrawRectangle(new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(22, 28, 40)), null,
                    new System.Windows.Rect(0, 0, columns * cell, rows * cell));
                var typeface = new System.Windows.Media.Typeface("Segoe UI");
                for (int i = 0; i < icons.Count; i++)
                {
                    double x = (i % columns) * cell, y = (i / columns) * cell;
                    context.PushTransform(new System.Windows.Media.TranslateTransform(x + (cell - glyph) / 2.0, y + 12));
                    context.PushTransform(new System.Windows.Media.ScaleTransform(glyph / 24.0, glyph / 24.0));
                    context.DrawGeometry(System.Windows.Media.Brushes.White, null, icons[i].shape);
                    context.Pop();
                    context.Pop();

                    var label = new System.Windows.Media.FormattedText(icons[i].name, System.Globalization.CultureInfo.InvariantCulture,
                        System.Windows.FlowDirection.LeftToRight, typeface, 11, System.Windows.Media.Brushes.LightGray, 1.0);
                    context.DrawText(label, new System.Windows.Point(x + (cell - label.Width) / 2, y + glyph + 20));
                }
            }

            var target = new RenderTargetBitmap(columns * cell, rows * cell, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
            target.Render(visual);
            Save(target, path);
        }

        private static void Save(BitmapSource bitmap, string path)
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var stream = File.Create(path);
            encoder.Save(stream);
        }

        // 20 full renders of a 100x100 map at 32 px, everything visible.
        private static string TimeRenders()
        {
            const int size = 100, tileSize = 32, runs = 20;
            var game = new Game(size, size, 2, 0, 0, 0);
            var rand = new Random(12345);
            for (int x = 0; x < size; x++)
                for (int y = 0; y < size; y++)
                {
                    var tile = game.Map.GetTile(new TilePosition(x, y));
                    // Coarse blobs of land in a sea, so coastlines are exercised too
                    bool land = Math.Sin(x * 0.21) + Math.Cos(y * 0.17) + Math.Sin((x + y) * 0.09) > 0.2;
                    if (!land) { tile.Terrain = TerrainType.Ocean; continue; }
                    int r = rand.Next(100);
                    tile.Terrain = r < 5 ? TerrainType.Mountain : r < 15 ? TerrainType.Hills
                                 : r < 35 ? TerrainType.Forest : TerrainType.Plains;
                    if (r > 95) Place(game, new Army(), 0, x, y);
                }
            MarkCoastalWater(game.Map);
            RevealAll(game, 0);

            var renderer = new MapRenderer(game, tileSize);
            renderer.RenderMap(game.Players[0]); // warm-up
            var watch = Stopwatch.StartNew();
            for (int i = 0; i < runs; i++)
                renderer.RenderMap(game.Players[0]);
            watch.Stop();
            return $"{runs} renders of {size}x{size} at {tileSize}px: {watch.ElapsedMilliseconds} ms total, " +
                   $"{watch.ElapsedMilliseconds / (double)runs:F1} ms each";
        }

        private static Game BuildSampleGame()
        {
            const int w = 26, h = 16;
            var game = new Game(w, h, 3, 0, 0, 0);
            Map map = game.Map;

            // An island with one band per terrain, a bay, a lake and a one-tile strait for a bridge
            void Fill(int x0, int y0, int x1, int y1, TerrainType t)
            {
                for (int x = x0; x <= x1; x++)
                    for (int y = y0; y <= y1; y++)
                        map.GetTile(new TilePosition(x, y)).Terrain = t;
            }
            Fill(2, 2, 22, 12, TerrainType.Plains);
            Fill(2, 2, 6, 5, TerrainType.Land);
            Fill(7, 2, 11, 6, TerrainType.Forest);
            Fill(12, 2, 16, 6, TerrainType.Hills);
            Fill(17, 2, 21, 6, TerrainType.Mountain);
            Fill(4, 8, 6, 10, TerrainType.Forest);
            Fill(14, 9, 15, 10, TerrainType.Hills);
            Fill(9, 9, 11, 10, TerrainType.Ocean);        // lake
            Fill(18, 7, 18, 12, TerrainType.Ocean);       // strait
            Fill(2, 12, 3, 12, TerrainType.Ocean);        // ragged corner
            Fill(22, 2, 22, 3, TerrainType.Ocean);
            Fill(1, 14, 3, 14, TerrainType.Plains);       // islet
            MarkCoastalWater(map);

            map.GetTile(new TilePosition(18, 9)).HasBridge = true;

            // Resources
            map.GetTile(new TilePosition(13, 4)).Resource = ResourceType.Steel;
            map.GetTile(new TilePosition(19, 5)).Resource = ResourceType.Uranium;
            map.GetTile(new TilePosition(5, 7)).Resource = ResourceType.Oil;
            map.GetTile(new TilePosition(8, 11)).Resource = ResourceType.Oil;
            game.Players[0].HasHighTechnology = true;

            // Structures
            AddStructure(game, typeof(City), 0, 4, 6);
            AddStructure(game, typeof(Base), 1, 20, 9);
            var damagedCity = AddStructure(game, typeof(City), 2, 13, 8);
            damagedCity.Life = damagedCity.MaxLife / 3;
            var mineTile = map.GetTile(new TilePosition(8, 11));
            var mine = new Mine(ResourceType.Oil) { StructureId = 900, OwnerId = 0, Position = mineTile.Position };
            mineTile.Structure = mine;
            mineTile.OwnerId = 0;
            mine.IsConnected = true;
            game.Players[0].Structures.Add(mine);
            map.GetTile(new TilePosition(13, 4)).OwnerId = 1;

            // A second mine of the viewer's whose supply line is cut, and an opponent's mine
            var cutTile = map.GetTile(new TilePosition(5, 7));
            var cutMine = new Mine(ResourceType.Oil) { StructureId = 901, OwnerId = 0, Position = cutTile.Position, IsConnected = false };
            cutTile.Structure = cutMine;
            cutTile.OwnerId = 0;
            game.Players[0].Structures.Add(cutMine);
            var enemyTile = map.GetTile(new TilePosition(13, 4));
            var enemyMine = new Mine(ResourceType.Steel) { StructureId = 902, OwnerId = 1, Position = enemyTile.Position };
            enemyMine.Life = enemyMine.MaxLife / 2;
            enemyTile.Structure = enemyMine;
            game.Players[1].Structures.Add(enemyMine);

            // Units: one of each kind that has its own look, plus veteran, damaged and stacked cases
            Place(game, new Army(), 0, 3, 3);
            Place(game, new Tank(), 0, 5, 3).IsVeteran = true;
            Place(game, new Artillery(), 0, 8, 7);
            Place(game, new AntiAircraft(), 0, 10, 7);
            Place(game, new Sapper(), 0, 6, 11);
            Place(game, new Miner(), 0, 7, 8);
            Place(game, new Spy(), 0, 9, 3);
            Place(game, new Fighter(), 0, 11, 4);
            Place(game, new Bomber(), 0, 12, 7);
            Place(game, new Tanker(), 0, 14, 7);
            var hurt = Place(game, new Tank(), 1, 16, 8);
            hurt.MaxLife = 4; hurt.Life = 1;
            Place(game, new Army(), 1, 19, 10);
            Place(game, new Army(), 1, 19, 10);          // stack of two
            Place(game, new Army(), 2, 15, 11).IsSleeping = true;   // an opponent's: no rest marker shown
            Place(game, new Army(), 0, 7, 3).IsSleeping = true;
            Place(game, new Tank(), 0, 8, 9).IsOnSentry = true;
            var garrison = Place(game, new Army(), 0, 4, 6);           // damaged unit standing on a city
            garrison.MaxLife = 3; garrison.Life = 1;
            for (int i = 0; i < 6; i++) Place(game, new Army(), 0, 12, 11);   // a stack of six
            Place(game, new Army(), 0, 16, 4);                         // ground unit under the orbiting satellite
            Place(game, new Destroyer(), 0, 1, 7);
            Place(game, new Submarine(), 0, 0, 9);
            Place(game, new Carrier(), 0, 1, 11);
            Place(game, new Battleship(), 1, 23, 6);
            Place(game, new PatrolBoat(), 1, 23, 9);
            Place(game, new Transport(), 2, 10, 14);
            var orbiter = new OrbitingSatellite();
            Place(game, orbiter, 0, 16, 4);
            Place(game, new GeosynchronousSatellite(), 0, 20, 3);
            Place(game, new ASATSatellite(), 1, 21, 11);

            // Fog: left part visible, a band explored, the right edge never seen
            for (int x = 0; x < w; x++)
                for (int y = 0; y < h; y++)
                {
                    if (x >= 24) continue;                                   // hidden
                    game.Players[0].FogOfWar[new TilePosition(x, y)] =
                        x >= 22 || y >= 15 ? VisibilityLevel.Explored : VisibilityLevel.Visible;
                }

            return game;
        }

        private static Structure AddStructure(Game game, Type type, int owner, int x, int y)
        {
            var pos = new TilePosition(x, y);
            Structure s = game.CreateStructure(type, pos, owner);
            game.Players[owner].Structures.Add(s);
            var tile = game.Map.GetTile(pos);
            tile.Structure = s;
            tile.OwnerId = owner;
            return s;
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

        private static void RevealAll(Game game, int player)
        {
            for (int x = 0; x < game.Map.Width; x++)
                for (int y = 0; y < game.Map.Height; y++)
                    game.Players[player].FogOfWar[new TilePosition(x, y)] = VisibilityLevel.Visible;
        }

        // Same rule the game's map generator applies: ocean touching land becomes coastal water.
        private static void MarkCoastalWater(Map map)
        {
            for (int x = 0; x < map.Width; x++)
                for (int y = 0; y < map.Height; y++)
                {
                    var tile = map.GetTile(new TilePosition(x, y));
                    if (tile.Terrain == TerrainType.Ocean && tile.IsCoastalWater(map))
                        tile.Terrain = TerrainType.CoastalWater;
                }
        }
    }
}
