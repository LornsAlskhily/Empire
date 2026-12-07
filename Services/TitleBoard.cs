using System;
using System.Linq;
using System.Windows.Media.Imaging;

namespace EmpireGame
{
    /// <summary>
    /// The picture behind the splash screen and the Start Game dialog: a small made-up
    /// stretch of the game world (land, sea, forests, mountains, a few cities and units in
    /// the players' colours) drawn by the real MapRenderer, so it looks like the board the
    /// player is about to play on because it is drawn the same way.
    ///
    /// It is its own throwaway Game, not a generated one: the map generator lives in
    /// MainWindow, and making a MainWindow to borrow it would put a stray main window into
    /// Application.Windows, which App.OnStartup counts to decide whether to show the game.
    ///
    /// Drawn once per run and kept (Picture): the splash and the form share it.
    /// </summary>
    public static class TitleBoard
    {
        public const int Width = 48, Height = 30, TileSize = 32;

        private static BitmapSource picture;
        private static bool failed;

        /// <summary>
        /// The board for this run, drawn the first time it is asked for. Null if it could not
        /// be drawn (a missing sprite file, say): the splash and the form then show their plain
        /// dark background. A decoration must never be the reason the game does not open.
        /// </summary>
        public static BitmapSource Picture
        {
            get
            {
                if (picture != null || failed) return picture;
                try { picture = Draw(Random.Shared.Next(1, int.MaxValue)); }
                catch (Exception) { failed = true; }
                return picture;
            }
        }

        /// <summary>A board from a given seed. The same seed gives the same board.</summary>
        public static BitmapSource Draw(int seed)
        {
            Game game = Build(seed);
            var renderer = new MapRenderer(game, TileSize) { ShowGrid = true };
            WriteableBitmap drawn = renderer.RenderMap(game.Players[0]);
            BitmapSource kept = drawn.Clone();
            kept.Freeze();
            return kept;
        }

