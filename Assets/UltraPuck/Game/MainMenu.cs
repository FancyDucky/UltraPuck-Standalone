using System;
using System.Collections.Generic;
using UltraPuck.Core;
using UltraPuck.Core.Net;
using UnityEngine;

namespace UltraPuck.Game
{
    /// <summary>
    /// The main menu and the online screens: a big title and a column of large buttons on the left, with bots
    /// playing a live match on the rink behind. Works with any controller, the keyboard, or the mouse.
    /// <see cref="GameRunner"/> does what the buttons ask.
    /// </summary>
    internal sealed class MainMenu : MonoBehaviour
    {
        /// <summary><see cref="Title"/> is the "press any button" screen the game starts on (see <see cref="TitleScreen"/>).</summary>
        public enum Page { None, Main, Online, JoinIp, Browse, OnlineLobby, Friends, Title, Profile, Character, Replays, Saved, History, Loading, Private }

        public Page Current { get; private set; }
        public GameRunner Runner;
        public LocalPlayers Local;
        /// <summary>The online game, while there is one (set by the runner).</summary>
        public NetSession Session;
        /// <summary>A message to show (an error, or why a game ended).</summary>
        public string Message;

        private int _focus;
        private float _focusY = -1f, _openedAt;
        private string _address;
        private bool _typing;

        private sealed class Row
        {
            public string Label, Detail;
            /// <summary>A label that changes (shown instead of <see cref="Label"/>).</summary>
            public Func<string> LabelNow;
            public Action Press;
            public Action<int> Step;
            public Func<string> Value;            // a choice's current value, shown as  ‹ value ›
            public Func<string> Shown;            // a setting to look at (no arrows: only the host changes it)
            public Func<bool> Enabled = () => true;
            public bool TextField;
            /// <summary>A second line under the detail (replay lists).</summary>
            public string Detail2;
            /// <summary>Match history: this one is in the saved replays too.</summary>
            public bool Saved;
        }

        private readonly List<Row> _rows = new List<Row>();

        private void Awake()
        {
            _address = PlayerPrefs.GetString("join_address", "127.0.0.1");
        }

        public void Show(Page page)
        {
            if (page != Current) { _focus = 0; _focusY = -1f; _openedAt = Time.unscaledTime; _openedFrame = Time.frameCount; _scroll = 0; _scrollFocus = -1; }
            if ((page == Page.Saved || page == Page.History) && Current != page) LoadReplays(page == Page.History ? GameRunner.HistoryFolder : GameRunner.ReplaysFolder);
            if (page == Page.Character && Current != Page.Character) { _nextBoom = Time.unscaledTime + 0.8f; _swatches = -1; _charTab = 4; _charTabX = -1f; }
            if (Runner != null) Runner.PreviewLooks = page == Page.Character;
            if (Runner != null && (page == Page.Character) != (Current == Page.Character)) Runner.CharacterRink(page == Page.Character); // (the Hockey Rink behind it)
            if (page == Page.Title && Current != Page.Title) _titleAt = Time.unscaledTime;
            if (page == Page.Title && Current == Page.Loading) _loadedAt = Time.unscaledTime;
            if (page != Page.Main) _leftTitleAt = -100f;
            Current = page;
            _typing = page == Page.JoinIp;
        }

        // the frame the page opened on: the click that opened it mustn't also press a button on it
        private int _openedFrame = -1;
        // when the title screen appeared, and when a button was pressed on it (the change to the main menu takes a moment)
        private float _titleAt, _leftTitleAt = -100f;

        /// <summary>
        /// The title screen is up or still handing over to the menu (its animation playing): heavy loading waits for this
        /// (it made the animation stutter).
        /// </summary>
        public bool TitleBusy { get { return Current == Page.Title || Current == Page.Loading || Time.unscaledTime - _leftTitleAt < TitleScreen.LeaveTime + 0.3f; } }

        /// <summary>The loading screen at launch: how much is loaded (0..1).</summary>
        public float LoadProgress;
        /// <summary>The loading bar is drawn full (it eases after <see cref="LoadProgress"/>).</summary>
        public bool LoadBarFull { get { return _barShown >= 0.999f; } }
        private float _loadedAt = -100f, _barShown;
        private static Texture2D _barGradient;

        /// <summary>The loading bar's colour <paramref name="x"/> of the way along it (0 red, 1 blue).</summary>
        private static Color BarColour(float x) { return Color.Lerp(Palette.Colours[0], Palette.Colours[1], Mathf.SmoothStep(0f, 1f, x)); }
        /// <summary>Seconds the loading screen takes to fade into the title screen.</summary>
        private const float LoadFade = 0.4f;

        /// <summary>
        /// The loading screen at launch, before the title: the game's backdrop, "Loading" and a bar that fills as the card
        /// pictures and rink pictures load (<see cref="GameRunner"/> does the loading and then shows the title).
        /// </summary>
        private void LoadingScreen(float alpha)
        {
            if (Event.current.type != EventType.Repaint || alpha <= 0f) return;
            float w = Ui.W, h = Ui.H;
            var bg = Palette.Background; bg.a = alpha;
            Ui.Box(new Rect(0f, 0f, w, h), bg, 0f);
            // the bar eases after the real progress, so it fills smoothly however the loading goes
            if (Current == Page.Loading) _barShown = Mathf.MoveTowards(_barShown, LoadProgress, Time.unscaledDeltaTime * 2.5f);
            const float bw = 360f, bh = 6f;
            var bar = new Rect(w / 2f - bw / 2f, h * 0.55f, bw, bh);
            Ui.Label(new Rect(bar.x, bar.y - 52f, bw, 36f), "Loading", Ui.Font(24, true, TextAnchor.MiddleCenter), new Color(1f, 1f, 1f, 0.8f * alpha));
            Ui.Box(bar, new Color(1f, 1f, 1f, 0.12f * alpha), bh / 2f);
            var fill = Mathf.Clamp01(_barShown) * bw;
            if (fill > 1f)
            {
                // red fading into blue along the whole bar (the title screen's beams): the filled part shows the bar's
                // gradient up to where it has got, with a round end there
                if (_barGradient == null)
                {
                    const int n = 256;
                    _barGradient = new Texture2D(n, 1, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.DontSave };
                    var px = new Color[n];
                    for (var i = 0; i < n; i++) px[i] = BarColour(i / (n - 1f));
                    _barGradient.SetPixels(px);
                    _barGradient.Apply();
                }
                var cap = Mathf.Min(fill, bh);
                var body = fill - cap / 2f;
                if (body > 0.5f)
                {
                    GUI.BeginGroup(new Rect(bar.x, bar.y, body, bh));
                    GUI.DrawTexture(new Rect(0f, 0f, bw, bh), _barGradient, ScaleMode.StretchToFill, true, 0f, new Color(1f, 1f, 1f, alpha), 0f, bh / 2f);
                    GUI.EndGroup();
                }
                var end = BarColour(Mathf.Clamp01((fill - cap / 2f) / bw)); end.a = alpha;
                Ui.Disc(new Rect(bar.x + fill - cap, bar.y + (bh - cap) / 2f, cap, cap), end);
            }
            Ui.Label(new Rect(w - 220f, h - 36f, 200f, 24f), "v" + Updater.Current, Ui.Font(14, false, TextAnchor.MiddleRight), new Color(1f, 1f, 1f, 0.35f * alpha));
        }

