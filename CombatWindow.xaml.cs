using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;

namespace EmpireGame
{
    /// <summary>
    /// Plays back a fight that <see cref="Game.CalculateCombat"/> has already resolved.
    /// </summary>
    /// <remarks>
    /// The presentation is graphical - life as pips, each round's scores as opposing bars, the
    /// units lunging and recoiling - but the contract with the callers is unchanged and must stay
    /// so: the constructor rewinds both units' Life to their pre-fight values; the shown rounds
    /// re-apply it; on a retreat that stands, AttackerRetreated is true, AttackerWon/DefenderWon
    /// are cleared and veteran status is restored; and Life is left at whatever the last shown
    /// round produced, because MainWindow reads it afterwards.
    /// </remarks>
    public partial class CombatWindow : Window
    {
        private CombatResult combatResult;
        private List<Player> players;
        private int currentRoundIndex = 0;
        private bool skipAnimation = false;
        private bool allowEscape = true;
        private bool combatComplete = false;

        private readonly int attackerMaxLife;
        private readonly int defenderMaxLife;

        private const double ScoreBarWidth = 210;
        private const double LungeDistance = 34;

        private static readonly Color PipAlive = Color.FromRgb(50, 220, 90);
        private static readonly Color PipLow = Color.FromRgb(255, 170, 40);
        private static readonly Color PipLost = Color.FromRgb(52, 60, 78);
        private static readonly Color PipHit = Color.FromRgb(255, 70, 60);
        private static readonly Color ScoreNeutral = Color.FromRgb(91, 200, 255);
        private static readonly Color ScoreWinner = Color.FromRgb(255, 212, 59);
        private static readonly Color ScoreLoser = Color.FromRgb(90, 104, 128);

        public bool AttackerRetreated { get; private set; }

        public CombatWindow(CombatResult result, List<Player> players, bool allowRetreat = true)
        {
            InitializeComponent();
            combatResult = result;
            this.players = players;
            // Replays of already-resolved combats (AI attacks) must not offer retreat —
            // the model state was finalized when the combat actually happened.
            allowEscape = allowRetreat;
            AttackerRetreated = false;

            // Reset units to their initial life values for display
            combatResult.Attacker.Life = combatResult.AttackerInitialLife;
            if (combatResult.Defender != null)
                combatResult.Defender.Life = combatResult.DefenderInitialLife;

            attackerMaxLife = Math.Max(1, Math.Max(combatResult.Attacker.MaxLife, combatResult.AttackerInitialLife));
            defenderMaxLife = combatResult.Defender == null ? 1
                : Math.Max(1, Math.Max(combatResult.Defender.MaxLife, combatResult.DefenderInitialLife));

            // Load unit icons
            // Use the pre-fight veteran state: the winner has already been promoted by
            // CalculateCombat, and its veteran icon gave the result away in round 1.
            LoadUnitIcon(AttackerIcon, combatResult.Attacker, combatResult.AttackerWasVeteran);
            if (combatResult.Defender != null)
                LoadUnitIcon(DefenderIcon, combatResult.Defender, combatResult.DefenderWasVeteran);

            // Set up initial display with player identification
            AttackerName.Text = $"{GetPlayerName(combatResult.Attacker.OwnerId)} {combatResult.Attacker.GetName()}";
            if (combatResult.Defender != null)
            {
                DefenderName.Text = $"{GetPlayerName(combatResult.Defender.OwnerId)} {combatResult.Defender.GetName()}";
                DefenderName.Foreground = new SolidColorBrush(GetPlayerColor(combatResult.Defender.OwnerId));
            }
            else if (combatResult.DefendingStructure != null)
            {
                DefenderName.Text = $"{GetPlayerName(combatResult.DefendingStructure.OwnerId)} {combatResult.DefendingStructure.GetType().Name}";
                DefenderName.Foreground = new SolidColorBrush(GetPlayerColor(combatResult.DefendingStructure.OwnerId));
            }

            // Color code attacker name
            AttackerName.Foreground = new SolidColorBrush(GetPlayerColor(combatResult.Attacker.OwnerId));

            BuildPips(AttackerLifePips, attackerMaxLife);
            BuildPips(DefenderLifePips, defenderMaxLife);
            UpdateLifeDisplay(false); // Initial display without animation

            // Start combat animation
            Loaded += async (s, e) =>
            {
                await Task.Delay(500); // Brief pause before starting
                await PlayCombat();
            };
        }

