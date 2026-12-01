using System;
using System.Collections.Generic;

namespace EmpireGame
{
    /// <summary>
    /// Code-drawn terrain. Builds, once per tile size, a small atlas of tile textures: a few
    /// variants per <see cref="TerrainType"/>, each a block of BGRX pixels the renderer copies
    /// row by row. Nothing here is loaded from disk.
    /// </summary>
    /// <remarks>
    /// Why an atlas rather than shading the map directly: a map can be 9600 px square and is
    /// redrawn in full on every render, so per-pixel procedural shading at render time is not
    /// affordable. The atlas is a few hundred KB whatever the map size, and a tile becomes a
    /// handful of memory copies - cheaper than the flat fill it replaces.
    ///
    /// Continuity: the ground noise is periodic and its lattice values on the tile border are
    /// the same for every variant and terrain, so the grain runs unbroken from tile to tile even
    /// though neighbours use different variants. Features (trees, mounds, peaks) stay inside
    /// their tile.
    ///
    /// Coastlines are composed on demand from a tile's 8-neighbour mask and cached per
    /// (terrain, variant, mask, fog), so the shore costs nothing at render time either.
    /// </remarks>
    internal sealed class TerrainTextures
    {
        public const int Variants = 4;

        // Coast mask bits: set where the neighbour in that direction is the opposite kind
        // (water beside a land tile, land beside a water tile).
        public const byte N = 1, E = 2, S = 4, W = 8, NE = 16, SE = 32, SW = 64, NW = 128;

        private const int TerrainCount = 7;
        private const int BorderSeed = 9001;

        private readonly int size;
        private readonly uint[][] full = new uint[TerrainCount * Variants][];
        private readonly uint[][] dim = new uint[TerrainCount * Variants][];
        private readonly uint[][] hidden = new uint[Variants][];
        private readonly Dictionary<int, uint[]> coastCache = new Dictionary<int, uint[]>();

        public TerrainTextures(int tileSize)
        {
            size = tileSize;

            foreach (TerrainType terrain in Enum.GetValues(typeof(TerrainType)))
            {
                for (int v = 0; v < Variants; v++)
                {
                    var features = new FeatureSet(terrain, v);
                    uint[] block = Generate((u, w) => Shade(terrain, v, features, u, w));
                    full[Index(terrain, v)] = block;
                    dim[Index(terrain, v)] = Dimmed(block);
                }
            }

            for (int v = 0; v < Variants; v++)
            {
                int variant = v;
                hidden[v] = Generate((u, w) =>
                {
                    // Unexplored: near-black with a faint grain, so it reads as "unknown"
                    // rather than as a hole in the window.
                    float n = Noise(u, w, 4, 700 + variant);
                    return new Rgb(13 + n * 7, 15 + n * 8, 21 + n * 10);
                });
            }
        }

        /// <summary>Which variant a map tile uses. Fixed arithmetic, so it never changes between renders or runs.</summary>
        public static int VariantFor(int x, int y) => (int)(Hash(x, y, 17) % Variants);

        public static bool IsWater(TerrainType t) => t == TerrainType.Ocean || t == TerrainType.CoastalWater;

        public uint[] Hidden(int variant) => hidden[variant];

        /// <summary>The pixel block for a tile, with its shoreline if <paramref name="coastMask"/> is non-zero.</summary>
        public uint[] Tile(TerrainType terrain, int variant, bool explored, byte coastMask)
        {
            if (coastMask == 0)
                return (explored ? dim : full)[Index(terrain, variant)];

            int key = ((int)terrain << 12) | (variant << 10) | ((explored ? 1 : 0) << 8) | coastMask;
            if (!coastCache.TryGetValue(key, out var block))
            {
                block = WithCoast(full[Index(terrain, variant)], IsWater(terrain), coastMask);
                if (explored) block = Dimmed(block);
                coastCache[key] = block;
            }
            return block;
        }

        private static int Index(TerrainType terrain, int variant) => (int)terrain * Variants + variant;

        // ───────────────────────── colour helpers ─────────────────────────

        private readonly struct Rgb
        {
            public readonly float R, G, B;
            public Rgb(float r, float g, float b) { R = r; G = g; B = b; }
            public Rgb Scale(float k) => new Rgb(R * k, G * k, B * k);
            public static Rgb Lerp(Rgb a, Rgb b, float t) =>
                new Rgb(a.R + (b.R - a.R) * t, a.G + (b.G - a.G) * t, a.B + (b.B - a.B) * t);
        }