        /// <summary>Screenshots: buttons don't leave the title screen (someone using the PC mustn't spoil the picture).</summary>
        public bool TitleStays;

        /// <summary>A button was pressed on the title screen: on to the main menu.</summary>
        public void LeaveTitle()
        {
            if (Current != Page.Title) return;
            Sound.Select();
            Show(Page.Main);
            _leftTitleAt = Time.unscaledTime;
            _titleMouseHeld = true;
        }

        // the click (or key) that left the title screen: the menu's buttons take no mouse until it has been let go and
        // the menu has finished sliding in
        private bool _titleMouseHeld;

        /// <summary>The main menu is still arriving from the title screen (or the button that left it is still down).</summary>
        private bool MouseLocked()
        {
            if (Current != Page.Main) return false;
            var m = UnityEngine.InputSystem.Mouse.current;
            if (_titleMouseHeld && (m == null || (!m.leftButton.isPressed && !m.rightButton.isPressed))) _titleMouseHeld = false;
            return _titleMouseHeld || Time.unscaledTime - _leftTitleAt < TitleScreen.LeaveTime;
        }

        /// <summary>The lobby's own controls (joining, switching team) are on hold: the invite page is on top.</summary>
        public bool LobbyBusy { get { return Current == Page.Friends; } }

        /// <summary>Open or close the lobby's match settings (for the screenshots).</summary>
        public void ShowOptions(bool open) { if (open) Runner.OpenMatchSettings(); else Runner.CloseMenus(); }

        /// <summary>The online lobby's invite page: your Steam friends who are online (Triangle / Y, or I).</summary>
        public void InviteFriends()
        {
            if (!SteamNet.InLobby) { Sound.Deny(); Toasts.Show("Inviting friends needs a game hosted on Steam.", 3f); return; }
            Sound.Select();
            _friends = SteamNet.OnlineFriends();
            _friendsAt = Time.unscaledTime;
            Show(Page.Friends);
        }

        // ------------------------------------------------------------------ the rows on each page

        private void BuildRows()
        {
            _rows.Clear();
            switch (Current)
            {
                case Page.Main:
                    _rows.Add(new Row { Label = "Local match", Detail = "Everyone on this PC", Press = () => Runner.GoLocalLobby() });
                    _rows.Add(new Row { Label = "Online match", Detail = "Play with people on other PCs", Press = () => Show(Page.Online) });
                    _rows.Add(new Row { Label = "Free play", Detail = "Practice, bots optional", Press = () => Runner.StartFreePlayFrom(_lastDevice) });
                    _rows.Add(new Row { Label = "Profile", Detail = "Your character's look, and your saved replays", Press = () => Show(Page.Profile) });
                    if (GameRunner.RinkMakerOn) _rows.Add(new Row { Label = "Custom rinks", Detail = "Make your own rinks", Press = () => Runner.OpenCustomRinks() });
                    _rows.Add(new Row { Label = "Cards", Detail = "Every card, and which get picked most online", Press = () => Runner.OpenCards() });
                    _rows.Add(new Row { Label = "Settings", Press = () => Runner.OpenSettings() });
                    _rows.Add(new Row { Label = "Quit", Press = Application.Quit });
                    break;
                case Page.Profile:
                    _rows.Add(new Row { Label = "Edit character", Detail = "Body, dash trail, goal explosion, banner and title", Press = () => Show(Page.Character) });
                    _rows.Add(new Row { Label = "Replays", Detail = "Watch saved matches, and make clips", Press = () => Show(Page.Replays) });
                    _rows.Add(new Row { Label = "Back", Press = () => Show(Page.Main) });
                    break;
                case Page.Character:
                    // tabs (L1 / R1, Q / E): Player, Dash Trail, Goal Animation, Goal Banner (Colors put aside)
                    switch (_charTab)
                    {
                        case 0:
                            _rows.Add(Cycle("Dash trail", Cosmetics.DashNames, () => Cosmetics.MyDash, v => Cosmetics.MyDash = v));
                            break;
                        case 1:
                            var boom = Cycle("Goal explosion", Cosmetics.BoomNames, () => Cosmetics.MyBoom, v => { Cosmetics.MyBoom = v; Runner.PreviewBoom(); _nextBoom = Time.unscaledTime + 3.5f; });
                            boom.Press = () => { Runner.PreviewBoom(); _nextBoom = Time.unscaledTime + 3.5f; };
                            _rows.Add(boom);
                            break;
                        case 4:
                            _rows.Add(Cycle("Body", Cosmetics.BodyNames, () => Cosmetics.MyBody, v => Cosmetics.MyBody = v));
                            _rows.Add(Cycle("Wedge", Cosmetics.WedgeNames, () => Cosmetics.MyWedge, v => Cosmetics.MyWedge = v));
                            break;
                        case 2:
                            _rows.Add(new Row { Label = "Blue team", Detail = "Your colour on the blue team", Press = () => OpenSwatches(0) });
                            _rows.Add(new Row { Label = "Red team", Detail = "Your colour on the red team", Press = () => OpenSwatches(1) });
                            break;
                        default:
                            _rows.Add(Cycle("Banner", Cosmetics.BannerNames, () => Cosmetics.MyBanner, v => Cosmetics.MyBanner = v));
                            _rows.Add(new Row { Label = "Banner colour", Detail = "Pick from the colours", Press = () => OpenSwatches(3) });
                            _rows.Add(Cycle("Title", Cosmetics.TitleChoices, () => Cosmetics.MyTitle, v => Cosmetics.MyTitle = v));
                            break;
                    }
                    _rows.Add(new Row { Label = "Back", Press = () => Show(Page.Profile) });
                    break;
                case Page.Replays:
                    _rows.Add(new Row { Label = "Saved replays", Detail = "Matches you've saved", Press = () => Show(Page.Saved) });
                    _rows.Add(new Row { Label = "Match history", Detail = "Your last " + GameRunner.HistoryKept + " matches, saved or not", Press = () => Show(Page.History) });
                    _rows.Add(new Row { Label = "Open the clips folder", Detail = "Videos > Ultra Puck", Press = () => GameRunner.OpenFolder(GameRunner.ClipsFolder) });
                    _rows.Add(new Row { Label = "Back", Press = () => Show(Page.Profile) });
                    break;
                case Page.Saved:
                case Page.History:
                    foreach (var rp in _replays)
                    {
                        var path = rp.Key;
                        var info = rp.Value;
                        _rows.Add(new Row
                        {
                            Label = info == null ? System.IO.Path.GetFileNameWithoutExtension(path) : ReplayTitle(info),
                            Detail = info == null ? "Can't be read" : ReplayWhen(info),
                            Detail2 = info == null ? null : ReplayWho(info),
                            Saved = Current == Page.History && SavedAlready(path),
                            Press = () => Runner.OpenReplay(path),
                            Enabled = () => info != null,
                        });
                    }
                    _rows.Add(new Row { Label = "Back", Press = () => Show(Page.Replays) });
                    break;
                case Page.Online:
                    // (Competitive and Casual aren't made yet: greyed out, and the cursor passes over them)
                    _rows.Add(new Row { Label = "Competitive match", Detail = "Coming soon", Enabled = () => false });
                    _rows.Add(new Row { Label = "Casual match", Detail = "Coming soon", Enabled = () => false });
                    _rows.Add(new Row { Label = "Private match", Detail = "Host a game for friends, or join one", Press = () => Show(Page.Private) });
                    _rows.Add(new Row { Label = "Back", Press = () => Show(Page.Main) });
                    break;
                case Page.Private:
                    if (!GamePaths.Android) _rows.Add(new Row { Label = "Host Steam match", Detail = "Friends join through Steam, no setup", Press = () => Runner.HostSteam(), Enabled = () => SteamNet.Ready });
                    if (!GamePaths.Android) _rows.Add(new Row { Label = "Join Steam match", Detail = "Open games on Steam", Press = () => { Show(Page.Browse); SteamNet.Search(); }, Enabled = () => SteamNet.Ready });
                    _rows.Add(new Row { Label = "Host by IP", Detail = "Same PC, home network, or Tailscale / ZeroTier", Press = () => Runner.HostIp() });
                    _rows.Add(new Row { Label = "Join by IP", Press = () => Show(Page.JoinIp) });
                    _rows.Add(new Row { Label = "Back", Press = () => Show(Page.Online) });
                    break;
                case Page.JoinIp:
                    _rows.Add(new Row { Label = "Address", TextField = true });
                    _rows.Add(new Row { Label = "Join", Press = () => { PlayerPrefs.SetString("join_address", _address); Runner.JoinIp(_address); } });
                    _rows.Add(new Row { Label = "Join this PC (127.0.0.1)", Detail = "Two copies of the game on one PC", Press = () => Runner.JoinIp("127.0.0.1") });
                    _rows.Add(new Row { Label = "Back", Press = () => Show(Page.Private) });
                    break;
                case Page.Browse:
                    foreach (var l in SteamNet.Found)
                    {
                        var id = l.Id;
                        var listing = l;
                        _rows.Add(new Row
                        {
                            Label = l.Name,
                            Detail = l.SameVersion ? l.Players + " / " + NetSession.MaxPlayers + " players" + (l.Playing ? ", match on" : "") + (l.Friend ? " (friend)" : "") : "Different version: you both need the latest update",
                            Press = () => Runner.JoinSteam(id),
                            Enabled = () => listing.SameVersion,
                        });
                    }
                    _rows.Add(new Row { Label = SteamNet.Searching ? "Searching..." : "Refresh", Press = SteamNet.Search, Enabled = () => !SteamNet.Searching });
                    _rows.Add(new Row { Label = "Back", Press = () => Show(Page.Private) });
                    break;
                case Page.Friends:
                    if (Time.unscaledTime - _friendsAt > 3f) { _friends = SteamNet.OnlineFriends(); _friendsAt = Time.unscaledTime; }
                    foreach (var f in _friends)
                    {
                        var friend = f;
                        var sent = _invited.Contains(friend.Id.m_SteamID);
                        _rows.Add(new Row
                        {
                            Label = friend.Name,
                            Detail = sent ? "Invited" : friend.Playing ? "In Ultra Puck" : "Online",
                            Press = () => { if (SteamNet.InviteFriend(friend.Id)) _invited.Add(friend.Id.m_SteamID); },
                        });
                    }
                    if (SteamNet.OverlayWorks) _rows.Add(new Row { Label = "Open the Steam overlay", Press = SteamNet.Invite });
                    _rows.Add(new Row { Label = "Back", Press = () => Show(Page.OnlineLobby) });
                    break;
            }
        }

