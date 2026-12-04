using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using EmpireGame.Services;

namespace EmpireGame
{
    public partial class MainWindow : Window
    {
        private Game game;
        private MapRenderer mapRenderer;
        private AIController aiController;
        private Unit selectedUnit;
        private Structure selectedStructure;
        private bool isSelectingBomberTarget;
        private Bomber bomberForMission;
        private TilePosition? _pendingBombTarget;
        private List<Unit> _availableEscortUnits = new List<Unit>();
        // Bombing mission targeting (see BombSight): the tile under the pointer, where the
        // bomber would fly home to, and the drawing itself.
        private BombSight _bombSight;
        private TilePosition? _bombHoverTile;
        private TilePosition? _bombHome;

        private bool isSelectingGeosyncLocation;
        private GeosynchronousSatellite geosyncToPlace;

        private int TILE_SIZE = 32;
        private const int MIN_TILE_SIZE = 16;
        private const int MAX_TILE_SIZE = 64;

        private int currentUnitIndex = 0;
        private int currentStructureIndex = 0;

        private const int MAX_UNITS_PER_TILE = Game.MaxUnitsPerTile;

        private MessageLog messageLog;

        private bool isSelectingPatrolWaypoints;
        private Unit unitOnPatrol;
        private List<TilePosition> patrolWaypoints;
        private TilePosition patrolStartPosition;

        private GameSettings gameSettings;

        private bool isSelectingBridgeTarget;
        private Sapper sapperForBridge;

        private bool _suppressExitConfirmation = false;

        public MainWindow() : this(null)
        {
        }

        /// <param name="previewSettings">
        /// Null for a normal start (the start form is shown). The render-preview switch
        /// passes settings instead, to build a game with no dialogs so the window can be
        /// laid out and captured off-screen.
        /// </param>
        internal MainWindow(GameSettings previewSettings)
        {
            InitializeComponent();

            // Section headers and buttons written with an emoji in the XAML get the
            // matching vector icon instead (see Glyphs).
            Glyphs.ApplyToTree(this);
            ApplyShortcutTooltips();
            IncludeTankerCheckbox.Checked += (_, _) => TankerChoiceChanged();
            IncludeTankerCheckbox.Unchecked += (_, _) => TankerChoiceChanged();
            HydrogenBombCheckbox.Checked += (_, _) => RefreshBombSight();
            HydrogenBombCheckbox.Unchecked += (_, _) => RefreshBombSight();

            if (previewSettings != null)
            {
                _suppressExitConfirmation = true;
                gameSettings = previewSettings;
                InitializeGame();
                return;
            }

            // Show start game form (branding is merged into its header)
            StartGameForm startForm = new StartGameForm();
            if (startForm.ShowDialog() == true)
            {
                StartFrom(startForm);
            }
            else
            {
                // User cancelled, close the game
                Close();
            }
        }

        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            base.OnClosing(e);
            if (!_suppressExitConfirmation && game != null)
            {
                var result = MessageDialog.Confirm(this, "Are you sure you want to exit?", "Confirm Exit");
                if (!result)
                    e.Cancel = true;
            }
        }

        private void InitializeGame()
        {
            messageLog = new MessageLog();

            // A placement left pending in the previous game must not carry over
            isSelectingGeosyncLocation = false;
            geosyncToPlace = null;

            // Use settings from the start form
            int mapSize = gameSettings.MapSize;
            int playerCount = gameSettings.NumberOfOpponents + 1; // +1 for human player
            TILE_SIZE = gameSettings.InitialTileSize;

            // No seed asked for: choose one, and keep it, so this map can be had again
            if (gameSettings.Seed <= 0)
                gameSettings.Seed = Random.Shared.Next(1, int.MaxValue);

            game = new Game(mapSize, mapSize, playerCount,
                gameSettings.StartingGold,
                gameSettings.StartingSteel,
                gameSettings.StartingOil);

            // Difficulty gives the AI an income advantage (Easy 0.75x .. Expert 1.5x; Normal = none)
            game.AIIncomeMultiplier = gameSettings.GetAIBonusMultiplier();

            // Set player name
            game.Players[0].Name = gameSettings.CommanderName;

            // Update AI players with their personalities (don't create new players!)
            for (int i = 1; i < playerCount; i++)
            {
                Player aiPlayer = game.Players[i]; // Use existing player

                // Assign personality from settings
                if (gameSettings.AIPersonalities != null && i - 1 < gameSettings.AIPersonalities.Count)
                {
                    aiPlayer.Personality = gameSettings.AIPersonalities[i - 1];
                    aiPlayer.Name = aiPlayer.Personality.Name;
                }
                else
                {
                    aiPlayer.Personality = new AIPersonality($"AI Commander {i}", AIPlaystyle.Balanced);
                    aiPlayer.Name = aiPlayer.Personality.Name;
                }
            }

            // Assign commander city name sets to all players
            EmpireGame.Services.CommanderCityNames.AssignToPlayers(game.Players);

            GenerateMap();

            mapRenderer = new MapRenderer(game, TILE_SIZE) { ShowGrid = showGrid };
            _effectsLayer?.Children.Clear(); // nothing left playing from a previous game
            _slidingUnit = null;
            _slidingVisual = null;
            _hiddenUnits.Clear();
            _oddsPopup = null;
            _oddsTile = new TilePosition(-1, -1);

            aiController = new AIController(game);

            foreach (Player player in game.Players)
            {
                player.UpdateVision(game.Map);
            }

            // Verify all players have structures
            for (int i = 0; i < game.Players.Count; i++)
            {
                Player p = game.Players[i];
                System.Diagnostics.Debug.WriteLine($"Player {i} ({p.Name}): {p.Structures.Count} structures, {p.Units.Count} units");
                foreach (Structure structure in p.Structures)
                {
                    System.Diagnostics.Debug.WriteLine($"  - {structure.GetName()} at ({structure.Position.X}, {structure.Position.Y})");
                }
            }

            EndTurnButton.ApplyTemplate();

            messageLog.AddMessage($"Welcome, {gameSettings.CommanderName}!", MessageType.Success);
            messageLog.AddMessage($"Empire Game initialized on {gameSettings.MapType} map.", MessageType.Success);

            // The first thing on the ticker in a new game. It needs the window laid out
            // (the crawl measures the bar), so it waits for that when the window is new.
            string welcome = NewsDesk.Welcome(gameSettings.CommanderName);
            if (IsLoaded) Announce(welcome);
            else
            {
                RoutedEventHandler onLoaded = null;
                onLoaded = (_, _) => { Loaded -= onLoaded; Announce(welcome); };
                Loaded += onLoaded;
            }
            messageLog.AddMessage($"Map seed: {gameSettings.Seed}", MessageType.Info);
            messageLog.AddMessage($"Starting resources: 💰{gameSettings.StartingGold} ⚙️{gameSettings.StartingSteel} 🛢️{gameSettings.StartingOil}", MessageType.Info);

            // Debug messages...
            int totalOil = 0;
            int totalSteel = 0;
            for (int x = 0; x < game.Map.Width; x++)
            {
                for (int y = 0; y < game.Map.Height; y++)
                {
                    Tile tile = game.Map.GetTile(new TilePosition(x, y));
                    if (tile.Resource == ResourceType.Oil) totalOil++;
                    if (tile.Resource == ResourceType.Steel) totalSteel++;
                }
            }
            messageLog.AddMessage($"Total resources placed: {totalOil} oil, {totalSteel} steel", MessageType.Info);

            UpdateMessageLog();

            RenderMap();
            UpdateGameInfo();
            UpdateNextButton();
            UpdateEndTurnButtonImage();
            UpdateResourceDisplay();
            UpdateZoomDisplay();
        }

        private void UpdateNextButton()
        {
            if (game.CurrentPlayer.IsAI)
            {
                NextUnitButton.Visibility = Visibility.Collapsed;
                return;
            }

            NextUnitButton.Visibility = Visibility.Visible;

            // The same list the button steps through (units on a planned route come last)
            List<Unit> unitsWithMovement = game.UnitsToVisit(game.CurrentPlayer);

            if (unitsWithMovement.Count > 0)
            {
                NextUnitButton.Content = $"Next Unit ({unitsWithMovement.Count})";
            }
            else
            {
                NextUnitButton.Content = $"Next City/Base ({game.CurrentPlayer.Structures.Count})";
            }
        }

        private void NextUnitButton_Click(object sender, RoutedEventArgs e)
        {
            // Units waiting for an order; units already on a planned route only when no
            // others are left (Game.UnitsToVisit)
            List<Unit> unitsWithMovement = game.UnitsToVisit(game.CurrentPlayer);

            if (unitsWithMovement.Count > 0)
            {
                // Cycle relative to the currently selected unit. The list is rebuilt every
                // call (skip/sleep/sentry remove units), so a persistent counter drifted
                // and silently skipped the next unit after every such action.
                int nextIndex;
                int selectedIdx = selectedUnit != null ? unitsWithMovement.IndexOf(selectedUnit) : -1;
                if (selectedIdx >= 0)
                    nextIndex = (selectedIdx + 1) % unitsWithMovement.Count;
                else
                    nextIndex = currentUnitIndex >= unitsWithMovement.Count ? 0 : currentUnitIndex;

                Unit unit = unitsWithMovement[nextIndex];
                currentUnitIndex = nextIndex;

                SelectUnit(unit);
                CenterOnPosition(unit.Position);
            }
            else if (game.CurrentPlayer.Structures.Count > 0)
            {
                // Cycle through structures
                if (currentStructureIndex >= game.CurrentPlayer.Structures.Count)
                {
                    currentStructureIndex = 0;
                }

                Structure structure = game.CurrentPlayer.Structures[currentStructureIndex];
                currentStructureIndex++;

                SelectStructure(structure);
                CenterOnPosition(structure.Position);
            }

            UpdateNextButton();
        }

        private AutomaticOrder RouteOf(Unit unit) =>
            unit == null ? null : game.AutomaticOrdersQueue.FirstOrDefault(o =>
                ReferenceEquals(o.Unit, unit) && o.OrderType != AutomaticOrderType.BombingRun);

        // Drops the selected unit's waypoint, patrol or return-to-base order. The unit stays
        // where it is with whatever movement it has left and waits for a new order.
        private void CancelRouteButton_Click(object sender, RoutedEventArgs e)
        {
            Unit unit = selectedUnit;
            if (unit == null || !IsHumanInputAllowed() || (RouteOf(unit) == null && !Game.IsOnPatrol(unit)))
                return;

            game.CancelAutomaticOrders(unit);
            if (unit.CurrentOrders != null && unit.CurrentOrders.Type != OrderType.Sentry)
            {
                unit.CurrentOrders.Type = OrderType.None;
                unit.CurrentOrders.PatrolWaypoints.Clear();
            }
            AddMessage($"{unit.GetName()} at ({unit.Position.X},{unit.Position.Y}): route cancelled.", MessageType.Info);
            SelectUnit(unit);
            UpdateNextButton();
            RenderMap();
        }

        private void SkipTurnButton_Click(object sender, RoutedEventArgs e)
        {
            if (selectedUnit != null)
            {
                selectedUnit.SkipThisTurn();
                AddMessage($"{selectedUnit.GetName()} skipped for this turn", MessageType.Info);

                NextUnitButton_Click(sender, e);
            }
        }

        private void SleepButton_Click(object sender, RoutedEventArgs e)
        {
            if (selectedUnit != null)
            {
                selectedUnit.Sleep();
                AddMessage($"{selectedUnit.GetName()} is now asleep. Select it to wake it up.", MessageType.Info);

                NextUnitButton_Click(sender, e);
            }
        }

        private void WakeUpButton_Click(object sender, RoutedEventArgs e)
        {
            if (selectedUnit != null && selectedUnit.IsAsleep)
            {
                selectedUnit.WakeUp();
                AddMessage($"{selectedUnit.GetName()} is now awake!", MessageType.Success);

                SelectUnit(selectedUnit);
                UpdateNextButton();
                RenderMap();
            }
        }


        private void CenterOnPosition(TilePosition pos)
        {
            RenderMap();

            double tilePixelX = pos.X * TILE_SIZE + TILE_SIZE / 2.0;
            double tilePixelY = pos.Y * TILE_SIZE + TILE_SIZE / 2.0;
            double offsetX = tilePixelX - MapScrollViewer.ViewportWidth / 2.0;
            double offsetY = tilePixelY - MapScrollViewer.ViewportHeight / 2.0;

            MapScrollViewer.ScrollToHorizontalOffset(Math.Max(0, offsetX));
            MapScrollViewer.ScrollToVerticalOffset(Math.Max(0, offsetY));
        }

        private void UnitIconBorder_MouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (selectedUnit != null)
            {
                CenterOnPosition(selectedUnit.Position);
                FlashTile(selectedUnit.Position);
            }
        }

        private void FlashTile(TilePosition pos)
        {
            double cx = pos.X * TILE_SIZE + TILE_SIZE / 2.0;
            double cy = pos.Y * TILE_SIZE + TILE_SIZE / 2.0;
            double baseSize = TILE_SIZE * 1.8;

            var ring = new System.Windows.Shapes.Ellipse
            {
                Width = baseSize,
                Height = baseSize,
                Stroke = System.Windows.Media.Brushes.Yellow,
                StrokeThickness = 3,
                Fill = System.Windows.Media.Brushes.Transparent,
                IsHitTestVisible = false,
            };
            Canvas.SetLeft(ring, cx - baseSize / 2);
            Canvas.SetTop(ring, cy - baseSize / 2);
            Canvas.SetZIndex(ring, 100);
            EffectsLayer.Children.Add(ring);

            int ticks = 0;
            const int totalTicks = 20;
            var timer = new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(45)
            };
            timer.Tick += (s, e) =>
            {
                ticks++;
                double progress = ticks / (double)totalTicks;
                double scale = 1.0 + progress * 1.8;
                double opacity = 1.0 - progress;

                ring.Width = baseSize * scale;
                ring.Height = baseSize * scale;
                Canvas.SetLeft(ring, cx - ring.Width / 2);
                Canvas.SetTop(ring, cy - ring.Height / 2);
                ring.Opacity = opacity;

                if (ticks >= totalTicks)
                {
                    timer.Stop();
                    EffectsLayer.Children.Remove(ring);
                }
            };
            timer.Start();
        }

        // Remove or comment out SetupTestScenario - we don't need it anymore
        private void GenerateMap()
        {
            // Everything that shapes the map draws from this one generator, in a fixed order,
            // so the seed alone reproduces the map.
            Random rand = new Random(gameSettings.Seed);

            // Step 1: Initialize everything as ocean
            for (int x = 0; x < game.Map.Width; x++)
            {
                for (int y = 0; y < game.Map.Height; y++)
                {
                    TilePosition pos = new TilePosition(x, y);
                    Tile tile = game.Map.GetTile(pos);
                    tile.Terrain = TerrainType.Ocean;
                }
            }

            // Step 2: Generate land based on map type
            List<TilePosition> continentCenters = new List<TilePosition>();

            switch (gameSettings.MapType)
            {
                case MapType.Continents:
                    continentCenters = GenerateContinentsMap(rand);
                    break;
                case MapType.Pangea:
                    continentCenters = GeneratePangeaMap(rand);
                    break;
                case MapType.Islands:
                    continentCenters = GenerateIslandsMap(rand);
                    break;
                case MapType.Archipelago:
                    continentCenters = GenerateArchipelagoMap(rand);
                    break;
                case MapType.PeninsulaAndIslands:
                    continentCenters = GeneratePeninsulaMap(rand);
                    break;
            }

            // Step 3: Smooth the map to remove single-tile anomalies
            SmoothMap();

            // Step 4: Add terrain variety to land
            AddTerrainVariety(rand);

            // Step 5: Mark coastal water
            MarkCoastalWater();

            // Step 6: Place resource tiles based on abundance
            PlaceResourceTiles(rand);

            // Step 7: Place player starting positions
            PlacePlayerStartingPositions(continentCenters, rand);
        }

        private List<TilePosition> GenerateContinentsMap(Random rand)
        {
            // Generate several large continents (current implementation)
            int numberOfContinents = game.Players.Count + rand.Next(1, 3);
            List<TilePosition> continentCenters = new List<TilePosition>();

            for (int i = 0; i < numberOfContinents; i++)
            {
                int attempts = 0;
                TilePosition center;
                do
                {
                    center = new TilePosition(
                        rand.Next(15, game.Map.Width - 15),
                        rand.Next(15, game.Map.Height - 15));
                    attempts++;
                } while (attempts < 100 && IsTooCloseToOtherContinents(center, continentCenters, 30));

                continentCenters.Add(center);
                GenerateContinent(center, rand.Next(200, 400), rand);
            }

            return continentCenters;
        }

        private List<TilePosition> GeneratePangeaMap(Random rand)
        {
            // One massive supercontinent in the center
            List<TilePosition> continentCenters = new List<TilePosition>();

            TilePosition center = new TilePosition(game.Map.Width / 2, game.Map.Height / 2);
            continentCenters.Add(center);

            // Make it very large - 60% of map area
            int targetSize = (int)(game.Map.Width * game.Map.Height * 0.6);
            GenerateContinent(center, targetSize, rand);

            // Add a few small offshore islands
            for (int i = 0; i < 3; i++)
            {
                TilePosition islandCenter = new TilePosition(
                    rand.Next(10, game.Map.Width - 10),
                    rand.Next(10, game.Map.Height - 10));

                // Make sure it's not overlapping the main continent
                int distance = Math.Abs(islandCenter.X - center.X) + Math.Abs(islandCenter.Y - center.Y);
                if (distance > 40)
                {
                    continentCenters.Add(islandCenter);
                    GenerateContinent(islandCenter, rand.Next(30, 60), rand);
                }
            }

            return continentCenters;
        }

        private List<TilePosition> GenerateIslandsMap(Random rand)
        {
            // Many small islands scattered across the map
            List<TilePosition> continentCenters = new List<TilePosition>();

            int numberOfIslands = game.Players.Count * 3 + rand.Next(5, 10);

            for (int i = 0; i < numberOfIslands; i++)
            {
                int attempts = 0;
                TilePosition center;
                do
                {
                    center = new TilePosition(
                        rand.Next(10, game.Map.Width - 10),
                        rand.Next(10, game.Map.Height - 10));
                    attempts++;
                } while (attempts < 100 && IsTooCloseToOtherContinents(center, continentCenters, 15));

                continentCenters.Add(center);

                // Small islands
                int size = rand.Next(40, 100);
                GenerateContinent(center, size, rand);
            }

            return continentCenters;
        }

        private List<TilePosition> GenerateArchipelagoMap(Random rand)
        {
            // Chain of medium-sized islands
            List<TilePosition> continentCenters = new List<TilePosition>();

            // Create a curving chain across the map
            int numberOfIslands = game.Players.Count * 2 + rand.Next(3, 6);

            // Start position for the chain
            // On a 50-wide map Width/3 is 16, and Random.Next(20, 16) throws — which
            // crashed start-up for Small Archipelago games. Larger maps keep the original
            // range; only a map too narrow for it gets a lower bound that fits.
            int maxStartX = game.Map.Width / 3;
            int minStartX = maxStartX > 20 ? 20 : maxStartX / 2;
            int startX = rand.Next(minStartX, maxStartX);
            int startY = rand.Next(20, game.Map.Height - 20);

            double angleIncrement = (Math.PI * 1.5) / numberOfIslands; // Curve across map
            double currentAngle = 0;

            for (int i = 0; i < numberOfIslands; i++)
            {
                // Calculate position along a curved path
                int x = startX + (int)((game.Map.Width - 40) * ((double)i / numberOfIslands));
                int y = startY + (int)(Math.Sin(currentAngle) * (game.Map.Height / 4));

                // Add some randomness
                x += rand.Next(-10, 10);
                y += rand.Next(-10, 10);

                // Clamp to valid range
                x = Math.Max(15, Math.Min(game.Map.Width - 15, x));
                y = Math.Max(15, Math.Min(game.Map.Height - 15, y));

                TilePosition center = new TilePosition(x, y);
                continentCenters.Add(center);

                // Medium-sized islands
                int size = rand.Next(100, 200);
                GenerateContinent(center, size, rand);

                currentAngle += angleIncrement;
            }

            return continentCenters;
        }

        private List<TilePosition> GeneratePeninsulaMap(Random rand)
        {
            // One large landmass with a peninsula, plus surrounding islands
            List<TilePosition> continentCenters = new List<TilePosition>();

            // Main continent
            TilePosition mainCenter = new TilePosition(
                game.Map.Width / 3,
                game.Map.Height / 2);
            continentCenters.Add(mainCenter);

            int mainSize = (int)(game.Map.Width * game.Map.Height * 0.35);
            GenerateContinent(mainCenter, mainSize, rand);

            // Peninsula extending from main continent
            TilePosition peninsulaStart = new TilePosition(
                mainCenter.X + rand.Next(20, 35),
                mainCenter.Y + rand.Next(-15, 15));

            // Generate peninsula as a stretched landmass
            GenerateContinent(peninsulaStart, rand.Next(150, 250), rand);

            // Add medium islands
            for (int i = 0; i < game.Players.Count; i++)
            {
                int attempts = 0;
                TilePosition center;
                do
                {
                    center = new TilePosition(
                        rand.Next(15, game.Map.Width - 15),
                        rand.Next(15, game.Map.Height - 15));
                    attempts++;
                } while (attempts < 100 && IsTooCloseToOtherContinents(center, continentCenters, 25));

                continentCenters.Add(center);
                GenerateContinent(center, rand.Next(120, 200), rand);
            }

            return continentCenters;
        }

        //private void PlaceResourceTiles(Random rand)
        //{
        //    // Determine resource counts based on abundance setting
        //    int oilMin, oilMax, steelMin, steelMax;

        //    switch (gameSettings.ResourceAbundance)
        //    {
        //        case ResourceAbundance.Scarce:
        //            oilMin = 6;
        //            oilMax = 10;
        //            steelMin = 6;
        //            steelMax = 10;
        //            break;
        //        case ResourceAbundance.Normal:
        //            oilMin = 12;
        //            oilMax = 18;
        //            steelMin = 12;
        //            steelMax = 18;
        //            break;
        //        case ResourceAbundance.Abundant:
        //            oilMin = 20;
        //            oilMax = 30;
        //            steelMin = 20;
        //            steelMax = 30;
        //            break;
        //        default:
        //            oilMin = 12;
        //            oilMax = 18;
        //            steelMin = 12;
        //            steelMax = 18;
        //            break;
        //    }

        //    // Scale with map size
        //    double sizeMultiplier = (game.Map.Width * game.Map.Height) / 10000.0; // 100x100 = 1.0
        //    oilMin = (int)(oilMin * sizeMultiplier);
        //    oilMax = (int)(oilMax * sizeMultiplier);
        //    steelMin = (int)(steelMin * sizeMultiplier);
        //    steelMax = (int)(steelMax * sizeMultiplier);

        //    int oilTiles = rand.Next(oilMin, oilMax + 1);
        //    PlaceResourceType(ResourceType.Oil, oilTiles, rand);

        //    int steelTiles = rand.Next(steelMin, steelMax + 1);
        //    PlaceResourceType(ResourceType.Steel, steelTiles, rand);
        //}
        private void PlaceResourceTiles(Random rand)
        {
            // Counts scale with map dimension (50x50 = baseline x1). Each mineable resource's
            // scarcity (how many) and allowed terrain (where) come from the registry.
            double sizeFactor = Math.Max(1.0, game.Map.Width / 50.0);

            // Start-screen Resources setting: Scarce ×0.5, Normal ×1, Abundant ×1.5, Plentiful ×2
            // (GetResourceMultiplier returns 1..4 with Normal = 2). Previously unused.
            double abundanceFactor = gameSettings.GetResourceMultiplier() / 2.0;

            foreach (var type in ResourceRegistry.Mineable)
            {
                var def = ResourceRegistry.Get(type);
                int count = (int)Math.Round(ResourceRegistry.BaseCount(def.Scarcity) * sizeFactor * abundanceFactor);
                PlaceResourceType(type, count, def.AllowedTerrain, rand);
            }
        }

        private void PlaceResourceType(ResourceType resourceType, int count,
            IReadOnlyList<TerrainType> allowedTerrain, Random rand)
        {
            if (allowedTerrain == null || allowedTerrain.Count == 0)
                return; // nothing to place on (e.g. a non-mineable resource)

            var allowed = new HashSet<TerrainType>(allowedTerrain);

            // Keep resources off the very edge, scaled to map size so small maps don't get
            // a huge barren border (the old hard-coded 10-tile border crammed 50x50 maps).
            int margin = Math.Max(2, Math.Min(game.Map.Width, game.Map.Height) / 25);

            // Positions already holding this resource type — we spread these evenly.
            var sameType = new List<TilePosition>();

            for (int i = 0; i < count; i++)
            {
                // Mitchell's best-candidate sampling: sample several valid spots and keep the
                // one farthest from the nearest existing tile of the same resource. Repeated,
                // this yields a near-uniform spread of each resource type across the whole map.
                TilePosition? best = null;
                double bestScore = double.NegativeInfinity;

                for (int s = 0; s < 40; s++)
                {
                    TilePosition? cand = RandomEmptyTile(allowed, margin, rand);
                    if (cand == null) break; // no allowed tile remaining

                    double score = NearestDistance(cand.Value, sameType);
                    if (score > bestScore)
                    {
                        bestScore = score;
                        best = cand;
                    }
                }

                if (best == null) break; // no valid terrain left
                game.Map.GetTile(best.Value).Resource = resourceType;
                sameType.Add(best.Value);
            }
        }

        // Picks a random empty tile of an allowed terrain (off the edge), preferring spots not
        // crowding any existing resource; relaxes the spacing requirement only as a last resort
        // so we never fail to find a tile while allowed terrain still has room.
        private TilePosition? RandomEmptyTile(HashSet<TerrainType> allowedTerrain, int margin, Random rand)
        {
            int w = game.Map.Width, h = game.Map.Height;

            for (int t = 0; t < 60; t++)
            {
                int x = rand.Next(margin, w - margin);
                int y = rand.Next(margin, h - margin);
                TilePosition pos = new TilePosition(x, y);
                Tile tile = game.Map.GetTile(pos);
                if (tile.Resource != ResourceType.None) continue;
                if (!allowedTerrain.Contains(tile.Terrain)) continue;
                if (!IsWellSpacedFromOtherResources(pos, 2)) continue; // no two resources touching
                return pos;
            }

            // Relaxed: any empty allowed tile off the edge (ignore the 2-tile gap).
            for (int t = 0; t < 250; t++)
            {
                int x = rand.Next(margin, w - margin);
                int y = rand.Next(margin, h - margin);
                TilePosition pos = new TilePosition(x, y);
                Tile tile = game.Map.GetTile(pos);
                if (tile.Resource == ResourceType.None && allowedTerrain.Contains(tile.Terrain))
                    return pos;
            }
            return null;
        }

        // Distance (in tiles) from pos to the nearest position in the list; large if empty.
        private double NearestDistance(TilePosition pos, List<TilePosition> others)
        {
            if (others.Count == 0) return double.MaxValue;
            double min = double.MaxValue;
            foreach (TilePosition o in others)
            {
                double dx = pos.X - o.X, dy = pos.Y - o.Y;
                double d = Math.Sqrt(dx * dx + dy * dy);
                if (d < min) min = d;
            }
            return min;
        }

        private bool IsWellSpacedFromOtherResources(TilePosition pos, int minDistance)
        {
            for (int dx = -minDistance; dx <= minDistance; dx++)
            {
                for (int dy = -minDistance; dy <= minDistance; dy++)
                {
                    if (dx == 0 && dy == 0) continue;

                    TilePosition checkPos = new TilePosition(pos.X + dx, pos.Y + dy);
                    if (game.Map.IsValidPosition(checkPos))
                    {
                        Tile tile = game.Map.GetTile(checkPos);
                        if (tile.Resource != ResourceType.None)
                            return false; // Too close to another resource
                    }
                }
            }
            return true;
        }

        private bool IsTooCloseToOtherContinents(TilePosition pos, List<TilePosition> centers, int minDistance)
        {
            foreach (TilePosition center in centers)
            {
                int distance = Math.Abs(pos.X - center.X) + Math.Abs(pos.Y - center.Y);
                if (distance < minDistance)
                    return true;
            }
            return false;
        }

        private void GenerateContinent(TilePosition center, int size, Random rand)
        {
            Queue<TilePosition> frontier = new Queue<TilePosition>();
            HashSet<TilePosition> visited = new HashSet<TilePosition>();

            frontier.Enqueue(center);
            visited.Add(center);

            int tilesPlaced = 0;

            // Add directional bias for more interesting shapes
            double[] directionBias = new double[8];
            for (int i = 0; i < 8; i++)
            {
                directionBias[i] = 0.5 + rand.NextDouble() * 0.5;
            }

            while (frontier.Count > 0 && tilesPlaced < size)
            {
                TilePosition current = frontier.Dequeue();
                Tile? tile = game.Map.GetTile(current);

                if (tile != null)
                {
                    tile.Terrain = TerrainType.Land;
                    tilesPlaced++;

                    int distanceFromCenter = Math.Abs(current.X - center.X) + Math.Abs(current.Y - center.Y);

                    // Base probability that varies more dramatically
                    double baseProbability = 1.0 - Math.Pow(distanceFromCenter / (size / 8.0), 1.5);
                    baseProbability = Math.Max(0.15, Math.Min(0.95, baseProbability));

                    // Add noise to probability for irregular coastlines
                    double noiseFactor = (rand.NextDouble() - 0.5) * 0.4;

                    // Use 8 directions instead of 4 for more organic shapes
                    int[] dx = { -1, 0, 1, 0, -1, 1, -1, 1 };
                    int[] dy = { 0, 1, 0, -1, -1, -1, 1, 1 };

                    for (int i = 0; i < 8; i++)
                    {
                        TilePosition neighborPos = new TilePosition(current.X + dx[i], current.Y + dy[i]);

                        if (game.Map.IsValidPosition(neighborPos) && !visited.Contains(neighborPos))
                        {
                            // Apply directional bias and noise for irregular shapes
                            double adjustedProbability = baseProbability * directionBias[i] + noiseFactor;

                            // Occasionally create tendrils reaching out
                            if (rand.NextDouble() < 0.05)
                            {
                                adjustedProbability += 0.3;
                            }

                            // Diagonal tiles are slightly less likely (creates more jagged coastlines)
                            if (i >= 4)
                            {
                                adjustedProbability *= 0.85;
                            }

                            adjustedProbability = Math.Max(0.05, Math.Min(0.98, adjustedProbability));

                            if (rand.NextDouble() < adjustedProbability)
                            {
                                visited.Add(neighborPos);
                                frontier.Enqueue(neighborPos);

                                // Randomly update direction bias to create changing coastline character
                                if (rand.NextDouble() < 0.1)
                                {
                                    directionBias[i] *= (0.7 + rand.NextDouble() * 0.6);
                                }
                            }
                        }
                    }
                }
            }
        }
        private void SmoothMap()
        {
            // Remove single-tile islands and fill single-tile lakes
            for (int pass = 0; pass < 2; pass++)
            {
                bool[,] shouldFlip = new bool[game.Map.Width, game.Map.Height];

                for (int x = 1; x < game.Map.Width - 1; x++)
                {
                    for (int y = 1; y < game.Map.Height - 1; y++)
                    {
                        TilePosition pos = new TilePosition(x, y);
                        Tile tile = game.Map.GetTile(pos);

                        // Count land neighbors
                        int landNeighbors = 0;
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            for (int dy = -1; dy <= 1; dy++)
                            {
                                if (dx == 0 && dy == 0) continue;

                                TilePosition neighborPos = new TilePosition(x + dx, y + dy);
                                Tile? neighbor = game.Map.GetTile(neighborPos);

                                if (neighbor != null && neighbor.Terrain != TerrainType.Ocean &&
                                    neighbor.Terrain != TerrainType.CoastalWater)
                                {
                                    landNeighbors++;
                                }
                            }
                        }

                        // If this is land but surrounded mostly by water, make it water
                        if (tile.Terrain != TerrainType.Ocean && tile.Terrain != TerrainType.CoastalWater && landNeighbors < 3)
                        {
                            shouldFlip[x, y] = true;
                        }
                        // If this is water but surrounded mostly by land, make it land
                        else if ((tile.Terrain == TerrainType.Ocean || tile.Terrain == TerrainType.CoastalWater) && landNeighbors > 5)
                        {
                            shouldFlip[x, y] = true;
                        }
                    }
                }

                // Apply flips
                for (int x = 1; x < game.Map.Width - 1; x++)
                {
                    for (int y = 1; y < game.Map.Height - 1; y++)
                    {
                        if (shouldFlip[x, y])
                        {
                            TilePosition pos = new TilePosition(x, y);
                            Tile tile = game.Map.GetTile(pos);

                            if (tile.Terrain == TerrainType.Ocean || tile.Terrain == TerrainType.CoastalWater)
                                tile.Terrain = TerrainType.Land;
                            else
                                tile.Terrain = TerrainType.Ocean;
                        }
                    }
                }
            }
        }

        private void AddTerrainVariety(Random rand)
        {
            for (int x = 0; x < game.Map.Width; x++)
            {
                for (int y = 0; y < game.Map.Height; y++)
                {
                    TilePosition pos = new TilePosition(x, y);
                    Tile tile = game.Map.GetTile(pos);

                    if (tile.Terrain == TerrainType.Land)
                    {
                        double roll = rand.NextDouble();

                        if (roll < 0.05)
                            tile.Terrain = TerrainType.Mountain;
                        else if (roll < 0.15)
                            tile.Terrain = TerrainType.Hills;
                        else if (roll < 0.35)
                            tile.Terrain = TerrainType.Forest;
                        else
                            tile.Terrain = TerrainType.Plains;
                    }
                }
            }
        }

        private void MarkCoastalWater()
        {
            for (int x = 0; x < game.Map.Width; x++)
            {
                for (int y = 0; y < game.Map.Height; y++)
                {
                    TilePosition pos = new TilePosition(x, y);
                    Tile tile = game.Map.GetTile(pos);

                    if (tile.Terrain == TerrainType.Ocean)
                    {
                        // Check if adjacent to land
                        bool adjacentToLand = false;

                        for (int dx = -1; dx <= 1; dx++)
                        {
                            for (int dy = -1; dy <= 1; dy++)
                            {
                                if (dx == 0 && dy == 0) continue;

                                TilePosition neighborPos = new TilePosition(x + dx, y + dy);
                                if (game.Map.IsValidPosition(neighborPos))
                                {
                                    Tile neighbor = game.Map.GetTile(neighborPos);
                                    if (neighbor.Terrain != TerrainType.Ocean &&
                                        neighbor.Terrain != TerrainType.CoastalWater)
                                    {
                                        adjacentToLand = true;
                                        break;
                                    }
                                }
                            }
                            if (adjacentToLand) break;
                        }

                        if (adjacentToLand)
                            tile.Terrain = TerrainType.CoastalWater;
                    }
                }
            }
        }

        private void PlacePlayerStartingPositions(List<TilePosition> continentCenters, Random rand)
        {
            // Find the largest continents for player placement
            List<(TilePosition center, int size)> continentSizes = new List<(TilePosition, int)>();

            foreach (TilePosition center in continentCenters)
            {
                int size = MeasureContinentSize(center);
                continentSizes.Add((center, size));
            }

            // Sort by size, largest first
            continentSizes.Sort((a, b) => b.size.CompareTo(a.size));

            // Place each player on a different large continent if possible
            // How far apart starts should be, in tiles (the larger of the x and y gaps). The
            // land-mass centres are only a first choice: on a small map they can sit next to
            // each other, or on one merged land mass, and placing a player at each put
            // starting cities side by side - sometimes on the same tile, where the second
            // replaced the first on the map.
            int playersPerSide = (int)Math.Ceiling(Math.Sqrt(game.Players.Count));
            int wantedSpacing = Math.Max(6, Math.Min(game.Map.Width, game.Map.Height) / (playersPerSide * 2));
            var starts = new List<TilePosition>();
            var unusedCentres = continentSizes.Select(c => c.center).ToList();

            for (int i = 0; i < game.Players.Count; i++)
            {
                TilePosition? chosen = null;

                // First choice: a spot near the largest land-mass centre not yet used that
                // keeps its distance from the players already placed.
                foreach (TilePosition centre in unusedCentres.ToList())
                {
                    TilePosition candidate = FindSuitableStartingPosition(centre, rand);
                    if (IsFreeStart(candidate) && DistanceToNearest(candidate, starts) >= wantedSpacing)
                    {
                        chosen = candidate;
                        unusedCentres.Remove(centre);
                        break;
                    }
                }

                // Otherwise: the free land tile farthest from everyone already placed.
                TilePosition startPos = chosen ?? FindFarthestLandPosition(starts, rand);
                starts.Add(startPos);

                // Create starting City
                City cityStructure = (City)game.CreateStructure(typeof(City), startPos, i);

                // Check if near coast for naval production and shipyard
                bool hasWater = HasAdjacentWater(startPos);
                //cityStructure.CanProduceNaval = hasWater;
                //cityStructure.HasShipyard = hasWater;

                game.Players[i].Structures.Add(cityStructure);
                game.Map.GetTile(startPos).Structure = cityStructure;
                game.Map.GetTile(startPos).OwnerId = i;

                // Add starting units around the base
                PlaceStartingUnits(i, startPos, rand);

                // The starting city is their home: it keeps 3 armies and a machine for
                // nothing (Upkeep), which is exactly the force a player starts with
                foreach (Unit starter in game.Players[i].Units)
                    starter.HomeStructureId = cityStructure.StructureId;
            }
        }

        private bool HasAdjacentWater(TilePosition pos)
        {
            int[] dx = { -1, 0, 1, 0, -1, 1, -1, 1 };
            int[] dy = { 0, 1, 0, -1, -1, -1, 1, 1 };

            for (int i = 0; i < 8; i++)
            {
                TilePosition checkPos = new TilePosition(pos.X + dx[i], pos.Y + dy[i]);
                if (game.Map.IsValidPosition(checkPos))
                {
                    Tile tile = game.Map.GetTile(checkPos);
                    if (tile.Terrain == TerrainType.Ocean || tile.Terrain == TerrainType.CoastalWater)
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        private int MeasureContinentSize(TilePosition start)
        {
            // Flood fill to measure continent size
            Queue<TilePosition> queue = new Queue<TilePosition>();
            HashSet<TilePosition> visited = new HashSet<TilePosition>();

            queue.Enqueue(start);
            visited.Add(start);
            int size = 0;

            while (queue.Count > 0)
            {
                TilePosition current = queue.Dequeue();
                Tile? tile = game.Map.GetTile(current);

                if (tile != null && tile.Terrain != TerrainType.Ocean &&
                    tile.Terrain != TerrainType.CoastalWater)
                {
                    size++;

                    // Add neighbors
                    int[] dx = { -1, 0, 1, 0 };
                    int[] dy = { 0, 1, 0, -1 };

                    for (int i = 0; i < 4; i++)
                    {
                        TilePosition neighborPos = new TilePosition(current.X + dx[i], current.Y + dy[i]);
                        if (game.Map.IsValidPosition(neighborPos) && !visited.Contains(neighborPos))
                        {
                            visited.Add(neighborPos);
                            queue.Enqueue(neighborPos);
                        }
                    }
                }
            }

            return size;
        }

        private bool IsFreeStart(TilePosition position)
        {
            Tile tile = game.Map.GetTile(position);
            return tile != null && tile.Structure == null
                && tile.Terrain != TerrainType.Ocean && tile.Terrain != TerrainType.CoastalWater;
        }

        // Tiles to the nearest of the given positions (larger of the x and y gaps);
        // int.MaxValue when there are none yet.
        private static int DistanceToNearest(TilePosition position, List<TilePosition> others)
        {
            int nearest = int.MaxValue;
            foreach (TilePosition other in others)
                nearest = Math.Min(nearest, Math.Max(Math.Abs(position.X - other.X), Math.Abs(position.Y - other.Y)));
            return nearest;
        }

        // The free tile that is farthest from every start already placed. Open ground
        // (plains, land) is preferred; forest, hills and mountain are used only if there is
        // no open ground at all.
        private TilePosition FindFarthestLandPosition(List<TilePosition> starts, Random rand)
        {
            if (starts.Count == 0)
                return FindAnyLandPosition(rand);

            var best = new List<TilePosition>();
            int bestDistance = -1;
            foreach (bool openGroundOnly in new[] { true, false })
            {
                for (int x = 1; x < game.Map.Width - 1; x++)
                {
                    for (int y = 1; y < game.Map.Height - 1; y++)
                    {
                        var position = new TilePosition(x, y);
                        if (!IsFreeStart(position)) continue;

                        TerrainType terrain = game.Map.GetTile(position).Terrain;
                        if (openGroundOnly && terrain != TerrainType.Plains && terrain != TerrainType.Land) continue;

                        int distance = DistanceToNearest(position, starts);
                        if (distance > bestDistance) { bestDistance = distance; best.Clear(); }
                        if (distance == bestDistance) best.Add(position);
                    }
                }
                if (best.Count > 0) break;
            }

            return best.Count > 0 ? best[rand.Next(best.Count)] : FindAnyLandPosition(rand);
        }

        private TilePosition FindSuitableStartingPosition(TilePosition nearCenter, Random rand)
        {
            // Try to find plains or land near the continent center
            for (int radius = 0; radius < 30; radius++)
            {
                List<TilePosition> candidates = new List<TilePosition>();

                for (int dx = -radius; dx <= radius; dx++)
                {
                    for (int dy = -radius; dy <= radius; dy++)
                    {
                        int x = nearCenter.X + dx;
                        int y = nearCenter.Y + dy;
                        TilePosition pos = new TilePosition(x, y);

                        if (game.Map.IsValidPosition(pos))
                        {
                            Tile tile = game.Map.GetTile(pos);
                            // Only accept plains or land (not forest, hills, mountains, or water),
                            // and never a tile that already holds a city
                            if (tile.Structure == null && (tile.Terrain == TerrainType.Plains || tile.Terrain == TerrainType.Land))
                            {
                                candidates.Add(pos);
                            }
                        }
                    }
                }

                if (candidates.Count > 0)
                {
                    return candidates[rand.Next(candidates.Count)];
                }
            }
            // Fallback - find ANY land position
            return FindAnyLandPosition(rand);
        }

        private TilePosition FindAnyLandPosition(Random rand)
        {
            List<TilePosition> landPositions = new List<TilePosition>();

            for (int x = 10; x < game.Map.Width - 10; x += 5)
            {
                for (int y = 10; y < game.Map.Height - 10; y += 5)
                {
                    TilePosition pos = new TilePosition(x, y);
                    Tile tile = game.Map.GetTile(pos);

                    // Never hand out a tile that already holds a structure: a second
                    // starting city there overwrote the first on the map, leaving its
                    // owner with a city nobody could see, attack or capture.
                    if (tile.Structure == null &&
                        (tile.Terrain == TerrainType.Plains ||
                         tile.Terrain == TerrainType.Land ||
                         tile.Terrain == TerrainType.Forest))
                    {
                        landPositions.Add(pos);
                    }
                }
            }

            if (landPositions.Count > 0)
            {
                // Prefer tiles with some room from the cities already placed.
                var existing = game.Players.SelectMany(p => p.Structures).Select(s => s.Position).ToList();
                var spaced = landPositions
                    .Where(p => existing.All(e => Math.Max(Math.Abs(e.X - p.X), Math.Abs(e.Y - p.Y)) >= 8))
                    .ToList();
                var pool = spaced.Count > 0 ? spaced : landPositions;
                return pool[rand.Next(pool.Count)];
            }

            // Last resort: any free dry tile at all, then the map centre.
            for (int x = 0; x < game.Map.Width; x++)
            {
                for (int y = 0; y < game.Map.Height; y++)
                {
                    Tile tile = game.Map.GetTile(new TilePosition(x, y));
                    if (tile.Structure == null &&
                        tile.Terrain != TerrainType.Ocean && tile.Terrain != TerrainType.CoastalWater)
                    {
                        return tile.Position;
                    }
                }
            }
            return new TilePosition(game.Map.Width / 2, game.Map.Height / 2);
        }

        private bool IsNearCoast(TilePosition pos)
        {
            for (int dx = -3; dx <= 3; dx++)
            {
                for (int dy = -3; dy <= 3; dy++)
                {
                    TilePosition checkPos = new TilePosition(pos.X + dx, pos.Y + dy);
                    if (game.Map.IsValidPosition(checkPos))
                    {
                        Tile tile = game.Map.GetTile(checkPos);
                        if (tile.Terrain == TerrainType.Ocean || tile.Terrain == TerrainType.CoastalWater)
                        {
                            return true;
                        }
                    }
                }
            }
            return false;
        }

        private void PlaceStartingUnits(int playerId, TilePosition basePos, Random rand)
        {
            // Place 2 armies and 1 tank near the base
            List<TilePosition> positions = new List<TilePosition>();

            for (int dx = -3; dx <= 3; dx++)
            {
                for (int dy = -3; dy <= 3; dy++)
                {
                    if (dx == 0 && dy == 0) continue; // Skip base position

                    TilePosition pos = new TilePosition(basePos.X + dx, basePos.Y + dy);
                    if (game.Map.IsValidPosition(pos))
                    {
                        Tile tile = game.Map.GetTile(pos);
                        // Only place units on walkable land
                        if ((tile.Terrain == TerrainType.Land ||
                             tile.Terrain == TerrainType.Plains ||
                             tile.Terrain == TerrainType.Forest ||
                             tile.Terrain == TerrainType.Hills) &&
                            tile.Structure == null &&
                            tile.Units.Count == 0)
                        {
                            positions.Add(pos);
                        }
                    }
                }
            }

            if (positions.Count >= 3)
            {
                // Shuffle positions
                for (int i = positions.Count - 1; i > 0; i--)
                {
                    int j = rand.Next(i + 1);
                    TilePosition temp = positions[i];
                    positions[i] = positions[j];
                    positions[j] = temp;
                }

                // Place 2 armies
                for (int i = 0; i < 2 && i < positions.Count; i++)
                {
                    Army army = new Army { UnitId = game.NextUnitId(), Position = positions[i], OwnerId = playerId };
                    game.Players[playerId].Units.Add(army);
                    game.Map.GetTile(positions[i]).Units.Add(army);
                }

                // Place 1 tank
                if (positions.Count > 2)
                {
                    Tank tank = new Tank { UnitId = game.NextUnitId(), Position = positions[2], OwnerId = playerId };
                    game.Players[playerId].Units.Add(tank);
                    game.Map.GetTile(positions[2]).Units.Add(tank);
                }
            }
        }

        private void SetupTestScenario()
        {
            // Create a base for player 0
            Base base1 = (Base)game.CreateStructure(typeof(Base), new TilePosition(10, 10), 0);
            base1.CanProduceNaval = false;
            game.Players[0].Structures.Add(base1);
            game.Map.GetTile(base1.Position).Structure = base1;

            // Create a base for player 1 (AI)
            Base base2 = (Base)game.CreateStructure(typeof(Base), new TilePosition(90, 90), 1);
            base2.CanProduceNaval = false;
            game.Players[1].Structures.Add(base2);
            game.Map.GetTile(base2.Position).Structure = base2;

            // Create some starting units for player 0
            Army army1 = new Army { UnitId = game.NextUnitId(), Position = new TilePosition(11, 10), OwnerId = 0 };
            game.Players[0].Units.Add(army1);
            game.Map.GetTile(army1.Position).Units.Add(army1);

            Tank tank1 = new Tank { UnitId = game.NextUnitId(), Position = new TilePosition(12, 10), OwnerId = 0 };
            game.Players[0].Units.Add(tank1);
            game.Map.GetTile(tank1.Position).Units.Add(tank1);

            // Update initial vision
            game.Players[0].UpdateVision(game.Map);
            game.Players[1].UpdateVision(game.Map);
        }

        // The map canvas holds three fixed children, created once:
        //   _mapImage      the rendered bitmap
        //   _overlayLayer  rebuilt on every render (supply lines, mine markers)
        //   _effectsLayer  never cleared by a render (flashes, reticle, trails, explosions)
        // A render used to clear the whole canvas and add a new Image, which also wiped any
        // effect that was still playing; and effects added without a Z-index sat underneath
        // the opaque map image where they could not be seen.
        private Image _mapImage;
        private Canvas _overlayLayer;
        private Canvas _effectsLayer;

        private Canvas EffectsLayer
        {
            get { EnsureMapLayers(); return _effectsLayer; }
        }

        private void EnsureMapLayers()
        {
            if (_mapImage != null)
                return;

            _mapImage = new System.Windows.Controls.Image();
            _overlayLayer = new Canvas { IsHitTestVisible = false };
            _effectsLayer = new Canvas { IsHitTestVisible = false };

            Canvas.SetZIndex(_mapImage, 10);
            Canvas.SetZIndex(_overlayLayer, 11);
            Canvas.SetZIndex(_effectsLayer, 20);

            MapCanvas.Children.Clear();
            MapCanvas.Children.Add(_mapImage);
            MapCanvas.Children.Add(_overlayLayer);
            MapCanvas.Children.Add(_effectsLayer);
        }

        private List<Unit> UndetectedEnemySubmarines()
        {
            var unseen = new List<Unit>();
            foreach (Player player in game.Players)
            {
                if (player.PlayerId == 0) continue;
                foreach (Unit unit in player.Units)
                    if (game.IsHiddenFrom(unit, 0)) unseen.Add(unit);
            }
            return unseen;
        }

        private void RenderMap()
        {
            // ALWAYS render from human player's perspective (Player 0)
            Player humanPlayer = game.Players[0];

            // Left out of the picture: units being slid by an animation, and enemy submarines
            // that are under water where the player has nothing to detect them with.
            ICollection<Unit> notDrawn = _hiddenUnits.Count > 0 ? _hiddenUnits : null;
            List<Unit> unseenSubmarines = UndetectedEnemySubmarines();
            if (unseenSubmarines.Count > 0)
            {
                var combined = new HashSet<Unit>(_hiddenUnits);
                combined.UnionWith(unseenSubmarines);
                notDrawn = combined;
            }

            WriteableBitmap bitmap = mapRenderer.RenderMap(humanPlayer, selectedUnit, selectedStructure, notDrawn);

            EnsureMapLayers();

            MapCanvas.Width = bitmap.PixelWidth;
            MapCanvas.Height = bitmap.PixelHeight;

            // The bitmap object only changes when the renderer is rebuilt (new game, zoom)
            if (!ReferenceEquals(_mapImage.Source, bitmap))
            {
                _mapImage.Source = bitmap;
                _mapImage.Width = bitmap.PixelWidth;
                _mapImage.Height = bitmap.PixelHeight;
            }

            _overlayLayer.Children.Clear();
            RenderMineOverlays(humanPlayer);
            RenderWaypointOverlay();
            UpdateMinimap(humanPlayer);
        }

        // ───────── minimap ─────────

        private bool showMinimap = true;
        private bool _draggingMinimap;

        private void UpdateMinimap(Player humanPlayer)
        {
            if (!showMinimap)
                return;

            // Longest side 180 px, the other in proportion
            double longest = Math.Max(game.Map.Width, game.Map.Height);
            MinimapHost.Width = 180.0 * game.Map.Width / longest;
            MinimapHost.Height = 180.0 * game.Map.Height / longest;

            MinimapImage.Source = mapRenderer.RenderMinimap(humanPlayer);
            UpdateMinimapViewport();
        }

        // The white box: the part of the map that is on screen
        private void UpdateMinimapViewport()
        {
            if (MapCanvas.Width <= 0 || MapCanvas.Height <= 0 || double.IsNaN(MapCanvas.Width))
                return;

            double scaleX = MinimapHost.Width / MapCanvas.Width, scaleY = MinimapHost.Height / MapCanvas.Height;
            Canvas.SetLeft(MinimapViewport, MapScrollViewer.HorizontalOffset * scaleX);
            Canvas.SetTop(MinimapViewport, MapScrollViewer.VerticalOffset * scaleY);
            MinimapViewport.Width = Math.Min(MinimapHost.Width, MapScrollViewer.ViewportWidth * scaleX);
            MinimapViewport.Height = Math.Min(MinimapHost.Height, MapScrollViewer.ViewportHeight * scaleY);
        }

        private void MapScrollViewer_ScrollChanged(object sender, ScrollChangedEventArgs e)
        {
            if (game != null)
                UpdateMinimapViewport();
        }

        private void ToggleMinimapButton_Click(object sender, RoutedEventArgs e)
        {
            showMinimap = !showMinimap;
            MinimapPanel.Visibility = showMinimap ? Visibility.Visible : Visibility.Collapsed;
            if (showMinimap)
                UpdateMinimap(game.Players[0]);
        }

        // Centre the view on the point of the minimap under the mouse
        private void GoToMinimapPoint(Point point)
        {
            double x = point.X / MinimapHost.Width * MapCanvas.Width;
            double y = point.Y / MinimapHost.Height * MapCanvas.Height;
            MapScrollViewer.ScrollToHorizontalOffset(Math.Max(0, x - MapScrollViewer.ViewportWidth / 2));
            MapScrollViewer.ScrollToVerticalOffset(Math.Max(0, y - MapScrollViewer.ViewportHeight / 2));
        }

        private void Minimap_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            _draggingMinimap = true;
            MinimapHost.CaptureMouse();
            GoToMinimapPoint(e.GetPosition(MinimapHost));
            e.Handled = true;
        }

        private void Minimap_MouseMove(object sender, MouseEventArgs e)
        {
            if (_draggingMinimap)
                GoToMinimapPoint(e.GetPosition(MinimapHost));
        }

        private void Minimap_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            _draggingMinimap = false;
            MinimapHost.ReleaseMouseCapture();
        }

        // ───────── zooming and panning ─────────

        /// <summary>
        /// Changes the tile size and keeps the map point under <paramref name="anchor"/> (a
        /// point in the viewport; its centre when null) exactly where it was. Zooming used
        /// to leave the scroll position alone, which threw the view somewhere else.
        /// </summary>
        private void SetZoom(int tileSize, Point? anchor = null)
        {
            tileSize = Math.Max(MIN_TILE_SIZE, Math.Min(MAX_TILE_SIZE, tileSize));
            if (tileSize == TILE_SIZE)
                return;

            // Elements above the map are placed in pixels of the old size; do not zoom
            // while something is sliding or being replayed.
            if (_unitMoveAnimating || _autoOrdersRunning || _aiReplayRunning)
                return;

            Point at = anchor ?? new Point(MapScrollViewer.ViewportWidth / 2, MapScrollViewer.ViewportHeight / 2);
            double tileX = (MapScrollViewer.HorizontalOffset + at.X) / TILE_SIZE;
            double tileY = (MapScrollViewer.VerticalOffset + at.Y) / TILE_SIZE;

            HideAttackOdds();
            TILE_SIZE = tileSize;
            RecreateMapRenderer();
            RenderMap();
            RefreshBombSight();

            MapScrollViewer.UpdateLayout();   // the canvas has its new size; offsets can now reach it
            MapScrollViewer.ScrollToHorizontalOffset(Math.Max(0, tileX * TILE_SIZE - at.X));
            MapScrollViewer.ScrollToVerticalOffset(Math.Max(0, tileY * TILE_SIZE - at.Y));
            UpdateZoomDisplay();
        }

        private void MapScrollViewer_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            SetZoom(TILE_SIZE + (e.Delta > 0 ? 8 : -8), e.GetPosition(MapScrollViewer));
            e.Handled = true;   // the wheel zooms; it no longer scrolls the map vertically
        }

        // Dragging the map. The middle button pans from the moment it goes down. The left
        // button pans once the pointer has moved DragThreshold pixels with it held; released
        // before that, it is an ordinary click. That is why a left click acts when the
        // button comes UP (HandleMapLeftClick): acting on the way down, the start of every
        // drag would also have selected, moved or attacked whatever was under the pointer.
        private const double DragThreshold = 6;
        private bool _panning;
        private MouseButton _panButton;
        private Point _panStart;
        private double _panStartX, _panStartY;
        private bool _leftDownOnMap;
        private int _leftClickCount;

        private bool IsOnMap(object source) =>
            source is System.Windows.Media.Visual visual && (ReferenceEquals(visual, MapCanvas) || visual.IsDescendantOf(MapCanvas));

        private void BeginPan(MouseButton button)
        {
            _panning = true;
            _panButton = button;
            MapScrollViewer.CaptureMouse();
            MapScrollViewer.Cursor = Cursors.ScrollAll;
            HideAttackOdds();
            HideTileHint();
        }

        private void EndPan()
        {
            _panning = false;
            _leftDownOnMap = false;
            MapScrollViewer.ReleaseMouseCapture();
            MapScrollViewer.Cursor = null;
        }

        private void MapScrollViewer_PreviewMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (_panning)
                return;
            if (e.ChangedButton == MouseButton.Middle)
            {
                _panStart = e.GetPosition(MapScrollViewer);
                _panStartX = MapScrollViewer.HorizontalOffset;
                _panStartY = MapScrollViewer.VerticalOffset;
                BeginPan(MouseButton.Middle);
                e.Handled = true;
            }
            else if (e.ChangedButton == MouseButton.Left && IsOnMap(e.OriginalSource))   // not the scroll bars
            {
                _leftDownOnMap = true;
                _leftClickCount = e.ClickCount;
                _panStart = e.GetPosition(MapScrollViewer);
                _panStartX = MapScrollViewer.HorizontalOffset;
                _panStartY = MapScrollViewer.VerticalOffset;
            }
        }

        private void MapScrollViewer_PreviewMouseMove(object sender, MouseEventArgs e)
        {
            Point now = e.GetPosition(MapScrollViewer);

            if (_leftDownOnMap && !_panning)
            {
                if (e.LeftButton != MouseButtonState.Pressed) { _leftDownOnMap = false; return; }   // released somewhere we did not see
                if (Math.Abs(now.X - _panStart.X) < DragThreshold && Math.Abs(now.Y - _panStart.Y) < DragThreshold)
                    return;
                BeginPan(MouseButton.Left);
            }
            if (!_panning)
                return;

            // The button came up while another window had the mouse
            if ((_panButton == MouseButton.Left ? e.LeftButton : e.MiddleButton) != MouseButtonState.Pressed)
            {
                EndPan();
                return;
            }
            MapScrollViewer.ScrollToHorizontalOffset(_panStartX - (now.X - _panStart.X));
            MapScrollViewer.ScrollToVerticalOffset(_panStartY - (now.Y - _panStart.Y));
        }

        private void MapScrollViewer_PreviewMouseUp(object sender, MouseButtonEventArgs e)
        {
            if (_panning)
            {
                if (e.ChangedButton != _panButton)
                    return;
                EndPan();
                e.Handled = true;   // the end of a drag is not a click
                return;
            }
            if (e.ChangedButton == MouseButton.Left && _leftDownOnMap)
            {
                _leftDownOnMap = false;
                if (IsOnMap(e.OriginalSource))
                    HandleMapLeftClick(e.GetPosition(MapCanvas), _leftClickCount);
            }
        }

        private void ScrollMapByTiles(int dx, int dy)
        {
            MapScrollViewer.ScrollToHorizontalOffset(MapScrollViewer.HorizontalOffset + dx * TILE_SIZE);
            MapScrollViewer.ScrollToVerticalOffset(MapScrollViewer.VerticalOffset + dy * TILE_SIZE);
        }

        // The tile grid is shown by default; toggled by ToggleGridButton.
        private bool showGrid = true;

        private void ToggleGridButton_Click(object sender, RoutedEventArgs e)
        {
            showGrid = !showGrid;
            mapRenderer.ShowGrid = showGrid;
            RenderMap();
        }

        // Supply lines are shown by default; toggled by ToggleSupplyLinesButton.
        private bool showSupplyLines = true;

        private void ToggleSupplyLinesButton_Click(object sender, RoutedEventArgs e)
        {
            showSupplyLines = !showSupplyLines;
            AddMessage(showSupplyLines ? "Supply lines shown." : "Supply lines hidden.", MessageType.Info);
            RenderMap();
        }

        // Draws mine markers and (when enabled) supply lines in the owner's player color
        // — solid when connected, dashed when the line is cut.
        private void RenderMineOverlays(Player humanPlayer)
        {
            double half = TILE_SIZE / 2.0;
            foreach (var p in game.Players)
            {
                foreach (var s in p.Structures)
                {
                    if (!(s is Mine mine)) continue;

                    bool ownedByHuman = mine.OwnerId == humanPlayer.PlayerId;
                    bool visible = humanPlayer.FogOfWar.TryGetValue(mine.Position, out var vis) &&
                                   vis == VisibilityLevel.Visible;
                    if (!ownedByHuman && !visible) continue;

                    // Supply line for the human's own mines, in the owner's player color
                    // (solid when connected, dashed when cut).
                    if (showSupplyLines && ownedByHuman && mine.SupplyPath != null && mine.SupplyPath.Count > 1)
                    {
                        var poly = new System.Windows.Shapes.Polyline
                        {
                            Stroke = GetPlayerBrush(mine.OwnerId),
                            StrokeThickness = 2,
                            Opacity = 0.9,
                            IsHitTestVisible = false
                        };
                        if (!mine.IsConnected)
                            poly.StrokeDashArray = new System.Windows.Media.DoubleCollection { 3, 3 };
                        foreach (var pt in mine.SupplyPath)
                            poly.Points.Add(new System.Windows.Point(pt.X * TILE_SIZE + half, pt.Y * TILE_SIZE + half));
                        Canvas.SetZIndex(poly, 11);
                        _overlayLayer.Children.Add(poly);
                    }

                    // The mine itself is drawn by MapRenderer (DrawMineEmblem); only the
                    // supply line is an overlay.
                }
            }
        }

        // Shows where the selected unit's multi-turn move is heading: a dotted line along
        // the rest of its path and a marker on the destination. Until now the only sign of
        // a waypoint was a line of text in the side panel.
        private void RenderWaypointOverlay()
        {
            if (selectedUnit == null || selectedUnit.Position.X < 0)
                return;

            AutomaticOrder order = game.AutomaticOrdersQueue.FirstOrDefault(o =>
                o.OrderType == AutomaticOrderType.MoveTo && ReferenceEquals(o.Unit, selectedUnit));
            if (order == null)
                return;

            // The order caches its path once it has started moving; before that, ask the map.
            List<TilePosition> path = order.CurrentPath.Count > 0 && order.PathIndex < order.CurrentPath.Count
                ? order.CurrentPath.Skip(Math.Max(0, order.PathIndex - 1)).ToList()
                : game.Map.FindPath(selectedUnit.Position, order.Destination, selectedUnit);
            if (path.Count < 2)
                return;

            double half = TILE_SIZE / 2.0;
            var line = new System.Windows.Shapes.Polyline
            {
                Stroke = System.Windows.Media.Brushes.White,
                StrokeThickness = Math.Max(1.5, TILE_SIZE / 14.0),
                StrokeDashArray = new System.Windows.Media.DoubleCollection { 1, 2.2 },
                StrokeDashCap = System.Windows.Media.PenLineCap.Round,
                StrokeLineJoin = System.Windows.Media.PenLineJoin.Round,
                Opacity = 0.9,
                IsHitTestVisible = false
            };
            line.Points.Add(new System.Windows.Point(selectedUnit.Position.X * TILE_SIZE + half, selectedUnit.Position.Y * TILE_SIZE + half));
            foreach (TilePosition step in path.Skip(1))
                line.Points.Add(new System.Windows.Point(step.X * TILE_SIZE + half, step.Y * TILE_SIZE + half));
            _overlayLayer.Children.Add(line);

            double size = TILE_SIZE * 0.5;
            var marker = new System.Windows.Shapes.Ellipse
            {
                Width = size,
                Height = size,
                Stroke = System.Windows.Media.Brushes.White,
                StrokeThickness = Math.Max(1.5, TILE_SIZE / 12.0),
                Fill = new SolidColorBrush(System.Windows.Media.Color.FromArgb(90, 255, 255, 255)),
                IsHitTestVisible = false
            };
            Canvas.SetLeft(marker, order.Destination.X * TILE_SIZE + half - size / 2);
            Canvas.SetTop(marker, order.Destination.Y * TILE_SIZE + half - size / 2);
            _overlayLayer.Children.Add(marker);
        }


        private void UpdateGameInfo()
        {
            TurnNumberText.Text = $"Turn: {game.TurnNumber}";

            if (game.CurrentPlayer.PlayerId == 0)
            {
                CurrentPlayerText.Text = $"Player: {game.CurrentPlayer.Name}";
            }
            else
            {
                CurrentPlayerText.Text = $"Player: {game.CurrentPlayer.Name}";
            }
        }

        // A left click on the map, acted on when the button is released without a drag
        // (see MapScrollViewer_PreviewMouseUp). clickCount is that of the press: 2 for the
        // second press of a double-click.
        private void HandleMapLeftClick(Point clickPos, int clickCount)
        {
            HideAttackOdds();
            if (game.HasSurrendered || !IsHumanInputAllowed())
                return;

            TilePosition tilePos = new TilePosition((int)(clickPos.X / TILE_SIZE), (int)(clickPos.Y / TILE_SIZE));

            if (!game.Map.IsValidPosition(tilePos))
                return;

            if (isSelectingBomberTarget)
            {
                HandleBomberTargetSelection(tilePos);
                RefreshBombSight();
                // A double-click on a valid target chooses it and launches
                if (clickCount == 2 && StartBombingRunButton.IsEnabled && _pendingBombTarget.HasValue && _pendingBombTarget.Value.Equals(tilePos))
                    StartBombingRunButton_Click(this, new RoutedEventArgs());
                return;
            }

            if (isSelectingGeosyncLocation)
            {
                HandleGeosyncPlacement(tilePos);
                return;
            }

            if (isSelectingBridgeTarget && sapperForBridge != null)
            {
                if (sapperForBridge.CanBuildBridgeAt(tilePos, game.Map))
                {
                    sapperForBridge.StartBuildingBridge(tilePos);
                    AddMessage($"Sapper began building a bridge. 1 turn remaining.", MessageType.Info);
                    isSelectingBridgeTarget = false;
                    sapperForBridge = null;
                    SelectUnit(selectedUnit);
                    RenderMap();
                }
                else
                {
                    AddMessage("Cannot build bridge here! Must be single-tile water with land on 2+ sides.", MessageType.Error);
                }
                return;
            }

            // NEW: Handle patrol waypoint selection
            if (isSelectingPatrolWaypoints)
            {
                HandlePatrolWaypointSelection(tilePos);
                return;
            }

            Tile tile = game.Map.GetTile(tilePos);

            // Check for units at this position (satellites are not picked by a click). A building
            // sapper IS: it is on sentry, so Next Unit never reaches it, and a click is the only
            // way to get to its Cancel Build button.
            List<Unit> friendlyUnits = tile.Units
                .Where(u => u.OwnerId == game.CurrentPlayer.PlayerId &&
                            !(u is Satellite))
                .ToList();

            if (friendlyUnits.Count > 1)
            {
                // Multiple units stacked - show selection dialog
                ShowUnitStackSelection(friendlyUnits, tilePos);
                return;
            }
            else if (friendlyUnits.Count == 1)
            {
                SelectUnit(friendlyUnits[0]);
                CenterOnPosition(friendlyUnits[0].Position);
                RenderMap();
                return;
            }

            // Check for structures at this position
            if (tile.Structure != null && tile.Structure.OwnerId == game.CurrentPlayer.PlayerId)
            {
                SelectStructure(tile.Structure);
                CenterOnPosition(tile.Structure.Position);
                RenderMap();
                return;
            }

            // Show tile information
            SelectTile(tilePos);
            RenderMap();
        }

        private void HandlePatrolWaypointSelection(TilePosition tilePos)
        {
            if (patrolWaypoints.Count >= Game.MaxPatrolWaypoints)
            {
                AddMessage($"Maximum {Game.MaxPatrolWaypoints} waypoints. Remove last waypoint or start patrol.", MessageType.Warning);
                return;
            }

            // Don't allow selecting the same position as start or previous waypoint
            if (tilePos.Equals(patrolStartPosition))
            {
                AddMessage("Cannot select starting position as waypoint!", MessageType.Warning);
                return;
            }

            if (patrolWaypoints.Count > 0 && tilePos.Equals(patrolWaypoints[patrolWaypoints.Count - 1]))
            {
                AddMessage("Cannot select same position twice!", MessageType.Warning);
                return;
            }

            patrolWaypoints.Add(tilePos);
            PatrolWaypointsList.Items.Add($"Waypoint {patrolWaypoints.Count}: ({tilePos.X}, {tilePos.Y})");

            AddMessage($"Waypoint {patrolWaypoints.Count} set at ({tilePos.X}, {tilePos.Y})", MessageType.Info);

            if (patrolWaypoints.Count == Game.MaxPatrolWaypoints)
            {
                AddMessage("Maximum waypoints set. Click 'Start Patrol' to begin.", MessageType.Info);
            }
        }

        private void ClearLastWaypointButton_Click(object sender, RoutedEventArgs e)
        {
            if (patrolWaypoints.Count > 0)
            {
                patrolWaypoints.RemoveAt(patrolWaypoints.Count - 1);
                PatrolWaypointsList.Items.RemoveAt(PatrolWaypointsList.Items.Count - 1);
                AddMessage("Last waypoint removed", MessageType.Info);
            }
        }

        private void StartPatrolButton_Click(object sender, RoutedEventArgs e)
        {
            if (patrolWaypoints.Count == 0)
            {
                AddMessage("Must set at least one waypoint!", MessageType.Warning);
                return;
            }

            // Start, then each waypoint in turn, then round again (Game.PatrolCircuit)
            List<TilePosition> fullRoute = Game.PatrolCircuit(patrolStartPosition, patrolWaypoints);

            AddMessage("Patrol route: " + string.Join(" → ", fullRoute.Select(p => $"({p.X},{p.Y})"))
                       + $" → back to ({patrolStartPosition.X},{patrolStartPosition.Y}), and round again", MessageType.Info);

            // Create patrol order
            AutomaticOrder patrolOrder = new AutomaticOrder(unitOnPatrol, patrolStartPosition, AutomaticOrderType.Patrol);
            patrolOrder.PatrolWaypoints = fullRoute;

            // Start at waypoint 1, not 0, since unit is already at position 0
            patrolOrder.CurrentWaypointIndex = 1;

            game.AddAutomaticOrder(patrolOrder);

            // Handle aircraft takeoff if needed
            if (unitOnPatrol is AirUnit airUnit && airUnit.HomeBaseId != -1)
            {
                Structure homeBase = null;
                foreach (Structure structure in game.CurrentPlayer.Structures)
                {
                    if (structure.StructureId == airUnit.HomeBaseId)
                    {
                        homeBase = structure;
                        break;
                    }
                }

                if (homeBase != null)
                {
                    TilePosition adjacentPos = FindAdjacentEmptyTile(homeBase.Position, airUnit);
                    if (adjacentPos.X != -1)
                    {
                        if (homeBase is Base baseStructure)
                        {
                            baseStructure.Airport.Remove(airUnit);
                        }
                        else if (homeBase is City city)
                        {
                            city.Airport.Remove(airUnit);
                        }

                        airUnit.Position = adjacentPos;
                        airUnit.HomeBaseId = -1;
                        airUnit.Fuel = airUnit.MaxFuel;

                        Tile tile = game.Map.GetTile(adjacentPos);
                        tile.Units.Add(airUnit);

                        AddMessage($"{airUnit.GetName()} took off and beginning patrol", MessageType.Movement);
                    }
                }
            }
            else
            {
                AddMessage($"{unitOnPatrol.GetName()} starting patrol with {patrolWaypoints.Count} waypoint(s)", MessageType.Movement);
            }

            isSelectingPatrolWaypoints = false;
            unitOnPatrol = null;
            patrolWaypoints = null;
            PatrolSetupPanel.Visibility = Visibility.Collapsed;

            _ = ProcessAutomaticOrdersWithVisuals();
        }

        private void CancelPatrolButton_Click(object sender, RoutedEventArgs e)
        {
            isSelectingPatrolWaypoints = false;
            unitOnPatrol = null;
            patrolWaypoints = null;
            PatrolSetupPanel.Visibility = Visibility.Collapsed;

            AddMessage("Patrol setup cancelled", MessageType.Info);
        }

        private void MapCanvas_MouseRightButtonDown(object sender, MouseButtonEventArgs e)
        {
            HideAttackOdds();
            if (game.HasSurrendered || !IsHumanInputAllowed())
                return;

            if (selectedUnit == null)
                return;

            Point clickPos = e.GetPosition(MapCanvas);
            TilePosition tilePos = new TilePosition((int)(clickPos.X / TILE_SIZE), (int)(clickPos.Y / TILE_SIZE));

            if (!game.Map.IsValidPosition(tilePos))
                return;

            // If destination has enemy units or is an unbreached enemy structure, fall through to
            // MoveUnit so combat / siege logic handles it normally (no multi-turn waypoint).
            Tile destTile = game.Map.GetTile(tilePos);
            bool hasEnemyUnit = destTile.Units.Any(u => u.OwnerId != game.CurrentPlayer.PlayerId && !(u is Satellite));
            bool isEnemyStructure = destTile.Structure != null
                && (destTile.Structure is Base || destTile.Structure is City)
                && destTile.Structure.OwnerId != game.CurrentPlayer.PlayerId
                && destTile.Structure.Life > 0;

            if (!hasEnemyUnit && !isEnemyStructure)
            {
                // Check if the destination is beyond this turn's movement allowance.
                List<TilePosition> path = game.Map.FindPath(selectedUnit.Position, tilePos, selectedUnit);
                if (path.Count > 1)
                {
                    double totalCost = 0;
                    for (int i = 1; i < path.Count; i++)
                        totalCost += game.Map.GetTile(path[i]).GetMovementCost(selectedUnit);

                    if (totalCost > selectedUnit.MovementPoints)
                    {
                        // Set a multi-turn waypoint using the existing automation engine.
                        game.AddAutomaticOrder(selectedUnit, tilePos, AutomaticOrderType.MoveTo);
                        AddMessage($"📍 Waypoint set → ({tilePos.X},{tilePos.Y}). {selectedUnit.GetName()} will advance over multiple turns.", MessageType.Info);

                        // Move as far as possible this turn immediately.
                        _ = ProcessAutomaticOrdersWithVisuals();
                        return;
                    }
                }
            }

            // Normal single-turn move (or combat / siege).
            MoveUnit(selectedUnit, tilePos);
        }

        // ───────── attack odds on hover ─────────
        // With one of your units selected, pointing at something it could attack shows what
        // the attack is likely to do, before you commit to it. The figures come from
        // Game.EstimateCombat, which works from the same numbers the fight itself uses.

        private FrameworkElement _oddsPopup;
        private TilePosition _oddsTile = new TilePosition(-1, -1);

        private void HideAttackOdds()
        {
            if (_oddsPopup != null)
            {
                EffectsLayer.Children.Remove(_oddsPopup);
                _oddsPopup = null;
            }
            _oddsTile = new TilePosition(-1, -1);
        }

        private void MapCanvas_MouseLeave(object sender, MouseEventArgs e)
        {
            HideAttackOdds();
            HideTileHint();
            if (_bombHoverTile.HasValue)
            {
                _bombHoverTile = null;
                RefreshBombSight();   // the card falls back to the chosen target
            }
        }

        // --------- what is under the pointer ---------
        // A strip at the bottom-left of the map, filled in as the pointer moves: terrain,
        // what it costs the selected unit to enter, the defender's bonus, the resource, the
        // owner, and any structure and units - limited to what the player can see. Finding
        // any of this used to take a click, which also dropped the current selection.

        private TilePosition _hintTile = new TilePosition(-1, -1);

        private void HideTileHint()
        {
            TileHintPanel.Visibility = Visibility.Collapsed;
            _hintTile = new TilePosition(-1, -1);
        }

        private void AddHint(string text, System.Windows.Media.Brush foreground = null, System.Windows.Media.Color? swatch = null, bool bold = false)
        {
            if (TileHintContent.Children.Count > 0)
                TileHintContent.Children.Add(new TextBlock
                {
                    Text = "\u00b7",
                    Margin = new Thickness(8, 0, 8, 0),
                    Foreground = (System.Windows.Media.Brush)FindResource("TextMutedBrush"),
                    VerticalAlignment = VerticalAlignment.Center
                });

            if (swatch.HasValue)
                TileHintContent.Children.Add(new Border
                {
                    Width = 10,
                    Height = 10,
                    CornerRadius = new CornerRadius(2),
                    Margin = new Thickness(0, 0, 6, 0),
                    Background = new SolidColorBrush(swatch.Value),
                    BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromArgb(120, 255, 255, 255)),
                    BorderThickness = new Thickness(1),
                    VerticalAlignment = VerticalAlignment.Center
                });

            TileHintContent.Children.Add(new TextBlock
            {
                Text = text,
                FontSize = 12,
                FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = foreground ?? System.Windows.Media.Brushes.White,
                VerticalAlignment = VerticalAlignment.Center
            });
        }

        private string OwnerName(int playerId) =>
            game.Players.FirstOrDefault(p => p.PlayerId == playerId)?.Name ?? "Nobody";

        private void UpdateTileHint(TilePosition position)
        {
            if (position.Equals(_hintTile))
                return;
            _hintTile = position;

            Player human = game.Players[0];
            Tile tile = game.Map.GetTile(position);
            var muted = (System.Windows.Media.Brush)FindResource("TextMutedBrush");
            TileHintContent.Children.Clear();
            TileHintPanel.Visibility = Visibility.Visible;

            if (!human.FogOfWar.TryGetValue(position, out VisibilityLevel visibility) || visibility == VisibilityLevel.Hidden)
            {
                AddHint($"Unexplored ({position.X},{position.Y})", muted);
                return;
            }

            AddHint($"{GetTerrainDisplayName(tile.Terrain)} ({position.X},{position.Y})", null, MapRenderer.TerrainColor(tile.Terrain), bold: true);

            // Cost to enter, for the selected unit if there is one, otherwise for a land unit
            bool forSelected = selectedUnit != null && selectedUnit.OwnerId == human.PlayerId && selectedUnit.Position.X >= 0;
            Unit mover = forSelected ? selectedUnit : new Army();
            string who = forSelected ? selectedUnit.GetName() : "Land units";
            double cost = tile.GetMovementCost(mover);
            if (!tile.CanUnitEnter(mover) || cost == double.MaxValue)
                AddHint($"{who}: cannot enter", new SolidColorBrush(System.Windows.Media.Color.FromRgb(255, 130, 120)));
            else
                AddHint($"{who}: {cost:0.#} to enter");

            int defence = Game.GetTerrainDefenseBonus(tile.Terrain);
            if (defence > 0)
                AddHint($"Defender +{defence}", System.Windows.Media.Brushes.LightBlue);

            if (tile.HasBridge)
                AddHint("Bridge", System.Windows.Media.Brushes.SandyBrown);

            if (tile.Resource != ResourceType.None && (tile.Resource != ResourceType.Uranium || human.HasHighTechnology))
                AddHint(ResourceRegistry.Get(tile.Resource).DisplayName, System.Windows.Media.Brushes.Gold);

            if (visibility != VisibilityLevel.Visible)
            {
                AddHint("not in view", muted);
                return;
            }

            if (tile.Structure != null)
            {
                Structure s = tile.Structure;
                AddHint($"{s.GetName()}  {s.Life}/{s.MaxLife}  ({OwnerName(s.OwnerId)})", null, MapRenderer.PlayerColor(s.OwnerId));
            }
            else if (tile.OwnerId >= 0)
            {
                AddHint($"{OwnerName(tile.OwnerId)}'s ground", null, MapRenderer.PlayerColor(tile.OwnerId));
            }

            List<Unit> units = tile.Units.Where(u => !(u is Satellite) && !game.IsHiddenFrom(u, human.PlayerId)).ToList();
            if (units.Count > 0)
            {
                Unit top = units[0];
                // An enemy spy still in disguise reads as the Army it appears to be
                string name = top is Spy spy && !spy.IsRevealed && top.OwnerId != human.PlayerId ? "Army" : top.GetName();
                string more = units.Count > 1 ? $"  +{units.Count - 1} more" : "";
                AddHint($"{name}{(top.IsElite ? " (elite)" : top.IsVeteran ? " (veteran)" : "")}  {top.Life}/{top.MaxLife}  ({OwnerName(top.OwnerId)}){more}",
                    null, MapRenderer.PlayerColor(top.OwnerId));
            }

            foreach (Game.SupplyLineInfo line in game.SupplyLinesThrough(position, human))
                AddHint($"{ResourceRegistry.Get(line.Mine.Resource).DisplayName} supply line{(line.Delivering ? "" : " (cut)")}",
                    null, MapRenderer.PlayerColor(line.Mine.OwnerId));

            if (tile.Units.Any(u => u is Satellite))
                AddHint("satellite overhead", muted);
        }

        // --------- log: go to the place a message names ---------

        private void MessageRow_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is GameMessage message
                && message.Location is TilePosition place && game.Map.IsValidPosition(place))
            {
                CenterOnPosition(place);
                FlashTile(place);
            }
        }

        private void UpdateAttackOdds(TilePosition tile)
        {
            if (tile.Equals(_oddsTile))
                return;
            HideAttackOdds();
            _oddsTile = tile;

            Unit unit = selectedUnit;
            if (unit == null || game.HasSurrendered || !IsHumanInputAllowed() || isSelectingBomberTarget) return;
            if (unit.OwnerId != game.CurrentPlayer.PlayerId || unit.Position.X < 0 || unit.Attack <= 0) return;
            if (!IsVisibleToHuman(tile)) return;

            Tile target = game.Map.GetTile(tile);
            int reach = Math.Max(Math.Abs(unit.Position.X - tile.X), Math.Abs(unit.Position.Y - tile.Y));
            if (reach == 0) return;

            // The same order of precedence MoveUnit applies when the tile is right-clicked
            Unit enemyUnit = target.Units.FirstOrDefault(u => u.OwnerId != unit.OwnerId && !(u is Satellite) && !game.IsHiddenFrom(u, unit.OwnerId));
            bool enemyMine = target.Structure is Mine && target.Structure.OwnerId != unit.OwnerId && !(unit is Miner);
            bool enemyStronghold = (target.Structure is Base || target.Structure is City)
                                   && target.Structure.OwnerId != unit.OwnerId && target.Structure.Life > 0 && enemyUnit == null;

            if (enemyMine || enemyStronghold)
            {
                if (reach > 1) return;
                if (!game.CanAttackStructure(unit, out _)) return;
                var (hitChance, average, most) = game.EstimateStructureAttack(unit, target.Structure);
                string damage = hitChance <= 0 ? "cannot hurt it"
                              : most <= 1 ? "1 damage on a hit"
                              : $"about {average:0.#} damage on a hit (up to {most})";
                ShowOddsPopup(tile, $"{unit.GetName()} \u2192 {target.Structure.GetName()}",
                    $"Hit {hitChance:P0}  \u00b7  {damage}",
                    $"{target.Structure.Life}/{target.Structure.MaxLife} life",
                    hitChance, 0, 0, unit.MovementPoints <= 0 ? "No movement left this turn" : null);
                return;
            }

            if (enemyUnit == null) return;
            if (enemyUnit is Spy spy && !spy.IsRevealed) return;   // it looks like an ordinary unit; give nothing away

            string blocked = null;
            if (!game.CanAttack(unit, enemyUnit, out string notAllowed))
            {
                if (reach > 1) return;
                blocked = notAllowed;
            }
            else if (unit is Artillery artillery)
            {
                if (reach > 1)
                {
                    if (Math.Abs(unit.Position.X - tile.X) + Math.Abs(unit.Position.Y - tile.Y) > artillery.AttackRange) return;
                    if (unit.MovementPoints < unit.MaxMovementPoints) blocked = "Artillery that has moved cannot fire at range";
                }
                else if (artillery.HasAttackedThisTurn) blocked = "Artillery attacks once per turn";
            }
            else if (reach > 1) return;

            if (blocked == null && reach <= 1 && unit.MovementPoints < target.GetAttackCost(unit))
                blocked = "Not enough movement left to attack";

            Game.CombatOdds odds = game.EstimateCombat(unit, enemyUnit, unit.Position);
            string perRound = odds.Ranged
                ? $"Volley always hits for {odds.RangedDamage}"
                : $"Win a round {odds.RoundWin:P0}";
            string outcome = $"Destroy it {odds.DefenderDestroyed:P0}  \u00b7  Lose yours {odds.AttackerDestroyed + odds.BothDestroyed:P0}  \u00b7  Break off {odds.BrokenOff:P0}";
            ShowOddsPopup(tile, $"{unit.GetName()} \u2192 {enemyUnit.GetName()}  ({enemyUnit.Life}/{enemyUnit.MaxLife})",
                perRound, outcome, odds.DefenderDestroyed, odds.BrokenOff, odds.AttackerDestroyed + odds.BothDestroyed, blocked);
        }

        // A small card beside the target: title, two lines, and a bar split green / grey /
        // red for "you win" / "undecided" / "you lose".
        private void ShowOddsPopup(TilePosition tile, string title, string line1, string line2,
                                   double good, double neutral, double bad, string warning)
        {
            const double barWidth = 190;
            var panel = new StackPanel { Width = barWidth };
            panel.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.Bold, Foreground = System.Windows.Media.Brushes.White, FontSize = 13 });
            panel.Children.Add(new TextBlock { Text = line1, Foreground = System.Windows.Media.Brushes.White, FontSize = 12, Margin = new Thickness(0, 3, 0, 4) });

            double rest = Math.Max(0, 1 - good - neutral - bad);
            var bar = new StackPanel { Orientation = Orientation.Horizontal, Height = 8 };
            void Segment(double share, byte r, byte g, byte b)
            {
                if (share > 0)
                    bar.Children.Add(new Border { Width = barWidth * share, Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(r, g, b)) });
            }
            Segment(good, 70, 210, 100);
            Segment(neutral + rest, 110, 122, 144);
            Segment(bad, 235, 80, 70);
            panel.Children.Add(new Border { Child = bar, CornerRadius = new CornerRadius(4), ClipToBounds = true });

            panel.Children.Add(new TextBlock
            {
                Text = line2,
                Foreground = (System.Windows.Media.Brush)FindResource("TextMutedBrush"),
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 4, 0, 0)
            });
            if (warning != null)
            {
                panel.Children.Add(new TextBlock
                {
                    Text = warning,
                    Foreground = (System.Windows.Media.Brush)FindResource("WarningBrush"),
                    FontSize = 11,
                    FontWeight = FontWeights.SemiBold,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 4, 0, 0)
                });
            }

            var card = new Border
            {
                Child = panel,
                Padding = new Thickness(10, 8, 10, 9),
                CornerRadius = new CornerRadius(8),
                Background = new SolidColorBrush(System.Windows.Media.Color.FromArgb(240, 18, 24, 38)),
                BorderBrush = (System.Windows.Media.Brush)FindResource("BorderStrongBrush"),
                BorderThickness = new Thickness(1),
                IsHitTestVisible = false
            };
            card.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));

            // Beside the target, on the side away from the attacking unit so the card does
            // not sit on top of it; the other side if that would run off the map.
            double rightSide = (tile.X + 1) * TILE_SIZE + 8;
            double leftSide = tile.X * TILE_SIZE - 8 - card.DesiredSize.Width;
            bool attackerIsToTheRight = selectedUnit != null && selectedUnit.Position.X > tile.X;
            double left = attackerIsToTheRight ? leftSide : rightSide;
            if (left < 0) left = rightSide;
            else if (left + card.DesiredSize.Width > MapCanvas.Width) left = leftSide;
            double top = Math.Min(Math.Max(0, tile.Y * TILE_SIZE - 6), Math.Max(0, MapCanvas.Height - card.DesiredSize.Height));
            Canvas.SetLeft(card, Math.Max(0, left));
            Canvas.SetTop(card, top);

            EffectsLayer.Children.Add(card);
            _oddsPopup = card;
        }

        private void MapCanvas_MouseMove(object sender, MouseEventArgs e)
        {
            Point hover = e.GetPosition(MapCanvas);
            var hoverTile = new TilePosition((int)(hover.X / TILE_SIZE), (int)(hover.Y / TILE_SIZE));
            if (game.Map.IsValidPosition(hoverTile)) { UpdateAttackOdds(hoverTile); UpdateTileHint(hoverTile); }
            else { HideAttackOdds(); HideTileHint(); }

            if (!isSelectingBomberTarget || bomberForMission == null) return;

            if (!game.Map.IsValidPosition(hoverTile)) return;
            if (_bombHoverTile.HasValue && _bombHoverTile.Value.Equals(hoverTile)) return;
            _bombHoverTile = hoverTile;
            RefreshBombSight();
        }

        // ───────────────────────── Bombing mission targeting ─────────────────────────

        private int BombReach() =>
            Bomber.EffectiveRangeTiles(bomberForMission, IncludeTankerCheckbox.IsChecked == true);

        // Redraws the targeting picture from the current state; removes it when no mission
        // is being planned. Safe to call at any time.
        private void RefreshBombSight()
        {
            if (!isSelectingBomberTarget || bomberForMission == null || bomberForMission.Position.X < 0)
            {
                _bombSight?.Clear();
                return;
            }

            var state = new BombSightState
            {
                TileSize = TILE_SIZE, MapWidth = game.Map.Width, MapHeight = game.Map.Height,
                Bomber = bomberForMission.Position, Range = BombReach(),
                Hover = _bombHoverTile, Locked = _pendingBombTarget, Home = _bombHome
            };
            TilePosition? described = _bombHoverTile ?? _pendingBombTarget;
            if (described.HasValue)
                DescribeBombTarget(described.Value, state);

            (_bombSight ??= new BombSight()).Draw(EffectsLayer, state);
        }

        // Fills in the card: what is on the tile as far as the player can see, how far it
        // is, and what the strike is likely to do - from the estimates the strike itself uses.
        private void DescribeBombTarget(TilePosition at, BombSightState state)
        {
            Brush plain = Brushes.Gainsboro, muted = new SolidColorBrush(Color.FromRgb(150, 162, 178));
            Brush good = Brushes.LightGreen, warn = Brushes.Orange, bad = Brushes.Salmon;
            Bomber bomber = bomberForMission;
            Tile tile = game.Map.GetTile(at);
            bool locked = _pendingBombTarget.HasValue && _pendingBombTarget.Value.Equals(at);

            state.Title = $"{(locked ? "TARGET" : "Sight")}  ({at.X},{at.Y})";
            int distance = Math.Max(Math.Abs(at.X - bomber.Position.X), Math.Abs(at.Y - bomber.Position.Y));
            if (distance > state.Range)
            {
                state.Lines.Add(($"OUT OF RANGE: {distance} tiles, reach {state.Range}", bad));
                if (IncludeTankerCheckbox.IsEnabled && IncludeTankerCheckbox.IsChecked != true
                    && distance <= Bomber.EffectiveRangeTiles(bomber, true))
                    state.Lines.Add(("In reach with the tanker", warn));
                return;
            }

            int rounds = Math.Max(1, (int)Math.Ceiling(distance / bomber.MaxMovementPoints));
            state.Lines.Add(($"{distance} tiles  \u00b7  about {rounds} round{(rounds == 1 ? "" : "s")} to reach", plain));

            if (!IsVisibleToHuman(at))
            {
                state.Lines.Add(("Not in view: you cannot see what is there now", muted));
                return;
            }

            int me = bomber.OwnerId;
            bool anything = false;

            if (tile.Structure != null)
            {
                Structure structure = tile.Structure;
                anything = true;
                if (structure.OwnerId == me)
                {
                    state.Lines.Add(($"Your own {structure.GetName()}", bad));
                }
                else
                {
                    state.Lines.Add(($"{structure.GetName()}  {structure.Life}/{structure.MaxLife}  ({OwnerName(structure.OwnerId)})", MapRenderer.PlayerBrush(structure.OwnerId)));
                    if (HydrogenBombCheckbox.IsChecked == true)
                    {
                        state.Lines.Add(($"Hydrogen bomb: certain hit  \u00b7  {Game.HydrogenBombDamage} damage", good));
                    }
                    else
                    {
                        var (hit, average, most) = game.EstimateStructureAttack(bomber, structure);
                        state.Lines.Add((hit <= 0 ? "The bombs cannot hurt it"
                            : $"Hit {hit:P0}  \u00b7  about {average:0.#} damage (up to {most})", hit <= 0 ? bad : good));
                    }
                }
            }

            List<Unit> foes = tile.Units.Where(u => u.OwnerId != me && !game.IsHiddenFrom(u, me) && game.CanAttack(bomber, u, out _)).ToList();
            if (foes.Count > 0)
            {
                anything = true;
                Unit top = foes[0];
                string name = top is Spy spy && !spy.IsRevealed ? "Army" : top.GetName();
                string more = foes.Count > 1 ? $"  +{foes.Count - 1} more" : "";
                state.Lines.Add(($"{name}  {top.Life}/{top.MaxLife}  ({OwnerName(top.OwnerId)}){more}", MapRenderer.PlayerBrush(top.OwnerId)));
                Game.CombatOdds odds = game.EstimateCombat(bomber, top, bomber.Position);
                state.Lines.Add(($"Destroy it {odds.DefenderDestroyed:P0}  \u00b7  lose the bomber {odds.AttackerDestroyed + odds.BothDestroyed:P0}",
                    odds.DefenderDestroyed >= odds.AttackerDestroyed + odds.BothDestroyed ? good : warn));
                if (AvailableEscortsList.SelectedItems.Count > 0)
                    state.Lines.Add(("Escorts take the defenders' fire first", muted));
            }
            else if (tile.Units.Any(u => u.OwnerId == me && !(u is Satellite)) && tile.Structure == null)
            {
                anything = true;
                state.Lines.Add(("Your own units", bad));
            }

            if (!anything)
                state.Lines.Add(("Nothing here to bomb", muted));
        }

        // The tanker doubles the reach. A target chosen with it may be out of reach without it.
        private void TankerChoiceChanged()
        {
            if (!isSelectingBomberTarget || bomberForMission == null) return;

            BomberRangeText.Text = $"Range: {BombReach()} tiles" + (IncludeTankerCheckbox.IsChecked == true ? "  (with tanker)" : "");
            if (_pendingBombTarget.HasValue)
            {
                TilePosition target = _pendingBombTarget.Value;
                int distance = Math.Max(Math.Abs(target.X - bomberForMission.Position.X), Math.Abs(target.Y - bomberForMission.Position.Y));
                if (distance > BombReach())
                {
                    _pendingBombTarget = null;
                    StartBombingRunButton.IsEnabled = false;
                    BombTargetText.Text = "— target out of reach without the tanker —";
                }
            }
            RefreshBombSight();
        }

        // ───────────────────────── Enterprise News Network ─────────────────────────

        // Headlines waiting their turn on the ticker. The bar is shown only while there is
        // one to read: it drops in, each headline crosses once, and it goes away again.
        private readonly Queue<string> _newsQueue = new Queue<string>();
        private bool _newsPlaying;
        // The pace of the crawl. 150 was too fast to read; about 100 is a comfortable
        // reading speed for a line of this size. NewsLeftMargin is the text's Canvas.Left.
        private const double NewsPixelsPerSecond = 100;
        private const double NewsLeftMargin = 16;

        /// <summary>
        /// Collects what has happened since last time, has the news desk write it up, logs
        /// each headline and starts the ticker. Called wherever the engine's own messages
        /// are drained, and after a fight of the player's own.
        /// </summary>
        private void ShowNews()
        {
            if (game == null) return;
            game.GatherNews(0);
            foreach (string headline in NewsDesk.Compose(game, 0))
            {
                _newsQueue.Enqueue(headline);
                AddMessage($"📻 {headline}", MessageType.Info);
            }
            if (!_newsPlaying) PlayNextHeadline();
        }

        /// <summary>Puts one headline on the ticker and in the log, as ShowNews does for the day's news.</summary>
        private void Announce(string headline)
        {
            _newsQueue.Enqueue(headline);
            AddMessage($"📻 {headline}", MessageType.Info);
            if (!_newsPlaying) PlayNextHeadline();
        }

        private void PlayNextHeadline()
        {
            var slide = TimeSpan.FromMilliseconds(220);
            if (_newsQueue.Count == 0)
            {
                _newsPlaying = false;
                if (NewsBar.Visibility != Visibility.Visible) return;
                var leave = new System.Windows.Media.Animation.DoubleAnimation(0, -NewsBar.Height, slide);
                leave.Completed += (_, _) => { if (!_newsPlaying) NewsBar.Visibility = Visibility.Collapsed; };
                NewsBarShift.BeginAnimation(TranslateTransform.YProperty, leave);
                return;
            }

            _newsPlaying = true;
            NewsText.Text = _newsQueue.Dequeue();
            if (NewsBar.Visibility != Visibility.Visible)
            {
                NewsBar.Visibility = Visibility.Visible;
                NewsBarShift.BeginAnimation(TranslateTransform.YProperty,
                    new System.Windows.Media.Animation.DoubleAnimation(-NewsBar.Height, 0, slide));
            }
            NewsBar.UpdateLayout();
            NewsText.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            double lane = NewsLane.ActualWidth > 0 ? NewsLane.ActualWidth : 900;
            double length = NewsText.DesiredSize.Width;
            // The crawl: in from the right edge, across, and out at the left, at one steady
            // pace. The text is a cached bitmap moved by its render transform, so a frame
            // costs no layout and the glyphs are not snapped to whole pixels as they go;
            // moving the element itself (Canvas.Left) did both, and juddered.
            var crawl = new System.Windows.Media.Animation.DoubleAnimation(lane, -length - NewsLeftMargin,
                TimeSpan.FromSeconds((lane + length + NewsLeftMargin) / NewsPixelsPerSecond));
            crawl.Completed += (_, _) => { if (_newsPlaying) PlayNextHeadline(); };
            NewsTextShift.BeginAnimation(TranslateTransform.XProperty, crawl);
        }

        // A click puts the ticker away, with anything still waiting: it is all in the log
        private void NewsBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            _newsQueue.Clear();
            NewsTextShift.BeginAnimation(TranslateTransform.XProperty, null);
            PlayNextHeadline();
            e.Handled = true;
        }

        /// <summary>Developer aid for the render-preview switch: the bar with a headline in it, standing still.</summary>
        internal void ShowNewsStill(string headline)
        {
            NewsText.Text = headline;
            NewsBar.Visibility = Visibility.Visible;
        }

        // The unit's home and what it costs to keep (Upkeep), with the two things a player
        // can do about a unit that costs too much: rehome it, or disband it.
        private void RefreshUpkeepLine(Unit unit)
        {
            Player owner = game.Players.FirstOrDefault(p => p.PlayerId == unit.OwnerId);
            Upkeep.UnitStatus status = owner == null || owner.IsAI ? null : Upkeep.Assess(owner).For(unit);
            if (status == null)
            {
                UpkeepText.Visibility = Visibility.Collapsed;
                UpkeepActionsPanel.Visibility = Visibility.Collapsed;
                return;
            }

            string home = status.Home != null ? $"Home: {status.Home.GetName()}" : "No home";
            string keep = status.Supported ? "kept for nothing" : $"costs {Upkeep.Describe(status.Gold, status.Oil)} a turn";
            string text = $"{home} \u00b7 {keep}";
            Brush colour = status.Supported ? (Brush)FindResource("TextMutedBrush") : Brushes.Khaki;
            if (unit.IsUnpaid)
            {
                bool airborne = unit is AirUnit flier && flier.IsInAir;
                string effect = unit.UnpaidGold || airborne ? "losing 1 life a turn" : "no oil, cannot move";
                text = $"UNPAID: {effect}\n{text}";
                colour = Brushes.Salmon;
            }
            UpkeepText.Text = text;
            UpkeepText.Foreground = colour;
            UpkeepText.Visibility = Visibility.Visible;

            bool canRehome = game.CanSetHome(unit, out Structure offered, out string whyNot);
            SetHomeButton.Content = canRehome ? $"Home at {offered.GetName()}" : "Set home here";
            SetHomeButton.IsEnabled = canRehome;
            SetHomeButton.ToolTip = canRehome
                ? $"Make {offered.GetName()} this unit's home. A city keeps {Upkeep.CityArmySlots} armies and {Upkeep.CityMechanizedSlots} machine for nothing, a base {Upkeep.BaseArmySlots} armies."
                : whyNot;
            System.Windows.Controls.ToolTipService.SetShowOnDisabled(SetHomeButton, true);
            UpkeepActionsPanel.Visibility = Visibility.Visible;
        }

        private void SetHomeButton_Click(object sender, RoutedEventArgs e)
        {
            Unit unit = selectedUnit;
            if (unit == null || !IsHumanInputAllowed() || !game.CanSetHome(unit, out Structure home, out _)) return;
            game.SetHome(unit);
            bool free = Upkeep.Assess(game.CurrentPlayer).For(unit)?.Supported == true;
            AddMessage($"{unit.GetName()} is now homed at {home.GetName()}" + (free ? " and is kept for nothing." : ", which has no place free: it still pays."), MessageType.Info);
            SelectUnit(unit);
            UpdateResourceDisplay();
        }

        private void DisbandButton_Click(object sender, RoutedEventArgs e)
        {
            Unit unit = selectedUnit;
            if (unit == null || !IsHumanInputAllowed()) return;
            if (!MessageDialog.Confirm(this, $"Disband this {unit.GetName()}?\n\nIt is removed for good. Nothing is refunded.", "Disband"))
                return;
            string name = unit.GetName();
            game.DisbandUnit(unit);
            AddMessage($"{name} disbanded.", MessageType.Warning);
            SelectUnit(null);
            game.CurrentPlayer.UpdateVision(game.Map);
            UpdateResourceDisplay();
            UpdateNextButton();
            RenderMap();
        }

        // What a city or base keeps for nothing, and how many of its homed units pay
        private void RefreshSupportLine(Structure structure)
        {
            Player owner = game.Players.FirstOrDefault(p => p.PlayerId == structure.OwnerId);
            if (owner == null || owner.IsAI || !(structure is City || structure is Base))
            {
                SupportText.Visibility = Visibility.Collapsed;
                return;
            }
            Upkeep.Report report = Upkeep.Assess(owner);
            report.Used.TryGetValue(structure, out var used);
            int paying = report.Units.Count(s => s.Home == structure && !s.Supported);
            int armySlots = structure is City ? Upkeep.CityArmySlots : Upkeep.BaseArmySlots;
            int machineSlots = structure is City ? Upkeep.CityMechanizedSlots : Upkeep.BaseMechanizedSlots;
            string keeps = structure.IsUnderFullSiege
                ? "Under siege: keeps no one"
                : $"Keeps {used.Armies}/{armySlots} armies" + (machineSlots > 0 ? $", {used.Mechanized}/{machineSlots} machine" : "") + " for nothing";
            SupportText.Text = paying > 0 ? $"{keeps} \u00b7 {paying} more homed here pay upkeep" : keeps;
            SupportText.Visibility = Visibility.Visible;
        }

        private void SelectUnit(Unit unit)
        {
            selectedUnit = unit;
            selectedStructure = null;

            if (unit == null)
            {
                UnitInfoPanel.Visibility = Visibility.Collapsed;
                StructureInfoPanel.Visibility = Visibility.Collapsed;
                TileInfoPanel.Visibility = Visibility.Collapsed;
                return;
            }

            UnitInfoPanel.Visibility = Visibility.Visible;
            StructureInfoPanel.Visibility = Visibility.Collapsed;
            TileInfoPanel.Visibility = Visibility.Collapsed;

            UnitNameText.Text = unit.GetName();
            UnitStatsText.Text = $"Power: {unit.Power} | Toughness: {unit.Toughness}";
            VeteranBadge.Visibility = unit.IsVeteran ? Visibility.Visible : Visibility.Collapsed;
            VeteranBadgeText.Text = unit.IsElite ? "ELITE" : "VETERAN";
            VeteranBadge.ToolTip = unit.IsElite ? "Elite: +5 in combat, +1 Power and +1 Toughness (already in the figures below)"
                                                : "Veteran: +5 in combat";

            // How far along it is. Unarmed units never fight, so they have nothing to show.
            if (unit.Attack <= 0 && !unit.IsVeteran || unit is Satellite || unit.IsElite)
            {
                ExperienceText.Visibility = Visibility.Collapsed;
            }
            else
            {
                int shown = unit.IsVeteran ? Math.Max(unit.Experience, Unit.VeteranAt) : unit.Experience;
                ExperienceText.Text = unit.IsVeteran
                    ? $"Experience {shown} of {Unit.EliteAt} to elite"
                    : $"Experience {shown} of {Unit.VeteranAt} to veteran";
                ExperienceText.Visibility = Visibility.Visible;
            }
            UnitStatsPanel.Children.Clear();
            UnitStatsPanel.Children.Add(MakeStatRow("Power", unit.Power, System.Windows.Media.Color.FromRgb(255, 138, 92)));
            UnitStatsPanel.Children.Add(MakeStatRow("Toughness", unit.Toughness, System.Windows.Media.Color.FromRgb(108, 180, 255)));
            QueueGlyphPass();

            // A planned route, with the button that drops it. A bombing run is not offered
            // here: it has its own cancel, which also brings the escorts back.
            AutomaticOrder route = RouteOf(unit);
            if (route == null && Game.IsOnPatrol(unit))
            {
                WaypointText.Text = $"Patrolling {unit.CurrentOrders.PatrolWaypoints.Count} waypoints";
                RoutePanel.Visibility = Visibility.Visible;
            }
            else if (route != null)
            {
                string what = route.OrderType == AutomaticOrderType.Patrol ? "Patrolling"
                            : route.OrderType == AutomaticOrderType.ReturnToBase ? "Returning to base at"
                            : "Waypoint \u2192";
                WaypointText.Text = route.OrderType == AutomaticOrderType.Patrol
                    ? what
                    : $"{what} ({route.Destination.X},{route.Destination.Y})";
                RoutePanel.Visibility = Visibility.Visible;
            }
            else
            {
                RoutePanel.Visibility = Visibility.Collapsed;
            }

            // Why it has stopped short with movement left, if it has
            string held = game.RouteHoldReason(unit);
            RouteHoldText.Text = held ?? "";
            RouteHoldText.Visibility = held != null ? Visibility.Visible : Visibility.Collapsed;

            RefreshUpkeepLine(unit);

            // Set unit icon and player color border
            UpdateUnitIcon(unit);

            // Update Life Bar
            double lifePercent = ((double)unit.Life / unit.MaxLife) * 100;
            LifeProgressBar.Value = lifePercent;
            LifeProgressText.Text = $"{unit.Life}/{unit.MaxLife}";

            if (lifePercent > 66)
                LifeProgressBar.Foreground = System.Windows.Media.Brushes.LimeGreen;
            else if (lifePercent > 33)
                LifeProgressBar.Foreground = System.Windows.Media.Brushes.Yellow;
            else
                LifeProgressBar.Foreground = System.Windows.Media.Brushes.Red;

            // Update Movement Bar
            double movementPercent = (unit.MovementPoints / unit.MaxMovementPoints) * 100;
            MovementProgressBar.Value = movementPercent;
            MovementProgressText.Text = $"{unit.MovementPoints:F1}/{unit.MaxMovementPoints}";

            if (movementPercent > 50)
                MovementProgressBar.Foreground = System.Windows.Media.Brushes.DodgerBlue;
            else if (movementPercent > 0)
                MovementProgressBar.Foreground = System.Windows.Media.Brushes.Orange;
            else
                MovementProgressBar.Foreground = System.Windows.Media.Brushes.DarkGray;

            // Hide all specialized buttons and panels by default
            HideAllSpecializedButtons();

            FuelGaugePanel.Visibility = Visibility.Collapsed;
            SubmarinePanel.Visibility = Visibility.Collapsed;
            CarrierCapacityPanel.Visibility = Visibility.Collapsed;
            PatrolBoatWarningText.Visibility = Visibility.Collapsed;
            ArtilleryRangeText.Visibility = Visibility.Collapsed;
            AntiAircraftProximityText.Visibility = Visibility.Collapsed;
            SpyStatusText.Visibility = Visibility.Collapsed;
            SapperBuildText.Visibility = Visibility.Collapsed;

            // Show/hide Sleep vs Wake Up based on unit state
            if (unit.IsAsleep)
            {
                CircularSleepButton.Visibility = Visibility.Collapsed;
                CircularWakeUpButton.Visibility = Visibility.Visible;
            }
            else
            {
                CircularSleepButton.Visibility = Visibility.Visible;
                CircularWakeUpButton.Visibility = Visibility.Collapsed;
            }

            // Handle unit-specific displays and buttons
            if (unit is AirUnit airUnit)
            {
                UpdateAirUnitDisplay(airUnit);
                
                // Land/RTB always available for in-flight air units
                if (airUnit.HomeBaseId == -1)
                {
                    CircularLandButton.Visibility = Visibility.Visible;
                    CircularRTBButton.Visibility = Visibility.Visible;
                }
                
                if (unit is Bomber)
                {
                    bool hasMission = game.AutomaticOrdersQueue
                        .Any(o => o.OrderType == AutomaticOrderType.BombingRun && o.Unit.UnitId == unit.UnitId);
                    // When a mission is queued, show cancel instead of bomb — but keep Land/RTB visible
                    CircularBombButton.Visibility = hasMission ? Visibility.Collapsed : Visibility.Visible;
                    CircularBombButton.IsEnabled = !hasMission;
                    CircularCancelBombButton.Visibility = hasMission ? Visibility.Visible : Visibility.Collapsed;
                }
            }
            else if (unit is Submarine submarine)
            {
                UpdateSubmarineDisplay(submarine);
                CircularSubmergeButton.Visibility = Visibility.Visible;
            }
            else if (unit is Carrier carrier)
            {
                UpdateCarrierDisplay(carrier);
            }
            else if (unit is Transport transport)
            {
                UpdateTransportDisplay(transport);
            }
            else if (unit is PatrolBoat patrolBoat)
            {
                UpdatePatrolBoatDisplay(patrolBoat);
            }
            else if (unit is Artillery artillery)
            {
                UpdateArtilleryDisplay(artillery);
            }
            else if (unit is AntiAircraft antiAircraft)
            {
                UpdateAntiAircraftDisplay(antiAircraft);
            }
            else if (unit is Spy spy)
            {
                UpdateSpyDisplay(spy);
            }
            else if (unit is Sapper sapper)
            {
                if (sapper.IsDisruptingSupply)
                {
                    CircularStopDisruptButton.Visibility = Visibility.Visible;
                    SapperBuildText.Visibility = Visibility.Visible;
                    SapperBuildText.Text = "🚫 Disrupting supply line (immobile, defenseless)";
                }
                else if (sapper.IsBuildingBase || sapper.IsBuildingBridge)
                {
                    CircularCancelBuildButton.Visibility = Visibility.Visible;
                    SapperBuildText.Visibility = Visibility.Visible;

                    string buildType = sapper.IsBuildingBase ? "Base" : "Bridge";
                    int turnsNeeded = sapper.IsBuildingBase ? 2 : 1;
                    int turnsRemaining = turnsNeeded - sapper.BuildProgress;
                    SapperBuildText.Text = $"🏗️ Building {buildType}: {turnsRemaining} turn(s) remaining";
                }
                else
                {
                    CircularBuildBaseButton.Visibility = Visibility.Visible;
                    CircularBuildBridgeButton.Visibility = Visibility.Visible;
                    CircularDisruptButton.Visibility = Visibility.Visible;
                }
            }
            else if (unit is Miner)
            {
                Tile minerTile = game.Map.GetTile(unit.Position);
                if (minerTile.Structure == null && ResourceRegistry.IsMineable(minerTile.Resource))
                    CircularBuildMineButton.Visibility = Visibility.Visible;
            }

            // Show Park button for land units (not Miners — they are not vehicles) on friendly structures
            if (unit is LandUnit && !(unit is Miner))
            {
                Tile currentTile = game.Map.GetTile(unit.Position);
                if (currentTile.Structure != null &&
                    currentTile.Structure.OwnerId == game.CurrentPlayer.PlayerId &&
                    (currentTile.Structure is Base || currentTile.Structure is City))
                {
                    CircularParkButton.Visibility = Visibility.Visible;
                }
            }

            UpdateNextButton();
        }

        private void HideAllSpecializedButtons()
        {
            CircularLandButton.Visibility = Visibility.Collapsed;
            CircularRTBButton.Visibility = Visibility.Collapsed;
            CircularBombButton.Visibility = Visibility.Collapsed;
            CircularCancelBombButton.Visibility = Visibility.Collapsed;
            CircularSubmergeButton.Visibility = Visibility.Collapsed;
            CircularParkButton.Visibility = Visibility.Collapsed;
            CircularBuildBaseButton.Visibility = Visibility.Collapsed;
            CircularBuildBridgeButton.Visibility = Visibility.Collapsed;
            CircularCancelBuildButton.Visibility = Visibility.Collapsed;
            CircularBuildMineButton.Visibility = Visibility.Collapsed;
            CircularDisruptButton.Visibility = Visibility.Collapsed;
            CircularStopDisruptButton.Visibility = Visibility.Collapsed;
        }

        private void UpdateUnitIcon(Unit unit)
        {
            // Map unit class names to icon file names (same mapping as MapRenderer)
            Dictionary<string, string> iconFileNameMap = new Dictionary<string, string>
            {
                {"Army", "Army"},
                {"Tank", "Tank"},
                {"Artillery", "Artillery"},
                {"AntiAircraft", "AntiAircraft"},
                {"Spy", "Spy"},
                {"Fighter", "Fighter"},
                {"Bomber", "Bomber"},
                {"Tanker", "Fighter"}, // Uses Fighter icon
                {"Carrier", "AircraftCarrier"},
                {"Battleship", "Battleship"},
                {"Destroyer", "Destroyer"},
                {"Submarine", "Submarine"},
                {"PatrolBoat", "PatrolBoat"},
                {"Transport", "PatrolBoat"}, // Uses PatrolBoat icon
                {"Sapper", "Sapper"}
            };

            string unitTypeName = unit.GetType().Name;
            string fileName = iconFileNameMap.ContainsKey(unitTypeName) ? iconFileNameMap[unitTypeName] : unitTypeName;

            // Build path to icon file (same structure as MapRenderer)
            string appDirectory = AppDomain.CurrentDomain.BaseDirectory;
            string folderName = unit.IsVeteran ? "Veteran" : "Units";
            string iconPath =
                System.IO.Path.Combine(appDirectory, "Resources", "Empire_Icons", folderName, $"{fileName}.png");

            try
            {
                if (System.IO.File.Exists(iconPath))
                {
                    BitmapImage iconSource = new BitmapImage();
                    iconSource.BeginInit();
                    iconSource.UriSource = new Uri(iconPath, UriKind.Absolute);
                    iconSource.CacheOption = BitmapCacheOption.OnLoad;
                    iconSource.EndInit();
                    iconSource.Freeze();
                    UnitIconBrush.ImageSource = iconSource;
                }
                else
                {
                    // Fallback - try without Veteran/Units subfolder
                    string fallbackPath =
                        System.IO.Path.Combine(appDirectory, "Resources", "Empire_Icons", $"{fileName}.png");
                    if (System.IO.File.Exists(fallbackPath))
                    {
                        BitmapImage iconSource = new BitmapImage();
                        iconSource.BeginInit();
                        iconSource.UriSource = new Uri(fallbackPath, UriKind.Absolute);
                        iconSource.CacheOption = BitmapCacheOption.OnLoad;
                        iconSource.EndInit();
                        iconSource.Freeze();
                        UnitIconBrush.ImageSource = iconSource;
                    }
                    else
                    {
                        UnitIconBrush.ImageSource = null;
                        System.Diagnostics.Debug.WriteLine($"Unit icon not found: {iconPath}");
                    }
                }
            }
            catch (Exception ex)
            {
                UnitIconBrush.ImageSource = null;
                System.Diagnostics.Debug.WriteLine($"Failed to load unit icon: {ex.Message}");
            }

            // Set player color border
            Color[] playerColors = new Color[]
            {
                Color.FromRgb(0, 120, 255), // Player 0 - Blue
                Color.FromRgb(255, 60, 60), // Player 1 - Red
                Color.FromRgb(60, 255, 60), // Player 2 - Green
                Color.FromRgb(255, 255, 60), // Player 3 - Yellow
                Color.FromRgb(255, 140, 0), // Player 4 - Orange
                Color.FromRgb(160, 60, 255), // Player 5 - Purple
                Color.FromRgb(0, 255, 255), // Player 6 - Cyan
                Color.FromRgb(255, 180, 200) // Player 7 - Pink
            };

            int playerId = unit.OwnerId;
            if (playerId >= 0 && playerId < playerColors.Length)
            {
                UnitIconBorder.BorderBrush = new SolidColorBrush(playerColors[playerId]);
            }
            else
            {
                UnitIconBorder.BorderBrush = System.Windows.Media.Brushes.Gray;
            }
        }

        private void SelectStructure(Structure structure)
        {
            selectedStructure = structure;
            selectedUnit = null;

            UnitInfoPanel.Visibility = Visibility.Collapsed;
            StructureInfoPanel.Visibility = Visibility.Visible;

            TileTerrainNameText.Text = $"{structure.GetName()} — {GetTerrainDisplayName(game.Map.GetTile(structure.Position).Terrain)} ({structure.Position.X}, {structure.Position.Y})";

            StructureNameText.Text = structure.GetName();
            StructurePopulationText.Text = $"{structure.Population:0.#}";
            StructureSiegeChip.Visibility = structure.IsUnderFullSiege ? Visibility.Visible : Visibility.Collapsed;
            StructureLifeText.Text = $"{structure.Life}/{structure.MaxLife}";

            // Life as a bar, coloured by how much is left
            double lifePercent = structure.MaxLife > 0 ? (double)structure.Life / structure.MaxLife : 0;
            StructureLifeBar.Value = lifePercent * 100;
            if (lifePercent > 0.7)
                StructureLifeBar.Foreground = System.Windows.Media.Brushes.LimeGreen;
            else if (lifePercent > 0.4)
                StructureLifeBar.Foreground = System.Windows.Media.Brushes.Orange;
            else
                StructureLifeBar.Foreground = System.Windows.Media.Brushes.Red;
            QueueGlyphPass();
            RefreshSupportLine(structure);

            if (structure is Base baseStructure)
            {
                StructureFacilitiesPanel.Visibility = Visibility.Visible;
                MineActionsPanel.Visibility = Visibility.Collapsed;
                DefenseBonusText.Text = $"Defense Bonus: +{baseStructure.GetDefenseBonus()}";
                UpdateStructureLists(baseStructure);
                UpdateProductionQueue(baseStructure);
                PopulateAvailableUnits(baseStructure);
                RefreshCivicUpgrades(baseStructure);

                // Show/hide shipyard based on HasShipyard flag
                if (baseStructure.HasShipyard)
                {
                    ShipyardLabel.Visibility = Visibility.Visible;
                    ShipyardCapacityText.Visibility = Visibility.Visible;
                    ShipyardList.Visibility = Visibility.Visible;
                    LaunchShipButton.Visibility = Visibility.Visible;
                    RepairShipButton.Visibility = Visibility.Visible;
                }
                else
                {
                    ShipyardLabel.Visibility = Visibility.Collapsed;
                    ShipyardCapacityText.Visibility = Visibility.Collapsed;
                    ShipyardList.Visibility = Visibility.Collapsed;
                    LaunchShipButton.Visibility = Visibility.Collapsed;
                    RepairShipButton.Visibility = Visibility.Collapsed;
                }
            }
            else if (structure is City city)
            {
                StructureFacilitiesPanel.Visibility = Visibility.Visible;
                MineActionsPanel.Visibility = Visibility.Collapsed;
                DefenseBonusText.Text = $"Defense Bonus: +{city.GetDefenseBonus()}";
                UpdateStructureLists(city);
                UpdateProductionQueue(city);
                PopulateAvailableUnits(city);
                RefreshCivicUpgrades(city);

                // Cities don't have shipyards
                ShipyardLabel.Visibility = Visibility.Collapsed;
                ShipyardCapacityText.Visibility = Visibility.Collapsed;
                ShipyardList.Visibility = Visibility.Collapsed;
                LaunchShipButton.Visibility = Visibility.Collapsed;
                RepairShipButton.Visibility = Visibility.Collapsed;
            }
            else if (structure is Mine mine)
            {
                // Mines have no facilities and can only produce Miners.
                StructureFacilitiesPanel.Visibility = Visibility.Collapsed;
                MineActionsPanel.Visibility = Visibility.Visible;
                DefenseBonusText.Text = $"Defense Bonus: +{mine.GetDefenseBonus()}";

                var def = ResourceRegistry.Get(mine.Resource);
                MineInfoText.Text = $"{def.DisplayName} mine — {(mine.IsConnected ? "supply line connected" : "supply line CUT")}.\n" +
                                    $"Populace: {mine.Population:0.#}   (Miner costs 👥2)";

                int minerGold = UnitProductionOrder.GetCost(typeof(Miner)).GetValueOrDefault(ResourceType.Gold);
                BuildMinerFromMineButton.IsEnabled =
                    mine.OwnerId == game.CurrentPlayer.PlayerId &&
                    mine.Population - UnitProductionOrder.PopulationCost(typeof(Miner)) >= 1 &&
                    game.CurrentPlayer.GetResource(ResourceType.Gold) >= minerGold;
            }

            UpdateNextButton();
        }


        private void UpdateStructureLists(Base baseStructure)
        {
            // Update Airport
            AirportList.Items.Clear();
            int airportUsed = baseStructure.GetAirportSpaceUsed();
            AirportCapacityText.Text = $"Capacity: {airportUsed}/{Base.MAX_AIRPORT_CAPACITY}";
            if (airportUsed >= Base.MAX_AIRPORT_CAPACITY)
            {
                AirportCapacityText.Foreground = System.Windows.Media.Brushes.Red;
            }
            else
            {
                AirportCapacityText.Foreground = System.Windows.Media.Brushes.LightBlue;
            }

            foreach (AirUnit aircraft in baseStructure.Airport)
            {
                string status = "";
                if (baseStructure.UnitsBeingRepaired.ContainsKey(aircraft))
                {
                    int turnsLeft = baseStructure.UnitsBeingRepaired[aircraft];
                    status = $" [Repairing: {turnsLeft} turn(s)]";
                }
                AirportList.Items.Add(MakeUnitRow(aircraft, status));
            }

            // Update Shipyard
            ShipyardList.Items.Clear();
            if (baseStructure.HasShipyard)
            {
                int shipyardUsed = baseStructure.GetShipyardSpaceUsed();
                ShipyardCapacityText.Text = $"Capacity: {shipyardUsed}/{Base.MAX_SHIPYARD_CAPACITY}";
                if (shipyardUsed >= Base.MAX_SHIPYARD_CAPACITY)
                {
                    ShipyardCapacityText.Foreground = System.Windows.Media.Brushes.Red;
                }
                else
                {
                    ShipyardCapacityText.Foreground = System.Windows.Media.Brushes.LightBlue;
                }

                foreach (SeaUnit ship in baseStructure.Shipyard)
                {
                    string status = "";
                    if (baseStructure.UnitsBeingRepaired.ContainsKey(ship))
                    {
                        int turnsLeft = baseStructure.UnitsBeingRepaired[ship];
                        status = $" [Repairing: {turnsLeft} turn(s)]";
                    }
                    ShipyardList.Items.Add(MakeUnitRow(ship, status));
                }
            }

            // Update Motor Pool
            MotorPoolList.Items.Clear();
            foreach (Unit unit in baseStructure.MotorPool)
            {
                MotorPoolList.Items.Add(MakeUnitRow(unit, null));
            }

            // Update Barracks
            BarracksList.Items.Clear();
            int barracksUsed = baseStructure.GetBarracksSpaceUsed();
            BarracksCapacityText.Text = $"Capacity: {barracksUsed}/{Base.MAX_BARRACKS_CAPACITY}";
            if (barracksUsed >= Base.MAX_BARRACKS_CAPACITY)
            {
                BarracksCapacityText.Foreground = System.Windows.Media.Brushes.Red;
            }
            else
            {
                BarracksCapacityText.Foreground = System.Windows.Media.Brushes.LightBlue;
            }

            foreach (LandUnit army in baseStructure.Barracks)
            {
                BarracksList.Items.Add(MakeUnitRow(army, null));
            }
        }

        private void UpdateStructureLists(City city)
        {
            // Update Airport
            AirportList.Items.Clear();
            int airportUsed = city.GetAirportSpaceUsed();
            AirportCapacityText.Text = $"Capacity: {airportUsed}/{City.MAX_AIRPORT_CAPACITY}";
            if (airportUsed >= City.MAX_AIRPORT_CAPACITY)
            {
                AirportCapacityText.Foreground = System.Windows.Media.Brushes.Red;
            }
            else
            {
                AirportCapacityText.Foreground = System.Windows.Media.Brushes.LightBlue;
            }

            foreach (AirUnit aircraft in city.Airport)
            {
                string status = "";
                if (city.UnitsBeingRepaired.ContainsKey(aircraft))
                {
                    int turnsLeft = city.UnitsBeingRepaired[aircraft];
                    status = $" [Repairing: {turnsLeft} turn(s)]";
                }
                AirportList.Items.Add(MakeUnitRow(aircraft, status));
            }

            // Update Motor Pool
            MotorPoolList.Items.Clear();
            foreach (Unit unit in city.MotorPool)
            {
                MotorPoolList.Items.Add(MakeUnitRow(unit, null));
            }

            // Update Barracks
            BarracksList.Items.Clear();
            int barracksUsed = city.GetBarracksSpaceUsed();
            BarracksCapacityText.Text = $"Capacity: {barracksUsed}/{City.MAX_BARRACKS_CAPACITY}";
            if (barracksUsed >= City.MAX_BARRACKS_CAPACITY)
            {
                BarracksCapacityText.Foreground = System.Windows.Media.Brushes.Red;
            }
            else
            {
                BarracksCapacityText.Foreground = System.Windows.Media.Brushes.LightBlue;
            }

            foreach (LandUnit army in city.Barracks)
            {
                BarracksList.Items.Add(MakeUnitRow(army, null));
            }
        }


        private void AirportList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            AirUnit aircraft = GetSelectedAircraft();
            bool isBomber = aircraft is Bomber && !IsBeingRepaired(aircraft);
            TakeOffButton.IsEnabled = aircraft != null && !IsBeingRepaired(aircraft);
            CircularBombButton.IsEnabled = isBomber;
            AirportBombRunButton.IsEnabled = isBomber;
            RepairAircraftButton.IsEnabled = aircraft != null && aircraft.Life < aircraft.MaxLife && !IsBeingRepaired(aircraft);
        }

        private void ShipyardList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            SeaUnit? ship = GetSelectedShip();
            LaunchShipButton.IsEnabled = ship != null && !IsBeingRepaired(ship);
            RepairShipButton.IsEnabled = ship != null && ship.Life < ship.MaxLife && !IsBeingRepaired(ship);
        }

        private SeaUnit GetSelectedShip()
        {
            if (ShipyardList.SelectedIndex < 0 || selectedStructure == null)
                return null;

            if (selectedStructure is Base baseStructure)
            {
                if (ShipyardList.SelectedIndex < baseStructure.Shipyard.Count)
                    return baseStructure.Shipyard[ShipyardList.SelectedIndex];
            }

            return null;
        }

        private bool IsBeingRepaired(Unit unit)
        {
            if (selectedStructure is Base baseStructure)
            {
                return baseStructure.UnitsBeingRepaired.ContainsKey(unit);
            }
            else if (selectedStructure is City city)
            {
                return city.UnitsBeingRepaired.ContainsKey(unit);
            }
            return false;
        }

        private void RepairAircraftButton_Click(object sender, RoutedEventArgs e)
        {
            AirUnit? aircraft = GetSelectedAircraft();
            if (aircraft == null || selectedStructure == null)
                return;

            int damageToRepair = aircraft.MaxLife - aircraft.Life;

            if (damageToRepair == 0)
            {
                AddMessage("Unit is already at full health!", MessageType.Info);
                return;
            }

            if (!PaySteelForRepair(aircraft, damageToRepair)) return;

            if (selectedStructure is Base baseStructure)
            {
                baseStructure.UnitsBeingRepaired[aircraft] = damageToRepair;
            }
            else if (selectedStructure is City city)
            {
                city.UnitsBeingRepaired[aircraft] = damageToRepair;
            }

            AddMessage($"Repair started for {damageToRepair * CivicUpgrades.SteelPerLifeRepaired} steel. Will take {damageToRepair} turn(s).", MessageType.Production);
            SelectStructure(selectedStructure);
        }

        private void RepairShipButton_Click(object sender, RoutedEventArgs e)
        {
            SeaUnit? ship = GetSelectedShip();
            if (ship == null || selectedStructure == null)
                return;

            int damageToRepair = ship.MaxLife - ship.Life;

            if (damageToRepair == 0)
            {
                MessageDialog.Show(this, "Unit is already at full health!", "Repair");
                return;
            }

            if (!PaySteelForRepair(ship, damageToRepair)) return;

            // Start repair (1 turn per point of damage)
            if (selectedStructure is Base baseStructure)
            {
                baseStructure.UnitsBeingRepaired[ship] = damageToRepair;
            }

            MessageDialog.Show(this, $"Repair started for {damageToRepair * CivicUpgrades.SteelPerLifeRepaired} steel. Will take {damageToRepair} turn(s).", "Repair");
            SelectStructure(selectedStructure);
        }

        private void LaunchShipButton_Click(object sender, RoutedEventArgs e)
        {
            SeaUnit? ship = GetSelectedShip();
            if (ship == null || selectedStructure == null)
                return;

            TilePosition adjacentPos = FindAdjacentWaterTile(selectedStructure.Position);

            if (adjacentPos.X == -1)
            {
                AddMessage("No water to launch into!", MessageType.Warning);
                return;
            }

            if (selectedStructure is Base baseStructure)
            {
                baseStructure.Shipyard.Remove(ship);
            }

            ship.Position = adjacentPos;

            Tile tile = game.Map.GetTile(adjacentPos);
            tile.Units.Add(ship);

            AddMessage($"{ship.GetName()} launched from {selectedStructure.GetName()}", MessageType.Success);

            SelectStructure(selectedStructure);
            game.CurrentPlayer.UpdateVision(game.Map);
            RenderMap();
        }

        private TilePosition FindAdjacentWaterTile(TilePosition centerPos)
        {
            int[] dx = { -1, 0, 1, 0, -1, 1, -1, 1 };
            int[] dy = { 0, 1, 0, -1, -1, -1, 1, 1 };

            for (int i = 0; i < 8; i++)
            {
                TilePosition pos = new TilePosition(centerPos.X + dx[i], centerPos.Y + dy[i]);

                if (game.Map.IsValidPosition(pos))
                {
                    Tile tile = game.Map.GetTile(pos);

                    if (tile.Units.Count == 0 &&
                        tile.Structure == null &&
                        (tile.Terrain == TerrainType.Ocean || tile.Terrain == TerrainType.CoastalWater))
                    {
                        return pos;
                    }
                }
            }

            return new TilePosition(-1, -1);
        }
        private void MotorPoolList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            DeployMotorButton.IsEnabled = MotorPoolList.SelectedIndex >= 0;
        }

        private void BarracksList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            DeployArmyButton.IsEnabled = BarracksList.SelectedIndex >= 0;
        }

        private AirUnit GetSelectedAircraft()
        {
            if (AirportList.SelectedIndex < 0 || selectedStructure == null)
                return null;

            if (selectedStructure is Base baseStructure)
            {
                if (AirportList.SelectedIndex < baseStructure.Airport.Count)
                    return baseStructure.Airport[AirportList.SelectedIndex];
            }
            else if (selectedStructure is City city)
            {
                if (AirportList.SelectedIndex < city.Airport.Count)
                    return city.Airport[AirportList.SelectedIndex];
            }

            return null;
        }

        private Unit GetSelectedMotorUnit()
        {
            if (MotorPoolList.SelectedIndex < 0 || selectedStructure == null)
                return null;

            if (selectedStructure is Base baseStructure)
            {
                if (MotorPoolList.SelectedIndex < baseStructure.MotorPool.Count)
                    return baseStructure.MotorPool[MotorPoolList.SelectedIndex];
            }
            else if (selectedStructure is City city)
            {
                if (MotorPoolList.SelectedIndex < city.MotorPool.Count)
                    return city.MotorPool[MotorPoolList.SelectedIndex];
            }

            return null;
        }

        private LandUnit GetSelectedArmyUnit()
        {
            if (BarracksList.SelectedIndex < 0 || selectedStructure == null)
                return null;

            if (selectedStructure is Base baseStructure)
            {
                if (BarracksList.SelectedIndex < baseStructure.Barracks.Count)
                    return baseStructure.Barracks[BarracksList.SelectedIndex];
            }
            else if (selectedStructure is City city)
            {
                if (BarracksList.SelectedIndex < city.Barracks.Count)
                    return city.Barracks[BarracksList.SelectedIndex];
            }

            return null;
        }


        private void TakeOffButton_Click(object sender, RoutedEventArgs e)
        {
            AirUnit? aircraft = GetSelectedAircraft();
            if (aircraft == null || selectedStructure == null)
                return;

            TilePosition adjacentPos = FindAdjacentEmptyTile(selectedStructure.Position, aircraft);

            if (adjacentPos.X == -1)
            {
                AddMessage("No airspace to take off into!", MessageType.Warning);
                return;
            }

            if (selectedStructure is Base baseStructure)
            {
                baseStructure.Airport.Remove(aircraft);
            }
            else if (selectedStructure is City city)
            {
                city.Airport.Remove(aircraft);
            }

            aircraft.Position = adjacentPos;
            aircraft.HomeBaseId = -1;
            aircraft.Fuel = aircraft.MaxFuel;

            Tile tile = game.Map.GetTile(adjacentPos);
            tile.Units.Add(aircraft);

            AddMessage($"{aircraft.GetName()} took off from {selectedStructure.GetName()}", MessageType.Movement);

            SelectStructure(selectedStructure);
            game.CurrentPlayer.UpdateVision(game.Map);
            RenderMap();
        }

        private void DeployMotorButton_Click(object sender, RoutedEventArgs e)
        {
            Unit? unit = GetSelectedMotorUnit();
            if (unit == null || selectedStructure == null)
                return;

            // Find an adjacent empty tile
            TilePosition adjacentPos = FindAdjacentEmptyTile(selectedStructure.Position, unit);

            if (adjacentPos.X == -1)
            {
                MessageDialog.Warn(this, "No space to deploy unit!", "Deploy");
                return;
            }

            // Remove from motor pool
            if (selectedStructure is Base baseStructure)
            {
                baseStructure.MotorPool.Remove(unit);
            }
            else if (selectedStructure is City city)
            {
                city.MotorPool.Remove(unit);
            }

            // Place on map
            unit.Position = adjacentPos;

            Tile tile = game.Map.GetTile(adjacentPos);
            tile.Units.Add(unit);

            // Update display
            SelectStructure(selectedStructure);
            game.CurrentPlayer.UpdateVision(game.Map);
            RenderMap();
        }

        private void RehomeButton_Click(object sender, RoutedEventArgs e)
        {
            if (selectedStructure == null) return;

            var dlg = new RehomeWindow(selectedStructure, game, pos =>
            {
                CenterOnPosition(pos);
                RenderMap();
            });
            dlg.Owner = this;

            if (dlg.ShowDialog() == true)
            {
                int t = dlg.TransitTurns;
                string turnWord = t == 1 ? "turn" : "turns";
                AddMessage($"🚛 Units dispatched from {selectedStructure.GetName()} — arrives in {t} {turnWord}.", MessageType.Info);
                SelectStructure(selectedStructure);
                game.CurrentPlayer.UpdateVision(game.Map);
                RenderMap();
            }
        }

        private void DeployArmyButton_Click(object sender, RoutedEventArgs e)
        {
            LandUnit? unit = GetSelectedArmyUnit();
            if (unit == null || selectedStructure == null)
                return;

            // Find an adjacent empty tile
            TilePosition adjacentPos = FindAdjacentEmptyTile(selectedStructure.Position, unit);

            if (adjacentPos.X == -1)
            {
                MessageDialog.Warn(this, "No space to deploy unit!", "Deploy");
                return;
            }

            // Remove from barracks
            if (selectedStructure is Base baseStructure)
            {
                baseStructure.Barracks.Remove(unit);
            }
            else if (selectedStructure is City city)
            {
                city.Barracks.Remove(unit);
            }

            // Place on map
            unit.Position = adjacentPos;

            Tile tile = game.Map.GetTile(adjacentPos);
            tile.Units.Add(unit);

            // Update display
            SelectStructure(selectedStructure);
            game.CurrentPlayer.UpdateVision(game.Map);
            RenderMap();
        }

        private void BombingRunButton_Click(object sender, RoutedEventArgs e)
        {
            // Reset panel state
            _availableEscortUnits.Clear();
            AvailableEscortsList.Items.Clear();
            IncludeTankerCheckbox.IsChecked = false;
            IncludeTankerCheckbox.IsEnabled = false;
            AvailableTankerText.Text = "No tanker available";
            bool holdsBomb = game.CurrentPlayer.HydrogenBombs > 0;
            HydrogenBombCheckbox.IsChecked = false;
            HydrogenBombCheckbox.IsEnabled = holdsBomb;
            HydrogenBombText.Text = holdsBomb
                ? $"Certain hit, {Game.HydrogenBombDamage} damage, and every enemy unit on the tile. Spent when the bomber takes off."
                : "No hydrogen bomb held (a civic upgrade)";
            _pendingBombTarget = null;
            StartBombingRunButton.IsEnabled = false;
            BombTargetText.Text = "— click map to select —";

            Bomber theBomber;
            TilePosition bomberMapPos;

            // Case 1: bomber already on the map (selected unit)
            if (selectedUnit is Bomber mapBomber)
            {
                if (mapBomber.Fuel <= 0) { MessageDialog.Warn(this, "Bomber has no fuel!", "Bombing Run"); return; }
                theBomber = mapBomber;
                bomberMapPos = mapBomber.Position;
            }
            // Case 2: bomber in airport — launch it to an adjacent tile first
            else
            {
                Bomber airportBomber = GetSelectedAircraft() as Bomber;
                if (airportBomber == null) return;

                TilePosition adjacentPos = FindAdjacentEmptyTile(selectedStructure.Position, airportBomber);
                if (adjacentPos.X == -1) { MessageDialog.Warn(this, "No airspace to take off into!", "Launch"); return; }

                if (selectedStructure is Base bs) bs.Airport.Remove(airportBomber);
                else if (selectedStructure is City cs) cs.Airport.Remove(airportBomber);

                airportBomber.Position = adjacentPos;
                airportBomber.HomeBaseId = -1;
                airportBomber.Fuel = airportBomber.MaxFuel;
                game.Map.GetTile(adjacentPos).Units.Add(airportBomber);

                theBomber = airportBomber;
                bomberMapPos = adjacentPos;

                game.CurrentPlayer.UpdateVision(game.Map);
                RenderMap();
            }

            bomberForMission = theBomber;
            BomberInfoText.Text = $"Bomber @ ({bomberMapPos.X},{bomberMapPos.Y})";
            BomberRangeText.Text = $"Range: {Bomber.EffectiveRangeTiles(theBomber, false)} tiles  (w/ tanker: {Bomber.EffectiveRangeTiles(theBomber, true)})";

            // Gather escorts: adjacent map tiles + any airport at adjacent structures
            GatherAvailableEscorts(theBomber, bomberMapPos);

            EscortHeaderText.Text = $"✈ Fighter Escorts ({_availableEscortUnits.Count} available)";
            isSelectingBomberTarget = true;
            MapCanvas.Cursor = Cursors.None;   // the sight is the pointer
            BomberMissionPanel.Visibility = Visibility.Visible;
            _bombHoverTile = null;
            _bombHome = theBomber.GetNearestBase(game.Map, game.Players[theBomber.OwnerId])?.Position;
            HideAttackOdds();
            RefreshBombSight();
            AddMessage("🎯 Move the sight over a target and click to choose it. Enter or a double-click launches, Esc cancels.", MessageType.Info);
        }

        /// <summary>
        /// Populates _availableEscortUnits and AvailableEscortsList with all fighters
        /// reachable by the bomber: adjacent map tiles AND fighters in airports at
        /// adjacent structure tiles (within 1 step).
        /// </summary>
        private void GatherAvailableEscorts(Bomber bomber, TilePosition center)
        {
            for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++)
                {
                    var p = new TilePosition(center.X + dx, center.Y + dy);
                    if (!game.Map.IsValidPosition(p)) continue;
                    var tile = game.Map.GetTile(p);

                    // Fighters on the tile itself
                    foreach (var u in tile.Units)
                    {
                        if (u is Fighter f && f.OwnerId == bomber.OwnerId)
                        { _availableEscortUnits.Add(f); AvailableEscortsList.Items.Add($"Fighter (map {p.X},{p.Y}) Fuel:{f.Fuel}"); }
                        if (u is Tanker t && t.OwnerId == bomber.OwnerId)
                        { AvailableTankerText.Text = $"Tanker @ ({p.X},{p.Y})"; IncludeTankerCheckbox.IsEnabled = true; }
                    }

                    // Fighters in an airport at this tile's structure
                    IEnumerable<AirUnit> hangar = null;
                    string structName = null;
                    if (tile.Structure is Base adjBase && adjBase.OwnerId == bomber.OwnerId)
                    { hangar = adjBase.Airport; structName = $"Base ({p.X},{p.Y})"; }
                    else if (tile.Structure is City adjCity && adjCity.OwnerId == bomber.OwnerId)
                    { hangar = adjCity.Airport; structName = $"City ({p.X},{p.Y})"; }

                    if (hangar != null)
                        foreach (var u in hangar)
                        {
                            if (u is Fighter f && f.OwnerId == bomber.OwnerId)
                            { _availableEscortUnits.Add(f); AvailableEscortsList.Items.Add($"Fighter (hangar {structName}) Fuel:{f.Fuel}"); }
                            if (u is Tanker t && t.OwnerId == bomber.OwnerId && IncludeTankerCheckbox.IsEnabled == false)
                            { AvailableTankerText.Text = $"Tanker in {structName}"; IncludeTankerCheckbox.IsEnabled = true; }
                        }
                }
        }

        private TilePosition FindAdjacentEmptyTile(TilePosition centerPos, Unit unitToPlace)
        {
            // Delegates to the engine's terrain-aware search so the rule is defined once.
            // Aircraft may take off onto any tile; the old land-only filter here trapped
            // whole air wings at island and coastal bases.
            return game.FindAdjacentEmptyTile(centerPos, unitToPlace);
        }

        private void UpdateProductionQueue(Base baseStructure) =>
            FillProductionQueue(baseStructure.ProductionQueue, baseStructure.CurrentProductionProgress);

        private void UpdateProductionQueue(City city) =>
            FillProductionQueue(city.ProductionQueue, city.CurrentProductionProgress);

        // The item being built gets a progress bar; the list shows the whole queue with each
        // unit's picture. (Both used to be lines of text: "▶ Tank (20/30)".)
        private void FillProductionQueue(Queue<UnitProductionOrder> queue, double progress)
        {
            ProductionQueueList.Items.Clear();

            UnitProductionOrder current = queue.Count > 0 ? queue.Peek() : null;
            ProductionProgressPanel.Visibility = current != null ? Visibility.Visible : Visibility.Collapsed;
            if (current != null)
            {
                double fraction = current.TotalCost > 0 ? Math.Min(1.0, progress / current.TotalCost) : 0;
                ProductionProgressBar.Value = fraction * 100;
                ProductionProgressText.Text = $"{current.DisplayName}  {(int)progress}/{current.TotalCost}";
            }

            int index = 0;
            foreach (UnitProductionOrder order in queue)
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal };
                row.Children.Add(MakeUnitThumbnail(order.UnitType.Name, false));
                row.Children.Add(new TextBlock
                {
                    Text = order.DisplayName,
                    FontWeight = index == 0 ? FontWeights.SemiBold : FontWeights.Normal,
                    Margin = new Thickness(8, 0, 8, 0),
                    VerticalAlignment = VerticalAlignment.Center
                });
                row.Children.Add(new TextBlock
                {
                    Text = index == 0 ? "building" : $"queued · {order.TotalCost} pts",
                    FontSize = 11,
                    Foreground = (System.Windows.Media.Brush)FindResource("TextMutedBrush"),
                    VerticalAlignment = VerticalAlignment.Center
                });
                ProductionQueueList.Items.Add(row);
                index++;
            }
        }

        // ───────── small building blocks for the info panels ─────────

        // A unit's picture at list size, or an empty slot of the same width when it has none.
        private FrameworkElement MakeUnitThumbnail(string unitTypeName, bool veteran)
        {
            BitmapSource picture = MapRenderer.GetIconSource(unitTypeName, veteran);
            return new System.Windows.Controls.Image
            {
                Source = picture,
                Width = 22,
                Height = 22,
                Stretch = Stretch.Uniform,
                VerticalAlignment = VerticalAlignment.Center
            };
        }

        private static FrameworkElement MakeMiniBar(double fraction, System.Windows.Media.Color color, string toolTip)
        {
            fraction = Math.Max(0, Math.Min(1, fraction));
            var track = new Border
            {
                Width = 38,
                Height = 5,
                CornerRadius = new CornerRadius(2.5),
                Background = new SolidColorBrush(System.Windows.Media.Color.FromArgb(70, 255, 255, 255)),
                Margin = new Thickness(0, 1, 0, 1),
                ToolTip = toolTip
            };
            track.Child = new Border
            {
                Width = 38 * fraction,
                CornerRadius = new CornerRadius(2.5),
                Background = new SolidColorBrush(color),
                HorizontalAlignment = HorizontalAlignment.Left
            };
            return track;
        }

        // One stored unit as a list row: picture, name, and small bars for life and (aircraft)
        // fuel, with a note such as a repair countdown. Rows replace "Tank - Life: 2/3" strings;
        // the lists are still read by SelectedIndex, so the handlers are unaffected.
        private FrameworkElement MakeUnitRow(Unit unit, string note)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(MakeUnitThumbnail(unit.GetType().Name, unit.IsVeteran));
            row.Children.Add(new TextBlock
            {
                Text = unit.GetName(),
                Width = 86,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(8, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Center
            });

            var bars = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            double life = unit.MaxLife > 0 ? unit.Life / (double)unit.MaxLife : 0;
            var lifeColor = life > 0.66 ? System.Windows.Media.Color.FromRgb(60, 220, 90)
                          : life > 0.33 ? System.Windows.Media.Color.FromRgb(255, 214, 60)
                          : System.Windows.Media.Color.FromRgb(255, 80, 70);
            bars.Children.Add(MakeMiniBar(life, lifeColor, $"Life {unit.Life}/{unit.MaxLife}"));
            if (unit is AirUnit air && air.MaxFuel > 0)
                bars.Children.Add(MakeMiniBar(air.Fuel / (double)air.MaxFuel, System.Windows.Media.Color.FromRgb(255, 178, 44), $"Fuel {air.Fuel}/{air.MaxFuel}"));
            row.Children.Add(bars);

            row.Children.Add(new TextBlock
            {
                Text = $"{unit.Life}/{unit.MaxLife}",
                FontSize = 11,
                Margin = new Thickness(6, 0, 0, 0),
                Foreground = (System.Windows.Media.Brush)FindResource("TextMutedBrush"),
                VerticalAlignment = VerticalAlignment.Center
            });

            note = note?.Trim().Trim('[', ']');
            if (!string.IsNullOrEmpty(note))
            {
                row.Children.Add(new TextBlock
                {
                    Text = note,
                    FontSize = 11,
                    Margin = new Thickness(8, 0, 0, 0),
                    Foreground = (System.Windows.Media.Brush)FindResource("WarningBrush"),
                    VerticalAlignment = VerticalAlignment.Center
                });
            }
            return row;
        }

        // "Power" as a label and a row of pips, with the number beside it.
        private FrameworkElement MakeStatRow(string label, int value, System.Windows.Media.Color color)
        {
            const int shown = 10;
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 1, 0, 1) };
            row.Children.Add(new TextBlock
            {
                Text = label,
                Width = 68,
                FontSize = 12,
                Foreground = (System.Windows.Media.Brush)FindResource("TextMutedBrush"),
                VerticalAlignment = VerticalAlignment.Center
            });
            for (int i = 0; i < shown; i++)
            {
                row.Children.Add(new Border
                {
                    Width = 8,
                    Height = 8,
                    CornerRadius = new CornerRadius(2),
                    Margin = new Thickness(1, 0, 1, 0),
                    Background = new SolidColorBrush(i < value ? color : System.Windows.Media.Color.FromArgb(50, 255, 255, 255)),
                    VerticalAlignment = VerticalAlignment.Center
                });
            }
            row.Children.Add(new TextBlock
            {
                Text = value.ToString(),
                Width = 20,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                TextAlignment = TextAlignment.Right,
                Foreground = System.Windows.Media.Brushes.White,
                VerticalAlignment = VerticalAlignment.Center
            });
            return row;
        }

        // A civic upgrade button's face: the name, then either a tick (owned) or what it costs.
        // A civic upgrade's button: its name with its price (or a tick once owned) on the
        // first line, what it does on the second, and on a third, when it cannot be bought,
        // why not. The buttons used to show the name and the price alone, so an upgrade had
        // to be bought to find out what it was.
        private FrameworkElement MakeUpgradeContent(string label, bool owned, string effect, string reason,
                                                    params (string icon, int amount)[] costs)
        {
            var rows = new StackPanel();

            var top = new DockPanel { LastChildFill = false };
            var name = new TextBlock { Text = label, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(name, Dock.Left);
            top.Children.Add(name);

            var price = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(price, Dock.Right);
            if (owned)
            {
                price.Children.Add(Glyphs.MakeIcon("Check", 12, new SolidColorBrush(System.Windows.Media.Color.FromRgb(70, 220, 110))));
            }
            else
            {
                foreach (var (icon, amount) in costs)
                {
                    var chip = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(7, 0, 0, 0) };
                    var mark = Glyphs.MakeIcon(icon, 11, System.Windows.Media.Brushes.White);
                    mark.Opacity = 0.8;
                    chip.Children.Add(mark);
                    chip.Children.Add(new TextBlock { Text = amount.ToString(), FontSize = 11, Margin = new Thickness(3, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
                    price.Children.Add(chip);
                }
            }
            top.Children.Add(price);
            rows.Children.Add(top);

            rows.Children.Add(new TextBlock
            {
                Text = effect, FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0),
                Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(170, 182, 198))
            });
            if (reason != null)
                rows.Children.Add(new TextBlock
                {
                    Text = reason, FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 0),
                    Foreground = System.Windows.Media.Brushes.Orange
                });
            return rows;
        }

        // Emoji that code assigns to labels in the info panels are swapped for icons after
        // the panel has been filled in. Queued, so one pass covers a whole Select... call.
        private bool _glyphPassQueued;

        private void QueueGlyphPass()
        {
            if (_glyphPassQueued) return;
            _glyphPassQueued = true;
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(() =>
            {
                _glyphPassQueued = false;
                Glyphs.ApplyToTree(TileInfoPanel);
                Glyphs.ApplyToTree(UnitInfoPanel);
                Glyphs.ApplyToTree(StructureInfoPanel);
            }));
        }

        private void PopulateAvailableUnits(Structure structure)
        {
            UnitTypesCombo.Items.Clear();

            Base? baseStructure = structure as Base;
            City? city = structure as City;
            Player player = game.CurrentPlayer;

            // Build the "(💰3 ⚙️2)" cost fragment and affordability flag from a cost map,
            // iterating whatever resources the registry defines.
            (bool canAfford, string costText) DescribeCost(Dictionary<ResourceType, int> cost)
            {
                bool afford = true;
                var sb = new System.Text.StringBuilder();
                bool first = true;
                foreach (var rt in ResourceRegistry.Currencies)
                {
                    int amt = cost.TryGetValue(rt, out var v) ? v : 0;
                    if (amt <= 0) continue;
                    bool ok = player.GetResource(rt) >= amt;
                    if (!ok) afford = false;
                    if (!first) sb.Append(' ');
                    first = false;
                    sb.Append(ResourceRegistry.Get(rt).Symbol).Append(amt);
                    if (!ok) sb.Append("[!]");
                }
                return (afford, sb.ToString());
            }

            void AddUnit(string name, Type type)
            {
                var cost = UnitProductionOrder.GetCost(type);
                bool canBuild = false;
                string capacityNote = "";

                // Check capacity
                if (baseStructure != null)
                {
                    canBuild = baseStructure.CanBuildUnit(type);

                    if (type == typeof(Fighter) || type == typeof(Bomber) || type == typeof(Tanker))
                        capacityNote = $" [{baseStructure.GetAirportSpaceUsed()}/{Base.MAX_AIRPORT_CAPACITY}]";
                    else if (type == typeof(Carrier) || type == typeof(Battleship) ||
                             type == typeof(Destroyer) || type == typeof(Submarine) ||
                             type == typeof(PatrolBoat) || type == typeof(Transport))
                        capacityNote = $" [{baseStructure.GetShipyardSpaceUsed()}/{Base.MAX_SHIPYARD_CAPACITY}]";
                    else if (type == typeof(Army))
                        capacityNote = $" [{baseStructure.GetBarracksSpaceUsed()}/{Base.MAX_BARRACKS_CAPACITY}]";
                }
                else if (city != null)
                {
                    canBuild = city.CanBuildUnit(type);

                    if (type == typeof(Fighter) || type == typeof(Bomber) || type == typeof(Tanker))
                        capacityNote = $" [{city.GetAirportSpaceUsed()}/{City.MAX_AIRPORT_CAPACITY}]";
                    else if (type == typeof(Army))
                        capacityNote = $" [{city.GetBarracksSpaceUsed()}/{City.MAX_BARRACKS_CAPACITY}]";
                }

                // Check resources / build cost string (dynamic over the registry)
                var (canAfford, costText) = DescribeCost(cost);

                // People-units also consume populace from this structure (never below 1).
                bool popOk = true;
                string popNote = "";
                int popCost = UnitProductionOrder.PopulationCost(type);
                if (popCost > 0)
                {
                    double pop = baseStructure?.Population ?? city?.Population ?? 0;
                    popOk = pop - popCost >= 1;
                    popNote = popOk ? $" 👥{popCost}" : $" 👥{popCost}[!]";
                }

                // What it will cost to keep once built here (Upkeep)
                var keepReport = Upkeep.Assess(player);
                keepReport.Used.TryGetValue(structure, out var keeping);
                var (freeArmies, freeMachines) = Upkeep.FreeSlots(structure);
                bool keptFree = Upkeep.ClassOf(type) == Upkeep.UnitClass.Army ? keeping.Armies < freeArmies : keeping.Mechanized < freeMachines;
                var (keepGold, keepOil) = Upkeep.CostOf(type);
                string keepNote = keptFree ? "" : $" \u00b7 upkeep {Upkeep.Describe(keepGold, keepOil)}";

                string costString = $"{name} ({costText}{popNote}){keepNote}";

                if (!canAfford)
                    costString += " [Need Resources]";
                else if (!popOk)
                    costString += " [Need Populace]";
                else if (canBuild)
                    costString += " ✓";

                costString += capacityNote;

                ComboBoxItem item = new ComboBoxItem
                {
                    Content = costString,
                    Tag = new UnitProductionOrder(type, name),
                    IsEnabled = canBuild && canAfford && popOk
                };

                // Color coding
                if (!canAfford || !popOk)
                    item.Foreground = System.Windows.Media.Brushes.Red;
                else if (canBuild)
                    item.Foreground = System.Windows.Media.Brushes.LimeGreen;

                UnitTypesCombo.Items.Add(item);
            }

            void AddSatelliteUnit(string name, Type type, OrbitType orbitType)
            {
                var cost = UnitProductionOrder.GetCost(type);

                // Satellites can be built at bases and cities (no capacity limit)
                bool canBuild = (baseStructure != null || city != null);

                // Check resources / build cost string (dynamic over the registry)
                var (canAfford, costText) = DescribeCost(cost);
                string costString = $"{name} ({costText})";

                if (!canAfford)
                    costString += " [Need Resources]";
                else if (canBuild)
                    costString += " ✓";

                ComboBoxItem item = new ComboBoxItem
                {
                    Content = costString,
                    Tag = new SatelliteProductionOrder(type, name, orbitType),
                    IsEnabled = canBuild && canAfford
                };

                // Color coding
                if (!canAfford)
                    item.Foreground = System.Windows.Media.Brushes.Red;
                else if (canBuild)
                    item.Foreground = System.Windows.Media.Brushes.LimeGreen;

                UnitTypesCombo.Items.Add(item);
            }

            // Add all units (costs come from UnitProductionOrder.Costs)
            AddUnit("Army", typeof(Army));
            AddUnit("Miner", typeof(Miner));
            AddUnit("Tank", typeof(Tank));
            AddUnit("Artillery", typeof(Artillery));
            AddUnit("Sapper", typeof(Sapper));
            AddUnit("Anti-Aircraft", typeof(AntiAircraft));
            AddUnit("Spy", typeof(Spy));
            AddUnit("Fighter", typeof(Fighter));
            AddUnit("Bomber", typeof(Bomber));
            AddUnit("Tanker", typeof(Tanker));

            // Add Orbiting Satellites - one entry for each orbit type that player hasn't
            // deployed yet. DeployedOrbitTypes is only registered at production completion,
            // so also check queued orders — otherwise the same orbit can be paid for twice.
            bool OrbitTakenOrQueued(OrbitType orbit)
            {
                if (player.DeployedOrbitTypes.Contains(orbit)) return true;
                foreach (var s in player.Structures)
                {
                    var queue = (s as Base)?.ProductionQueue ?? (s as City)?.ProductionQueue;
                    if (queue != null && queue.OfType<SatelliteProductionOrder>().Any(o => o.OrbitType == orbit))
                        return true;
                }
                return false;
            }

            if (!OrbitTakenOrQueued(OrbitType.Horizontal))
                AddSatelliteUnit("Orbit Sat (Horizontal)", typeof(OrbitingSatellite), OrbitType.Horizontal);
            if (!OrbitTakenOrQueued(OrbitType.Vertical))
                AddSatelliteUnit("Orbit Sat (Vertical)", typeof(OrbitingSatellite), OrbitType.Vertical);
            if (!OrbitTakenOrQueued(OrbitType.RightDiagonal))
                AddSatelliteUnit("Orbit Sat (Right Diag)", typeof(OrbitingSatellite), OrbitType.RightDiagonal);
            if (!OrbitTakenOrQueued(OrbitType.LeftDiagonal))
                AddSatelliteUnit("Orbit Sat (Left Diag)", typeof(OrbitingSatellite), OrbitType.LeftDiagonal);

            // Add Geosynchronous Satellite (no restrictions)
            AddUnit("Geosync Satellite", typeof(GeosynchronousSatellite));
            AddUnit("ASAT Satellite", typeof(ASATSatellite));

            if (baseStructure != null && baseStructure.HasShipyard)
            {
                AddUnit("Patrol Boat", typeof(PatrolBoat));
                AddUnit("Destroyer", typeof(Destroyer));
                AddUnit("Submarine", typeof(Submarine));
                AddUnit("Carrier", typeof(Carrier));
                AddUnit("Battleship", typeof(Battleship));
                AddUnit("Transport", typeof(Transport));
            }
        }

        private void ClearSelection()
        {
            selectedUnit = null;
            selectedStructure = null;
            UnitInfoPanel.Visibility = Visibility.Collapsed;
            StructureInfoPanel.Visibility = Visibility.Collapsed;
            TileInfoPanel.Visibility = Visibility.Collapsed;  
            CircularParkButton.Visibility = Visibility.Collapsed;
        }

        // The supply lines crossing a tile: whose each is, what it carries, where it runs
        // from and to, and whether it is delivering. Limited to what the player knows
        // (Game.SupplyLinesThrough).
        private void ShowTileSupplyLines(TilePosition tilePos)
        {
            TileSupplyPanel.Children.Clear();
            Player human = game.Players[0];
            List<Game.SupplyLineInfo> lines = game.SupplyLinesThrough(tilePos, human);
            TileSupplyPanel.Visibility = lines.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (lines.Count == 0) return;

            Brush muted = (Brush)FindResource("TextMutedBrush");
            TileSupplyPanel.Children.Add(new TextBlock
            {
                Text = lines.Count == 1 ? "Supply line" : $"Supply lines ({lines.Count})",
                FontWeight = FontWeights.Bold, Foreground = Brushes.White, Margin = new Thickness(0, 0, 0, 3)
            });

            foreach (Game.SupplyLineInfo line in lines)
            {
                Mine mine = line.Mine;
                bool mine_ = mine.OwnerId == human.PlayerId;
                ResourceDefinition resource = ResourceRegistry.Get(mine.Resource);
                string whose = mine_ ? "Yours" : OwnerName(mine.OwnerId);

                TileSupplyPanel.Children.Add(new TextBlock
                {
                    Text = $"{whose}: {resource.DisplayName}, {line.YieldPerTurn:0.##} a round",
                    Foreground = GetPlayerBrush(mine.OwnerId), FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap
                });

                string to = line.Destination != null ? line.Destination.GetName() : "nowhere";
                int step = mine.SupplyPath.IndexOf(tilePos) + 1;
                TileSupplyPanel.Children.Add(new TextBlock
                {
                    Text = $"From the mine at ({mine.Position.X},{mine.Position.Y}) to {to}  \u00b7  tile {step} of {mine.SupplyPath.Count}",
                    Foreground = muted, FontSize = 11, TextWrapping = TextWrapping.Wrap
                });

                string status;
                Brush colour;
                if (line.Delivering) { status = "Delivering"; colour = Brushes.LightGreen; }
                else if (line.CutBy != null)
                {
                    status = $"CUT by a sapper at ({line.CutBy.Position.X},{line.CutBy.Position.Y}): nothing is delivered";
                    colour = Brushes.Salmon;
                }
                else if (line.DestinationBesieged) { status = $"Blocked: {to} is under siege, nothing is delivered"; colour = Brushes.Orange; }
                else { status = "Cut: nothing is delivered"; colour = Brushes.Salmon; }
                TileSupplyPanel.Children.Add(new TextBlock
                {
                    Text = status, Foreground = colour, FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 5)
                });
            }
        }

        private void SelectTile(TilePosition tilePos)
        {
            selectedUnit = null;
            selectedStructure = null;
            QueueGlyphPass();

            UnitInfoPanel.Visibility = Visibility.Collapsed;
            StructureInfoPanel.Visibility = Visibility.Collapsed;
            TileInfoPanel.Visibility = Visibility.Visible;

            Tile tile = game.Map.GetTile(tilePos);

            // Display terrain information
            string terrainName = $"{GetTerrainDisplayName(tile.Terrain)} ({tilePos.X}, {tilePos.Y})";
            TileTerrainNameText.Text = terrainName;

            // Movement cost for land units (most common reference)
            double movementCost = tile.GetMovementCost(new Army { OwnerId = 0, Position = tilePos });
            if (movementCost == double.MaxValue)
            {
                TileMovementCostText.Text = "Impassable (Land)";
                TileMovementCostText.Foreground = System.Windows.Media.Brushes.Red;
            }
            else
            {
                TileMovementCostText.Text = $"{movementCost} Movement Point{(movementCost == 1.0 ? "" : "s")}";
                TileMovementCostText.Foreground = System.Windows.Media.Brushes.LightGray;
            }

            // Defense bonus: the figure combat actually adds to a defender's roll here. (This
            // used to show a percentage from Tile.GetDefenseBonus, which no fight uses.)
            int defenseBonus = Game.GetTerrainDefenseBonus(tile.Terrain);
            if (defenseBonus > 0)
            {
                TileDefenseBonusText.Text = $"Defender gets +{defenseBonus} in combat here";
                TileDefenseBonusText.Foreground = System.Windows.Media.Brushes.LightBlue;
                TileDefenseBonusText.Visibility = Visibility.Visible;
            }
            else
            {
                TileDefenseBonusText.Visibility = Visibility.Collapsed;
            }

            // Resources
            if (tile.Resource != ResourceType.None)
            {
                TileResourcePanel.Visibility = Visibility.Visible;
                // Name and yield come from the registry; the old Oil-or-Steel test labelled
                // gold and uranium tiles as Steel at +1 per turn.
                ResourceDefinition resourceDef = ResourceRegistry.Get(tile.Resource);
                TileResourceText.Text = $"⚡ {resourceDef.DisplayName} Resource (+{resourceDef.YieldPerTurn:0.##} per turn)";
            }
            else
            {
                TileResourcePanel.Visibility = Visibility.Collapsed;
            }

            // Ownership
            if (tile.OwnerId >= 0 && tile.OwnerId < game.Players.Count)
            {
                Player owner = game.Players[tile.OwnerId];
                TileOwnerText.Text = $"Controlled by: {owner.Name}";
                TileOwnerText.Foreground = GetPlayerBrush(tile.OwnerId);
                TileOwnerText.Visibility = Visibility.Visible;
            }
            else
            {
                TileOwnerText.Text = "Neutral Territory";
                TileOwnerText.Foreground = System.Windows.Media.Brushes.Gray;
                TileOwnerText.Visibility = Visibility.Visible;
            }

            // Bridge info
            if (tile.HasBridge)
            {
                TileBridgeText.Text = $"🌉 {tile.BridgeName}";
                TileBridgeText.Visibility = Visibility.Visible;
            }
            else
            {
                TileBridgeText.Visibility = Visibility.Collapsed;
            }

            ShowTileSupplyLines(tilePos);

            // Enemy units on this tile
            List<Unit> enemyUnits = tile.Units.Where(u => u.OwnerId != game.CurrentPlayer.PlayerId && !(u is Satellite)
                                                          && !game.IsHiddenFrom(u, game.CurrentPlayer.PlayerId)).ToList();

            if (enemyUnits.Count > 0)
            {
                EnemyUnitsPanel.Visibility = Visibility.Visible;
                EnemyUnitsList.Items.Clear();

                foreach (Unit unit in enemyUnits)
                {
                    Player owner = game.Players[unit.OwnerId];
                    string unitInfo = $"{unit.GetName()} ({owner.Name})";

                    // Show life if visible
                    VisibilityLevel visibility = game.CurrentPlayer.FogOfWar.ContainsKey(tilePos)
                        ? game.CurrentPlayer.FogOfWar[tilePos]
                        : VisibilityLevel.Hidden;

                    if (visibility == VisibilityLevel.Visible)
                    {
                        unitInfo += $" - Life: {unit.Life}/{unit.MaxLife}";
                        if (unit.IsVeteran)
                            unitInfo += " ⭐";
                    }

                    EnemyUnitsList.Items.Add(unitInfo);
                }
            }
            else
            {
                EnemyUnitsPanel.Visibility = Visibility.Collapsed;
            }
        }

        private string GetTerrainDisplayName(TerrainType terrain)
        {
            return terrain switch
            {
                TerrainType.Ocean => "Deep Ocean",
                TerrainType.CoastalWater => "Coastal Water",
                TerrainType.Land => "Grassland",
                TerrainType.Plains => "Plains",
                TerrainType.Forest => "Forest",
                TerrainType.Hills => "Hills",
                TerrainType.Mountain => "Mountain",
                _ => terrain.ToString()
            };
        }

        private System.Windows.Media.Brush GetPlayerBrush(int playerId)
        {
            Color[] playerColors = new Color[]
            {
                Color.FromRgb(0, 120, 255),      // Player 0 - Blue
                Color.FromRgb(255, 60, 60),      // Player 1 - Red
                Color.FromRgb(60, 255, 60),      // Player 2 - Green
                Color.FromRgb(255, 255, 60),     // Player 3 - Yellow
                Color.FromRgb(255, 140, 0),      // Player 4 - Orange
                Color.FromRgb(160, 60, 255),     // Player 5 - Purple
                Color.FromRgb(0, 255, 255),      // Player 6 - Cyan
                Color.FromRgb(255, 180, 200)     // Player 7 - Pink
            };

            if (playerId < 0 || playerId >= playerColors.Length)
                return System.Windows.Media.Brushes.Gray;

            Color color = playerColors[playerId];
            return new SolidColorBrush(Color.FromRgb(color.R, color.G, color.B));
        }


        private async void MoveUnit(Unit unit, TilePosition destination)
        {
            if (unit.Position.X < 0)
                return; // unit is in storage; deploy it from the structure panel first

            if (!game.Map.IsValidPosition(destination))
                return;

            Tile destinationTile = game.Map.GetTile(destination);

            // A land unit sent onto its own transport boards it.
            if (unit is LandUnit && destinationTile.Units.OfType<Transport>().FirstOrDefault(t => t.OwnerId == unit.OwnerId) is Transport ship)
            {
                if (game.CanBoard(unit, ship, out string whyNot))
                {
                    string name = unit.GetName();
                    game.BoardTransport(unit, ship);
                    AddMessage($"{name} boarded the Transport ({ship.LoadedUnits.Count}/{Transport.MAX_CAPACITY}).", MessageType.Movement);
                    SelectUnit(ship);
                    game.CurrentPlayer.UpdateVision(game.Map);
                    UpdateNextButton();
                    RenderMap();
                }
                else
                {
                    AddMessage(whyNot, MessageType.Warning);
                }
                return;
            }

            // A transport sent at a neighbouring land tile puts a passenger ashore there:
            // the one picked in the cargo list, or the first aboard.
            if (unit is Transport carrying && carrying.LoadedUnits.Count > 0
                && Math.Max(Math.Abs(destination.X - unit.Position.X), Math.Abs(destination.Y - unit.Position.Y)) == 1
                && !destinationTile.CanUnitEnter(unit))
            {
                LandUnit passenger = SelectedPassenger(carrying);
                if (game.UnloadFromTransport(carrying, passenger, destination))
                {
                    AddMessage($"{passenger.GetName()} landed at ({destination.X},{destination.Y}).", MessageType.Movement);
                    Effects.CapturePulse(destination, MapRenderer.PlayerColor(unit.OwnerId));
                    AfterCargoChange(carrying);
                }
                else
                {
                    AddMessage($"{passenger.GetName()} cannot land there.", MessageType.Warning);
                }
                return;
            }

            // Military units destroy an enemy mine by attacking it (Miners capture it instead,
            // handled by the normal-move/capture path below).
            if (destinationTile.Structure is Mine enemyMine &&
                enemyMine.OwnerId != game.CurrentPlayer.PlayerId && !(unit is Miner))
            {
                int mdx = Math.Abs(unit.Position.X - destination.X);
                int mdy = Math.Abs(unit.Position.Y - destination.Y);
                if (Math.Max(mdx, mdy) > 1)
                {
                    AddMessage("Move adjacent to the mine to attack it.", MessageType.Info);
                    return;
                }
                if (!game.CanAttackStructure(unit, out string noMineAttack))
                {
                    AddMessage(noMineAttack, MessageType.Warning);
                    return;
                }
                // An attack spends the unit's whole move, so a unit with none left has
                // already acted. Without this a single unit could attack without limit.
                if (unit.MovementPoints <= 0)
                {
                    AddMessage("No movement points left to attack this turn.", MessageType.Warning);
                    return;
                }

                CombatResult mineResult = game.AttackStructure(unit, enemyMine);
                ShowStructureHit(destination, mineResult);
                unit.MovementPoints = 0;
                if (enemyMine.Life <= 0)
                {
                    game.RemoveDestroyedMines();
                    AddMessage("💥 Enemy mine destroyed!", MessageType.Success);
                }
                else
                {
                    AddMessage($"Mine attacked — {enemyMine.Life}/{enemyMine.MaxLife} HP remaining.", MessageType.Info);
                }
                game.UpdateSupplyLines();
                SelectUnit(unit);
                game.CurrentPlayer.UpdateVision(game.Map);
                UpdateResourceDisplay();
                RenderMap();
                return;
            }

            // Determine whether the destination is an enemy structure that requires siege
            bool isEnemyStructureTile = destinationTile.Structure != null
                && (destinationTile.Structure is Base || destinationTile.Structure is City)
                && destinationTile.Structure.OwnerId != game.CurrentPlayer.PlayerId;

            // If enemy structure with HP > 0 and NO defenders: attack the structure (don't walk in)
            if (isEnemyStructureTile && destinationTile.Structure.Life > 0
                && !destinationTile.Units.Any(u => u.OwnerId != game.CurrentPlayer.PlayerId && !(u is Satellite)))
            {
                int sdx = Math.Abs(unit.Position.X - destination.X);
                int sdy = Math.Abs(unit.Position.Y - destination.Y);
                if (Math.Max(sdx, sdy) > 1)
                {
                    AddMessage("Move adjacent to the structure to attack it.", MessageType.Info);
                    return;
                }
                if (!game.CanAttackStructure(unit, out string noStructureAttack))
                {
                    AddMessage(noStructureAttack, MessageType.Warning);
                    return;
                }
                // Same rule as mines above: one structure attack per turn per unit.
                if (unit.MovementPoints <= 0)
                {
                    AddMessage("No movement points left to attack this turn.", MessageType.Warning);
                    return;
                }

                CombatResult structResult = game.AttackStructure(unit, destinationTile.Structure);
                ShowStructureHit(destination, structResult);
                unit.MovementPoints = 0;

                if (structResult.StructureDestroyed && !destinationTile.CanUnitEnter(unit))
                {
                    // A ship can batter a coastal city down but cannot sail onto its tile
                    // to take it. The structure stays at 0 HP for a unit that can enter.
                    AddMessage($"💥 {destinationTile.Structure.GetName()} has no defenses left — move a land unit in to capture it.", MessageType.Success);
                }
                else if (structResult.StructureDestroyed)
                {
                    Tile sTile = game.Map.GetTile(unit.Position);
                    sTile.Units.Remove(unit);
                    unit.Position = destination;
                    destinationTile.Units.Add(unit);
                    destinationTile.OwnerId = unit.OwnerId;

                    Structure cap = destinationTile.Structure;
                    Player? capOldOwner = game.Players.FirstOrDefault(p => p.PlayerId == cap.OwnerId);
                    if (capOldOwner != null)
                    {
                        capOldOwner.RecordStructureLoss(cap);
                        capOldOwner.Structures.Remove(cap);
                        game.ClearGarrisonOnCapture(cap, capOldOwner);
                        AddMessage($"⚠️ {capOldOwner.Name} lost {cap.GetName()}!", MessageType.Warning);
                    }
                    cap.OwnerId = unit.OwnerId;
                    cap.Life = cap.MaxLife;
                    cap.CustomName = EmpireGame.Services.CommanderCityNames.NextCityName(game.CurrentPlayer);
                    game.CurrentPlayer.Structures.Add(cap);
                    game.CurrentPlayer.RecordStructureCapture();
                    int minesGained = game.TransferConnectedMines(cap, capOldOwner, game.CurrentPlayer);
                    string mineMsg = minesGained > 0 ? $" ({minesGained} connected mine(s) also transferred)" : "";
                    AddMessage($"🏰 You captured {cap.GetName()}!{mineMsg}", MessageType.Success);
                    Effects.CapturePulse(destination, MapRenderer.PlayerColor(unit.OwnerId));
                }
                else
                {
                    AddMessage($"💥 {destinationTile.Structure.GetName()} — {destinationTile.Structure.Life}/{destinationTile.Structure.MaxLife} HP remaining. Keep attacking!", MessageType.Info);
                }

                SelectUnit(unit);
                game.CurrentPlayer.UpdateVision(game.Map);
                UpdateResourceDisplay();
                RenderMap();
                return;
            }

            // Check if destination has an enemy unit (satellites are not melee targets —
            // they orbit above the battlefield and are only vulnerable to ASATs)
            Unit? enemyUnit = destinationTile.Units.FirstOrDefault(u => u.OwnerId != game.CurrentPlayer.PlayerId && !(u is Satellite));

            double movementCost = 0;

            if (enemyUnit != null)
            {
                // Chebyshev distance — adjacency is 8-directional everywhere in the game
                int attackDistance = Math.Max(Math.Abs(unit.Position.X - destination.X),
                                              Math.Abs(unit.Position.Y - destination.Y));

                // Unarmed units, and the submarine rules (see Game.CanAttack)
                if (!game.CanAttack(unit, enemyUnit, out string notAllowed))
                {
                    AddMessage(notAllowed, MessageType.Warning);
                    return;
                }

                if (unit is Artillery artilleryUnit)
                {
                    if (attackDistance > 1)
                    {
                        // Range cap uses the same Manhattan metric as the on-map range circle
                        int manhattanDistance = Math.Abs(unit.Position.X - destination.X) +
                                                Math.Abs(unit.Position.Y - destination.Y);
                        if (manhattanDistance > artilleryUnit.AttackRange)
                        {
                            AddMessage($"Target out of range! Artillery can fire up to {artilleryUnit.AttackRange} tiles.", MessageType.Warning);
                            return;
                        }

                        // Ranged attack: requires full movement points (unit hasn't moved)
                        if (unit.MovementPoints < unit.MaxMovementPoints)
                        {
                            AddMessage("Artillery must not have moved to fire at range!", MessageType.Warning);
                            return;
                        }
                    }
                    else if (artilleryUnit.HasAttackedThisTurn)
                    {
                        AddMessage("Artillery can only attack once per turn!", MessageType.Warning);
                        return;
                    }
                }
                else if (attackDistance > 1)
                {
                    // Only artillery attacks at range — everyone else must be adjacent
                    AddMessage("Must be adjacent to an enemy to attack it!", MessageType.Warning);
                    return;
                }

                // Check if unit has enough movement points to attack (melee)
                if (attackDistance <= 1)
                {
                    movementCost = destinationTile.GetAttackCost(unit);   // a tank may attack up a mountain it cannot climb
                    if (unit.MovementPoints < movementCost)
                    {
                        AddMessage($"Not enough movement points to attack! Need {movementCost}, have {unit.MovementPoints:F1}", MessageType.Warning);
                        return;
                    }
                }

                // COMBAT!
                TilePosition originalPosition = unit.Position;

                // Reveal spy if attacking
                if (unit is Spy attackingSpy && !attackingSpy.IsRevealed)
                {
                    attackingSpy.IsRevealed = true;
                    AddMessage("🎭 Spy's disguise blown! Now revealed to all enemies.", MessageType.Warning);
                }

                // Calculate combat result
                CombatResult combatResult = game.CalculateCombat(unit, enemyUnit, originalPosition);

                // Mark artillery as having attacked; drain all movement points for ranged fire
                if (unit is Artillery artilleryAttacker)
                {
                    artilleryAttacker.HasAttackedThisTurn = true;
                    if (attackDistance > 1)
                        artilleryAttacker.MovementPoints = 0;
                }

                // Show combat window
                CombatWindow combatWindow = new CombatWindow(combatResult, game.Players);
                combatWindow.Owner = this;
                bool? result = combatWindow.ShowDialog();
                Dispatcher.BeginInvoke(new Action(ShowNews), System.Windows.Threading.DispatcherPriority.Background);   // once the outcome below is applied

                if (combatWindow.AttackerRetreated)
                {
                    // Attacker retreated - stays in original position with reduced health.
                    // Disengaging ends the unit's turn; otherwise attack→retreat→attack
                    // could be repeated indefinitely for free chip damage.
                    unit.MovementPoints = 0;
                    SelectUnit(unit);

                    string unitName = unit.GetName().ToLower();
                    string enemyName = enemyUnit.GetName().ToLower();
                    if (unit.IsVeteran)
                        unitName = "veteran " + unitName;
                    if (enemyUnit.IsVeteran)
                        enemyName = "veteran " + enemyName;

                    AddMessage($"Your {unitName} retreated from combat with {enemyName}!");
                }
                else if (combatResult.DefenderWon)
                {
                    // Attacker was destroyed — remove it from the tile and player's unit list immediately
                    Tile startTile = game.Map.GetTile(unit.Position);
                    startTile.Units.Remove(unit);
                    game.CurrentPlayer.Units.Remove(unit);
                    game.PurgeLostCargo();
                    game.CurrentPlayer.Statistics.UnitsLost++;

                    ClearSelection();

                    string unitName = unit.GetName().ToLower();
                    string enemyName = enemyUnit.GetName().ToLower();
                    if (unit.IsVeteran)
                        unitName = "veteran " + unitName;
                    if (enemyUnit.IsVeteran)
                        enemyName = "veteran " + enemyName;

                    AddMessage($"⚔️ Your {unitName} was destroyed by {enemyName}!", MessageType.Combat);

                    game.CurrentPlayer.UpdateVision(game.Map);
                    RenderMap();
                    Effects.Blast(startTile.Position);
                    return;
                }
                else if (combatResult.AttackerWon)
                {
                    // Artillery ranged attacks don't advance — attacker stays in place
                    bool wasArtilleryRangedAttack = unit is Artillery && attackDistance > 1;

                    // Remove dead defender
                    destinationTile.Units.Remove(enemyUnit);
                    Player? defender = game.Players.FirstOrDefault(p => p.PlayerId == enemyUnit.OwnerId);
                    if (defender != null)
                    {
                        defender.Units.Remove(enemyUnit);
                        game.PurgeLostCargo();
                        defender.RecordUnitLoss(unit.OwnerId);
                    }

                    // Track kill for human player
                    game.CurrentPlayer.RecordEnemyKill();

                    if (!wasArtilleryRangedAttack)
                    {
                        // Melee attacker advances UNLESS the tile has an enemy structure still standing
                        bool structureStillStanding = isEnemyStructureTile && destinationTile.Structure.Life > 0;

                        if (!structureStillStanding)
                        {
                            // Advance to the destination tile
                            Tile startTile = game.Map.GetTile(unit.Position);
                            startTile.Units.Remove(unit);

                            unit.Position = destination;
                            destinationTile.Units.Add(unit);
                            destinationTile.OwnerId = unit.OwnerId;

                            // Capture only if structure HP is 0
                            if (destinationTile.Structure != null && destinationTile.Structure.OwnerId != unit.OwnerId
                                && destinationTile.Structure.Life <= 0)
                            {
                                Structure capturedStructure = destinationTile.Structure;
                                Player? oldOwner = game.Players.FirstOrDefault(p => p.PlayerId == capturedStructure.OwnerId);
                                if (oldOwner != null)
                                {
                                    oldOwner.RecordStructureLoss(capturedStructure);
                                    oldOwner.Structures.Remove(capturedStructure);
                                    game.ClearGarrisonOnCapture(capturedStructure, oldOwner);
                                    AddMessage($"⚠️ {oldOwner.Name} lost {capturedStructure.GetName()}!", MessageType.Warning);
                                }

                                capturedStructure.OwnerId = unit.OwnerId;
                                capturedStructure.Life = capturedStructure.MaxLife;
                                capturedStructure.CustomName = EmpireGame.Services.CommanderCityNames.NextCityName(game.CurrentPlayer);
                                game.CurrentPlayer.Structures.Add(capturedStructure);
                                game.CurrentPlayer.RecordStructureCapture();
                                int minesGained2 = game.TransferConnectedMines(capturedStructure, oldOwner, game.CurrentPlayer);
                                string mineMsg2 = minesGained2 > 0 ? $" ({minesGained2} connected mine(s) also transferred)" : "";
                                AddMessage($"🏆 You captured and renamed it {capturedStructure.GetName()}!{mineMsg2}", MessageType.Success);
                                Effects.CapturePulse(destination, MapRenderer.PlayerColor(unit.OwnerId));
                            }
                        }
                        else
                        {
                            // Defender beaten but structure still has HP — attacker stays adjacent
                            AddMessage($"⚔️ Defender eliminated! {destinationTile.Structure.GetName()} still standing ({destinationTile.Structure.Life}/{destinationTile.Structure.MaxLife} HP). Attack again to breach it!", MessageType.Info);
                        }
                    }

                    unit.MovementPoints = 0;

                    SelectUnit(unit);
                    UpdateResourceDisplay(); // refresh per-turn income immediately if the advance captured a tile

                    string unitName = unit.GetName().ToLower();
                    string enemyName = enemyUnit.GetName().ToLower();
                    string defenderName = defender?.Name ?? "Enemy";

                    if (unit.IsVeteran)
                        unitName = "veteran " + unitName;
                    if (enemyUnit.IsVeteran)
                        enemyName = "veteran " + enemyName;

                    AddMessage($"⚔️ {defenderName}'s {enemyName} was defeated by your {unitName}!", MessageType.Combat);

                    // Check if defender was in a structure's storage
                    if (enemyUnit is AirUnit defeatedAirUnit && defeatedAirUnit.HomeBaseId != -1)
                    {
                        Structure? homeBase = defender?.Structures.FirstOrDefault(s => s.StructureId == defeatedAirUnit.HomeBaseId);
                        if (homeBase is Base baseStructure)
                        {
                            baseStructure.Airport.Remove(defeatedAirUnit);
                        }
                        else if (homeBase is City city)
                        {
                            city.Airport.Remove(defeatedAirUnit);
                        }
                    }
                }
                else if (unit.Life > 0 && enemyUnit.Life > 0)
                {
                    // Neither side destroyed: a ranged artillery volley the defender survived,
                    // or a fight that reached the round limit. Either way the attack is
                    // spent - without this the unit could attack again and again in a turn.
                    unit.MovementPoints = 0;
                    SelectUnit(unit);
                    string survivorName = enemyUnit.GetName().ToLower();
                    if (enemyUnit.IsVeteran)
                        survivorName = "veteran " + survivorName;
                    if (unit is Artillery && attackDistance > 1)
                        AddMessage($"💥 Barrage hit {survivorName} — {enemyUnit.Life}/{enemyUnit.MaxLife} HP remaining.", MessageType.Combat);
                    else
                        AddMessage($"⚔️ The fight broke off after {combatResult.Rounds.Count} rounds. Your {unit.GetName().ToLower()}: {unit.Life}/{unit.MaxLife}. Enemy {survivorName}: {enemyUnit.Life}/{enemyUnit.MaxLife}.", MessageType.Combat);
                }
                else
                {
                    // Mutual destruction — a tie round took both to 0. Remove both now
                    // rather than leaving two 0-HP units selectable on the map.
                    game.Map.GetTile(unit.Position)?.Units.Remove(unit);
                    game.CurrentPlayer.Units.Remove(unit);
                    game.PurgeLostCargo();
                    game.CurrentPlayer.Statistics.UnitsLost++;

                    destinationTile.Units.Remove(enemyUnit);
                    Player? mutualDefender = game.Players.FirstOrDefault(p => p.PlayerId == enemyUnit.OwnerId);
                    if (mutualDefender != null)
                    {
                        mutualDefender.Units.Remove(enemyUnit);
                        game.PurgeLostCargo();
                        mutualDefender.RecordUnitLoss(unit.OwnerId);
                    }
                    game.CurrentPlayer.RecordEnemyKill();

                    ClearSelection();
                    AddMessage($"⚔️ Your {unit.GetName().ToLower()} and the enemy {enemyUnit.GetName().ToLower()} destroyed each other!", MessageType.Combat);
                }
                // Update vision and refresh map
                game.CurrentPlayer.UpdateVision(game.Map);
                RenderMap();
                return;
            }

            // Check if destination is occupied by friendly units (max 3 stackable units)
            List<Unit> friendlyUnitsAtDestination = destinationTile.Units
                .Where(u => u.OwnerId == game.CurrentPlayer.PlayerId && !(u is Satellite))
                .ToList();

            if (friendlyUnitsAtDestination.Count(u => !ReferenceEquals(u, unit)) >= MAX_UNITS_PER_TILE)
            {
                AddMessage($"Cannot stack more than {MAX_UNITS_PER_TILE} units on one tile!", MessageType.Warning);
                return;
            }

            // Check movement cost
            movementCost = destinationTile.GetMovementCost(unit);
            if (movementCost == double.MaxValue)
            {
                // Not a matter of movement points: this unit may never enter that ground
                AddMessage($"A {unit.GetName()} cannot enter {destinationTile.Terrain}.", MessageType.Warning);
                return;
            }
            if (unit.MovementPoints < movementCost)
            {
                AddMessage("Not enough movement points!");
                return;
            }

            // Calculate path and check if reachable
            List<TilePosition> path = game.Map.FindPath(unit.Position, destination, unit);
            if (path.Count == 0)
            {
                AddMessage("Cannot reach that location!");
                return;
            }

            // Calculate total path cost
            double totalCost = 0;
            for (int i = 1; i < path.Count; i++)
            {
                Tile tile = game.Map.GetTile(path[i]);
                totalCost += tile.GetMovementCost(unit);
            }

            if (totalCost > unit.MovementPoints)
            {
                AddMessage("Not enough movement points for that path!");
                return;
            }

            // Special handling for aircraft landing
            if (unit is AirUnit landingAirUnit && landingAirUnit.HomeBaseId == -1)
            {
                // Check if landing on friendly base/city
                if (destinationTile.Structure != null &&
                    destinationTile.Structure.OwnerId == unit.OwnerId)
                {
                    if (destinationTile.Structure is Base baseStructure)
                    {
                        if (baseStructure.Airport.Count >= Base.MAX_AIRPORT_CAPACITY)
                        {
                            AddMessage("Airport is full!");
                            return;
                        }

                        // Land the aircraft
                        Tile startTile = game.Map.GetTile(unit.Position);
                        startTile.Units.Remove(unit);

                        baseStructure.Airport.Add(landingAirUnit);
                        landingAirUnit.HomeBaseId = baseStructure.StructureId;
                        landingAirUnit.Fuel = landingAirUnit.MaxFuel;
                        landingAirUnit.MovementPoints = 0;
                        landingAirUnit.Position = new TilePosition(-1, -1);

                        AddMessage($"{landingAirUnit.GetName()} landed at base.");
                        SelectStructure(baseStructure);
                        game.CurrentPlayer.UpdateVision(game.Map);
                        RenderMap();
                        return;
                    }
                    else if (destinationTile.Structure is City city)
                    {
                        if (city.Airport.Count >= City.MAX_AIRPORT_CAPACITY)
                        {
                            AddMessage("Airport is full!");
                            return;
                        }

                        Tile startTile = game.Map.GetTile(unit.Position);
                        startTile.Units.Remove(unit);

                        city.Airport.Add(landingAirUnit);
                        landingAirUnit.HomeBaseId = city.StructureId;
                        landingAirUnit.Fuel = landingAirUnit.MaxFuel;
                        landingAirUnit.MovementPoints = 0;
                        landingAirUnit.Position = new TilePosition(-1, -1);

                        AddMessage($"{landingAirUnit.GetName()} landed at city.");
                        SelectStructure(city);
                        game.CurrentPlayer.UpdateVision(game.Map);
                        RenderMap();
                        return;
                    }
                }
            }

            // Animate movement along path. Input stays locked until the steps finish:
            // movement points are only deducted afterwards, so a second order issued
            // mid-animation moved the unit again on a full allowance, and End Turn
            // mid-animation ran the capture code below with an AI as CurrentPlayer.
            _unitMoveAnimating = true;
            try
            {
                await AnimateUnitMovement(unit, path);
            }
            finally
            {
                _unitMoveAnimating = false;
            }

            unit.MovementPoints -= totalCost;
            if (unit.MovementPoints < 1.0)
                unit.MovementPoints = 0;

            // Claim tile ownership
            destinationTile.OwnerId = unit.OwnerId;

            // Check for structure capture on movement (no combat)
            // Only capture if structure HP is already 0 (siege must have been completed first)
            if (destinationTile.Structure != null && destinationTile.Structure.OwnerId != unit.OwnerId
                && destinationTile.Structure.Life <= 0)
            {
                Structure capturedStructure = destinationTile.Structure;
                Player? oldOwner = game.Players.FirstOrDefault(p => p.PlayerId == capturedStructure.OwnerId);
                if (oldOwner != null)
                {
                    oldOwner.RecordStructureLoss(capturedStructure);
                    oldOwner.Structures.Remove(capturedStructure);
                    game.ClearGarrisonOnCapture(capturedStructure, oldOwner);
                    AddMessage($"⚠️ {oldOwner.Name} lost {capturedStructure.GetName()}!", MessageType.Warning);
                }

                capturedStructure.OwnerId = unit.OwnerId;
                capturedStructure.Life = capturedStructure.MaxLife;
                capturedStructure.CustomName = EmpireGame.Services.CommanderCityNames.NextCityName(game.CurrentPlayer);
                game.CurrentPlayer.Structures.Add(capturedStructure);
                game.CurrentPlayer.RecordStructureCapture();
                int minesGained3 = game.TransferConnectedMines(capturedStructure, oldOwner, game.CurrentPlayer);
                string mineMsg3 = minesGained3 > 0 ? $" ({minesGained3} connected mine(s) also transferred)" : "";
                AddMessage($"🏰 You captured and renamed it {capturedStructure.GetName()}!{mineMsg3}", MessageType.Success);
                Effects.CapturePulse(destination, MapRenderer.PlayerColor(unit.OwnerId));
            }

            SelectUnit(unit);
            game.CurrentPlayer.UpdateVision(game.Map);
            game.UpdateSupplyLines(); // a captured mine/tile may re-link or cut supply lines
            UpdateResourceDisplay(); // refresh per-turn income immediately after capturing the tile
            RenderMap();
        }

        private async Task AnimateUnitMovement(Unit unit, List<TilePosition> path)
        {
            for (int i = 1; i < path.Count; i++)
            {
                TilePosition from = unit.Position;
                Tile oldTile = game.Map.GetTile(unit.Position);
                oldTile.Units.Remove(unit);

                unit.Position = path[i];
                Tile newTile = game.Map.GetTile(path[i]);
                newTile.Units.Add(unit);

                await SlideUnitAsync(unit, from, path[i], SlideMilliseconds);
            }

            EndSlide();
            RenderMap();
        }

        // ───────── sliding a unit between tiles ─────────
        // The model always moves a whole tile at once. To show the move, the map is rendered
        // with the unit left out and a WPF copy of its picture travels from the old tile to
        // the new one above the map. The same element is reused for every step of one move.

        private const int SlideMilliseconds = 130;
        private Unit _slidingUnit;
        private FrameworkElement _slidingVisual;

        // Units currently drawn by a WPF element above the map and so left out of the bitmap:
        // the one sliding under the player's orders, and any being shown in an AI replay.
        private readonly HashSet<Unit> _hiddenUnits = new HashSet<Unit>();
        private MapEffects _mapEffects;

        private MapEffects Effects => _mapEffects ??= new MapEffects(() => EffectsLayer, () => TILE_SIZE);

        private bool IsVisibleToHuman(TilePosition position) =>
            game.Players[0].FogOfWar.TryGetValue(position, out VisibilityLevel level) && level == VisibilityLevel.Visible;

        private async Task SlideUnitAsync(Unit unit, TilePosition from, TilePosition to, int milliseconds)
        {
            // Nothing to slide for a unit entering or leaving storage, or one the player cannot see
            if (from.X < 0 || to.X < 0 || milliseconds <= 0 || !(IsVisibleToHuman(from) || IsVisibleToHuman(to)))
            {
                EndSlide();
                RenderMap();
                return;
            }

            if (!ReferenceEquals(_slidingUnit, unit))
            {
                EndSlide();
                _slidingUnit = unit;
                _hiddenUnits.Add(unit);
                _slidingVisual = CreateUnitVisual(unit);
                Canvas.SetLeft(_slidingVisual, from.X * TILE_SIZE);
                Canvas.SetTop(_slidingVisual, from.Y * TILE_SIZE);
                EffectsLayer.Children.Add(_slidingVisual);
            }

            RenderMap(); // the unit is left out of the bitmap while it slides

            var finished = new TaskCompletionSource<bool>();
            var duration = TimeSpan.FromMilliseconds(milliseconds);
            var moveX = new System.Windows.Media.Animation.DoubleAnimation(from.X * TILE_SIZE, to.X * TILE_SIZE, duration);
            var moveY = new System.Windows.Media.Animation.DoubleAnimation(from.Y * TILE_SIZE, to.Y * TILE_SIZE, duration);
            moveY.Completed += (s, e) => finished.TrySetResult(true);
            _slidingVisual.BeginAnimation(Canvas.LeftProperty, moveX);
            _slidingVisual.BeginAnimation(Canvas.TopProperty, moveY);
            await CompletedOrOverdue(finished.Task, milliseconds);
        }

        // Ends a slide: the unit goes back to being drawn by the map. Callers render afterwards.
        private void EndSlide()
        {
            if (_slidingVisual != null)
            {
                EffectsLayer.Children.Remove(_slidingVisual);
                _slidingVisual = null;
            }
            if (_slidingUnit != null)
                _hiddenUnits.Remove(_slidingUnit);
            _slidingUnit = null;
        }

        // ───────── replaying an AI player's moves ─────────
        // An AI turn is computed in one go with nothing drawn; before this, the map simply
        // changed and the player had to work out what had happened. The controller records
        // each move, and this plays back the ones the player could see: every unit involved
        // is first shown where it started, then each in turn slides along its steps. Space
        // or Escape skips the rest. Combat replays still follow after all AI turns.

        private bool _aiReplayRunning;
        private bool _skipAiReplay;

        private static Task AnimateTo(FrameworkElement visual, double fromX, double fromY, double toX, double toY, int milliseconds)
        {
            var finished = new TaskCompletionSource<bool>();
            var duration = TimeSpan.FromMilliseconds(milliseconds);
            var moveX = new System.Windows.Media.Animation.DoubleAnimation(fromX, toX, duration);
            var moveY = new System.Windows.Media.Animation.DoubleAnimation(fromY, toY, duration);
            moveY.Completed += (s, e) => finished.TrySetResult(true);
            visual.BeginAnimation(Canvas.LeftProperty, moveX);
            visual.BeginAnimation(Canvas.TopProperty, moveY);
            return CompletedOrOverdue(finished.Task, milliseconds);
        }

        // An animation's Completed event is what moves the game on. If it should ever fail to
        // arrive (the element was removed, rendering was suspended), carry on shortly after
        // the animation was due to end rather than leave the turn waiting for ever.
        private static async Task CompletedOrOverdue(Task completed, int milliseconds) =>
            await Task.WhenAny(completed, Task.Delay(milliseconds + 400));

        private void PlaceVisual(FrameworkElement visual, TilePosition tile)
        {
            visual.BeginAnimation(Canvas.LeftProperty, null);   // release any finished animation's hold
            visual.BeginAnimation(Canvas.TopProperty, null);
            Canvas.SetLeft(visual, tile.X * TILE_SIZE);
            Canvas.SetTop(visual, tile.Y * TILE_SIZE);
        }

        private async Task ReplayAiMovesAsync(IReadOnlyList<(Unit Unit, TilePosition From, TilePosition To)> moves, string playerName)
        {
            // Each unit's steps, units in the order they first moved
            var order = new List<Unit>();
            var steps = new Dictionary<Unit, List<(TilePosition From, TilePosition To)>>();
            foreach (var move in moves)
            {
                if (!steps.TryGetValue(move.Unit, out var list))
                {
                    steps[move.Unit] = list = new List<(TilePosition, TilePosition)>();
                    order.Add(move.Unit);
                }
                list.Add((move.From, move.To));
            }

            // Only what the player could see: a step counts if either end is in view
            bool Seen((TilePosition From, TilePosition To) step) => IsVisibleToHuman(step.From) || IsVisibleToHuman(step.To);
            List<Unit> shown = order.Where(u => steps[u].Any(Seen) && !game.IsHiddenFrom(u, 0)).ToList();
            if (shown.Count == 0)
                return;

            // About 3.5 seconds for the whole replay, however many steps there are
            int seenSteps = shown.Sum(u => steps[u].Count(Seen));
            int perStep = Math.Clamp(3500 / seenSteps, 45, 120);

            var visuals = new Dictionary<Unit, FrameworkElement>();
            _aiReplayRunning = true;
            _skipAiReplay = false;
            AIStatusText.Text = $"{playerName} is moving...  (Space to skip)";
            try
            {
                foreach (Unit unit in shown)
                {
                    TilePosition start = steps[unit][0].From;
                    FrameworkElement visual = CreateUnitVisual(unit);
                    PlaceVisual(visual, start);
                    visual.Visibility = IsVisibleToHuman(start) ? Visibility.Visible : Visibility.Hidden;
                    EffectsLayer.Children.Add(visual);
                    visuals[unit] = visual;
                    _hiddenUnits.Add(unit);
                }
                RenderMap();   // the map as the AI left it, minus the units about to be shown moving

                foreach (Unit unit in shown)
                {
                    FrameworkElement visual = visuals[unit];
                    foreach (var step in steps[unit])
                    {
                        if (_skipAiReplay) break;

                        if (Seen(step))
                        {
                            visual.Visibility = Visibility.Visible;
                            await AnimateTo(visual, step.From.X * TILE_SIZE, step.From.Y * TILE_SIZE,
                                            step.To.X * TILE_SIZE, step.To.Y * TILE_SIZE, perStep);
                        }
                        else
                        {
                            PlaceVisual(visual, step.To);
                        }
                        visual.Visibility = IsVisibleToHuman(step.To) ? Visibility.Visible : Visibility.Hidden;
                    }

                    // This unit is done: hand it back to the map at wherever it ended up
                    EffectsLayer.Children.Remove(visual);
                    visuals.Remove(unit);
                    _hiddenUnits.Remove(unit);
                    if (_skipAiReplay) break;
                    RenderMap();
                }
            }
            finally
            {
                foreach (var pair in visuals)
                {
                    EffectsLayer.Children.Remove(pair.Value);
                    _hiddenUnits.Remove(pair.Key);
                }
                _aiReplayRunning = false;
                RenderMap();
            }
        }

        // The unit as the map draws it: owner ring behind, sprite centred, one tile square.
        private FrameworkElement CreateUnitVisual(Unit unit)
        {
            var host = new Grid { Width = TILE_SIZE, Height = TILE_SIZE, IsHitTestVisible = false };
            BitmapSource picture = mapRenderer.GetUnitImage(unit, game.Players[0], out bool ringed, out System.Windows.Media.Color ownerColor);

            if (ringed)
            {
                double diameter = mapRenderer.OwnerRingDiameter;
                host.Children.Add(new System.Windows.Shapes.Ellipse
                {
                    Width = diameter,
                    Height = diameter,
                    Stroke = new SolidColorBrush(ownerColor),
                    StrokeThickness = 3,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                });
            }

            if (picture != null)
            {
                host.Children.Add(new System.Windows.Controls.Image
                {
                    Source = picture,
                    Width = picture.PixelWidth,
                    Height = picture.PixelHeight,
                    Stretch = Stretch.None,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                });
            }
            return host;
        }

        // A hit on a base, city or mine, shown on the map (it was only a log line before).
        private void ShowStructureHit(TilePosition position, CombatResult result)
        {
            if (!IsVisibleToHuman(position))
                return;

            if (result.DamageDealt > 0)
            {
                if (result.StructureDestroyed || result.Attacker is Bomber) Effects.Blast(position);
                else Effects.Impact(position);
                Effects.FloatingText(position, $"-{result.DamageDealt}", System.Windows.Media.Color.FromRgb(255, 96, 80));
            }
            else
            {
                Effects.FloatingText(position, "MISS", System.Windows.Media.Color.FromRgb(200, 208, 220));
            }
        }

        private void ShowUnitStackSelection(List<Unit> units, TilePosition position)
        {
            // Filter out satellites - they're untouchable and in orbit
            units = units.Where(u => !(u is Satellite)).ToList();

            // If no selectable units after filtering, return
            if (units.Count == 0)
                return;

            // Create a selection window
            Window selectionWindow = new Window
            {
                Title = $"Select Unit at ({position.X}, {position.Y})",
                Width = 350,
                Height = 320,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = this
            };

            StackPanel stackPanel = new StackPanel { Margin = new Thickness(10) };

            // Count only stackable units (satellites don't count)
            int stackableUnits = units.Count(u => !(u is Satellite));

            TextBlock label = new TextBlock
            {
                Text = $"{stackableUnits} units at this location (max 3):",
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(0, 0, 0, 5)
            };
            stackPanel.Children.Add(label);

            // Show warning if at stack limit
            if (stackableUnits >= MAX_UNITS_PER_TILE)
            {
                TextBlock warningLabel = new TextBlock
                {
                    Text = "⚠ Stack limit reached!",
                    Foreground = System.Windows.Media.Brushes.Red,
                    FontWeight = FontWeights.Bold,
                    Margin = new Thickness(0, 0, 0, 10)
                };
                stackPanel.Children.Add(warningLabel);
            }

            ListBox listBox = new ListBox { Height = 180, Margin = new Thickness(0, 0, 0, 10) };

            foreach (Unit unit in units)
            {
                string unitInfo = $"{unit.GetName()} ({unit.RankName}) - " +
                                 $"Life: {unit.Life}/{unit.MaxLife}, Moves: {unit.MovementPoints:F1}/{unit.MaxMovementPoints}";

                if (unit is AirUnit airUnit)
                {
                    unitInfo += $", Fuel: {airUnit.Fuel}/{airUnit.MaxFuel}";
                }

                ListBoxItem item = new ListBoxItem
                {
                    Content = unitInfo,
                    Tag = unit
                };
                listBox.Items.Add(item);
            }

            // Select first item by default
            if (listBox.Items.Count > 0)
            {
                listBox.SelectedIndex = 0;
            }

            stackPanel.Children.Add(listBox);

            StackPanel buttonPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right
            };

            Button selectButton = new Button
            {
                Content = "Select",
                Width = 80,
                Margin = new Thickness(0, 0, 5, 0),
                IsDefault = true
            };

            selectButton.Click += (s, e) =>
            {
                if (listBox.SelectedItem is ListBoxItem item && item.Tag is Unit selectedUnit)
                {
                    selectionWindow.DialogResult = true;
                    selectionWindow.Close();
                    SelectUnit(selectedUnit);
                    CenterOnPosition(selectedUnit.Position);
                    RenderMap();
                }
            };

            Button cancelButton = new Button
            {
                Content = "Cancel",
                Width = 80,
                IsCancel = true
            };

            cancelButton.Click += (s, e) =>
            {
                selectionWindow.DialogResult = false;
                selectionWindow.Close();
            };

            buttonPanel.Children.Add(selectButton);
            buttonPanel.Children.Add(cancelButton);
            stackPanel.Children.Add(buttonPanel);

            selectionWindow.Content = stackPanel;

            // Handle double-click on listbox for quick selection
            listBox.MouseDoubleClick += (s, e) =>
            {
                if (listBox.SelectedItem is ListBoxItem item && item.Tag is Unit selectedUnit)
                {
                    selectionWindow.DialogResult = true;
                    selectionWindow.Close();
                    SelectUnit(selectedUnit);
                    CenterOnPosition(selectedUnit.Position);
                    RenderMap();
                }
            };

            selectionWindow.ShowDialog();
        }


        // PART 4: UPDATED UpdateAirUnitDisplay METHOD - Replace your entire method with this:

        private void UpdateAirUnitDisplay(AirUnit airUnit)
        {
            FuelGaugePanel.Visibility = Visibility.Visible;

            // Update Fuel Bar
            double fuelPercent = ((double)airUnit.Fuel / airUnit.MaxFuel) * 100;
            FuelProgressBar.Value = fuelPercent;
            FuelProgressText.Text = $"{airUnit.Fuel}/{airUnit.MaxFuel}";

            // Color coding for fuel
            if (fuelPercent > 50)
                FuelProgressBar.Foreground = System.Windows.Media.Brushes.LimeGreen;
            else if (fuelPercent > 25)
                FuelProgressBar.Foreground = System.Windows.Media.Brushes.Orange;
            else
                FuelProgressBar.Foreground = System.Windows.Media.Brushes.Red;

            // Calculate actual path distance to nearest base (in tiles)
            int distanceInTiles = airUnit.GetDistanceToNearestBase(game.Map, game.CurrentPlayer);

            if (distanceInTiles >= 0)
            {
                // Convert tile distance to turns needed
                // Each turn the aircraft moves MaxMovementPoints tiles and consumes 1 fuel
                int turnsNeeded = (int)Math.Ceiling((double)distanceInTiles / airUnit.MaxMovementPoints);

                FuelDistanceText.Text = $"Distance to nearest base: {distanceInTiles} tiles ({turnsNeeded} turn{(turnsNeeded != 1 ? "s" : "")})";
                FuelDistanceText.Foreground = System.Windows.Media.Brushes.LightBlue;

                // Show warning based on fuel vs turns needed
                if (airUnit.Fuel < turnsNeeded)
                {
                    int shortage = turnsNeeded - airUnit.Fuel;
                    FuelWarningText.Text = $"⚠ STRANDED! Need {shortage} more fuel to reach base";
                    FuelWarningText.Foreground = System.Windows.Media.Brushes.Red;
                    FuelWarningText.Visibility = Visibility.Visible;
                }
                else if (airUnit.Fuel <= turnsNeeded + 1)
                {
                    int margin = airUnit.Fuel - turnsNeeded;
                    FuelWarningText.Text = $"⚠ Low fuel margin! Only {margin} fuel to spare";
                    FuelWarningText.Foreground = System.Windows.Media.Brushes.OrangeRed;
                    FuelWarningText.Visibility = Visibility.Visible;
                }
                else if (airUnit.Fuel <= turnsNeeded + 2)
                {
                    int margin = airUnit.Fuel - turnsNeeded;
                    FuelWarningText.Text = $"Fuel margin: {margin} turns (adequate)";
                    FuelWarningText.Foreground = System.Windows.Media.Brushes.Gold;
                    FuelWarningText.Visibility = Visibility.Visible;
                }
                else
                {
                    FuelWarningText.Visibility = Visibility.Collapsed;
                }
            }
            // Show bombing mission escort info if this bomber has an active run queued
            MissionEscortText.Visibility = Visibility.Collapsed;
            MissionEscortText.Text = "";
            if (airUnit is Bomber)
            {
                var missionOrder = game.AutomaticOrdersQueue
                    .FirstOrDefault(o => o.OrderType == AutomaticOrderType.BombingRun && o.Unit.UnitId == airUnit.UnitId);
                if (missionOrder != null)
                {
                    var lines = new System.Text.StringBuilder();
                    lines.AppendLine($"✈ Mission: bomb ({missionOrder.Destination.X},{missionOrder.Destination.Y})");
                    if (missionOrder.Escorts.Count > 0)
                        lines.AppendLine($"🛡 Escorts: {string.Join(", ", missionOrder.Escorts.Select(e => e.GetName()))}");
                    if (missionOrder.HasTanker)
                        lines.AppendLine("⛽ Tanker included");
                    if (missionOrder.HydrogenBomb)
                        lines.Append("☢ Carrying the hydrogen bomb");
                    MissionEscortText.Text = lines.ToString().TrimEnd();
                    MissionEscortText.Visibility = Visibility.Visible;
                }
            }
        }

        private void HandleGeosyncPlacement(TilePosition tilePos)
        {
            if (geosyncToPlace == null)
                return;

            // Check if the position is valid and visible
            if (!game.Map.IsValidPosition(tilePos))
            {
                AddMessage("Invalid deployment location!", MessageType.Warning);
                return;
            }

            Tile tile = game.Map.GetTile(tilePos);

            //// Check if player can see this location
            //if (!game.CurrentPlayer.FogOfWar.ContainsKey(tilePos) ||
            //    game.CurrentPlayer.FogOfWar[tilePos] == VisibilityLevel.Hidden)
            //{
            //    AddMessage("Cannot deploy satellite to unexplored territory!", MessageType.Warning);
            //    return;
            //}

            // Place the satellite
            geosyncToPlace.Position = tilePos;
            tile.Units.Add(geosyncToPlace);

            AddMessage($"🛰️ {Chatter.SatelliteLaunched("Geosynchronous Satellite")}", MessageType.Success);

            // Clear selection state
            isSelectingGeosyncLocation = false;
            geosyncToPlace = null;

            // Reset cursor
            MapCanvas.Cursor = Cursors.Arrow;

            // Update vision immediately
            game.CurrentPlayer.UpdateVision(game.Map);

            // Render the map to show the satellite
            RenderMap();

            // More than one may have finished building this turn.
            PromptForGeosyncPlacement();
        }

        // A Geosynchronous Satellite leaves production off-map at (-1,-1) and waits for the
        // player to choose its station. Nothing used to start that choice, so the satellite
        // was paid for and never appeared. Called whenever the human regains control.
        private void PromptForGeosyncPlacement()
        {
            if (isSelectingGeosyncLocation || game.HasSurrendered)
                return;

            GeosynchronousSatellite pending = game.Players[0].Units
                .OfType<GeosynchronousSatellite>()
                .FirstOrDefault(s => s.Position.X < 0 && s.Life > 0);
            if (pending == null)
                return;

            geosyncToPlace = pending;
            isSelectingGeosyncLocation = true;
            MapCanvas.Cursor = Cursors.Cross;
            AddMessage("🛰️ Geosynchronous Satellite ready for launch — click any tile on the map to station it.", MessageType.Info);
        }

        private void HandleBomberTargetSelection(TilePosition targetPos)
        {
            int effectiveRange = BombReach();
            List<TilePosition> path = game.Map.FindPath(bomberForMission.Position, targetPos, bomberForMission);

            // A click that cannot be a target leaves the target already chosen as it was
            if (path.Count == 0)
            {
                AddMessage("The bomber has no path to that tile.", MessageType.Warning);
                return;
            }
            // Path includes the start tile, so the number of steps is Count - 1
            if (path.Count - 1 > effectiveRange)
            {
                AddMessage($"({targetPos.X},{targetPos.Y}) is out of range: {path.Count - 1} tiles, reach {effectiveRange}.", MessageType.Warning);
                return;
            }

            _pendingBombTarget = targetPos;
            bomberForMission.FlightPath = path;
            BombTargetText.Text = $"({targetPos.X},{targetPos.Y}) ✓  [{path.Count - 1} tiles]  Enter to launch";
            StartBombingRunButton.IsEnabled = true;
        }

        // Button Click Handlers

        private void PatrolButton_Click(object sender, RoutedEventArgs e)
        {
            if (selectedUnit == null)
                return;

            // For aircraft, check if it's in an airport or on the map
            if (selectedUnit is AirUnit airUnit)
            {
                // Aircraft can be selected either from map or from airport list
                // If HomeBaseId is set, it's in a base
                Structure homeBase = null;

                if (airUnit.HomeBaseId != -1)
                {
                    // Find the base
                    foreach (Structure structure in game.CurrentPlayer.Structures)
                    {
                        if (structure.StructureId == airUnit.HomeBaseId)
                        {
                            homeBase = structure;
                            break;
                        }
                    }
                }
                else
                {
                    // Aircraft is on map, find nearest base
                    homeBase = airUnit.GetNearestBase(game.Map, game.CurrentPlayer);
                }

                if (homeBase == null)
                {
                    AddMessage("No friendly base available for patrol!", MessageType.Warning);
                    return;
                }

                patrolStartPosition = homeBase.Position;
                PatrolInstructionsText.Text = $"Patrol will start from {homeBase.GetName()} at ({homeBase.Position.X}, {homeBase.Position.Y}). Click on map to set waypoints (up to {Game.MaxPatrolWaypoints}); it visits each in turn, returns here, and goes round again.";
            }
            else
            {
                // For ground/sea units, start from current position
                patrolStartPosition = selectedUnit.Position;
                PatrolInstructionsText.Text = $"Starting from current position. Click on map to set waypoints (up to {Game.MaxPatrolWaypoints}); it visits each in turn, returns here, and goes round again.";
            }

            unitOnPatrol = selectedUnit;
            patrolWaypoints = new List<TilePosition>();
            isSelectingPatrolWaypoints = true;

            PatrolSetupPanel.Visibility = Visibility.Visible;
            PatrolWaypointsList.Items.Clear();
            PatrolWaypointsList.Items.Add($"Start: ({patrolStartPosition.X}, {patrolStartPosition.Y})");

            AddMessage("Click on map to set patrol waypoints", MessageType.Info);
        }

        private void SentryButton_Click(object sender, RoutedEventArgs e)
        {
            if (selectedUnit != null)
            {
                selectedUnit.SetSentry();
                MessageDialog.Show(this, $"{selectedUnit.GetName()} is on sentry. It will wake when enemies are spotted.", "Sentry");

                NextUnitButton_Click(sender, e);
            }
        }

        private void BuildUnitButton_Click(object sender, RoutedEventArgs e)
        {
            if (UnitTypesCombo.SelectedItem == null)
                return;

            ComboBoxItem? selectedItem = (ComboBoxItem)UnitTypesCombo.SelectedItem;

            if (!selectedItem.IsEnabled)
            {
                MessageDialog.Warn(this, "Cannot build this unit — either at capacity or insufficient resources!", "Build Unit");
                return;
            }

            // The tag already contains a properly constructed UnitProductionOrder
            UnitProductionOrder? order = (UnitProductionOrder)selectedItem.Tag;

            // Check capacity one more time before adding to queue
            bool canBuild = false;
            if (selectedStructure is Base baseStructure)
            {
                canBuild = baseStructure.CanBuildUnit(order.UnitType);
            }
            else if (selectedStructure is City city)
            {
                canBuild = city.CanBuildUnit(order.UnitType);
            }

            if (!canBuild)
            {
                MessageDialog.Warn(this, "Cannot build this unit — facility is at capacity!", "Build Unit");
                return;
            }

            // Check if player has sufficient resources (whatever the unit costs).
            if (order.Cost.Any(kv => game.CurrentPlayer.GetResource(kv.Key) < kv.Value))
            {
                MessageDialog.Warn(this, "Insufficient resources to build " + order.DisplayName + "!", "Build Unit");
                return;
            }

            // People-units are raised from the structure's populace (never dropping below 1).
            int popCost = UnitProductionOrder.PopulationCost(order.UnitType);
            if (popCost > 0 && selectedStructure.Population - popCost < 1)
            {
                MessageDialog.Warn(this, $"Not enough populace to build {order.DisplayName}!\n\nNeed {popCost + 1} (have {selectedStructure.Population:0.#}); populace can't drop below 1.", "Build Unit");
                return;
            }

            // Deduct the unit's full cost immediately when adding to queue (any resources).
            foreach (var kv in order.Cost)
                game.CurrentPlayer.AddResource(kv.Key, -kv.Value);

            if (popCost > 0)
                selectedStructure.Population -= popCost;

            // Add to production queue
            if (selectedStructure is Base baseStruct)
            {
                baseStruct.ProductionQueue.Enqueue(order);
                UpdateProductionQueue(baseStruct);
                UpdateStructureLists(baseStruct);
                PopulateAvailableUnits(baseStruct);
                UpdateResourceDisplay();
            }
            else if (selectedStructure is City cityStruct)
            {
                cityStruct.ProductionQueue.Enqueue(order);
                UpdateProductionQueue(cityStruct);
                UpdateStructureLists(cityStruct);
                PopulateAvailableUnits(cityStruct);
                UpdateResourceDisplay();
            }

            string paid = string.Join(" ", order.Cost.Where(kv => kv.Value > 0)
                .Select(kv => ResourceRegistry.Get(kv.Key).Symbol + kv.Value));
            AddMessage($"Resources paid! {paid}\n\n{order.DisplayName} added to production queue.");
        }

        private void LaunchMissionButton_Click(object sender, RoutedEventArgs e)
        {
            MessageDialog.Show(this, "Click on the map to select a bomber target.", "Bombing Run");
        }

        private void StartBombingRunButton_Click(object sender, RoutedEventArgs e)
        {
            if (bomberForMission == null || _pendingBombTarget == null) return;

            var targetPos = _pendingBombTarget.Value;

            // ── Warnings ────────────────────────────────────────────────────────
            // Fuel against distance, from the fuel actually in the tanks (Game.BomberMissionFuel).
            // The bomber first, then each escort by itself: a fighter carries far less.
            bool hasTankerChecked = IncludeTankerCheckbox.IsChecked == true;
            Game.MissionFuel bomberFuel = game.BomberMissionFuel(bomberForMission, targetPos, game.CurrentPlayer, hasTankerChecked);
            if (!bomberFuel.Returns)
            {
                string why = bomberFuel.Home == null
                    ? "You have no base or city for it to land at."
                    : $"Reaching the target and getting back to {bomberFuel.Home.GetName()} takes {bomberFuel.RoundsNeeded} rounds of fuel. The bomber has {bomberFuel.Fuel}.";
                if (!MessageDialog.Confirm(this,
                    $"⚠ SUICIDE MISSION\n\n{why}\n\nThe bomber will not come back. Launch anyway?",
                    "Suicide Mission"))
                    return;
            }

            var doomed = new List<string>();
            for (int idx = 0; idx < AvailableEscortsList.Items.Count && idx < _availableEscortUnits.Count; idx++)
            {
                var row = AvailableEscortsList.ItemContainerGenerator.ContainerFromIndex(idx) as ListBoxItem;
                if (row?.IsSelected != true || !(_availableEscortUnits[idx] is AirUnit chosen)) continue;
                Game.MissionFuel escortFuel = game.EscortMissionFuel(chosen, bomberForMission, targetPos, game.CurrentPlayer, hasTankerChecked);
                if (!escortFuel.Returns)
                    doomed.Add($"{chosen.GetName()}: has {escortFuel.Fuel} rounds of fuel, the flight out takes {escortFuel.RoundsNeeded}");
            }
            if (doomed.Count > 0)
            {
                if (!MessageDialog.Confirm(this,
                    "⚠ ESCORTS WILL NOT COME BACK\n\n" + string.Join("\n", doomed)
                    + "\n\nThey run dry before the target and are lost. Deselect them, or include a tanker. Launch anyway?",
                    "Escort Fuel"))
                    return;
            }

            // No-escort warning
            bool noEscorts = AvailableEscortsList.SelectedItems.Count == 0;
            if (noEscorts && _availableEscortUnits.Count > 0)
            {
                if (!MessageDialog.Confirm(this,
                    "⚠ WARNING: You have fighters available but none are assigned as escorts.\n\nThe bomber will fly unprotected. Proceed anyway?",
                    "No Escort"))
                    return;
            }
            else if (noEscorts && _availableEscortUnits.Count == 0)
            {
                if (!MessageDialog.Confirm(this,
                    "⚠ WARNING: No fighter escorts are available. The bomber will be unprotected over the target.\n\nProceed anyway?",
                    "No Escort"))
                    return;
            }
            // ────────────────────────────────────────────────────────────────────

            bomberForMission.TargetPosition = targetPos;
            bomberForMission.CurrentOrders.Type = OrderType.BombingRun;

            var order = new AutomaticOrder(bomberForMission, targetPos, AutomaticOrderType.BombingRun);

            // The hydrogen bomb is loaded, and spent, when the bomber takes off
            if (HydrogenBombCheckbox.IsChecked == true && game.CurrentPlayer.HydrogenBombs > 0)
            {
                order.HydrogenBomb = true;
                game.CurrentPlayer.HydrogenBombs--;
                AddMessage("☢️ Hydrogen bomb loaded. The civic upgrade can be bought again.", MessageType.Warning);
            }

            // Add selected escorts and pull them off the map (Option B).
            // Iterate by container index — Items.IndexOf on display strings returns the
            // first match, so two identically-labeled fighters would select the same
            // unit twice and never dispatch the other.
            for (int idx = 0; idx < AvailableEscortsList.Items.Count && idx < _availableEscortUnits.Count; idx++)
            {
                var container = AvailableEscortsList.ItemContainerGenerator.ContainerFromIndex(idx) as ListBoxItem;
                if (container?.IsSelected != true) continue;

                var escort = _availableEscortUnits[idx] as AirUnit;
                if (escort == null) continue;
                order.Escorts.Add(escort);
                // Remove from map tile — a hangar-based escort sits at (-1,-1),
                // where GetTile returns null, so guard before dereferencing
                game.Map.GetTile(escort.Position)?.Units.Remove(escort);
                game.CancelAutomaticOrders(escort);
                // Also remove from any airport hangar it's sitting in, and mark it
                // airborne so fuel burn applies during the mission
                if (escort.HomeBaseId != -1)
                {
                    var homeStruct = game.CurrentPlayer.Structures
                        .FirstOrDefault(s => s.StructureId == escort.HomeBaseId);
                    if (homeStruct is Base hb) hb.Airport.Remove(escort);
                    else if (homeStruct is City hc) hc.Airport.Remove(escort);
                    escort.HomeBaseId = -1;
                }
                // Flying in formation with the bomber: off-map until the mission resolves,
                // so it can't be selected and duplicated back onto a tile mid-mission
                escort.Position = new TilePosition(-1, -1);
            }

            // Include tanker if selected — also pull it off the map/hangar
            order.HasTanker = hasTankerChecked;
            if (order.HasTanker)
            {
                Unit tanker = FindNearbyTanker(bomberForMission);
                if (tanker != null)
                {
                    order.TankerUnit = tanker;
                    game.Map.GetTile(tanker.Position)?.Units.Remove(tanker);
                    game.CancelAutomaticOrders(tanker);
                    tanker.Position = new TilePosition(-1, -1); // in formation, off-map
                }
            }

            game.AddAutomaticOrder(order);

            string escortInfo = order.Escorts.Count > 0 ? $" with {order.Escorts.Count} escort(s)" : "";
            string tankerInfo = order.HasTanker ? " + tanker" : "";
            AddMessage($"💣 {Chatter.BombingRunQueued($"({targetPos.X},{targetPos.Y})")}", MessageType.Info);
            if (order.Escorts.Count > 0)
                AddMessage($"✈ {Chatter.EscortJoining(order.Escorts.Count)}", MessageType.Info);

            ClearReticle();
            isSelectingBomberTarget = false;
            _pendingBombTarget = null;
            bomberForMission = null;
            MapCanvas.Cursor = Cursors.Arrow;
            BomberMissionPanel.Visibility = Visibility.Collapsed;
            RenderMap();
        }

        private Unit FindNearbyTanker(Bomber bomber)
        {
            for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++)
                {
                    var p = new TilePosition(bomber.Position.X + dx, bomber.Position.Y + dy);
                    if (!game.Map.IsValidPosition(p)) continue;
                    var t = game.Map.GetTile(p).Units
                        .FirstOrDefault(u => u is Tanker && u.OwnerId == bomber.OwnerId);
                    if (t != null) return t;
                }
            return null;
        }

        private void ClearReticle()
        {
            _bombSight?.Clear();
            _bombHoverTile = null;
            _bombHome = null;
        }

        private void CancelBombingRunButton_Click(object sender, RoutedEventArgs e)
        {
            if (!(selectedUnit is Bomber bomber)) return;

            // Find and remove the queued bombing run order
            var orders = game.AutomaticOrdersQueue.ToList();
            var mission = orders.FirstOrDefault(o => o.OrderType == AutomaticOrderType.BombingRun && o.Unit.UnitId == bomber.UnitId);
            if (mission == null) return;

            // Rebuild queue without this order
            game.AutomaticOrdersQueue = new Queue<AutomaticOrder>(orders.Where(o => o != mission));

            // Restore escorts to the map at the bomber's current position
            foreach (var escort in mission.Escorts.Where(u => u.Life > 0))
            {
                escort.Position = bomber.Position;
                game.Map.GetTile(bomber.Position).Units.Add(escort);
            }

            // Restore tanker
            if (mission.TankerUnit != null && mission.TankerUnit.Life > 0)
            {
                mission.TankerUnit.Position = bomber.Position;
                game.Map.GetTile(bomber.Position).Units.Add(mission.TankerUnit);
            }

            // A bomb that was never dropped goes back into store
            if (mission.HydrogenBomb)
            {
                game.CurrentPlayer.HydrogenBombs++;
                AddMessage("☢️ Hydrogen bomb returned to store.", MessageType.Info);
            }

            bomber.CurrentOrders.Type = OrderType.None;
            AddMessage($"📻 {Chatter.BombingRunCancelled()}", MessageType.Warning);

            SelectUnit(bomber);
            RenderMap();
        }

        private void CancelMissionButton_Click(object sender, RoutedEventArgs e)
        {
            ClearReticle();
            isSelectingBomberTarget = false;
            _pendingBombTarget = null;
            bomberForMission = null;
            MapCanvas.Cursor = Cursors.Arrow;
            BomberMissionPanel.Visibility = Visibility.Collapsed;
        }

        private async void EndTurnButton_Click(object sender, RoutedEventArgs e)
        {
            // Not while orders or a move are still animating, and not during an AI turn
            if (game.HasSurrendered || !IsHumanInputAllowed())
                return;

            // Check if any units still have movement points remaining
            List<Unit> unitsWithMovement = game.CurrentPlayer.Units
                .Where(u => u.MovementPoints >= 0.5 &&
                            !u.IsSkippedThisTurn &&
                            !u.IsAsleep &&
                            !(u is Satellite) &&
                            !game.HasPlannedRoute(u))   // already has its orders
                .ToList();

            if (unitsWithMovement.Count > 0)
            {
                string unitWord = unitsWithMovement.Count == 1 ? "unit has" : "units have";
                bool answer = MessageDialog.Confirm(this,
                    $"{unitsWithMovement.Count} {unitWord} movement points remaining. End turn anyway?",
                    "Units Still Have Moves");

                if (!answer)
                    return;
            }

            currentUnitIndex = 0;
            currentStructureIndex = 0;

            game.NextTurn();

            // Update statistics for human player
            Player? humanPlayer = game.Players.FirstOrDefault(p => !p.IsAI);
            if (humanPlayer != null)
            {
                humanPlayer.UpdateStatistics(game.Map);
            }

            // Check for game over
            CheckForGameOver();

            // Display any production messages
            while (game.ProductionMessages.Count > 0)
            {
                string message = game.ProductionMessages.Dequeue();
                AddEngineMessage(message);
            }
            ShowNews();

            AddMessage($"=== Turn {game.TurnNumber} begins ===", MessageType.Success);

            if (!game.CurrentPlayer.IsAI)
            {
                // Process automatic orders at the start of human turn
                await ProcessAutomaticOrdersWithVisuals();
            }

            // Process all AI turns WITHOUT rendering
            while (game.CurrentPlayer.IsAI)
            {
                AIThinkingPanel.Visibility = Visibility.Visible;
                AIStatusText.Text = $"{game.CurrentPlayer.Name} is planning...";
                NextUnitButton.Visibility = Visibility.Collapsed;
                UpdateEndTurnButtonImage();

                UpdateGameInfo();

                await Task.Delay(300);

                // Execute AI turn with message callback
                string aiName = game.CurrentPlayer.Name;
                aiController.ExecuteAITurn(game.CurrentPlayer, (message, type) =>
                {
                    AddMessage(message, type);
                });

                // Show the player what they could see of it
                await ReplayAiMovesAsync(aiController.MovesThisTurn.ToList(), aiName);

                game.NextTurn();

                // Display any production messages from AI turns too
                while (game.ProductionMessages.Count > 0)
                {
                    string message = game.ProductionMessages.Dequeue();
                    AddEngineMessage(message);
                }

                // For AI players, auto-place any unplaced geosync satellites
                if (game.CurrentPlayer.IsAI)
                {
                    List<GeosynchronousSatellite> unplacedGeosync = game.CurrentPlayer.Units
                        .OfType<GeosynchronousSatellite>()
                        .Where(s => s.Position.X == -1 && s.Position.Y == -1)
                        .ToList();

                    foreach (GeosynchronousSatellite satellite in unplacedGeosync)
                    {
                        TilePosition randomPos = new TilePosition(
                            new Random().Next(0, game.Map.Width),
                            new Random().Next(0, game.Map.Height));

                        satellite.Position = randomPos;
                        Tile tile = game.Map.GetTile(randomPos);
                        tile.Units.Add(satellite);
                    }
                }
            }

            // Human is in control again — refresh the income readout immediately so any
            // resource tiles the AI captured from the player are reflected at once, before
            // automatic orders and combat replays are shown (not only at the very end).
            UpdateResourceDisplay();

            // AFTER all AI turns complete, process human automatic orders again
            if (!game.CurrentPlayer.IsAI && game.AutomaticOrdersQueue.Count > 0)
            {
                await ProcessAutomaticOrdersWithVisuals();
            }

            // Animate and process ASAT intercepts
            while (game.PendingASATKills.Count > 0)
            {
                var (asatPos, targetPos, asatOwnerId, targetOwnerId) = game.PendingASATKills.Dequeue();
                RenderMap();
                await AnimateASATKill(asatPos, targetPos, asatOwnerId, targetOwnerId);
            }

            // Show combat replays for any AI attacks against the human player
            while (game.PendingCombatReplays.Count > 0)
            {
                CombatResult pendingCombat = game.PendingCombatReplays.Dequeue();
                if (pendingCombat.Defender == null)
                {
                    // A hit on a structure (AI attack or bombing run): no unit to show in
                    // the combat window, so play it on the map where it landed.
                    if (pendingCombat.DefendingStructure != null)
                    {
                        RenderMap();
                        ShowStructureHit(pendingCombat.DefendingStructure.Position, pendingCombat);
                        await Task.Delay(450);
                    }
                    continue;
                }
                RenderMap();
                CombatWindow combatWindow = new CombatWindow(pendingCombat, game.Players, allowRetreat: false);
                combatWindow.Owner = this;
                combatWindow.ShowDialog();
            }

            // Process completed builds and prompt for names
            ProcessCompletedBuilds();

            AIThinkingPanel.Visibility = Visibility.Collapsed;
            UpdateGameInfo();
            UpdateNextButton();
            UpdateEndTurnButtonImage();
            UpdateResourceDisplay();
            RenderMap();

            // Auto-select the first unit with movement so the player is oriented immediately
            currentUnitIndex = 0;
            NextUnitButton_Click(null, null);

            // A geosync satellite that finished building this round needs a station
            PromptForGeosyncPlacement();
        }
        // Kept as a name for the automatic-order callers. It used to be a second copy of
        // RenderMap that had drifted (it dropped the mine markers and supply lines).
        private void RenderMapFromHumanPerspective() => RenderMap();

        // ───────────────────────── Save and load ─────────────────────────

        // A game is saved between the player's own actions. In the middle of an AI turn, a
        // move animation or a satellite placement the engine holds half-finished work in
        // queues that the save file does not carry.
        private bool IsQuietEnoughToSave(string action)
        {
            if (game == null)
                return false;
            if (!IsHumanInputAllowed() || _aiReplayRunning || isSelectingGeosyncLocation)
            {
                MessageDialog.Show(this, $"Wait until it is your turn and nothing is moving, then {action}.", "Not Now");
                return false;
            }
            return true;
        }

        private void SaveGameButton_Click(object sender, RoutedEventArgs e)
        {
            if (!IsQuietEnoughToSave("save"))
                return;

            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                Title = "Save Game",
                Filter = SaveGame.FileFilter,
                InitialDirectory = SaveGame.SaveFolder,
                FileName = $"{gameSettings.CommanderName} turn {game.TurnNumber}.empire.json",
                AddExtension = false,
                OverwritePrompt = true
            };
            if (dialog.ShowDialog(this) != true)
                return;

            try
            {
                SaveGame.Save(dialog.FileName, game, gameSettings, messageLog.Items, TILE_SIZE);
                AddMessage($"Game saved to {System.IO.Path.GetFileName(dialog.FileName)}.", MessageType.Success);
            }
            catch (Exception ex)
            {
                MessageDialog.Show(this, $"The game could not be saved.\n\n{ex.Message}", "Save Game");
            }
        }

        private void LoadGameButton_Click(object sender, RoutedEventArgs e)
        {
            if (!IsQuietEnoughToSave("load"))
                return;

            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Load Game",
                Filter = SaveGame.FileFilter,
                InitialDirectory = SaveGame.SaveFolder
            };
            if (dialog.ShowDialog(this) != true)
                return;

            // Read the whole file before touching the game in play: a file that cannot be
            // read leaves the current game exactly as it was.
            SaveGame.Loaded loaded;
            try
            {
                loaded = SaveGame.Load(dialog.FileName);
            }
            catch (Exception ex)
            {
                MessageDialog.Show(this, $"That file could not be loaded.\n\n{ex.Message}", "Load Game");
                return;
            }

            InstallLoadedGame(loaded, System.IO.Path.GetFileName(dialog.FileName));
        }

        // Replaces the game in play with a loaded one. The counterpart of InitializeGame
        // for a game that already exists: nothing is generated, everything that pointed at
        // the old game (renderer, AI controller, selection, effects in flight) is replaced.
        internal void InstallLoadedGame(SaveGame.Loaded loaded, string fileName)
        {
            ClearSelection();
            isSelectingGeosyncLocation = false;
            geosyncToPlace = null;

            gameSettings = loaded.Settings;
            game = loaded.Game;
            TILE_SIZE = loaded.TileSize;

            messageLog = new MessageLog();
            foreach (GameMessage message in loaded.Messages)
                messageLog.Items.Add(message);

            mapRenderer = new MapRenderer(game, TILE_SIZE) { ShowGrid = showGrid };
            _effectsLayer?.Children.Clear();
            _slidingUnit = null;
            _slidingVisual = null;
            _hiddenUnits.Clear();
            _oddsPopup = null;
            _oddsTile = new TilePosition(-1, -1);

            // The AI controller keeps nothing between turns that the game does not hold
            aiController = new AIController(game);

            EnableGameControls();
            messageLog.AddMessage($"Game loaded from {fileName}: turn {game.TurnNumber}, map seed {gameSettings.Seed}.", MessageType.Success);
            UpdateMessageLog();

            RenderMap();
            UpdateGameInfo();
            UpdateNextButton();
            UpdateEndTurnButtonImage();
            UpdateResourceDisplay();
            UpdateZoomDisplay();

            // Open on the player's own territory rather than wherever the last game was looking.
            // Deferred: when the game is loaded from the start form the window has not been
            // laid out yet, and the map cannot be scrolled until it has a size.
            Game installed = game;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!ReferenceEquals(game, installed)) return;
                Player human = game.Players[0];
                if (human.Structures.Count > 0)
                    CenterOnPosition(human.Structures[0].Position);
                else if (human.Units.Count > 0)
                    CenterOnPosition(human.Units[0].Position);
            }), System.Windows.Threading.DispatcherPriority.Loaded);
        }

        private void UpdateSubmarineDisplay(Submarine submarine)
        {
            SubmarinePanel.Visibility = Visibility.Visible;

            if (submarine.IsSubmerged)
            {
                string air = submarine.AirLeft <= 1 ? "must surface next round" : $"air for {submarine.AirLeft} more rounds";
                SubmarineStatusText.Text = $"Submerged: hidden from the enemy, {air}. Destroyers within {Game.SonarRange} tiles and anything alongside can still find it.";
                SubmarineStatusText.Foreground = System.Windows.Media.Brushes.Cyan;
            }
            else if (submarine.AirLeft <= 0)
            {
                SubmarineStatusText.Text = "Surfaced: out of air. It can dive again next round.";
                SubmarineStatusText.Foreground = System.Windows.Media.Brushes.Orange;
            }
            else
            {
                SubmarineStatusText.Text = $"Surfaced: visible to the enemy. Can stay under for {submarine.AirLeft} round(s). Attacking brings it up.";
                SubmarineStatusText.Foreground = System.Windows.Media.Brushes.Orange;
            }
            SubmarineStatusText.TextWrapping = TextWrapping.Wrap;
        }

        private void UpdateCarrierDisplay(Carrier carrier)
        {
            CarrierCapacityPanel.Visibility = Visibility.Visible;
            CarrierCapacityLabel.Text = "Aircraft Docked:";

            double capacityPercent = ((double)carrier.DockedAircraft.Count / carrier.Capacity) * 100;
            CarrierCapacityBar.Value = capacityPercent;
            CarrierCapacityText.Text = $"{carrier.DockedAircraft.Count}/{carrier.Capacity}";

            // Color coding
            if (capacityPercent < 80)
                CarrierCapacityBar.Foreground = System.Windows.Media.Brushes.SkyBlue;
            else
                CarrierCapacityBar.Foreground = System.Windows.Media.Brushes.Orange;

            // List docked aircraft
            CarrierContentsList.Items.Clear();
            foreach (AirUnit aircraft in carrier.DockedAircraft)
            {
                CarrierContentsList.Items.Add(MakeUnitRow(aircraft, null));
            }

            UnloadCargoButton.Content = "Launch";
            UnloadAllCargoButton.Visibility = Visibility.Collapsed;
            CargoHintText.Text = carrier.DockedAircraft.Count > 0
                ? "Pick an aircraft and press Launch. It takes off refuelled onto a free tile beside the carrier."
                : "Aircraft land here with the Land command when they are next to the carrier.";
            RefreshCargoButtons();
        }

        private void UpdateTransportDisplay(Transport transport)
        {
            CarrierCapacityPanel.Visibility = Visibility.Visible;
            CarrierCapacityLabel.Text = "Units Embarked:";

            double capacityPercent = ((double)transport.EmbarkedUnits.Count / transport.Capacity) * 100;
            CarrierCapacityBar.Value = capacityPercent;
            CarrierCapacityText.Text = $"{transport.EmbarkedUnits.Count}/{transport.Capacity}";

            // Color coding
            if (capacityPercent < 80)
                CarrierCapacityBar.Foreground = System.Windows.Media.Brushes.ForestGreen;
            else
                CarrierCapacityBar.Foreground = System.Windows.Media.Brushes.Orange;

            // List embarked units
            CarrierContentsList.Items.Clear();
            foreach (LandUnit embarkedUnit in transport.EmbarkedUnits)
            {
                CarrierContentsList.Items.Add(MakeUnitRow(embarkedUnit, null));
            }

            UnloadCargoButton.Content = "Unload";
            UnloadAllCargoButton.Visibility = Visibility.Visible;
            CargoHintText.Text = transport.EmbarkedUnits.Count > 0
                ? "Right-click a land tile beside the transport to put a unit ashore there, or use the buttons. A landed unit cannot move until next turn."
                : "To board: select a land unit next to the transport and right-click the transport.";
            RefreshCargoButtons();
        }

        // ───────── cargo: transports and carriers ─────────

        private void CarrierContentsList_SelectionChanged(object sender, SelectionChangedEventArgs e) => RefreshCargoButtons();

        private void RefreshCargoButtons()
        {
            bool mine = selectedUnit != null && selectedUnit.OwnerId == game.CurrentPlayer.PlayerId && !game.CurrentPlayer.IsAI;
            bool hasCargo = CarrierContentsList.Items.Count > 0;
            UnloadCargoButton.IsEnabled = mine && hasCargo;
            UnloadAllCargoButton.IsEnabled = mine && hasCargo;
        }

        // The passenger picked in the cargo list, or the first aboard when none is picked.
        private LandUnit SelectedPassenger(Transport transport)
        {
            int index = CarrierContentsList.SelectedIndex;
            return index >= 0 && index < transport.LoadedUnits.Count ? transport.LoadedUnits[index] : transport.LoadedUnits[0];
        }

        private void AfterCargoChange(Unit vessel)
        {
            SelectUnit(vessel);
            game.CurrentPlayer.UpdateVision(game.Map);
            game.UpdateSupplyLines();
            UpdateNextButton();
            UpdateResourceDisplay();
            RenderMap();
        }

        private void UnloadCargoButton_Click(object sender, RoutedEventArgs e)
        {
            if (selectedUnit is Transport transport && transport.LoadedUnits.Count > 0)
            {
                LandUnit passenger = SelectedPassenger(transport);
                List<TilePosition> tiles = game.GetUnloadTiles(transport, passenger);
                if (tiles.Count == 0)
                {
                    AddMessage($"No land beside the transport where {passenger.GetName()} can go ashore.", MessageType.Warning);
                    return;
                }
                game.UnloadFromTransport(transport, passenger, tiles[0]);
                AddMessage($"{passenger.GetName()} landed at ({tiles[0].X},{tiles[0].Y}).", MessageType.Movement);
                AfterCargoChange(transport);
            }
            else if (selectedUnit is Carrier carrier && carrier.DockedAircraft.Count > 0)
            {
                int index = CarrierContentsList.SelectedIndex;
                AirUnit aircraft = carrier.DockedAircraft[index >= 0 && index < carrier.DockedAircraft.Count ? index : 0];
                if (!game.LaunchFromCarrier(carrier, aircraft))
                {
                    AddMessage("No free tile beside the carrier to launch onto.", MessageType.Warning);
                    return;
                }
                AddMessage($"{aircraft.GetName()} launched from the Carrier.", MessageType.Movement);
                AfterCargoChange(carrier);
            }
        }

        private void UnloadAllCargoButton_Click(object sender, RoutedEventArgs e)
        {
            if (!(selectedUnit is Transport transport))
                return;

            int landed = 0;
            foreach (LandUnit passenger in transport.LoadedUnits.ToList())
            {
                List<TilePosition> tiles = game.GetUnloadTiles(transport, passenger);
                if (tiles.Count > 0 && game.UnloadFromTransport(transport, passenger, tiles[0]))
                    landed++;
            }

            int left = transport.LoadedUnits.Count;
            AddMessage(landed == 0
                    ? "No land beside the transport to put units ashore."
                    : $"{landed} unit(s) went ashore" + (left > 0 ? $"; {left} still aboard (no room for them)." : "."),
                landed == 0 ? MessageType.Warning : MessageType.Movement);
            if (landed > 0)
                AfterCargoChange(transport);
        }

        private void UpdatePatrolBoatDisplay(PatrolBoat patrolBoat)
        {
            // The same test the engine applies (Tile.GetMovementCost, Game.FightingToughness)
            Tile tile = game.Map.GetTile(patrolBoat.Position);
            if (tile != null && tile.Terrain == TerrainType.Ocean)
            {
                PatrolBoatWarningText.Text = $"Deep water: each tile costs {PatrolBoat.DeepWaterMoveCost} movement and Toughness counts {PatrolBoat.DeepWaterToughness:P0}";
                PatrolBoatWarningText.TextWrapping = TextWrapping.Wrap;
                PatrolBoatWarningText.Visibility = Visibility.Visible;
            }
        }

        private void UpdateArtilleryDisplay(Artillery artillery)
        {
            ArtilleryRangeText.Text = $"🎯 Attack Range: {artillery.AttackRange} tiles";
            ArtilleryRangeText.Visibility = Visibility.Visible;
        }

        // This used to say the gun could only fire near a base, which no rule ever enforced.
        private void UpdateAntiAircraftDisplay(AntiAircraft antiAircraft)
        {
            AntiAircraftProximityText.Text = "Strong against aircraft, attacking or attacked";
            AntiAircraftProximityText.Foreground = System.Windows.Media.Brushes.LimeGreen;
            AntiAircraftProximityText.Visibility = Visibility.Visible;
        }

        private void UpdateSpyDisplay(Spy spy)
        {
            if (spy.IsRevealed)
            {
                SpyStatusText.Text = "⚠ REVEALED! Disguise blown";
                SpyStatusText.Foreground = System.Windows.Media.Brushes.Red;
            }
            else
            {
                SpyStatusText.Text = "✓ Disguise Active (Appears as Army to enemies)";
                SpyStatusText.Foreground = System.Windows.Media.Brushes.LimeGreen;
            }

            SpyStatusText.Visibility = Visibility.Visible;
        }

        // NEW BUTTON HANDLERS - Add these methods:

        private async void ReturnToBaseButton_Click(object sender, RoutedEventArgs e)
        {
            if (selectedUnit is AirUnit airUnit)
            {
                // Cancel any patrol orders
                if (selectedUnit.CurrentOrders.Type == OrderType.Patrol)
                {
                    selectedUnit.CurrentOrders.Type = OrderType.None;
                    selectedUnit.CurrentOrders.PatrolWaypoints.Clear();
                    AddMessage($"{airUnit.GetName()} patrol cancelled", MessageType.Info);
                }

                Structure? nearestBase = airUnit.GetNearestBase(game.Map, game.CurrentPlayer);
                if (nearestBase != null)
                {
                    game.AddAutomaticOrder(airUnit, nearestBase.Position, AutomaticOrderType.ReturnToBase);

                    AddMessage($"{airUnit.GetName()} ordered to return to {nearestBase.GetName()} at ({nearestBase.Position.X}, {nearestBase.Position.Y}).", MessageType.Movement);

                    await ProcessAutomaticOrdersWithVisuals();

                    game.CurrentPlayer.UpdateVision(game.Map);
                    RenderMap();

                    Tile tile = game.Map.GetTile(airUnit.Position);
                    if (!tile.Units.Contains(airUnit))
                    {
                        ClearSelection();
                    }
                    else if (selectedUnit == airUnit)
                    {
                        SelectUnit(airUnit);
                    }

                    UpdateNextButton();
                }
                else
                {
                    AddMessage("No friendly base found!", MessageType.Warning);
                }
            }
        }

       private void ParkVehicleButton_Click(object sender, RoutedEventArgs e)
        {
            if (selectedUnit == null)
                return;

            Tile currentTile = game.Map.GetTile(selectedUnit.Position);
            
            // Check if unit is on a friendly base/city
            if (currentTile.Structure != null && 
                currentTile.Structure.OwnerId == game.CurrentPlayer.PlayerId &&
                (currentTile.Structure is Base || currentTile.Structure is City))
            {
                Structure structure = currentTile.Structure;

                // A parked unit leaves the map — any queued waypoint/auto order must go
                // with it, or it runs next turn against position (-1,-1) and crashes.
                game.CancelAutomaticOrders(selectedUnit);

                // Infantry units (Army, Sapper, Spy) go to barracks
                if (selectedUnit is Army || selectedUnit is Sapper || selectedUnit is Spy)
                {
                    if (structure is Base baseStructure)
                    {
                        if (baseStructure.Barracks.Count >= Base.MAX_BARRACKS_CAPACITY)
                        {
                            AddMessage("Barracks is full!", MessageType.Warning);
                            return;
                        }
                        
                        currentTile.Units.Remove(selectedUnit);
                        selectedUnit.Position = new TilePosition(-1, -1);
                        baseStructure.Barracks.Add(selectedUnit as LandUnit);
                        AddMessage($"{selectedUnit.GetName()} moved to barracks at {structure.GetName()}", MessageType.Success);
                    }
                    else if (structure is City city)
                    {
                        if (city.Barracks.Count >= City.MAX_BARRACKS_CAPACITY)
                        {
                            AddMessage("Barracks is full!", MessageType.Warning);
                            return;
                        }

                        currentTile.Units.Remove(selectedUnit);
                        selectedUnit.Position = new TilePosition(-1, -1);
                        city.Barracks.Add(selectedUnit as LandUnit);
                        AddMessage($"{selectedUnit.GetName()} moved to barracks at {structure.GetName()}", MessageType.Success);
                    }
                }
                // Vehicles (Tank, Artillery, AntiAircraft) go to motor pool
                else if (selectedUnit is Tank || selectedUnit is Artillery || selectedUnit is AntiAircraft)
                {
                    if (structure is Base baseStructure)
                    {
                        currentTile.Units.Remove(selectedUnit);
                        selectedUnit.Position = new TilePosition(-1, -1);
                        baseStructure.MotorPool.Add(selectedUnit);
                        AddMessage($"{selectedUnit.GetName()} parked in motor pool at {structure.GetName()}", MessageType.Success);
                    }
                    else if (structure is City city)
                    {
                        currentTile.Units.Remove(selectedUnit);
                        selectedUnit.Position = new TilePosition(-1, -1);
                        city.MotorPool.Add(selectedUnit);
                        AddMessage($"{selectedUnit.GetName()} parked in motor pool at {structure.GetName()}", MessageType.Success);
                    }
                }

                ClearSelection();
                SelectStructure(structure);
                game.CurrentPlayer.UpdateVision(game.Map);
                RenderMap();
            }
            else
            {
                AddMessage("Must be on a friendly base or city to park unit!", MessageType.Warning);
            }
        }

        private void LandAtBaseButton_Click(object sender, RoutedEventArgs e)
        {
            if (selectedUnit is AirUnit airUnit)
            {
                // Collect all adjacent friendly structures that can receive aircraft (Base, City, Carrier)
                List<Structure> adjacentStructures = new List<Structure>();

                for (int dx = -1; dx <= 1; dx++)
                {
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        if (dx == 0 && dy == 0) continue;
                        TilePosition checkPos = new TilePosition(airUnit.Position.X + dx, airUnit.Position.Y + dy);
                        if (!game.Map.IsValidPosition(checkPos)) continue;
                        Tile t = game.Map.GetTile(checkPos);
                        if (t.Structure != null && t.Structure.OwnerId == game.CurrentPlayer.PlayerId
                            && (t.Structure is Base || t.Structure is City))
                            adjacentStructures.Add(t.Structure);
                    }
                }

                // Try each adjacent structure until one accepts the aircraft
                bool landed = false;
                foreach (var structure in adjacentStructures)
                {
                    int cap = structure is Base ? Base.MAX_AIRPORT_CAPACITY
                            : structure is City  ? City.MAX_AIRPORT_CAPACITY
                            : 0;
                    var airport = structure is Base db ? db.Airport.Cast<AirUnit>().ToList()
                                : structure is City dc ? dc.Airport.Cast<AirUnit>().ToList()
                                : new List<AirUnit>();

                    if (airport.Count >= cap) continue; // full — try next

                    Tile srcTile = game.Map.GetTile(airUnit.Position);
                    srcTile.Units.Remove(airUnit);

                    if (structure is Base landBase)        landBase.Airport.Add(airUnit);
                    else if (structure is City landCity)   landCity.Airport.Add(airUnit);

                    airUnit.HomeBaseId = structure.StructureId;
                    airUnit.Fuel = airUnit.MaxFuel;
                    airUnit.MovementPoints = 0;
                    airUnit.Position = new TilePosition(-1, -1);
                    game.CancelAutomaticOrders(airUnit); // off-map now — stale orders would NRE

                    AddMessage($"{airUnit.GetName()} landed and refueled at {structure.GetName()}", MessageType.Success);
                    ClearSelection();
                    SelectStructure(structure);
                    game.CurrentPlayer.UpdateVision(game.Map);
                    RenderMap();
                    landed = true;
                    break;
                }

                // Now try adjacent Carriers
                if (!landed)
                {
                    for (int dx = -1; dx <= 1 && !landed; dx++)
                    {
                        for (int dy = -1; dy <= 1 && !landed; dy++)
                        {
                            if (dx == 0 && dy == 0) continue;
                            TilePosition checkPos = new TilePosition(airUnit.Position.X + dx, airUnit.Position.Y + dy);
                            if (!game.Map.IsValidPosition(checkPos)) continue;
                            Tile t = game.Map.GetTile(checkPos);
                            var carrier = t.Units.OfType<Carrier>()
                                .FirstOrDefault(c => c.OwnerId == game.CurrentPlayer.PlayerId
                                                  && c.DockedAircraft.Count < Carrier.MAX_CAPACITY);
                            if (carrier == null) continue;

                            Tile srcTile = game.Map.GetTile(airUnit.Position);
                            srcTile.Units.Remove(airUnit);
                            carrier.DockedAircraft.Add(airUnit);
                            airUnit.HomeBaseId = -2; // -2 = on carrier
                            airUnit.CarriedBy = carrier;
                            airUnit.Fuel = airUnit.MaxFuel;
                            airUnit.MovementPoints = 0;
                            airUnit.Position = new TilePosition(-1, -1);
                            game.CancelAutomaticOrders(airUnit);

                            AddMessage($"{airUnit.GetName()} landed on Carrier.", MessageType.Success);
                            ClearSelection();
                            SelectUnit(carrier);
                            game.CurrentPlayer.UpdateVision(game.Map);
                            RenderMap();
                            landed = true;
                        }
                    }
                }

                if (!landed)
                    AddMessage("No adjacent friendly base, city, or carrier with space!", MessageType.Warning);
            }
        }
        private void ToggleSubmergeButton_Click(object sender, RoutedEventArgs e)
        {
            if (selectedUnit is Submarine submarine && IsHumanInputAllowed())
            {
                if (submarine.IsSubmerged)
                {
                    game.Surface(submarine);
                    AddMessage($"Submarine surfaced at ({submarine.Position.X},{submarine.Position.Y}). Air for {submarine.AirLeft} more round(s) if it dives again this round.", MessageType.Info);
                }
                else if (game.Submerge(submarine, out string reason))
                {
                    AddMessage($"Submarine submerged at ({submarine.Position.X},{submarine.Position.Y}): hidden from the enemy, air for {submarine.AirLeft} round(s).", MessageType.Info);
                }
                else
                {
                    AddMessage(reason, MessageType.Warning);
                }
                UpdateSubmarineDisplay(submarine);
                RenderMap();
            }
        }

        private void SurrenderButton_Click(object sender, RoutedEventArgs e)
        {
            // Confirm surrender
            bool result = MessageDialog.Confirm(this,
                "Are you sure you want to surrender?\n\n" +
                "This will reveal the entire map showing all units and structures.\n" +
                "You will no longer be able to issue commands.",
                "Surrender?");

            if (result)
            {
                // Reveal the entire map
                game.RevealEntireMap();

                // Update the display
                RenderMap();

                // Disable game controls
                DisableGameControls();

                // Show surrender message
                MessageDialog.Show(this,
                    "You have surrendered.\n\n" +
                    "The entire map is now visible.\n" +
                    "Red units belong to your opponents.\n\n" +
                    "Press New Game to play again.",
                    "Surrendered");
            }
        }

        private void DisableGameControls()
        {
            // Disable unit commands
            if (CircularPatrolButton != null) CircularPatrolButton.IsEnabled = false;
            if (CircularSkipButton != null) CircularSkipButton.IsEnabled = false;
            if (CircularSleepButton != null) CircularSleepButton.IsEnabled = false;
            if (CircularSentryButton != null) CircularSentryButton.IsEnabled = false;
            if (CircularWakeUpButton != null) CircularWakeUpButton.IsEnabled = false;

            // Disable structure commands
            if (BuildUnitButton != null) BuildUnitButton.IsEnabled = false;
            if (TakeOffButton != null) TakeOffButton.IsEnabled = false;
            if (CircularLandButton != null) CircularLandButton.IsEnabled = false;
            if (CircularRTBButton != null) CircularRTBButton.IsEnabled = false;
            if (CircularBombButton != null) CircularBombButton.IsEnabled = false;
            if (RepairAircraftButton != null) RepairAircraftButton.IsEnabled = false;
            if (LaunchShipButton != null) LaunchShipButton.IsEnabled = false;
            if (RepairShipButton != null) RepairShipButton.IsEnabled = false;
            if (DeployMotorButton != null) DeployMotorButton.IsEnabled = false;
            if (DeployArmyButton != null) DeployArmyButton.IsEnabled = false;
            if (CircularSubmergeButton != null) CircularSubmergeButton.IsEnabled = false;

            // Disable game flow buttons
            EndTurnButton.IsEnabled = false;
            NextUnitButton.IsEnabled = false;
            SurrenderButton.IsEnabled = false;

            // Clear selection
            ClearSelection();

            // Show New Game button if it exists
            if (NewGameButton != null)
            {
                NewGameButton.Visibility = Visibility.Visible;
            }
        }

        private void EnableGameControls()
        {
            // Re-enable unit commands
            if (CircularPatrolButton != null) CircularPatrolButton.IsEnabled = true;
            if (CircularSkipButton != null) CircularSkipButton.IsEnabled = true;
            if (CircularSleepButton != null) CircularSleepButton.IsEnabled = true;
            if (CircularSentryButton != null) CircularSentryButton.IsEnabled = true;
            // These four are disabled by DisableGameControls and nothing else ever turns
            // them back on (the other structure buttons are re-evaluated on selection),
            // so a new game after a surrender had no Land, RTB, Submerge or Wake Up.
            if (CircularWakeUpButton != null) CircularWakeUpButton.IsEnabled = true;
            if (CircularLandButton != null) CircularLandButton.IsEnabled = true;
            if (CircularRTBButton != null) CircularRTBButton.IsEnabled = true;
            if (CircularSubmergeButton != null) CircularSubmergeButton.IsEnabled = true;

            // Re-enable structure commands
            if (BuildUnitButton != null) BuildUnitButton.IsEnabled = true;

            // Re-enable game flow buttons
            EndTurnButton.IsEnabled = true;
            NextUnitButton.IsEnabled = true;
            SurrenderButton.IsEnabled = true;

            // Hide New Game button
            if (NewGameButton != null)
            {
                NewGameButton.Visibility = Visibility.Collapsed;
            }
        }

        private void NewGameButton_Click(object sender, RoutedEventArgs e)
        {
            LaunchNewGame();
        }

        private void GameInfoButton_Click(object sender, RoutedEventArgs e)
        {
            GameInfoWindow.Show(this);
        }

        private void ExitGameButton_Click(object sender, RoutedEventArgs e)
        {
            _suppressExitConfirmation = false; // allow the normal OnClosing confirm
            Close();
        }

        private void LaunchNewGame()
        {
            StartGameForm startForm = new StartGameForm();
            if (startForm.ShowDialog() == true)
            {
                StartFrom(startForm);
                EnableGameControls();
            }
        }

        // The start form ends one of two ways: settings for a new game, or a saved game to
        // carry on with.
        private void StartFrom(StartGameForm startForm)
        {
            if (startForm.LoadedGame != null)
            {
                InstallLoadedGame(startForm.LoadedGame, startForm.LoadedFileName);
                return;
            }
            gameSettings = startForm.Settings;
            InitializeGame();
        }
        private void UpdateEndTurnButtonImage()
        {
            if (endTurnImage != null)
            {
                if (game.CurrentPlayer.IsAI)
                {
                    endTurnImage.Source = new BitmapImage(new Uri("/Resources/unavailable.png", UriKind.Relative));
                    EndTurnButton.IsEnabled = false;
                    EndTurnButton.Opacity = 0.5;
                }
                else
                {
                    endTurnImage.Source = new BitmapImage(new Uri("/Resources/fast-forward.png", UriKind.Relative));
                    EndTurnButton.IsEnabled = true;
                    EndTurnButton.Opacity = 1.0;
                }
            }
        }
        private void UpdateResourceDisplay()
        {
            Player player = game.CurrentPlayer;
            var income = player.GetResourceIncome(game.Map);
            Upkeep.Report upkeep = Upkeep.Assess(player);

            // Rebuild one chip per registry currency, so adding a resource shows up automatically.
            ResourcePanel.Children.Clear();
            foreach (var rt in ResourceRegistry.Currencies)
            {
                var def = ResourceRegistry.Get(rt);
                var chip = new StackPanel { Orientation = Orientation.Horizontal };

                var icon = new Image { Width = 20, Height = 20, Margin = new Thickness(0, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center };
                try { icon.Source = new BitmapImage(new Uri(def.IconPath, UriKind.Relative)); } catch { }
                chip.Children.Add(icon);

                chip.Children.Add(new TextBlock
                {
                    Text = player.GetResource(rt).ToString(),
                    FontSize = 14,
                    FontWeight = FontWeights.Bold,
                    Foreground = (System.Windows.Media.Brush)new System.Windows.Media.BrushConverter().ConvertFromString(def.ColorHex),
                    Margin = new Thickness(0, 0, 3, 0),
                    VerticalAlignment = VerticalAlignment.Center
                });

                double inc = income.TryGetValue(rt, out var v) ? v : 0;
                string incText = inc > 0
                    ? (inc == Math.Floor(inc) ? $"(+{(int)inc})" : $"(+{inc:0.##})")
                    : "(+0)";

                // What the units no structure keeps take each turn (Upkeep), beside the income
                double cost = upkeep.Of(rt);
                bool losing = cost > inc;
                if (cost > 0)
                    incText = incText.TrimEnd(')') + $" \u2212{cost:0.##})";
                string tip = cost > 0
                    ? $"{def.DisplayName}: {player.GetResource(rt)} in store, +{inc:0.##} income and \u2212{cost:0.##} upkeep a turn"
                      + (losing ? $". At this rate it runs out in about {(int)Math.Ceiling(player.GetResource(rt) / (cost - inc))} turns." : "")
                    : $"{def.DisplayName}: stockpile and income per turn";
                chip.Children.Add(new TextBlock
                {
                    Text = incText,
                    FontSize = 12,
                    Foreground = losing ? System.Windows.Media.Brushes.Salmon : System.Windows.Media.Brushes.LightGreen,
                    VerticalAlignment = VerticalAlignment.Center
                });

                ResourcePanel.Children.Add(new Border
                {
                    Child = chip,
                    CornerRadius = new CornerRadius(13),
                    Padding = new Thickness(10, 3, 12, 3),
                    Margin = new Thickness(0, 0, 8, 0),
                    Background = (System.Windows.Media.Brush)FindResource("SurfaceAltBrush"),
                    BorderBrush = (System.Windows.Media.Brush)FindResource("BorderStrongBrush"),
                    BorderThickness = new Thickness(1),
                    ToolTip = tip,
                    VerticalAlignment = VerticalAlignment.Center
                });
            }
        }

        // True while automatic orders are animating. Map clicks are ignored meanwhile:
        // a second right-click used to start a second movement loop on the same unit,
        // and a click during the AI's turn treated the human's own units as enemies.
        private bool _autoOrdersRunning = false;

        private bool _unitMoveAnimating = false;

        private bool IsHumanInputAllowed() => !game.CurrentPlayer.IsAI && !_autoOrdersRunning && !_unitMoveAnimating;

        // One guard for the whole right-hand panel (unit and structure commands, Build,
        // civic upgrades, End Turn). Its buttons act on game.CurrentPlayer, so a click
        // during an AI's turn charged the AI, and End Turn during an animation dropped
        // the orders still waiting to run. Swallow the input instead of guarding each
        // handler. The mouse wheel still scrolls the panel.
        private void SidePanel_PreviewMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (!IsHumanInputAllowed())
                e.Handled = true;
        }

        private void SidePanel_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            // Space and Enter press whichever button has keyboard focus
            if ((e.Key == Key.Space || e.Key == Key.Enter) && !IsHumanInputAllowed())
                e.Handled = true;
        }

        private async Task ProcessAutomaticOrdersWithVisuals()
        {
            if (game.AutomaticOrdersQueue.Count == 0)
                return;

            if (_autoOrdersRunning)
                return; // re-entrant call from a click mid-animation — the running loop owns the queue

            _autoOrdersRunning = true;
            try
            {
                await ProcessAutomaticOrdersCore();
            }
            finally
            {
                _autoOrdersRunning = false;
            }
        }

        private async Task ProcessAutomaticOrdersCore()
        {
            List<AutomaticOrder> ordersToProcess = game.AutomaticOrdersQueue.ToList();
            game.AutomaticOrdersQueue.Clear();

            List<Unit> enemiesSpottedUnits = new List<Unit>();

            foreach (AutomaticOrder order in ordersToProcess)
            {
                // Skip if unit is dead or belongs to a different player
                if (order.Unit.Life <= 0 || order.Unit.OwnerId != game.CurrentPlayer.PlayerId)
                {
                    // A bomber shot down mid-mission must not take its escorts and tanker
                    // with it into limbo — bring them home before dropping the order
                    if (order.Unit.Life <= 0 && order.OrderType == AutomaticOrderType.BombingRun)
                    {
                        var missionOwner = game.Players.FirstOrDefault(p => p.PlayerId == order.Unit.OwnerId);
                        if (missionOwner != null)
                            game.ReturnMissionAircraft(order, missionOwner, order.Destination);
                    }
                    continue;
                }

                // Process the order with visual updates. The engine moves the unit one tile,
                // then calls back; each callback slides the unit from where it was to where
                // it now is. AnimationDelay still sets the total time per step.
                TilePosition slideFrom = order.Unit.Position;
                (bool shouldContinue, bool enemySpotted) = await game.ProcessAutomaticOrder(
                    order,
                    (unit) =>
                    {
                        // Update vision callback
                        game.CurrentPlayer.UpdateVision(game.Map);
                    },
                    async () =>
                    {
                        TilePosition slideTo = order.Unit.Position;
                        int slide = Math.Min(SlideMilliseconds + 50, gameSettings.AnimationDelay);
                        await SlideUnitAsync(order.Unit, slideFrom, slideTo, slide);
                        slideFrom = slideTo;

                        int pause = gameSettings.AnimationDelay - slide;
                        if (pause > 0)
                            await Task.Delay(pause);
                    }
                );

                // Hand the unit back to the map before the next order starts
                EndSlide();
                RenderMapFromHumanPerspective();


                if (enemySpotted)
                {
                    // Enemy spotted - cancel automatic movement
                    enemiesSpottedUnits.Add(order.Unit);
                }
                else if (shouldContinue)
                {
                    // Re-enqueue if not complete and no enemies spotted
                    game.AutomaticOrdersQueue.Enqueue(order);
                }
            }

            // Anything the orders had to say (an aircraft turning back for fuel)
            while (game.ProductionMessages.Count > 0)
                AddEngineMessage(game.ProductionMessages.Dequeue());
            ShowNews();

            // An aircraft that just landed by order is now in a hangar, off-map — don't
            // leave it selected, or the unit panel's commands act on a unit with no tile.
            if (selectedUnit != null && selectedUnit.Position.X < 0)
                ClearSelection();

            // Final render after all movements
            RenderMapFromHumanPerspective();

            // Show alert if any units spotted enemies
            if (enemiesSpottedUnits.Count > 0)
            {
                string unitNames = string.Join(", ", enemiesSpottedUnits.Select(u => u.GetName()));
                MessageDialog.Warn(this,
                    $"⚠ ENEMY SPOTTED!\n\n{unitNames} detected enemy forces and halted automatic movement.\n\nThe unit(s) are now under your control.",
                    "Enemy Contact");

                // Select the first unit that spotted an enemy
                if (enemiesSpottedUnits.Count > 0)
                {
                    SelectUnit(enemiesSpottedUnits[0]);
                    CenterOnPosition(enemiesSpottedUnits[0].Position);
                }
            }
        }


        private void AddMessage(string message, MessageType type = MessageType.Info)
        {
            messageLog.AddMessage(message, type);

            // Update the UI display
            UpdateMessageLog();
        }

        // A message queued by the engine (Game.ProductionMessages). These carry no type, so
        // the log works it out from the message's leading emoji instead of showing a death
        // or a warning in the same green as "unit completed".
        private void AddEngineMessage(string message)
        {
            messageLog.AddMessage(message, MessageType.Production, inferType: true);
            UpdateMessageLog();
        }

        private void UpdateMessageLog()
        {
            // The view is bound to the log's own collection, once per game. It used to be
            // handed a fresh copy of up to 1000 messages on every single message.
            if (!ReferenceEquals(MessageLogItems.ItemsSource, messageLog.Items))
            {
                MessageLogItems.ItemsSource = messageLog.Items;
                MessageLogItems.FontSize = messageLogFontSize;
            }
            MessageCountText.Text = $"[{messageLog.Items.Count}]";

            // Auto-scroll to bottom
            MessageScrollViewer.ScrollToEnd();
        }

        private void ZoomInButton_Click(object sender, RoutedEventArgs e)
        {
            ZoomIn();
            UpdateZoomDisplay();
        }

        private void ZoomOutButton_Click(object sender, RoutedEventArgs e)
        {
            ZoomOut();
            UpdateZoomDisplay();
        }

        private void UpdateZoomDisplay()
        {
            ZoomLevelText.Text = $"{TILE_SIZE}x{TILE_SIZE}";
        }

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            // Skip the rest of an AI movement replay
            if (_aiReplayRunning && (e.Key == Key.Space || e.Key == Key.Escape))
            {
                _skipAiReplay = true;
                e.Handled = true;
                return;
            }

            // While a bombing target is being chosen, Enter launches and Esc cancels. Enter is
            // taken here even with no target yet, or it would end the turn.
            if (isSelectingBomberTarget && !IsTypingTarget(Keyboard.FocusedElement) && (e.Key == Key.Enter || e.Key == Key.Escape))
            {
                if (e.Key == Key.Escape)
                    CancelMissionButton_Click(this, new RoutedEventArgs());
                else if (StartBombingRunButton.IsEnabled)
                    StartBombingRunButton_Click(this, new RoutedEventArgs());
                e.Handled = true;
                return;
            }

            // Space is Next Unit wherever the focus is. Handled here, on the way down, because
            // a focused button would otherwise take Space as a click on itself - which is why
            // the "(Space)" on the Next Unit button only ever worked when that button had focus.
            if (e.Key == Key.Space && !IsTypingTarget(Keyboard.FocusedElement) && game != null)
            {
                if (IsHumanInputAllowed() && !game.HasSurrendered)
                    Press(NextUnitButton);
                e.Handled = true;
                return;
            }

#if DEBUG
            if (e.Key == Key.D && e.KeyboardDevice.Modifiers == ModifierKeys.Control)
            {
                DebugConsolePanel.Visibility = Visibility.Visible;
                DebugCommandInput.Text = string.Empty;
                DebugResultText.Text = "add <unit> to <x>,<y>  |  Esc to close";
                DebugCommandInput.Focus();
                e.Handled = true;
            }
#endif
        }

        private void Window_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.OemPlus || e.Key == Key.Add)
            {
                ZoomIn();
            }
            else if (e.Key == Key.OemMinus || e.Key == Key.Subtract)
            {
                ZoomOut();
            }
            else if (HandleCommandKey(e.Key)) e.Handled = true;
            // Arrow keys scroll the map three tiles at a time
            else if (e.Key == Key.Left) { ScrollMapByTiles(-3, 0); e.Handled = true; }
            else if (e.Key == Key.Right) { ScrollMapByTiles(3, 0); e.Handled = true; }
            else if (e.Key == Key.Up) { ScrollMapByTiles(0, -3); e.Handled = true; }
            else if (e.Key == Key.Down) { ScrollMapByTiles(0, 3); e.Handled = true; }
        }

        private void ZoomIn() => SetZoom(TILE_SIZE + 8);

        // ───────── keyboard shortcuts ─────────
        // A shortcut presses the button it stands for, and only when that button is on
        // screen and enabled. So a key can never do something the mouse could not do at that
        // moment, and each command keeps its one implementation: the button's Click handler.

        private (Key Key, Button Button, string What)[] UnitCommandKeys() => new[]
        {
            (Key.K, CircularSkipButton, "Skip this unit for the turn"),
            (Key.Z, CircularSleepButton, "Sleep"),
            (Key.W, CircularWakeUpButton, "Wake up"),
            (Key.S, CircularSentryButton, "Sentry"),
            (Key.P, CircularPatrolButton, "Patrol"),
            (Key.L, CircularLandButton, "Land"),
            (Key.R, CircularRTBButton, "Return to base"),
            (Key.B, CircularBombButton, "Bombing run"),
            (Key.U, CircularSubmergeButton, "Submerge or surface"),
            (Key.V, CircularParkButton, "Park in the structure"),
            (Key.X, CancelRouteButton, "Cancel the planned route"),
        };

        private static bool IsTypingTarget(IInputElement focused) =>
            focused is System.Windows.Controls.Primitives.TextBoxBase || focused is ComboBox || focused is ComboBoxItem;

        private static bool Press(Button button)
        {
            if (button == null || !button.IsVisible || !button.IsEnabled)
                return false;
            button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            return true;
        }

        private bool HandleCommandKey(Key key)
        {
            if (game == null || IsTypingTarget(Keyboard.FocusedElement)) return false;
            if ((Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Alt)) != 0) return false;

            // Always available: looking around and help
            switch (key)
            {
                case Key.F1: ShowShortcutHelp(); return true;
                case Key.G: return Press(ToggleGridButton);
                case Key.M: return Press(ToggleMinimapButton);
                case Key.C:
                    if (selectedUnit != null && selectedUnit.Position.X >= 0) { CenterOnPosition(selectedUnit.Position); return true; }
                    if (selectedStructure != null) { CenterOnPosition(selectedStructure.Position); return true; }
                    return false;
            }

            // Orders: only on the player's turn, and not while something is animating
            if (!IsHumanInputAllowed() || game.HasSurrendered) return false;

            if (key == Key.Enter) return Press(EndTurnButton);
            foreach (var (shortcut, button, _) in UnitCommandKeys())
                if (shortcut == key) return Press(button);
            return false;
        }

        // Each command button says which key presses it
        private void ApplyShortcutTooltips()
        {
            foreach (var (key, button, what) in UnitCommandKeys())
                button.ToolTip = $"{(button.ToolTip as string ?? what)}  ({key})";

            NextUnitButton.ToolTip = "Select the next unit that can still move  (Space)";
            EndTurnButton.ToolTip = "End turn  (Enter)";
            ToggleGridButton.ToolTip = "Show or hide the tile grid  (G)";
            ToggleMinimapButton.ToolTip = "Show or hide the minimap  (M)";
        }

        private void ShowShortcutHelp()
        {
            var lines = new System.Text.StringBuilder();
            lines.AppendLine("Space	Next unit");
            lines.AppendLine("Enter	End turn");
            foreach (var (key, _, what) in UnitCommandKeys())
                lines.AppendLine($"{key}	{what}");
            lines.AppendLine();
            lines.AppendLine("C	Centre on the selection");
            lines.AppendLine("G	Grid on or off");
            lines.AppendLine("M	Minimap on or off");
            lines.AppendLine("+  -	Zoom (or the mouse wheel)");
            lines.AppendLine("Arrows	Scroll the map");
            lines.AppendLine("Middle drag	Pan the map");
            lines.AppendLine("F1	This list");
            lines.AppendLine();
            lines.Append("A key works only when its button is showing and enabled.");
            MessageDialog.Show(this, lines.ToString(), "Keyboard shortcuts");
        }

        private void DebugCommandInput_KeyDown(object sender, KeyEventArgs e)
        {
#if DEBUG
            if (e.Key == Key.Enter)
            {
                string result = ExecuteDebugCommand(DebugCommandInput.Text.Trim());
                DebugResultText.Text = result;
                DebugCommandInput.Text = string.Empty;
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                DebugConsolePanel.Visibility = Visibility.Collapsed;
                e.Handled = true;
            }
#endif
        }

#if DEBUG
        private string ExecuteDebugCommand(string input)
        {
            if (string.IsNullOrWhiteSpace(input)) return "No command entered.";

            // Parse: launch satellite <type> from <x>,<y>
            var satMatch = System.Text.RegularExpressions.Regex.Match(
                input, @"^launch\s+satellite\s+(\w+)\s+from\s+(\d+)\s*,\s*(\d+)$",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (satMatch.Success)
                return ExecuteDebugLaunchSatellite(satMatch.Groups[1].Value,
                    int.Parse(satMatch.Groups[2].Value), int.Parse(satMatch.Groups[3].Value));

            // Parse: add <unit> to <x>,<y>
            var match = System.Text.RegularExpressions.Regex.Match(
                input, @"^add\s+(\w+)\s+to\s+(\d+)\s*,\s*(\d+)$",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);

            if (!match.Success)
                return "❌ Unknown command. Try: add fighter to 4,8  |  launch satellite polar from 4,8";

            string unitName = match.Groups[1].Value;
            int x = int.Parse(match.Groups[2].Value);
            int y = int.Parse(match.Groups[3].Value);

            var unitTypeMap = new Dictionary<string, Type>(StringComparer.OrdinalIgnoreCase)
            {
                { "army",         typeof(Army) },
                { "tank",         typeof(Tank) },
                { "artillery",    typeof(Artillery) },
                { "antiaircraft", typeof(AntiAircraft) },
                { "aa",           typeof(AntiAircraft) },
                { "spy",          typeof(Spy) },
                { "sapper",       typeof(Sapper) },
                { "miner",        typeof(Miner) },
                { "fighter",      typeof(Fighter) },
                { "bomber",       typeof(Bomber) },
                { "tanker",       typeof(Tanker) },
                { "carrier",      typeof(Carrier) },
                { "battleship",   typeof(Battleship) },
                { "destroyer",    typeof(Destroyer) },
                { "submarine",    typeof(Submarine) },
                { "sub",          typeof(Submarine) },
                { "patrolboat",   typeof(PatrolBoat) },
                { "patrol",       typeof(PatrolBoat) },
                { "transport",    typeof(Transport) },
                { "asat",         typeof(ASATSatellite) },
            };

            if (!unitTypeMap.TryGetValue(unitName, out Type unitType))
                return $"❌ Unknown unit '{unitName}'. Valid: army, tank, artillery, aa, spy, sapper, fighter, bomber, tanker, carrier, battleship, destroyer, sub, patrolboat, transport, asat";

            var pos = new TilePosition(x, y);
            if (!game.Map.IsValidPosition(pos))
                return $"❌ ({x},{y}) is out of map bounds.";

            Player human = game.Players[0];
            Tile tile = game.Map.GetTile(pos);

            // Create unit via Game so it gets a proper ID and upgrades applied
            var unit = (Unit)Activator.CreateInstance(unitType);
            unit.UnitId = game.NextUnitId();
            unit.Position = pos;
            unit.OwnerId = human.PlayerId;
            game.ApplyMilitaryUpgrades(unit, human.PlayerId);

            human.Units.Add(unit);

            Structure structure = tile.Structure;
            string placement;

            if (structure != null && structure.OwnerId == human.PlayerId)
            {
                if (unit is AirUnit airUnit)
                {
                    if (structure is Base baseS) { baseS.Airport.Add(airUnit); placement = $"{structure.GetName()} airport"; }
                    else if (structure is City cityS) { cityS.Airport.Add(airUnit); placement = $"{structure.GetName()} airport"; }
                    else { tile.Units.Add(unit); placement = "map tile (no airport)"; }
                }
                else if (unit is SeaUnit seaUnit)
                {
                    if (structure is Base baseS && baseS.HasShipyard) { baseS.Shipyard.Add(seaUnit); placement = $"{structure.GetName()} shipyard"; }
                    else { tile.Units.Add(unit); placement = "map tile (no shipyard)"; }
                }
                else if (unit is Tank || unit is Artillery || unit is AntiAircraft)
                {
                    if (structure is Base baseS) { baseS.MotorPool.Add(unit); placement = $"{structure.GetName()} motor pool"; }
                    else if (structure is City cityS) { cityS.MotorPool.Add(unit); placement = $"{structure.GetName()} motor pool"; }
                    else { tile.Units.Add(unit); placement = "map tile"; }
                }
                else if (unit is LandUnit landUnit)
                {
                    if (structure is Base baseS) { baseS.Barracks.Add(landUnit); placement = $"{structure.GetName()} barracks"; }
                    else if (structure is City cityS) { cityS.Barracks.Add(landUnit); placement = $"{structure.GetName()} barracks"; }
                    else { tile.Units.Add(unit); placement = "map tile"; }
                }
                else { tile.Units.Add(unit); placement = "map tile"; }
            }
            else
            {
                tile.Units.Add(unit);
                tile.OwnerId = human.PlayerId;
                placement = "map tile";
            }

            human.UpdateVision(game.Map);
            RenderMap();
            return $"✅ {unitType.Name} added at ({x},{y}) → {placement}";
        }

        private string ExecuteDebugLaunchSatellite(string typeName, int x, int y)
        {
            var pos = new TilePosition(x, y);
            if (!game.Map.IsValidPosition(pos))
                return $"❌ ({x},{y}) is out of map bounds.";

            Tile tile = game.Map.GetTile(pos);
            if (tile.Structure is not City)
                return $"❌ ({x},{y}) must be a city to launch a satellite.";

            var orbitMap = new Dictionary<string, OrbitType>(StringComparer.OrdinalIgnoreCase)
            {
                { "asat",         OrbitType.Polar },
                { "polar",        OrbitType.Polar },
                { "horizontal",   OrbitType.Horizontal },
                { "vertical",     OrbitType.Vertical },
                { "rightdiagonal",OrbitType.RightDiagonal },
                { "right",        OrbitType.RightDiagonal },
                { "leftdiagonal", OrbitType.LeftDiagonal },
                { "left",         OrbitType.LeftDiagonal },
                { "orbiting",     OrbitType.Polar },
                { "geosync",      OrbitType.Geosynchronous },
                { "geo",          OrbitType.Geosynchronous },
            };

            if (!orbitMap.TryGetValue(typeName, out OrbitType orbitType))
                return $"❌ Unknown satellite type '{typeName}'. Valid: asat, polar, horizontal, vertical, right, left, geosync";

            Player human = game.Players[0];
            int newId = game.NextUnitId();

            if (typeName.Equals("asat", StringComparison.OrdinalIgnoreCase))
            {
                var sat = new ASATSatellite { UnitId = newId, OwnerId = human.PlayerId };
                game.ApplyMilitaryUpgrades(sat, human.PlayerId);
                var adjacent = game.FindAdjacentEmptyTile(pos);
                if (adjacent.X == -1) return "❌ No adjacent empty tile found near that city.";
                sat.Position = adjacent;
                game.Map.GetTile(adjacent).Units.Add(sat);
                human.Units.Add(sat);
                human.UpdateVision(game.Map);
                RenderMap();
                return $"✅ ASATSatellite launched from ({x},{y}) → placed at ({adjacent.X},{adjacent.Y})";
            }
            else if (orbitType == OrbitType.Geosynchronous)
            {
                var sat = new GeosynchronousSatellite { UnitId = newId, OwnerId = human.PlayerId };
                game.ApplyMilitaryUpgrades(sat, human.PlayerId);
                // Find adjacent empty tile to place it
                var adjacent = game.FindAdjacentEmptyTile(pos);
                if (adjacent.X == -1) return "❌ No adjacent empty tile found near that city.";
                sat.Position = adjacent;
                game.Map.GetTile(adjacent).Units.Add(sat);
                human.Units.Add(sat);
                human.UpdateVision(game.Map);
                RenderMap();
                return $"✅ GeosynchronousSatellite launched from ({x},{y}) → placed at ({adjacent.X},{adjacent.Y})";
            }
            else
            {
                if (!human.CanDeployOrbitingSatellite(orbitType))
                    return $"❌ A {orbitType} orbit satellite is already deployed.";

                var sat = new OrbitingSatellite { UnitId = newId, OwnerId = human.PlayerId, Orbit = orbitType };
                game.ApplyMilitaryUpgrades(sat, human.PlayerId);
                var adjacent = game.FindAdjacentEmptyTile(pos);
                if (adjacent.X == -1) return "❌ No adjacent empty tile found near that city.";
                sat.Position = adjacent;
                game.Map.GetTile(adjacent).Units.Add(sat);
                human.Units.Add(sat);
                human.RegisterOrbitingSatellite(orbitType);
                human.UpdateVision(game.Map);
                RenderMap();
                AddMessage($"🛰️ {Chatter.SatelliteLaunched($"{orbitType} Satellite")}", MessageType.Success);
                return $"✅ OrbitingSatellite ({orbitType}) launched from ({x},{y}) → placed at ({adjacent.X},{adjacent.Y})";
            }
        }

#endif

        private async Task AnimateASATKill(TilePosition asatPos, TilePosition targetPos, int asatOwnerId, int targetOwnerId)
        {
            double ax = asatPos.X * TILE_SIZE + TILE_SIZE / 2.0;
            double ay = asatPos.Y * TILE_SIZE + TILE_SIZE / 2.0;
            double tx = targetPos.X * TILE_SIZE + TILE_SIZE / 2.0;
            double ty = targetPos.Y * TILE_SIZE + TILE_SIZE / 2.0;

            var trail = new System.Windows.Shapes.Line
            {
                X1 = ax,
                Y1 = ay,
                X2 = tx,
                Y2 = ty,
                Stroke = System.Windows.Media.Brushes.White,
                StrokeThickness = 2,
                StrokeDashArray = new System.Windows.Media.DoubleCollection { 4, 2 },
                Opacity = 1.0
            };
            EffectsLayer.Children.Add(trail);
            await Task.Delay(400);

            var trailFade = new System.Windows.Media.Animation.DoubleAnimation(1.0, 0.0, TimeSpan.FromMilliseconds(400));
            trail.BeginAnimation(UIElement.OpacityProperty, trailFade);

            await ShowSatelliteExplosion(tx, ty, 60, System.Windows.Media.Color.FromRgb(255, 80, 0));
            await Task.Delay(150);
            await ShowSatelliteExplosion(ax, ay, 40, System.Windows.Media.Color.FromRgb(255, 220, 0));

            EffectsLayer.Children.Remove(trail);

            string attackerName = game.Players.FirstOrDefault(p => p.PlayerId == asatOwnerId)?.Name ?? "Unknown";
            string targetName = game.Players.FirstOrDefault(p => p.PlayerId == targetOwnerId)?.Name ?? "Unknown";
            AddMessage($"🛰️ {Chatter.AsatEngaging()}", MessageType.Warning);
            AddMessage($"💥 {Chatter.AsatKill()} [{attackerName} vs {targetName} over ({targetPos.X},{targetPos.Y})]", MessageType.Warning);
        }

        private async Task ShowSatelliteExplosion(double cx, double cy, double maxRadius, System.Windows.Media.Color color)
        {
            var ring = new System.Windows.Shapes.Ellipse
            {
                Width = 8,
                Height = 8,
                Stroke = new System.Windows.Media.SolidColorBrush(color),
                StrokeThickness = 3,
                Fill = new System.Windows.Media.SolidColorBrush(
                    System.Windows.Media.Color.FromArgb(100, color.R, color.G, color.B)),
                Opacity = 1.0
            };
            Canvas.SetLeft(ring, cx - 4);
            Canvas.SetTop(ring, cy - 4);
            EffectsLayer.Children.Add(ring);

            var tcs = new TaskCompletionSource<bool>();
            var start = DateTime.UtcNow;
            const double durationMs = 700;
            var timer = new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(16)
            };
            timer.Tick += (s, e) =>
            {
                double t = (DateTime.UtcNow - start).TotalMilliseconds / durationMs;
                if (t >= 1.0)
                {
                    timer.Stop();
                    EffectsLayer.Children.Remove(ring);
                    tcs.TrySetResult(true);
                    return;
                }
                double r = maxRadius * t;
                ring.Width = r * 2;
                ring.Height = r * 2;
                Canvas.SetLeft(ring, cx - r);
                Canvas.SetTop(ring, cy - r);
                ring.Opacity = 1.0 - t;
            };
            timer.Start();
            await tcs.Task;
        }

        private void ZoomOut() => SetZoom(TILE_SIZE - 8);

        private void RecreateMapRenderer()
        {
            mapRenderer = new MapRenderer(game, TILE_SIZE) { ShowGrid = showGrid };
        }

        public class SatelliteProductionOrder : UnitProductionOrder
        {
            public OrbitType OrbitType { get; set; }

            public SatelliteProductionOrder(Type unitType, string displayName, OrbitType orbitType)
                : base(unitType, displayName)
            {
                OrbitType = orbitType;
            }
        }

        private void CheckForGameOver()
        {
            Player? humanPlayer = game.Players.FirstOrDefault(p => !p.IsAI);
            if (humanPlayer == null)
                return;

            if (game.IsPlayerEliminated(humanPlayer))
            {
                ShowGameOver(false);
            }
            else if (game.Players.Where(p => p.IsAI).All(p => game.IsPlayerEliminated(p)))
            {
                // Every AI opponent is eliminated — the human wins
                ShowGameOver(true);
            }
        }

        private void ShowGameOver(bool victory)
        {
            Player? humanPlayer = game.Players.FirstOrDefault(p => !p.IsAI);
            if (humanPlayer != null)
            {
                humanPlayer.Statistics.TurnsSurvived = game.TurnNumber;
                humanPlayer.Statistics.Victory = victory;

                GameOverWindow gameOverWindow = new GameOverWindow(humanPlayer.Statistics);
                gameOverWindow.Owner = this;
                gameOverWindow.ShowDialog();

                if (gameOverWindow.ReturnToMainMenu)
                {
                    LaunchNewGame();
                }
                else
                {
                    _suppressExitConfirmation = true;
                    Application.Current.Shutdown();
                }
            }
        }
        // Add this property near the top of your MainWindow class
        private double messageLogFontSize = 12.0;
        public double MessageLogFontSize
        {
            get { return messageLogFontSize; }
            set
            {
                messageLogFontSize = value;
                UpdateMessageLogFontSize();
            }
        }

        // Add these button click handlers
        private void IncreaseTextSizeButton_Click(object sender, RoutedEventArgs e)
        {
            if (messageLogFontSize < 20)
            {
                messageLogFontSize += 1;
                MessageTextSizeDisplay.Text = messageLogFontSize.ToString();
                UpdateMessageLogFontSize();
            }
        }

        private void DecreaseTextSizeButton_Click(object sender, RoutedEventArgs e)
        {
            if (messageLogFontSize > 8)
            {
                messageLogFontSize -= 1;
                MessageTextSizeDisplay.Text = messageLogFontSize.ToString();
                UpdateMessageLogFontSize();
            }
        }

        // Rows inherit their font size from the list, so one assignment restyles every
        // message, including ones added later. (The old code set each row's TextBlock by
        // hand, which the next message undid.)
        private void UpdateMessageLogFontSize()
        {
            if (MessageLogItems != null)
                MessageLogItems.FontSize = messageLogFontSize;
        }

        // Helper method to find visual children
        private T FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                DependencyObject child = VisualTreeHelper.GetChild(parent, i);
                if (child is T typedChild)
                    return typedChild;

                T? result = FindVisualChild<T>(child);
                if (result != null)
                    return result;
            }
            return null;
        }
        private void BuildBaseButton_Click(object sender, RoutedEventArgs e)
        {
            if (selectedUnit is Sapper sapper)
            {
                if (sapper.CanBuildBaseAt(sapper.Position, game.Map))
                {
                    sapper.StartBuildingBase(sapper.Position);
                    AddMessage($"Sapper began building a base. 2 turns remaining.", MessageType.Info);
                    SelectUnit(sapper);
                    RenderMap();
                }
                else
                {
                    AddMessage("Cannot build base here! Must be on suitable land with no existing structure.", MessageType.Error);
                }
            }
        }

        private void BuildBridgeButton_Click(object sender, RoutedEventArgs e)
        {
            if (selectedUnit is Sapper sapper)
            {
                // Let user click adjacent tile
                AddMessage("Click an adjacent water tile to build a bridge.", MessageType.Info);
                isSelectingBridgeTarget = true;
                sapperForBridge = sapper;
            }
        }

        private void CancelBuildButton_Click(object sender, RoutedEventArgs e)
        {
            if (selectedUnit is Sapper sapper)
            {
                sapper.ResetBuild();
                AddMessage("Build project cancelled.", MessageType.Info);
                SelectUnit(sapper);
                RenderMap();
            }
        }

        private void BuildMinerFromMineButton_Click(object sender, RoutedEventArgs e)
        {
            if (!(selectedStructure is Mine mine) || mine.OwnerId != game.CurrentPlayer.PlayerId)
                return;

            int popCost = UnitProductionOrder.PopulationCost(typeof(Miner));
            var cost = UnitProductionOrder.GetCost(typeof(Miner));

            if (mine.Population - popCost < 1)
            {
                AddMessage($"Mine needs {popCost + 1} populace to build a Miner (has {mine.Population:0.#}).", MessageType.Warning);
                return;
            }
            if (cost.Any(kv => game.CurrentPlayer.GetResource(kv.Key) < kv.Value))
            {
                AddMessage("Not enough resources to build a Miner.", MessageType.Warning);
                return;
            }

            var newMiner = new Miner { UnitId = game.NextUnitId(), OwnerId = game.CurrentPlayer.PlayerId, MovementPoints = 0 };
            TilePosition pos = FindAdjacentEmptyTile(mine.Position, newMiner); // terrain-aware: no miners on water
            if (pos.X == -1)
            {
                AddMessage("No space next to the mine to deploy a Miner.", MessageType.Warning);
                return;
            }

            foreach (var kv in cost)
                game.CurrentPlayer.AddResource(kv.Key, -kv.Value);
            mine.Population -= popCost;

            newMiner.Position = pos;
            game.Map.GetTile(pos).Units.Add(newMiner);
            game.CurrentPlayer.Units.Add(newMiner);

            AddMessage("⛏️ The mine produced a Miner.", MessageType.Success);
            SelectStructure(mine);
            game.CurrentPlayer.UpdateVision(game.Map);
            UpdateResourceDisplay();
            RenderMap();
        }

        // ===== Civic upgrades (spend populace) =====
        private const int CostIndustry = CivicUpgrades.CostIndustry, CostFortify = CivicUpgrades.CostFortify,
                          CostWatchtower = CivicUpgrades.CostWatchtower, CostHousing = CivicUpgrades.CostHousing,
                          CostTreasury = CivicUpgrades.CostTreasury, CostMilitary1 = CivicUpgrades.CostMilitary1,
                          CostMilitary2 = CivicUpgrades.CostMilitary2, CostConscript = CivicUpgrades.CostConscript,
                          CostRepair = CivicUpgrades.CostRepair, SteelCostMilitary2 = CivicUpgrades.SteelCostMilitary2,
                          CostHighTechnology = CivicUpgrades.CostHighTechnology, OilCostHighTechnology = CivicUpgrades.OilCostHighTechnology;

        private void RefreshCivicUpgrades(Structure s)
        {
            Player p = game.CurrentPlayer;
            bool own = s.OwnerId == p.PlayerId;
            double pop = s.Population;

            // One row: what it does is always shown; when it cannot be bought, why not
            void Row(System.Windows.Controls.Button b, string label, string effect, bool owned, string blocked,
                     params (string icon, int amount)[] costs)
            {
                string reason = owned || !own ? null : blocked;
                b.Content = MakeUpgradeContent(label, owned, effect, reason, costs);
                b.IsEnabled = own && !owned && blocked == null;
                b.ToolTip = owned ? $"{effect}. Already yours." : reason != null ? $"{effect}. {reason}." : effect + ".";
            }
            string People(int cost) => pop - cost >= 1 ? null : $"Needs {cost + 1} populace here (has {Math.Floor(pop)})";

            Row(UpgIndustryButton, "Industry", CivicUpgrades.EffectIndustry, s.HasIndustry, People(CostIndustry), ("People", CostIndustry));
            int steel = p.GetResource(ResourceType.Steel);
            string Steel(int cost) => steel >= cost ? null : $"Needs {cost} steel (have {steel})";

            Row(UpgFortifyButton, "Fortify", CivicUpgrades.EffectFortify, s.HasFortifications,
                Steel(CivicUpgrades.SteelCostFortify) ?? People(CostFortify), ("People", CostFortify), ("Gear", CivicUpgrades.SteelCostFortify));
            Row(UpgWatchtowerButton, "Watchtower", CivicUpgrades.EffectWatchtower, s.HasWatchtower,
                Steel(CivicUpgrades.SteelCostWatchtower) ?? People(CostWatchtower), ("People", CostWatchtower), ("Gear", CivicUpgrades.SteelCostWatchtower));
            Row(UpgHousingButton, "Housing", CivicUpgrades.EffectHousing, s.HasHousing, People(CostHousing), ("People", CostHousing));
            Row(UpgTreasuryButton, "Treasury", CivicUpgrades.EffectTreasury, s.HasTreasury, People(CostTreasury), ("People", CostTreasury));
            Row(UpgMilitary1Button, "Military I", CivicUpgrades.EffectMilitary1, p.HasMilitary1, People(CostMilitary1), ("People", CostMilitary1));

            Row(UpgMilitary2Button, "Military II", CivicUpgrades.EffectMilitary2, p.HasMilitary2,
                !p.HasMilitary1 ? "Needs Military I first"
                : p.GetResource(ResourceType.Steel) < SteelCostMilitary2 ? $"Needs {SteelCostMilitary2} steel (have {p.GetResource(ResourceType.Steel)})"
                : People(CostMilitary2),
                ("People", CostMilitary2), ("Gear", SteelCostMilitary2));

            Row(UpgHighTechButton, "High Tech", CivicUpgrades.EffectHighTechnology, p.HasHighTechnology,
                p.GetResource(ResourceType.Oil) < OilCostHighTechnology ? $"Needs {OilCostHighTechnology} oil (have {p.GetResource(ResourceType.Oil)})"
                : People(CostHighTechnology),
                ("People", CostHighTechnology), ("Drop", OilCostHighTechnology));

            CivicUpgrades.CanBuyHydrogenBomb(p, s, out string noBomb);
            Row(UpgHydrogenBombButton, "H-Bomb", CivicUpgrades.EffectHydrogenBomb, p.HydrogenBombs > 0, noBomb?.TrimEnd('.'),
                ("People", CivicUpgrades.CostHydrogenBomb), ("Atom", CivicUpgrades.UraniumCostHydrogenBomb));

            Row(UpgMarketButton, "Market", CivicUpgrades.EffectMarket, p.HasMarket, People(CivicUpgrades.CostMarket), ("People", CivicUpgrades.CostMarket));

            Row(UpgConscriptButton, "Conscript", CivicUpgrades.EffectConscript, false, People(CostConscript), ("People", CostConscript));

            Row(UpgRepairButton, "Repair", CivicUpgrades.EffectRepair, false,
                s.Life >= s.MaxLife ? "Not damaged"
                : !CivicUpgrades.CanRepair(s, game.TurnNumber) ? "Under attack: wait a round after the last hit"
                : Steel(CivicUpgrades.SteelCostRepair) ?? People(CostRepair),
                ("People", CostRepair), ("Gear", CivicUpgrades.SteelCostRepair));
        }

        /// <summary>
        /// Developer aid for the render-preview switch: fills the log with one message of
        /// each kind and opens an info panel, so a still of the window shows them.
        /// </summary>
        internal void PrepareForPreview(bool showStructure)
        {
            AddMessage("=== Turn 7 begins ===", MessageType.Success);
            AddMessage("Fighter landed and refueled at Aldershot", MessageType.Success);
            AddMessage("📍 Waypoint set → (41,18). Tank will advance over multiple turns.", MessageType.Info);
            AddMessage("⚔️ Your veteran tank was destroyed by army!", MessageType.Combat);
            AddMessage("🏰 You captured Port Royal! (2 connected mine(s) also transferred)", MessageType.Success);
            AddMessage("Not enough movement points to attack! Need 2, have 0.5", MessageType.Warning);
            AddMessage("💥 Enemy mine destroyed!", MessageType.Success);
            AddEngineMessage("💀 Fighter lost with the carrier.");
            AddEngineMessage("⚠ Airport at Aldershot full — Bomber is circling overhead.");
            AddEngineMessage("🛰️ Orbiting Satellite launched! (Horizontal orbit)");
            AddEngineMessage("🚛 3 units in transit to Aldershot — 2 turns remaining.");
            AddEngineMessage("🔴 FULL SIEGE declared on Aldershot! No resources will be earned while surrounded.");
            AddEngineMessage("📻 EAGLE FLIGHT, you are go for bombing run. Target: (30,12). Godspeed.");

            Player human = game.Players[0];
            Structure home = human.Structures.FirstOrDefault(st => st is City || st is Base);
            if (showStructure && home != null)
            {
                home.Life = home.MaxLife * 2 / 3;
                home.IsUnderFullSiege = true;
                home.Population = 23;
                if (home is City city)
                {
                    city.Airport.Add(new Fighter { OwnerId = 0, Fuel = 4 });
                    city.Airport.Add(new Bomber { OwnerId = 0 });
                    city.MotorPool.Add(new Tank { OwnerId = 0, Life = 1, IsVeteran = true });
                    city.Barracks.Add(new Army { OwnerId = 0 });
                    city.Barracks.Add(new Sapper { OwnerId = 0, Life = 6 });
                    city.ProductionQueue.Enqueue(new UnitProductionOrder(typeof(Tank), "Tank"));
                    city.ProductionQueue.Enqueue(new UnitProductionOrder(typeof(Fighter), "Fighter"));
                    city.CurrentProductionProgress = 18;
                }
                // A mix for the civic upgrades still: one owned, some affordable, some not
                home.HasIndustry = true;
                CivicUpgradesContainer.MaxHeight = 900;
                SelectStructure(home);
            }
            else
            {
                Unit unit = human.Units.FirstOrDefault(u => u.Position.X >= 0);
                if (unit != null)
                {
                    unit.IsVeteran = true;
                    unit.Life = Math.Max(1, unit.MaxLife - 1);
                    SelectUnit(unit);

                    // An enemy beside it, and the odds card as if the mouse were over that enemy
                    TilePosition beside = game.FindAdjacentEmptyTile(unit.Position, unit);
                    if (beside.X >= 0)
                    {
                        var foe = new Tank { UnitId = game.NextUnitId(), OwnerId = 1, Position = beside };
                        game.Players[1].Units.Add(foe);
                        game.Map.GetTile(beside).Units.Add(foe);
                        human.UpdateVision(game.Map);
                        UpdateAttackOdds(beside);
                        UpdateTileHint(beside);
                    }
                }
            }
            RenderMap();
        }

        /// <summary>
        /// Developer aid for the render-preview switch: a player who cannot pay upkeep, with
        /// an unpaid unit selected, so a still shows the red chips and the UNPAID line.
        /// </summary>
        internal void PrepareDeficitPreview()
        {
            Player human = game.Players[0];
            Unit first = human.Units.FirstOrDefault(u => u.Position.X >= 0);
            if (first == null) return;
            Unit unpaid = null;
            for (int i = 0; i < 7; i++)
            {
                TilePosition at = game.FindAdjacentEmptyTile(first.Position, first);
                if (at.X < 0) break;
                Unit extra = i % 2 == 0 ? new Tank() : new Fighter();
                extra.UnitId = game.NextUnitId(); extra.OwnerId = 0; extra.Position = at;
                human.Units.Add(extra);
                game.Map.GetTile(at).Units.Add(extra);
                unpaid = extra;
            }
            human.Gold = 0; human.Oil = 0;
            Upkeep.Charge(game, human);
            AddEngineMessage("⚠ Upkeep cannot be paid: 4 units went without this turn.");
            ShowNewsStill("ENN reports the Commander has lost a battle to Napoleon. 1 tank lost. Napoleon's army was promoted to Elite.");
            human.UpdateVision(game.Map);
            UpdateResourceDisplay();
            SelectUnit(human.Units.FirstOrDefault(u => u.IsUnpaid) ?? unpaid ?? first);
            RenderMap();
        }

        /// <summary>The civic upgrades list, opened, for the developer preview's still of it.</summary>
        internal FrameworkElement PreviewCivicUpgrades
        {
            get
            {
                CivicUpgradesContainer.BeginAnimation(FrameworkElement.MaxHeightProperty, null);
                CivicUpgradesContainer.MaxHeight = 900;
                CivicUpgradesContainer.UpdateLayout();
                return CivicUpgradesContainer;
            }
        }

        /// <summary>The game behind this window, for the developer preview switches.</summary>
        internal Game PreviewGame => game;

        // For the preview still: a bomber beside the first city, an enemy base a few tiles
        // off, the sight over a second tile and the base chosen as the target.
        internal void PrepareBombSightPreview(int reachForPreview)
        {
            Player human = game.Players[0];
            Structure home = human.Structures.First(st => st is City || st is Base);
            var bomber = new Bomber { UnitId = game.NextUnitId(), OwnerId = 0, Position = game.FindAdjacentEmptyTile(home.Position, new Bomber()) };
            // A short reach for the still, so the dimmed area and its edge are in the picture
            bomber.MaxFuel = bomber.Fuel = Math.Max(2, 2 * reachForPreview / (int)bomber.MaxMovementPoints);
            human.Units.Add(bomber);
            game.Map.GetTile(bomber.Position).Units.Add(bomber);

            var site = new TilePosition(Math.Min(game.Map.Width - 2, home.Position.X + 5), Math.Max(1, home.Position.Y - 3));
            game.Map.GetTile(site).Terrain = TerrainType.Plains;
            Structure enemyBase = game.CreateStructure(typeof(Base), site, 1);
            game.Players[1].Structures.Add(enemyBase);
            game.Map.GetTile(site).Structure = enemyBase;
            var guard = new Tank { UnitId = game.NextUnitId(), OwnerId = 1, Position = new TilePosition(site.X - 2, site.Y + 3) };
            game.Map.GetTile(guard.Position).Terrain = TerrainType.Plains;
            game.Players[1].Units.Add(guard);
            game.Map.GetTile(guard.Position).Units.Add(guard);
            for (int dx = -9; dx <= 9; dx++)
                for (int dy = -9; dy <= 9; dy++)
                {
                    var seen = new TilePosition(site.X + dx, site.Y + dy);
                    if (game.Map.IsValidPosition(seen)) human.FogOfWar[seen] = VisibilityLevel.Visible;
                }

            SelectUnit(bomber);
            BombingRunButton_Click(this, new RoutedEventArgs());
            HandleBomberTargetSelection(site);
            _bombHoverTile = guard.Position;
            RenderMap();
            RefreshBombSight();
            CenterOnPosition(site);
        }

        private void AfterUpgrade()
        {
            SelectStructure(selectedStructure);
            game.CurrentPlayer.UpdateVision(game.Map);
            UpdateResourceDisplay();
            RenderMap();
        }

        private bool _civicUpgradesExpanded = false;

        private void CivicUpgradesToggle_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            _civicUpgradesExpanded = !_civicUpgradesExpanded;
            CivicUpgradesToggleIcon.Text = _civicUpgradesExpanded ? "−" : "+";

            var anim = new System.Windows.Media.Animation.DoubleAnimation(
                _civicUpgradesExpanded ? 0 : 900,     // room for every row with its three lines
                _civicUpgradesExpanded ? 900 : 0,
                TimeSpan.FromMilliseconds(220))
            {
                EasingFunction = new System.Windows.Media.Animation.CubicEase
                {
                    EasingMode = _civicUpgradesExpanded
                        ? System.Windows.Media.Animation.EasingMode.EaseOut
                        : System.Windows.Media.Animation.EasingMode.EaseIn
                }
            };
            CivicUpgradesContainer.BeginAnimation(FrameworkElement.MaxHeightProperty, anim);
        }

        private void UpgIndustry_Click(object sender, RoutedEventArgs e)
        {
            if (selectedStructure != null && CivicUpgrades.BuyIndustry(selectedStructure))
            { AddMessage("🏭 Industry built (+1.25% production).", MessageType.Success); AfterUpgrade(); }
        }

        private void UpgFortify_Click(object sender, RoutedEventArgs e)
        {
            if (selectedStructure != null && CivicUpgrades.BuyFortify(game.CurrentPlayer, selectedStructure))
            { AddMessage("🧱 Fortifications built (+5 max life).", MessageType.Success); AfterUpgrade(); }
        }

        private void UpgWatchtower_Click(object sender, RoutedEventArgs e)
        {
            if (selectedStructure != null && CivicUpgrades.BuyWatchtower(game.CurrentPlayer, selectedStructure))
            { AddMessage("🗼 Watchtower built (+1 vision).", MessageType.Success); AfterUpgrade(); }
        }

        private void UpgHousing_Click(object sender, RoutedEventArgs e)
        {
            if (selectedStructure != null && CivicUpgrades.BuyHousing(selectedStructure))
            { AddMessage("🏘️ Housing built (+0.5 populace/turn).", MessageType.Success); AfterUpgrade(); }
        }

        private void UpgTreasury_Click(object sender, RoutedEventArgs e)
        {
            if (selectedStructure != null && CivicUpgrades.BuyTreasury(selectedStructure))
            { AddMessage("🏦 Treasury built (+1 gold/turn).", MessageType.Success); AfterUpgrade(); }
        }

        private void UpgMilitary1_Click(object sender, RoutedEventArgs e)
        {
            if (selectedStructure != null && CivicUpgrades.BuyMilitary1(game.CurrentPlayer, selectedStructure))
            { AddMessage("🎖️ Military I researched (+1 Army health, all armies).", MessageType.Success); AfterUpgrade(); }
        }

        private void UpgMilitary2_Click(object sender, RoutedEventArgs e)
        {
            if (selectedStructure != null && CivicUpgrades.BuyMilitary2(game.CurrentPlayer, selectedStructure))
            { AddMessage("🎖️ Military II researched (+1 Tank health, all tanks).", MessageType.Success); AfterUpgrade(); }
        }

        private void UpgHighTech_Click(object sender, RoutedEventArgs e)
        {
            if (selectedStructure != null && CivicUpgrades.BuyHighTechnology(game.CurrentPlayer, selectedStructure))
            {
                AddMessage("☢️ High Technology researched — uranium deposits are now visible on the map and can be mined.", MessageType.Success);
                AfterUpgrade();
            }
        }

        private void UpgHydrogenBomb_Click(object sender, RoutedEventArgs e)
        {
            if (selectedStructure != null && CivicUpgrades.BuyHydrogenBomb(game.CurrentPlayer, selectedStructure))
            {
                AddMessage($"☢️ Hydrogen bomb built. Arm it on a bomber's next bombing run: a certain hit for {Game.HydrogenBombDamage} damage.", MessageType.Success);
                AfterUpgrade();
            }
        }

        private void UpgMarket_Click(object sender, RoutedEventArgs e)
        {
            if (selectedStructure != null && CivicUpgrades.BuyMarket(game.CurrentPlayer, selectedStructure))
            {
                AddMessage("🏦 Market opened. Use the Market button above the map to trade, or to set what is sold automatically.", MessageType.Success);
                AfterUpgrade();
            }
        }

        // Opens the market for the human player; without the upgrade, says how to get it
        private void MarketButton_Click(object sender, RoutedEventArgs e)
        {
            if (game == null || !IsHumanInputAllowed()) return;
            Player human = game.CurrentPlayer;
            if (!human.HasMarket)
            {
                AddMessage($"You have no Market yet. It is a civic upgrade ({CivicUpgrades.CostMarket} populace): select one of your cities or bases and open Civic Upgrades.", MessageType.Info);
                return;
            }
            var market = new MarketWindow(game, human, UpdateResourceDisplay) { Owner = this };
            market.ShowDialog();
            UpdateResourceDisplay();
            if (selectedStructure != null) SelectStructure(selectedStructure);
        }

        // A repair in a hangar or shipyard takes steel: one for each point of life. False,
        // with the reason logged, when the player has not got it.
        private bool PaySteelForRepair(Unit unit, int damage)
        {
            int cost = damage * CivicUpgrades.SteelPerLifeRepaired;
            Player owner = game.CurrentPlayer;
            if (owner.GetResource(ResourceType.Steel) < cost)
            {
                AddMessage($"Repairing the {unit.GetName()} takes {cost} steel; you have {owner.GetResource(ResourceType.Steel)}.", MessageType.Warning);
                return false;
            }
            owner.AddResource(ResourceType.Steel, -cost);
            UpdateResourceDisplay();
            return true;
        }

        private void UpgConscript_Click(object sender, RoutedEventArgs e)
        {
            if (selectedStructure != null && CivicUpgrades.Conscript(game, game.CurrentPlayer, selectedStructure) != null)
            { AddMessage("🪖 Conscripted an Army.", MessageType.Success); AfterUpgrade(); }
        }

        private void UpgRepair_Click(object sender, RoutedEventArgs e)
        {
            if (selectedStructure == null) return;
            int before = selectedStructure.Life;
            if (CivicUpgrades.Repair(game.CurrentPlayer, selectedStructure, game.TurnNumber))
            { AddMessage($"🔧 Repairs made: +{selectedStructure.Life - before} life ({selectedStructure.Life}/{selectedStructure.MaxLife}).", MessageType.Success); AfterUpgrade(); }
            else if (selectedStructure.Life < selectedStructure.MaxLife && !CivicUpgrades.CanRepair(selectedStructure, game.TurnNumber))
                AddMessage("Repairs cannot be made while the structure is under attack. Wait a round after the last hit.", MessageType.Warning);
        }

        private void BuildMineButton_Click(object sender, RoutedEventArgs e)
        {
            if (!(selectedUnit is Miner miner))
                return;

            Tile tile = game.Map.GetTile(miner.Position);
            if (!ResourceRegistry.IsMineable(tile.Resource))
            {
                AddMessage("A Miner must stand on a steel, oil, or uranium tile to build a mine.", MessageType.Warning);
                return;
            }
            if (tile.Resource == ResourceType.Uranium && !game.CurrentPlayer.HasHighTechnology)
            {
                AddMessage("☢️ High Technology civic upgrade is required to mine uranium.", MessageType.Warning);
                return;
            }
            if (tile.Structure != null)
            {
                AddMessage("This tile already has a structure.", MessageType.Warning);
                return;
            }

            Mine mine = game.BuildMine(miner, game.CurrentPlayer);
            if (mine != null)
            {
                AddMessage($"⛏️ Built {mine.GetName()}" +
                           (mine.IsConnected ? " (supply line connected)." : " — no supply line to a base yet!"),
                           MessageType.Success);
                UpdateResourceDisplay();
                NextUnitButton_Click(sender, e);
            }
        }

        private void DisruptButton_Click(object sender, RoutedEventArgs e)
        {
            if (!(selectedUnit is Sapper sapper))
                return;

            sapper.IsDisruptingSupply = true;
            game.UpdateSupplyLines(); // auto-stops immediately if no enemy line crosses this tile
            if (sapper.IsDisruptingSupply)
            {
                sapper.MovementPoints = 0;
                AddMessage("🚫 Sapper disrupting supply line — immobile and defenseless until stopped.", MessageType.Info);
            }
            else
            {
                AddMessage("No enemy supply line crosses this tile to disrupt.", MessageType.Warning);
            }
            SelectUnit(sapper);
            UpdateResourceDisplay();
            RenderMap();
        }

        private void StopDisruptButton_Click(object sender, RoutedEventArgs e)
        {
            if (!(selectedUnit is Sapper sapper))
                return;

            sapper.IsDisruptingSupply = false;
            AddMessage("Sapper stopped disrupting supply lines.", MessageType.Info);
            game.UpdateSupplyLines();
            SelectUnit(sapper);
            UpdateResourceDisplay();
            RenderMap();
        }
        private void ProcessCompletedBuilds()
        {
            // Process completed bases
            while (game.CompletedBases.Count > 0)
            {
                (int playerId, Structure structure) = game.CompletedBases.Dequeue();

                if (playerId == game.Players[0].PlayerId) // Human player
                {
                    string name = PromptForBaseName(structure.Position);
                    if (!string.IsNullOrWhiteSpace(name))
                    {
                        structure.CustomName = name;
                        AddMessage($"🏗️ New base '{name}' completed at ({structure.Position.X}, {structure.Position.Y})!", MessageType.Success);
                    }
                    else
                    {
                        AddMessage($"🏗️ New base completed at ({structure.Position.X}, {structure.Position.Y})!", MessageType.Success);
                    }
                }
                else
                {
                    // AI base - generate a simple name
                    structure.CustomName = $"{game.Players[playerId].Name}'s Base {game.Players[playerId].Structures.Count(s => s is Base)}";
                    AddMessage($"🏗️ {game.Players[playerId].Name} completed a new base!", MessageType.Info);
                }
            }

            // Process completed bridges
            while (game.CompletedBridges.Count > 0)
            {
                (int playerId, TilePosition position) = game.CompletedBridges.Dequeue();

                if (playerId == game.Players[0].PlayerId) // Human player
                {
                    string name = PromptForBridgeName(position);
                    if (!string.IsNullOrWhiteSpace(name))
                    {
                        Tile tile = game.Map.GetTile(position);
                        tile.BridgeName = name;
                        AddMessage($"🌉 Bridge '{name}' completed at ({position.X}, {position.Y})!", MessageType.Success);
                    }
                    else
                    {
                        AddMessage($"🌉 Bridge completed at ({position.X}, {position.Y})!", MessageType.Success);
                    }
                }
                else
                {
                    AddMessage($"🌉 {game.Players[playerId].Name} completed a bridge!", MessageType.Info);
                }
            }
        }

        private string PromptForBaseName(TilePosition position)
        {
            Window dialog = new Window
            {
                Title = "Name Your Base",
                Width = 350,
                Height = 180,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = this,
                Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(26, 26, 46))
            };

            StackPanel stackPanel = new StackPanel { Margin = new Thickness(20) };

            TextBlock label = new TextBlock
            {
                Text = $"Your Sapper has completed a new base at ({position.X}, {position.Y})!",
                TextWrapping = TextWrapping.Wrap,
                Foreground = System.Windows.Media.Brushes.White,
                FontSize = 14,
                Margin = new Thickness(0, 0, 0, 15)
            };
            stackPanel.Children.Add(label);

            TextBlock nameLabel = new TextBlock
            {
                Text = "Enter a name for this base:",
                Foreground = System.Windows.Media.Brushes.White,
                Margin = new Thickness(0, 0, 0, 5)
            };
            stackPanel.Children.Add(nameLabel);

            TextBox textBox = new TextBox
            {
                FontSize = 14,
                Margin = new Thickness(0, 0, 0, 15),
                MaxLength = 30
            };
            stackPanel.Children.Add(textBox);

            StackPanel buttonPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right
            };

            Button okButton = new Button
            {
                Content = "OK",
                Width = 80,
                Margin = new Thickness(0, 0, 10, 0),
                IsDefault = true
            };
            okButton.Click += (s, e) =>
            {
                dialog.DialogResult = true;
                dialog.Close();
            };

            Button skipButton = new Button
            {
                Content = "Skip",
                Width = 80
            };
            skipButton.Click += (s, e) =>
            {
                textBox.Text = "";
                dialog.DialogResult = true;
                dialog.Close();
            };

            buttonPanel.Children.Add(okButton);
            buttonPanel.Children.Add(skipButton);
            stackPanel.Children.Add(buttonPanel);

            dialog.Content = stackPanel;

            textBox.Focus();
            dialog.ShowDialog();

            return textBox.Text.Trim();
        }

        private string PromptForBridgeName(TilePosition position)
        {
            Window dialog = new Window
            {
                Title = "Name Your Bridge",
                Width = 350,
                Height = 180,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = this,
                Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(26, 26, 46))
            };

            StackPanel stackPanel = new StackPanel { Margin = new Thickness(20) };

            TextBlock label = new TextBlock
            {
                Text = $"Your Sapper has completed a bridge at ({position.X}, {position.Y})!",
                TextWrapping = TextWrapping.Wrap,
                Foreground = System.Windows.Media.Brushes.White,
                FontSize = 14,
                Margin = new Thickness(0, 0, 0, 15)
            };
            stackPanel.Children.Add(label);

            TextBlock nameLabel = new TextBlock
            {
                Text = "Enter a name for this bridge:",
                Foreground = System.Windows.Media.Brushes.White,
                Margin = new Thickness(0, 0, 0, 5)
            };
            stackPanel.Children.Add(nameLabel);

            TextBox textBox = new TextBox
            {
                FontSize = 14,
                Margin = new Thickness(0, 0, 0, 15),
                MaxLength = 30
            };
            stackPanel.Children.Add(textBox);

            StackPanel buttonPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right
            };

            Button okButton = new Button
            {
                Content = "OK",
                Width = 80,
                Margin = new Thickness(0, 0, 10, 0),
                IsDefault = true
            };
            okButton.Click += (s, e) =>
            {
                dialog.DialogResult = true;
                dialog.Close();
            };

            Button skipButton = new Button
            {
                Content = "Skip",
                Width = 80
            };
            skipButton.Click += (s, e) =>
            {
                textBox.Text = "";
                dialog.DialogResult = true;
                dialog.Close();
            };

            buttonPanel.Children.Add(okButton);
            buttonPanel.Children.Add(skipButton);
            stackPanel.Children.Add(buttonPanel);

            dialog.Content = stackPanel;

            textBox.Focus();
            dialog.ShowDialog();

            return textBox.Text.Trim();
        }
    }

}