        /// <summary>The game behind a board: terrain, coasts, a few cities, bases and units, all in view.</summary>
        public static Game Build(int seed)
        {
            var random = new Random(seed);
            var game = new Game(Width, Height, 4, 0, 0, 0);
            Map map = game.Map;

            // Terrain from two octaves of value noise: low is sea, high is mountain
            double[,] coarse = Lattice(random, 7, 5), fine = Lattice(random, 15, 10);
            for (int x = 0; x < Width; x++)
                for (int y = 0; y < Height; y++)
                {
                    double u = x / (double)(Width - 1), v = y / (double)(Height - 1);
                    double height = 0.7 * Sample(coarse, u, v) + 0.3 * Sample(fine, u, v);
                    double wood = Sample(fine, 1 - u, v);
                    TerrainType terrain = height < 0.42 ? TerrainType.Ocean
                                        : height > 0.80 ? TerrainType.Mountain
                                        : height > 0.70 ? TerrainType.Hills
                                        : wood > 0.62 ? TerrainType.Forest
                                        : height < 0.50 ? TerrainType.Land
                                        : TerrainType.Plains;
                    map.GetTile(new TilePosition(x, y)).Terrain = terrain;
                }
            for (int x = 0; x < Width; x++)
                for (int y = 0; y < Height; y++)
                {
                    Tile tile = map.GetTile(new TilePosition(x, y));
                    if (tile.Terrain == TerrainType.Ocean && tile.IsCoastalWater(map))
                        tile.Terrain = TerrainType.CoastalWater;
                }

            // A city for each player, far apart, with a base, a mine and a few units near it
            var land = Enumerable.Range(0, Width * Height)
                .Select(i => new TilePosition(i % Width, i / Width))
                .Where(p => p.X > 1 && p.Y > 1 && p.X < Width - 2 && p.Y < Height - 2)
                .Where(p => { var t = map.GetTile(p).Terrain; return t == TerrainType.Plains || t == TerrainType.Land; })
                .OrderBy(_ => random.Next()).ToList();

            var cities = new System.Collections.Generic.List<TilePosition>();
            foreach (TilePosition spot in land)
            {
                if (cities.Count == game.Players.Count) break;
                if (cities.Any(c => Math.Max(Math.Abs(c.X - spot.X), Math.Abs(c.Y - spot.Y)) < 12)) continue;
                cities.Add(spot);
            }

            Type[] garrison = { typeof(Army), typeof(Tank), typeof(Artillery), typeof(Army) };
            for (int owner = 0; owner < cities.Count; owner++)
            {
                TilePosition home = cities[owner];
                Place(game, typeof(City), owner, home);

                var near = land.Where(p => !p.Equals(home) && map.GetTile(p).Structure == null && map.GetTile(p).Units.Count == 0
                                           && Math.Max(Math.Abs(p.X - home.X), Math.Abs(p.Y - home.Y)) is >= 2 and <= 5).ToList();
                if (near.Count > 0) Place(game, typeof(Base), owner, near[0]);
                for (int i = 0; i < garrison.Length && i + 1 < near.Count; i++)
                {
                    var unit = (Unit)Activator.CreateInstance(garrison[i]);
                    if (!map.GetTile(near[i + 1]).CanUnitEnter(unit) || map.GetTile(near[i + 1]).Structure != null) continue;
                    unit.UnitId = game.NextUnitId();
                    unit.OwnerId = owner;
                    unit.Position = near[i + 1];
                    game.Players[owner].Units.Add(unit);
                    map.GetTile(unit.Position).Units.Add(unit);
                }
            }

            // A ship and a plane or two, so the sea and the sky are not empty
            var sea = Enumerable.Range(0, Width * Height).Select(i => new TilePosition(i % Width, i / Width))
                .Where(p => map.GetTile(p).Terrain == TerrainType.CoastalWater).OrderBy(_ => random.Next()).Take(3).ToList();
            Type[] ships = { typeof(Destroyer), typeof(Battleship), typeof(Transport) };
            for (int i = 0; i < sea.Count; i++)
                Drop(game, (Unit)Activator.CreateInstance(ships[i]), i % game.Players.Count, sea[i]);
            var sky = land.Skip(land.Count / 2).Where(p => map.GetTile(p).Units.Count == 0 && map.GetTile(p).Structure == null).Take(2).ToList();
            for (int i = 0; i < sky.Count; i++)
                Drop(game, i == 0 ? new Fighter() : new Bomber(), (i + 1) % game.Players.Count, sky[i]);

            // Everything in view of the player whose eyes the board is drawn through
            for (int x = 0; x < Width; x++)
                for (int y = 0; y < Height; y++)
                    game.Players[0].FogOfWar[new TilePosition(x, y)] = VisibilityLevel.Visible;
            return game;
        }

        private static void Place(Game game, Type type, int owner, TilePosition at)
        {
            Structure structure = game.CreateStructure(type, at, owner);
            game.Players[owner].Structures.Add(structure);
            Tile tile = game.Map.GetTile(at);
            tile.Structure = structure;
            tile.OwnerId = owner;
        }

        private static void Drop(Game game, Unit unit, int owner, TilePosition at)
        {
            unit.UnitId = game.NextUnitId();
            unit.OwnerId = owner;
            unit.Position = at;
            game.Players[owner].Units.Add(unit);
            game.Map.GetTile(at).Units.Add(unit);
        }

        private static double[,] Lattice(Random random, int w, int h)
        {
            var values = new double[w, h];
            for (int x = 0; x < w; x++)
                for (int y = 0; y < h; y++)
                    values[x, y] = random.NextDouble();
            return values;
        }

        // Smoothly interpolated value noise over a lattice, at u, v in 0..1
        private static double Sample(double[,] lattice, double u, double v)
        {
            int w = lattice.GetLength(0) - 1, h = lattice.GetLength(1) - 1;
            double fx = u * w, fy = v * h;
            int x0 = Math.Min((int)fx, w - 1), y0 = Math.Min((int)fy, h - 1);
            double tx = Smooth(fx - x0), ty = Smooth(fy - y0);
            double top = lattice[x0, y0] + (lattice[x0 + 1, y0] - lattice[x0, y0]) * tx;
            double bottom = lattice[x0, y0 + 1] + (lattice[x0 + 1, y0 + 1] - lattice[x0, y0 + 1]) * tx;
            return top + (bottom - top) * ty;
        }

        private static double Smooth(double t) => t * t * (3 - 2 * t);
    }
}