        /// <summary>A setting to look at (the host's, on someone else's PC): its value, nothing to change.</summary>
        private static Row Shown(string label, Func<string> value) { return new Row { Label = label, Shown = value }; }

        /// <summary>A row that steps through a few named values (left / right, or press for the next).</summary>
        private static Row Cycle(string label, string[] names, Func<int> get, Action<int> set)
        {
            Action<int> step = d => set((get() + d + names.Length) % names.Length);
            return new Row { Label = label, Value = () => names[Mathf.Clamp(get(), 0, names.Length - 1)], Step = step, Press = () => step(1) };
        }

        private UnityEngine.InputSystem.InputDevice _lastDevice;
        private List<SteamNet.Friend> _friends = new List<SteamNet.Friend>();
        private float _friendsAt;
        private int _scroll;
        // the focus the scroll last followed: the list only jumps to the focus when it moves (the wheel scrolls freely)
        private int _scrollFocus = -1;
        private float _scrollY;
        private readonly HashSet<ulong> _invited = new HashSet<ulong>();

        // ------------------------------------------------------------------ input

        public void Tick()
        {
            if (Current == Page.None || Current == Page.Loading) return;
            if (Current == Page.Title)
            {
                // anything at all: a key, a mouse button, any button on any controller
                var pressed = LocalPlayers.AnyButton();
                if (pressed != null && Time.unscaledTime - _titleAt > 0.5f)
                {
                    Debug.Log("Ultra Puck: title screen: a button on " + pressed.displayName + (TitleStays ? " (ignored: taking screenshots)" : ""));
                    if (TitleStays) return;
                    if (!(pressed is UnityEngine.InputSystem.Mouse)) _lastDevice = pressed; // free play starts on the device last used
                    LeaveTitle();
                }
                return;
            }
            if (Current == Page.OnlineLobby)
            {
                // the lobby itself: joining and teams are the players' own controls; Select / Tab opens the match settings
                if (Local.SettingsPressed()) { Sound.Select(); Runner.OpenMatchSettings(); }
                return;
            }
            BuildRows();
            var m = Local.Menu();
            if (m.Device != null) _lastDevice = m.Device;
            if (_typing)
            {
                // typing an address: the keyboard is for text, so only Enter, Escape, Tab and the arrows do anything
                var kb = UnityEngine.InputSystem.Keyboard.current;
                if (kb != null && (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame)) { _typing = false; _focus = 1; Sound.Select(); _rows[1].Press(); return; }
                if (kb != null && (kb.escapeKey.wasPressedThisFrame)) { Sound.Back(); Show(Page.Private); return; }
                if (kb != null && (kb.downArrowKey.wasPressedThisFrame || kb.tabKey.wasPressedThisFrame)) { _typing = false; _focus = 1; Sound.Move(); }
                return;
            }
            if (Current == Page.Character && _swatches >= 0) { SwatchTick(m); return; }
            if (Current == Page.Character && m.Tab != 0)
            {
                _charTab = CharTabs[(CharTabSlot(_charTab) + m.Tab + CharTabs.Length) % CharTabs.Length];
                _focus = 0; _focusY = -1f; _openedAt = Time.unscaledTime;
                if (_charTab == 1) _nextBoom = Time.unscaledTime + 0.3f;
                Sound.Move();
                return;
            }
            if (m.Back)
            {
                if (Current != Page.Main) Sound.Back(); // the first page has nowhere to go back to
                if (Current == Page.Online || Current == Page.Profile) Show(Page.Main);
                else if (Current == Page.Character || Current == Page.Replays) Show(Page.Profile);
                else if (Current == Page.Saved || Current == Page.History) Show(Page.Replays);
                else if (Current == Page.Private) Show(Page.Online);
                else if (Current == Page.JoinIp || Current == Page.Browse) Show(Page.Private);
                else if (Current == Page.Friends) Show(Page.OnlineLobby);
                return;
            }
            if (_rows.Count == 0) return;
            if (Runner != null) Runner.PreviewDash = Current == Page.Character && _charTab == 0;
            if (Runner != null) Runner.PreviewColours = Current == Page.Character && _charTab == 2 ? PreviewTeam() : Current == Page.Character && _charTab == 4 ? BodyPreviewTeam() : -1;
            if (Current == Page.Character && _charTab == 1 && Time.unscaledTime >= _nextBoom) { Runner.PreviewBoom(); _nextBoom = Time.unscaledTime + 3.5f; }
            if (Current == Page.Character && _charTab == 4 && OtherTeamPressed()) { _bodyTeam = 1 - _bodyTeam; Sound.Move(); }
            if (Current == Page.Saved && DeletePressed()) DeleteReplay(_focus);
            if (Current == Page.History && (DeletePressed() || (UnityEngine.InputSystem.Keyboard.current != null && UnityEngine.InputSystem.Keyboard.current.rKey.wasPressedThisFrame))) SaveHistory(_focus);
            if (m.Y != 0)
            {
                var was = _focus;
                for (var k = 0; k < _rows.Count; k++)
                {
                    _focus = (_focus - m.Y + _rows.Count) % _rows.Count;
                    if (_rows[_focus].Enabled()) break;
                }
                if (_focus != was) Sound.Move();
            }
            _focus = Mathf.Clamp(_focus, 0, _rows.Count - 1);
            SkipGreyed();
            var row = _rows[_focus];
            if (!row.Enabled()) return;
            if (row.TextField && m.Confirm) { Sound.Select(); _typing = true; return; }
            if (m.X != 0 && row.Step != null) { row.Step(m.X); Sound.Step(m.X); }
            else if (m.Confirm && row.Press != null) { PressSound(row); row.Press(); }
        }