        private void LoadUnitIcon(Image imageControl, Unit unit, bool isVeteran)
        {
            try
            {
                string appDirectory = AppDomain.CurrentDomain.BaseDirectory;
                string iconBasePath = Path.Combine(appDirectory, "Resources\\Empire_Icons");

                // Same name mapping as the map, so a Tanker or Transport gets the picture it
                // has there instead of a blank circle. Satellites use their own type name.
                string unitTypeName = unit.GetType().Name;
                if (!MapRenderer.IconFileNameMap.TryGetValue(unitTypeName, out string iconFileName))
                    iconFileName = unit is ASATSatellite ? "OrbitingSatellite" : unitTypeName;

                // Not every unit has a veteran picture; fall back to the regular one
                string iconPath = Path.Combine(iconBasePath, isVeteran ? "Veteran" : "Units", $"{iconFileName}.png");
                if (!File.Exists(iconPath))
                    iconPath = Path.Combine(iconBasePath, "Units", $"{iconFileName}.png");

                if (File.Exists(iconPath))
                {
                    BitmapImage bitmap = new BitmapImage();
                    bitmap.BeginInit();
                    bitmap.UriSource = new Uri(iconPath, UriKind.Absolute);
                    bitmap.CacheOption = BitmapCacheOption.OnLoad;
                    bitmap.EndInit();
                    imageControl.Source = bitmap;
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Failed to load unit icon: {ex.Message}");
            }
        }

        private string GetPlayerName(int playerId)
        {
            var player = players?.FirstOrDefault(p => p.PlayerId == playerId);
            if (player != null) return player.Name;
            string[] fallback = { "Blue", "Red", "Green", "Yellow", "Orange", "Purple", "Cyan", "Pink" };
            return playerId >= 0 && playerId < fallback.Length ? fallback[playerId] : $"Player {playerId + 1}";
        }

        private Color GetPlayerColor(int playerId)
        {
            Color color = MapRenderer.PlayerColor(playerId);
            return color == Colors.Gray ? Colors.White : color;
        }

        // ───────────────────────── life pips ─────────────────────────

        private static void BuildPips(StackPanel panel, int maxLife)
        {
            panel.Children.Clear();
            double width = Math.Max(4, Math.Min(16, Math.Floor(196.0 / maxLife) - 3));
            for (int i = 0; i < maxLife; i++)
            {
                panel.Children.Add(new Border
                {
                    Width = width,
                    Height = 16,
                    CornerRadius = new CornerRadius(3),
                    Margin = new Thickness(1.5, 0, 1.5, 0),
                    Background = new SolidColorBrush(PipLost),
                    Tag = false   // lit?
                });
            }
        }

        private static void SetPips(StackPanel panel, int life, int maxLife, bool animate)
        {
            Color alive = life * 3 <= maxLife ? PipLow : PipAlive;   // a third or less: amber
            for (int i = 0; i < panel.Children.Count; i++)
            {
                var pip = (Border)panel.Children[i];
                bool lit = i < life;
                bool wasLit = (bool)pip.Tag;
                pip.Tag = lit;

                var brush = new SolidColorBrush(lit ? alive : PipLost);
                pip.Background = brush;

                // A point just lost flashes red before going dark
                if (animate && wasLit && !lit)
                    brush.BeginAnimation(SolidColorBrush.ColorProperty,
                        new ColorAnimation(PipHit, PipLost, TimeSpan.FromMilliseconds(550)));
            }
        }

        private void UpdateLifeDisplay(bool animate)
        {
            int attackerLife = Math.Max(0, combatResult.Attacker.Life);
            int defenderLife = Math.Max(0, combatResult.Defender.Life);

            SetPips(AttackerLifePips, attackerLife, attackerMaxLife, animate);
            SetPips(DefenderLifePips, defenderLife, defenderMaxLife, animate);
            AttackerLife.Text = $"{attackerLife} / {attackerMaxLife}";
            DefenderLife.Text = $"{defenderLife} / {defenderMaxLife}";
        }

        // ───────────────────────── round animation ─────────────────────────

        private static void SetBar(Border bar, double width, Color color, bool animate)
        {
            bar.Background = new SolidColorBrush(color);
            if (animate)
            {
                bar.BeginAnimation(WidthProperty, new DoubleAnimation(0, width, TimeSpan.FromMilliseconds(420))
                {
                    EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
                });
            }
            else
            {
                bar.BeginAnimation(WidthProperty, null);
                bar.Width = width;
            }
        }

        // Both bars share one scale, so the longer bar is the higher score.
        private void ShowScores(CombatRound round, bool animate)
        {
            bool defenderRolls = round.DefenderRoll != 0 || round.DefenderScore != 0;
            double attacker = Math.Max(0, round.AttackerScore);
            double defender = defenderRolls ? Math.Max(0, round.DefenderScore) : 0;
            double scale = Math.Max(1, Math.Max(attacker, defender));

            SetBar(AttackerScoreBar, ScoreBarWidth * attacker / scale, ScoreNeutral, animate);
            SetBar(DefenderScoreBar, ScoreBarWidth * defender / scale, ScoreNeutral, animate);
            AttackerRoll.Text = round.AttackerScore.ToString();
            DefenderRoll.Text = defenderRolls ? round.DefenderScore.ToString() : "—";
            AttackerRoll.Foreground = DefenderRoll.Foreground = new SolidColorBrush(ScoreNeutral);
        }

        private void ClearScores()
        {
            SetBar(AttackerScoreBar, 0, ScoreNeutral, false);
            SetBar(DefenderScoreBar, 0, ScoreNeutral, false);
            AttackerRoll.Text = "";
            DefenderRoll.Text = "";
        }

        private void MarkRoundWinner(CombatRound round)
        {
            Color attacker = round.Tie ? ScoreNeutral : round.AttackerWon ? ScoreWinner : ScoreLoser;
            Color defender = round.Tie ? ScoreNeutral : round.AttackerWon ? ScoreLoser : ScoreWinner;
            AttackerScoreBar.Background = new SolidColorBrush(attacker);
            DefenderScoreBar.Background = new SolidColorBrush(defender);
            AttackerRoll.Foreground = new SolidColorBrush(attacker);
            DefenderRoll.Foreground = new SolidColorBrush(defender);
        }

        // The unit darts toward its opponent and back.
        private static void Lunge(TranslateTransform shift, double distance)
        {
            shift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, distance, TimeSpan.FromMilliseconds(130))
            {
                AutoReverse = true,
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
            });
        }

