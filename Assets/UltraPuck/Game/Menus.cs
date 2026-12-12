using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using PlayerInput = UltraPuck.Core.PlayerInput;

namespace UltraPuck.Game
{
    /// <summary>
    /// The pause menu (Resume, Settings, Main menu, plus free play's extras) and the settings screen with its
    /// Graphics / Gameplay / Camera / Sound / Controls tabs. Works with a controller (stick or d-pad, A, B, LB / RB for tabs), the
    /// keyboard (arrows or WASD, Enter or Space, Esc, Q / E for tabs) and the mouse (hover, click, drag sliders).
    /// <see cref="GameRunner"/> opens it and fills in what the buttons do.
    /// </summary>
    internal sealed class Menus : MonoBehaviour
    {
        public enum Page { None, Pause, Settings, Cards, Match, Team, Crosshair, Players, Grid, Bots }

        /// <summary>The card list for the Toggle Cards page (set by GameRunner).</summary>
        public UltraPuck.Core.CardLibrary Cards;

        /// <summary>
        /// Opens a card grid over the menu (set by GameRunner): 0 = Toggle cards (left click on, right click off),
        /// 1 = Starting chaos cards (how many of each). The menu waits (<see cref="Page.Grid"/>, nothing drawn) until
        /// <see cref="GridClosed"/>.
        /// </summary>
        public Func<int, bool> OpenCardGrid;

        private void OpenGrid(int kind)
        {
            if (OpenCardGrid == null || Cards == null) { if (kind == 0) { _cardsFrom = Current; Current = Page.Cards; _focus = 0; _first = 0; _focusY = -1f; } else Sound.Deny(); return; }
            var from = Current;
            if (!OpenCardGrid(kind)) { Sound.Deny(); return; }
            Sound.Select();
            _gridFrom = from;
            _gridFocus = _focus;
            Current = Page.Grid;
        }

        private Page _gridFrom = Page.Settings;
        private int _gridFocus;

        /// <summary>The card grid closed: back to the page it was opened from.</summary>
        public void GridClosed()
        {
            if (Current != Page.Grid) return;
            Current = _gridFrom;
            _focus = _gridFocus; _focusY = -1f;
        }

        public Page Current { get; private set; }
        public bool IsOpen { get { return Current != Page.None; } }

        /// <summary>
        /// True while the Music slider is the focused row on the Sound tab: the music plays at full volume then, so you
        /// can hear the level you're setting (elsewhere in the pause menu it plays quieter).
        /// </summary>
        public bool HearingMusic
        {
            get
            {
                if (Current != Page.Settings || _tab != 3 || _focus < 0 || _focus >= _rows.Count) return false;
                return _rows[_focus].Label == "Music";
            }
        }

        /// <summary>Waiting for a key or button to rebind (Controls tab).</summary>
        public bool Listening { get { return _listen.HasValue; } }
        private Controls.Act? _listen;
        /// <summary>Listening for the alternative binding (X / Square on a controller, a right click with the mouse).</summary>
        private bool _listenAlt;
        /// <summary>The frame listening for a binding ended: rows take no click then (the click was the binding).</summary>
        private int _listenEnded = -10;
        private bool ListenBlocksClicks { get { return _listen.HasValue || Time.frameCount - _listenEnded <= 1; } }
        private void StopListening() { if (_listen.HasValue) _listenEnded = Time.frameCount; _listen = null; }
        private void Listen(Controls.Act act, bool alt) { _listen = act; _listenAlt = alt; }

        // filled in by GameRunner
        public Action OnResume, OnMainMenu, OnGetCard;
        /// <summary>The pause menu's Back to lobby (everyone back to the players screen), and whether it's offered.</summary>
        public Action OnBackToLobby;
        public Func<bool> CanBackToLobby;
        public bool FreePlay;
        /// <summary>Free play's Bots menu: what the bots do (a <see cref="UltraPuck.Core.BotMode"/>), and changing it.</summary>
        public Func<int> BotBehaviour;
        public Action<int> SetBotBehaviour;
        /// <summary>The pause menu offers the match settings (the host online, anyone in a match on this PC).</summary>
        public Func<bool> CanEditMatch;
        /// <summary>Match settings: add a bot to a team now (0 red, 1 blue), and whether there's room for one.</summary>
        public Action<int> AddBotNow;
        public Func<bool> CanAddBot;
        /// <summary>Match settings: take a bot off a team (and whether one can go).</summary>
        public Action<int> RemoveBotNow;
        public Func<int, bool> CanRemoveBot;
        /// <summary>How many bots a team has right now.</summary>
        public Func<int, int> TeamBots;
        public Func<int, int> TeamCount;
        public Func<int, string> TeamName;
        /// <summary>Online host: the game, for the match settings' "Remove a player".</summary>
        public Func<UltraPuck.Core.Net.NetSession> HostSession;
        /// <summary>Match settings: send a host command (kick-off, score fix), and the score as it stands.</summary>
        public Action<byte> HostCommand;
        public Func<int, int> Score;
        public Func<int> MapCount, CurrentMap;
        /// <summary>Free play: make a new random rink and switch to it.</summary>
        public Action OnGenerateRink;
        /// <summary>The seed of the random rink being played (-1: not a random rink).</summary>
        public Func<int> GeneratedSeed;
        public Func<int, string> MapName;
        /// <summary>Restart the match with the match settings as they are now, on this rink.</summary>
        public Action<int> OnRestart;
        /// <summary>The pause menu shows the match settings to look at (online, for everyone who isn't the host).</summary>
        public Func<bool> CanViewMatch;
        /// <summary>
        /// Not null: the match settings are someone else's (the online host's, as sent), shown but not changed here.
        /// </summary>
        public Func<byte[]> ShownRules;
        /// <summary>The match being played (null in the menus): Carry-through as it is right now.</summary>
        public Func<UltraPuck.Core.GameState> LiveState;
        /// <summary>Change team: this PC's people (by number), their names, teams (-1 watching), and changing it.</summary>
        public Func<List<int>> TeamPlayers;
        public Func<int, string> TeamPlayerName;
        public Func<int, int> TeamOfPlayer;
        public Action<int, int> SetTeamOf;
        /// <summary>Watching instead of playing is offered (online).</summary>
        public Func<bool> CanWatch;
        /// <summary>Match settings, in a match: restart from the kick-off with the settings as they are now (on this rink), keeping the score and cards.</summary>
        public Action<int> OnKickOffRestart;
        /// <summary>Match settings from a lobby: the rink (changed straight away), its looks, and the custom arena (online host).</summary>
        public Func<string> LobbyRinkText, LobbyLookText, LobbyArenaText;
        public Action<int> LobbyStepRink, LobbyStepLook, LobbyStepArena;
        public Func<bool> LobbyHasLooks, LobbyHasArena;
        /// <summary>Manage players (match settings, in a match): everyone in it, their team (-1 watching), moving and removing them.</summary>
        public Func<int> ManagedCount;
        public Func<int, string> ManagedName, ManagedTag;
        public Func<int, int> ManagedTeam;
        public Action<int, int> SetManagedTeam;
        /// <summary>Can player i be set to watch (online, a person).</summary>
        public Func<int, bool> ManagedCanWatch;
        /// <summary>What removing player i does ("Remove the bot", "Remove Sam from the game"), or null when they can't be.</summary>
        public Func<int, string> ManagedKickText;
        public Action<int> KickManaged;
        private int _sentCarry = -1, _sentKnock = -1;
        private int _pendingMap;
        private int _matchTab;
        private int _kickArmed = -1;
        private float _kickArmedAt;

        /// <summary>The match settings were opened from a lobby (before a match): no restarting, the rink changes straight away.</summary>
        public bool MatchFromLobby { get; private set; }

        private static readonly string[] MatchTabNames = { "General", "Cards", "Chaos", "Misc", "Players" };
        /// <summary>Match settings tabs: Players only in a match (and only for whoever can change things).</summary>
        private int MatchTabCount { get { return FreePlay ? 3 : MatchFromLobby || ReadOnly ? 4 : 5; } }
        /// <summary>Free play: just Cards, Chaos and Misc (no score, time or players to manage).</summary>
        private static readonly string[] FreePlayTabNames = { "Cards", "Chaos", "Misc" };
        private string[] TabNames { get { return FreePlay ? FreePlayTabNames : MatchTabNames; } }

        private bool _settingsFromLobby;
        private int _focus, _tab;
        private float _openedAt, _focusY = -1f, _tabX = -1f;
        // swapping between Settings and Match settings (Y / Tab): no pop-in, the panel's height glides from the old one
        private float _swapAt = -10f, _swapFromH, _lastPanelH;
        private string _subtitle = "";

        private static readonly string[] Tabs = { "Graphics", "Gameplay", "Camera", "Sound", "Controls", "Match" };
        /// <summary>Rows shown at once; longer pages scroll with the focus.</summary>
        private const int MaxVisible = 8;
        private int _first;
        // the focus the scroll last followed: the view only jumps to the focus when it moves (the wheel scrolls freely)
        private int _firstFocus = -1;

        // ------------------------------------------------------------------ rows

        private sealed class Row
        {
            public string Label;
            public Func<string> Value;            // choices: the current value's name
            public Action<int> Step;              // choices and sliders: left / right
            public Action Press;                  // buttons (and choices: next value)
            public Func<float> Get01;             // sliders: 0..1
            public Action<float> Set01;
            public Func<bool> Toggle;             // switches: on or off
            public Func<bool> Enabled = () => true;
            public string Hint;
            public bool Text;                     // a text box (your name): press to type
            public Func<string> GlyphText;        // Controls rebinds: the binding as button pictures (instead of Value)
            public Action Clear;                  // Controls rebinds: Y / Triangle takes the binding off
            public Action ClearKeys;              // Controls rebinds: Delete takes the keys off
            public Action AltPress;               // Controls rebinds: X / Square or a right click binds the alternative
            public Action<Rect> Picture;          // drawn on the right instead of Value (the crosshair in use)
            public Action Paste;                  // Y / Triangle (or Ctrl+V) pastes what was copied (a rink seed)
            public bool Heading;                  // a section's name between rows (never focused)
        }

        /// <summary>A section's name between the rows (skipped by the focus: it's never enabled).</summary>
        private static Row Heading(string name) { return new Row { Label = name, Heading = true, Enabled = () => false }; }

        // typing your name
        private bool _typing;
        private string _buffer = "";
        private bool _digits;
        private Action<string> _typed;

        /// <summary>A text box in the settings has the keyboard (other keyboard shortcuts should leave it alone).</summary>
        public static bool Typing { get; private set; }

        private readonly List<Row> _rows = new List<Row>();

        private static Row Button(string label, Action press) { return new Row { Label = label, Press = press }; }

        private static Row Switch(string label, Func<bool> get, Action<bool> set, string hint = null)
        {
            return new Row { Label = label, Toggle = get, Press = () => set(!get()), Step = d => set(d > 0), Hint = hint };
        }

        private static Row Choice(string label, string[] names, Func<int> get, Action<int> set, string hint = null)
        {
            return new Row
            {
                Label = label, Hint = hint,
                Value = () => names[Mathf.Clamp(get(), 0, names.Length - 1)],
                Step = d => set((get() + d + names.Length) % names.Length),
                Press = () => set((get() + 1) % names.Length),
            };
        }

        private static Row Slider(string label, Func<float> get, Action<float> set, Func<float, string> text, string hint = null)
        {
            return new Row { Label = label, Hint = hint, Get01 = get, Set01 = set, Value = () => text(get()), Step = d => set(Mathf.Clamp01(get() + d * 0.05f)) };
        }