        /// <summary>The focus is on a greyed-out row (e.g. the first one on the page): on to the next one that works.</summary>
        private void SkipGreyed()
        {
            if (_rows.Count == 0 || _rows[_focus].Enabled()) return;
            for (var k = 1; k < _rows.Count; k++)
            {
                var i = (_focus + k) % _rows.Count;
                if (_rows[i].Enabled()) { _focus = i; return; }
            }
        }

        /// <summary>The sound for pressing a row: going back or leaving sounds different from choosing.</summary>
        private static void PressSound(Row row) { if (row.Label == "Back") Sound.Back(); else Sound.Select(); }

        // ------------------------------------------------------------------ drawing

        private void OnGUI()
        {
            if (Current == Page.None || CardScreen.GridUp) return;
            GUI.depth = 2;
            Ui.Begin();
            BuildRows();
            var t = Time.unscaledTime - _openedAt;
            if (Current == Page.Loading) { LoadingScreen(1f); return; }
            if (Current == Page.Title)
            {
                TitleScreen.Draw(Time.unscaledTime - _titleAt, 0f);
                LoadingScreen(1f - (Time.unscaledTime - _loadedAt) / LoadFade); // (fading out, just after the loading screen)
                return;
            }

            // the main page shows the live match behind; the other pages a plain backdrop (it's too busy there)
            if (Current != Page.Main && Current != Page.Character) Ui.Box(new Rect(0f, 0f, Ui.W, Ui.H), Palette.Background, 0f);
            if (Current == Page.OnlineLobby) { Ui.Flat = true; Glyphs.Backed = true; try { Lobby(t); } finally { Ui.Flat = false; Glyphs.Backed = false; } return; }
            // straight from the title screen: the panel slides in from the left while the name flies up to its place
            var leave = (Time.unscaledTime - _leftTitleAt) / TitleScreen.LeaveTime;
            var arriving = Current == Page.Main && leave < 1f;
            var slide = arriving ? (1f - Ui.EaseOut(leave)) * -740f : 0f;
            Ui.Box(new Rect(slide, 0f, 620f, Ui.H), new Color(0f, 0f, 0f, 0.62f), 0f);

            var x = TitleScreen.MenuX;
            if (!arriving) TitleScreen.Logo(x, TitleScreen.MenuY, 1f, 1f);
            Ui.Label(new Rect(x + 4f, 150f, 600f, 30f), Subtitle(), Ui.Font(18), Ui.TextDim);

            if (Current == Page.Character && _charTab == 3) CharacterPreview(t);
            if (Current == Page.Character) CharacterTabs(x, 196f, 460f);
            if (Runner != null) Runner.PreviewColours = Current == Page.Character && _charTab == 2 ? PreviewTeam() : Current == Page.Character && _charTab == 4 ? BodyPreviewTeam() : -1;
            // the main page's choices sit right under the title (the other pages have a line of subtitle there)
            var lists = Current == Page.Saved || Current == Page.History;
            if (Current == Page.Character && _swatches >= 0) SwatchGrid(x, 252f, 460f);
            else if (Current == Page.Character) Rows(x, 252f, 460f, 64f, 10f, 26, t, float.MaxValue);
            else if (lists) Rows(x, 200f, 490f, 92f, 10f, 24, t, Ui.H - 130f);
            else Rows(x, Current == Page.Main ? 160f : 220f, 460f, 64f, 10f, 26, t, Current == Page.Friends ? Ui.H - 130f : float.MaxValue);

            var status = Status();
            if (!string.IsNullOrEmpty(status)) Ui.Label(new Rect(x, Ui.H - 120f, 540f, 80f), status, WrapStyle(), new Color(1f, 1f, 1f, 0.65f));
            if (!string.IsNullOrEmpty(Message))
            {
                Ui.Box(new Rect(x - 10f, Ui.H - 200f, 540f, 70f), new Color(0.55f, 0.15f, 0.15f, 0.85f), 12f);
                Ui.Label(new Rect(x + 6f, Ui.H - 198f, 510f, 66f), Message, WrapStyle(), Color.white);
            }

            Glyphs.Hint(new Rect(x, Ui.H - 38f, 900f, 28f), Hint(), 15, new Color(1f, 1f, 1f, 0.55f), TextAnchor.MiddleLeft);
            Ui.Label(new Rect(Ui.W - 220f, Ui.H - 36f, 200f, 24f), "v" + Updater.Current, Ui.Font(14, false, TextAnchor.MiddleRight), new Color(1f, 1f, 1f, 0.35f));
            // the title screen on its way out, over the top
            if (arriving) TitleScreen.Draw(Time.unscaledTime - _titleAt, leave);
        }

