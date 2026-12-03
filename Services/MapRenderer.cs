using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace EmpireGame
{
    public class MapRenderer
    {
        private Game game;
        private int tileSize;
        private WriteableBitmap bitmap;
        private Unit selectedUnit;
        private Structure selectedStructure;
        private double iconScale;
        private string iconBasePath;

        // Code-drawn terrain atlas for this tile size, and each tile's shoreline mask
        // (terrain never changes after map generation, so the mask is computed once).
        private readonly TerrainTextures terrain;
        private readonly byte[,] coastMask;

        // Sprites scaled once to their drawn size
        private readonly SpriteCache sprites = new SpriteCache();

        /// <summary>Draw the faint tile grid. Toggled from the map toolbar.</summary>
        public bool ShowGrid { get; set; } = true;

        // Source images are shared by every renderer: a zoom step builds a new MapRenderer,
        // and re-reading ~50 PNGs from disk each time made zooming stutter.
        private static bool imagesLoaded;

        // Resource icon bitmaps
        private static BitmapSource oilIcon;
        private static BitmapSource steelIcon;
        private static BitmapSource uraniumIcon;

        // Set each render frame from the viewing player's tech state
        private bool _viewerHasHighTech;
        private int _viewerId;

        // Unit sprite dictionaries (not player-specific)
        private static readonly Dictionary<string, BitmapSource> unitSprites = new Dictionary<string, BitmapSource>();
        private static readonly Dictionary<string, BitmapSource> veteranSprites = new Dictionary<string, BitmapSource>();

        // Structure sprites
        private static readonly Dictionary<string, BitmapSource> structureSprites = new Dictionary<string, BitmapSource>();

        // Satellite sprites
        private static BitmapSource orbitingSatelliteSprite;
        private static BitmapSource geosynchronousSatelliteSprite;

        // Mapping from class names to icon file names. Internal so other windows resolve
        // a unit's icon the same way the map does.
        internal static readonly Dictionary<string, string> IconFileNameMap = new Dictionary<string, string>
        {
            { "Army", "Army" },
            { "Tank", "Tank" },
            { "Artillery", "Artillery" },
            { "AntiAircraft", "AntiAircraft" },
            { "Spy", "Spy" },
            { "Fighter", "Fighter" },
            { "Bomber", "Bomber" },
            { "Tanker", "Fighter" },  // Use Fighter icon as fallback for Tanker
            { "Carrier", "AircraftCarrier" },
            { "Battleship", "Battleship" },
            { "Destroyer", "Destroyer" },
            { "Submarine", "Submarine" },
            { "PatrolBoat", "PatrolBoat" },
            { "Transport", "PatrolBoat" },  // Use PatrolBoat icon as fallback for Transport
            { "City", "City" },
            { "Base", "Base" },
            { "Sapper", "Sapper" },
            { "Miner", "Miner" }
        };

        // Color definitions for terrain
        private static readonly Color OceanColor = Color.FromRgb(20, 60, 120);
        private static readonly Color CoastalWaterColor = Color.FromRgb(40, 100, 160);
        private static readonly Color LandColor = Color.FromRgb(100, 140, 80);
        private static readonly Color PlainsColor = Color.FromRgb(120, 160, 90);
        private static readonly Color ForestColor = Color.FromRgb(40, 80, 40);
        private static readonly Color HillsColor = Color.FromRgb(120, 100, 70);
        private static readonly Color MountainColor = Color.FromRgb(140, 140, 140);
        private static readonly Color FogColor = Color.FromRgb(60, 60, 60);

        // Player colors
        private static readonly Color[] PlayerColors = new Color[]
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

        public MapRenderer(Game game, int tileSize)
        {
            this.game = game;
            this.tileSize = tileSize;
            this.iconScale = tileSize / 16.0;

            // Set base path for icons (in application directory)
            string appDirectory = AppDomain.CurrentDomain.BaseDirectory;
            iconBasePath = Path.Combine(appDirectory, "Resources\\Empire_Icons");

            int width = game.Map.Width * tileSize;
            int height = game.Map.Height * tileSize;

            bitmap = new WriteableBitmap(width, height, 96, 96, PixelFormats.Bgr32, null);

            terrain = new TerrainTextures(tileSize);
            coastMask = BuildCoastMask(game.Map);

            if (!imagesLoaded)
            {
                LoadResourceIcons();
                LoadSprites();
                imagesLoaded = true;
            }
        }

        // For each tile, which of its eight neighbours are the opposite kind (water beside
        // land, land beside water). Off-map neighbours count as the same kind: no shore at
        // the edge of the world.
        private static byte[,] BuildCoastMask(Map map)
        {
            var mask = new byte[map.Width, map.Height];
            (int dx, int dy, byte bit)[] neighbours =
            {
                (0, -1, TerrainTextures.N), (1, 0, TerrainTextures.E), (0, 1, TerrainTextures.S), (-1, 0, TerrainTextures.W),
                (1, -1, TerrainTextures.NE), (1, 1, TerrainTextures.SE), (-1, 1, TerrainTextures.SW), (-1, -1, TerrainTextures.NW)
            };

            for (int x = 0; x < map.Width; x++)
                for (int y = 0; y < map.Height; y++)
                {
                    bool water = TerrainTextures.IsWater(map.GetTile(new TilePosition(x, y)).Terrain);
                    byte bits = 0;
                    foreach (var (dx, dy, bit) in neighbours)
                    {
                        Tile other = map.GetTile(new TilePosition(x + dx, y + dy));
                        if (other != null && TerrainTextures.IsWater(other.Terrain) != water)
                            bits |= bit;
                    }
                    mask[x, y] = bits;
                }
            return mask;
        }

        private void LoadResourceIcons()
        {
            try
            {
                oilIcon = new BitmapImage(new Uri("pack://application:,,,/Resources/oil_16.png"));
                steelIcon = new BitmapImage(new Uri("pack://application:,,,/Resources/steel_16.png"));
                uraniumIcon = new BitmapImage(new Uri("pack://application:,,,/Resources/uranium_16.png"));
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Failed to load resource icons: {ex.Message}");
            }
        }

        private void LoadSprites()
        {
            System.Diagnostics.Debug.WriteLine($"Looking for icons at: {iconBasePath}");
            System.Diagnostics.Debug.WriteLine($"Directory exists: {Directory.Exists(iconBasePath)}");

            // Load regular unit sprites from Units folder
            string unitsPath = Path.Combine(iconBasePath, "Units");
            if (Directory.Exists(unitsPath))
            {
                System.Diagnostics.Debug.WriteLine($"Units folder exists: {unitsPath}");

                foreach (var kvp in IconFileNameMap)
                {
                    string unitType = kvp.Key;
                    string fileName = kvp.Value;

                    string unitPath = Path.Combine(unitsPath, $"{fileName}.png");

                    if (File.Exists(unitPath))
                    {
                        try
                        {
                            var bitmap = new BitmapImage();
                            bitmap.BeginInit();
                            bitmap.UriSource = new Uri(unitPath, UriKind.Absolute);
                            bitmap.CacheOption = BitmapCacheOption.OnLoad;
                            bitmap.EndInit();
                            bitmap.Freeze();
                            unitSprites[unitType] = bitmap;
                            System.Diagnostics.Debug.WriteLine($"✓ Loaded: Units/{fileName}.png ({bitmap.PixelWidth}x{bitmap.PixelHeight})");
                        }
                        catch (Exception ex)
                        {
                            System.Diagnostics.Debug.WriteLine($"✗ Failed to load {unitPath}: {ex.Message}");
                        }
                    }
                    else
                    {
                        System.Diagnostics.Debug.WriteLine($"✗ File not found: {unitPath}");
                    }
                }
            }
            else
            {
                System.Diagnostics.Debug.WriteLine($"✗ Units folder not found: {unitsPath}");
            }

            // Load veteran unit sprites from Veteran folder
            string veteranPath = Path.Combine(iconBasePath, "Veteran");
            if (Directory.Exists(veteranPath))
            {
                System.Diagnostics.Debug.WriteLine($"Veteran folder exists: {veteranPath}");

                foreach (var kvp in IconFileNameMap)
                {
                    string unitType = kvp.Key;
                    string fileName = kvp.Value;

                    string vetPath = Path.Combine(veteranPath, $"{fileName}.png");

                    if (File.Exists(vetPath))
                    {
                        try
                        {
                            var bitmap = new BitmapImage();
                            bitmap.BeginInit();
                            bitmap.UriSource = new Uri(vetPath, UriKind.Absolute);
                            bitmap.CacheOption = BitmapCacheOption.OnLoad;
                            bitmap.EndInit();
                            bitmap.Freeze();
                            veteranSprites[unitType] = bitmap;
                            System.Diagnostics.Debug.WriteLine($"✓ Loaded: Veteran/{fileName}.png ({bitmap.PixelWidth}x{bitmap.PixelHeight})");
                        }
                        catch (Exception ex)
                        {
                            System.Diagnostics.Debug.WriteLine($"✗ Failed to load {vetPath}: {ex.Message}");
                        }
                    }
                }
            }
            else
            {
                System.Diagnostics.Debug.WriteLine($"✗ Veteran folder not found: {veteranPath}");
            }

            // Load structure sprites from Units folder
            string[] structureTypes = new string[] { "City", "Base" };
            foreach (string structureType in structureTypes)
            {
                string structPath = Path.Combine(unitsPath, $"{structureType}.png");

                if (File.Exists(structPath))
                {
                    try
                    {
                        var bitmap = new BitmapImage();
                        bitmap.BeginInit();
                        bitmap.UriSource = new Uri(structPath, UriKind.Absolute);
                        bitmap.CacheOption = BitmapCacheOption.OnLoad;
                        bitmap.EndInit();
                        bitmap.Freeze();
                        structureSprites[structureType] = bitmap;
                        System.Diagnostics.Debug.WriteLine($"✓ Loaded: Units/{structureType}.png ({bitmap.PixelWidth}x{bitmap.PixelHeight})");
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine($"✗ Failed to load {structPath}: {ex.Message}");
                    }
                }
            }

            // Load satellite sprites
            string orbitingSatPath = Path.Combine(unitsPath, "OrbitingSatellite.png");
            if (File.Exists(orbitingSatPath))
            {
                try
                {
                    var bitmap = new BitmapImage();
                    bitmap.BeginInit();
                    bitmap.UriSource = new Uri(orbitingSatPath, UriKind.Absolute);
                    bitmap.CacheOption = BitmapCacheOption.OnLoad;
                    bitmap.EndInit();
                    bitmap.Freeze();
                    orbitingSatelliteSprite = bitmap;
                    System.Diagnostics.Debug.WriteLine($"✓ Loaded: OrbitingSatellite.png ({bitmap.PixelWidth}x{bitmap.PixelHeight})");
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"✗ Failed to load {orbitingSatPath}: {ex.Message}");
                }
            }

            string geoSatPath = Path.Combine(unitsPath, "GeosynchronousSatellite.png");
            if (File.Exists(geoSatPath))
            {
                try
                {
                    var bitmap = new BitmapImage();
                    bitmap.BeginInit();
                    bitmap.UriSource = new Uri(geoSatPath, UriKind.Absolute);
                    bitmap.CacheOption = BitmapCacheOption.OnLoad;
                    bitmap.EndInit();
                    bitmap.Freeze();
                    geosynchronousSatelliteSprite = bitmap;
                    System.Diagnostics.Debug.WriteLine($"✓ Loaded: GeosynchronousSatellite.png ({bitmap.PixelWidth}x{bitmap.PixelHeight})");
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"✗ Failed to load {geoSatPath}: {ex.Message}");
                }
            }

            System.Diagnostics.Debug.WriteLine($"Sprite loading complete. Icons will be scaled to fit tiles ({tileSize}x{tileSize})");
        }

        /// <param name="hiddenUnits">
        /// Units to leave out of this render. While a unit slides between tiles it is drawn
        /// by a WPF element above the map; drawing it here as well would show it twice.
        /// </param>
        public WriteableBitmap RenderMap(Player currentPlayer, Unit selectedUnit = null, Structure selectedStructure = null,
                                         ICollection<Unit> hiddenUnits = null)
        {
            this.selectedUnit = selectedUnit;
            this.selectedStructure = selectedStructure;
            _viewerHasHighTech = currentPlayer.HasHighTechnology;
            _viewerId = currentPlayer.PlayerId;

            bitmap.Lock();

            try
            {
                unsafe
                {
                    IntPtr pBackBuffer = bitmap.BackBuffer;
                    int stride = bitmap.BackBufferStride;

                    // Rows outermost so the back buffer is written in memory order
                    for (int y = 0; y < game.Map.Height; y++)
                    {
                        for (int x = 0; x < game.Map.Width; x++)
                        {
                            var tilePos = new TilePosition(x, y);
                            var tile = game.Map.GetTile(tilePos);

                            // Check fog of war (a tile never seen has no entry)
                            if (!currentPlayer.FogOfWar.TryGetValue(tilePos, out VisibilityLevel visibility))
                                visibility = VisibilityLevel.Hidden;

                            // Render tile
                            RenderTile(pBackBuffer, stride, x, y, tile, visibility);

  // Render contents if visible
                            if (visibility == VisibilityLevel.Visible)
                            {
                                // Check if this tile has an enemy in attack range of selected unit
                                bool isEnemyInRange = false;
                                if (selectedUnit != null && selectedUnit.OwnerId == currentPlayer.PlayerId)
                                {
                                    int attackRange = GetAttackRange(selectedUnit);
                                    if (IsInAttackRange(selectedUnit.Position, tilePos, attackRange))
                                    {
                                        // Check if tile has enemy units
                                        foreach (var u in tile.Units)
                                        {
                                            if (u.OwnerId != currentPlayer.PlayerId && !(u is Satellite))
                                            {
                                                // Skip disguised spies - they appear friendly
                                                if (u is Spy spy && !spy.IsRevealed)
                                                    continue;
                                                    
                                                isEnemyInRange = true;
                                                break;
                                            }
                                        }
                                        
                                        // Also check for enemy structures
                                        if (!isEnemyInRange && tile.Structure != null && 
                                            tile.Structure.OwnerId != currentPlayer.PlayerId)
                                        {
                                            isEnemyInRange = true;
                                        }
                                    }
                                }

                                // Draw red highlight for enemies in range BEFORE rendering unit
                                if (isEnemyInRange)
                                {
                                    DrawAttackRangeHighlight(pBackBuffer, stride, x * tileSize, y * tileSize, 
                                        Color.FromRgb(255, 50, 50));
                                }

                                // Render structure
                                if (tile.Structure != null)
                                {
                                    RenderStructure(pBackBuffer, stride, x, y, tile.Structure);
                                }

                                // Render units
                                if (tile.Units.Count > 0)
                                {
                                    // A satellite passing overhead must not hide the unit under it:
                                    // show the first unit that is not a satellite, if there is one.
                                    Unit shown = null;
                                    Unit overhead = null;
                                    int stackCount = 0;
                                    foreach (Unit candidate in tile.Units)
                                    {
                                        if (hiddenUnits != null && hiddenUnits.Contains(candidate)) continue;
                                        if (candidate is Satellite) { overhead ??= candidate; continue; }
                                        if (stackCount == 0) shown = candidate;
                                        stackCount++;
                                    }
                                    shown ??= overhead;

                                    if (shown != null)
                                    {
                                        RenderUnit(pBackBuffer, stride, x, y, shown, currentPlayer);
                                        RenderUnitMarkers(pBackBuffer, stride, x, y, shown, stackCount, tile.Structure != null, currentPlayer);
                                    }

                                    // ...and the satellite stays visible as a small icon in the corner
                                    if (stackCount > 0 && overhead != null)
                                    {
                                        BitmapSource satellite = overhead is GeosynchronousSatellite ? geosynchronousSatelliteSprite : orbitingSatelliteSprite;
                                        int small = Math.Max(6, tileSize * 2 / 5);
                                        RenderSprite(pBackBuffer, stride, satellite, x * tileSize + tileSize - small - 1, y * tileSize + 1, small, small);
                                    }
                                }
                            }

                            // Highlight selected unit or structure (yellow border)
                            if (selectedUnit != null && selectedUnit.Position.Equals(tilePos) && !(hiddenUnits != null && hiddenUnits.Contains(selectedUnit)))
                            {
                                DrawHighlight(pBackBuffer, stride, x * tileSize, y * tileSize, Color.FromRgb(255, 255, 0));
                            }
                            else if (selectedStructure != null && selectedStructure.Position.Equals(tilePos))
                            {
                                DrawHighlight(pBackBuffer, stride, x * tileSize, y * tileSize, Color.FromRgb(255, 255, 0));
                            }                        }
                    }
                    // Draw attack range circle for selected unit
                    if (selectedUnit != null && selectedUnit.OwnerId == currentPlayer.PlayerId)
                    {
                        int attackRange = GetAttackRange(selectedUnit);
                        if (attackRange > 1) // Only draw circle for ranged units like artillery
                        {
                            DrawAttackRangeCircle(pBackBuffer, stride, 
                                selectedUnit.Position.X, selectedUnit.Position.Y, 
                                attackRange, Color.FromRgb(255, 100, 100));
                        }
                    }
                }
            }
            finally
            {
                bitmap.AddDirtyRect(new Int32Rect(0, 0, bitmap.PixelWidth, bitmap.PixelHeight));
                bitmap.Unlock();
            }

            return bitmap;
        }

        private unsafe void RenderTile(IntPtr pBackBuffer, int stride, int tileX, int tileY, Tile tile, VisibilityLevel visibility)
        {
            // Terrain: copy this tile's texture block from the atlas, a row at a time.
            int variant = TerrainTextures.VariantFor(tileX, tileY);
            uint[] block = visibility == VisibilityLevel.Hidden
                ? terrain.Hidden(variant)
                : terrain.Tile(tile.Terrain, variant, visibility == VisibilityLevel.Explored, coastMask[tileX, tileY]);

            long rowBytes = tileSize * 4L;
            byte* destination = (byte*)pBackBuffer + (long)tileY * tileSize * stride + (long)tileX * tileSize * 4;
            fixed (uint* source = block)
            {
                for (int py = 0; py < tileSize; py++)
                    Buffer.MemoryCopy(source + py * tileSize, destination + (long)py * stride, rowBytes, rowBytes);
            }

            // Faint grid: darken the tile's top row and left column. One shared line between
            // neighbours instead of the old two-pixel grey box around every tile.
            if (ShowGrid)
                DrawGridLines(destination, stride);

            // Render resource icons BEFORE units (so units render on top).
            // Uranium is hidden until the viewing player has High Technology.
            if (visibility == VisibilityLevel.Visible && tile.Resource != ResourceType.None)
            {
                bool showResource = tile.Resource != ResourceType.Uranium || _viewerHasHighTech;
                if (showResource)
                {
                    RenderResourceIcon(pBackBuffer, stride, tileX, tileY, tile.Resource);

                    // An owned resource tile keeps its border in the owner's colour
                    if (tile.OwnerId >= 0)
                        DrawBorder(pBackBuffer, stride, tileX * tileSize, tileY * tileSize, tileSize, tileSize, GetPlayerColor(tile.OwnerId));
                }
            }

            if (tile.HasBridge)
            {
                RenderBridge(pBackBuffer, stride, tileX, tileY, visibility == VisibilityLevel.Explored);
            }
        }

        private unsafe void DrawGridLines(byte* tileOrigin, int stride)
        {
            const int keep = 222; // of 256: about 13% darker

            byte* p = tileOrigin;
            for (int px = 0; px < tileSize; px++, p += 4)
            {
                p[0] = (byte)(p[0] * keep >> 8);
                p[1] = (byte)(p[1] * keep >> 8);
                p[2] = (byte)(p[2] * keep >> 8);
            }

            p = tileOrigin + stride;
            for (int py = 1; py < tileSize; py++, p += stride)
            {
                p[0] = (byte)(p[0] * keep >> 8);
                p[1] = (byte)(p[1] * keep >> 8);
                p[2] = (byte)(p[2] * keep >> 8);
            }
        }

        private unsafe void RenderResourceIcon(IntPtr pBackBuffer, int stride, int tileX, int tileY, ResourceType resource)
        {
            BitmapSource icon = resource switch
            {
                ResourceType.Oil     => oilIcon,
                ResourceType.Uranium => uraniumIcon,
                _                    => steelIcon
            };

            if (icon == null)
                return;

            // Calculate position (top-right corner of tile)
            int iconDisplaySize = Math.Min(16, tileSize - 4);
            int destX = tileX * tileSize + tileSize - iconDisplaySize - 2;
            int destY = tileY * tileSize + 2;

            RenderSprite(pBackBuffer, stride, icon, destX, destY, iconDisplaySize, iconDisplaySize);
        }

        private unsafe void RenderStructure(IntPtr pBackBuffer, int stride, int tileX, int tileY, Structure structure)
        {
            // A Mine is a Structure too, but it has no sprite of its own: it used to fall
            // into the "not a City" case and was drawn as a Base. It now gets the owner
            // ring and damage bar only; MainWindow.RenderMineOverlays adds the pick glyph.
            bool isMine = structure is Mine;
            string structureType = structure is City ? "City" : "Base";
            Color playerColor = GetPlayerColor(structure.OwnerId);

            BitmapSource sprite = null;
            if (!isMine && structureSprites.ContainsKey(structureType))
            {
                sprite = structureSprites[structureType];
            }

            if (sprite != null || isMine)
            {
                // Draw colored circle background
                DrawColorRing(pBackBuffer, stride, tileX * tileSize, tileY * tileSize, playerColor);

                if (isMine)
                    DrawMineEmblem(pBackBuffer, stride, tileX * tileSize, tileY * tileSize, (Mine)structure);

                if (sprite != null)
                {
                    // Render sprite
                    int spriteSize = tileSize - 8;
                    int offsetX = 4;
                    int offsetY = 4;
                    int destX = tileX * tileSize + offsetX;
                    int destY = tileY * tileSize + offsetY;

                    RenderSprite(pBackBuffer, stride, sprite, destX, destY, spriteSize, spriteSize);
                }

                // Show damage indicator if structure is damaged
                double lifePercent = structure.Life / (double)structure.MaxLife;
                if (lifePercent < 1.0)
                {
                    // Draw damage bar at bottom of tile
                    int barHeight = 4;
                    int barWidth = tileSize - 8;
                    int barX = tileX * tileSize + 4;
                    int barY = tileY * tileSize + tileSize - barHeight - 2;

                    // Background (red)
                    for (int py = 0; py < barHeight; py++)
                    {
                        for (int px = 0; px < barWidth; px++)
                        {
                            int screenX = barX + px;
                            int screenY = barY + py;

                            byte* pixel = (byte*)pBackBuffer + screenY * stride + screenX * 4;
                            pixel[0] = 0;   // B
                            pixel[1] = 0;   // G
                            pixel[2] = 128; // R
                            pixel[3] = 255; // A
                        }
                    }

                    // Foreground (green for life remaining)
                    int lifeBarWidth = (int)(barWidth * lifePercent);
                    Color lifeColor = lifePercent > 0.5 ? Color.FromRgb(0, 255, 0) : Color.FromRgb(255, 255, 0);

                    for (int py = 0; py < barHeight; py++)
                    {
                        for (int px = 0; px < lifeBarWidth; px++)
                        {
                            int screenX = barX + px;
                            int screenY = barY + py;

                            byte* pixel = (byte*)pBackBuffer + screenY * stride + screenX * 4;
                            pixel[0] = lifeColor.B;
                            pixel[1] = lifeColor.G;
                            pixel[2] = lifeColor.R;
                            pixel[3] = 255;
                        }
                    }
                }
            }
            else
            {
                // Fallback rendering
                int margin = (int)(2 * iconScale);
                int startX = tileX * tileSize + margin;
                int startY = tileY * tileSize + margin;
                int size = tileSize - margin * 2;

                for (int py = 0; py < size; py++)
                {
                    for (int px = 0; px < size; px++)
                    {
                        int screenX = startX + px;
                        int screenY = startY + py;

                        byte* pixel = (byte*)pBackBuffer + screenY * stride + screenX * 4;
                        pixel[0] = playerColor.B;
                        pixel[1] = playerColor.G;
                        pixel[2] = playerColor.R;
                        pixel[3] = 255;
                    }
                }
            }
        }
        private unsafe void RenderUnit(IntPtr pBackBuffer, int stride, int tileX, int tileY, Unit unit, Player currentPlayer)
        {
            // Don't render enemy units in fog of war. Uses the player the map is being
            // rendered FOR (always the human) — reading game.CurrentPlayer here leaked
            // enemy units onto unexplored tiles during AI turns and drew the human's own
            // spy as an enemy Army.
            var tilePos = new TilePosition(tileX, tileY);

            // Check if this tile is visible to current player
            if (!currentPlayer.FogOfWar.ContainsKey(tilePos) ||
                currentPlayer.FogOfWar[tilePos] != VisibilityLevel.Visible)
            {
                return;
            }

            // Check if this is a satellite (satellites don't have player-specific colors)
            string unitTypeName = unit.GetType().Name;
            if (unitTypeName == "OrbitingSatellite" || unitTypeName == "GeosynchronousSatellite" || unitTypeName == "ASATSatellite")
            {
                BitmapSource satelliteSprite = unitTypeName == "GeosynchronousSatellite" ? geosynchronousSatelliteSprite : orbitingSatelliteSprite;

                if (satelliteSprite != null)
                {
                    int spriteSize = tileSize - 4;
                    int offsetX = 2;
                    int offsetY = 2;
                    int destX = tileX * tileSize + offsetX;
                    int destY = tileY * tileSize + offsetY;

                    RenderSprite(pBackBuffer, stride, satelliteSprite, destX, destY, spriteSize, spriteSize);
                    return;
                }
            }

            string unitType = GetUnitTypeName(unit, currentPlayer);
            Color playerColor = GetPlayerColor(unit.OwnerId);
            bool isVeteran = unit.IsVeteran;

            // Select the appropriate sprite based on veteran status
            BitmapSource sprite = null;
            if (isVeteran && veteranSprites.ContainsKey(unitType))
            {
                sprite = veteranSprites[unitType];
            }
            else if (unitSprites.ContainsKey(unitType))
            {
                sprite = unitSprites[unitType];
            }

            if (sprite != null)
            {
                // Draw colored circle background to indicate owner
                DrawColorRing(pBackBuffer, stride, tileX * tileSize, tileY * tileSize, playerColor);

                // Render sprite centered on tile, scaled to fit (slightly smaller to show colored ring)
                int spriteSize = tileSize - 8; // Leave more margin to show colored background
                int offsetX = 4;
                int offsetY = 4;
                int destX = tileX * tileSize + offsetX;
                int destY = tileY * tileSize + offsetY;

                RenderSprite(pBackBuffer, stride, sprite, destX, destY, spriteSize, spriteSize);
            }
            else
            {
                // Simple fallback - draw basic shape based on unit type
                if (unit is AirUnit)
                {
                    DrawTriangle(pBackBuffer, stride, tileX * tileSize, tileY * tileSize, playerColor);
                }
                else if (unit is SeaUnit)
                {
                    DrawDiamond(pBackBuffer, stride, tileX * tileSize, tileY * tileSize, playerColor);
                }
                else
                {
                    DrawCircle(pBackBuffer, stride, tileX * tileSize, tileY * tileSize, playerColor);
                }
            }
        }

        private WriteableBitmap minimap;

        /// <summary>
        /// The whole map at two pixels a tile, as the viewer knows it: terrain in flat colour
        /// (dimmed where explored but not in view, dark where never seen), and the units and
        /// structures in view as dots in their owner's colour. The same bitmap is redrawn
        /// and returned each time.
        /// </summary>
        public unsafe WriteableBitmap RenderMinimap(Player viewer)
        {
            const int scale = 2;
            int width = game.Map.Width * scale, height = game.Map.Height * scale;
            if (minimap == null)
                minimap = new WriteableBitmap(width, height, 96, 96, PixelFormats.Bgr32, null);

            minimap.Lock();
            try
            {
                byte* buffer = (byte*)minimap.BackBuffer;
                int stride = minimap.BackBufferStride;

                for (int y = 0; y < game.Map.Height; y++)
                    for (int x = 0; x < game.Map.Width; x++)
                    {
                        var position = new TilePosition(x, y);
                        Tile tile = game.Map.GetTile(position);
                        if (!viewer.FogOfWar.TryGetValue(position, out VisibilityLevel visibility))
                            visibility = VisibilityLevel.Hidden;

                        Color color;
                        if (visibility == VisibilityLevel.Hidden)
                        {
                            color = Color.FromRgb(14, 17, 24);
                        }
                        else
                        {
                            color = GetTerrainColor(tile.Terrain);
                            if (visibility == VisibilityLevel.Explored)
                                color = Color.FromRgb((byte)(color.R / 2), (byte)(color.G / 2), (byte)(color.B / 2));
                            else if (tile.Structure != null)
                                color = GetPlayerColor(tile.Structure.OwnerId);
                            else
                            {
                                foreach (Unit unit in tile.Units)
                                {
                                    if (unit is Satellite) continue;
                                    // A disguised spy shows in the viewer's own colour, as it does on the map
                                    color = GetPlayerColor(unit.OwnerId);
                                    break;
                                }
                            }
                        }

                        for (int py = 0; py < scale; py++)
                        {
                            byte* pixel = buffer + (y * scale + py) * stride + x * scale * 4;
                            for (int px = 0; px < scale; px++, pixel += 4)
                            {
                                pixel[0] = color.B;
                                pixel[1] = color.G;
                                pixel[2] = color.R;
                                pixel[3] = 255;
                            }
                        }
                    }
            }
            finally
            {
                minimap.AddDirtyRect(new Int32Rect(0, 0, width, height));
                minimap.Unlock();
            }
            return minimap;
        }

        /// <summary>
        /// The picture this renderer draws for a unit, already scaled for the current tile
        /// size, so a WPF element can show exactly what the map shows (used to slide a unit
        /// between tiles). Null if the unit has no sprite.
        /// </summary>
        /// <param name="ringed">True when the map draws the owner's ring behind the sprite.</param>
        public BitmapSource GetUnitImage(Unit unit, Player viewer, out bool ringed, out Color ownerColor)
        {
            ownerColor = GetPlayerColor(unit.OwnerId);

            if (unit is Satellite)
            {
                ringed = false;
                BitmapSource satellite = unit is GeosynchronousSatellite ? geosynchronousSatelliteSprite : orbitingSatelliteSprite;
                return satellite == null ? null : sprites.Get(satellite, tileSize - 4, tileSize - 4).Image;
            }

            ringed = true;
            string unitType = GetUnitTypeName(unit, viewer);
            BitmapSource sprite = null;
            if (unit.IsVeteran && veteranSprites.ContainsKey(unitType)) sprite = veteranSprites[unitType];
            else if (unitSprites.ContainsKey(unitType)) sprite = unitSprites[unitType];
            return sprite == null ? null : sprites.Get(sprite, tileSize - 8, tileSize - 8).Image;
        }

        /// <summary>
        /// The full-size picture for a unit class name ("Tank", "OrbitingSatellite"...), for
        /// thumbnails outside the map. Null until a renderer has loaded the images, or when
        /// the type has no picture.
        /// </summary>
        public static BitmapSource GetIconSource(string unitTypeName, bool veteran)
        {
            if (unitTypeName == "GeosynchronousSatellite") return geosynchronousSatelliteSprite;
            if (unitTypeName == "OrbitingSatellite" || unitTypeName == "ASATSatellite") return orbitingSatelliteSprite;
            if (veteran && veteranSprites.TryGetValue(unitTypeName, out BitmapSource veteranPicture)) return veteranPicture;
            return unitSprites.TryGetValue(unitTypeName, out BitmapSource picture) ? picture : null;
        }

        /// <summary>Diameter of the owner ring drawn behind a unit, in pixels.</summary>
        public int OwnerRingDiameter => 2 * (int)((tileSize / 2.0 - 1) * 0.95);

        /// <summary>The flat colour that stands for a terrain (minimap, swatches).</summary>
        public static Color TerrainColor(TerrainType terrain) => terrain switch
        {
            TerrainType.Ocean => OceanColor,
            TerrainType.CoastalWater => CoastalWaterColor,
            TerrainType.Land => LandColor,
            TerrainType.Plains => PlainsColor,
            TerrainType.Forest => ForestColor,
            TerrainType.Hills => HillsColor,
            TerrainType.Mountain => MountainColor,
            _ => LandColor
        };

        public static Brush PlayerBrush(int playerId) => new SolidColorBrush(PlayerColor(playerId));

        public static Color PlayerColor(int playerId) =>
            playerId < 0 || playerId >= PlayerColors.Length ? Colors.Gray : PlayerColors[playerId];

        private string GetUnitTypeName(Unit unit, Player currentPlayer)
        {
            // Check if spy is disguised
            if (unit is Spy spy && !spy.IsRevealed && unit.OwnerId != currentPlayer.PlayerId)
            {
                return "Army";
            }

            return unit.GetType().Name;
        }

        // Draws a sprite scaled to fit the given box, proportions kept and centred in it.
        private unsafe void RenderSprite(IntPtr pBackBuffer, int stride, BitmapSource sprite, int destX, int destY, int renderWidth, int renderHeight)
        {
            if (sprite == null || renderWidth <= 0 || renderHeight <= 0)
                return;

            SpriteCache.Scaled scaled = sprites.Get(sprite, renderWidth, renderHeight);
            destX += (renderWidth - scaled.Width) / 2;
            destY += (renderHeight - scaled.Height) / 2;

            int bitmapWidth = bitmap.PixelWidth, bitmapHeight = bitmap.PixelHeight;
            fixed (byte* pixels = scaled.Pixels)
            {
                for (int y = 0; y < scaled.Height; y++)
                {
                    int screenY = destY + y;
                    if (screenY < 0 || screenY >= bitmapHeight) continue;

                    byte* src = pixels + y * scaled.Width * 4;
                    byte* dst = (byte*)pBackBuffer + (long)screenY * stride + (long)destX * 4;

                    for (int x = 0; x < scaled.Width; x++, src += 4, dst += 4)
                    {
                        int screenX = destX + x;
                        if (screenX < 0 || screenX >= bitmapWidth) continue;

                        int alpha = src[3];
                        if (alpha == 0) continue;

                        if (alpha == 255)
                        {
                            dst[0] = src[0];
                            dst[1] = src[1];
                            dst[2] = src[2];
                        }
                        else
                        {
                            // Source is premultiplied: out = src + dst * (1 - alpha)
                            int inverse = 255 - alpha;
                            dst[0] = (byte)(src[0] + dst[0] * inverse / 255);
                            dst[1] = (byte)(src[1] + dst[1] * inverse / 255);
                            dst[2] = (byte)(src[2] + dst[2] * inverse / 255);
                        }
                    }
                }
            }
        }

        private unsafe void DrawPixel(IntPtr pBackBuffer, int stride, int x, int y, Color color)
        {
            if (x >= 0 && x < bitmap.PixelWidth && y >= 0 && y < bitmap.PixelHeight)
            {
                byte* pixel = (byte*)pBackBuffer + y * stride + x * 4;
                pixel[0] = color.B;
                pixel[1] = color.G;
                pixel[2] = color.R;
                pixel[3] = 255;
            }
        }

        private unsafe void DrawColorRing(IntPtr pBackBuffer, int stride, int startX, int startY, Color color)
        {
            int centerX = startX + tileSize / 2;
            int centerY = startY + tileSize / 2;
            int outerRadius = (int)((tileSize / 2.0 - 1) * 0.95);
            int innerRadius = outerRadius - 3; // Ring thickness of 3 pixels

            for (int py = -outerRadius; py <= outerRadius; py++)
            {
                for (int px = -outerRadius; px <= outerRadius; px++)
                {
                    int distanceSquared = px * px + py * py;

                    // Check if pixel is within the ring (between inner and outer radius)
                    if (distanceSquared <= outerRadius * outerRadius &&
                        distanceSquared >= innerRadius * innerRadius)
                    {
                        int screenX = centerX + px;
                        int screenY = centerY + py;

                        if (screenX >= startX && screenX < startX + tileSize &&
                            screenY >= startY && screenY < startY + tileSize)
                        {
                            byte* pixel = (byte*)pBackBuffer + screenY * stride + screenX * 4;
                            pixel[0] = color.B;
                            pixel[1] = color.G;
                            pixel[2] = color.R;
                            pixel[3] = 255;
                        }
                    }
                }
            }
        }

        private unsafe void DrawCircle(IntPtr pBackBuffer, int stride, int startX, int startY, Color color)
        {
            int centerX = startX + tileSize / 2;
            int centerY = startY + tileSize / 2;
            int radius = (int)((tileSize / 2.0 - 2) * 0.8);

            for (int py = -radius; py <= radius; py++)
            {
                for (int px = -radius; px <= radius; px++)
                {
                    if (px * px + py * py <= radius * radius)
                    {
                        int screenX = centerX + px;
                        int screenY = centerY + py;

                        if (screenX >= startX && screenX < startX + tileSize &&
                            screenY >= startY && screenY < startY + tileSize)
                        {
                            byte* pixel = (byte*)pBackBuffer + screenY * stride + screenX * 4;
                            pixel[0] = color.B;
                            pixel[1] = color.G;
                            pixel[2] = color.R;
                            pixel[3] = 255;
                        }
                    }
                }
            }
        }

        private unsafe void DrawTriangle(IntPtr pBackBuffer, int stride, int startX, int startY, Color color)
        {
            int centerX = startX + tileSize / 2;
            int margin = (int)(2 * iconScale);
            int topY = startY + margin;
            int bottomY = startY + tileSize - margin;
            int leftX = startX + margin;
            int rightX = startX + tileSize - margin;

            for (int y = topY; y <= bottomY; y++)
            {
                float ratio = (float)(y - topY) / (bottomY - topY);
                int halfWidth = (int)((rightX - leftX) / 2 * ratio);

                for (int x = centerX - halfWidth; x <= centerX + halfWidth; x++)
                {
                    if (x >= startX && x < startX + tileSize &&
                        y >= startY && y < startY + tileSize)
                    {
                        byte* pixel = (byte*)pBackBuffer + y * stride + x * 4;
                        pixel[0] = color.B;
                        pixel[1] = color.G;
                        pixel[2] = color.R;
                        pixel[3] = 255;
                    }
                }
            }
        }

        private unsafe void DrawDiamond(IntPtr pBackBuffer, int stride, int startX, int startY, Color color)
        {
            int centerX = startX + tileSize / 2;
            int centerY = startY + tileSize / 2;
            int halfSize = (int)((tileSize / 2.0 - 2) * 0.8);

            for (int py = -halfSize; py <= halfSize; py++)
            {
                int width = halfSize - Math.Abs(py);
                for (int px = -width; px <= width; px++)
                {
                    int screenX = centerX + px;
                    int screenY = centerY + py;

                    if (screenX >= startX && screenX < startX + tileSize &&
                        screenY >= startY && screenY < startY + tileSize)
                    {
                        byte* pixel = (byte*)pBackBuffer + screenY * stride + screenX * 4;
                        pixel[0] = color.B;
                        pixel[1] = color.G;
                        pixel[2] = color.R;
                        pixel[3] = 255;
                    }
                }
            }
        }

        private unsafe void DrawHighlight(IntPtr pBackBuffer, int stride, int x, int y, Color color)
        {
            int thickness = 2;

            for (int t = 0; t < thickness; t++)
            {
                for (int px = 0; px < tileSize; px++)
                {
                    byte* pixelTop = (byte*)pBackBuffer + (y + t) * stride + (x + px) * 4;
                    pixelTop[0] = color.B;
                    pixelTop[1] = color.G;
                    pixelTop[2] = color.R;
                    pixelTop[3] = 255;

                    byte* pixelBottom = (byte*)pBackBuffer + (y + tileSize - 1 - t) * stride + (x + px) * 4;
                    pixelBottom[0] = color.B;
                    pixelBottom[1] = color.G;
                    pixelBottom[2] = color.R;
                    pixelBottom[3] = 255;
                }

                for (int py = 0; py < tileSize; py++)
                {
                    byte* pixelLeft = (byte*)pBackBuffer + (y + py) * stride + (x + t) * 4;
                    pixelLeft[0] = color.B;
                    pixelLeft[1] = color.G;
                    pixelLeft[2] = color.R;
                    pixelLeft[3] = 255;

                    byte* pixelRight = (byte*)pBackBuffer + (y + py) * stride + (x + tileSize - 1 - t) * 4;
                    pixelRight[0] = color.B;
                    pixelRight[1] = color.G;
                    pixelRight[2] = color.R;
                    pixelRight[3] = 255;
                }
            }
        }

        private unsafe void DrawAttackRangeHighlight(IntPtr pBackBuffer, int stride, int x, int y, Color tintColor)
        {
            // Semi-transparent red tint over the tile
            for (int py = 0; py < tileSize; py++)
            {
                for (int px = 0; px < tileSize; px++)
                {
                    int screenX = x + px;
                    int screenY = y + py;

                    byte* pixel = (byte*)pBackBuffer + screenY * stride + screenX * 4;
                    
                    // Blend existing color with red tint (30% red overlay)
                    pixel[0] = (byte)Math.Min(255, pixel[0] * 0.7 + tintColor.B * 0.3);
                    pixel[1] = (byte)Math.Min(255, pixel[1] * 0.7 + tintColor.G * 0.3);
                    pixel[2] = (byte)Math.Min(255, pixel[2] * 0.7 + tintColor.R * 0.3);
                }
            }
        }

        private unsafe void DrawAttackRangeCircle(IntPtr pBackBuffer, int stride, int centerTileX, int centerTileY, int rangeInTiles, Color color)
        {
            // Draw a thin circle around the attack range
            // Using tile-based coordinates, draw at the edge of range

            int pixelRadius = rangeInTiles * tileSize + tileSize / 2;
            int centerX = centerTileX * tileSize + tileSize / 2;
            int centerY = centerTileY * tileSize + tileSize / 2;

            // Draw circle outline using Bresenham-style approach
            for (int angle = 0; angle < 360; angle++)
            {
                double radians = angle * Math.PI / 180.0;
                int px = centerX + (int)(pixelRadius * Math.Cos(radians));
                int py = centerY + (int)(pixelRadius * Math.Sin(radians));

                // Draw a small dot at each point (thickness of 2 pixels)
                for (int dx = -1; dx <= 1; dx++)
                {
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        int screenX = px + dx;
                        int screenY = py + dy;

                        if (screenX >= 0 && screenX < bitmap.PixelWidth &&
                            screenY >= 0 && screenY < bitmap.PixelHeight)
                        {
                            byte* pixel = (byte*)pBackBuffer + screenY * stride + screenX * 4;
                            pixel[0] = color.B;
                            pixel[1] = color.G;
                            pixel[2] = color.R;
                            pixel[3] = 255;
                        }
                    }
                }
            }
        }

        private unsafe void DrawBorder(IntPtr pBackBuffer, int stride, int x, int y, int width, int height, Color color)
        {
            for (int px = 0; px < width; px++)
            {
                byte* pixelTop = (byte*)pBackBuffer + y * stride + (x + px) * 4;
                pixelTop[0] = color.B;
                pixelTop[1] = color.G;
                pixelTop[2] = color.R;
                pixelTop[3] = 255;

                byte* pixelBottom = (byte*)pBackBuffer + (y + height - 1) * stride + (x + px) * 4;
                pixelBottom[0] = color.B;
                pixelBottom[1] = color.G;
                pixelBottom[2] = color.R;
                pixelBottom[3] = 255;
            }

            for (int py = 0; py < height; py++)
            {
                byte* pixelLeft = (byte*)pBackBuffer + (y + py) * stride + x * 4;
                pixelLeft[0] = color.B;
                pixelLeft[1] = color.G;
                pixelLeft[2] = color.R;
                pixelLeft[3] = 255;

                byte* pixelRight = (byte*)pBackBuffer + (y + py) * stride + (x + width - 1) * 4;
                pixelRight[0] = color.B;
                pixelRight[1] = color.G;
                pixelRight[2] = color.R;
                pixelRight[3] = 255;
            }
        }

        private Color GetTerrainColor(TerrainType terrain)
        {
            return terrain switch
            {
                TerrainType.Ocean => OceanColor,
                TerrainType.CoastalWater => CoastalWaterColor,
                TerrainType.Land => LandColor,
                TerrainType.Plains => PlainsColor,
                TerrainType.Forest => ForestColor,
                TerrainType.Hills => HillsColor,
                TerrainType.Mountain => MountainColor,
                _ => LandColor
            };
        }

        private Color GetPlayerColor(int playerId)
        {
            if (playerId < 0 || playerId >= PlayerColors.Length)
                return Colors.Gray;

            return PlayerColors[playerId];
        }

        private int GetAttackRange(Unit unit)
        {
            if (unit is Artillery artillery)
                return artillery.AttackRange;
            
            // Most units have melee range (adjacent tiles only)
            return 1;
        }

        private bool IsInAttackRange(TilePosition from, TilePosition to, int range)
        {
            // Melee reaches all eight neighbours (the attack check in MainWindow uses the
            // larger of dx and dy), so a diagonal enemy must be tinted too. Longer ranges
            // (artillery) keep the Manhattan measure they have always used.
            int dx = Math.Abs(from.X - to.X);
            int dy = Math.Abs(from.Y - to.Y);
            int distance = range <= 1 ? Math.Max(dx, dy) : dx + dy;
            return distance <= range && distance > 0;
        }

        // A plank deck with rails, laid across the water in the direction of the land it joins.
        private unsafe void RenderBridge(IntPtr pBackBuffer, int stride, int tileX, int tileY, bool dimmed)
        {
            float ox = tileX * tileSize, oy = tileY * tileSize, ts = tileSize;

            // On a water tile the coast mask marks land neighbours: land to the west or east
            // means the deck runs west-east; otherwise north-south.
            byte mask = coastMask[tileX, tileY];
            bool horizontal = (mask & (TerrainTextures.W | TerrainTextures.E)) != 0
                           || (mask & (TerrainTextures.N | TerrainTextures.S)) == 0;

            float k = dimmed ? 0.5f : 1f;
            Color deck = Color.FromRgb((byte)(168 * k), (byte)(122 * k), (byte)(74 * k));
            Color plank = Color.FromRgb((byte)(120 * k), (byte)(82 * k), (byte)(46 * k));
            Color rail = Color.FromRgb((byte)(84 * k), (byte)(56 * k), (byte)(32 * k));

            float half = ts * 0.21f;             // half the deck's width
            float mid = ts / 2f;
            float railWidth = Math.Max(1f, ts * 0.06f);
            int planks = Math.Max(3, tileSize / 5);

            if (horizontal)
            {
                FillRectBlend(pBackBuffer, stride, ox, oy + mid - half, ts, half * 2, deck, 1f);
                for (int i = 1; i < planks; i++)
                    DrawLine(pBackBuffer, stride, ox + ts * i / planks, oy + mid - half, ox + ts * i / planks, oy + mid + half, 1f, plank, 0.8f);
                FillRectBlend(pBackBuffer, stride, ox, oy + mid - half - railWidth, ts, railWidth, rail, 1f);
                FillRectBlend(pBackBuffer, stride, ox, oy + mid + half, ts, railWidth, rail, 1f);
            }
            else
            {
                FillRectBlend(pBackBuffer, stride, ox + mid - half, oy, half * 2, ts, deck, 1f);
                for (int i = 1; i < planks; i++)
                    DrawLine(pBackBuffer, stride, ox + mid - half, oy + ts * i / planks, ox + mid + half, oy + ts * i / planks, 1f, plank, 0.8f);
                FillRectBlend(pBackBuffer, stride, ox + mid - half - railWidth, oy, railWidth, ts, rail, 1f);
                FillRectBlend(pBackBuffer, stride, ox + mid + half, oy, railWidth, ts, rail, 1f);
            }
        }

        // ───────────────────────── markers drawn over tiles ─────────────────────────

        // Pit-head emblem for a mine: a pick-axe on a dark disc inside the owner ring. Mines
        // have no sprite; this replaces the pick character MainWindow used to float over the tile.
        private unsafe void DrawMineEmblem(IntPtr pBackBuffer, int stride, int ox, int oy, Mine mine)
        {
            float ts = tileSize;
            float cx = ox + ts * 0.5f, cy = oy + ts * 0.5f;

            FillDisc(pBackBuffer, stride, cx, cy, ts * 0.31f, Color.FromRgb(30, 26, 22), 0.66f);

            // Handle, bottom-left to top-right
            DrawLine(pBackBuffer, stride, ox + ts * 0.33f, oy + ts * 0.70f, ox + ts * 0.62f, oy + ts * 0.38f,
                Math.Max(1.5f, ts * 0.075f), Color.FromRgb(158, 110, 62), 1f);

            // Head: a shallow arc across the top of the handle
            float headWidth = Math.Max(1.5f, ts * 0.085f);
            Color steel = Color.FromRgb(210, 216, 224);
            DrawLine(pBackBuffer, stride, ox + ts * 0.40f, oy + ts * 0.30f, ox + ts * 0.61f, oy + ts * 0.33f, headWidth, steel, 1f);
            DrawLine(pBackBuffer, stride, ox + ts * 0.61f, oy + ts * 0.33f, ox + ts * 0.71f, oy + ts * 0.54f, headWidth, steel, 1f);

            // The owner sees at a glance which of their mines has lost its supply line
            if (mine.OwnerId == _viewerId && !mine.IsConnected)
            {
                float bx = ox + ts * 0.25f, by = oy + ts * 0.76f, br = Math.Max(2.5f, ts * 0.15f);
                FillDisc(pBackBuffer, stride, bx, by, br, Color.FromRgb(222, 44, 44), 1f);
                DrawLine(pBackBuffer, stride, bx - br * 0.55f, by, bx + br * 0.55f, by, Math.Max(1f, br * 0.36f), Colors.White, 1f);
            }
        }

        // Small markers that sit around a unit's sprite: a role badge for units that borrow
        // another unit's picture, a life bar when damaged, a rest marker, and stack pips.
        private unsafe void RenderUnitMarkers(IntPtr pBackBuffer, int stride, int tileX, int tileY, Unit unit,
                                              int stackCount, bool onStructure, Player viewer)
        {
            float ox = tileX * tileSize, oy = tileY * tileSize, ts = tileSize;
            bool own = unit.OwnerId == viewer.PlayerId;
            bool disguised = unit is Spy spy && !spy.IsRevealed && !own;

            // Role badge, bottom-right
            if (unit is Tanker || unit is Transport || unit is ASATSatellite)
            {
                float cx = ox + ts * 0.77f, cy = oy + ts * 0.77f, r = Math.Max(3f, ts * 0.2f);
                FillDisc(pBackBuffer, stride, cx, cy, r, Color.FromRgb(18, 24, 38), 0.92f);
                DrawRing(pBackBuffer, stride, cx, cy, r, 1f, Colors.White, 0.75f);

                if (unit is Tanker)
                {
                    // Fuel drop
                    Color fuel = Color.FromRgb(255, 178, 44);
                    FillDisc(pBackBuffer, stride, cx, cy + r * 0.22f, r * 0.44f, fuel, 1f);
                    FillPolygon(pBackBuffer, stride, fuel, 1f,
                        cx, cy - r * 0.68f, cx - r * 0.42f, cy + r * 0.14f, cx + r * 0.42f, cy + r * 0.14f);
                }
                else if (unit is Transport)
                {
                    // Cargo crate
                    float h = r * 0.5f;
                    FillRectBlend(pBackBuffer, stride, cx - h, cy - h, h * 2, h * 2, Color.FromRgb(216, 172, 112), 1f);
                    Color strap = Color.FromRgb(104, 72, 40);
                    DrawLine(pBackBuffer, stride, cx - h, cy, cx + h, cy, 1f, strap, 1f);
                    DrawLine(pBackBuffer, stride, cx, cy - h, cx, cy + h, 1f, strap, 1f);
                }
                else
                {
                    // Crosshair
                    Color sight = Color.FromRgb(255, 84, 84);
                    DrawRing(pBackBuffer, stride, cx, cy, r * 0.5f, 1.2f, sight, 1f);
                    DrawLine(pBackBuffer, stride, cx - r * 0.8f, cy, cx + r * 0.8f, cy, 1f, sight, 1f);
                    DrawLine(pBackBuffer, stride, cx, cy - r * 0.8f, cx, cy + r * 0.8f, 1f, sight, 1f);
                }
            }

            if (unit is Satellite)
                return; // nothing else applies in orbit

            // What the viewer's own transport or carrier has aboard: one small amber pip per
            // unit, down the left edge. An opponent's load is not shown.
            if (own)
            {
                int aboard = unit is Transport transport ? transport.LoadedUnits.Count
                           : unit is Carrier carrier ? carrier.DockedAircraft.Count : 0;
                float size = Math.Max(2f, MathF.Round(ts / 10f));
                for (int i = 0; i < aboard; i++)
                {
                    float py = oy + ts - 3f - (i + 1) * (size + 1f);
                    FillRectBlend(pBackBuffer, stride, ox + 1, py - 1, size + 2, size + 2, Color.FromRgb(10, 10, 10), 0.9f);
                    FillRectBlend(pBackBuffer, stride, ox + 2, py, size, size, Color.FromRgb(255, 190, 60), 1f);
                }
            }

            // Life bar when damaged. On a structure tile it sits at the top, because the
            // structure's own damage bar uses the bottom.
            if (unit.MaxLife > 0 && unit.Life < unit.MaxLife)
            {
                float fraction = Math.Max(0f, unit.Life / (float)unit.MaxLife);
                float barHeight = Math.Max(2f, ts / 10f);
                float barWidth = ts - 8f;
                float bx = ox + 4f, by = onStructure ? oy + 2f : oy + ts - barHeight - 2f;
                Color fill = fraction > 0.5f ? Color.FromRgb(0, 235, 60)
                           : fraction > 0.25f ? Color.FromRgb(255, 226, 40)
                           : Color.FromRgb(255, 70, 50);
                FillRectBlend(pBackBuffer, stride, bx - 1, by - 1, barWidth + 2, barHeight + 2, Color.FromRgb(10, 10, 10), 0.85f);
                FillRectBlend(pBackBuffer, stride, bx, by, barWidth, barHeight, Color.FromRgb(96, 12, 12), 1f);
                FillRectBlend(pBackBuffer, stride, bx, by, Math.Max(1f, barWidth * fraction), barHeight, fill, 1f);
            }

            // Submerged marker, top-right: two wave lines. Own boats only; an enemy's submerged
            // submarine is either not drawn at all or, once detected, drawn like any other.
            if (own && unit is Submarine { IsSubmerged: true })
            {
                float cx = ox + ts * 0.79f, cy = oy + ts * 0.21f, r = Math.Max(3f, ts * 0.17f);
                FillDisc(pBackBuffer, stride, cx, cy, r, Color.FromRgb(12, 52, 96), 0.92f);
                float a = r * 0.6f, w = Math.Max(1f, r * 0.24f);
                DrawLine(pBackBuffer, stride, cx - a, cy - r * 0.25f, cx + a, cy - r * 0.25f, w, Color.FromRgb(120, 220, 255), 1f);
                DrawLine(pBackBuffer, stride, cx - a, cy + r * 0.3f, cx + a, cy + r * 0.3f, w, Color.FromRgb(120, 220, 255), 1f);
            }

            // Rest marker, top-left: "z" asleep, a ringed dot on sentry. Own units only -
            // an opponent's orders are not public.
            if (own && unit.IsAsleep)
            {
                float cx = ox + ts * 0.21f, cy = oy + ts * 0.21f, r = Math.Max(3f, ts * 0.17f);
                FillDisc(pBackBuffer, stride, cx, cy, r, Color.FromRgb(18, 24, 38), 0.9f);
                if (unit.IsSleeping)
                {
                    float a = r * 0.5f, w = Math.Max(1f, r * 0.28f);
                    DrawLine(pBackBuffer, stride, cx - a, cy - a, cx + a, cy - a, w, Colors.White, 1f);
                    DrawLine(pBackBuffer, stride, cx + a, cy - a, cx - a, cy + a, w, Colors.White, 1f);
                    DrawLine(pBackBuffer, stride, cx - a, cy + a, cx + a, cy + a, w, Colors.White, 1f);
                }
                else
                {
                    DrawRing(pBackBuffer, stride, cx, cy, r * 0.58f, Math.Max(1f, r * 0.24f), Colors.White, 1f);
                    FillDisc(pBackBuffer, stride, cx, cy, r * 0.2f, Colors.White, 1f);
                }
            }

            // Stack pips, top centre: one per unit on the tile (the map draws only one sprite)
            if (stackCount > 1 && !disguised)
            {
                int pips = Math.Min(stackCount, 5);
                float size = Math.Max(2f, MathF.Round(ts / 9f));
                float gap = Math.Max(1f, size / 3f);
                float total = pips * size + (pips - 1) * gap;
                float px = ox + (ts - total) / 2f, py = oy + 2f;
                Color color = GetPlayerColor(unit.OwnerId);
                for (int i = 0; i < pips; i++, px += size + gap)
                {
                    FillRectBlend(pBackBuffer, stride, px - 1, py - 1, size + 2, size + 2, Color.FromRgb(10, 10, 10), 0.9f);
                    // A white last pip means "five or more"
                    FillRectBlend(pBackBuffer, stride, px, py, size, size, i == 4 && stackCount > 5 ? Colors.White : color, 1f);
                }
            }
        }

        // ───────────────────────── blended primitives ─────────────────────────
        // All of these clip to the bitmap and blend over what is already drawn. Coordinates
        // are in bitmap pixels; edges are anti-aliased by coverage.

        private unsafe void BlendPixel(IntPtr pBackBuffer, int stride, int x, int y, Color color, float alpha)
        {
            if (alpha <= 0f || x < 0 || y < 0 || x >= bitmap.PixelWidth || y >= bitmap.PixelHeight)
                return;
            if (alpha > 1f) alpha = 1f;

            byte* pixel = (byte*)pBackBuffer + (long)y * stride + (long)x * 4;
            pixel[0] = (byte)(pixel[0] + (color.B - pixel[0]) * alpha);
            pixel[1] = (byte)(pixel[1] + (color.G - pixel[1]) * alpha);
            pixel[2] = (byte)(pixel[2] + (color.R - pixel[2]) * alpha);
        }

        private void FillRectBlend(IntPtr pBackBuffer, int stride, float x, float y, float width, float height, Color color, float alpha)
        {
            int x0 = (int)MathF.Round(x), y0 = (int)MathF.Round(y);
            int x1 = (int)MathF.Round(x + width), y1 = (int)MathF.Round(y + height);
            for (int py = y0; py < y1; py++)
                for (int px = x0; px < x1; px++)
                    BlendPixel(pBackBuffer, stride, px, py, color, alpha);
        }

        private void FillDisc(IntPtr pBackBuffer, int stride, float cx, float cy, float radius, Color color, float alpha)
        {
            int x0 = (int)MathF.Floor(cx - radius - 1), x1 = (int)MathF.Ceiling(cx + radius + 1);
            int y0 = (int)MathF.Floor(cy - radius - 1), y1 = (int)MathF.Ceiling(cy + radius + 1);
            for (int py = y0; py <= y1; py++)
                for (int px = x0; px <= x1; px++)
                {
                    float dx = px + 0.5f - cx, dy = py + 0.5f - cy;
                    float coverage = radius - MathF.Sqrt(dx * dx + dy * dy) + 0.5f;
                    if (coverage > 0f) BlendPixel(pBackBuffer, stride, px, py, color, alpha * Math.Min(1f, coverage));
                }
        }

        private void DrawRing(IntPtr pBackBuffer, int stride, float cx, float cy, float radius, float width, Color color, float alpha)
        {
            float reach = radius + width;
            int x0 = (int)MathF.Floor(cx - reach - 1), x1 = (int)MathF.Ceiling(cx + reach + 1);
            int y0 = (int)MathF.Floor(cy - reach - 1), y1 = (int)MathF.Ceiling(cy + reach + 1);
            for (int py = y0; py <= y1; py++)
                for (int px = x0; px <= x1; px++)
                {
                    float dx = px + 0.5f - cx, dy = py + 0.5f - cy;
                    float coverage = width / 2f - MathF.Abs(MathF.Sqrt(dx * dx + dy * dy) - radius) + 0.5f;
                    if (coverage > 0f) BlendPixel(pBackBuffer, stride, px, py, color, alpha * Math.Min(1f, coverage));
                }
        }

        private void DrawLine(IntPtr pBackBuffer, int stride, float xa, float ya, float xb, float yb, float width, Color color, float alpha)
        {
            float reach = width / 2f + 1f;
            int x0 = (int)MathF.Floor(Math.Min(xa, xb) - reach), x1 = (int)MathF.Ceiling(Math.Max(xa, xb) + reach);
            int y0 = (int)MathF.Floor(Math.Min(ya, yb) - reach), y1 = (int)MathF.Ceiling(Math.Max(ya, yb) + reach);
            float vx = xb - xa, vy = yb - ya;
            float lengthSquared = vx * vx + vy * vy;

            for (int py = y0; py <= y1; py++)
                for (int px = x0; px <= x1; px++)
                {
                    float wx = px + 0.5f - xa, wy = py + 0.5f - ya;
                    float t = lengthSquared <= 0f ? 0f : Math.Clamp((wx * vx + wy * vy) / lengthSquared, 0f, 1f);
                    float dx = wx - vx * t, dy = wy - vy * t;
                    float coverage = width / 2f - MathF.Sqrt(dx * dx + dy * dy) + 0.5f;
                    if (coverage > 0f) BlendPixel(pBackBuffer, stride, px, py, color, alpha * Math.Min(1f, coverage));
                }
        }

        // Even-odd fill of a small polygon given as x,y pairs; 2x2 samples per pixel.
        private void FillPolygon(IntPtr pBackBuffer, int stride, Color color, float alpha, params float[] points)
        {
            int count = points.Length / 2;
            float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
            for (int i = 0; i < count; i++)
            {
                minX = Math.Min(minX, points[i * 2]); maxX = Math.Max(maxX, points[i * 2]);
                minY = Math.Min(minY, points[i * 2 + 1]); maxY = Math.Max(maxY, points[i * 2 + 1]);
            }

            for (int py = (int)MathF.Floor(minY); py <= (int)MathF.Ceiling(maxY); py++)
                for (int px = (int)MathF.Floor(minX); px <= (int)MathF.Ceiling(maxX); px++)
                {
                    int hits = 0;
                    for (int sample = 0; sample < 4; sample++)
                    {
                        float sx = px + ((sample & 1) == 0 ? 0.25f : 0.75f);
                        float sy = py + ((sample & 2) == 0 ? 0.25f : 0.75f);
                        bool inside = false;
                        for (int i = 0, j = count - 1; i < count; j = i++)
                        {
                            float xi = points[i * 2], yi = points[i * 2 + 1], xj = points[j * 2], yj = points[j * 2 + 1];
                            if ((yi > sy) != (yj > sy) && sx < (xj - xi) * (sy - yi) / (yj - yi) + xi)
                                inside = !inside;
                        }
                        if (inside) hits++;
                    }
                    if (hits > 0) BlendPixel(pBackBuffer, stride, px, py, color, alpha * hits / 4f);
                }
        }
    }
}