        private void BuildRows()
        {
            _rows.Clear();
            if (Current == Page.Pause)
            {
                _rows.Add(Button("Resume", Close));
                if (FreePlay)
                {
                    _rows.Add(Button("Cards", () => { Close(); if (OnGetCard != null) OnGetCard(); })); // second, so it's quick to reach
                    _rows.Add(Button("Bots", OpenBots));
                    if (MapCount != null && MapCount() > 0)
                    {
                        _rows.Add(new Row
                        {
                            Label = "Rink",
                            Value = () => MapName != null ? MapName(_pendingMap) : "",
                            Step = d => FreePlayRink(d),
                            Press = () => FreePlayRink(1),
                            Hint = "Switches rink right away (starts free play again on the new one).",
                        });
                    }
                    if (OnGenerateRink != null)
                        _rows.Add(new Row
                        {
                            Label = "Generate random rink",
                            Press = () => { Sound.Select(); OnGenerateRink(); _pendingMap = CurrentMap != null ? CurrentMap() : _pendingMap; },
                            Hint = "A new random rink each press. Like one? Copy its seed (bottom right) to keep it.",
                        });
                }
                if ((CanEditMatch != null && CanEditMatch()) || (CanViewMatch != null && CanViewMatch())) _rows.Add(Button("Match settings", OpenMatch));
                if (!FreePlay && TeamPlayers != null && TeamPlayers().Count > 0) _rows.Add(Button("Change team", OpenTeam));
                _rows.Add(Button("Settings", () => OpenSettings(false)));
                if (!FreePlay && OnBackToLobby != null && CanBackToLobby != null && CanBackToLobby())
                    _rows.Add(Button("Back to lobby", () => { Close(); OnBackToLobby(); }));
                _rows.Add(Button("Main menu", () => { Close(); if (OnMainMenu != null) OnMainMenu(); }));
                return;
            }
            if (Current == Page.Team)
            {
                TeamRows();
                _rows.Add(Button("Back", ToPause));
                return;
            }
            if (Current == Page.Bots)
            {
                BotTeamRows();
                if (BotBehaviour != null && SetBotBehaviour != null)
                {
                    // the line under it says what the chosen behaviour does (and changes with it)
                    var row = Choice("Behaviour", BotBehaviourNames, BotBehaviour, SetBotBehaviour, BotBehaviourHint(BotBehaviour()));
                    var step = row.Step;
                    var press = row.Press;
                    row.Step = d => { step(d); row.Hint = BotBehaviourHint(BotBehaviour()); };
                    row.Press = () => { press(); row.Hint = BotBehaviourHint(BotBehaviour()); };
                    _rows.Add(row);
                }
                _rows.Add(Button("Back", ToPause));
                return;
            }
            if (Current == Page.Players)
            {
                ManagedRows();
                _rows.Add(Button("Back", () => { Current = Page.Match; _focus = 0; _first = 0; _focusY = -1f; _kickArmed = -1; }));
                return;
            }
            if (Current == Page.Match)
            {
                _matchTab = Mathf.Clamp(_matchTab, 0, MatchTabCount - 1);
                switch (FreePlay ? _matchTab + 1 : _matchTab)
                {
                    case 0: GeneralRows(); break;
                    case 1: CardRows(); break;
                    case 2: ChaosRows(); break;
                    case 3: MiscRows(); break;
                    default: PlayerRows(); break;
                }
                if (!MatchFromLobby && !ReadOnly && FreePlay)
                    _rows.Add(new Row { Label = "Restart free play", Press = () => { var map = _pendingMap; Close(); if (OnRestart != null) OnRestart(map); },
                        Hint = "Free play again from the start with these settings, everyone's cards gone. (Most settings change as soon as you close the menu.)" });
                else if (!MatchFromLobby && !ReadOnly)
                {
                    _rows.Add(new Row { Label = "Restart match with these settings", Press = () => { var map = _pendingMap; Close(); if (OnRestart != null) OnRestart(map); },
                        Hint = "Starts the match again from 0 : 0 with these settings, everyone's cards gone. Online, for everyone." });
                    _rows.Add(new Row { Label = "Restart from the kick-off", Press = () => { var map = _pendingMap; Sound.Select(); Close(); if (OnKickOffRestart != null) OnKickOffRestart(map); },
                        Hint = "Everyone back to their spots for a kick-off with these settings. The score stays, and so do everyone's cards (except any switched off now)." });
                }
                _rows.Add(Button("Back", MatchBack));
                return;
            }
            if (Current == Page.Cards)
            {
                if (Cards != null)
                {
                    _rows.Add(Button("All on", () => { foreach (var c in Cards.Cards) Settings.SetCardOn(c.Id, true); }));
                    _rows[_rows.Count - 1].Hint = "Every card can be offered.";
                    _rows.Add(Button("All off", () => { foreach (var c in Cards.Cards) Settings.SetCardOn(c.Id, false); }));
                    _rows[_rows.Count - 1].Hint = "No card is offered (then turn on the ones you want). With none on, there's no card pick.";
                }
                if (Cards != null)
                    foreach (var c in Cards.Cards)
                    {
                        var id = c.Id;
                        _rows.Add(Switch(c.Name + "  (" + c.Tier + ")", () => Settings.CardOn(id), v => Settings.SetCardOn(id, v), CleanText(c.Text)));
                    }
                _rows.Add(Button("Back", () => { Current = _cardsFrom; _focus = 0; _first = 0; _focusY = -1f; }));
                return;
            }
            if (Current != Page.Settings) return;
            switch (_tab)
            {
                case 0:
                    if (!Application.isMobilePlatform) _rows.Add(Choice("Window", Settings.WindowNames, () => (int)Settings.WindowMode, v => Settings.WindowMode = (Settings.Window)v));
                    var sizes = Settings.Resolutions();
                    var sizeNames = new string[sizes.Length];
                    for (var k = 0; k < sizes.Length; k++) sizeNames[k] = sizes[k].x + " × " + sizes[k].y;
                    Func<int> sizeAt = () =>
                    {
                        var now = Settings.Resolution.x > 0 ? Settings.Resolution : new Vector2Int(Screen.width, Screen.height);
                        var at = Array.IndexOf(sizes, now);
                        return at >= 0 ? at : sizes.Length - 1;
                    };
                    var res = Choice("Resolution", sizeNames, sizeAt, v => Settings.Resolution = sizes[v], "How many pixels the game draws. Lower is faster on slow PCs.");
                    // left is lower, right is higher, and it stops at each end (no jumping from the biggest to the smallest)
                    res.Step = d => { var to = Mathf.Clamp(sizeAt() + d, 0, sizes.Length - 1); if (to != sizeAt()) Settings.Resolution = sizes[to]; };
                    _rows.Add(res);
                    const float cursorSpan = Settings.CursorMax - Settings.CursorMin;
                    var cursor = Slider("Mouse cursor size", () => (Settings.CursorSize - Settings.CursorMin) / cursorSpan,
                        v => Settings.CursorSize = Settings.CursorMin + Mathf.RoundToInt(v * cursorSpan / 10f) * 10,
                        v => Settings.CursorSize + "%", "How big the mouse pointer is in the menus: 100% is the normal size.");
                    cursor.Step = d => Settings.CursorSize = Settings.CursorSize + d * 10;
                    _rows.Add(cursor);
                    var aa = new string[Settings.AntiAliasings.Length];
                    for (var k = 0; k < aa.Length; k++) aa[k] = Settings.AntiAliasings[k] <= 1 ? "Off" : Settings.AntiAliasings[k] + "x";
                    _rows.Add(Choice("Anti-aliasing", aa, () => Mathf.Max(0, Array.IndexOf(Settings.AntiAliasings, Settings.AntiAliasing)), v => Settings.AntiAliasing = Settings.AntiAliasings[v],
                        "Smooths the jagged edges of the players, puck and rink. Higher looks smoother but costs a little speed."));
                    _rows.Add(Switch("V-Sync", () => Settings.VSync, v => Settings.VSync = v, "Matches your monitor's refresh rate and stops tearing."));
                    var caps = new string[Settings.FpsCaps.Length];
                    for (var k = 0; k < caps.Length; k++) caps[k] = Settings.FpsCaps[k] == 0 ? "Unlimited" : Settings.FpsCaps[k] + " fps";
                    var cap = Choice("Frame rate limit", caps, () => Mathf.Max(0, Array.IndexOf(Settings.FpsCaps, Settings.FpsCap)), v => Settings.FpsCap = Settings.FpsCaps[v], "Only used with V-Sync off.");
                    cap.Enabled = () => !Settings.VSync;
                    _rows.Add(cap);
                    _rows.Add(Switch("Show FPS", () => Settings.ShowFps, v => Settings.ShowFps = v, "A small frame-rate number in the top-left corner."));
                    _rows.Add(Switch("Show speed", () => Settings.ShowSpeed, v => Settings.ShowSpeed = v, "Your player's speed in km/h, in the top-left corner under the FPS."));
                    _rows.Add(Slider("UI size", () => (Settings.UiScale - 0.6f) / 1.4f, v => Settings.UiScale = 0.6f + v * 1.4f, v => Mathf.RoundToInt((0.6f + v * 1.4f) * 100f) + "%"));
                    _rows.Add(Switch("Other players' arenas", () => Settings.OtherArenas, v => Settings.OtherArenas = v,
                        "Online: see the host's custom arena (downloaded from them the first time). Off: you see the plain rink."));
                    _rows.Add(Choice("FX", new[] { "Classic", "Experimental" }, () => Settings.ExperimentalFx ? 1 : 0, v => Settings.ExperimentalFx = v == 1,
                        "Classic: the game's own effects. Experimental: new effects being tried out (so far: body checks)."));
                    // what makes the players and the puck easier to see
                    _rows.Add(Heading("Visibility"));
                    _rows.Add(Switch("Wedge outline", () => Settings.WedgeOutline, v => Settings.WedgeOutline = v,
                        "A dark outline round the arrow at the front of every player (where they face, and where they pick the puck up)."));
                    _rows.Add(Switch("Player glow", () => Settings.PlayerGlow, v => Settings.PlayerGlow = v, "A glow round your own player, so you're easier to find."));
                    _rows.Add(Switch("Head marker", () => Settings.HeadMarker, v => Settings.HeadMarker = v, "A small arrow over your own player, so you're easier to find."));
                    _rows.Add(Switch("Coloured name tag", () => Settings.ColouredNameTag, v => Settings.ColouredNameTag = v, "Your own name on a tag in your team's colour."));
                    _rows.Add(Switch("Puck trail", () => Settings.PuckTrail, v => Settings.PuckTrail = v));
                    _rows.Add(Switch("Puck glow", () => Settings.PuckGlow, v => Settings.PuckGlow = v, "A bright glow round the puck, so it's easier to see."));
                    _rows.Add(Switch("Puck ping", () => Settings.PuckPing, v => Settings.PuckPing = v, "A ring spreads out from the puck now and then, so it's easier to see."));
                    _rows.Add(Switch("Smash damage pop-ups", () => Settings.SmashPopups, v => Settings.SmashPopups = v,
                        "With the Smash card: the damage a player takes pops up beside them, like +12%."));
                    _rows.Add(Slider("Aim line", () => Settings.AimLine, v => Settings.AimLine = v,
                        v => v < 0.01f ? "Off" : Mathf.RoundToInt(v * 100f) + "%",
                        "How long the shot aim line is while you have the puck. 100% is the original length."));
                    break;
                case 1:
                    _rows.Add(new Row
                    {
                        Label = "Your name", Text = true,
                        Value = () => _typing ? _buffer : Settings.PlayerName,
                        Press = () => StartTyping(Settings.PlayerName, v => Settings.PlayerName = v),
                        Hint = "Shown over your player and in online games. Leave it empty to use your Steam name.",
                    });
                    _rows.Add(Choice("Keyboard and controller", new[] { "Both play player 1", "Separate players" }, () => Settings.SharedControls ? 0 : 1, v => Settings.SharedControls = v == 0,
                        "Both play player 1: the keyboard and your controller move the same player, whichever you pick up (other controllers are players 2, 3...). Separate: each joins as its own player."));
                    var p1 = Choice("Player 1", new[] { "Controller", "Keyboard" }, () => Settings.ControllerIsPlayer1 ? 0 : 1, v => Settings.ControllerIsPlayer1 = v == 0,
                        "With separate players: which one is player 1 when both join.");
                    p1.Enabled = () => !Settings.SharedControls;
                    _rows.Add(p1);
                    _rows.Add(Switch("Name tags", () => Settings.NameTags, v => Settings.NameTags = v, "Names floating over the players."));
                    _rows.Add(Slider("Screen shake", () => Settings.ShakeAmount, v => Settings.ShakeAmount = v, v => v < 0.01f ? "Off" : Mathf.RoundToInt(v * 100f) + "%"));
                    _rows.Add(Switch("Hit effects", () => Settings.HitEffects, v => Settings.HitEffects = v, "Squash, flash and impact rings when players collide."));
                    _rows.Add(Switch("Swap trail", () => Settings.SwapTrail, v => Settings.SwapTrail = v, "When you swap to a bot teammate, a trail shows where you went."));
                    _rows.Add(Choice("Check bar", new[] { "While recharging", "Always" }, () => Settings.DashBarAlways ? 1 : 0, v => Settings.DashBarAlways = v == 1));
                    _rows.Add(Choice("Corner card list", new[] { "Shown", "Hidden" }, () => Settings.CornerCards ? 0 : 1, v => Settings.CornerCards = v == 0,
                        "Everyone's cards in the lower-left corner during a match. They always show while you hold Tab / View for the scoreboard."));
                    _rows.Add(Switch("Auto-update", () => Settings.AutoUpdate, v => Settings.AutoUpdate = v, "Check for a new version when the game starts, and install it."));
                    break;
                case 2:
                    _rows.Add(Choice("Camera", new[] { "Follow the action", "Whole rink" }, () => Settings.FollowCamera ? 0 : 1, v => Settings.FollowCamera = v == 0));
                    var zoom = Slider("Auto-camera zoom", () => Settings.CameraZoom, v => Settings.CameraZoom = v, ZoomText, "How far the follow camera pulls back from the action.");
                    zoom.Enabled = () => Settings.FollowCamera;
                    _rows.Add(zoom);
                    var smooth = Slider("Camera smoothing", () => Settings.CameraSmoothing, v => Settings.CameraSmoothing = v, v => v < 0.2f ? "Snappy" : v > 0.75f ? "Floaty" : Mathf.RoundToInt(v * 100f) + "%");
                    smooth.Enabled = () => Settings.FollowCamera;
                    _rows.Add(smooth);
                    _rows.Add(Switch("Charge zoom", () => Settings.ChargeZoom, v => Settings.ChargeZoom = v, "While you charge a shot, the camera pulls back until the goal you're aiming at is in view."));
                    var caps2 = new string[Settings.ChargeZoomCaps.Length];
                    for (var k = 0; k < caps2.Length; k++) caps2[k] = Settings.ChargeZoomCaps[k] == 0 ? "No limit" : Settings.ChargeZoomCaps[k] + "%";
                    var cz = Choice("Max zoom out", caps2, () => Mathf.Max(0, Array.IndexOf(Settings.ChargeZoomCaps, Settings.ChargeZoomMax)), v => Settings.ChargeZoomMax = Settings.ChargeZoomCaps[v],
                        "How far charge zoom may pull back from the normal view.");
                    cz.Enabled = () => Settings.ChargeZoom && Settings.FollowCamera;
                    _rows.Add(cz);
                    _rows.Add(Switch("Swap rock line", () => Settings.RockLine, v => Settings.RockLine = v,
                        "A faint dotted line from you to your Swap rock while it's on the ice."));
                    break;
                case 3:
                    _rows.Add(Slider("Volume", () => Settings.Volume, v => Settings.Volume = v, Percent, "How loud the whole game is."));
                    _rows.Add(Slider("Music", () => Settings.MusicVolume, v => Settings.MusicVolume = v, Percent, "How loud the music is next to everything else."));
                    _rows.Add(Slider("Sound effects", () => Settings.SoundVolume, v => Settings.SoundVolume = v, Percent, "Hits, shots, goals, cards and menu sounds."));
                    _rows.Add(Switch("Pause music when unfocused", () => Settings.PauseMusicWhenUnfocused, v => Settings.PauseMusicWhenUnfocused = v,
                        "When the game window isn't focused: pause the music. Leave this off and the next song still starts if one ends while you're looking elsewhere."));
                    _rows.Add(Switch("Music in clips", () => Settings.MusicInClips, v => Settings.MusicInClips = v,
                        "Replay clips you save have the song that was playing in them (as loud as the Music slider). Off: only the game's sounds."));
                    break;
                case 4:
                    ControlsRows();
                    break;
                case 5:
                    MatchRows();
                    break;
            }
            _rows.Add(Button("Back", Back));
        }