        /// <summary>
        /// The online lobby: the same players screen as on this PC (the two teams either side of the rink). Players
        /// join, pick a team and ready up with their own controls; readied, the host's people work on the bots. The
        /// match settings are a window over it (Select / Tab), and Triangle / Y invites friends.
        /// </summary>
        private void Lobby(float t)
        {
            float w = Ui.W, h = Ui.H;
            var s = Session;
            var appear = Ui.EaseOut(t / 0.3f);
            PlayScreens.VersusBackdrop(w, h, appear);
            PlayScreens.Title(w, "ONLINE MATCH", Subtitle(), appear);
            PlayScreens.BackHint(Local.NobodyLeaving, appear, !Runner.MenusOpen);
            if (SteamNet.InLobby && PlayScreens.HintButton(new Rect(w - 448f, 22f, 420f, 30f), "{invite} Invite friends", 17, appear, TextAnchor.MiddleRight, !Runner.MenusOpen)) InviteFriends();

            var tiles = new List<PlayScreens.Tile>();
            var host = s != null && s.IsHost;
            if (s != null)
            {
                var bot = 0;
                foreach (var seat in s.Seats)
                {
                    var mine = !seat.Bot && seat.Peer == s.MyPeer;
                    var device = mine && seat.Local >= 0 && seat.Local < Local.Slots.Count ? Local.Slots[seat.Local].Device : null;
                    var index = seat.Bot ? bot++ : -1;
                    tiles.Add(new PlayScreens.Tile
                    {
                        Team = (seat.Colour & 7) == 1 ? 1 : 0, Symbol = seat.Symbol, Name = string.IsNullOrEmpty(seat.Name) ? (seat.Bot ? "Bot" : "Player") : seat.Name,
                        Tag = seat.Bot ? "Bot" : mine ? (seat.Peer == 0 ? "You  ·  host" : "You") : seat.Peer == 0 ? "Host" : "Online",
                        Mine = mine, Ready = seat.Bot || seat.Ready, Bot = seat.Bot, Device = device, BotIndex = index,
                        Place = seat.Bot && Local.Bots != null ? Local.Bots.PlaceOf(index) : 0,
                    });
                }
            }
            var canJoin = s != null && s.Current != NetSession.Stage.Connecting && Local.Slots.Count < LocalPlayers.MaxPlayers;
            var live = !Runner.MenusOpen;
            var click = PlayScreens.TeamsView(w, 150f, h - 128f, tiles, canJoin, appear,
                host && Local.FirstReady && Local.Bots != null, live && host && Local.Bots != null, c => PlayScreens.LobbyCentre(c, Runner, tiles, appear));
            if (host) PlayScreens.BotClicks(Local, click);

            // what happens next: start (host), or waiting; and the match settings
            var fy = h - 100f;
            if (host)
            {
                var ready = s.Seats.Count >= 2 && !s.TooManyTeams && s.AllReady;
                var text = ready ? "{start} Start match" : s.Seats.Count < 2 ? "Need 2 players to start" : !s.AllReady ? "Waiting for everyone to ready up" : "Only two teams";
                if (PlayScreens.Chip(new Rect(w / 2f + 10f, fy, 280f, 46f), text, ready, true, live) && ready) { Sound.Select(); Runner.StartOnlineMatch(); }
            }
            else Ui.Label(new Rect(w / 2f + 20f, fy, 290f, 46f), "Waiting for the host to start", Ui.Font(17, false, TextAnchor.MiddleLeft), new Color(1f, 1f, 1f, 0.55f));
            if (PlayScreens.Chip(new Rect(w / 2f - 290f, fy, 280f, 46f), "{settings} Settings", true, false, live)) { Sound.Select(); Runner.OpenMatchSettings(); }

            if (!string.IsNullOrEmpty(Message))
            {
                Ui.Box(new Rect(w / 2f - 300f, fy - 84f, 600f, 70f), new Color(0.55f, 0.15f, 0.15f, 0.92f), 12f);
                Ui.Label(new Rect(w / 2f - 286f, fy - 82f, 572f, 66f), Message, WrapStyle(), Color.white);
            }
        }

        /// <summary>The page's buttons, in a column at (<paramref name="x"/>, <paramref name="top"/>).</summary>
        private void Rows(float x, float top, float w, float rowH, float gap, int font, float t, float bottom = float.MaxValue)
        {
            // straight from the title screen: the mouse does nothing until the menu is in place
            var mouse = MouseLocked() ? new Vector2(-10000f, -10000f) : Ui.Mouse;
            // more rows than fit (a long friends list): scroll so the highlighted one is in view
            var fit = bottom >= float.MaxValue ? _rows.Count : Mathf.Max(1, Mathf.FloorToInt((bottom - top + gap) / (rowH + gap)));
            if (_rows.Count <= fit) _scroll = 0;
            else
            {
                if (_focus != _scrollFocus)
                {
                    if (_focus < _scroll) _scroll = _focus;
                    if (_focus >= _scroll + fit) _scroll = _focus - fit + 1;
                    _scrollFocus = _focus;
                }
                // the mouse wheel scrolls the list (the focus stays where it is)
                if (Event.current.type == EventType.ScrollWheel)
                {
                    _scroll += Event.current.delta.y > 0 ? 1 : -1;
                    Event.current.Use();
                }
                _scroll = Mathf.Clamp(_scroll, 0, _rows.Count - fit);
            }
            _scrollY = Mathf.Lerp(_scrollY, _scroll, 1f - Mathf.Exp(-Time.unscaledDeltaTime * 18f));
            if (Mathf.Abs(_scrollY - _scroll) < 0.01f) _scrollY = _scroll;
            top -= _scrollY * (rowH + gap);
            if (_rows.Count > fit)
            {
                // a scrollbar down the right
                var trackH = fit * (rowH + gap) - gap;
                var trackTop = top + _scrollY * (rowH + gap);
                Ui.Box(new Rect(x + w + 12f, trackTop, 6f, trackH), new Color(1f, 1f, 1f, 0.1f), 3f);
                var thumbH = trackH * fit / _rows.Count;
                Ui.Box(new Rect(x + w + 12f, trackTop + (trackH - thumbH) * _scrollY / (_rows.Count - fit), 6f, thumbH), new Color(1f, 1f, 1f, 0.5f), 3f);
            }
            for (var i = 0; i < _rows.Count; i++)
            {
                if (_rows.Count > fit && (i < _scroll || i >= _scroll + fit)) continue;
                var r = new Rect(x, top + i * (rowH + gap), w, rowH);
                if (r.Contains(mouse) && (Ui.MouseMoved || Ui.Clicked) && _rows[i].Enabled()) { if (_focus != i && Ui.MouseMoved) Sound.Move(); _focus = i; if (!_rows[i].TextField) _typing = false; }
            }
            _focus = Mathf.Clamp(_focus, 0, Mathf.Max(0, _rows.Count - 1));
            var target = top + _focus * (rowH + gap);
            _focusY = _focusY < 0f ? target : Mathf.Lerp(_focusY, target, 1f - Mathf.Exp(-Time.unscaledDeltaTime * 22f));
            if (_rows.Count > 0)
            {
                Ui.Box(new Rect(x, _focusY, w, rowH), new Color(1f, 1f, 1f, 0.12f), 12f);
            }

            for (var i = 0; i < _rows.Count; i++)
            {
                if (_rows.Count > fit && (i < Mathf.FloorToInt(_scrollY) || i > Mathf.CeilToInt(_scrollY) + fit - 1)) continue;
                var row = _rows[i];
                // rows slide in one after another when a page opens
                var appear = Ui.EaseOut((t - i * 0.04f) / 0.3f);
                var r = new Rect(x + (1f - appear) * -40f, top + i * (rowH + gap), w, rowH);
                var on = row.Enabled();
                var col = on ? (i == _focus ? Color.white : new Color(1f, 1f, 1f, 0.82f)) : new Color(1f, 1f, 1f, 0.3f);
                col.a *= appear;
                if (row.TextField) { AddressField(r, i == _focus); continue; }
                var label = row.LabelNow != null ? row.LabelNow() : row.Label;
                if (row.Value != null)
                {
                    // a stepper: the value centred in the row's right half, between triangles just inside its ends
                    var half = StepperArea(r);
                    Ui.StepArrows(half, new Color(col.r, col.g, col.b, col.a * 0.75f));
                    Ui.Label(half, row.Value(), Ui.Font(font, i == _focus, TextAnchor.MiddleCenter), col);
                }
                else if (row.Shown != null) { label += ":   " + row.Shown(); col.a *= 0.8f; }
                var detail = row.Detail != null && rowH >= 60f;
                var pad = rowH >= 60f ? 26f : 16f;
                Ui.Label(new Rect(r.x + pad, r.y + (detail ? 6f : 0f), r.width - pad - 10f, detail ? 36f : r.height), label, Ui.Font(font, i == _focus), col);
                if (detail) Ui.Label(new Rect(r.x + pad + 1f, r.y + 36f, r.width - 40f, 22f), row.Detail, Ui.Font(14), new Color(1f, 1f, 1f, 0.5f * appear));
                if (row.Detail2 != null && rowH >= 84f) Ui.Label(new Rect(r.x + pad + 1f, r.y + 60f, r.width - 40f, 22f), row.Detail2, Ui.Font(14), new Color(1f, 1f, 1f, 0.72f * appear));
                if (row.Saved) Ui.Label(new Rect(r.x, r.y + 8f, r.width - 16f, 26f), "Saved", Ui.Font(13, true, TextAnchor.MiddleRight), new Color(1f, 0.85f, 0.3f, 0.85f * appear));
                // a right click on a stepper: the one before
                if (on && row.Step != null && r.Contains(mouse) && Time.frameCount != _openedFrame && PlayScreens.TakeRightClick()) { row.Step(-1); Sound.Step(-1); }
                if (on && r.Contains(mouse) && Time.frameCount != _openedFrame && Ui.TakeClick())
                {
                    // the halfway point between the two arrows (the middle of the value's half of the row) decides
                    if (row.Step != null) { var d = mouse.x < StepperArea(r).center.x ? -1 : 1; row.Step(d); Sound.Step(d); }
                    else if (row.Press != null) { PressSound(row); row.Press(); }
                }
            }
        }

