using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace EmpireGame
{
    public enum MessageType
    {
        Info,       // white
        Success,    // green
        Warning,    // orange
        Error,      // red
        Combat,     // yellow
        Movement,   // cyan
        Production, // blue
        Critical    // magenta
    }

    public class GameMessage
    {
        /// <summary>The text shown, with any leading emoji removed (see <see cref="IconKey"/>).</summary>
        public string Text { get; set; }
        public MessageType Type { get; set; }
        public DateTime Timestamp { get; set; }

        /// <summary>Key of the icon drawn beside the message (Themes/Icons.xaml), or null.</summary>
        public string IconKey { get; set; }

        /// <summary>A turn separator ("=== Turn 5 begins ==="), drawn as a ruled heading.</summary>
        public bool IsDivider { get; set; }

        /// <summary>
        /// The first map position written in the text as "(x,y)", if any. Clicking such a
        /// message in the log takes the view there.
        /// </summary>
        public TilePosition? Location { get; set; }
        public bool HasLocation => Location.HasValue;

        public GameMessage(string text, MessageType type)
        {
            Text = text;
            Type = type;
            Timestamp = DateTime.Now;
        }
    }

    public class MessageLog
    {
        private const int MAX_MESSAGES = 1000;

        /// <summary>The messages, oldest first. The log view binds to this directly.</summary>
        public ObservableCollection<GameMessage> Items { get; } = new ObservableCollection<GameMessage>();

        /// <param name="inferType">
        /// True for messages queued by the engine (Game.ProductionMessages), which arrive
        /// without a type: deaths, warnings and arrivals were all shown in "success" green.
        /// The leading emoji says what kind of message it is, so the type is taken from that.
        /// </param>
        public void AddMessage(string text, MessageType type = MessageType.Info, bool inferType = false)
        {
            text ??= string.Empty;
            GameMessage message;

            string trimmed = text.Trim();
            if (trimmed.Length > 6 && trimmed.StartsWith("===") && trimmed.EndsWith("==="))
            {
                message = new GameMessage(trimmed.Trim('=', ' '), MessageType.Info) { IsDivider = true };
            }
            else
            {
                string emoji = Glyphs.LeadingEmoji(text);
                if (inferType)
                    type = TypeFor(emoji);

                Glyphs.TrySplit(text, out string iconKey, out string rest);
                message = new GameMessage(rest, type) { IconKey = iconKey ?? DefaultIcon(type) };

                var place = System.Text.RegularExpressions.Regex.Match(rest, @"\((\d{1,3})\s*,\s*(\d{1,3})\)");
                if (place.Success)
                    message.Location = new TilePosition(int.Parse(place.Groups[1].Value), int.Parse(place.Groups[2].Value));
            }

            Items.Add(message);

            // Keep log from growing too large
            if (Items.Count > MAX_MESSAGES)
                Items.RemoveAt(0);
        }

        private static MessageType TypeFor(string emoji) => emoji switch
        {
            "💀" => MessageType.Error,
            "⚠" or "🔴" => MessageType.Warning,
            "🟢" => MessageType.Success,
            "💥" or "💣" or "🛡" => MessageType.Combat,
            "🛬" or "✈" or "⛽" or "🚛" or "♻" => MessageType.Movement,
            "📻" => MessageType.Info,
            _ => MessageType.Production
        };

        // A message with no emoji of its own still gets a mark when its type calls for one.
        private static string DefaultIcon(MessageType type) => type switch
        {
            MessageType.Warning => "Warning",
            MessageType.Error => "Cross",
            MessageType.Critical => "Warning",
            MessageType.Combat => "Sword",
            MessageType.Success => "Check",
            _ => null
        };

        public List<GameMessage> GetMessages()
        {
            return new List<GameMessage>(Items);
        }

        public void Clear()
        {
            Items.Clear();
        }
    }
}