        private void ControlsRows()
        {
            if (TouchControls.Possible)
                _rows.Add(Choice("Touch controls", Settings.TouchNames, () => Settings.TouchControls, v => Settings.TouchControls = v,
                    "The stick and buttons drawn on the screen. Auto: hidden while a controller is connected (like a handheld's own buttons)."));
            _rows.Add(Switch("Auto swap to bots", () => Settings.AutoSwapBots, v => Settings.AutoSwapBots = v,
                "When a bot on your team picks up the puck, you take over that bot."));
            _rows.Add(Choice("Dash direction", new[] { "Where you move", "Where you look" }, () => Settings.DashWhereMoving ? 0 : 1, v => Settings.DashWhereMoving = v == 0,
                "Which way a check dashes. Where you move: along the move stick (where you look if it's still)."));
            _rows.Add(new Row
            {
                Label = "Change crosshair",
                Value = () => "",
                Press = OpenCrosshair,
                Picture = r =>
                {
                    if (Event.current.type != EventType.Repaint) return;
                    var c = Settings.ReticleTint(0); c.a = 1f;
                    Hud.DrawCrosshair(Settings.Crosshair, new Vector2(r.xMax - 22f, r.center.y), 36f, c);
                },
                Hint = "The aim marker while you play with keyboard and mouse.",
            });
            const float span = Settings.CrosshairMax - Settings.CrosshairMin;
            var size = Slider("Crosshair size", () => (Settings.CrosshairSize - Settings.CrosshairMin) / span,
                v => Settings.CrosshairSize = Settings.CrosshairMin + Mathf.RoundToInt(v * span / 10f) * 10,
                v => Settings.CrosshairSize + "%", "How big the crosshair is: 100% is the normal size, up to 1000%.");
            size.Step = d => Settings.CrosshairSize = Settings.CrosshairSize + d * 10;
            _rows.Add(size);
            _rows.Add(Choice("Crosshair colour", Settings.ReticleColourNames, () => Settings.ReticleColour, v => Settings.ReticleColour = v));
            if (!Application.isMobilePlatform) _rows.Add(Choice("Keep mouse in window", Settings.KeepMouseNames, () => Settings.KeepMouseIn, v => Settings.KeepMouseIn = v,
                "Stops the mouse leaving the game's window, so a click can't land on another monitor. Alt + Tab still gets you out."));
            foreach (Controls.Act a in Enum.GetValues(typeof(Controls.Act)))
            {
                var act = a;
                _rows.Add(new Row
                {
                    Label = Controls.Label(act),
                    Value = () => _listen == act ? (_listenAlt ? "Press a key or button (alt)…" : "Press a key or button…") : Controls.BindingText(act),
                    GlyphText = () => _listen == act ? null : Glyphs.BindingHint(act),
                    Press = () => Listen(act, false),
                    AltPress = () => Listen(act, true),
                    Clear = () => Controls.Clear(act),
                    ClearKeys = () => Controls.ClearKeys(act),
                    Hint = Controls.Hint(act),
                });
            }
            _rows.Add(new Row
            {
                Label = "Reset to defaults",
                Press = () => { Controls.ResetDefaults(); StopListening(); },
                Hint = "Put every binding back the way it ships.",
            });
        }

        /// <summary>The match settings are the online host's: shown, not changed here.</summary>
        private bool ReadOnly { get { return ShownRules != null && ShownRules() != null; } }

        private void ToPause() { Current = Page.Pause; _focus = 0; _first = 0; _openedAt = Time.unscaledTime; _focusY = -1f; }

        public void OpenTeam()
        {
            Current = Page.Team;
            _focus = 0; _first = 0; _focusY = -1f;
            _openedAt = Time.unscaledTime;
        }

        /// <summary>Change team: a row for each person on this PC (left / right picks a side, or watching online).</summary>
        private void TeamRows()
        {
            var people = TeamPlayers != null ? TeamPlayers() : new List<int>();
            var watch = CanWatch != null && CanWatch();
            for (var n = 0; n < people.Count; n++)
            {
                var k = n;
                Func<int> get = () => TeamOfPlayer(k);
                Func<int, string> name = t => t < 0 ? "Just watching" : TeamName != null ? TeamName(t) : t == 0 ? "Red" : "Blue";
                // the choices in order: red, blue, (watching)
                var count = watch ? 3 : 2;
                Func<int> at = () => get() < 0 ? 2 : get();
                Action<int> pick = i => { var team = i == 2 ? -1 : i; if (team != get()) SetTeamOf(k, team); };
                _rows.Add(new Row
                {
                    Label = people.Count == 1 ? "Your team" : TeamPlayerName(k),
                    Value = () => name(get()),
                    Step = d => pick(((at() + d) % count + count) % count),
                    Press = () => pick((at() + 1) % count),
                    Hint = watch ? "Left / right: the other team, or just watch the match (pick a team again to come back in)." : "Left / right: play for the other team.",
                });
            }
        }

        private static string OnOff(bool v) { return v ? "On" : "Off"; }

        private void MatchBack()
        {
            Sound.Back();
            _kickArmed = -1;
            if (MatchFromLobby) Close(); else ToPause();
        }

        /// <summary>The match's length: 1 to 10 goals, or 1:00 to 10:00 (wrapping round).</summary>
        private static void StepLength(int d)
        {
            if (Settings.MatchMode == 1) Settings.MatchMinutes = (Mathf.Clamp(Settings.MatchMinutes, 1, 10) - 1 + d + 10) % 10 + 1;
            else Settings.GoalsToWin = (Mathf.Clamp(Settings.GoalsToWin, 1, 10) - 1 + d + 10) % 10 + 1;
        }

        private string TeamLabel(int team) { return TeamName != null ? TeamName(team) : team == 0 ? "Red" : "Blue"; }

        /// <summary>Match settings, General: how it's won, the rink, and (in a match) the score.</summary>
        private void GeneralRows()
        {
            if (ReadOnly)
            {
                var r = RulesView.Read(ShownRules());
                const string hint = "Only the host can change the match settings.";
                if (r == null) { _rows.Add(new Row { Label = "Waiting for the host's settings...", Hint = hint }); return; }
                _rows.Add(new Row { Label = "Match mode", Value = () => r.MatchMode == 1 ? "Time" : "Score", Hint = hint });
                _rows.Add(new Row { Label = r.MatchMode == 1 ? "Time" : "Score to win", Value = () => r.MatchMode == 1 ? r.MatchMinutes + ":00" : r.GoalsToWin.ToString(), Hint = hint });
                if (MatchFromLobby && LobbyRinkText != null) _rows.Add(new Row { Label = "Rink", Value = LobbyRinkText, Hint = hint });
                else if (MapCount != null && MapCount() > 0 && CurrentMap != null) _rows.Add(new Row { Label = "Rink", Value = () => MapName(CurrentMap()), Hint = hint });
                if (MatchFromLobby && LobbyHasArena != null && LobbyArenaText != null) _rows.Add(new Row { Label = "Arena", Value = LobbyArenaText, Hint = hint });
                _rows.Add(new Row { Label = "Random rink seed", Value = () => Settings.RinkSeedText(r.RinkSeed), Hint = hint });
                _rows.Add(new Row { Label = "New rink every goal", Value = () => OnOff(r.RinkEveryGoal), Hint = hint });
                return;
            }
            const string restart = "Changes when the match restarts.";
            _rows.Add(Choice("Match mode", new[] { "Score", "Time" }, () => Settings.MatchMode, v => Settings.MatchMode = v,
                "Score: the first team to so many goals wins. Time: most goals when time runs out (level: next goal wins)." + (MatchFromLobby ? "" : " " + restart)));
            var length = new Row
            {
                Label = Settings.MatchMode == 1 ? "Time" : "Score to win",
                Value = () => Settings.MatchMode == 1 ? Mathf.Clamp(Settings.MatchMinutes, 1, 10) + ":00" : Mathf.Clamp(Settings.GoalsToWin, 1, 10).ToString(),
                Step = StepLength, Press = () => StepLength(1),
                Hint = (Settings.MatchMode == 1 ? "How long the match lasts." : "How many goals win the match.") + (MatchFromLobby ? "" : " " + restart),
            };
            _rows.Add(length);
            if (MatchFromLobby)
            {
                if (LobbyRinkText != null && LobbyStepRink != null)
                    _rows.Add(new Row { Label = "Rink", Value = LobbyRinkText, Step = LobbyStepRink, Press = () => LobbyStepRink(1), Hint = "The rink to play on (turns the random rink seed off)." });
                if (LobbyHasLooks != null && LobbyHasLooks() && LobbyStepLook != null)
                    _rows.Add(new Row { Label = "Rink look", Value = LobbyLookText, Step = LobbyStepLook, Press = () => LobbyStepLook(1), Hint = "How the rink looks (Classic, Underwater...)." });
                if (LobbyHasArena != null && LobbyHasArena() && LobbyStepArena != null)
                    _rows.Add(new Row { Label = "Arena", Value = LobbyArenaText, Step = LobbyStepArena, Press = () => LobbyStepArena(1), Hint = "Your custom arena for this rink (everyone downloads it)." });
            }
            else if (MapCount != null && MapCount() > 0)
                _rows.Add(new Row
                {
                    Label = "Rink", Value = () => MapName(_pendingMap),
                    Step = d => _pendingMap = (_pendingMap + d + MapCount()) % MapCount(),
                    Press = () => _pendingMap = (_pendingMap + 1) % MapCount(),
                    Hint = restart,
                });
            _rows.Add(SeedRow(MatchFromLobby ? "Online, the host's applies." : restart));
            _rows.Add(Switch("New rink every goal", () => Settings.RinkEveryGoal, v => Settings.RinkEveryGoal = v,
                "On: after every goal the match moves to a newly generated random rink." + (MatchFromLobby ? " Online, the host's applies." : " " + restart)));
            if (MatchFromLobby || HostCommand == null) return;
            for (var t = 0; t < 2; t++)
            {
                var team = t;
                _rows.Add(new Row
                {
                    Label = TeamLabel(team) + " score",
                    Value = () => Score != null ? Score(team).ToString() : "",
                    Step = d =>
                    {
                        if (d < 0 && Score != null && Score(team) <= 0) return;
                        HostCommand(team == 0 ? (d > 0 ? PlayerInput.RedUp : PlayerInput.RedDown) : (d > 0 ? PlayerInput.BlueUp : PlayerInput.BlueDown));
                    },
                    Press = () => HostCommand(team == 0 ? PlayerInput.RedUp : PlayerInput.BlueUp),
                    Hint = "Fix the score if something went wrong (left / right). Changes straight away.",
                });
            }
        }

        /// <summary>Match settings, Cards: which cards, and how they're picked.</summary>
        private void CardRows()
        {
            if (ReadOnly)
            {
                var r = RulesView.Read(ShownRules());
                const string hint = "Only the host can change the match settings.";
                if (r == null) { _rows.Add(new Row { Label = "Waiting for the host's settings...", Hint = hint }); return; }
                if (Cards != null) _rows.Add(new Row { Label = "Toggle cards", Value = () => Mathf.Max(0, Cards.Cards.Count - r.CardsOff) + " of " + Cards.Cards.Count + " on", Hint = hint });
                if (Cards != null) _rows.Add(new Row { Label = "Start with cards", Value = () => { var p = new List<string>(); foreach (var c in r.StartCards) if (c >= 0 && c < Cards.Cards.Count) p.Add(Cards.Cards[c].Name); return ShortList(p); }, Hint = hint });
                _rows.Add(new Row { Label = "Cards offered", Value = () => r.CardsOffered.ToString(), Hint = hint });
                _rows.Add(new Row { Label = "Pick time", Value = () => r.PickTime == 0 ? "No limit" : r.PickTime + " s", Hint = hint });
                _rows.Add(new Row { Label = "Pick mode", Value = () => Settings.PickModes[Mathf.Clamp(r.PickMode, 0, Settings.PickModes.Length - 1)], Hint = hint });
                _rows.Add(new Row { Label = "Multiple utilities", Value = () => OnOff(r.MultiUtility), Hint = hint });
                _rows.Add(new Row { Label = "Multiple chaos cards", Value = () => OnOff(r.MultiChaos), Hint = hint });
                return;
            }
            _rows.Add(new Row { Label = "Toggle cards", Value = CardsOnText, Press = () => OpenGrid(0),
                Hint = "Choose which cards can be offered. Online, the host's choices apply." });
            _rows.Add(StartCardsRow(MatchFromLobby ? "" : " Changes when the match restarts."));
            var offered = new string[Settings.OfferCounts.Length];
            for (var k = 0; k < offered.Length; k++) offered[k] = Settings.OfferCounts[k].ToString();
            _rows.Add(Choice("Cards offered", offered, () => Mathf.Max(0, Array.IndexOf(Settings.OfferCounts, Settings.CardsOffered)), v => Settings.CardsOffered = Settings.OfferCounts[v],
                "How many cards each pick shows."));
            var times = new string[Settings.PickTimes.Length];
            for (var k = 0; k < times.Length; k++) times[k] = Settings.PickTimes[k] == 0 ? "No limit" : Settings.PickTimes[k] + " s";
            _rows.Add(Choice("Pick time", times, () => Mathf.Max(0, Array.IndexOf(Settings.PickTimes, Settings.PickTime)), v => Settings.PickTime = Settings.PickTimes[v],
                "How long players have to pick. Anyone who hasn't picked in time gets a random card."));
            _rows.Add(Choice("Pick mode", Settings.PickModes, () => Settings.PickMode, v => Settings.PickMode = v,
                "Each player: everyone takes their own card. Same draw: your team is offered the same cards, each takes their own. Team vote: your team votes on one card for everyone."));
            _rows.Add(Switch("Multiple utilities", () => Settings.MultiUtility, v => Settings.MultiUtility = v,
                "Off: you can only hold one utility card (Puck Gun, Invisibility, Shockwave, Swap). Taking another replaces the one you have. On: you can hold several."));
            _rows.Add(Switch("Multiple chaos cards", () => Settings.MultiChaos, v => Settings.MultiChaos = v,
                "Off: one kind of chaos card at a time. On: different kinds can be in play together. Giant Nets and More Pucks can come again and add up."));
        }