        // The unit that lost the round flashes red and shudders.
        private static void Recoil(TranslateTransform shift, UIElement flash)
        {
            flash.BeginAnimation(OpacityProperty, new DoubleAnimation(0.7, 0, TimeSpan.FromMilliseconds(380)));

            var shake = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(320) };
            double[] offsets = { -9, 9, -6, 6, -3, 0 };
            for (int i = 0; i < offsets.Length; i++)
                shake.KeyFrames.Add(new LinearDoubleKeyFrame(offsets[i], KeyTime.FromPercent((i + 1) / (double)offsets.Length)));
            shift.BeginAnimation(TranslateTransform.XProperty, shake);
        }

        private async Task PlayCombat()
        {
            foreach (CombatRound round in combatResult.Rounds)
            {
                // A retreat ends the fight — the remaining precomputed rounds never
                // happen, so their damage must not be applied.
                if (AttackerRetreated)
                    break;

                if (skipAnimation)
                {
                    // Apply all remaining rounds instantly
                    ApplyRoundResults(round);
                    continue;
                }

                // Show retreat button at the start of each round (except the first)
                if (currentRoundIndex > 0 && allowEscape && combatResult.Attacker.Life > 0)
                {
                    RetreatButton.Visibility = Visibility.Visible;
                }

                // Clear previous round result
                RoundResult.Text = "";
                ClearScores();

                // The clash: the attacker always strikes; the defender strikes back unless
                // it cannot answer this round (ranged artillery, a supply-disrupting sapper).
                bool defenderRolls = round.DefenderRoll != 0 || round.DefenderScore != 0;
                Lunge(AttackerShift, LungeDistance);
                if (defenderRolls) Lunge(DefenderShift, -LungeDistance);
                await Task.Delay(skipAnimation ? 60 : 280);

                // The scores fill in
                ShowScores(round, animate: !skipAnimation);
                await Task.Delay(skipAnimation ? 60 : 520);

                // Show result
                MarkRoundWinner(round);
                if (round.Tie)
                {
                    RoundResult.Text = "TIE! Both units take damage!";
                    RoundResult.Foreground = Brushes.Orange;
                    Recoil(AttackerShift, AttackerHitFlash);
                    Recoil(DefenderShift, DefenderHitFlash);
                }
                else if (round.AttackerWon)
                {
                    RoundResult.Text = $"{GetPlayerName(combatResult.Attacker.OwnerId)} {combatResult.Attacker.GetName()} wins this round!";
                    RoundResult.Foreground = new SolidColorBrush(GetPlayerColor(combatResult.Attacker.OwnerId));
                    Recoil(DefenderShift, DefenderHitFlash);
                }
                else
                {
                    RoundResult.Text = $"{GetPlayerName(combatResult.Defender.OwnerId)} {combatResult.Defender.GetName()} wins this round!";
                    RoundResult.Foreground = new SolidColorBrush(GetPlayerColor(combatResult.Defender.OwnerId));
                    Recoil(AttackerShift, AttackerHitFlash);
                }

                // Update life values with animation
                combatResult.Attacker.Life = round.AttackerLifeAfter;
                combatResult.Defender.Life = round.DefenderLifeAfter;
                UpdateLifeDisplay(true); // Animate the life change

                // PAUSE after life changes so user can see what happened
                await Task.Delay(skipAnimation ? 60 : 950);

                RetreatButton.Visibility = Visibility.Hidden;
                currentRoundIndex++;

                // Check if combat is over
                if (combatResult.Attacker.Life <= 0 || combatResult.Defender.Life <= 0)
                    break;
            }

            // A retreat only stands if it ended the fight with both sides alive — if
            // the round in progress killed either side, the normal outcome applies.
            if (AttackerRetreated)
            {
                if (combatResult.Attacker.Life <= 0 ||
                    (combatResult.Defender != null && combatResult.Defender.Life <= 0))
                {
                    AttackerRetreated = false;
                }
                else
                {
                    // The fight was cut short, so the precomputed full-fight verdict
                    // no longer applies — callers must not delete a living defender
                    // or a living attacker based on it.
                    combatResult.AttackerWon = false;
                    combatResult.DefenderWon = false;

                    // Nor does the promotion that verdict carried: nobody won this fight.
                    combatResult.Attacker.IsVeteran = combatResult.AttackerWasVeteran;
                    if (combatResult.Defender != null)
                        combatResult.Defender.IsVeteran = combatResult.DefenderWasVeteran;
                }
            }

            // Rounds applied while skipping never touched the display: bring the pips up to
            // the final values (they used to stay at the last animated round).
            UpdateLifeDisplay(false);
            if (skipAnimation) ClearScores();

            // Show final result
            await ShowFinalResult();
        }

        private void ApplyRoundResults(CombatRound round)
        {
            combatResult.Attacker.Life = round.AttackerLifeAfter;
            combatResult.Defender.Life = round.DefenderLifeAfter;
        }

        // ───────────────────────── outcome ─────────────────────────

        private void Celebrate(Grid iconHost, System.Windows.Shapes.Ellipse backdrop, Color color)
        {
            backdrop.Stroke = new SolidColorBrush(color);
            backdrop.StrokeThickness = 3;
            iconHost.Effect = new DropShadowEffect { Color = color, BlurRadius = 30, ShadowDepth = 0, Opacity = 0.95 };
        }

        // A unit earns the veteran banner only by being promoted in THIS fight. It used to be
        // shown for any veteran that won, including one that had been a veteran for years.
        private async Task ShowPromotion(Image icon, Unit unit)
        {
            await Task.Delay(skipAnimation ? 100 : 500);
            LoadUnitIcon(icon, unit, isVeteran: true);

            var banner = new TextBlock
            {
                Text = "★ PROMOTED TO VETERAN ★",
                FontSize = 18,
                FontWeight = FontWeights.SemiBold,
                Foreground = Brushes.Gold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Bottom
            };

            Grid? rootGrid = (Content is Border border) ? border.Child as Grid : Content as Grid;
            if (rootGrid != null)
            {
                rootGrid.Children.Add(banner);
                Grid.SetRow(banner, 2);
            }
        }

        private async Task ShowFinalResult()
        {
            combatComplete = true;
            RoundResult.FontSize = 30;

            // Hide instructions and retreat button, show close button
            SpaceInstruction.Visibility = Visibility.Hidden;
            RetreatButton.Visibility = Visibility.Hidden;
            CloseButton.Visibility = Visibility.Visible;

            // A destroyed unit fades
            if (combatResult.Attacker.Life <= 0) AttackerIconHost.Opacity = 0.3;
            if (combatResult.Defender.Life <= 0) DefenderIconHost.Opacity = 0.3;

            if (AttackerRetreated)
            {
                RoundResult.Text = $"{GetPlayerName(combatResult.Attacker.OwnerId)} {combatResult.Attacker.GetName()} retreated!";
                RoundResult.Foreground = Brushes.Yellow;
            }
            else if (combatResult.AttackerWon)
            {
                Color color = GetPlayerColor(combatResult.Attacker.OwnerId);
                RoundResult.Text = $"{GetPlayerName(combatResult.Attacker.OwnerId)} {combatResult.Attacker.GetName()} WINS!";
                RoundResult.Foreground = new SolidColorBrush(color);
                Celebrate(AttackerIconHost, AttackerBackdrop, color);

                if (combatResult.Attacker.IsVeteran && !combatResult.AttackerWasVeteran)
                    await ShowPromotion(AttackerIcon, combatResult.Attacker);
            }
            else if (!combatResult.DefenderWon)
            {
                // Neither side won: a tie round destroyed both, or a ranged artillery
                // volley ended with the target still standing. This used to fall into
                // the branch below and announce the defender as the winner.
                bool bothDestroyed = combatResult.Attacker.Life <= 0 && combatResult.Defender.Life <= 0;
                // A ranged volley is one round the defender does not answer; anything
                // else that ends with both alive is a fight that reached the round limit.
                bool volley = combatResult.Rounds.Count == 1
                              && combatResult.Rounds[0].DefenderRoll == 0 && combatResult.Rounds[0].DefenderScore == 0;
                RoundResult.Text = bothDestroyed ? "Both units destroyed!"
                    : volley ? $"{GetPlayerName(combatResult.Defender.OwnerId)} {combatResult.Defender.GetName()} survives the attack"
                    : "The fight breaks off — both units hold";
                RoundResult.Foreground = Brushes.Yellow;
            }
            else
            {
                Color color = GetPlayerColor(combatResult.Defender.OwnerId);
                RoundResult.Text = $"{GetPlayerName(combatResult.Defender.OwnerId)} {combatResult.Defender.GetName()} WINS!";
                RoundResult.Foreground = new SolidColorBrush(color);
                Celebrate(DefenderIconHost, DefenderBackdrop, color);

                if (combatResult.Defender.IsVeteran && !combatResult.DefenderWasVeteran)
                    await ShowPromotion(DefenderIcon, combatResult.Defender);
            }
        }

        /// <summary>
        /// Developer aid for the render-preview switch: puts the window into the state it has
        /// after the given round, with no animation, so a still image can be taken of it.
        /// </summary>
        internal void ShowRoundForPreview(int roundIndex)
        {
            CombatRound round = combatResult.Rounds[roundIndex];
            combatResult.Attacker.Life = round.AttackerLifeAfter;
            combatResult.Defender.Life = round.DefenderLifeAfter;
            UpdateLifeDisplay(false);
            ShowScores(round, animate: false);
            MarkRoundWinner(round);
            RoundResult.Text = round.Tie ? "TIE! Both units take damage!"
                : $"{(round.AttackerWon ? AttackerName.Text : DefenderName.Text)} wins this round!";
            RetreatButton.Visibility = Visibility.Visible;
        }

        private void RetreatButton_Click(object sender, RoutedEventArgs e)
        {
            if (allowEscape && currentRoundIndex > 0 && combatResult.Attacker.Life > 0)
            {
                // Retreat
                AttackerRetreated = true;
                combatResult.AttackerEscaped = true;
                skipAnimation = true;
            }
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = true;
            Close();
        }

        private void Window_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Space)
            {
                skipAnimation = true;
            }
            else if (e.Key == Key.Escape && allowEscape && !combatComplete && currentRoundIndex > 0 && combatResult.Attacker.Life > 0)
            {
                // Retreat with ESC key
                AttackerRetreated = true;
                combatResult.AttackerEscaped = true;
                skipAnimation = true;
            }
            else if (e.Key == Key.Enter && combatComplete)
            {
                // Also allow Enter key to close after combat
                DialogResult = true;
                Close();
            }
        }
    }
}
