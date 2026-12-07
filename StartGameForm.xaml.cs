using System.Windows;
using System.Windows.Controls;

namespace EmpireGame
{
    public partial class StartGameForm : Window
    {
        public GameSettings Settings { get; private set; }

        /// <summary>
        /// Set when the player chose a saved game instead of starting a new one. The dialog
        /// then closes as accepted with Settings left null; the caller checks this first.
        /// </summary>
        public SaveGame.Loaded LoadedGame { get; private set; }
        public string LoadedFileName { get; private set; }
        private List<ComboBox> aiPersonalityComboBoxes = new List<ComboBox>();

        // Where this form's choices are remembered; null for a form that must not touch the
        // player's file (the previews and the self-test).
        private readonly string choicesPath;

        /// <summary>The form as the player left it last time (StartChoices), or with the defaults.</summary>
        public StartGameForm() : this(StartChoices.Load(), StartChoices.DefaultPath)
        {
        }

        /// <summary>The form showing the given choices, remembered to the given file when a game starts.</summary>
        internal StartGameForm(StartChoices choices, string rememberTo)
        {
            choicesPath = rememberTo;
            InitializeComponent();

            // The board behind the settings, and a size that fits the screen: the form is
            // large, and a small laptop screen is not
            BoardBrush.ImageSource = TitleBoard.Picture;
            Rect room = SystemParameters.WorkArea;
            if (room.Width > 0 && room.Height > 0)
            {
                Width = Math.Min(Width, room.Width - 16);
                Height = Math.Min(Height, room.Height - 16);
            }

            // Store references to AI personality combo boxes
            aiPersonalityComboBoxes.Add(AI1PersonalityCombo);
            aiPersonalityComboBoxes.Add(AI2PersonalityCombo);
            aiPersonalityComboBoxes.Add(AI3PersonalityCombo);
            aiPersonalityComboBoxes.Add(AI4PersonalityCombo);
            aiPersonalityComboBoxes.Add(AI5PersonalityCombo);
            aiPersonalityComboBoxes.Add(AI6PersonalityCombo);
            aiPersonalityComboBoxes.Add(AI7PersonalityCombo);

            InitializeAIPersonalitySelectors();
            UpdateAIPersonalityVisibility();
            Show(choices);
        }

        private static void SelectIndex(ComboBox combo, int index)
        {
            if (index >= 0 && index < combo.Items.Count) combo.SelectedIndex = index;   // otherwise the form's own default stays
        }

        private static void SelectTag(ComboBox combo, int tag)
        {
            foreach (object item in combo.Items)
                if (item is ComboBoxItem entry && entry.Tag?.ToString() == tag.ToString())
                {
                    combo.SelectedItem = entry;
                    return;
                }
        }

        private static int TagOf(ComboBox combo, int fallback) =>
            combo.SelectedItem is ComboBoxItem entry && int.TryParse(entry.Tag?.ToString(), out int value) ? value : fallback;

        /// <summary>
        /// Puts remembered choices into the controls. Anything the form does not offer (a
        /// map size since removed, a personality no longer in the list) is skipped and the
        /// control keeps its default.
        /// </summary>
        private void Show(StartChoices choices)
        {
            if (choices == null) return;

            CommanderNameTextBox.Text = choices.CommanderName;
            SelectIndex(MapTypeCombo, choices.MapType);
            SelectTag(MapSizeCombo, choices.MapSize);
            SelectIndex(OpponentsCombo, choices.Opponents - 1);
            SelectIndex(DifficultyCombo, choices.Difficulty);
            SelectIndex(ResourcesCombo, choices.Resources);
            StartingGoldTextBox.Text = choices.StartingGold.ToString();
            StartingSteelTextBox.Text = choices.StartingSteel.ToString();
            StartingOilTextBox.Text = choices.StartingOil.ToString();
            SelectTag(TileSizeCombo, choices.TileSize);
            SelectTag(AnimationSpeedCombo, choices.AnimationDelay);

            // Opponents by name. A name repeated in the file is taken once: the availability
            // pass below would otherwise leave two places showing the same personality.
            var taken = new HashSet<string>();
            for (int i = 0; i < aiPersonalityComboBoxes.Count && i < choices.Opponent.Count; i++)
            {
                string wanted = choices.Opponent[i];
                if (wanted == null || !taken.Add(wanted)) continue;
                ComboBox combo = aiPersonalityComboBoxes[i];
                combo.SelectionChanged -= AIPersonalityCombo_SelectionChanged;
                foreach (ComboBoxItem item in combo.Items)
                    if (item.Tag is AIPersonality personality && personality.Name == wanted)
                    {
                        combo.SelectedItem = item;
                        break;
                    }
                combo.SelectionChanged += AIPersonalityCombo_SelectionChanged;
            }
            UpdateAIPersonalityVisibility();
            UpdateAIPersonalityAvailability();
        }

