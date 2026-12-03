using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace EmpireGame
{
    /// <summary>What the bomb sight is to show. Built by the window, which knows the game.</summary>
    internal sealed class BombSightState
    {
        public int TileSize, MapWidth, MapHeight;
        public TilePosition Bomber;

        /// <summary>How far the bomber can strike, in tiles (the larger of the x and y gaps).</summary>
        public int Range;

        /// <summary>The tile under the pointer, the tile clicked as the target, and where the bomber goes home to.</summary>
        public TilePosition? Hover, Locked, Home;

        /// <summary>The card beside the sight: a heading and lines, each with its own colour.</summary>
        public string Title;
        public List<(string Text, Brush Brush)> Lines = new List<(string, Brush)>();

        public bool InRange(TilePosition tile) =>
            Math.Max(Math.Abs(tile.X - Bomber.X), Math.Abs(tile.Y - Bomber.Y)) <= Range;
    }

    /// <summary>
    /// The targeting picture for a bombing mission, drawn over the map: everything out of
    /// reach dimmed, a sight that follows the pointer tile by tile, the flight out and the
    /// flight home, a marker on the chosen target, and a card saying what is under the sight.
    /// </summary>
    /// <remarks>
    /// It only draws. It lives in one canvas on the map's effects layer, which a map render
    /// does not clear, and takes no mouse input, so clicks reach the map beneath it.
    /// The sight and the target marker are kept between draws and moved, not rebuilt, so
    /// their animations run on smoothly as the pointer crosses tiles.
    /// </remarks>
    internal sealed class BombSight
    {
        private static readonly Color InReach = Color.FromRgb(255, 176, 32);
        private static readonly Color OutOfReach = Color.FromRgb(240, 64, 56);
        private static readonly Color Chosen = Color.FromRgb(255, 72, 48);

        private readonly Canvas root = new Canvas { IsHitTestVisible = false };
        private readonly Canvas shade = new Canvas();
        private readonly Canvas paths = new Canvas();
        private readonly Canvas marker = new Canvas();
        private readonly Canvas sight = new Canvas();
        private readonly Canvas card = new Canvas();

        private string shadeKey, sightKey, markerKey;

        public BombSight()
        {
            foreach (Canvas part in new[] { shade, paths, marker, sight, card })
                root.Children.Add(part);
            Panel.SetZIndex(root, 50);
        }

        public void Clear()
        {
            (root.Parent as Panel)?.Children.Remove(root);
            foreach (Canvas part in new[] { shade, paths, marker, sight, card })
                part.Children.Clear();
            shadeKey = sightKey = markerKey = null;
        }

        public void Draw(Canvas layer, BombSightState state)
        {
            if (!ReferenceEquals(root.Parent, layer))
            {
                (root.Parent as Panel)?.Children.Remove(root);
                layer.Children.Add(root);
            }

            DrawReach(state);
            DrawPaths(state);
            DrawMarker(state);
            DrawSight(state);
            DrawCard(state);
        }

        private static Point Centre(TilePosition tile, int size) => new Point(tile.X * size + size / 2.0, tile.Y * size + size / 2.0);

        private static SolidColorBrush Brush(Color color, double opacity = 1) =>
            new SolidColorBrush(Color.FromArgb((byte)(opacity * 255), color.R, color.G, color.B));

        // ── everything out of reach, dimmed ──
        private void DrawReach(BombSightState s)
        {
            string key = $"{s.TileSize}|{s.MapWidth}|{s.MapHeight}|{s.Bomber.X},{s.Bomber.Y}|{s.Range}";
            if (key == shadeKey) return;
            shadeKey = key;
            shade.Children.Clear();

            int ts = s.TileSize;
            int left = Math.Max(0, s.Bomber.X - s.Range), top = Math.Max(0, s.Bomber.Y - s.Range);
            int right = Math.Min(s.MapWidth - 1, s.Bomber.X + s.Range), bottom = Math.Min(s.MapHeight - 1, s.Bomber.Y + s.Range);
            var whole = new Rect(0, 0, s.MapWidth * ts, s.MapHeight * ts);
            var reach = new Rect(left * ts, top * ts, (right - left + 1) * ts, (bottom - top + 1) * ts);
            if (reach.Width >= whole.Width && reach.Height >= whole.Height)
                return;   // the whole map is in reach: nothing to dim

            shade.Children.Add(new Path
            {
                Data = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(whole), new RectangleGeometry(reach)),
                Fill = Brush(Color.FromRgb(4, 8, 18), 0.55)
            });

            var edge = new Rectangle
            {
                Width = reach.Width, Height = reach.Height,
                Stroke = Brush(InReach, 0.9), StrokeThickness = Math.Max(2, ts / 12.0),
                StrokeDashArray = new DoubleCollection { 6, 4 }
            };
            Canvas.SetLeft(edge, reach.X);
            Canvas.SetTop(edge, reach.Y);
            shade.Children.Add(edge);
        }

        // ── the flight out, and the flight home ──
        private void DrawPaths(BombSightState s)
        {
            paths.Children.Clear();
            TilePosition? to = s.Hover.HasValue && s.InRange(s.Hover.Value) ? s.Hover : s.Locked;
            if (!to.HasValue || to.Value.Equals(s.Bomber)) return;

            int ts = s.TileSize;
            Point from = Centre(s.Bomber, ts), target = Centre(to.Value, ts);
            double width = Math.Max(2, ts / 10.0);

            var outbound = new Line
            {
                X1 = from.X, Y1 = from.Y, X2 = target.X, Y2 = target.Y,
                Stroke = Brush(InReach), StrokeThickness = width,
                StrokeDashArray = new DoubleCollection { 3, 2 }, StrokeDashCap = PenLineCap.Round
            };
            // The dashes run toward the target
            outbound.BeginAnimation(Shape.StrokeDashOffsetProperty,
                new DoubleAnimation(5, 0, TimeSpan.FromSeconds(0.6)) { RepeatBehavior = RepeatBehavior.Forever });
            paths.Children.Add(outbound);

            if (s.Home.HasValue && !s.Home.Value.Equals(to.Value))
            {
                Point home = Centre(s.Home.Value, ts);
                paths.Children.Add(new Line
                {
                    X1 = target.X, Y1 = target.Y, X2 = home.X, Y2 = home.Y,
                    Stroke = Brush(Color.FromRgb(150, 190, 230), 0.8), StrokeThickness = Math.Max(1.5, width * 0.6),
                    StrokeDashArray = new DoubleCollection { 1, 3 }, StrokeDashCap = PenLineCap.Round
                });
            }
        }

        // ── the chosen target: corner brackets and a slow pulse ──
        private void DrawMarker(BombSightState s)
        {
            string key = s.Locked.HasValue ? $"{s.TileSize}|{s.Locked.Value.X},{s.Locked.Value.Y}" : null;
            if (key == markerKey) return;
            markerKey = key;
            marker.Children.Clear();
            if (!s.Locked.HasValue) return;

            int ts = s.TileSize;
            double x = s.Locked.Value.X * ts, y = s.Locked.Value.Y * ts, arm = ts * 0.32, w = Math.Max(2, ts / 9.0);
            double pad = -w / 2;
            (double X, double Y, double Dx, double Dy)[] corners =
            {
                (x + pad, y + pad, 1, 1), (x + ts - pad, y + pad, -1, 1),
                (x + pad, y + ts - pad, 1, -1), (x + ts - pad, y + ts - pad, -1, -1)
            };
            foreach (var c in corners)
                marker.Children.Add(new Polyline
                {
                    Points = new PointCollection { new Point(c.X, c.Y + c.Dy * arm), new Point(c.X, c.Y), new Point(c.X + c.Dx * arm, c.Y) },
                    Stroke = Brush(Chosen), StrokeThickness = w, StrokeLineJoin = PenLineJoin.Miter
                });

            double dot = Math.Max(4, ts * 0.2);
            var centre = new Ellipse { Width = dot, Height = dot, Fill = Brush(Chosen) };
            Canvas.SetLeft(centre, x + ts / 2.0 - dot / 2);
            Canvas.SetTop(centre, y + ts / 2.0 - dot / 2);
            marker.Children.Add(centre);

            double ring = ts * 1.5;
            var pulse = new Ellipse
            {
                Width = ring, Height = ring, Stroke = Brush(Chosen), StrokeThickness = w * 0.7,
                RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new ScaleTransform(1, 1)
            };
            Canvas.SetLeft(pulse, x + ts / 2.0 - ring / 2);
            Canvas.SetTop(pulse, y + ts / 2.0 - ring / 2);
            var grow = new DoubleAnimation(0.55, 1.15, TimeSpan.FromSeconds(1.1)) { RepeatBehavior = RepeatBehavior.Forever };
            pulse.RenderTransform.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
            pulse.RenderTransform.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
            pulse.BeginAnimation(UIElement.OpacityProperty,
                new DoubleAnimation(0.9, 0, TimeSpan.FromSeconds(1.1)) { RepeatBehavior = RepeatBehavior.Forever });
            marker.Children.Add(pulse);
        }

        // ── the sight under the pointer ──
        private void DrawSight(BombSightState s)
        {
            if (!s.Hover.HasValue)
            {
                sight.Visibility = Visibility.Collapsed;
                return;
            }
            sight.Visibility = Visibility.Visible;

            int ts = s.TileSize;
            bool reachable = s.InRange(s.Hover.Value);
            string key = $"{ts}|{reachable}";
            if (key != sightKey)
            {
                sightKey = key;
                BuildSight(ts, reachable ? InReach : OutOfReach);
            }
            // The sight is drawn around its own origin; put the origin on the tile's centre
            Point centre = Centre(s.Hover.Value, ts);
            Canvas.SetLeft(sight, centre.X);
            Canvas.SetTop(sight, centre.Y);
        }

        private void BuildSight(int ts, Color color)
        {
            sight.Children.Clear();
            SolidColorBrush stroke = Brush(color);
            double w = Math.Max(1.5, ts / 14.0);

            void Add(UIElement element, double left, double top)
            {
                Canvas.SetLeft(element, left);
                Canvas.SetTop(element, top);
                sight.Children.Add(element);
            }

            // A dark copy underneath keeps the sight readable on sand and snow
            foreach (bool shadow in new[] { true, false })
            {
                Brush pen = shadow ? Brush(Colors.Black, 0.55) : stroke;
                double extra = shadow ? w * 1.2 : 0;

                // Outer ring, broken into ticks, turning slowly
                double outer = ts * 1.45;
                var ticks = new Ellipse
                {
                    Width = outer * 2, Height = outer * 2, Stroke = pen, StrokeThickness = w * 1.6 + extra,
                    StrokeDashArray = new DoubleCollection { 0.5, 2.2 },
                    RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new RotateTransform(0)
                };
                ticks.RenderTransform.BeginAnimation(RotateTransform.AngleProperty,
                    new DoubleAnimation(0, 360, TimeSpan.FromSeconds(14)) { RepeatBehavior = RepeatBehavior.Forever });
                Add(ticks, -outer, -outer);

                // Inner ring
                double inner = ts * 0.95;
                Add(new Ellipse { Width = inner * 2, Height = inner * 2, Stroke = pen, StrokeThickness = w + extra }, -inner, -inner);

                // Four arms with a gap in the middle, so the target itself stays clear
                double near = ts * 0.55, far = ts * 1.75;
                foreach ((int dx, int dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                    sight.Children.Add(new Line
                    {
                        X1 = dx * near, Y1 = dy * near, X2 = dx * far, Y2 = dy * far,
                        Stroke = pen, StrokeThickness = w + extra
                    });

                // The tile that would be hit
                Add(new Rectangle { Width = ts, Height = ts, Stroke = pen, StrokeThickness = w + extra }, -ts / 2.0, -ts / 2.0);
            }

            double dot = Math.Max(3, ts * 0.12);
            Add(new Ellipse { Width = dot, Height = dot, Fill = stroke }, -dot / 2, -dot / 2);
        }

        // ── what is under the sight ──
        private void DrawCard(BombSightState s)
        {
            card.Children.Clear();
            TilePosition? at = s.Hover ?? s.Locked;
            if (!at.HasValue || s.Title == null) return;

            int ts = s.TileSize;
            bool reachable = s.InRange(at.Value);
            var stack = new StackPanel();
            stack.Children.Add(new TextBlock
            {
                Text = s.Title, FontWeight = FontWeights.Bold, FontSize = 13,
                Foreground = Brush(reachable ? InReach : OutOfReach), Margin = new Thickness(0, 0, 0, 3)
            });
            foreach ((string text, Brush brush) in s.Lines)
                stack.Children.Add(new TextBlock { Text = text, Foreground = brush, FontSize = 12, TextWrapping = TextWrapping.Wrap, MaxWidth = 250 });

            var box = new Border
            {
                Child = stack, Padding = new Thickness(10, 7, 10, 8), CornerRadius = new CornerRadius(5),
                Background = new SolidColorBrush(Color.FromArgb(235, 14, 22, 36)),
                BorderBrush = Brush(reachable ? InReach : OutOfReach, 0.8), BorderThickness = new Thickness(1)
            };
            box.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));

            // Beside the sight, on the side away from the bomber so it does not cover the
            // flight path; flipped if that would run off the map.
            Point centre = Centre(at.Value, ts);
            double gap = ts * 1.9, mapWidth = s.MapWidth * ts, mapHeight = s.MapHeight * ts;
            bool right = at.Value.X >= s.Bomber.X;
            double x = right ? centre.X + gap : centre.X - gap - box.DesiredSize.Width;
            if (x + box.DesiredSize.Width > mapWidth) x = centre.X - gap - box.DesiredSize.Width;
            if (x < 0) x = Math.Min(centre.X + gap, Math.Max(0, mapWidth - box.DesiredSize.Width));
            double y = Math.Max(0, Math.Min(centre.Y - box.DesiredSize.Height / 2, mapHeight - box.DesiredSize.Height));

            Canvas.SetLeft(box, x);
            Canvas.SetTop(box, y);
            card.Children.Add(box);
        }
    }
}