        /// <summary>Match settings, Chaos: chaos cards in play from the start, all match.</summary>
        private void ChaosRows()
        {
            if (ReadOnly)
            {
                var r = RulesView.Read(ShownRules());
                const string hint = "Only the host can change the match settings.";
                if (r == null) { _rows.Add(new Row { Label = "Waiting for the host's settings...", Hint = hint }); return; }
                _rows.Add(new Row { Label = "Start with chaos cards", Value = () => OnOff(r.StartChaos.Length > 0), Hint = hint });
                _rows.Add(new Row { Label = "Starting chaos cards", Value = () => ChaosListText(r.StartChaos), Hint = hint });
                return;
            }
            var restart = MatchFromLobby ? "" : " Changes when the match restarts.";
            _rows.Add(Switch("Start with chaos cards", () => Settings.StartChaos, v => Settings.StartChaos = v,
                "On: the chaos cards you choose below are in play for the whole match. Nobody holds them, so Purification can't clear them, and they're never offered." + restart + " Online, the host's applies."));
            _rows.Add(new Row
            {
                Label = "Starting chaos cards",
                Value = StartChaosText,
                Press = () => OpenGrid(1),
                Enabled = () => Settings.StartChaos,
                Hint = "Choose which chaos cards are in play from the start, and how many of each (left click adds one, right click takes one away).",
            });
        }

        /// <summary>"Smash, Giant Nets x2" (or "None"), for the starting chaos cards row.</summary>
        private string StartChaosText()
        {
            if (Cards == null) return "";
            var parts = new List<string>();
            foreach (var c in Cards.Cards)
            {
                if (!c.Chaos) continue;
                var n = Settings.StartChaosCount(c.Id);
                if (n > 0) parts.Add(n > 1 ? c.Name + " x" + n : c.Name);
            }
            return ShortList(parts);
        }

        private string ChaosListText(int[] cards)
        {
            if (Cards == null || cards == null) return "";
            var parts = new List<string>();
            var seen = new List<int>();
            foreach (var c in cards)
            {
                if (seen.Contains(c) || c < 0 || c >= Cards.Cards.Count) continue;
                seen.Add(c);
                var n = 0;
                foreach (var d in cards) if (d == c) n++;
                parts.Add(n > 1 ? Cards.Cards[c].Name + " x" + n : Cards.Cards[c].Name);
            }
            return ShortList(parts);
        }

        private static string ShortList(List<string> parts)
        {
            if (parts.Count == 0) return "None";
            if (parts.Count <= 2) return string.Join(", ", parts.ToArray());
            return parts[0] + ", " + parts[1] + " +" + (parts.Count - 2);
        }

        /// <summary>Match settings, Misc: replays, pick-ups, Wavedash, Carry-through and Knock-away.</summary>
        private void MiscRows()
        {
            if (ReadOnly)
            {
                var r = RulesView.Read(ShownRules());
                const string hint = "Only the host can change the match settings.";
                if (r == null) { _rows.Add(new Row { Label = "Waiting for the host's settings...", Hint = hint }); return; }
                _rows.Add(new Row { Label = "Goal replays", Value = () => OnOff(r.Replays), Hint = hint });
                _rows.Add(new Row { Label = "Wedge-only pick-ups", Value = () => OnOff(r.WedgeOnly), Hint = hint });
                _rows.Add(new Row { Label = "Wavedash for everyone", Value = () => OnOff(r.WavedashForAll), Hint = hint });
                _rows.Add(new Row { Label = "Uncapped hits", Value = () => OnOff(r.NoSpeedCap), Hint = hint });
                _rows.Add(new Row { Label = "Knocked flying", Value = () => OnOff(r.KnockedFlying), Hint = hint });
                // Carry-through can change mid-match: the match's own when there is one
                _rows.Add(new Row { Label = "Carry-through", Value = () => { var s = Live(); return OnOff(s != null ? s.CarryOn : r.Carry); }, Hint = hint });
                _rows.Add(new Row { Label = "Carry-through strength", Value = () => { var s = Live(); return (s != null ? s.CarryPercent : r.Carry ? r.CarryPercent : Settings.CarryPercent) + "%"; }, Hint = hint });
                _rows.Add(new Row { Label = "Knock-away", Value = () => { var s = Live(); return (s != null ? s.KnockPercent : r.KnockPercent) + "%"; }, Hint = hint });
                return;
            }
            var restart = MatchFromLobby ? "" : FreePlay ? " Changes when you close the menu." : " Changes when the match restarts.";
            _rows.Add(Switch("Goal replays", () => Settings.Replays, v => Settings.Replays = v, "Every goal is shown again, up to 10 seconds back, in slow motion on the big moments. Everyone pressing A skips it (bots always agree)."));
            _rows.Add(Switch("Wedge-only pick-ups", () => Settings.WedgeOnly, v => Settings.WedgeOnly = v,
                "On: you can only pick up the puck with your wedge (the arrow in front). Touching it with the rest of your body just bumps it." + restart + " Online, the host's applies."));
            _rows.Add(Switch("Wavedash for everyone", () => Settings.WavedashForAll, v => Settings.WavedashForAll = v,
                "On: everyone has the Wavedash card all match (picking up the puck refills your dashes), and it's never offered." + restart));
            _rows.Add(Switch("Uncapped hits", () => Settings.NoSpeedCap, v => Settings.NoSpeedCap = v, "On: the faster you check someone, the harder they're knocked (and the more Smash damage), with no top limit. Off: hits stop getting harder past about 1.5 dashes' speed." + restart + " Online, the host's applies."));
            _rows.Add(Switch("Knocked flying", () => Settings.KnockedFlying, v => Settings.KnockedFlying = v, "On: any knockback from the other team (checks, Puck Gun, Shockwave, Counter) sends you flying for a moment: you can't touch the puck, and you bounce off that team's players, who don't move. Off: only RAGE's checks do." + restart + " Online, the host's applies."));
            CarryKnockRows();
        }

        /// <summary>Carry-through, its strength, and Knock-away (mid-match they change straight away, for everyone).</summary>
        private void CarryKnockRows()
        {
            _rows.Add(Switch("Carry-through", () => Settings.CarryThrough, v => { Settings.CarryThrough = v; SendCarry(false); },
                "A pass or shot that reaches another player (on either team) takes them along with some of the puck's speed, like Cannon Ball. Mid-match it changes straight away."));
            var carry = Slider("Carry-through strength", () => (Settings.CarryPercent - 5) / 95f,
                v => { Settings.CarryPercent = Mathf.RoundToInt((5f + v * 95f) / 5f) * 5; SendCarry(true); },
                v => Settings.CarryPercent + "%",
                "How much of the puck's speed goes into the player who gets it (for trying out values).");
            carry.Step = d => { Settings.CarryPercent = Mathf.Clamp(Settings.CarryPercent + d * 5, 5, 100); SendCarry(true); };
            carry.Enabled = () => Settings.CarryThrough;
            _rows.Add(carry);
            var knock = Slider("Knock-away", () => Settings.KnockAwayPercent / 500f,
                v => { Settings.KnockAwayPercent = Mathf.RoundToInt(v * 20f) * 25; SendKnock(); },
                v => Settings.KnockAwayPercent + "%",
                "How far the puck flies away from its carrier when they get checked (100% is a plain check, 350% the default; for trying out values). Mid-match it changes straight away.");
            knock.Step = d => { Settings.KnockAwayPercent = Mathf.Clamp(Settings.KnockAwayPercent + d * 25, 0, 500); SendKnock(); };
            _rows.Add(knock);
        }

        /// <summary>Match settings, Players (in a match): bots for each team, and Manage players.</summary>
        private void PlayerRows()
        {
            BotTeamRows();
            if (ManagedCount != null)
                _rows.Add(new Row
                {
                    Label = "Manage players", Value = () => ManagedCount() == 1 ? "1 player" : ManagedCount() + " players",
                    Press = () => { Current = Page.Players; _focus = 0; _first = 0; _focusY = -1f; _kickArmed = -1; _openedAt = Time.unscaledTime; },
                    Hint = "Move anyone to the other team, set them to watch, or remove them from the game.",
                });
        }

        /// <summary>The bot behaviours, in <see cref="UltraPuck.Core.BotMode"/> order.</summary>
        private static readonly string[] BotBehaviourNames = { "Normal", "Bump player", "Sit still", "Shoot at player" };
        private static readonly string[] BotBehaviourHints =
        {
            "They play the game.",
            "They skate at you and check you (practise taking hits and countering).",
            "They stay where they are, as targets.",
            "They get the puck and shoot it at you, over and over (practise catching and blocking shots).",
        };
        private static string BotBehaviourHint(int k) { return BotBehaviourHints[Mathf.Clamp(k, 0, BotBehaviourHints.Length - 1)]; }

        /// <summary>Free play's Bots menu (from the pause menu): bots for each team and what they do.</summary>
        public void OpenBots()
        {
            Current = Page.Bots;
            _focus = 0; _first = 0; _focusY = -1f;
            _openedAt = Time.unscaledTime;
        }

        /// <summary>A row each for the red and blue bots: right adds one, left takes one off (Players tab, free play's Bots menu).</summary>
        private void BotTeamRows()
        {
            if (AddBotNow != null && CanAddBot != null)
                for (var t = 0; t < 2; t++)
                {
                    var team = t;
                    System.Action<int> step = d =>
                    {
                        if (d > 0) { if (CanAddBot()) { Sound.Select(); AddBotNow(team); } else Sound.Deny(); }
                        else if (d < 0) { if (RemoveBotNow != null && CanRemoveBot != null && CanRemoveBot(team)) { Sound.Select(); RemoveBotNow(team); } else Sound.Deny(); }
                    };
                    _rows.Add(new Row
                    {
                        Label = TeamLabel(team) + " bots",
                        Value = () => { var n = TeamBots != null ? TeamBots(team) : 0; return (n == 1 ? "1 bot" : n + " bots") + (CanAddBot() ? "" : "  (match full)"); },
                        Step = step,
                        Press = () => step(1),
                        Hint = "Right adds a bot to this team, left takes one off. Straight away.",
                    });
                }
        }

        /// <summary>Manage players: a row each (left / right: team or watching; press twice: remove).</summary>
        private void ManagedRows()
        {
            var n = ManagedCount != null ? ManagedCount() : 0;
            if (n == 0) { _rows.Add(new Row { Label = "Nobody's playing" }); return; }
            for (var i = 0; i < n; i++)
            {
                var k = i;
                Func<bool> watch = () => ManagedCanWatch != null && ManagedCanWatch(k);
                Func<int> count = () => watch() ? 3 : 2;
                Func<int> at = () => { var t = ManagedTeam(k); return t < 0 ? 2 : t & 1; };
                Action<int> pick = c => { var team = c == 2 ? -1 : c; if (team != ManagedTeam(k)) SetManagedTeam(k, team); };
                var kick = ManagedKickText != null ? ManagedKickText(k) : null;
                _rows.Add(new Row
                {
                    Label = (_kickArmed == k && Time.unscaledTime - _kickArmedAt < 3f ? "Press again: " + (kick ?? "") : ManagedName(k) + (ManagedTag != null && !string.IsNullOrEmpty(ManagedTag(k)) && ManagedTag(k) != ManagedName(k) ? "   ·   " + ManagedTag(k) : "")),
                    Value = () => { var t = ManagedTeam(k); return t < 0 ? "Watching" : TeamLabel(t); },
                    Step = d => pick(((at() + d) % count() + count()) % count()),
                    Press = () =>
                    {
                        var what = ManagedKickText != null ? ManagedKickText(k) : null;
                        if (what == null || KickManaged == null) { Sound.Deny(); return; }
                        if (_kickArmed == k && Time.unscaledTime - _kickArmedAt < 3f) { _kickArmed = -1; KickManaged(k); return; }
                        _kickArmed = k; _kickArmedAt = Time.unscaledTime;
                    },
                    Hint = "Left / right: " + (watch() ? "the other team, or watching. " : "the other team. ") + (kick != null ? "Press twice: " + kick + "." : "They can't be removed from here."),
                });
            }
        }

        /// <summary>The host's settings, to look at: plain rows (nothing to change).</summary>
        private void ShownMatchRows()
        {
            var r = RulesView.Read(ShownRules());
            const string hint = "Only the host can change the match settings.";
            if (r == null) { _rows.Add(new Row { Label = "Waiting for the host's settings...", Hint = hint }); return; }
            _rows.Add(new Row { Label = "Match", Value = () => r.MatchText, Hint = hint });
            _rows.Add(new Row { Label = "Goal replays", Value = () => OnOff(r.Replays), Hint = hint });
            _rows.Add(new Row { Label = "Picking", Value = () => Settings.PickModes[Mathf.Clamp(r.PickMode, 0, Settings.PickModes.Length - 1)], Hint = hint });
            _rows.Add(new Row { Label = "Cards offered", Value = () => r.CardsOffered.ToString(), Hint = hint });
            _rows.Add(new Row { Label = "Pick time", Value = () => r.PickTime == 0 ? "No limit" : r.PickTime + " s", Hint = hint });
            _rows.Add(new Row { Label = "Multiple utilities", Value = () => OnOff(r.MultiUtility), Hint = hint });
            _rows.Add(new Row { Label = "Multiple chaos cards", Value = () => OnOff(r.MultiChaos), Hint = hint });
            _rows.Add(new Row { Label = "Wavedash for everyone", Value = () => OnOff(r.WavedashForAll), Hint = hint });
            _rows.Add(new Row { Label = "Random rink", Value = () => Settings.RinkSeedText(r.RinkSeed), Hint = hint });
            _rows.Add(new Row { Label = "New rink every goal", Value = () => OnOff(r.RinkEveryGoal), Hint = hint });
            _rows.Add(new Row { Label = "Wedge-only pick-ups", Value = () => OnOff(r.WedgeOnly), Hint = hint });
            _rows.Add(new Row { Label = "Uncapped hits", Value = () => OnOff(r.NoSpeedCap), Hint = hint });
            _rows.Add(new Row { Label = "Knocked flying", Value = () => OnOff(r.KnockedFlying), Hint = hint });
            if (Cards != null) _rows.Add(new Row { Label = "Cards", Value = () => Mathf.Max(0, Cards.Cards.Count - r.CardsOff) + " of " + Cards.Cards.Count + " on", Hint = hint });
            // Carry-through can change mid-match: the match's own when there is one
            _rows.Add(new Row { Label = "Carry-through", Value = () => { var s = Live(); return OnOff(s != null ? s.CarryOn : r.Carry); }, Hint = hint });
            _rows.Add(new Row { Label = "Carry-through strength", Value = () => { var s = Live(); return (s != null ? s.CarryPercent : r.Carry ? r.CarryPercent : Settings.CarryPercent) + "%"; }, Hint = hint });
            _rows.Add(new Row { Label = "Knock-away", Value = () => { var s = Live(); return (s != null ? s.KnockPercent : r.KnockPercent) + "%"; }, Hint = hint });
        }