        /// <summary>What the controls show now, as it would be remembered.</summary>
        internal StartChoices CurrentChoices()
        {
            var defaults = new StartChoices();
            int Number(TextBox box, int fallback) => int.TryParse(box.Text, out int value) && value >= 0 ? value : fallback;
            return new StartChoices
            {
                CommanderName = string.IsNullOrWhiteSpace(CommanderNameTextBox.Text) ? defaults.CommanderName : CommanderNameTextBox.Text.Trim(),
                MapType = MapTypeCombo.SelectedIndex,
                MapSize = TagOf(MapSizeCombo, defaults.MapSize),
                Opponents = OpponentsCombo.SelectedIndex + 1,
                Difficulty = DifficultyCombo.SelectedIndex,
                Resources = ResourcesCombo.SelectedIndex,
                StartingGold = Number(StartingGoldTextBox, defaults.StartingGold),
                StartingSteel = Number(StartingSteelTextBox, defaults.StartingSteel),
                StartingOil = Number(StartingOilTextBox, defaults.StartingOil),
                TileSize = TagOf(TileSizeCombo, defaults.TileSize),
                AnimationDelay = TagOf(AnimationSpeedCombo, defaults.AnimationDelay),
                // Every place, shown or not, so raising the number of opponents next time brings back who was there
                Opponent = aiPersonalityComboBoxes
                    .Select(combo => ((combo.SelectedItem as ComboBoxItem)?.Tag as AIPersonality)?.Name).ToList()
            };
        }

        private void InitializeAIPersonalitySelectors()
        {
            var personalities = AIPersonality.LoadPersonalities();

            for (int comboIndex = 0; comboIndex < aiPersonalityComboBoxes.Count; comboIndex++)
            {
                var combo = aiPersonalityComboBoxes[comboIndex];
                combo.Items.Clear();

                foreach (var personality in personalities)
                {
                    var item = new ComboBoxItem
                    {
                        Content = personality.ToString(),
                        Tag = personality
                    };
                    combo.Items.Add(item);
                }

                // Add event handler for selection changes
                combo.SelectionChanged += AIPersonalityCombo_SelectionChanged;

                // Set default selection - use different personality for each combo box
                if (comboIndex < personalities.Count)
                {
                    // Assign different personalities to each combo by index
                    var defaultPersonality = personalities[comboIndex];
                    foreach (ComboBoxItem item in combo.Items)
                    {
                        if (item.Tag is AIPersonality p && p.Name == defaultPersonality.Name)
                        {
                            combo.SelectedItem = item;
                            break;
                        }
                    }
                }
                else
                {
                    // If we have more combo boxes than personalities, start over
                    var defaultPersonality = personalities[comboIndex % personalities.Count];
                    foreach (ComboBoxItem item in combo.Items)
                    {
                        if (item.Tag is AIPersonality p && p.Name == defaultPersonality.Name)
                        {
                            combo.SelectedItem = item;
                            break;
                        }
                    }
                }
            }

            // Update availability to gray out duplicates if any are visible by default
            UpdateAIPersonalityAvailability();
        }
        private void AIPersonalityCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            UpdateAIPersonalityAvailability();
        }