        /// <summary>A stepper row's value and its two arrows: the right part of the row.</summary>
        private static Rect StepperArea(Rect r) { return new Rect(r.x + r.width * 0.45f, r.y, r.width * 0.55f, r.height); }

        private GUIStyle _wrap;
        private GUIStyle WrapStyle()
        {
            if (_wrap == null) { _wrap = new GUIStyle(Ui.Font(16)) { wordWrap = true, alignment = TextAnchor.MiddleLeft }; }
            return _wrap;
        }

        private void AddressField(Rect r, bool focused)
        {
            Ui.Box(r, new Color(1f, 1f, 1f, _typing ? 0.16f : 0.06f), 12f);
            Ui.Label(new Rect(r.x + 26f, r.y, 140f, r.height), "Address", Ui.Font(20, focused), Ui.TextDim);
            GUI.SetNextControlName("address");
            var style = new GUIStyle(Ui.Font(24)) { normal = { textColor = Color.white } };
            style.focused.textColor = Color.white;
            _address = GUI.TextField(new Rect(r.x + 150f, r.y + 14f, r.width - 170f, r.height - 28f), _address ?? "", 64, style);
            if (_typing) GUI.FocusControl("address");
            else if (GUI.GetNameOfFocusedControl() == "address") GUI.FocusControl(null);
            if (r.Contains(Ui.Mouse) && Ui.TakeClick()) _typing = true;
        }

        // ------------------------------------------------------------------ Profile

        private float _nextBoom;

        /// <summary>Screenshot runs: put the highlight on this row.</summary>
        public void FocusRow(int row) { _focus = Mathf.Clamp(row, 0, Mathf.Max(0, _rows.Count - 1)); }
        private readonly List<KeyValuePair<string, MatchReplay>> _replays = new List<KeyValuePair<string, MatchReplay>>();
        private int _confirmDelete = -1;
        private float _confirmAt;

        private void LoadReplays(string folder)
        {
            _replays.Clear();
            _confirmDelete = -1;
            foreach (var path in GameRunner.ReplayFiles(folder))
            {
                MatchReplay info = null;
                try { info = MatchReplay.LoadInfo(path); }
                catch (Exception e) { Debug.LogWarning("Ultra Puck: replay " + path + ": " + e.Message); }
                _replays.Add(new KeyValuePair<string, MatchReplay>(path, info));
            }
        }

        /// <summary>The rink and the score, e.g. "Hockey Rink     Red 3 : 1 Blue".</summary>
        private static string ReplayTitle(MatchReplay r)
        {
            return r.MapName + "      " + TeamName(r.Colour0) + "  " + r.Score0 + " : " + r.Score1 + "  " + TeamName(r.Colour1);
        }

        private static string TeamName(int colour) { return Palette.ColourNames[Mathf.Clamp(colour, 0, Palette.ColourNames.Length - 1)]; }

        /// <summary>When it was played and how long it went on.</summary>
        private static string ReplayWhen(MatchReplay r)
        {
            var s = Mathf.RoundToInt(r.Seconds);
            return r.When.ToString("ddd d MMM, HH:mm") + "      " + (s / 60) + ":" + (s % 60).ToString("00") + " long";
        }

        /// <summary>Who played, by team ("Red: Ann, Bot   Blue: Cy, 2 bots").</summary>
        private static string ReplayWho(MatchReplay r)
        {
            if (r.Casts.Count == 0) return "";
            // everyone who played at any point, on the team they finished on
            var names = new List<string>[] { new List<string>(), new List<string>() };
            var bots = new int[2];
            var last = r.Casts[r.Casts.Count - 1];
            for (var i = 0; i < last.Names.Length; i++)
            {
                var t = i < last.Teams.Length ? last.Teams[i] & 1 : 0;
                if (last.Names[i] == "Bot") bots[t]++;
                else if (!names[t].Contains(last.Names[i])) names[t].Add(last.Names[i]);
            }
            var parts = new List<string>();
            for (var t = 0; t < 2; t++)
            {
                var team = new List<string>(names[t]);
                if (bots[t] > 0) team.Add(bots[t] == 1 ? "a bot" : bots[t] + " bots");
                parts.Add(TeamName(t == 0 ? r.Colour0 : r.Colour1) + ": " + (team.Count > 0 ? string.Join(", ", team.ToArray()) : "nobody"));
            }
            return string.Join("      ", parts.ToArray());
        }

        private static bool SavedAlready(string historyPath)
        {
            return System.IO.File.Exists(System.IO.Path.Combine(GameRunner.ReplaysFolder, System.IO.Path.GetFileName(historyPath)));
        }

        /// <summary>Match history: keep row <paramref name="i"/> in the saved replays.</summary>
        private void SaveHistory(int i)
        {
            if (i < 0 || i >= _replays.Count || _replays[i].Value == null) return;
            if (SavedAlready(_replays[i].Key)) { Sound.Deny(); return; }
            if (GameRunner.SaveFromHistory(_replays[i].Key)) { Sound.Select(); Toasts.Show("Saved. It's in Saved replays now.", 3f); }
        }

        /// <summary>Y / Triangle, or Delete / N, on the replays page.</summary>
        private static bool DeletePressed()
        {
            if (LocalPlayers.Blocked) return false;
            foreach (var g in UnityEngine.InputSystem.Gamepad.all) if (g.buttonNorth.wasPressedThisFrame) return true;
            var kb = UnityEngine.InputSystem.Keyboard.current;
            return kb != null && (kb.deleteKey.wasPressedThisFrame || kb.nKey.wasPressedThisFrame);
        }