        private static uint Pack(Rgb c) =>
            0xFF000000u | ((uint)Clamp255(c.R) << 16) | ((uint)Clamp255(c.G) << 8) | (uint)Clamp255(c.B);

        private static Rgb Unpack(uint p) => new Rgb((p >> 16) & 0xFF, (p >> 8) & 0xFF, p & 0xFF);

        private static int Clamp255(float v) => v <= 0 ? 0 : v >= 255 ? 255 : (int)(v + 0.5f);
        private static float Clamp01(float v) => v <= 0 ? 0 : v >= 1 ? 1 : v;

        private static float Smooth(float edge0, float edge1, float x)
        {
            float t = Clamp01((x - edge0) / (edge1 - edge0));
            return t * t * (3 - 2 * t);
        }

        // Explored-but-not-visible: drained of colour and darkened.
        private static uint[] Dimmed(uint[] source)
        {
            var result = new uint[source.Length];
            for (int i = 0; i < source.Length; i++)
            {
                Rgb c = Unpack(source[i]);
                float grey = c.R * 0.30f + c.G * 0.59f + c.B * 0.11f;
                result[i] = Pack(Rgb.Lerp(c, new Rgb(grey, grey, grey * 1.08f), 0.45f).Scale(0.52f));
            }
            return result;
        }

        // 2x2 supersampled evaluation of a shading function over the tile.
        private uint[] Generate(Func<float, float, Rgb> shade)
        {
            var block = new uint[size * size];
            for (int py = 0; py < size; py++)
                for (int px = 0; px < size; px++)
                {
                    float r = 0, g = 0, b = 0;
                    for (int s = 0; s < 4; s++)
                    {
                        float u = (px + ((s & 1) == 0 ? 0.25f : 0.75f)) / size;
                        float w = (py + ((s & 2) == 0 ? 0.25f : 0.75f)) / size;
                        Rgb c = shade(u, w);
                        r += c.R; g += c.G; b += c.B;
                    }
                    block[py * size + px] = Pack(new Rgb(r / 4, g / 4, b / 4));
                }
            return block;
        }

        // ───────────────────────── noise ─────────────────────────

        private static uint Hash(int x, int y, int seed)
        {
            unchecked
            {
                uint h = (uint)(x * 374761393 + y * 668265263 + seed * 1442695041);
                h = (h ^ (h >> 13)) * 1274126177u;
                return h ^ (h >> 16);
            }
        }

        private static float Rand01(int x, int y, int seed) => (Hash(x, y, seed) & 0xFFFFFF) / 16777216f;

        // Periodic value noise over the unit tile. Lattice points on the tile border ignore the
        // seed, so every texture shares the same values there and tiles join without a seam.
        private static float Noise(float u, float v, int cells, int seed)
        {
            float gx = u * cells, gy = v * cells;
            int ix = (int)MathF.Floor(gx), iy = (int)MathF.Floor(gy);
            float fx = gx - ix, fy = gy - iy;
            fx = fx * fx * (3 - 2 * fx);
            fy = fy * fy * (3 - 2 * fy);

            float a = Lattice(ix, iy, cells, seed), b = Lattice(ix + 1, iy, cells, seed);
            float c = Lattice(ix, iy + 1, cells, seed), d = Lattice(ix + 1, iy + 1, cells, seed);
            return (a + (b - a) * fx) * (1 - fy) + (c + (d - c) * fx) * fy;
        }

        private static float Lattice(int i, int j, int cells, int seed)
        {
            i = ((i % cells) + cells) % cells;
            j = ((j % cells) + cells) % cells;
            bool border = i == 0 || j == 0;
            return Rand01(i, j, border ? BorderSeed + cells : seed);
        }

        // Periodic 1-D noise along a tile edge; 0.5 at both ends so strips meet at tile corners.
        private static float EdgeNoise(float t, int seed)
        {
            const int cells = 4;
            float g = Clamp01(t) * cells;
            int i = Math.Min((int)g, cells - 1);
            float f = g - i;
            f = f * f * (3 - 2 * f);
            float a = i == 0 ? 0.5f : Rand01(i, 0, seed);
            float b = i + 1 == cells ? 0.5f : Rand01(i + 1, 0, seed);
            return a + (b - a) * f;
        }