        private void UpdateAIPersonalityAvailability()
        {
            int numberOfOpponents = OpponentsCombo.SelectedIndex + 1;

            // Collect all currently selected personalities
            var selectedPersonalities = new HashSet<string>();
            for (int i = 0; i < numberOfOpponents && i < aiPersonalityComboBoxes.Count; i++)
            {
                if (aiPersonalityComboBoxes[i].SelectedItem is ComboBoxItem selectedItem &&
                    selectedItem.Tag is AIPersonality selected)
                {
                    selectedPersonalities.Add(selected.Name);
                }
            }

            // Update each combo box
            for (int i = 0; i < numberOfOpponents && i < aiPersonalityComboBoxes.Count; i++)
            {
                var combo = aiPersonalityComboBoxes[i];

                // Get the currently selected personality (not the ComboBoxItem)
                AIPersonality currentSelection = null;
                if (combo.SelectedItem is ComboBoxItem currentItem && currentItem.Tag is AIPersonality currentPersonality)
                {
                    currentSelection = currentPersonality;
                }

                // Temporarily remove selection changed handler to avoid recursion
                combo.SelectionChanged -= AIPersonalityCombo_SelectionChanged;

                // Clear and rebuild items with proper enabled state
                combo.Items.Clear();

                var allPersonalities = AIPersonality.LoadPersonalities();
                ComboBoxItem itemToSelect = null;

                foreach (var personality in allPersonalities)
                {
                    var item = new ComboBoxItem
                    {
                        Content = personality.ToString(),
                        Tag = personality
                    };

                    // Disable if already selected in another combo box, but not if it's the current selection
                    if (selectedPersonalities.Contains(personality.Name) &&
                        (currentSelection == null || personality.Name != currentSelection.Name))
                    {
                        item.IsEnabled = false;
                        item.Foreground = System.Windows.Media.Brushes.Gray;
                    }

                    combo.Items.Add(item);

                    // Remember which item to select based on previous selection
                    if (currentSelection != null && personality.Name == currentSelection.Name)
                    {
                        itemToSelect = item;
                    }
                }

                // Restore previous selection
                if (itemToSelect != null)
                {
                    combo.SelectedItem = itemToSelect;
                }
                else
                {
                    // If nothing is selected, select the first available personality
                    foreach (ComboBoxItem item in combo.Items)
                    {
                        if (item.IsEnabled)
                        {
                            combo.SelectedItem = item;
                            break;
                        }
                    }
                }

                // Re-add selection changed handler
                combo.SelectionChanged += AIPersonalityCombo_SelectionChanged;
            }
        }


