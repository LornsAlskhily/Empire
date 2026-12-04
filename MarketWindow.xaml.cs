using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace EmpireGame
{
    /// <summary>
    /// The player's dealings with the market (Services/Market.cs): sell or buy steel, oil
    /// and uranium by hand, and set for each a ceiling above which it is sold automatically
    /// at the start of every turn. Everything here calls Market; the window holds no rules.
    /// </summary>
    public partial class MarketWindow : Window
    {
        private readonly Game game;
        private readonly Player player;
        private readonly Action changed;
        private readonly Dictionary<ResourceType, TextBox> ceilingBoxes = new Dictionary<ResourceType, TextBox>();
        private readonly Dictionary<ResourceType, CheckBox> ceilingChecks = new Dictionary<ResourceType, CheckBox>();

        private static readonly Brush Muted = new SolidColorBrush(Color.FromRgb(170, 182, 198));

        public MarketWindow(Game game, Player player, Action changed)
        {
            InitializeComponent();
            this.game = game;
            this.player = player;
            this.changed = changed;

            IntroText.Text = "Prices follow scarcity: the less of a resource there is in the world, in every player's stores and the market's, " +
                             "the more it is worth. The market can sell you only what players have sold to it, and asks " +
                             $"{Market.BuySpread:0.#} times what it pays.";
            Rebuild();
        }

        private void Rebuild()
        {
            GoldText.Text = $"Your gold: {player.Gold}";
            RowsPanel.Children.Clear();
            ceilingBoxes.Clear();
            ceilingChecks.Clear();
            foreach (ResourceType resource in Market.Traded)
                RowsPanel.Children.Add(Card(resource));
        }

        private UIElement Card(ResourceType resource)
        {
            ResourceDefinition definition = ResourceRegistry.Get(resource);
            int held = player.GetResource(resource), stock = game.MarketStock(resource);
            double sell = Market.SellPrice(game, resource), buy = Market.BuyPrice(game, resource);

            var rows = new StackPanel();

            // Name, and what there is
            var top = new DockPanel { LastChildFill = false };
            var name = new TextBlock
            {
                Text = definition.DisplayName, FontSize = 15, FontWeight = FontWeights.Bold,
                Foreground = (Brush)new BrushConverter().ConvertFromString(definition.ColorHex)
            };
            DockPanel.SetDock(name, Dock.Left);
            top.Children.Add(name);
            var have = new TextBlock { Text = $"You hold {held}  ·  the market holds {stock}", Foreground = Muted, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(have, Dock.Right);
            top.Children.Add(have);
            rows.Children.Add(top);

            // Sell and buy
            var trade = new Grid { Margin = new Thickness(0, 8, 0, 0) };
            trade.ColumnDefinitions.Add(new ColumnDefinition());
            trade.ColumnDefinitions.Add(new ColumnDefinition());

            var selling = new StackPanel { Orientation = Orientation.Horizontal };
            selling.Children.Add(new TextBlock { Text = $"Sell at {sell:0.00}", Foreground = Brushes.White, Width = 92, VerticalAlignment = VerticalAlignment.Center });
            selling.Children.Add(TradeButton("1", () => Sell(resource, 1), held >= 1));
            selling.Children.Add(TradeButton("10", () => Sell(resource, 10), held >= 10));
            selling.Children.Add(TradeButton("All", () => Sell(resource, player.GetResource(resource)), held >= 1));
            trade.Children.Add(selling);

            var buying = new StackPanel { Orientation = Orientation.Horizontal };
            Grid.SetColumn(buying, 1);
            buying.Children.Add(new TextBlock { Text = $"Buy at {buy:0.00}", Foreground = Brushes.White, Width = 92, VerticalAlignment = VerticalAlignment.Center });
            buying.Children.Add(TradeButton("1", () => Buy(resource, 1), Market.CanBuy(game, player, resource, 1, out _)));
            buying.Children.Add(TradeButton("10", () => Buy(resource, 10), Market.CanBuy(game, player, resource, 10, out _)));
            trade.Children.Add(buying);
            rows.Children.Add(trade);

            // The automatic rule
            bool hasRule = player.MarketCeiling.TryGetValue(resource, out int ceiling);
            var rule = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
            var check = new CheckBox { Content = "Each turn, sell everything over", IsChecked = hasRule, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center };
            var box = new TextBox { Text = (hasRule ? ceiling : Market.AiCeiling(resource)).ToString(), Width = 56, Margin = new Thickness(8, 0, 0, 0), TextAlignment = TextAlignment.Right };
            check.Checked += (_, _) => ApplyRule(resource);
            check.Unchecked += (_, _) => ApplyRule(resource);
            box.LostFocus += (_, _) => ApplyRule(resource);
            box.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) ApplyRule(resource); };
            rule.Children.Add(check);
            rule.Children.Add(box);
            ceilingChecks[resource] = check;
            ceilingBoxes[resource] = box;
            rows.Children.Add(rule);

            return new Border
            {
                Child = rows, Padding = new Thickness(12, 10, 12, 10), Margin = new Thickness(0, 0, 0, 8), CornerRadius = new CornerRadius(6),
                Background = new SolidColorBrush(Color.FromRgb(28, 38, 58)), BorderBrush = new SolidColorBrush(Color.FromRgb(58, 74, 104)), BorderThickness = new Thickness(1)
            };
        }

        private static Button TradeButton(string label, Action act, bool enabled)
        {
            var button = new Button { Content = label, MinWidth = 44, Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(0, 0, 6, 0), IsEnabled = enabled };
            button.Click += (_, _) => act();
            return button;
        }

        private void Sell(ResourceType resource, int amount)
        {
            if (!Market.CanSell(game, player, resource, amount, out string reason)) { StatusText.Text = reason; return; }
            double gold = Market.Sell(game, player, resource, amount);
            StatusText.Text = $"Sold {amount} {Market.Name(resource)} for {gold:0.##} gold.";
            Rebuild();
            changed?.Invoke();
        }

        private void Buy(ResourceType resource, int amount)
        {
            if (!Market.CanBuy(game, player, resource, amount, out string reason)) { StatusText.Text = reason; return; }
            int cost = Market.CostToBuy(game, resource, amount);
            Market.Buy(game, player, resource, amount);
            StatusText.Text = $"Bought {amount} {Market.Name(resource)} for {cost} gold.";
            Rebuild();
            changed?.Invoke();
        }

        // Reads the tick box and the number back into the player's rule for this resource
        private void ApplyRule(ResourceType resource)
        {
            bool on = ceilingChecks[resource].IsChecked == true;
            if (!on)
            {
                if (player.MarketCeiling.Remove(resource))
                    StatusText.Text = $"{ResourceRegistry.Get(resource).DisplayName} will not be sold automatically.";
                return;
            }
            if (!int.TryParse(ceilingBoxes[resource].Text.Trim(), out int ceiling) || ceiling < 0)
            {
                StatusText.Text = "The amount to keep must be a whole number, 0 or more.";
                return;
            }
            player.MarketCeiling[resource] = ceiling;
            StatusText.Text = $"From your next turn, {Market.Name(resource)} over {ceiling} is sold at the market price.";
        }

        private void Close_Click(object sender, RoutedEventArgs e) => Close();
    }
}