        /// <summary>Delete the replay on row <paramref name="i"/>: the first press asks, the second (within a few seconds) deletes.</summary>
        private void DeleteReplay(int i)
        {
            if (i < 0 || i >= _replays.Count) return;
            if (_confirmDelete != i || Time.unscaledTime - _confirmAt > 4f)
            {
                _confirmDelete = i;
                _confirmAt = Time.unscaledTime;
                Sound.Move();
                return;
            }
            try { System.IO.File.Delete(_replays[i].Key); Sound.Back(); }
            catch (Exception e) { Sound.Deny(); Message = "Couldn't delete it: " + e.Message; }
            LoadReplays(GameRunner.ReplaysFolder);
            _focus = Mathf.Clamp(i, 0, Mathf.Max(0, _replays.Count - 1));
        }

        // ------------------------------------------------------------------ Edit character: tabs and colour swatches

        private static readonly string[] CharTabNames = { "Dash Trail", "Goal Animation", "Colors", "Goal Banner", "Player" };
        /// <summary>The tabs shown, in order (Colors, 2, is put aside for now: everyone wears the default colours).</summary>
        private static readonly int[] CharTabs = { 4, 0, 1, 3 };
        private static int CharTabSlot(int tab) { var i = System.Array.IndexOf(CharTabs, tab); return i < 0 ? 0 : i; }
        private int _charTab = 4;
        private float _charTabX = -1f;
        // the swatch grid open (-1: none): 0 blue team, 1 red team, 2 accent, 3 banner; and the swatch under the focus
        private int _swatches = -1, _swatchFocus;

        /// <summary>Which team the Colors tab shows the player on: 1 blue, 0 red (the accent: the last team looked at).</summary>
        private int _previewTeam = 1;
        private int PreviewTeam()
        {
            var which = _swatches >= 0 ? _swatches : _focus;
            if (which == 0) _previewTeam = 1;
            else if (which == 1) _previewTeam = 0;
            return _previewTeam;
        }

        /// <summary>The Player tab's preview team (0 red, 1 blue): Triangle / Y, or T, switches it.</summary>
        private int _bodyTeam;
        private int BodyPreviewTeam() { return _bodyTeam; }

        /// <summary>Y / Triangle, or T: show the player on the other team (the Player tab).</summary>
        private static bool OtherTeamPressed()
        {
            if (LocalPlayers.Blocked) return false;
            foreach (var g in UnityEngine.InputSystem.Gamepad.all) if (g.buttonNorth.wasPressedThisFrame) return true;
            var kb = UnityEngine.InputSystem.Keyboard.current;
            return kb != null && kb.tKey.wasPressedThisFrame;
        }

        private int SwatchCols { get { return _swatches <= 1 ? Cosmetics.TeamCols : Cosmetics.AccentCols; } }
        private int SwatchCount { get { return _swatches <= 1 ? Cosmetics.TeamSwatches : Cosmetics.AccentSwatches; } }

        private int SwatchPicked
        {
            get { return _swatches == 0 ? Cosmetics.MyBlue : _swatches == 1 ? Cosmetics.MyRed : _swatches == 2 ? Cosmetics.MyAccent : Cosmetics.MyBannerSwatch; }
            set
            {
                if (_swatches == 0) Cosmetics.MyBlue = value;
                else if (_swatches == 1) Cosmetics.MyRed = value;
                else if (_swatches == 2) Cosmetics.MyAccent = value;
                else Cosmetics.MyBannerSwatch = value;
            }
        }

        private Color SwatchColour(int k)
        {
            if (_swatches == 0) return Cosmetics.TeamSwatch(1, k);
            if (_swatches == 1) return Cosmetics.TeamSwatch(0, k);
            if (_swatches == 3 && k == 0) return Palette.Team(0); // (the banner's first: the team's colour)
            return Cosmetics.AccentSwatch(k);
        }

        /// <summary>Screenshots: Edit character on tab <paramref name="tab"/>, with swatch grid <paramref name="swatches"/> open (-1: none).</summary>
        public void ShotCharacter(int tab, int swatches = -1)
        {
            _charTab = tab; _focus = 0; _focusY = -1f; _swatches = -1;
            if (tab == 1) _nextBoom = Time.unscaledTime + 0.2f;
            if (swatches >= 0) OpenSwatches(swatches);
        }

        private void OpenSwatches(int which)
        {
            _swatches = which;
            _swatchFocus = SwatchPicked;
            _openedAt = Time.unscaledTime;
        }

        private void CloseSwatches()
        {
            _swatches = -1;
            _openedAt = Time.unscaledTime;
            PlayerPrefs.Save();
        }

        /// <summary>The swatch grid: the stick / arrows move round it, picking as they go (so the player shows it); A or B is done.</summary>
        private void SwatchTick(LocalPlayers.MenuInput m)
        {
            if (m.Back || m.Confirm) { if (m.Back) Sound.Back(); else Sound.Select(); CloseSwatches(); return; }
            if (m.Tab != 0) { CloseSwatches(); return; }
            int cols = SwatchCols, rows = Cosmetics.SwatchRows;
            int c = _swatchFocus % cols, r = _swatchFocus / cols;
            if (m.X != 0) c = Mathf.Clamp(c + m.X, 0, cols - 1);
            if (m.Y != 0) r = Mathf.Clamp(r - m.Y, 0, rows - 1);
            var to = r * cols + c;
            if (to != _swatchFocus) { _swatchFocus = to; SwatchPicked = to; Sound.Move(); }
        }

        /// <summary>The tabs along the top of the page, with the one showing highlighted (click one to go to it).</summary>
        private void CharacterTabs(float x, float y, float w)
        {
            const float h = 40f, gap = 6f;
            var tw = (w - gap * (CharTabs.Length - 1)) / CharTabs.Length;
            var target = x + CharTabSlot(_charTab) * (tw + gap);
            _charTabX = _charTabX < 0f ? target : Mathf.Lerp(_charTabX, target, 1f - Mathf.Exp(-Time.unscaledDeltaTime * 20f));
            Ui.Box(new Rect(x - 5f, y - 5f, w + 10f, h + 10f), new Color(1f, 1f, 1f, 0.05f), 12f);
            Ui.Box(new Rect(_charTabX, y, tw, h), new Color(1f, 1f, 1f, 0.92f), 9f);
            for (var i = 0; i < CharTabs.Length; i++)
            {
                var r = new Rect(x + i * (tw + gap), y, tw, h);
                var tab = CharTabs[i];
                if (r.Contains(Ui.Mouse) && Ui.TakeClick() && tab != _charTab)
                {
                    Sound.Move(); _charTab = tab; _focus = 0; _focusY = -1f; _swatches = -1; _openedAt = Time.unscaledTime;
                    if (tab == 1) _nextBoom = Time.unscaledTime + 0.3f;
                }
                var on = tab == _charTab;
                // (the name made smaller if it doesn't fit the tab: bold, the highlighted one is wider)
                var size = 16;
                while (size > 11 && Ui.Font(size, on, TextAnchor.MiddleCenter).CalcSize(new GUIContent(CharTabNames[tab])).x > tw - 14f) size--;
                Ui.Label(r, CharTabNames[tab], Ui.Font(size, on, TextAnchor.MiddleCenter), on ? new Color(0.08f, 0.08f, 0.09f) : Ui.TextDim, !on);
            }
        }