        private UltraPuck.Core.GameState Live() { return LiveState != null ? LiveState() : null; }

        /// <summary>Pause menu's match settings, mid-match: Carry-through changes for everyone straight away (a host command).</summary>
        private void SendCarry(bool strength)
        {
            if (Current != Page.Match || HostCommand == null || Live() == null) return;
            if (!strength) { HostCommand(Settings.CarryThrough ? PlayerInput.CarryOn : PlayerInput.CarryOff); return; }
            var pct = Settings.CarryPercent;
            if (pct == _sentCarry && Live().CarryPercent == pct) return;
            _sentCarry = pct;
            HostCommand((byte)(PlayerInput.CarryStrength + pct / 5));
        }

        /// <summary>Pause menu's match settings, mid-match: Knock-away changes for everyone straight away (a host command).</summary>
        private void SendKnock()
        {
            if (Current != Page.Match || HostCommand == null || Live() == null) return;
            var pct = Settings.KnockAwayPercent;
            if (pct == _sentKnock && Live().KnockPercent == pct) return;
            _sentKnock = pct;
            HostCommand((byte)(PlayerInput.KnockAway + pct / 25));
        }

        /// <summary>The match's rules (the Match tab, and the pause menu's match settings).</summary>
        private void MatchRows()
        {
            if (ReadOnly) { ShownMatchRows(); return; }
            _rows.Add(Switch("Goal replays", () => Settings.Replays, v => Settings.Replays = v, "Every goal is shown again, up to 10 seconds back, in slow motion on the big moments. Everyone pressing A skips it (bots always agree)."));
            var vote = Choice("Picking", Settings.PickModes, () => Settings.PickMode, v => Settings.PickMode = v,
                "Each player: everyone takes their own card. Same draw: your team is offered the same cards, each takes their own. Team vote: your team votes on one card for everyone.");
            _rows.Add(vote);
            var offered = new string[Settings.OfferCounts.Length];
            for (var k = 0; k < offered.Length; k++) offered[k] = Settings.OfferCounts[k].ToString();
            _rows.Add(Choice("Cards offered", offered, () => Mathf.Max(0, Array.IndexOf(Settings.OfferCounts, Settings.CardsOffered)), v => Settings.CardsOffered = Settings.OfferCounts[v]));
            var times = new string[Settings.PickTimes.Length];
            for (var k = 0; k < times.Length; k++) times[k] = Settings.PickTimes[k] == 0 ? "No limit" : Settings.PickTimes[k] + " s";
            _rows.Add(Choice("Pick time", times, () => Mathf.Max(0, Array.IndexOf(Settings.PickTimes, Settings.PickTime)), v => Settings.PickTime = Settings.PickTimes[v],
                "How long players have to pick. Anyone who hasn't picked in time gets a random card."));
            _rows.Add(Switch("Multiple utilities", () => Settings.MultiUtility, v => Settings.MultiUtility = v,
                "Off: you can only hold one utility card (Puck Gun, Invisibility, Shockwave, Swap). Taking another replaces the one you have. On: you can hold several."));
            _rows.Add(Switch("Multiple chaos cards", () => Settings.MultiChaos, v => Settings.MultiChaos = v,
                "Off: one kind of chaos card at a time. On: different kinds can be in play together. Giant Nets and More Pucks can come again and add up. Changes when the match restarts."));
            _rows.Add(SeedRow("Changes when the match starts. Online, the host's applies."));
            _rows.Add(Switch("New rink every goal", () => Settings.RinkEveryGoal, v => Settings.RinkEveryGoal = v,
                "On: after every goal the match moves to a newly generated random rink. Changes when the match restarts. Online, the host's applies."));
            _rows.Add(Switch("Wavedash for everyone", () => Settings.WavedashForAll, v => Settings.WavedashForAll = v,
                "On: everyone has the Wavedash card all match (picking up the puck refills your dashes), and it's never offered. Changes when the match restarts."));
            _rows.Add(Switch("Wedge-only pick-ups", () => Settings.WedgeOnly, v => Settings.WedgeOnly = v,
                "On: you can only pick up the puck with your wedge (the arrow in front). Touching it with the rest of your body just bumps it. Changes when the match restarts. Online, the host's applies."));
            _rows.Add(new Row { Label = "Toggle cards", Value = CardsOnText, Press = () => OpenGrid(0),
                Hint = "Choose which cards can be offered. Online, the host's choices apply." });
            _rows.Add(StartCardsRow(" Changes when the match restarts."));
            CarryKnockRows();
        }

        private Page _cardsFrom = Page.Settings;

        /// <summary>"12 of 20 on", for the card list's heading.</summary>
        private string CardsOnCount()
        {
            if (Cards == null) return "";
            var on = 0;
            foreach (var c in Cards.Cards) if (Settings.CardOn(c.Id)) on++;
            return on + " of " + Cards.Cards.Count + " on";
        }

        /// <summary>Open the match settings page (for the screenshots).</summary>
        public void ShowMatchSettings() { OpenMatch(); }
        /// <summary>Screenshots: swap between Match settings and Settings, as Y / Tab does.</summary>
        internal void ShotSwap() { SwapWindows(); }

        /// <summary>Screenshots: the focus on the row with this label ("": the last row).</summary>
        public void ShotFocus(string label) { _shotFocus = label; }
        private string _shotFocus;

        /// <summary>Open the card list from the match settings (for the screenshots).</summary>
        public void ShowCardList() { OpenGrid(0); }

        /// <summary>Open the starting chaos cards grid (for the screenshots).</summary>
        public void ShowChaosCards() { OpenGrid(1); }

        /// <summary>Open the Start with cards grid (for the screenshots).</summary>
        public void ShowStartCards() { OpenGrid(2); }

        /// <summary>The Start with cards row, under Toggle cards.</summary>
        private Row StartCardsRow(string restart)
        {
            return new Row
            {
                Label = "Start with cards", Value = StartCardsText, Press = () => OpenGrid(2),
                Hint = "Choose cards everyone starts the match holding. The card rules still apply: only one person a team gets Swap or Portal Gun, and without Multiple utilities nobody gets a second utility (a teammate gets it instead)." + restart + " Online, the host's choices apply.",
            };
        }

        /// <summary>"Speed Up, Swap" (or "None"), for the Start with cards row.</summary>
        private string StartCardsText()
        {
            if (Cards == null) return "";
            var parts = new List<string>();
            foreach (var c in Cards.Cards) if (!c.Chaos && Settings.StartCardOn(c.Id)) parts.Add(c.Name);
            return ShortList(parts);
        }

        public void OpenMatch() { OpenMatch(false); }

        /// <summary>The match settings; <paramref name="fromLobby"/>: from a lobby, before a match (closing goes back to it).</summary>
        public void OpenMatch(bool fromLobby)
        {
            _sentCarry = -1; _sentKnock = -1;
            if (!IsOpen || Current == Page.Pause) _matchTab = 0;
            MatchFromLobby = fromLobby;
            _settingsFromLobby = false;
            _kickArmed = -1;
            Current = Page.Match;
            _openedFrame = Time.frameCount;
            _pendingMap = CurrentMap != null ? CurrentMap() : 0;
            _focus = 0; _first = 0; _focusY = -1f;
            _openedAt = Time.unscaledTime;
        }

        /// <summary>Settings tabs: from a match, the Match tab is left out (it's the pause menu's Match settings there).</summary>
        private int TabCount { get { return _settingsFromLobby ? Tabs.Length : Tabs.Length - 1; } }

        private int _settingsRows;

        /// <summary>The most rows any settings tab has.</summary>
        private int SettingsRows()
        {
            if (_settingsRows > 0) return Mathf.Max(_settingsRows, _rows.Count);
            var keep = _tab;
            for (_tab = 0; _tab < Tabs.Length; _tab++) { BuildRows(); _settingsRows = Mathf.Max(_settingsRows, _rows.Count); }
            _tab = Mathf.Min(keep, TabCount - 1);
            _tab = keep;
            BuildRows();
            return _settingsRows;
        }

        // ------------------------------------------------------------------ typing

        private void StartTyping(string current, Action<string> done) { StartTyping(current, done, false); }

        /// <summary><paramref name="digits"/>: a number (a rink seed): digits only, six at most.</summary>
        private void StartTyping(string current, Action<string> done, bool digits)
        {
            _digits = digits;
            // a controller: Steam's on-screen keyboard if it's available (Big Picture, Steam Deck); otherwise the keyboard
            if (InputMode.Pad && SteamNet.AskText(digits ? "Rink seed" : "Your name", current, digits ? 6 : Settings.MaxNameLength, done)) return;
            _typing = Typing = true;
            _buffer = current ?? "";
            _typed = done;
            var kb = UnityEngine.InputSystem.Keyboard.current;
            if (kb != null) kb.onTextInput += OnText;
        }

        private void OnText(char c)
        {
            if (!_typing || char.IsControl(c) || c == '<' || c == '>') return;
            if (_digits && !char.IsDigit(c)) return;
            if (_buffer.Length < (_digits ? 6 : Settings.MaxNameLength)) _buffer += c;
        }

        private void TypingTick()
        {
            var kb = UnityEngine.InputSystem.Keyboard.current;
            var pad = UnityEngine.InputSystem.Gamepad.current;
            if (LocalPlayers.Blocked) return;
            if (kb != null && kb.backspaceKey.wasPressedThisFrame && _buffer.Length > 0) _buffer = _buffer.Substring(0, _buffer.Length - 1);
            var done = kb != null && (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame);
            var cancel = kb != null && kb.escapeKey.wasPressedThisFrame;
            foreach (var g in UnityEngine.InputSystem.Gamepad.all)
            {
                done |= g.buttonSouth.wasPressedThisFrame;
                cancel |= g.buttonEast.wasPressedThisFrame;
            }
            if (done) StopTyping(true);
            else if (cancel) StopTyping(false);
        }

        private void StopTyping(bool keep)
        {
            if (!_typing) return;
            _typing = Typing = false;
            var kb = UnityEngine.InputSystem.Keyboard.current;
            if (kb != null) kb.onTextInput -= OnText;
            if (keep && _typed != null) _typed(_buffer);
            _typed = null;
            PlayerPrefs.Save();
        }

        private string CardsOnText()
        {
            if (Cards == null) return "";
            var on = 0;
            foreach (var c in Cards.Cards) if (Settings.CardOn(c.Id)) on++;
            return on + " of " + Cards.Cards.Count + " on";
        }

        /// <summary>Card text without its colour tags, for a hint line.</summary>
        private static string CleanText(string t)
        {
            if (string.IsNullOrEmpty(t)) return null;
            var sb = new System.Text.StringBuilder();
            for (var i = 0; i < t.Length; i++)
            {
                if (t[i] == '[') { var end = t.IndexOf(']', i); if (end > i) { i = end; continue; } }
                sb.Append(t[i] == '\n' ? ' ' : t[i]);
            }
            return sb.ToString();
        }

        private static string ZoomText(float v) { return v < 0.15f ? "Close" : v > 0.85f ? "Wide" : Mathf.RoundToInt(v * 100f) + "%"; }

        private static string Percent(float v) { return v < 0.005f ? "Off" : Mathf.RoundToInt(v * 100f) + "%"; }

        /// <summary>The sound for pressing a row: going back sounds different from choosing.</summary>
        private void PressSound(Row row) { if (row.Label == "Back") { if (Current != Page.Match) Sound.Back(); } else Sound.Select(); }

        // ------------------------------------------------------------------ opening and closing

        public void OpenPause(string subtitle)
        {
            Current = Page.Pause;
            _subtitle = subtitle ?? "";
            _pendingMap = CurrentMap != null ? CurrentMap() : 0;
            _focus = 0;
            _openedAt = Time.unscaledTime;
            _focusY = -1f;
        }

        /// <summary>Free play pause: cycle the rink and switch to it straight away (no Confirm button).</summary>
        private void FreePlayRink(int delta)
        {
            if (MapCount == null || MapCount() <= 0) return;
            _pendingMap = (_pendingMap + delta + MapCount()) % MapCount();
            if (OnRestart != null) OnRestart(_pendingMap);
            // keep the pause menu on the new rink (StartMatch doesn't close it)
            _pendingMap = CurrentMap != null ? CurrentMap() : _pendingMap;
        }

        /// <summary>Which settings tab is showing (0 Graphics … 4 Controls, 5 Match).</summary>
        public int Tab { get { return _tab; } set { _tab = Mathf.Clamp(value, 0, Tabs.Length - 1); _focus = 0; StopListening(); } }

        // the settings were opened from the match settings: Back goes back there
        private bool _settingsFromMatch;

        // the frame a window opened on (the press that opened it mustn't also swap it)
        private int _openedFrame = -10;

        /// <summary>
        /// Y / Triangle (Tab on the keyboard) swaps between the match settings and your own settings: from the match
        /// settings always, and from the settings when they came from there (or the pause menu offers the match settings).
        /// </summary>
        private bool CanSwap
        {
            get
            {
                if (Current == Page.Match) return true;
                if (Current != Page.Settings || _settingsFromLobby) return false;
                return _settingsFromMatch || (CanEditMatch != null && CanEditMatch()) || (CanViewMatch != null && CanViewMatch());
            }
        }