        // ───────────────────────── terrain shading ─────────────────────────

        // Per-texture feature positions (tree canopies, mounds, peaks, ripples), fixed by terrain + variant.
        private sealed class FeatureSet
        {
            public readonly float[] X, Y, R;

            public FeatureSet(TerrainType terrain, int variant)
            {
                int seed = (int)terrain * 31 + variant * 7 + 100;
                int count = terrain switch
                {
                    TerrainType.Forest => 8 + variant % 3,
                    TerrainType.Hills => 2 + variant % 2,
                    TerrainType.Mountain => 2,
                    TerrainType.Plains => 6,
                    TerrainType.Land => 5,
                    TerrainType.Ocean => 3,
                    TerrainType.CoastalWater => 4,
                    _ => 0
                };
                X = new float[count]; Y = new float[count]; R = new float[count];
                for (int i = 0; i < count; i++)
                {
                    X[i] = Rand01(i, 1, seed);
                    Y[i] = Rand01(i, 2, seed);
                    R[i] = Rand01(i, 3, seed);
                }
                // Paint back-to-front: features lower on the tile overlap those above them.
                // (X, Y and R are independent random values, so sorting Y alone is enough.)
                Array.Sort(Y);
            }
        }

        private static Rgb Ground(float u, float v, Rgb baseColor, float amplitude, int seed)
        {
            float n = 0.6f * Noise(u, v, 4, seed) + 0.4f * Noise(u, v, 8, seed + 1);
            return baseColor.Scale(1 + (n - 0.5f) * amplitude);
        }

        private static Rgb Shade(TerrainType terrain, int variant, FeatureSet f, float u, float v)
        {
            int seed = (int)terrain * 53 + variant * 11;
            switch (terrain)
            {
                case TerrainType.Ocean: return Water(u, v, f, new Rgb(22, 62, 124), new Rgb(70, 118, 182), 0.26f, 0.24f, seed);
                // Only a little lighter than open ocean: the shallows gradient at the shore does
                // the rest, and a strong step here showed as a blocky band one tile out to sea.
                case TerrainType.CoastalWater: return Water(u, v, f, new Rgb(30, 80, 144), new Rgb(104, 160, 206), 0.22f, 0.16f, seed);
                case TerrainType.Plains: return Grass(u, v, f, new Rgb(112, 156, 84), seed, tufts: true);
                case TerrainType.Land: return Grass(u, v, f, new Rgb(134, 150, 92), seed, tufts: false);
                case TerrainType.Forest: return Forest(u, v, f, seed);
                case TerrainType.Hills: return Hills(u, v, f, seed);
                case TerrainType.Mountain: return Mountain(u, v, f, variant, seed);
                default: return new Rgb(100, 140, 80);
            }
        }

        private static Rgb Water(float u, float v, FeatureSet f, Rgb deep, Rgb crest, float amplitude, float rippleLength, int seed)
        {
            float n = 0.65f * Noise(u, v, 2, seed) + 0.35f * Noise(u, v, 4, seed + 1);
            Rgb c = deep.Scale(1 + (n - 0.5f) * amplitude);

            // Short arched ripples
            for (int i = 0; i < f.X.Length; i++)
            {
                float cx = 0.2f + f.X[i] * 0.6f, cy = 0.15f + f.Y[i] * 0.7f;
                float dx = (u - cx) / rippleLength;
                if (dx < -0.5f || dx > 0.5f) continue;
                float arc = cy - 0.025f * MathF.Cos(dx * MathF.PI);
                float d = MathF.Abs(v - arc);
                float a = (1 - Smooth(0.008f, 0.024f, d)) * (1 - 4 * dx * dx) * 0.55f;
                if (a > 0) c = Rgb.Lerp(c, crest, a);
            }
            return c;
        }