        private void UpdateAIPersonalityVisibility()
        {
            int numberOfOpponents = OpponentsCombo.SelectedIndex + 1;

            // The whole row, label and list: hiding only the list left "Opponent 7:" and the
            // rest on screen with nothing beside them
            for (int i = 0; i < aiPersonalityComboBoxes.Count; i++)
            {
                var row = (FrameworkElement)aiPersonalityComboBoxes[i].Parent;
                row.Visibility = i < numberOfOpponents ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        private void OpponentsCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            UpdateAIPersonalityVisibility();
        }

        private List<AIPersonality> GetSelectedAIPersonalities()
        {
            int numberOfOpponents = OpponentsCombo.SelectedIndex + 1;
            var selectedPersonalities = new List<AIPersonality>();
            var usedNames = new HashSet<string>();
            var allPersonalities = AIPersonality.LoadPersonalities();
            var random = new Random();

            for (int i = 0; i < numberOfOpponents; i++)
            {
                AIPersonality personality = null;

                // The combo items are ComboBoxItems carrying the personality in Tag —
                // SelectedItem is never an AIPersonality directly, so unwrap it.
                AIPersonality selected = null;
                if (i < aiPersonalityComboBoxes.Count)
                {
                    var selectedItem = aiPersonalityComboBoxes[i].SelectedItem;
                    selected = selectedItem as AIPersonality
                               ?? (selectedItem as ComboBoxItem)?.Tag as AIPersonality;
                }

                if (selected != null)
                {
                    if (!usedNames.Contains(selected.Name))
                    {
                        personality = selected;
                    }
                    else
                    {
                        var availablePersonalities = allPersonalities
                            .Where(p => !usedNames.Contains(p.Name))
                            .ToList();

                        if (availablePersonalities.Count > 0)
                        {
                            personality = availablePersonalities[random.Next(availablePersonalities.Count)];
                        }
                    }
                }

                if (personality == null)
                {
                    var availablePersonalities = allPersonalities
                        .Where(p => !usedNames.Contains(p.Name))
                        .ToList();

                    if (availablePersonalities.Count > 0)
                    {
                        personality = availablePersonalities[random.Next(availablePersonalities.Count)];
                    }
                    else
                    {
                        personality = new AIPersonality($"AI Commander {i + 1}", AIPlaystyle.Balanced);
                    }
                }

                selectedPersonalities.Add(personality);
                usedNames.Add(personality.Name);
            }

            return selectedPersonalities;
        }

        private void StartButton_Click(object sender, RoutedEventArgs e)
        {
            // Validate commander name
            if (string.IsNullOrWhiteSpace(CommanderNameTextBox.Text))
            {
                MessageBox.Show("Please enter a commander name!", "Validation Error", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            // Validate starting resources
            if (!int.TryParse(StartingGoldTextBox.Text, out int startingGold) || startingGold < 0)
            {
                MessageBox.Show("Please enter a valid starting gold amount (0 or greater)!", "Validation Error", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (!int.TryParse(StartingSteelTextBox.Text, out int startingSteel) || startingSteel < 0)
            {
                MessageBox.Show("Please enter a valid starting steel amount (0 or greater)!", "Validation Error", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (!int.TryParse(StartingOilTextBox.Text, out int startingOil) || startingOil < 0)
            {
                MessageBox.Show("Please enter a valid starting oil amount (0 or greater)!", "Validation Error", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            // Map seed: blank means a random map
            int seed = 0;
            string seedText = SeedTextBox.Text.Trim();
            if (seedText.Length > 0 && (!int.TryParse(seedText, out seed) || seed <= 0))
            {
                MessageBox.Show("The map seed must be a whole number from 1 to 2147483647, or blank for a random map.", "Validation Error", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            // Get selected AI personalities
            var aiPersonalities = GetSelectedAIPersonalities();

            // Create settings object
            Settings = new GameSettings
            {
                CommanderName = CommanderNameTextBox.Text.Trim(),
                MapType = (MapType)MapTypeCombo.SelectedIndex,
                MapSize = int.Parse(((ComboBoxItem)MapSizeCombo.SelectedItem).Tag.ToString()),
                NumberOfOpponents = OpponentsCombo.SelectedIndex + 1,
                Difficulty = (Difficulty)DifficultyCombo.SelectedIndex,
                ResourceAbundance = (ResourceAbundance)ResourcesCombo.SelectedIndex,
                StartingGold = startingGold,
                StartingSteel = startingSteel,
                StartingOil = startingOil,
                InitialTileSize = int.Parse(((ComboBoxItem)TileSizeCombo.SelectedItem).Tag.ToString()),
                AnimationDelay = int.Parse(((ComboBoxItem)AnimationSpeedCombo.SelectedItem).Tag.ToString()),
                AIPersonalities = aiPersonalities,
                Seed = seed
            };

            // Remember the form for next time. The seed is not kept (see StartChoices).
            if (choicesPath != null)
                CurrentChoices().Save(choicesPath);

            DialogResult = true;
            Close();
        }
        private void LoadSavedButton_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Load Game",
                Filter = SaveGame.FileFilter,
                InitialDirectory = SaveGame.SaveFolder
            };
            if (dialog.ShowDialog(this) != true)
                return;   // back to the form; nothing chosen

            try
            {
                LoadedGame = SaveGame.Load(dialog.FileName);
            }
            catch (System.Exception ex)
            {
                MessageBox.Show($"That file could not be loaded.\n\n{ex.Message}", "Load Game", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;   // the form stays open: pick another file or start a new game
            }

            LoadedFileName = System.IO.Path.GetFileName(dialog.FileName);
            DialogResult = true;
            Close();
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }
    }
}