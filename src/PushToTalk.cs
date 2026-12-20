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
        internal readonly MouseTalk mouseTalk = new MouseTalk();

        bool Pressed(int combo, Func<int,bool> down)
        {
            return mouseTalk.Held(combo) ? Shortcuts.ModifiersHeld(combo,down) : down(combo);
        }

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
                if (skip != 0 && (skip != (game & 255) && skip != (discord & 255) || !Pressed(skip,down)))
                {
                    Interlocked.CompareExchange(ref waitForRelease, 0, skip);
                    skip = 0;
                }
                if (game != 0 && (game & 255) != skip && Pressed(game,down)) active |= 1;
                if (discord != 0 && (discord & 255) != skip && Pressed(discord,down)) active |= 2;
            }
            heldSlots = active;
            return active != 0;
        }

        internal void SetDetectedDiscord(int combo)
        {
            if (!settings.DiscordEnabled || !settings.DiscordAuto || settings.Mode != 2 || detectedDiscord == combo) return;
            detectedDiscord = combo;
            // Also update while hidden in the tray, where dashboard rendering stops.
            UpdateTalkKeys();
        }

        void ToggleTalk(bool discord)
        {
            CancelBinding();
            if (discord)
            {
                settings.DiscordEnabled = !settings.DiscordEnabled;
                // Auto must see a fresh discovery result after being re-enabled.
                detectedDiscord = null;
            }
            else settings.GameEnabled = !settings.GameEnabled;
            UpdateTalkKeys(); // close a disabled gate before writing settings
            Changed();
        }

        void ShowTalkSwitch(string name, bool enabled)
        {
            Button toggle = Btn("Toggle" + name);
            string status = enabled ? "On" : "Off";
            toggle.ToolTip = status + " · Click to " + (enabled ? "disable" : "enable") +
                (name == "Discord" ? " Discord" : " in-game") + " push to talk. The shortcut stays saved.";
            System.Windows.Automation.AutomationProperties.SetItemStatus(toggle,status);
            Box(name + "Switch").Background = enabled ? Color("Accent") : Color("Muted");
            Find<FrameworkElement>(name + "Knob").HorizontalAlignment =
                enabled ? HorizontalAlignment.Right : HorizontalAlignment.Left;
            Label(name + "SwitchLabel").Foreground = enabled ? Color("Ink") : Color("Muted");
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

        void TalkLabel(string name, string clear, int combo, bool listening, bool auto, bool enabled)
        {
            Button button = Btn(name);
            button.IsEnabled = enabled;
            string label = combo == 0 ? (enabled ? "Set key" : "Off") : Shortcuts.Label(combo);
            string caption = listening ? "Press key or mouse…" : label;
            if (caption.Length > 16)
                button.Content = new Viewbox { StretchDirection = StretchDirection.DownOnly,
                    Child = new TextBlock { Text = caption } };
            else button.Content = caption;
            bool remove = enabled && !listening && combo != 0;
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
            bool discordOn = settings.DiscordEnabled, gameOn = settings.GameEnabled;
            bool conflict = discordOn && Shortcuts.Conflicts(settings.Hotkey, discord);
            bool gameConflict = gameOn && Shortcuts.Conflicts(settings.Hotkey, game);
            int gameGate = gameOn && !gameConflict ? game : 0;
            int discordGate = discordOn && !conflict ? discord : 0;
            int mask = binding >= 2 ? MouseTalk.All : settings.Mode == 2 && !settings.Paused ?
                MouseTalk.Mask(gameGate) | MouseTalk.Mask(discordGate) : 0;
            bool buttonsReady = mouseTalk.Configure(handle,mask);
            talkKeys = settings.Mode == 2 ? gameGate | (discordGate << 11) : 0;
            bool auto = settings.DiscordAuto;
            ShowTalkSwitch("Discord",discordOn);
            ShowTalkSwitch("Game",gameOn);
            TalkLabel("Talk", "ClearGame", game, binding == 2, false, gameOn);
            TalkLabel("DiscordTalk", "ClearDiscord", discord, binding == 3, auto, discordOn);
            var follow = Btn("DiscordAuto");
            follow.IsEnabled = discordOn;
            follow.Foreground = auto ? Color("Accent") : Color("Muted");
            follow.BorderBrush = auto ? Color("Accent") : Color("Rule");
            follow.Background = auto ? Color("Rule") : Brushes.Transparent;
            follow.ToolTip = auto ? "Auto is on. Follow Discord’s default push-to-talk shortcut." :
                                     "Auto is off. Click to follow Discord’s default push-to-talk shortcut.";
            System.Windows.Automation.AutomationProperties.SetItemStatus(follow, auto ? "On" : "Off");
            string hint = null;
            if (!discordOn && !gameOn)
                hint = "Both shortcuts are off. Turn on Discord or In-game to include your microphone.";
            else if (conflict || gameConflict)
                hint = (conflict ? "Discord" : "In-game") + " overlaps your save hotkey. Change one shortcut to enable both.";
            else if (!buttonsReady)
                hint = "Mouse button detection is limited. Try a keyboard shortcut if your mic stays off.";
            else if (discordOn && auto && detectedDiscord == 0)
                hint = "No Discord shortcut detected. Click Set key to assign one manually.";
            else if (discordOn && auto && detectedDiscord == null && settings.Paused)
                hint = "Resume recording to check Discord’s shortcut.";
            else if (!(discordOn && auto) && discordGate == 0 && gameGate == 0)
                hint = "Choose a key for an enabled shortcut to include your microphone.";
            Label("TalkHint").Text = hint ?? "";
            Label("TalkHint").Visibility = Show(hint != null && settings.Mode == 2);
        }
    }
}
