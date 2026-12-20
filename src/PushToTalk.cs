using System;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace JohnBeClippin
{
    internal sealed partial class Shell
    {
        int pendingModifier, waitForRelease;
        int? detectedDiscord;
        volatile int heldSlots;
        // Publish both bindings in a single write to the capture thread.
        // Game uses 11 bits. Discord can additionally specify left/right modifiers.
        volatile int talkKeys;
        static readonly Func<int, bool> CheckKey = Shortcuts.Held;

        int DiscordKey
        {
            get { return settings.DiscordAuto ? detectedDiscord.GetValueOrDefault() : settings.DiscordKey; }
        }

        bool TalkHeld() { return TalkHeld(CheckKey); }

        internal bool TalkHeld(Func<int, bool> down)
        {
            int pair = talkKeys;
            int game = pair & 2047, discord = pair >> 11;
            int active = 0;
            if (binding == 0)
            {
                // The press used to rebind a key is not a request to record.
                int skip = Volatile.Read(ref waitForRelease);
                if (skip != 0 && (skip != (game & 255) && skip != (discord & 255) || !down(skip)))
                {
                    Interlocked.CompareExchange(ref waitForRelease, 0, skip);
                    skip = 0;
                }
                if (game != 0 && (game & 255) != skip && down(game)) active |= 1;
                if (discord != 0 && (discord & 255) != skip && down(discord)) active |= 2;
            }
            heldSlots = active;
            return active != 0;
        }

        internal void SetDetectedDiscord(int combo)
        {
            if (!settings.DiscordAuto || settings.Mode != 2 || detectedDiscord == combo) return;
            detectedDiscord = combo;
            // Also update while hidden in the tray, where dashboard rendering stops.
            UpdateTalkKeys();
        }

        void ToggleDiscordAuto()
        {
            settings.DiscordAuto = !settings.DiscordAuto;
            detectedDiscord = null;
            Changed();
        }

        void ClearTalk(bool discord)
        {
            if (discord)
            {
                settings.DiscordAuto = false;
                detectedDiscord = null;
                settings.DiscordKey = 0;
            }
            else settings.TalkKey = 0;
            Changed();
        }

        void TalkLabel(string name, string clear, int combo, bool listening, bool auto)
        {
            Button button = Btn(name);
            string label = combo == 0 ? "Set key" : Shortcuts.Label(combo);
            string caption = listening ? "Press key or mouse…" : label;
            if (caption.Length > 20)
                button.Content = new Viewbox { StretchDirection = StretchDirection.DownOnly,
                    Child = new TextBlock { Text = caption } };
            else button.Content = caption;
            bool remove = !listening && combo != 0;
            Btn(clear).Visibility = Show(remove);
            button.Padding = new Thickness(5,0,remove ? 27 : 5,0);
            button.FontSize = caption.Length > 15 ? 12 : 14;
            button.ToolTip = listening ? "Press Esc to cancel." :
                (auto ? "Following Discord. Click to override." : "Click to set a key or mouse button.") +
                (combo != 0 ? "\nHold " + label + " to include your mic." : "");
        }

        void UpdateTalkKeys()
        {
            int game = settings.TalkKey, discord = DiscordKey;
            bool conflict = Shortcuts.Conflicts(settings.Hotkey, discord);
            bool gameConflict = Shortcuts.Conflicts(settings.Hotkey, game);
            talkKeys = settings.Mode == 2 ? (gameConflict ? 0 : game) | ((conflict ? 0 : discord) << 11) : 0;
            bool auto = settings.DiscordAuto;
            TalkLabel("Talk", "ClearGame", game, binding == 2, false);
            TalkLabel("DiscordTalk", "ClearDiscord", discord, binding == 3, auto);
            var follow = Btn("DiscordAuto");
            follow.Foreground = auto ? Color("Accent") : Color("Muted");
            follow.BorderBrush = auto ? Color("Accent") : Color("Rule");
            follow.Background = auto ? Color("Rule") : Brushes.Transparent;
            follow.ToolTip = auto ? "Auto is on. Follow Discord’s default push-to-talk shortcut." :
                                     "Auto is off. Click to follow Discord’s default push-to-talk shortcut.";
            System.Windows.Automation.AutomationProperties.SetItemStatus(follow, auto ? "On" : "Off");
            string hint = null;
            if (conflict || gameConflict)
                hint = (conflict ? "Discord" : "In-game") + " overlaps your save hotkey. Change one shortcut to enable both.";
            else if (auto && detectedDiscord == 0)
                hint = "No Discord shortcut detected. Click Set key to assign one manually.";
            else if (!auto && discord == 0 && game == 0)
                hint = "Choose at least one shortcut to include your microphone.";
            else if (auto && detectedDiscord == null && settings.Paused)
                hint = "Resume recording to check Discord’s shortcut.";
            Label("TalkHint").Text = hint ?? "";
            Label("TalkHint").Visibility = Show(hint != null && settings.Mode == 2);
        }
    }
}
