using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;

namespace EmpireGame
{
    /// <summary>
    /// Short-lived effects played over the map: hits, blasts, damage numbers, captures.
    /// </summary>
    /// <remarks>
    /// Everything is added to the map's effects layer, which a map render never clears, and
    /// each element removes itself when its animation ends. The methods return at once; an
    /// effect never holds up the game. Positions are tile coordinates; sizes follow the current
    /// tile size, read at the moment the effect starts.
    /// </remarks>
    internal sealed class MapEffects
    {
        private readonly Func<Canvas> layer;
        private readonly Func<int> tileSize;

        public MapEffects(Func<Canvas> layer, Func<int> tileSize)
        {
            this.layer = layer;
            this.tileSize = tileSize;
        }

        /// <summary>A hit that did damage: a quick bright flash on the tile.</summary>
        public void Impact(TilePosition position)
        {
            double ts = tileSize();
            Flash(position, ts * 0.9, Color.FromRgb(255, 244, 200), 0.95, 260);
            ExpandingRing(position, ts * 0.3, ts * 1.0, Color.FromRgb(255, 190, 80), 3, 320, 0);
        }

        /// <summary>Something was destroyed, or a bomb landed: a larger, slower burst.</summary>
        public void Blast(TilePosition position)
        {
            double ts = tileSize();
            Flash(position, ts * 1.5, Color.FromRgb(255, 226, 150), 1.0, 380);
            ExpandingRing(position, ts * 0.3, ts * 1.9, Color.FromRgb(255, 150, 40), 4, 560, 0);
            ExpandingRing(position, ts * 0.2, ts * 1.4, Color.FromRgb(255, 235, 120), 3, 480, 120);
        }

        /// <summary>A structure changed hands: two rings in the new owner's colour.</summary>
        public void CapturePulse(TilePosition position, Color ownerColor)
        {
            double ts = tileSize();
            ExpandingRing(position, ts * 0.5, ts * 2.4, ownerColor, 4, 700, 0);
            ExpandingRing(position, ts * 0.5, ts * 2.4, ownerColor, 3, 700, 260);
        }

        /// <summary>A short label ("-3", "MISS") that rises from the tile and fades.</summary>
        public void FloatingText(TilePosition position, string text, Color color)
        {
            double ts = tileSize();
            var label = new TextBlock
            {
                Text = text,
                FontWeight = FontWeights.Bold,
                FontSize = Math.Max(12, ts * 0.5),
                Foreground = new SolidColorBrush(color),
                IsHitTestVisible = false,
                // A dark halo keeps it readable over any terrain
                Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 4, ShadowDepth = 0, Opacity = 1 }
            };
            label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));

            var rise = new TranslateTransform();
            label.RenderTransform = rise;
            Canvas.SetLeft(label, position.X * ts + ts / 2 - label.DesiredSize.Width / 2);
            Canvas.SetTop(label, position.Y * ts - label.DesiredSize.Height * 0.3);

            Canvas canvas = layer();
            canvas.Children.Add(label);

            var duration = TimeSpan.FromMilliseconds(950);
            var up = new DoubleAnimation(0, -ts * 0.9, duration) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } };
            var fade = new DoubleAnimation(1, 0, duration) { BeginTime = TimeSpan.FromMilliseconds(350), Duration = TimeSpan.FromMilliseconds(600) };
            fade.Completed += (s, e) => canvas.Children.Remove(label);
            rise.BeginAnimation(TranslateTransform.YProperty, up);
            label.BeginAnimation(UIElement.OpacityProperty, fade);
        }

        private void Flash(TilePosition position, double diameter, Color color, double opacity, int milliseconds)
        {
            var brush = new RadialGradientBrush(color, Color.FromArgb(0, color.R, color.G, color.B));
            var disc = new Ellipse { Width = diameter, Height = diameter, Fill = brush, Opacity = opacity, IsHitTestVisible = false };
            Place(disc, position, diameter);

            Canvas canvas = layer();
            canvas.Children.Add(disc);

            var fade = new DoubleAnimation(opacity, 0, TimeSpan.FromMilliseconds(milliseconds));
            fade.Completed += (s, e) => canvas.Children.Remove(disc);
            disc.BeginAnimation(UIElement.OpacityProperty, fade);
        }

        private void ExpandingRing(TilePosition position, double fromDiameter, double toDiameter, Color color,
                                   double thickness, int milliseconds, int delayMilliseconds)
        {
            var ring = new Ellipse
            {
                Width = toDiameter,
                Height = toDiameter,
                Stroke = new SolidColorBrush(color),
                StrokeThickness = thickness,
                Opacity = 0,
                IsHitTestVisible = false,
                RenderTransformOrigin = new Point(0.5, 0.5)
            };
            var scale = new ScaleTransform(fromDiameter / toDiameter, fromDiameter / toDiameter);
            ring.RenderTransform = scale;
            Place(ring, position, toDiameter);

            Canvas canvas = layer();
            canvas.Children.Add(ring);

            var begin = TimeSpan.FromMilliseconds(delayMilliseconds);
            var duration = TimeSpan.FromMilliseconds(milliseconds);
            var grow = new DoubleAnimation(fromDiameter / toDiameter, 1, duration)
            {
                BeginTime = begin,
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
            };
            var fade = new DoubleAnimation(1, 0, duration) { BeginTime = begin };
            fade.Completed += (s, e) => canvas.Children.Remove(ring);

            scale.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
            ring.BeginAnimation(UIElement.OpacityProperty, fade);
        }

        private void Place(FrameworkElement element, TilePosition position, double diameter)
        {
            double ts = tileSize();
            Canvas.SetLeft(element, position.X * ts + ts / 2 - diameter / 2);
            Canvas.SetTop(element, position.Y * ts + ts / 2 - diameter / 2);
        }
    }
}
