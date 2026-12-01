using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;

namespace EmpireGame
{
    /// <summary>
    /// Turns the emoji that prefix Empire's messages and labels into the vector icons in
    /// Themes/Icons.xaml.
    /// </summary>
    /// <remarks>
    /// Around eighty call sites build their text with an emoji in front ("💥 Enemy mine
    /// destroyed!"). Rather than edit each one, the text is split here, at the point of
    /// display: the leading emoji selects an icon and is removed from the text. A string with
    /// no known prefix is left exactly as it is. This table is the only place that knows
    /// which emoji means which icon; to support a new one, add a line.
    /// </remarks>
    public static class Glyphs
    {
        private static readonly Dictionary<string, string> IconByEmoji = new Dictionary<string, string>
        {
            { "⚔", "Sword" }, { "💥", "Blast" }, { "💀", "Skull" }, { "🎯", "Target" },
            { "🏰", "Fort" }, { "🏆", "Medal" }, { "⚠", "Warning" }, { "🔴", "Dot" }, { "🟢", "Dot" },
            { "💣", "Bomb" }, { "📻", "Radio" }, { "✈", "Aircraft" }, { "🛬", "Aircraft" }, { "🛫", "Aircraft" },
            { "🛡", "Shield" }, { "⛽", "Drop" }, { "🛰", "Satellite" },
            { "🏗", "Crane" }, { "🌉", "Bridge" }, { "⛏", "Pick" }, { "🚫", "Cross" }, { "✖", "Cross" },
            { "🏭", "Factory" }, { "🧱", "Wall" }, { "🗼", "Tower" }, { "🏘", "House" }, { "🏦", "Bank" },
            { "🏛", "Bank" }, { "🪖", "Helmet" }, { "🔧", "Wrench" }, { "🎖", "Medal" }, { "⭐", "Medal" },
            { "★", "Medal" }, { "☢", "Atom" },
            { "📍", "Pin" }, { "🚛", "Truck" }, { "♻", "Recycle" }, { "🔄", "Recycle" }, { "🎭", "Mask" },
            { "⚓", "Anchor" }, { "🚗", "Vehicle" }, { "👥", "People" }, { "⚙", "Gear" },
            { "⚡", "Bolt" }, { "🌊", "Wave" }, { "✓", "Check" }, { "🤖", "Robot" }, { "🔗", "Link" },
            { "📖", "Book" }, { "▶", "Play" }, { "🚀", "Play" }
        };

        /// <summary>
        /// Splits "💥 text" into an icon key and "text". False (and <paramref name="rest"/> = the
        /// input) when the text does not start with a known emoji.
        /// </summary>
        public static bool TrySplit(string text, out string iconKey, out string rest)
        {
            iconKey = null;
            rest = text;
            if (string.IsNullOrEmpty(text))
                return false;

            // The first text element is the emoji with any variation selector attached
            string element = StringInfo.GetNextTextElement(text);
            string bare = element.Replace("️", "").Replace("‍", "");
            if (!IconByEmoji.TryGetValue(bare, out iconKey))
                return false;

            rest = text.Substring(element.Length).TrimStart(' ', '️');
            return true;
        }

        /// <summary>The emoji this text starts with, without its variation selector; null if none is known.</summary>
        public static string LeadingEmoji(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            string bare = StringInfo.GetNextTextElement(text).Replace("️", "").Replace("‍", "");
            return IconByEmoji.ContainsKey(bare) ? bare : null;
        }

        public static Geometry Geometry(string iconKey) =>
            iconKey == null ? null : Application.Current?.TryFindResource("Icon." + iconKey) as Geometry;

        /// <summary>An icon as an element, <paramref name="size"/> pixels square.</summary>
        public static Path MakeIcon(string iconKey, double size, Brush fill)
        {
            return new Path
            {
                Data = Geometry(iconKey),
                Fill = fill,
                Width = size,
                Height = size,
                Stretch = Stretch.Uniform,
                SnapsToDevicePixels = true,
                VerticalAlignment = VerticalAlignment.Center
            };
        }

        /// <summary>
        /// If the TextBlock's text starts with a known emoji, replaces it with the icon, drawn
        /// inline in the text's own colour. Call again after the text is next assigned.
        /// </summary>
        public static void Apply(TextBlock block)
        {
            // Leave bound text alone (replacing its inlines would cut the binding). A block
            // that has already been converted no longer starts with an emoji, so it falls
            // out at TrySplit.
            if (block == null || BindingOperations.IsDataBound(block, TextBlock.TextProperty))
                return;
            if (!TrySplit(block.Text, out string iconKey, out string rest) || Geometry(iconKey) == null)
                return;

            Path icon = MakeIcon(iconKey, Math.Round(block.FontSize * 1.1), block.Foreground);
            icon.Margin = new Thickness(0, 0, rest.Length > 0 ? 6 : 0, 0);
            // Follow later colour changes (several of these labels turn red or green in code)
            icon.SetBinding(Shape.FillProperty, new Binding(nameof(TextBlock.Foreground)) { Source = block });

            block.Inlines.Clear();
            block.Inlines.Add(new InlineUIContainer(icon) { BaselineAlignment = BaselineAlignment.Center });
            block.Inlines.Add(new Run(rest));
        }

        /// <summary>The same for a button whose Content is a string.</summary>
        public static void Apply(Button button)
        {
            if (button?.Content is not string text)
                return;
            if (!TrySplit(text, out string iconKey, out string rest) || Geometry(iconKey) == null)
                return;

            var icon = MakeIcon(iconKey, 14, Brushes.White);
            icon.SetBinding(Shape.FillProperty, new Binding(nameof(Control.Foreground)) { Source = button });

            var panel = new StackPanel { Orientation = Orientation.Horizontal };
            panel.Children.Add(icon);
            if (rest.Length > 0)
                panel.Children.Add(new TextBlock { Text = rest, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
            button.Content = panel;
        }

        /// <summary>
        /// Applies the conversion to every TextBlock and string-content Button under
        /// <paramref name="root"/> in the logical tree. Elements inside control templates are
        /// not reached.
        /// </summary>
        public static void ApplyToTree(DependencyObject root)
        {
            if (root == null) return;

            if (root is TextBlock block) Apply(block);
            else if (root is Button button) Apply(button);

            foreach (object child in LogicalTreeHelper.GetChildren(root))
                if (child is DependencyObject dependency)
                    ApplyToTree(dependency);
        }
    }

    /// <summary>Icon key (e.g. "Blast") to its Geometry, for bindings.</summary>
    public sealed class IconKeyToGeometryConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
            Glyphs.Geometry(value as string);

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }
}