        /// <summary>The dimmed window title was clicked (swaps on the next update, not in the middle of drawing).</summary>
        private bool _swapClicked;

        private static bool SwapPressed()
        {
            if (LocalPlayers.Blocked || Typing) return false;
            foreach (var g in Gamepad.all) if (g.buttonNorth.wasPressedThisFrame) return true;
            var kb = Keyboard.current;
            return kb != null && kb.tabKey.wasPressedThisFrame;
        }

        private void SwapWindows()
        {
            Sound.Move();
            if (Current == Page.Match) { _kickArmed = -1; OpenUserSettings(); }
            else if (_settingsFromMatch)
            {
                _settingsFromMatch = false;
                Current = Page.Match; _focus = 0; _first = 0; _focusY = -1f;
                _openedFrame = Time.frameCount;
            }
            else OpenMatch(false);
            // the window is already open: no pop-in again (it bounced), just the height easing to the new page's
            _openedAt = Time.unscaledTime - 10f;
            _swapAt = Time.unscaledTime;
            _swapFromH = _lastPanelH;
        }

        private void OpenUserSettings()
        {
            var lobby = MatchFromLobby;
            OpenSettings(false);
            _settingsFromMatch = true;
            MatchFromLobby = lobby;
        }

        public void OpenSettings(bool fromLobby)
        {
            _settingsFromMatch = false;
            _settingsFromLobby = fromLobby;
            _tab = Mathf.Min(_tab, TabCount - 1);
            Current = Page.Settings;
            _openedFrame = Time.frameCount;
            _focus = 0;
            _listen = null;
            _openedAt = Time.unscaledTime;
            _focusY = -1f;
        }

        /// <summary>The frame a menu was last closed on: the B / Escape press that closed it mustn't also count in the lobby (un-readying you).</summary>
        public static int ClosedFrame = -10;

        public void Close()
        {
            if (Current != Page.None) ClosedFrame = Time.frameCount;
            MatchFromLobby = false;
            _settingsFromMatch = false;
            StopTyping(false);
            _listen = null;
            Current = Page.None;
            PlayerPrefs.Save();
            if (OnResume != null) OnResume();
        }

        private void Back()
        {
            StopTyping(false);
            _listen = null;
            PlayerPrefs.Save();
            if (Current == Page.Settings && _settingsFromMatch)
            {
                // Settings and Match settings are two sides of one window (Y / Tab flips them): Back leaves both, to
                // the pause menu (or the lobby the match settings were opened from), not back to the other side
                _settingsFromMatch = false;
                if (MatchFromLobby) Close(); else ToPause();
                return;
            }
            if (Current == Page.Settings && !_settingsFromLobby) { Current = Page.Pause; _focus = 0; _openedAt = Time.unscaledTime; _focusY = -1f; }
            else Close();
        }

        // ------------------------------------------------------------------ input

        /// <summary>Controller / keyboard input for this frame (from <see cref="LocalPlayers.Menu"/>).</summary>
        public void Tick(LocalPlayers.MenuInput m)
        {
            if (!IsOpen) { StopTyping(false); StopListening(); return; }
            if (_typing) { TypingTick(); return; }
            if (_listen.HasValue) { ListenTick(m); return; }
            if (Current == Page.Crosshair) { CrosshairTick(m); return; }
            if (Current == Page.Grid) return; // (the card grid runs itself)
            BuildRows();
            if (_rows.Count == 0) return;
            if (SeedHere && CopySeedPressed()) { CopySeed(); return; }
            // (not while listening for a binding, nor the frame after one ends: a bound Y must not swap)
            var swapClicked = _swapClicked;
            _swapClicked = false;
            if (CanSwap && !ListenBlocksClicks && Time.frameCount != _openedFrame && (SwapPressed() || swapClicked)) { SwapWindows(); return; }
            if (m.Back)
            {
                Sound.Back();
                if (Current == Page.Cards) { Current = _cardsFrom; _focus = 0; _first = 0; _focusY = -1f; }
                else if (Current == Page.Players) { Current = Page.Match; _focus = 0; _first = 0; _focusY = -1f; _kickArmed = -1; }
                else if (Current == Page.Match) { _kickArmed = -1; if (MatchFromLobby) Close(); else ToPause(); }
                else if (Current == Page.Team || Current == Page.Bots) ToPause();
                else Back();
                return;
            }
            if (Current == Page.Settings && m.Tab != 0) { _tab = (_tab + m.Tab + TabCount) % TabCount; _focus = 0; _first = 0; Sound.Move(); return; }
            if (Current == Page.Match && m.Tab != 0) { _matchTab = (_matchTab + m.Tab + MatchTabCount) % MatchTabCount; _focus = 0; _first = 0; _focusY = -1f; Sound.Move(); return; }
            if (m.Y != 0)
            {
                var was = _focus;
                // skip greyed-out rows
                for (var k = 0; k < _rows.Count; k++)
                {
                    _focus = (_focus - m.Y + _rows.Count) % _rows.Count;
                    if (_rows[_focus].Enabled()) break;
                }
                if (_focus != was) Sound.Move();
            }
            _focus = Mathf.Clamp(_focus, 0, _rows.Count - 1);
            var row = _rows[_focus];
            if (!row.Enabled()) return;
            if (row.Clear != null && SelectPressed()) { row.Clear(); Sound.Back(); return; }
            if (row.Paste != null && (SelectPressed() || CtrlVPressed())) { row.Paste(); return; }
            if (row.ClearKeys != null && DeletePressed()) { row.ClearKeys(); Sound.Back(); return; }
            if (row.AltPress != null && WestPressed()) { Sound.Select(); row.AltPress(); return; }
            if (m.X != 0 && row.Step != null) { row.Step(m.X); Sound.Step(m.X); } // after the change: a volume slider ticks at its new volume
            else if (m.Confirm && row.Press != null) { PressSound(row); row.Press(); }
        }

        private void ListenTick(LocalPlayers.MenuInput m)
        {
            if (!_listen.HasValue) return;
            var act = _listen.Value;
            // only Esc cancels: B / Circle is a button like any other here (it can be bound)
            var kb = Keyboard.current;
            if (kb != null && kb.escapeKey.wasPressedThisFrame)
            {
                Sound.Back();
                StopListening();
                return;
            }
            var key = Controls.ReadKeyPress(kb);
            if (key == Key.None) key = Controls.ReadMousePress(); // a mouse button (the side ones too)
            if (key != Key.None && key != Key.Escape)
            {
                if (_listenAlt) Controls.SetKey2(act, key); else Controls.SetKey(act, key);
                Sound.Select();
                StopListening();
                return;
            }
            if (Controls.KeyboardOnly(act))
            {
                // pad sticks cover move/aim: a controller can't bind these, so its B just cancels
                if (m.Back) { Sound.Back(); StopListening(); }
                return;
            }
            foreach (var g in Gamepad.all)
            {
                var p = Controls.ReadPadPress(g);
                if (!p.HasValue) continue;
                if (_listenAlt) Controls.SetPad2(act, p.Value); else Controls.SetPad(act, p.Value);
                Sound.Select();
                StopListening();
                return;
            }
        }

        // ------------------------------------------------------------------ drawing

        /// <summary>
        /// The match setting for a random rink: press to type a seed (empty: off), left for off, right for a new random
        /// one. <paramref name="when"/> says when it takes effect.
        /// </summary>
        private Row SeedRow(string when)
        {
            return new Row
            {
                Label = "Random rink seed",
                Value = () => _typing && _digits ? _buffer + "_" : Settings.RinkSeedText(Settings.RinkSeed),
                Press = () => StartTyping(Settings.RinkSeed > 0 ? Settings.RinkSeed.ToString() : "", v =>
                {
                    int seed;
                    Settings.RinkSeed = int.TryParse(v, out seed) && seed > 0 && seed <= UltraPuck.Core.RinkGen.MaxSeed ? seed : 0;
                }, true),
                Step = d => Settings.RinkSeed = d < 0 ? 0 : UnityEngine.Random.Range(1, UltraPuck.Core.RinkGen.MaxSeed + 1),
                Paste = PasteSeed,
                Hint = "Play a random rink: press to type its seed, paste a copied one, left for off, right for a new one. " + when,
            };
        }

        // ------------------------------------------------------------------ a random rink's seed

        /// <summary>The pause menu over a random rink in free play: the Copy seed button shows.</summary>
        private bool SeedHere { get { return Current == Page.Pause && FreePlay && GeneratedSeed != null && GeneratedSeed() >= 0; } }

        /// <summary>Y / Triangle, or V, copies the seed (the mouse clicks the button).</summary>
        private static bool CopySeedPressed()
        {
            if (LocalPlayers.Blocked) return false;
            foreach (var g in UnityEngine.InputSystem.Gamepad.all) if (g.buttonNorth.wasPressedThisFrame) return true;
            var kb = UnityEngine.InputSystem.Keyboard.current;
            return kb != null && kb.vKey.wasPressedThisFrame && !Typing;
        }

        private void CopySeed()
        {
            var seed = GeneratedSeed();
            GUIUtility.systemCopyBuffer = seed.ToString();
            Sound.Select();
            _seedCopiedAt = Time.unscaledTime;
            Toasts.Show("Rink seed " + seed + " copied.", 3f);
        }
        private float _seedCopiedAt = -10f;

        /// <summary>Bottom right of the pause screen on a random rink: "Copy seed", with its number (above the now-playing card when that's up).</summary>
        private void SeedButton()
        {
            if (!SeedHere) return;
            var seed = GeneratedSeed();
            const float bw = 250f, bh = 56f, margin = 18f;
            var bottom = MusicPlayer.CardUp ? MusicPlayer.CardTop - 10f : Ui.H - margin;
            var r = new Rect(Ui.W - bw - margin, bottom - bh, bw, bh);
            var hot = r.Contains(Ui.Mouse);
            var copied = Time.unscaledTime - _seedCopiedAt < 1.5f;
            Ui.Box(r, new Color(0.08f, 0.08f, 0.09f, hot ? 0.98f : 0.9f), 12f);
            Ui.Box(new Rect(r.x, r.y, r.width, 3f), copied ? new Color(0.45f, 0.95f, 0.55f) : new Color(1f, 1f, 1f, hot ? 0.5f : 0.25f), 2f);
            Ui.Label(new Rect(r.x + 16f, r.y + 6f, bw - 32f, 22f), copied ? "Copied!" : "Copy seed", Ui.Font(17, true), copied ? new Color(0.6f, 1f, 0.65f) : Color.white);
            Ui.Label(new Rect(r.x + 16f, r.y + 28f, bw - 32f, 22f), "Random Rink " + seed, Ui.Font(14, false), new Color(1f, 1f, 1f, 0.6f));
            Glyphs.Hint(new Rect(r.x, r.y + 6f, bw - 16f, 22f), "{copyclip}", 15, Color.white, TextAnchor.MiddleRight);
            if (hot && Ui.TakeClick()) CopySeed();
        }

        // when the dim behind the windows started
        private bool _dimShown;
        private float _dimAt;