        private static Rgb Grass(float u, float v, FeatureSet f, Rgb baseColor, int seed, bool tufts)
        {
            Rgb c = Ground(u, v, baseColor, 0.22f, seed);
            for (int i = 0; i < f.X.Length; i++)
            {
                float cx = 0.1f + f.X[i] * 0.8f, cy = 0.15f + f.Y[i] * 0.75f;
                if (tufts)
                {
                    // A tuft: three short blades fanning up from one root
                    float dy = cy - v;
                    if (dy < 0 || dy > 0.09f) continue;
                    float spread = dy * 0.5f;
                    float d = MathF.Min(MathF.Abs(u - cx), MathF.Min(MathF.Abs(u - cx - spread), MathF.Abs(u - cx + spread)));
                    float a = (1 - Smooth(0.006f, 0.02f, d)) * 0.45f;
                    if (a > 0) c = Rgb.Lerp(c, new Rgb(70, 112, 52), a);
                }
                else
                {
                    // Dry ground: scattered pebbles
                    float d = MathF.Sqrt((u - cx) * (u - cx) + (v - cy) * (v - cy));
                    float a = (1 - Smooth(0.012f, 0.03f, d)) * 0.5f;
                    if (a > 0) c = Rgb.Lerp(c, new Rgb(104, 104, 80), a);
                }
            }
            return c;
        }

        private static Rgb Forest(float u, float v, FeatureSet f, int seed)
        {
            Rgb c = Ground(u, v, new Rgb(82, 122, 64), 0.22f, seed);
            int count = f.X.Length;

            // Shadows first, so no canopy is darkened by a neighbour's shadow pass
            for (int i = 0; i < count; i++)
            {
                Canopy(f, i, out float cx, out float cy, out float r);
                float sx = u - (cx + r * 0.32f), sy = v - (cy + r * 0.38f);
                float d = MathF.Sqrt(sx * sx + sy * sy) / r;
                float a = (1 - Smooth(0.75f, 1.05f, d)) * 0.34f;
                if (a > 0) c = c.Scale(1 - a);
            }

            for (int i = 0; i < count; i++)
            {
                Canopy(f, i, out float cx, out float cy, out float r);
                float dx = u - cx, dy = v - cy;
                float d = MathF.Sqrt(dx * dx + dy * dy) / r;
                if (d >= 1) continue;

                // Lit from the top-left
                float light = Clamp01(0.52f - 0.48f * (dx + dy) / (r * 1.4142f));
                float leaf = 0.88f + 0.24f * Noise(u, v, 16, seed + 40 + i);
                Rgb crown = Rgb.Lerp(new Rgb(22, 60, 30), new Rgb(86, 150, 66), light).Scale(leaf);
                if (d > 0.8f) crown = crown.Scale(1 - (d - 0.8f) * 1.6f);   // darker rim
                c = Rgb.Lerp(c, crown, 1 - Smooth(0.9f, 1.0f, d));
            }
            return c;
        }

        private static void Canopy(FeatureSet f, int i, out float cx, out float cy, out float r)
        {
            r = 0.125f + f.R[i] * 0.065f;
            cx = r + f.X[i] * (1 - 2 * r);
            cy = r + f.Y[i] * (1 - 2 * r);
        }

        private static Rgb Hills(float u, float v, FeatureSet f, int seed)
        {
            Rgb c = Ground(u, v, new Rgb(128, 142, 84), 0.22f, seed);
            for (int i = 0; i < f.X.Length; i++)
            {
                float rx = 0.25f + f.R[i] * 0.09f, ry = rx * 0.66f;
                float cx = rx + f.X[i] * (1 - 2 * rx);
                float cy = ry + 0.06f + f.Y[i] * (1 - 2 * ry - 0.1f);

                float ex = (u - cx) / rx, ey = (v - cy) / ry;
                float d2 = ex * ex + ey * ey;
                if (d2 >= 1) continue;

                float height = 1 - d2;
                float light = Clamp01(0.5f - 0.52f * (ex * 0.75f + ey * 0.65f));
                float grain = 0.92f + 0.16f * Noise(u, v, 16, seed + 60 + i);
                Rgb mound = Rgb.Lerp(new Rgb(92, 82, 50), new Rgb(184, 170, 110), light).Scale(grain);
                c = Rgb.Lerp(c, mound, Smooth(0f, 0.3f, height));
            }
            return c;
        }