        /// <summary>The open swatch grid: every colour as a square, the one picked ticked, the focus outlined.</summary>
        private void SwatchGrid(float x, float y, float w)
        {
            string[] titles = { "Blue team", "Red team", "Accent colour", "Banner colour" };
            Ui.Label(new Rect(x, y, w, 34f), titles[_swatches], Ui.Font(24, true), Color.white);
            int cols = SwatchCols, rows = Cosmetics.SwatchRows;
            const float gap = 4f;
            var cell = Mathf.Floor((w - gap * (cols - 1)) / cols);
            var top = y + 46f;
            Ui.Box(new Rect(x - 8f, top - 8f, cols * (cell + gap) - gap + 16f, rows * (cell + gap) - gap + 16f), new Color(0f, 0f, 0f, 0.55f), 10f);
            var picked = SwatchPicked;
            var mouse = Ui.Mouse;
            for (var k = 0; k < cols * rows; k++)
            {
                var r = new Rect(x + (k % cols) * (cell + gap), top + (k / cols) * (cell + gap), cell, cell);
                if (r.Contains(mouse) && (Ui.MouseMoved || Ui.Clicked) && k != _swatchFocus) { _swatchFocus = k; SwatchPicked = k; Sound.Move(); }
                if (r.Contains(mouse) && Ui.TakeClick()) { Sound.Select(); CloseSwatches(); return; }
                Ui.Box(r, SwatchColour(k), 5f);
                if (k == _swatchFocus)
                {
                    // outlined: a white ring round it
                    Ui.Box(new Rect(r.x - 3f, r.y - 3f, r.width + 6f, 3f), Color.white, 1.5f);
                    Ui.Box(new Rect(r.x - 3f, r.yMax, r.width + 6f, 3f), Color.white, 1.5f);
                    Ui.Box(new Rect(r.x - 3f, r.y, 3f, r.height), Color.white, 1.5f);
                    Ui.Box(new Rect(r.xMax, r.y, 3f, r.height), Color.white, 1.5f);
                }
                if (k == picked) Ui.Label(r, "✓", Ui.Font(Mathf.RoundToInt(cell * 0.55f), true, TextAnchor.MiddleCenter), Color.white);
                if (k == 0) Ui.Label(new Rect(r.x, r.yMax - 14f, r.width, 14f), "default", Ui.Font(9, false, TextAnchor.MiddleCenter), new Color(1f, 1f, 1f, 0.85f));
            }
        }

        /// <summary>Edit character: the banner as it'll look, to the right of the menu.</summary>
        private void CharacterPreview(float t)
        {
            var a = Ui.EaseOut((t - 0.15f) / 0.35f);
            var x = Mathf.Max(660f, Ui.W - 620f);
            var bw = Mathf.Min(560f, Ui.W - x - 30f);
            Ui.Label(new Rect(x, Ui.H - 330f, bw, 24f), "Your banner", Ui.Font(15, true), new Color(1f, 1f, 1f, 0.7f * a));
            Banners.Draw(new Rect(x, Ui.H - 300f, Mathf.Min(330f, bw), 52f), Cosmetics.MyBanner, Cosmetics.BannerTintFor(Cosmetics.Mine, Cosmetics.MyColours), 0, Settings.PlayerName, Cosmetics.MyTitle, "Assist: Bot", a, 0, SteamNet.Avatar(SteamNet.MyId), 102);
            Ui.Label(new Rect(x, Ui.H - 180f, bw, 44f), "Shown when your goal is replayed. Your goal explosion goes off over here, and the bots dash with your trail.",
                WrapStyle(), new Color(1f, 1f, 1f, 0.55f * a));
        }

        private string Subtitle()
        {
            switch (Current)
            {
                case Page.Online: return "Online match";
                case Page.Private: return "Private match";
                case Page.JoinIp: return "Join by IP";
                case Page.Browse: return "Games on Steam";
                case Page.Friends: return "Invite friends";
                case Page.Profile: return "Profile";
                case Page.Character: return "Edit character";
                case Page.Replays: return "Replays";
                case Page.Saved: return "Saved replays";
                case Page.History: return "Match history";
                case Page.OnlineLobby: return Session == null ? "" : Session.Current == NetSession.Stage.Connecting ? "Connecting..." : LobbyLine();
                default: return "";
            }
        }

        /// <summary>The online lobby's line under the title: "Hosting on Steam.  Ping 40 ms" and anything to know.</summary>
        private string LobbyLine()
        {
            var s = Session.Describe();
            if (s.Length > 0) s = char.ToUpperInvariant(s[0]) + s.Substring(1);
            if (Session.IsHost && !SteamNet.InLobby)
            {
                var ips = UdpTransport.LocalAddresses();
                if (ips.Count > 0) s += ". Others join " + string.Join(" or ", ips.ToArray());
            }
            if (Session.Connected > 0) s += ".   Ping " + Mathf.RoundToInt(Session.Ping * 1000f) + " ms";
            if (Session.TooManyTeams) s += ".   Only two teams: red and blue";
            if (!Session.IsHost && Session.HostPlaying) s += ".   A match is on: ready up to join it";
            return s;
        }

        private string Status()
        {
            switch (Current)
            {
                case Page.Private:
                    return SteamNet.Ready ? "Signed in to Steam as " + SteamNet.Name + "." : (SteamNet.Problem ?? "Steam isn't available.");
                case Page.JoinIp:
                    return "The host's address, with :port if it isn't " + UdpTransport.DefaultPort + ". On the same PC use 127.0.0.1; on a home network, the host's 192.168... address; across the internet, a Tailscale or ZeroTier address (or forward UDP port " + UdpTransport.DefaultPort + ").";
                case Page.Browse:
                    return SteamNet.Found.Count == 0 && !SteamNet.Searching ? "No open games found. Friends can also invite you from Steam." : "";
                case Page.Friends:
                    return _friends.Count == 0 ? "None of your Steam friends are online." : "";
                case Page.Saved:
                    return _replays.Count == 0 ? "No saved replays yet. After a match, choose Save replay on the results screen, or save one from Match history." : "";
                case Page.History:
                    return _replays.Count == 0 ? "No matches yet. Every match you finish shows up here (the last " + GameRunner.HistoryKept + ")." : "";
                case Page.Character:
                    return _swatches >= 0 ? "" : _charTab == 2 ? "Your colours, for everyone to see online." : _charTab == 4 ? "How your player looks, for everyone to see online." : "Your look, for everyone to see online. The bots behind are wearing it.";
                default: return "";
            }
        }

        private string Hint()
        {
            switch (Current)
            {
                case Page.JoinIp: return _typing ? "Type the address, then Enter      Esc: back" : "{confirm} Choose      {back} Back";
                case Page.Main: return "";
                case Page.Title: return "";
                case Page.Saved: return _replays.Count == 0 ? "{confirm} Choose      {back} Back" : _confirmDelete >= 0 ? "{delete} Press again to delete      {back} Back" : "{confirm} Watch      {delete} Delete      {back} Back";
                case Page.History: return _replays.Count == 0 ? "{confirm} Choose      {back} Back" : "{confirm} Watch      {savereplay} Save      {back} Back";
                case Page.Character: return _swatches >= 0 ? "{nav} Pick a colour      {confirm} Done" : _charTab == 4 ? "{tabs} Tabs      {side} Change      {otherteam} Other team      {back} Back" : "{tabs} Tabs      {side} Change      {confirm} Choose      {back} Back";
                default: return "{confirm} Choose      {back} Back";
            }
        }
    }
}