        private void OnGUI()
        {
            if (!IsOpen) { _dimShown = false; return; }
            if (Current == Page.Grid) return; // (the card grid draws itself)
            if (!_dimShown) { _dimShown = true; _dimAt = Time.unscaledTime; }
            GUI.depth = 0;
            Ui.Begin();
            BuildRows();
            if (_shotFocus != null && _rows.Count > 0)
            {
                var k = _shotFocus == "" ? _rows.Count - 1 : _rows.FindIndex(r => r.Label == _shotFocus);
                if (k >= 0) { _focus = k; _focusY = -1f; }
                _shotFocus = null;
            }
            var t = Time.unscaledTime - _openedAt;
            if (Current == Page.Crosshair) { CrosshairPage(t); return; }
            var appear = Ui.EaseOutBack(t / 0.28f);
            // over a match: a dim, so you can still see it; from the menus: a plain backdrop
            if (_settingsFromLobby && Current != Page.Pause && !MatchFromLobby) Ui.Fill(Palette.Background);
            else Ui.Fill(new Color(0f, 0f, 0f, 0.55f * Ui.EaseOut((Time.unscaledTime - _dimAt) / 0.2f)));

            SeedButton();
            var pause = Current == Page.Pause;
            var rowH = pause ? 54f : 50f;
            var panelW = pause ? 440f : 780f;
            var top = pause ? 110f : 150f;
            // the settings panel is as tall as its longest tab, so it doesn't jump about between tabs
            var matchPage = Current == Page.Match || Current == Page.Team || Current == Page.Players || Current == Page.Bots;
            var teamPage = Current == Page.Team;
            var botsPage = Current == Page.Bots;
            var playersPage = Current == Page.Players;
            var tabbedMatch = Current == Page.Match;
            var panelH = top + (pause ? _rows.Count : tabbedMatch ? Mathf.Min(MaxVisible, MatchRowsMax()) : matchPage ? Mathf.Min(MaxVisible, _rows.Count) : Mathf.Min(MaxVisible, SettingsRows())) * (rowH + 8f) + (pause ? 30f : 92f);
            var swapT = (Time.unscaledTime - _swapAt) / 0.18f;
            if (swapT < 1f && _swapFromH > 0f) panelH = Mathf.Lerp(_swapFromH, panelH, Ui.EaseOut(swapT));
            _lastPanelH = panelH;
            // long pages (the card list) scroll: keep the focused row in view
            var visible = pause ? _rows.Count : Mathf.Min(MaxVisible, _rows.Count);
            if (_focus != _firstFocus)
            {
                _first = Mathf.Clamp(_first, Mathf.Max(0, _focus - visible + 1), Mathf.Min(_focus, Mathf.Max(0, _rows.Count - visible)));
                _firstFocus = _focus;
            }
            // the mouse wheel scrolls the rows (the focus stays where it is)
            if (Event.current.type == EventType.ScrollWheel && _rows.Count > visible)
            {
                _first += Event.current.delta.y > 0 ? 1 : -1;
                Event.current.Use();
            }
            _first = Mathf.Clamp(_first, 0, Mathf.Max(0, _rows.Count - visible));
            var x = Ui.W / 2f - panelW / 2f;
            var y = Ui.H / 2f - panelH / 2f + (1f - appear) * 40f;

            // the panel pops in from slightly lower and smaller
            var pivot = new Vector2(Ui.W / 2f, Ui.H / 2f);
            var oldMatrix = GUI.matrix;
            var s = 0.94f + 0.06f * appear;
            GUIUtility.ScaleAroundPivot(new Vector2(s, s), pivot * (GUI.matrix.m00));
            Ui.Box(new Rect(x - 1f, y - 1f, panelW + 2f, panelH + 2f), new Color(1f, 1f, 1f, 0.06f), 22f);
            var panel = Ui.Panel;
            if (!pause) panel.a = 1f; // (settings windows are solid: nothing behind shows through)
            Ui.Box(new Rect(x, y, panelW, panelH), panel, 21f);

            var cardsPage = Current == Page.Cards;
            var title = pause ? "Paused" : cardsPage ? "Toggle cards" : teamPage ? "Change team" : botsPage ? "Bots" : playersPage ? "Manage players" : matchPage ? "Match settings" : "Settings";
            var titleStyle = Ui.Font(38, true, TextAnchor.MiddleCenter);
            if (!pause && CanSwap && (title == "Match settings" || title == "Settings"))
            {
                // both windows' titles with the swap button between them: Match settings on the left, Settings on the
                // right, the one showing in full and the other dimmed (click it to swap); the three centred as a group
                const float gap = 34f;
                var font = Ui.Font(38, true, TextAnchor.MiddleLeft);
                var wL = font.CalcSize(new GUIContent("Match settings")).x;
                var wR = font.CalcSize(new GUIContent("Settings")).x;
                var x0 = x + panelW / 2f - (wL + gap * 2f + wR) / 2f;
                var leftR = new Rect(x0, y + 22f, wL, 50f);
                var rightR = new Rect(x0 + wL + gap * 2f, y + 22f, wR, 50f);
                var matchOn = title == "Match settings";
                var dim = new Color(Ui.Text.r, Ui.Text.g, Ui.Text.b, 0.32f);
                Ui.Label(leftR, "Match settings", font, matchOn ? Ui.Text : dim);
                Ui.Label(rightR, "Settings", font, matchOn ? dim : Ui.Text);
                Glyphs.Hint(new Rect(x0 + wL + gap - 60f, y + 22f, 120f, 50f), "{swapmenu}", 26, Ui.Text, TextAnchor.MiddleCenter);
                var hit = matchOn ? rightR : leftR;
                if (appear >= 0.99f && hit.Contains(Ui.Mouse) && Ui.TakeClick()) _swapClicked = true;
            }
            else Ui.Label(new Rect(x, y + 22f, panelW, 50f), title, titleStyle, Ui.Text);
            if (pause && _subtitle.Length > 0) Ui.Label(new Rect(x, y + 66f, panelW, 26f), _subtitle, Ui.Font(17, false, TextAnchor.MiddleCenter), Ui.TextDim);
            if (cardsPage) Ui.Label(new Rect(x, y + 82f, panelW, 40f), "Which cards can be offered   (" + CardsOnCount() + ")", Ui.Font(17, false, TextAnchor.MiddleCenter), Ui.TextDim);
            else if (tabbedMatch) MatchTabs(x, y + 82f, panelW);
            else if (matchPage) Ui.Label(new Rect(x, y + 82f, panelW, 40f),
                teamPage ? "Pick a side for each of you" : botsPage ? "Who you practise against" : "Left / right moves someone; press twice to remove them",
                Ui.Font(17, false, TextAnchor.MiddleCenter), Ui.TextDim);
            else if (!pause) Tabs_(x, y + 82f, panelW);

            var mouse = Ui.Mouse;
            var rowsTop = y + top;
            var rowW = panelW - 60f;
            var last = Mathf.Min(_rows.Count, _first + visible);
            for (var i = _first; i < last; i++)
            {
                var r = new Rect(x + 30f, rowsTop + (i - _first) * (rowH + 8f), rowW, rowH);
                // hover focuses; a resting mouse doesn't steal focus from the pad
                if (r.Contains(mouse) && (Ui.MouseMoved || Ui.Clicked) && _rows[i].Enabled() && _focus != i) { _focus = i; if (Ui.MouseMoved) Sound.Move(); }
            }
            // the focus highlight glides between rows
            var focusTarget = rowsTop + (_focus - _first) * (rowH + 8f);
            _focusY = _focusY < 0f ? focusTarget : Mathf.Lerp(_focusY, focusTarget, 1f - Mathf.Exp(-Time.unscaledDeltaTime * 22f));
            for (var i = _first; i < last; i++)
            {
                var r = new Rect(x + 30f, rowsTop + (i - _first) * (rowH + 8f), rowW, rowH);
                if (!_rows[i].Heading) Ui.Box(r, Ui.Row, 12f);
            }
            if (_focus >= _first && _focus < last) Ui.Box(new Rect(x + 30f, _focusY, rowW, rowH), Ui.RowFocus, 12f); // (scrolled out of view: no highlight)

            for (var i = _first; i < last; i++)
            {
                var r = new Rect(x + 30f, rowsTop + (i - _first) * (rowH + 8f), rowW, rowH);
                DrawRow(_rows[i], r, i == _focus, pause, mouse);
            }
            // more rows than fit: a scroll bar down the right
            if (_rows.Count > visible)
            {
                var trackH = visible * (rowH + 8f) - 8f;
                var track = new Rect(x + panelW - 20f, rowsTop, 6f, trackH);
                Ui.Box(track, new Color(1f, 1f, 1f, 0.1f), 3f);
                var thumbH = Mathf.Max(24f, trackH * visible / _rows.Count);
                var at = (float)_first / Mathf.Max(1, _rows.Count - visible);
                Ui.Box(new Rect(track.x, track.y + (trackH - thumbH) * at, track.width, thumbH), new Color(1f, 1f, 1f, 0.55f), 3f);
            }

            if (!pause)
            {
                var hint = _focus < _rows.Count && _rows[_focus].Hint != null ? _rows[_focus].Hint : "";
                // (a long one goes onto a second line, inside the panel)
                var hintStyle = Ui.Font(16, false, TextAnchor.LowerCenter);
                hintStyle.wordWrap = true;
                Ui.Label(new Rect(x + 30f, y + panelH - 92f, panelW - 60f, 52f), hint, hintStyle, Ui.TextDim); // (its last line just above the controls)
                hintStyle.wordWrap = false;
                Glyphs.Hint(new Rect(x, y + panelH - 40f, panelW, 24f),
                    !_typing && _focus < _rows.Count && _rows[_focus].Paste != null
                        ? (InputMode.Pad ? "{confirm} Type      {select} Paste      {side} Off / new      {back} Back" : "{confirm} Type      Ctrl+V  Paste      {side} Off / new      {back} Back")
                    : _typing ? (InputMode.Pad ? "Type on the keyboard    {confirm} Done    {back} Cancel" : (_digits ? "Type the seed" : "Type your name") + "    {confirm} Done    {back} Cancel")
                            : cardsPage ? "{nav} Scroll      {confirm} On / off      {back} Back" : tabbedMatch && ReadOnly ? "{tabs} Tabs      {nav} Scroll      {back} Back" : tabbedMatch ? "{tabs} Tabs      {nav} Choose      {side} Change      {back} Back" : playersPage ? "{nav} Choose      {side} Team      {confirm} Remove      {back} Back" : matchPage ? "{nav} Choose      {side} Change      {back} Back" : _tab == 4 && _focus < _rows.Count && _rows[_focus].AltPress != null ? (_listen.HasValue ? "Esc  Cancel" : InputMode.Pad ? "{confirm} Bind      {clip} Alt bind      {select} Clear      {back} Back" : "Left click  Bind      Right click  Alt bind      {delete} Clear      {back} Back") : "{tabs} Tabs      {back} Back",
                    14, new Color(1f, 1f, 1f, 0.45f));
            }
            GUI.matrix = oldMatrix;
        }

        // ------------------------------------------------------------------ crosshair picker

        // the picker: a grid of crosshairs, then Apply and Cancel. _xhFocus: a crosshair (0..), Apply, or Cancel.
        private const int XhPerRow = 7;
        private int _xhPick, _xhFocus;
        private int XhApply { get { return Crosshairs.Ids.Length; } }
        private int XhCancel { get { return Crosshairs.Ids.Length + 1; } }

        /// <summary>Screenshots: the crosshair picker, the third one under the focus (not picked).</summary>
        public void ShowCrosshairs() { OpenCrosshair(); _xhFocus = 2; }

        private void OpenCrosshair()
        {
            Current = Page.Crosshair;
            _xhPick = _xhFocus = Settings.Crosshair;
            _openedAt = Time.unscaledTime;
        }

        /// <summary>Back to the Controls tab, on the Change crosshair row (and keep the pick, or not).</summary>
        private void CloseCrosshair(bool apply)
        {
            if (apply) { Settings.Crosshair = _xhPick; PlayerPrefs.Save(); Sound.Select(); }
            else Sound.Back();
            Current = Page.Settings;
            _tab = 4;
            _openedAt = Time.unscaledTime;
            BuildRows();
            _focus = Mathf.Max(0, _rows.FindIndex(r => r.Label == "Change crosshair"));
            _first = 0; _focusY = -1f;
        }

        private void CrosshairTick(LocalPlayers.MenuInput m)
        {
            if (m.Back) { CloseCrosshair(false); return; }
            var n = Crosshairs.Ids.Length;
            var was = _xhFocus;
            if (_xhFocus < n)
            {
                if (m.X != 0) _xhFocus = Mathf.Clamp(_xhFocus + m.X, 0, n - 1);
                if (m.Y < 0) _xhFocus = _xhFocus + XhPerRow < n ? _xhFocus + XhPerRow : XhApply;
                if (m.Y > 0 && _xhFocus >= XhPerRow) _xhFocus -= XhPerRow;
            }
            else
            {
                if (m.X != 0) _xhFocus = m.X > 0 ? XhCancel : XhApply;
                if (m.Y > 0) _xhFocus = Mathf.Min(n - 1, (n - 1) / XhPerRow * XhPerRow + (_xhFocus == XhCancel ? XhPerRow - 1 : 0));
            }
            if (_xhFocus != was) Sound.Move();
            if (!m.Confirm) return;
            if (_xhFocus == XhApply) CloseCrosshair(true);
            else if (_xhFocus == XhCancel) CloseCrosshair(false);
            else { _xhPick = _xhFocus; Sound.Select(); }
        }

        private void CrosshairPage(float t)
        {
            var appear = Ui.EaseOutBack(t / 0.28f);
            if (_settingsFromLobby) Ui.Fill(Palette.Background);
            else Ui.Fill(new Color(0f, 0f, 0f, 0.55f));
            const float cell = 86f, gap = 12f;
            var rows = (Crosshairs.Ids.Length + XhPerRow - 1) / XhPerRow;
            var gridW = XhPerRow * cell + (XhPerRow - 1) * gap;
            var panelW = gridW + 80f;
            var panelH = 130f + rows * (cell + gap) + 130f;
            var x = Ui.W / 2f - panelW / 2f;
            var y = Ui.H / 2f - panelH / 2f + (1f - appear) * 40f;
            Ui.Box(new Rect(x - 1f, y - 1f, panelW + 2f, panelH + 2f), new Color(1f, 1f, 1f, 0.06f), 22f);
            Ui.Box(new Rect(x, y, panelW, panelH), Ui.Panel, 21f);
            Ui.Label(new Rect(x, y + 22f, panelW, 50f), "Crosshair", Ui.Font(38, true, TextAnchor.MiddleCenter), Ui.Text);
            Ui.Label(new Rect(x, y + 74f, panelW, 30f), "Pick the aim marker for keyboard and mouse", Ui.Font(17, false, TextAnchor.MiddleCenter), Ui.TextDim);

            var mouse = Ui.Mouse;
            var tint = Settings.ReticleTint(0); tint.a = 1f;
            var gx = x + 40f;
            var gy = y + 120f;
            for (var i = 0; i < Crosshairs.Ids.Length; i++)
            {
                var r = new Rect(gx + (i % XhPerRow) * (cell + gap), gy + (i / XhPerRow) * (cell + gap), cell, cell);
                if (r.Contains(mouse) && Ui.MouseMoved && _xhFocus != i) { _xhFocus = i; Sound.Move(); }
                if (r.Contains(mouse) && Ui.TakeClick()) { _xhFocus = i; _xhPick = i; Sound.Select(); }
                var picked = i == _xhPick;
                Ui.Box(r, picked ? new Color(1f, 1f, 1f, 0.2f) : Ui.Row, 12f);
                if (i == _xhFocus) Ui.Box(r, Ui.RowFocus, 12f);
                if (picked)
                {
                    // a white ring round the one picked
                    Ui.Box(new Rect(r.x - 3f, r.y - 3f, r.width + 6f, 3f), Color.white, 1.5f);
                    Ui.Box(new Rect(r.x - 3f, r.yMax, r.width + 6f, 3f), Color.white, 1.5f);
                    Ui.Box(new Rect(r.x - 3f, r.y, 3f, r.height), Color.white, 1.5f);
                    Ui.Box(new Rect(r.xMax, r.y, 3f, r.height), Color.white, 1.5f);
                }
                if (Event.current.type == EventType.Repaint) Hud.DrawCrosshair(i, r.center, cell * 0.62f, tint);
            }

            // Apply and Cancel
            const float bw = 200f, bh = 52f;
            var by = gy + rows * (cell + gap) + 18f;
            for (var k = 0; k < 2; k++)
            {
                var idx = k == 0 ? XhApply : XhCancel;
                var r = new Rect(x + panelW / 2f + (k == 0 ? -bw - 10f : 10f), by, bw, bh);
                if (r.Contains(mouse) && Ui.MouseMoved && _xhFocus != idx) { _xhFocus = idx; Sound.Move(); }
                Ui.Box(r, _xhFocus == idx ? new Color(1f, 1f, 1f, 0.92f) : Ui.Row, 12f);
                Ui.Label(r, k == 0 ? "Apply" : "Cancel", Ui.Font(20, _xhFocus == idx, TextAnchor.MiddleCenter), _xhFocus == idx ? new Color(0.08f, 0.08f, 0.09f) : Ui.Text, _xhFocus != idx);
                if (r.Contains(mouse) && Ui.TakeClick()) { CloseCrosshair(k == 0); return; }
            }
            Glyphs.Hint(new Rect(x, y + panelH - 40f, panelW, 24f), "{nav} Choose      {confirm} Pick      {back} Cancel", 14, new Color(1f, 1f, 1f, 0.45f));
        }