        private static Rgb Mountain(float u, float v, FeatureSet f, int variant, int seed)
        {
            Rgb c = Ground(u, v, new Rgb(120, 116, 102), 0.3f, seed);

            // Two peaks: a smaller one behind and to one side, the main one in front.
            bool mirrored = (variant & 1) == 1;
            for (int i = 0; i < 2; i++)
            {
                bool main = i == 1;
                float apexX = main ? 0.42f + f.X[0] * 0.12f : 0.72f + f.X[1] * 0.1f;
                if (mirrored) apexX = 1 - apexX;
                float top = main ? 0.08f : 0.3f + f.R[1] * 0.08f;
                float foot = main ? 0.93f : 0.9f;
                float halfWidth = main ? 0.4f : 0.25f;

                float t = (v - top) / (foot - top);
                if (t <= 0 || t >= 1) continue;
                float half = halfWidth * t;
                float edge = half - MathF.Abs(u - apexX);
                if (edge <= 0) continue;

                float ridge = apexX + MathF.Sin(t * 9f + variant * 1.7f) * 0.035f * t;
                bool lit = u < ridge;
                float strata = 0.9f + 0.2f * Noise(u, v, 16, seed + 80 + i);
                Rgb rock = (lit ? new Rgb(178, 176, 170) : new Rgb(90, 92, 104)).Scale(strata);

                float snowLine = 0.36f + 0.07f * MathF.Sin(u * 38f + variant * 2.1f);
                if (t < snowLine)
                    rock = lit ? new Rgb(248, 250, 252) : new Rgb(188, 198, 220);

                float alpha = Smooth(0f, 0.03f, edge) * Smooth(1f, 0.9f, t);
                c = Rgb.Lerp(c, rock, alpha);
            }
            return c;
        }

        // ───────────────────────── coastline ─────────────────────────

        private uint[] WithCoast(uint[] source, bool waterTile, byte mask)
        {
            var result = (uint[])source.Clone();
            var sand = new Rgb(216, 198, 142);
            var wetSand = new Rgb(186, 168, 118);
            var shallow = new Rgb(104, 178, 204);
            var foam = new Rgb(238, 246, 250);

            // Land shows a sand strip along the water; water shows shallows and a foam line
            // along the land. Width wobbles along the edge and is fixed at tile corners.
            float baseWidth = waterTile ? 0.62f : 0.2f;

            for (int py = 0; py < size; py++)
                for (int px = 0; px < size; px++)
                {
                    float u = (px + 0.5f) / size, v = (py + 0.5f) / size;

                    // k: distance to the nearest shore edge, in units of the local strip width
                    float k = float.MaxValue;
                    if ((mask & N) != 0) k = MathF.Min(k, v / Width(baseWidth, u, 1));
                    if ((mask & S) != 0) k = MathF.Min(k, (1 - v) / Width(baseWidth, u, 2));
                    if ((mask & W) != 0) k = MathF.Min(k, u / Width(baseWidth, v, 3));
                    if ((mask & E) != 0) k = MathF.Min(k, (1 - u) / Width(baseWidth, v, 4));

                    // A diagonal-only neighbour rounds off that corner
                    float cornerWidth = baseWidth * 0.775f;
                    if ((mask & NW) != 0 && (mask & (N | W)) == 0) k = MathF.Min(k, Dist(u, v, 0, 0) / cornerWidth);
                    if ((mask & NE) != 0 && (mask & (N | E)) == 0) k = MathF.Min(k, Dist(u, v, 1, 0) / cornerWidth);
                    if ((mask & SW) != 0 && (mask & (S | W)) == 0) k = MathF.Min(k, Dist(u, v, 0, 1) / cornerWidth);
                    if ((mask & SE) != 0 && (mask & (S | E)) == 0) k = MathF.Min(k, Dist(u, v, 1, 1) / cornerWidth);
                    if (k >= 1) continue;

                    Rgb c = Unpack(result[py * size + px]);
                    if (waterTile)
                    {
                        c = Rgb.Lerp(c, shallow, 0.6f * MathF.Pow(1 - k, 1.4f));
                        float line = MathF.Max(1 - MathF.Abs(k - 0.26f) / 0.055f, 1 - k / 0.07f);
                        if (line > 0) c = Rgb.Lerp(c, foam, 0.72f * Clamp01(line));
                    }
                    else
                    {
                        Rgb beach = Rgb.Lerp(wetSand, sand, Smooth(0.05f, 0.4f, k));
                        c = Rgb.Lerp(c, beach, 1 - Smooth(0.6f, 1f, k));
                    }
                    result[py * size + px] = Pack(c);
                }
            return result;
        }

        private static float Width(float baseWidth, float along, int seed) =>
            baseWidth * (0.55f + 0.45f * EdgeNoise(along, 300 + seed));

        private static float Dist(float u, float v, float x, float y) =>
            MathF.Sqrt((u - x) * (u - x) + (v - y) * (v - y));
    }
}
