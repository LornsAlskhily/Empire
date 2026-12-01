using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace EmpireGame
{
    /// <summary>
    /// Sprites scaled once to the size they are drawn at, and kept.
    /// </summary>
    /// <remarks>
    /// The unit and structure PNGs are roughly 400-560 px a side and are drawn at 8-56 px.
    /// The renderer used to copy the whole source image (about 1 MB) into a new array for
    /// every unit on every render, then pick every Nth pixel, stretching each sprite into a
    /// square. Here each (sprite, box size) pair is scaled once with WPF's high-quality
    /// scaler, keeping its proportions, and stored as premultiplied BGRA ready to blend.
    /// </remarks>
    internal sealed class SpriteCache
    {
        internal sealed class Scaled
        {
            public byte[] Pixels = System.Array.Empty<byte>();   // premultiplied BGRA, Width * Height * 4
            public int Width, Height;
            public BitmapSource Image = null!;  // the same pixels as a frozen bitmap, for WPF elements
        }

        private readonly Dictionary<(BitmapSource sprite, int boxWidth, int boxHeight), Scaled> cache =
            new Dictionary<(BitmapSource, int, int), Scaled>();

        /// <summary>
        /// The sprite scaled to fit inside the box, proportions kept. The result may be narrower
        /// or shorter than the box; the caller centres it.
        /// </summary>
        public Scaled Get(BitmapSource sprite, int boxWidth, int boxHeight)
        {
            var key = (sprite, boxWidth, boxHeight);
            if (cache.TryGetValue(key, out var scaled))
                return scaled;

            double scale = Math.Min(boxWidth / (double)sprite.PixelWidth, boxHeight / (double)sprite.PixelHeight);
            int width = Math.Max(1, (int)Math.Round(sprite.PixelWidth * scale));
            int height = Math.Max(1, (int)Math.Round(sprite.PixelHeight * scale));

            var visual = new DrawingVisual();
            RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
            using (DrawingContext context = visual.RenderOpen())
                context.DrawImage(sprite, new Rect(0, 0, width, height));

            var target = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            target.Render(visual);
            target.Freeze();

            scaled = new Scaled { Width = width, Height = height, Pixels = new byte[width * height * 4], Image = target };
            target.CopyPixels(scaled.Pixels, width * 4, 0);
            cache[key] = scaled;
            return scaled;
        }
    }
}