        /// <summary>X / Square pressed on any controller this frame.</summary>
        private static bool WestPressed()
        {
            if (LocalPlayers.Blocked) return false;
            foreach (var g in Gamepad.all) if (g.buttonWest.wasPressedThisFrame) return true;
            return false;
        }

        private static bool DeletePressed()
        {
            var kb = Keyboard.current;
            return !LocalPlayers.Blocked && kb != null && (kb.deleteKey.wasPressedThisFrame || kb.backspaceKey.wasPressedThisFrame);
        }

        /// <summary>A right click this frame (once, like Ui.TakeClick).</summary>
        private static bool TakeRightClick()
        {
            var mouse = Mouse.current;
            if (mouse == null || !mouse.rightButton.wasPressedThisFrame || _rightFrame == Time.frameCount) return false;
            _rightFrame = Time.frameCount;
            return true;
        }
        private static int _rightFrame = -1;

        /// <summary>Ctrl+V on the keyboard (not while typing).</summary>
        private static bool CtrlVPressed()
        {
            if (LocalPlayers.Blocked || Typing) return false;
            var kb = Keyboard.current;
            return kb != null && kb.vKey.wasPressedThisFrame && (kb.leftCtrlKey.isPressed || kb.rightCtrlKey.isPressed);
        }

        /// <summary>
        /// The rink seed copied (Copy seed, or any text with the number in it: "Random Rink 48213" works): it becomes
        /// the match's random rink seed. Nothing usable copied: a "can't" sound and a note.
        /// </summary>
        private static void PasteSeed()
        {
            var text = GUIUtility.systemCopyBuffer ?? "";
            var digits = new System.Text.StringBuilder();
            foreach (var c in text) { if (char.IsDigit(c)) digits.Append(c); else if (digits.Length > 0) break; }
            int seed;
            if (digits.Length == 0 || digits.Length > 6 || !int.TryParse(digits.ToString(), out seed) || seed < 1 || seed > UltraPuck.Core.RinkGen.MaxSeed)
            {
                Sound.Deny();
                Toasts.Show("No rink seed copied (Copy seed in free play's pause menu).", 3f);
                return;
            }
            Settings.RinkSeed = seed;
            Sound.Select();
            Toasts.Show("Random rink seed " + seed + " pasted.", 3f);
        }

        /// <summary>Select / View / Share on any controller this frame (clears a binding, pastes a seed; Y swaps windows).</summary>
        private static bool SelectPressed()
        {
            if (LocalPlayers.Blocked) return false;
            foreach (var g in Gamepad.all) if (g.selectButton.wasPressedThisFrame) return true;
            return false;
        }

        /// <summary>The most rows any match settings tab has (so the panel doesn't jump about between tabs).</summary>
        private int MatchRowsMax()
        {
            var keep = _matchTab;
            var most = _rows.Count;
            for (_matchTab = 0; _matchTab < MatchTabCount; _matchTab++) { BuildRows(); most = Mathf.Max(most, _rows.Count); }
            _matchTab = keep;
            BuildRows();
            return most;
        }

        private void MatchTabs(float x, float y, float panelW)
        {
            const float tabH = 40f, gap = 10f;
            var n = MatchTabCount;
            // as wide as they can be up to 150, inside the window with a margin (five tabs don't fit at 150)
            var tabW = Mathf.Min(150f, (panelW - 60f - (n - 1) * gap) / Mathf.Max(1, n));
            var total = n * tabW + (n - 1) * gap;
            var x0 = x + panelW / 2f - total / 2f;
            var target = x0 + _matchTab * (tabW + gap);
            _tabX = _tabX < 0f ? target : Mathf.Lerp(_tabX, target, 1f - Mathf.Exp(-Time.unscaledDeltaTime * 20f));
            Ui.Box(new Rect(x0 - 6f, y - 6f, total + 12f, tabH + 12f), new Color(1f, 1f, 1f, 0.05f), 14f);
            Ui.Box(new Rect(_tabX, y, tabW, tabH), new Color(1f, 1f, 1f, 0.92f), 10f);
            for (var i = 0; i < n; i++)
            {
                var r = new Rect(x0 + i * (tabW + gap), y, tabW, tabH);
                if (r.Contains(Ui.Mouse) && Ui.TakeClick()) { if (_matchTab != i) Sound.Move(); _matchTab = i; _focus = 0; _first = 0; _focusY = -1f; }
                var on = i == _matchTab;
                Ui.Label(r, TabNames[i], Ui.Font(18, on, TextAnchor.MiddleCenter), on ? new Color(0.08f, 0.08f, 0.09f) : Ui.TextDim, !on);
            }
        }

        /// <summary>Screenshots: the match settings on tab <paramref name="tab"/> (0 General, 1 Cards, 2 Misc, 3 Players).</summary>
        public int MatchTab { get { return _matchTab; } set { _matchTab = Mathf.Max(0, value); _focus = 0; _first = 0; _focusY = -1f; } }

        /// <summary>Screenshots: Manage players, from the Players tab.</summary>
        public void ShowManagePlayers() { Current = Page.Players; _focus = 0; _first = 0; _focusY = -1f; }

        private void Tabs_(float x, float y, float panelW)
        {
            const float tabH = 40f, gap = 10f;
            var tabW = TabCount > 5 ? 112f : TabCount > 4 ? 132f : 150f; // six tabs (with Controls + Match) have to fit
            var total = TabCount * tabW + (TabCount - 1) * gap;
            var x0 = x + panelW / 2f - total / 2f;
            var target = x0 + _tab * (tabW + gap);
            _tabX = _tabX < 0f ? target : Mathf.Lerp(_tabX, target, 1f - Mathf.Exp(-Time.unscaledDeltaTime * 20f));
            Ui.Box(new Rect(x0 - 6f, y - 6f, total + 12f, tabH + 12f), new Color(1f, 1f, 1f, 0.05f), 14f);
            Ui.Box(new Rect(_tabX, y, tabW, tabH), new Color(1f, 1f, 1f, 0.92f), 10f);
            for (var i = 0; i < TabCount; i++)
            {
                var r = new Rect(x0 + i * (tabW + gap), y, tabW, tabH);
                if (r.Contains(Ui.Mouse) && !ListenBlocksClicks && Ui.TakeClick()) { if (_tab != i) Sound.Move(); _tab = i; _focus = 0; StopListening(); }
                var on = i == _tab;
                Ui.Label(r, Tabs[i], Ui.Font(18, on, TextAnchor.MiddleCenter), on ? new Color(0.08f, 0.08f, 0.09f) : Ui.TextDim, !on);
            }
        }

        private void DrawRow(Row row, Rect r, bool focused, bool pause, Vector2 mouse)
        {
            if (row.Heading)
            {
                // a section's name, bottom-left of its space, with a thin line under it
                Ui.Label(new Rect(r.x + 8f, r.y, r.width - 16f, r.height - 6f), row.Label, Ui.Font(19, true, TextAnchor.LowerLeft), Ui.TextDim);
                Ui.Box(new Rect(r.x + 8f, r.yMax - 4f, r.width - 16f, 2f), new Color(1f, 1f, 1f, 0.14f), 1f);
                return;
            }
            var enabled = row.Enabled();
            var textCol = enabled ? (focused ? Ui.Text : new Color(1f, 1f, 1f, 0.8f)) : new Color(1f, 1f, 1f, 0.3f);
            // TakeClick: once per frame, so Layout + Repaint can't double-fire a button. Not while listening for a
            // binding (or the frame it ended): that click was the binding, not a press of the row again.
            var clicked = enabled && r.Contains(mouse) && !ListenBlocksClicks && Ui.TakeClick();
            // a right click on a binding row: bind its alternative
            if (enabled && row.AltPress != null && r.Contains(mouse) && !ListenBlocksClicks && TakeRightClick()) { Sound.Select(); row.AltPress(); }
            // a right click on a stepper (a value with arrows): the one before / one less
            else if (enabled && row.Value != null && row.Step != null && row.Get01 == null && r.Contains(mouse) && !ListenBlocksClicks && TakeRightClick()) { row.Step(-1); Sound.Step(-1); }

            if (pause && row.Value != null && row.Step != null)
            {
                // (free play's bots and rink) "Bots:  3" centred, with a triangle just inside each end of the button,
                // so it's clear it changes (left half: down, right half: up)
                Ui.StepArrows(r, new Color(textCol.r, textCol.g, textCol.b, textCol.a * 0.75f));
                Ui.Label(r, row.Label + ":  " + row.Value(), Ui.Font(21, focused, TextAnchor.MiddleCenter), textCol);
                if (clicked) { var d = mouse.x < r.center.x ? -1 : 1; row.Step(d); Sound.Step(d); }
                return;
            }
            if (pause)
            {
                Ui.Label(r, row.Label + (row.Value != null ? ":  " + row.Value() : ""), Ui.Font(21, focused, TextAnchor.MiddleCenter), textCol);
                if (clicked)
                {
                    if (row.Step != null && row.Value != null) { var d = mouse.x < r.center.x ? -1 : 1; row.Step(d); Sound.Step(d); }
                    else if (row.Press != null) { PressSound(row); row.Press(); }
                }
                return;
            }

            Ui.Label(new Rect(r.x + 22f, r.y, r.width * 0.45f, r.height), row.Label, Ui.Font(19, focused), textCol);
            var right = new Rect(r.x + r.width * 0.48f, r.y, r.width * 0.52f - 22f, r.height);

            if (row.Toggle != null)
            {
                var on = row.Toggle();
                var sw = new Rect(right.xMax - 64f, r.center.y - 15f, 64f, 30f);
                Ui.Box(sw, on ? new Color(1f, 1f, 1f, enabled ? 0.9f : 0.3f) : Ui.Track, 15f);
                var knobX = on ? sw.xMax - 27f : sw.x + 3f;
                Ui.Box(new Rect(knobX, sw.y + 3f, 24f, 24f), on ? new Color(0.08f, 0.08f, 0.09f) : new Color(1f, 1f, 1f, enabled ? 0.85f : 0.3f), 12f);
                Ui.Label(new Rect(right.x, r.y, right.width - 80f, r.height), on ? "On" : "Off", Ui.Font(17, false, TextAnchor.MiddleRight), textCol);
                if (clicked) { Sound.Select(); row.Press(); }
            }
            else if (row.Get01 != null)
            {
                var v = row.Get01();
                var track = new Rect(right.x + 10f, r.center.y - 4f, right.width - 110f, 8f);
                Ui.Box(track, Ui.Track, 4f);
                Ui.Box(new Rect(track.x, track.y, Mathf.Max(8f, track.width * v), track.height), new Color(1f, 1f, 1f, enabled ? 0.9f : 0.3f), 4f);
                var knob = new Rect(track.x + track.width * v - 11f, r.center.y - 11f, 22f, 22f);
                Ui.Box(knob, enabled ? Color.white : new Color(1f, 1f, 1f, 0.35f), 11f);
                Ui.Label(new Rect(track.xMax + 14f, r.y, 90f, r.height), row.Value(), Ui.Font(17, false, TextAnchor.MiddleRight), textCol);
                // click or drag along the track
                var grab = new Rect(track.x - 12f, r.y, track.width + 24f, r.height);
                if (enabled && Ui.MouseHeld && grab.Contains(mouse) && Event.current.type == EventType.Repaint)
                {
                    var to = Mathf.Clamp01((mouse.x - track.x) / track.width);
                    row.Set01(to);
                    if (Mathf.Abs(to - v) > 0.001f) Sound.Drag(); // a tick now and then as it moves (so you hear a volume as you set it)
                }
            }
            else if (row.Text)
            {
                var box = new Rect(right.x, r.y + 8f, right.width, r.height - 16f);
                var editing = _typing && focused;
                Ui.Box(box, new Color(1f, 1f, 1f, editing ? 0.16f : 0.06f), 10f);
                var caret = editing && (Time.unscaledTime * 2f) % 2f < 1.2f ? "|" : "";
                Ui.Label(new Rect(box.x + 14f, box.y, box.width - 28f, box.height), row.Value() + caret, Ui.Font(18, focused), textCol);
                if (clicked) { Sound.Select(); row.Press(); }
            }
            else if (row.Value != null && row.Step != null)
            {
                var col = textCol;
                // the value centred between two triangles: the right one just inside the row's right end, the left
                // one as far in from where the value's half of the row starts
                var area = new Rect(right.x - Ui.ArrowInset, r.y, r.xMax - right.x + Ui.ArrowInset, r.height);
                Ui.StepArrows(area, new Color(col.r, col.g, col.b, col.a * 0.75f));
                Ui.Label(area, row.Value(), Ui.Font(18, focused, TextAnchor.MiddleCenter), col);
                if (clicked) { var d = mouse.x < area.center.x ? -1 : 1; row.Step(d); Sound.Step(d); } // (halfway between the arrows)
            }
            else if (row.Value != null)
            {
                // value + press (Controls rebinds): show the binding (as button pictures for the device in use), click to rebind
                var glyph = row.GlyphText != null ? row.GlyphText() : null;
                if (row.Picture != null) row.Picture(right);
                else if (glyph != null) Glyphs.Hint(right, glyph, 22, textCol, TextAnchor.MiddleRight, null, focused);
                else Ui.Label(right, row.Value(), Ui.Font(17, focused, TextAnchor.MiddleRight), textCol);
                if (clicked && row.Press != null) { PressSound(row); row.Press(); }
            }
            else if (clicked && row.Press != null) { PressSound(row); row.Press(); }
        }
    }
}
