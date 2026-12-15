using System.Collections.Generic;
using System.IO;
using UltraPuck.Core;
using UltraPuck.Core.Net;
using UnityEngine;

namespace UltraPuck.Game
{
    /// <summary>
    /// Runs the game: the main menu (with bots playing behind it), the local lobby, local matches and free play at a
    /// fixed 120 ticks a second drawn smoothly in between, online games (Steam or IP, with rollback), the pause menu
    /// and settings, and the card pick screen. Created automatically when the game starts (see <see cref="Boot"/>).
    /// </summary>
    internal sealed partial class GameRunner : MonoBehaviour
    {
        private enum Mode { Menu, Lobby, Match, Online, Replay, Editor }

        private Mode _mode = Mode.Menu;
        private MainMenu _mainMenu;
        private NetSession _session;
        private uint _fingerprint;
        // the match the bots play behind the main menu
        private Simulation _attractSim;
        private GameState _attract, _attractPrev;
        private float _attractAcc;
        private MapDef _map;
        private CardLibrary _cards;
        /// <summary>The rules in use: <see cref="_matchSim"/> (first to 5, cards after goals) or <see cref="_freeSim"/> (free play).</summary>
        private Simulation _sim, _matchSim, _freeSim;
        private bool _free;
        /// <summary>Free play's bot behaviour (the Bots menu), kept for the rest of the session: every new free play starts with it.</summary>
        private BotMode _botMode;
        private GameState _state, _prev;
        private float _acc;
        private string _error;
        /// <summary>Who had the puck last tick (for auto-swapping onto a bot teammate that just picked it up).</summary>
        private int _seenCarrier = -1;

        private readonly LocalPlayers _local = new LocalPlayers();
        private Transform _entities;
        private readonly List<PlayerView> _players = new List<PlayerView>();
        private PuckView _puck;
        /// <summary>More Pucks: the extra pucks, drawn just like the puck.</summary>
        private readonly List<PuckView> _extraPucks = new List<PuckView>();
        private Camera _cam;
        private Hud _hud;
        private Celebration _celebration;
        private readonly ThrusterFx _thrusters = new ThrusterFx();
        private bool _celebrated;
        private MusicPlayer _music;
        private PlayScreens _play;
        private Menus _menus;
        private CardScreen _cardScreen;
        private Effects _effects;
        /// <summary>The Profile looks' particles (dash trails, goal explosions), and each player's running count for their trail.</summary>
        private StyleFx _styleFx;
        private float[] _dashAcc = new float[16];
        private float[] _bowAcc = new float[16];
        private ReplayViewer _viewer;
        private ShotViews _shots;
        private PylonViews _pylons;
        private RockViews _rocks;
        private readonly List<int> _seenSwaps = new List<int>();
        private IceViews _ice;
        private LaserViews _lasers;
        private readonly System.Collections.Generic.List<FixVec2> _laserPath = new System.Collections.Generic.List<FixVec2>();
        private StoneViews _stones;
        private PortalViews _portals;
        private SlotViews _slots;
        private readonly PortalSplit _split = new PortalSplit();
        // what each player's effect counters were last frame, to spot new shockwaves and Team Play refreshes
        private readonly List<int> _seenShocks = new List<int>(), _seenRefreshes = new List<int>();
        /// <summary>Counter: uses and things turned back seen so far, per player (the flash plays when they go up).</summary>
        private readonly List<int> _seenCounters = new List<int>(), _seenCounterHits = new List<int>(), _seenCrits = new List<int>(), _seenZaps = new List<int>();
        /// <summary>Smash: techs seen so far, per player (a flash when it goes up).</summary>
        private readonly List<int> _seenTechs = new List<int>();
        private readonly float[] _cooldowns = new float[3];
        private float _shake;
        private readonly List<Vector2> _impactsThisFrame = new List<Vector2>();
        /// <summary>This frame's hits: where (x, y) and how hard (z).</summary>
        private readonly List<Vector3> _hitsThisFrame = new List<Vector3>();

        /// <summary>A taken card's ripple: rings that start one after another where the player is.</summary>
        private struct Ripple { public Vector2 At; public Color Colour; public float When, Size, Life; }
        private readonly List<Ripple> _ripples = new List<Ripple>();

        public static string MapsFolder { get { return Path.Combine(GamePaths.Streaming, "Maps"); } }
        public static string CardsFolder { get { return Path.Combine(GamePaths.Streaming, "Cards"); } }

        private void Awake()
        {
            LabAwake();
            Settings.ApplyGraphics();
            if (ShotDir == null) Cosmetics.ClearColoursOnce(); // (screenshot runs never change the settings)
            Sound.Create(gameObject, ShotDir != null ? ShotVolume : -1f); // taking screenshots: silent unless asked
            Sound.Music(false);
            _hud = gameObject.AddComponent<Hud>();
            _menus = gameObject.AddComponent<Menus>();
            _cardScreen = gameObject.AddComponent<CardScreen>();
            _mainMenu = gameObject.AddComponent<MainMenu>();
            _play = gameObject.AddComponent<PlayScreens>();
            _play.Runner = this;
            _play.Local = _local;
            _maker = gameObject.AddComponent<RinkMaker>();
            _maker.Runner = this;
            gameObject.AddComponent<Updater>();
            gameObject.AddComponent<Toasts>();
            _celebration = gameObject.AddComponent<Celebration>();
            _celebration.PackBurst = (at, size, colour) => { if (_effects != null) _effects.Particles("Firework", at, size, null, -1f, true, colour); };
            PerfLog.Attach(gameObject); // (ULTRAPUCK_PERF: frame times in the log)
            _music = gameObject.AddComponent<MusicPlayer>();
            _mainMenu.Runner = this;
            _mainMenu.Local = _local;
            LoadMaps();
            if (_maps.Count == 0) { _error = "Couldn't load any map: " + _mapProblem; Debug.LogError(_error); return; }
            _builtinMaps = _maps.Count;
            LoadCustomMaps(); // the rinks from the rink maker, after the game's own
            if (ShotDir == null) _arenas = ArenaSkin.LoadAll(PlainMapFiles(), RinkNameOf); // (screenshot runs show only their own test arena)
            _cards = LoadCards();
            InputIcons.Warm(); // Kenney button pictures for hints and utility card prompts
            _fingerprint = Fingerprint();
            var saved = PlayerPrefs.GetString("map_file", "test-rink.json");
            // behind the main menu: a random rink (not saved: the one you picked comes back when you go to play).
            // Screenshot runs keep the saved one, so their pictures don't change.
            _menuRink = ShotDir == null && _maps.Count > 1;
            BuildSims(_menuRink ? UnityEngine.Random.Range(0, _builtinMaps) : Mathf.Max(0, _mapFiles.IndexOf(saved)));

            SteamNet.Init();
            LocalPlayers.KeepDevicesOn();
            LogDevices("at start");
            UnityEngine.InputSystem.InputSystem.onDeviceChange += (d, change) =>
            {
                Debug.Log("Ultra Puck: input device " + change + ": " + d.displayName + " (" + d.layout + ", id " + d.deviceId
                          + (string.IsNullOrEmpty(d.description.serial) ? "" : ", serial " + d.description.serial) + ")");
                if (change == UnityEngine.InputSystem.InputDeviceChange.Added || change == UnityEngine.InputSystem.InputDeviceChange.Reconnected) _local.DeviceAdded(d);
                // Steam Input grabs controllers a moment after Steam starts (while we run as Steam's test app, whose Steam Input
                // settings we can't change): say what to do in a toast, top right, that doesn't block the menu
                if (d is UnityEngine.InputSystem.Gamepad && change == UnityEngine.InputSystem.InputDeviceChange.Removed && SteamNet.Ready && Time.realtimeSinceStartup - SteamNet.StartedAt < 10f)
                    Toasts.Show("Steam took your " + d.displayName + ". To play with it: Steam > Settings > Controller, turn Steam Input off, then restart Ultra Puck.", 12f);
            };
            Invoke("LogDevicesLater", 3f);
            SteamNet.OnJoined = host => StartOnline(NetSession.Join(SteamTransport.Join(host), MakeOnlineSim, _fingerprint), true);
            SteamNet.OnFailed = why => _mainMenu.Message = why;

            _cardScreen.Local = _local;
            // every card picture loaded before the first pick, but only once the title animation is over
            StartCoroutine(_cardScreen.PreloadArt(_cards, () => _mainMenu == null || !_mainMenu.TitleBusy));
            Crosshairs.UseGameCursor(); // the game's own mouse pointer
            StartCoroutine(WarmPreviews()); // and every rink's picture for the rink screen
            _cardScreen.PlayerOnScreen = i => i >= 0 && i < _players.Count && _players[i].Root != null ? _cam.WorldToScreenPoint(_players[i].Root.transform.position) : (Vector3?)null;
            _cardScreen.OnAbsorbed = (i, colour) =>
            {
                if (i < 0 || i >= _players.Count || _players[i].Root == null) return;
                Vector2 at = _players[i].Root.transform.position;
                Sound.Play(Sfx.CardAbsorb, 0.75f, 1f, Pan(at));
                // like a drop landing in water: a big ripple that bends the rink as it spreads, and a smaller echo
                _ripples.Add(new Ripple { At = at, Colour = colour, When = Clock.Now, Size = 5.5f, Life = 1.5f });
                _ripples.Add(new Ripple { At = at, Colour = colour, When = Clock.Now + 0.22f, Size = 3.2f, Life = 1.1f });
            };
            LocalCardPicks();
            _menus.OnMainMenu = GoMainMenu;
            _menus.CanBackToLobby = () => _mode == Mode.Online ? _session != null && _session.IsHost : _mode == Mode.Match && !_free && !_testing;
            _menus.OnBackToLobby = () =>
            {
                if (_mode == Mode.Online) { if (_session != null && _session.IsHost) _session.BackToLobby(); }
                else if (_mode == Mode.Match) BackToLobby();
            };
            _menus.BotBehaviour = () => (int)_botMode;
            _menus.SetBotBehaviour = v => { _botMode = (BotMode)v; if (_free && _state != null) _state.BotMode = _botMode; };
            _menus.OnGetCard = EditCards;
            // Toggle cards and Starting chaos cards: a card grid over the menu, which waits for it
            _menus.OpenCardGrid = kind => _cards != null && _cardScreen.OpenGrid(_cards, kind);
            _cardScreen.OnGridClosed = () => _menus.GridClosed();
            // the pause menu's match settings: the host online, anyone in a match here
            _menus.CanEditMatch = () => _mode == Mode.Online ? _session != null && _session.IsHost : _mode == Mode.Match;
            _menus.CanAddBot = () => _state != null && _state.Players.Length < LocalPlayers.MaxPlayers && _state.Phase != Phase.Picking
                && (_mode != Mode.Online || (_session != null && _session.IsHost && _local.Slots.Count > 0));
            _menus.HostCommand = HostCommand;
            // everyone online can look at the match settings; only the host changes them (the others see the host's)
            _menus.CanViewMatch = () => _mode == Mode.Online && OnlinePlaying;
            _menus.ShownRules = () => _mode == Mode.Online && _session != null && !_session.IsHost ? _session.LobbyRules : null;
            _menus.LiveState = () => InMatch ? _state : null;
            // changing team (or watching, online) from the pause menu
            _menus.TeamPlayers = TeamPlayers;
            _menus.TeamPlayerName = k => { var at = TeamPlayers(); return k < at.Count ? SlotName(at[k]) : ""; };
            _menus.TeamOfPlayer = k => { var at = TeamPlayers(); return k < at.Count ? SlotTeam(at[k]) : 0; };
            _menus.SetTeamOf = (k, team) => { var at = TeamPlayers(); if (k < at.Count) SetSlotTeam(at[k], team); };
            _menus.CanWatch = () => _mode == Mode.Online;
            _menus.Score = t => _state != null ? _state.Score[t & 1] + PendingScore(t) : 0;
            _menus.AddBotNow = AddBotNow;
            _menus.RemoveBotNow = RemoveBotNow;
            _menus.HostSession = () => _mode == Mode.Online && _session != null && _session.IsHost ? _session : null;
            _menus.CanRemoveBot = CanRemoveBot;
            _menus.TeamBots = t => { var n = 0; if (_state != null) foreach (var p in _state.Players) if (p.Bot && (p.Team & 1) == (t & 1)) n++; return n; };
            _menus.TeamCount = t => { var n = 0; if (_state != null) foreach (var p in _state.Players) if (p.Team == t) n++; return n; };
            _menus.TeamName = t => Palette.TeamName(t);
            _menus.MapCount = () => _mode == Mode.Online ? _builtinMaps : PlayableMaps; // (online: only the game's own rinks)
            _menus.MapName = MapName;
            _menus.CurrentMap = () => _mapIndex;
            _menus.OnGenerateRink = GenerateRink;
            _menus.GeneratedSeed = () => _map != null && _free && _mode == Mode.Match ? _map.Seed : -1;
            _menus.OnRestart = map =>
            {
                if (map != _mapIndex) UseMap(map);
                if (_mode == Mode.Online) StartOnlineMatch();
                else StartMatch(_free); // free play stays free play when you change rink
            };
            _menus.Cards = _cards;
            _menus.OnKickOffRestart = RestartFromKickOff;
            // match settings from a lobby: the rink changes straight away
            _menus.LobbyRinkText = LobbyRinkText;
            _menus.LobbyStepRink = d =>
            {
                Settings.RinkSeed = 0;
                if (_mode == Mode.Online) StepMap(d); else StepRink(d);
            };
            _menus.LobbyHasLooks = () => _mode == Mode.Lobby && LookCount() > 1;
            _menus.LobbyLookText = () => LookLabel(LookHere());
            _menus.LobbyStepLook = StepLook;
            _menus.LobbyHasArena = () => _mode == Mode.Online && _session != null && _session.IsHost && HasArenas;
            _menus.LobbyArenaText = () => _mode == Mode.Online && _session != null && !_session.IsHost ? HostArenaText() : ArenaLabel();
            _menus.LobbyStepArena = StepArena;
            // Manage players (match settings in a match)
            _menus.ManagedCount = () => InMatch && !_free && _state != null ? _state.Players.Length : 0;
            _menus.ManagedName = SeatName;
            _menus.ManagedTag = ManagedTag;
            _menus.ManagedTeam = ManagedTeam;
            _menus.SetManagedTeam = SetManagedTeam;
            _menus.ManagedCanWatch = i => _mode == Mode.Online && ManagedPerson(i);
            _menus.ManagedKickText = ManagedKickText;
            _menus.KickManaged = KickManaged;
            _hud.PlayerName = NameOf;
            _hud.SeatName = SeatName;

            _rink = new RinkView(_map, _matchSim.T.WallThickness.ToFloat()); _rinkDrawn = _map;
            _entities = new GameObject("Entities").transform;
            _puck = new PuckView(_sim.T.PuckRadius.ToFloat(), _entities);
            _effects = new Effects(_entities);
            _styleFx = new StyleFx(_entities, _effects);
            _viewer = gameObject.AddComponent<ReplayViewer>();
            _viewer.OnClose = CloseReplay;
            _viewer.OnExport = (from, to, copy) => StartCoroutine(ExportClip(from, to, copy));
            _viewer.NameOf = SeatName;
            _hud.StyleOf = StyleOf;
            _hud.ColoursOf = ColoursOf;
            // the Black Hole explosion pulls everyone in, so the game itself has to know (it goes with the controls)
            _local.LookFor = slot => slot == FirstPerson() && Cosmetics.MyBoom == Cosmetics.BlackHoleBoom ? PlayerInput.LookPull : (byte)0;
            _hud.PictureOf = i => SteamNet.Avatar(AccountOf(i));
            _hud.CardArt = id => _cardScreen != null ? _cardScreen.Art(id) : null;
            _hud.CardFg = id => _cardScreen != null ? _cardScreen.Foreground(id) : null;
            _hud.SymbolOf = SymbolOf;
            _shots = new ShotViews(_entities);
            _pylons = new PylonViews(_entities);
            _rocks = new RockViews(_entities);
            _ice = new IceViews(_entities);
            _lasers = new LaserViews(_entities);
            _stones = new StoneViews(_entities, _effects);
            _portals = new PortalViews(_entities, _effects);
            _slots = new SlotViews(_entities);
            SetUpCamera();
            _mainMenu.Show(MainMenu.Page.Main);
            if (ShotDir != null) StartCoroutine(Shots());
            else if (!string.IsNullOrEmpty(ArenaTestFile)) StartArenaTest(ArenaTestFile);
            else if (_local.AddDemoPlayers() > 0) StartMatch(System.Environment.GetEnvironmentVariable("ULTRAPUCK_FREEPLAY") == "1");
            else if (System.Environment.GetEnvironmentVariable("ULTRAPUCK_MENUTEST") != null)
            {
                // ULTRAPUCK_MENUTEST=pause or camera: open that screen over free play, for recording it
                _local.Slots.Add(new LocalPlayers.Slot { Device = UnityEngine.InputSystem.Keyboard.current, Team = 0 });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 1, Demo = true });
                StartMatch(true);
                if (System.Environment.GetEnvironmentVariable("ULTRAPUCK_MENUTEST") == "pause") _menus.OpenPause("Free play");
                else { _menus.OpenSettings(false); _menus.Tab = 2; }
            }
            else if (CardScreen.TestMode)
            {
                // ULTRAPUCK_CARDTEST=1: the keyboard player and a bot in free play, straight into a card pick
                _local.Slots.Add(new LocalPlayers.Slot { Device = UnityEngine.InputSystem.Keyboard.current, Team = 0 });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 1, Demo = true });
                StartMatch(true);
                PickACard();
            }
            else StartCoroutine(Boot()); // a normal start: a moment of loading, then "press any button"
        }

        /// <summary>The loading screen at launch stays up at least this long (so it doesn't just flash).</summary>
        private const float MinLoading = 0.6f;

        /// <summary>
        /// A normal start: the loading screen while every card picture and rink picture loads (a few each frame, so the
        /// bar moves and the window stays responsive), then the title screen. Without this the pictures loaded after
        /// the title animation, a couple of frames apart, over a few seconds.
        /// </summary>
        private System.Collections.IEnumerator Boot()
        {
            Sound.HoldMusic = true; // (before any Update, so not even a frame of music)
            _mainMenu.Show(MainMenu.Page.Loading);
            var started = Time.realtimeSinceStartup;
            yield return null; // (the loading screen on screen first)
            var jobs = new List<System.Action>();
            if (_cards != null)
                foreach (var c in _cards.Cards)
                {
                    var art = c.Art;
                    if (art != null) jobs.Add(() => _cardScreen.Art(art));
                }
            for (var i = 0; i < _maps.Count; i++) { var k = i; jobs.Add(() => MapPreview(k)); }
            // every card built once (and drawn off screen), so the first pick doesn't stall while the fonts fill in
            if (_cards != null)
            {
                foreach (var c in _cards.Cards) { var def = c; jobs.Add(() => _cardScreen.Warm(def)); }
                jobs.Add(() => _cardScreen.WarmDraw());
            }
            var clock = System.Diagnostics.Stopwatch.StartNew();
            for (var j = 0; j < jobs.Count; j++)
            {
                try { jobs[j](); }
                catch (System.Exception ex) { Debug.LogWarning("Ultra Puck: loading: " + ex.Message); }
                _mainMenu.LoadProgress = (j + 1f) / jobs.Count;
                if (clock.ElapsedMilliseconds > 30) { yield return null; clock.Reset(); clock.Start(); }
            }
            _mainMenu.LoadProgress = 1f;
            Debug.Log("Ultra Puck: loaded " + jobs.Count + " pictures and warm-ups in " + (int)((Time.realtimeSinceStartup - started) * 1000f) + " ms");
            // the bar fills (as drawn: it eases after the real progress) before the title comes in, and the music with it
            var loaded = Time.realtimeSinceStartup;
            while ((Time.realtimeSinceStartup - started < MinLoading || !_mainMenu.LoadBarFull) && Time.realtimeSinceStartup - loaded < 3f) yield return null;
            yield return new WaitForSecondsRealtime(0.15f);
            if (_mainMenu.Current == MainMenu.Page.Loading) _mainMenu.Show(MainMenu.Page.Title);
        }

        /// <summary>ULTRAPUCK_ARENA_TEST=zip: the arena maker's "Test in game" (Tools/arena_maker.py starts the game with it).</summary>
        private static readonly string ArenaTestFile = System.Environment.GetEnvironmentVariable("ULTRAPUCK_ARENA_TEST");

        /// <summary>
        /// Straight into free play on the arena in <paramref name="zip"/>, on its rink: the keyboard player (and the
        /// first controller, as usual) against one bot. Nothing is saved: not the rink, not the arena pick.
        /// </summary>
        private void StartArenaTest(string zip)
        {
            ArenaSkin a = null;
            try { a = ArenaSkin.FromZip(System.IO.File.ReadAllBytes(zip), System.IO.Path.GetFileName(zip), PlainMapFiles(), RinkNameOf); }
            catch (System.Exception ex) { Debug.LogWarning("Ultra Puck: the arena to test couldn't be read: " + ex.Message); }
            if (a == null || a.Rink == null)
            {
                Debug.LogWarning("Ultra Puck: no arena to test in " + zip);
                _mainMenu.Show(MainMenu.Page.Title);
                return;
            }
            var rink = _mapFiles.IndexOf(a.Rink);
            if (rink >= 0) UseMap(rink, false);
            _shotArena = a;
            Debug.Log("Ultra Puck: testing the arena " + a.Name + " on " + RinkName(_mapIndex));
            _local.Slots.Add(new LocalPlayers.Slot { Device = UnityEngine.InputSystem.Keyboard.current, Team = 0, Colour = 0 });
            _local.Slots.Add(new LocalPlayers.Slot { Team = 1, Colour = 1, Demo = true, Name = "Bot" });
            _local.AssignTeams();
            _mainMenu.Show(MainMenu.Page.None);
            StartMatch(true);
        }

        private void LogDevicesLater() { LogDevices("after 3 s"); }

        // ------------------------------------------------------------------ screenshots (for checking screens without playing)

        /// <summary>ULTRAPUCK_SHOTS=folder: set up each screen worth checking, save a picture of it there, then quit.</summary>
        private static readonly string ShotDir = System.Environment.GetEnvironmentVariable("ULTRAPUCK_SHOTS");

        private static int _rinkMaker = -1;
        /// <summary>
        /// The rink maker (Custom rinks) is still being finished, so it's off in releases: on in the Unity editor, in
        /// screenshot runs, and with -rinkmaker on the command line (or ULTRAPUCK_RINKMAKER=1). Off, the main menu has no
        /// Custom rinks, the rink screen no LB / RB to them, and no custom rinks are loaded.
        /// </summary>
        public static bool RinkMakerOn
        {
            get
            {
                if (_rinkMaker < 0)
                    _rinkMaker = Application.isEditor || ShotDir != null || System.Environment.GetEnvironmentVariable("ULTRAPUCK_RINKMAKER") == "1"
                                 || System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-rinkmaker") >= 0 ? 1 : 0;
                return _rinkMaker == 1;
            }
        }
        /// <summary>
        /// Screenshots are silent, unless ULTRAPUCK_SHOTS_VOLUME says how loud to play them (0..1; 0.3 is the game's
        /// normal volume). The player's saved volume is left alone either way.
        /// </summary>
        private static float ShotVolume
        {
            get
            {
                float v;
                var text = System.Environment.GetEnvironmentVariable("ULTRAPUCK_SHOTS_VOLUME");
                return float.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v) ? Mathf.Clamp01(v) : 0f;
            }
        }
        /// <summary>Screenshots: show the whole rink, not the players' part of it.</summary>
        private bool _shotWholeRink;
        /// <summary>Screenshots: nobody presses anything (bots and devices alike), so a set-up scene stays as it was set.</summary>
        private bool _shotNoInput;
        /// <summary>Screenshots: move the camera by this much (to see what moving the view does).</summary>
        private Vector2 _shotNudge;
        // screenshots: everyone holds charge/brake (a pre-charge without the puck), and a fixed close-up camera (0: off)
        private bool _shotHoldCharge;
        private float _shotCamSize;
        private Vector2 _shotCamAt;

        private System.Collections.IEnumerator Shots()
        {
            Directory.CreateDirectory(ShotDir);
            var only = System.Environment.GetEnvironmentVariable("ULTRAPUCK_SHOTS_ONLY");
            System.Func<string, bool> want = n => string.IsNullOrEmpty(only) || only.Contains(n);
            yield return new WaitForSecondsRealtime(1f);
            var kb = UnityEngine.InputSystem.Keyboard.current;

            if (want("loading"))
            {
                // the loading screen at launch, partway, then fading into the title screen
                _mainMenu.LoadProgress = 0.62f;
                _mainMenu.Show(MainMenu.Page.Loading);
                yield return new WaitForSecondsRealtime(0.8f);
                yield return Shot("loading-0");
                _mainMenu.LoadProgress = 1f;
                yield return new WaitForSecondsRealtime(0.5f);
                _mainMenu.TitleStays = true;
                _mainMenu.Show(MainMenu.Page.Title);
                yield return new WaitForSecondsRealtime(0.15f);
                yield return Shot("loading-1");
                _mainMenu.Show(MainMenu.Page.Main);
            }

            if (want("title"))
            {
                // the screen the game starts on: partway through its entrance, settled, then handing over to the main menu
                _mainMenu.TitleStays = true;
                _mainMenu.Show(MainMenu.Page.Title);
                // (it waits ~1.2 s for the window first: the letters, the puck falling, landing, the beams, all done)
                yield return new WaitForSecondsRealtime(2.4f);
                yield return Shot("title-0");
                yield return new WaitForSecondsRealtime(0.75f);
                yield return Shot("title-1");
                yield return new WaitForSecondsRealtime(0.6f);
                yield return Shot("title-1b");
                yield return new WaitForSecondsRealtime(3.2f);
                yield return Shot("title-2");
                _mainMenu.LeaveTitle();
                yield return new WaitForSecondsRealtime(0.2f);
                yield return Shot("title-3");
                yield return new WaitForSecondsRealtime(0.9f);
                yield return Shot("title-4");
            }

            if (want("menus"))
            {
                // the main menu, Online match (Competitive / Casual greyed out) and Private match
                _mainMenu.Show(MainMenu.Page.Main);
                yield return new WaitForSecondsRealtime(0.8f);
                yield return Shot("menus-main");
                _mainMenu.Show(MainMenu.Page.Online);
                yield return new WaitForSecondsRealtime(0.6f);
                yield return Shot("menus-online");
                _mainMenu.Show(MainMenu.Page.Private);
                yield return new WaitForSecondsRealtime(0.6f);
                yield return Shot("menus-private");
                _mainMenu.Show(MainMenu.Page.Main);
            }

            if (want("music"))
            {
                // nothing to look at: this one is read in the log. In a match, the song that's playing is jumped to
                // a second before its end, four times over: each time another song must start, never the same one
                // again. Then back to the menu, where the theme must carry on.
                _local.Slots.Add(new LocalPlayers.Slot { Device = kb, Team = 0 });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 1, Demo = true });
                _mainMenu.Show(MainMenu.Page.None);
                StartMatch(true);
                for (var k = 1; k <= 4; k++)
                {
                    yield return new WaitForSecondsRealtime(1.5f);
                    Debug.Log("Ultra Puck sound at music-" + k + ": " + Sound.Report());
                    Sound.SkipToSongEnd(1f);
                    yield return new WaitForSecondsRealtime(2.5f);
                }
                Debug.Log("Ultra Puck sound at music-5: " + Sound.Report());
                GoMainMenu();
                yield return new WaitForSecondsRealtime(1.5f);
                Debug.Log("Ultra Puck sound at music-menu: " + Sound.Report());
            }

            if (want("video"))
            {
                // frames for a short video (30 a second, the game stepped exactly that much each): the rink screen going
                // from Classic to Underwater, then a match there from the countdown
                var startMap = _mapIndex;
                var dir = Path.Combine(ShotDir, "video");
                Directory.CreateDirectory(dir);
                GoLocalLobby();
                _local.Slots.Add(new LocalPlayers.Slot { Device = kb, Colour = 0, Symbol = 0, Name = "FancyDuck" });
                var hockey = _mapFiles.IndexOf("hockey-rink.json");
                if (hockey >= 0) UseMap(hockey);
                _play.Open(PlayScreens.Page.Map);
                yield return new WaitForSecondsRealtime(1f);
                Time.captureFramerate = 30;
                yield return VideoFrames(dir, 40);
                StepLook(1);
                yield return VideoFrames(dir, 60);
                _play.Open(PlayScreens.Page.None);
                _local.Slots.Clear();
                for (var b = 0; b < 4; b++) _local.Slots.Add(new LocalPlayers.Slot { Team = b & 1, Colour = b & 1, Demo = true, Name = "Bot" });
                _local.AssignTeams();
                _mainMenu.Show(MainMenu.Page.None);
                _shotWholeRink = true;
                StartMatch(false);
                yield return VideoFrames(dir, 420);
                Time.captureFramerate = 0;
                _shotWholeRink = false;
                GoMainMenu();
                UseMap(startMap);
                Debug.Log("Ultra Puck video: " + _videoFrame + " frames in " + dir);
            }

            if (want("forest"))
            {
                // the Forest look of the Hockey Rink, with bots playing on it
                var startMap = _mapIndex;
                var forest = _mapFiles.IndexOf("hockey-rink-forest.json");
                if (forest >= 0)
                {
                    UseMap(forest);
                    GoLocalLobby();
                    _play.Open(PlayScreens.Page.None);
                    _local.Slots.Clear();
                    for (var b = 0; b < 4; b++) _local.Slots.Add(new LocalPlayers.Slot { Team = b & 1, Colour = b & 1, Demo = true, Name = "Bot" });
                    _local.AssignTeams();
                    _mainMenu.Show(MainMenu.Page.None);
                    _shotWholeRink = true;
                    StartMatch(true);
                    yield return new WaitForSecondsRealtime(4f);
                    yield return Shot("forest-1");
                    yield return new WaitForSecondsRealtime(1.5f);
                    yield return Shot("forest-2");
                    _shotWholeRink = false;
                    GoMainMenu();
                }
                UseMap(startMap);
            }

            if (want("rinkpick"))
            {
                // the rink screen with a rink that has looks (the Hockey Rink: Classic and Underwater), on each look
                var startMap = _mapIndex;
                GoLocalLobby();
                _local.Slots.Add(new LocalPlayers.Slot { Device = kb, Colour = 0, Symbol = 0, Name = "FancyDuck" });
                var hockey = _mapFiles.IndexOf("hockey-rink.json");
                if (hockey >= 0) UseMap(hockey);
                _play.Open(PlayScreens.Page.Map);
                yield return new WaitForSecondsRealtime(0.8f);
                yield return Shot("rinkpick-classic");
                StepLook(1);
                yield return new WaitForSecondsRealtime(0.6f);
                yield return Shot("rinkpick-underwater");
                // and the underwater rink itself, with bots playing on it
                _play.Open(PlayScreens.Page.None);
                _local.Slots.Clear();
                for (var b = 0; b < 4; b++) _local.Slots.Add(new LocalPlayers.Slot { Team = b & 1, Colour = b & 1, Demo = true, Name = "Bot" });
                _local.AssignTeams();
                _mainMenu.Show(MainMenu.Page.None);
                _shotWholeRink = true;
                StartMatch(true);
                yield return null;
                // with an extra puck (More Pucks), drawn like the puck
                _state.Players[2].Cards = new[] { _sim.Cards.ById("ultrapuck.morepucks").Index };
                _sim.Cards.Recompute(_state);
                _sim.FaceOff(_state);
                yield return new WaitForSecondsRealtime(4f);
                yield return Shot("underwater-1");
                yield return new WaitForSecondsRealtime(1.5f);
                yield return Shot("underwater-2");
                _shotWholeRink = false;
                GoMainMenu();
                UseMap(startMap);
            }

            if (want("arenas"))
            {
                // a custom arena (made here, as a zip in memory, like one from the Custom_Arenas folder): picked on the
                // rink screen with up / down, then on the rink with bots playing (background, shadows, foreground)
                var startMap = _mapIndex;
                var hockey = _mapFiles.IndexOf("hockey-rink.json");
                if (hockey >= 0) UseMap(hockey);
                _shotArena = ArenaSkin.FromZip(TestArenaZip(_map), "Test Arena.zip", PlainMapFiles(), RinkNameOf);
                _shotArena.Name = "Test Arena";
                _arenas.Add(_shotArena);
                GoLocalLobby();
                _local.Slots.Add(new LocalPlayers.Slot { Device = kb, Colour = 0, Symbol = 0, Name = "FancyDuck" });
                _play.Open(PlayScreens.Page.Map);
                yield return new WaitForSecondsRealtime(0.8f);
                yield return Shot("arena-pick");
                _play.Open(PlayScreens.Page.None);
                _local.Slots.Clear();
                for (var b = 0; b < 4; b++) _local.Slots.Add(new LocalPlayers.Slot { Team = b & 1, Colour = b & 1, Demo = true, Name = "Bot" });
                _local.AssignTeams();
                _mainMenu.Show(MainMenu.Page.None);
                _shotWholeRink = true;
                StartMatch(true);
                yield return new WaitForSecondsRealtime(3f);
                yield return Shot("arena-match");
                _shotWholeRink = false;
                GoMainMenu();
                _arenas.Remove(_shotArena);
                _shotArena = null;
                UseMap(startMap);
            }

            // arena designs: every zip in the folder ULTRAPUCK_ARENA_DIR names, on its rink with bots playing
            // ("arena-<zip name>.png"), to look at a design exactly as the game draws it
            var designs = System.Environment.GetEnvironmentVariable("ULTRAPUCK_ARENA_DIR");
            if (want("arena-files") && !string.IsNullOrEmpty(designs) && System.IO.Directory.Exists(designs))
            {
                var startMap = _mapIndex;
                foreach (var zip in System.IO.Directory.GetFiles(designs, "*.zip"))
                {
                    var a = ArenaSkin.FromZip(System.IO.File.ReadAllBytes(zip), System.IO.Path.GetFileName(zip), PlainMapFiles(), RinkNameOf);
                    if (a == null || a.Rink == null) { Debug.LogWarning("Ultra Puck: no arena in " + zip); continue; }
                    var rink = _mapFiles.IndexOf(a.Rink);
                    if (rink >= 0) UseMap(rink);
                    _shotArena = a;
                    GoLocalLobby();
                    _play.Open(PlayScreens.Page.None);
                    _local.Slots.Clear();
                    for (var b = 0; b < 4; b++) _local.Slots.Add(new LocalPlayers.Slot { Team = b & 1, Colour = b & 1, Demo = true, Name = "Bot" });
                    _local.AssignTeams();
                    _mainMenu.Show(MainMenu.Page.None);
                    _shotWholeRink = true;
                    StartMatch(true);
                    yield return new WaitForSecondsRealtime(3f);
                    yield return Shot("arena-" + System.IO.Path.GetFileNameWithoutExtension(zip));
                    _shotWholeRink = false;
                    GoMainMenu();
                    _shotArena = null;
                    a.Unload();
                }
                UseMap(startMap);
            }

            if (want("players"))
            {
                // this PC's players screen: you (ready, working on a bot), a second person not ready yet, two bots
                GoLocalLobby();
                _local.Slots.Add(new LocalPlayers.Slot { Device = kb, Colour = 0, Symbol = 0, Name = "FancyDuck" });
                _local.Slots.Add(new LocalPlayers.Slot { Colour = 1, Symbol = 1, Name = "P2" });
                _local.AddBot(); _local.AddBot();
                _local.Slots[0].Ready = true;
                yield return new WaitForSecondsRealtime(0.8f);
                yield return Shot("players");
                OpenMatchSettings();
                yield return new WaitForSecondsRealtime(0.5f);
                yield return Shot("players-match-settings");
                // the card grids open over the players screen (it steps aside for them)
                _menus.ShowCardList();
                yield return new WaitForSecondsRealtime(1.6f);
                yield return Shot("players-card-list");
                _cardScreen.CloseGrid();
                yield return new WaitForSecondsRealtime(0.8f);
                _menus.ShowChaosCards();
                yield return new WaitForSecondsRealtime(1.6f);
                yield return Shot("players-chaos-cards");
                _cardScreen.CloseGrid();
                yield return new WaitForSecondsRealtime(0.8f);
                yield return Shot("players-grid-closed");
                // starting with Giant Nets and More Pucks: the rink behind shows them (the settings put back after)
                var wasOn = Settings.StartChaos;
                var shotChaos = new List<KeyValuePair<string, int>>();
                foreach (var c in _cards.Cards)
                    if (c.Name == "Giant Nets" || c.Name == "More Pucks") { shotChaos.Add(new KeyValuePair<string, int>(c.Id, Settings.StartChaosCount(c.Id))); Settings.SetStartChaosCount(c.Id, 1); }
                Settings.StartChaos = true;
                _menus.ShowChaosCards();
                yield return new WaitForSecondsRealtime(1.6f);
                yield return Shot("players-start-chaos");
                _cardScreen.CloseGrid();
                yield return new WaitForSecondsRealtime(0.8f);
                foreach (var kv in shotChaos) Settings.SetStartChaosCount(kv.Key, kv.Value);
                Settings.StartChaos = wasOn;
                OpenMatchSettings();
                yield return new WaitForSecondsRealtime(0.3f);
                _menus.Close();
                _local.Slots[1].Ready = true;
                yield return new WaitForSecondsRealtime(0.2f);
                yield return Shot("players-all-ready");
                _local.UnreadyAll();
                yield return new WaitForSecondsRealtime(0.2f);
                yield return Shot("players-not-ready");
                // a bot put in the bottom red place (as clicking that empty place does), not the next free one
                if (_local.Bots != null) _local.Bots.AddTo(0, 3);
                yield return new WaitForSecondsRealtime(0.3f);
                yield return Shot("players-bot-in-place");
                GoMainMenu();
            }

            if (want("swapcorner"))
            {
                // the held-cards corner (Select held) with Swap: its hands drawn over its rays, as on the card
                _local.Slots.Add(new LocalPlayers.Slot { Device = kb, Team = 0, Name = "FancyDuck" });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 1, Demo = true, Name = "Bot" });
                _mainMenu.Show(MainMenu.Page.None);
                StartMatch(true);
                yield return new WaitForSecondsRealtime(0.8f);
                var swap = _cards != null ? _cards.ById("ultrapuck.swap") : null;
                var speed = _cards != null ? _cards.ById("ultrapuck.speedup") : null;
                if (swap != null && speed != null) { _state.Players[0].Cards = new[] { swap.Index, speed.Index }; _cards.Recompute(_state); }
                var corner = Settings.CornerCards;
                Settings.CornerCards = true; // (as holding Select shows it)
                yield return new WaitForSecondsRealtime(0.4f);
                yield return Shot("swapcorner");
                Settings.CornerCards = corner;
                GoMainMenu();
                yield return new WaitForSecondsRealtime(0.5f);
            }

            if (want("hitfx"))
            {
                // the body-check effect (Cartoon FX "Hit A"), light and hard, played where two players meet, early and later on
                _local.Slots.Add(new LocalPlayers.Slot { Device = kb, Team = 0, Name = "FancyDuck" });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 1, Demo = true, Name = "Bot" });
                _mainMenu.Show(MainMenu.Page.None);
                StartMatch(true);
                yield return new WaitForSecondsRealtime(0.8f);
                var me = V.Of(_state.Players[0].Pos);
                var r = _sim.RadiusOf(_state.Players[0]).ToFloat();
                // (slowed to a tenth so the quick flash shows up frame by frame)
                Time.timeScale = 0.1f;
                foreach (var power in new[] { 0.35f, 0.6f, 1f })
                {
                    var tag = power < 0.5f ? "light" : power < 0.9f ? "medium" : "hard";
                    _effects.Particles("HitA", me + new Vector2(r, 0f), Mathf.Lerp(1f, 1.6f, (power - 0.35f) / 0.65f), null, HitHeat(power));
                    for (var f = 0; f < 6; f++)
                    {
                        yield return Shot("hitfx-" + tag + "-" + f);
                        yield return new WaitForSecondsRealtime(0.25f);
                    }
                    yield return new WaitForSecondsRealtime(4f);
                }
                foreach (var reach in new[] { 1.5f, _sim.T.ShockMax.ToFloat() })
                {
                    var tag = reach < 2f ? "small" : "full";
                    _effects.Particles("ShockwaveBlue", me, ShockFxSize(reach), _players[0].Root.transform);
                    _effects.Shockwave(_players[0].Root.transform, reach, new Color(0.45f, 0.78f, 1f), 3.5f);
                    for (var f = 0; f < 6; f++)
                    {
                        yield return Shot("shockfx-" + tag + "-" + f);
                        yield return new WaitForSecondsRealtime(0.4f);
                    }
                    yield return new WaitForSecondsRealtime(4f);
                }
                Time.timeScale = 1f;
                GoMainMenu();
                yield return new WaitForSecondsRealtime(0.5f);
            }

            if (want("startcards"))
            {
                // Start with cards: the row under Toggle cards (Speed Up and Swap chosen), then its grid (settings put back after)
                GoLocalLobby();
                _local.Slots.Add(new LocalPlayers.Slot { Device = kb, Colour = 0, Symbol = 0, Name = "FancyDuck" });
                _local.AddBot();
                var was = new List<KeyValuePair<string, bool>>();
                foreach (var c in _cards.Cards) { was.Add(new KeyValuePair<string, bool>(c.Id, Settings.StartCardOn(c.Id))); Settings.SetStartCardOn(c.Id, c.Id == "ultrapuck.speedup" || c.Id == "ultrapuck.swap"); }
                yield return new WaitForSecondsRealtime(0.5f);
                OpenMatchSettings();
                _menus.MatchTab = 1;
                _menus.ShotFocus("Start with cards");
                yield return new WaitForSecondsRealtime(0.6f);
                yield return Shot("startcards-row");
                _menus.ShowStartCards();
                yield return new WaitForSecondsRealtime(1.6f);
                yield return Shot("startcards-grid");
                // on a controller: All on / All off show the buttons that press them
                InputMode.ShotOverride = InputMode.Family.Xbox;
                yield return new WaitForSecondsRealtime(0.3f);
                yield return Shot("startcards-grid-pad");
                InputMode.ShotOverride = null;
                _cardScreen.CloseGrid();
                yield return new WaitForSecondsRealtime(0.8f);
                foreach (var kv in was) Settings.SetStartCardOn(kv.Key, kv.Value);
                _menus.Close();
                GoMainMenu();
            }

            if (want("botside"))
            {
                // only a blue player, then a click on a red place: a red bot lands there (it used to come in blue)
                GoLocalLobby();
                _local.Slots.Add(new LocalPlayers.Slot { Device = kb, Colour = 1, Symbol = 0, Name = "FancyDuck" });
                _local.AssignTeams();
                if (_local.Bots != null) _local.Bots.AddTo(0, 2);
                yield return new WaitForSecondsRealtime(0.8f);
                yield return Shot("botside");
                GoMainMenu();
            }

            if (want("online"))
            {
                // hosting (on this PC's network, no Steam): you ready, two bots; then the options panel
                HostIp();
                _local.Slots.Add(new LocalPlayers.Slot { Device = kb, Colour = 0, Symbol = 2, Name = "FancyDuck", Ready = true });
                yield return new WaitForSecondsRealtime(0.3f);
                if (_session != null) _session.Bots = 2;
                yield return new WaitForSecondsRealtime(0.8f);
                yield return Shot("online");
                _mainMenu.ShowOptions(true);
                yield return new WaitForSecondsRealtime(0.5f);
                yield return Shot("online-options");
                _mainMenu.ShowOptions(false);
                LeaveOnline(null);
                GoMainMenu();
            }

            if (want("ripple"))
            {
                // the card soaking into a player: the ripple a few moments in
                _local.Slots.Add(new LocalPlayers.Slot { Device = kb, Team = 0 });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 1, Demo = true });
                _mainMenu.Show(MainMenu.Page.None);
                StartMatch(true);
                yield return new WaitForSecondsRealtime(1.5f);
                _cardScreen.OnAbsorbed(0, new Color(0.56f, 0.83f, 0.96f));
                yield return new WaitForSecondsRealtime(0.15f);
                yield return Shot("ripple-1");
                yield return new WaitForSecondsRealtime(0.2f);
                yield return Shot("ripple-2");
                yield return new WaitForSecondsRealtime(0.3f);
                yield return Shot("ripple-3");
                GoMainMenu();
            }

            if (want("replay"))
            {
                // a goal in a match with replays on, during the replay (the skip votes in the corner)
                _local.Slots.Add(new LocalPlayers.Slot { Device = kb, Team = 0, Colour = 0 });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 1, Colour = 1, Demo = true });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 0, Colour = 0, Demo = true });
                _local.AssignTeams();
                _mainMenu.Show(MainMenu.Page.None);
                StartMatch(false);
                _sim.T.Replays = true;
                _sim.T.CelebrateTime = Tuning.ReplayCelebrateTime;
                yield return new WaitForSecondsRealtime(4f);
                var g = _map.Goals.Find(x => x.Team == 1);
                _state.PuckPos = new FixVec2((g.Min.X + g.Max.X) * Fix.Half, (g.Min.Y + g.Max.Y) * Fix.Half);
                _state.PuckVel = FixVec2.Zero;
                _state.Carrier = -1;
                _state.PassFrom = 0; _state.Touch1 = 0; _state.Touch2 = 2; // P1 shot it, set up by the bot teammate
                yield return new WaitForSecondsRealtime(1.2f); // GOAL! then the wipe in
                yield return Shot("replay-wipe");
                yield return new WaitForSecondsRealtime(4f); // into the replay
                yield return Shot("replay");
                GoMainMenu();
            }

            if (want("laser"))
            {
                // Laser Sights: everyone holds it, you (red, standing still) with three bots; a few moments where one of
                // red's is charging a shot (only your own team sees the laser)
                _local.Slots.Clear();
                _local.Slots.Add(new LocalPlayers.Slot { Device = kb, Team = 0, Colour = 0 });
                for (var bb = 1; bb < 4; bb++) _local.Slots.Add(new LocalPlayers.Slot { Team = bb & 1, Colour = bb & 1, Demo = true, Name = "Bot" });
                _local.AssignTeams();
                _mainMenu.Show(MainMenu.Page.None);
                StartMatch(false);
                while (_state != null && _state.Phase == Phase.Countdown) yield return null;
                var taken = 0;
                for (var wait = 0f; wait < 40f && taken < 3; wait += Time.unscaledDeltaTime)
                {
                    if (_state == null) break;
                    foreach (var q in _state.Players) q.Stats.LaserSight = 1;
                    if (_state.Phase == Phase.Play && _state.Carrier >= 0 && _state.Players[_state.Carrier].Team == 0 && _state.Players[_state.Carrier].Charge > Fix.Ratio(1, 10))
                    {
                        yield return Shot("laser-" + (++taken));
                        yield return new WaitForSecondsRealtime(1.5f);
                        wait += 1.5f;
                    }
                    else yield return null;
                }
                Debug.Log("Ultra Puck: laser shots " + taken + ", phase " + (_state != null ? _state.Phase.ToString() : "none"));
                GoMainMenu();
            }

            yield return ProfileShots(want, kb);

            if (want("countdown"))
            {
                // the countdown (3), START as play begins, then the scoreboard (View / Tab held)
                _local.Slots.Clear();
                _local.Slots.Add(new LocalPlayers.Slot { Device = kb, Team = 0, Colour = 0 });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 0, Colour = 0, Demo = true });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 1, Colour = 1, Demo = true });
                _local.AssignTeams();
                _mainMenu.Show(MainMenu.Page.None);
                StartMatch(false);
                _shotNoInput = true;
                yield return new WaitForSecondsRealtime(0.25f);
                yield return Shot("countdown");
                while (_state != null && _state.Phase == Phase.Countdown) yield return null;
                yield return new WaitForSecondsRealtime(0.2f);
                yield return Shot("start");
                _state.Players[0].Cards = new[] { 0, 1, 1 };
                _state.Players[2].Cards = new[] { 2 };
                // more cards, so the corner list's little cards show a few colours (a duplicate, a chaos card)
                int Idx(string id) { var c = _cards != null ? _cards.ById(id) : null; return c != null ? c.Index : 0; }
                _state.Players[0].Cards = new[] { 0, 1, 1, Idx("ultrapuck.lasersight"), Idx("ultrapuck.wavedash") };
                _state.Players[1].Cards = new[] { Idx("ultrapuck.portalgun") };
                _state.Players[2].Cards = new[] { 2, Idx("ultrapuck.morepucks") };
                _state.Players[0].Goals = 2; _state.Players[1].Assists = 1; _state.Players[2].Saves = 3; _state.Players[2].Bumps = 2;
                _state.Score[0] = 2; _state.Score[1] = 1;
                _shotBoard = true;
                yield return new WaitForSecondsRealtime(0.3f);
                yield return Shot("scoreboard");
                _shotBoard = false;
                _shotNoInput = false;
                GoMainMenu();
            }

            if (want("gameover"))
            {
                // after the match: everyone's stats, the MVP and the least useful player
                _local.Slots.Clear();
                _local.Slots.Add(new LocalPlayers.Slot { Device = kb, Team = 0, Colour = 0 });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 0, Colour = 0, Demo = true });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 1, Colour = 1, Demo = true });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 1, Colour = 1, Demo = true });
                _local.AssignTeams();
                _mainMenu.Show(MainMenu.Page.None);
                StartMatch(false);
                yield return new WaitForSecondsRealtime(1f);
                int[,] st = { { 3, 1, 0, 4 }, { 1, 2, 1, 2 }, { 2, 0, 3, 1 }, { 0, 0, 0, 0 } };
                for (var i = 0; i < 4 && i < _state.Players.Length; i++)
                {
                    var p = _state.Players[i];
                    p.Goals = st[i, 0]; p.Assists = st[i, 1]; p.Saves = st[i, 2]; p.Bumps = st[i, 3];
                }
                _state.Score[0] = 4; _state.Score[1] = 2;
                _state.LastScorer = 0;
                _state.Phase = Phase.GameOver;
                yield return new WaitForSecondsRealtime(0.6f);
                yield return Shot("gameover");
                // the pause menu's match settings: add a bot to either team
                _menus.OpenPause("Match");
                _menus.OpenMatch();
                yield return new WaitForSecondsRealtime(0.6f);
                yield return Shot("match-settings");
                _menus.Close();
                GoMainMenu();
                // the players screen: the leaving bar (top left) and a "left the game" pop-up (top right)
                GoLocalLobby();
                Hud.ShotLeaving = 0.6f;
                Toasts.Show("Sam left the game. Back to the lobby.");
                yield return new WaitForSecondsRealtime(0.8f);
                yield return Shot("toast-leaving");
                Hud.ShotLeaving = 0f;
                GoMainMenu();
            }

            if (want("pairing"))
            {
                // a virtual controller next to the keyboard: with shared controls they're both player 1; a second
                // controller is player 2. Logged and pictured on the players screen.
                var pad1 = UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.Gamepad>("Test Controller 1");
                var pad2 = UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.Gamepad>("Test Controller 2");
                GoLocalLobby();
                _local.JoinDevice(kb);
                _local.PairDevices();
                _local.JoinDevice(pad2); // pad1 went to player 1, so this one is a new player
                _local.PairDevices();
                for (var k = 0; k < _local.Slots.Count; k++) Debug.Log("Ultra Puck pairing: P" + (k + 1) + " = " + _local.Slots[k].Label);
                yield return new WaitForSecondsRealtime(0.8f);
                yield return Shot("pairing");
                GoMainMenu();
                UnityEngine.InputSystem.InputSystem.RemoveDevice(pad1);
                UnityEngine.InputSystem.InputSystem.RemoveDevice(pad2);
            }

            if (want("countdown"))
            {
                // a local match starting: 3, 2, 1
                _local.Slots.Add(new LocalPlayers.Slot { Device = kb, Team = 0, Colour = 0 });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 1, Colour = 1, Demo = true });
                _local.AssignTeams();
                _mainMenu.Show(MainMenu.Page.None);
                StartMatch(false);
                yield return new WaitForSecondsRealtime(0.25f);
                yield return Shot("countdown-3");
                yield return new WaitForSecondsRealtime(1.7f);
                yield return Shot("countdown-1");
                GoMainMenu();
            }

            if (want("padguess"))
            {
                // two controllers drop out of a match and one comes back as a new one, to the wrong player; then it's passed on
                var padA = UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.Gamepad>("Test Controller A");
                var padB = UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.Gamepad>("Test Controller B");
                _local.Slots.Add(new LocalPlayers.Slot { Device = padA, Team = 0, Colour = 0, Name = "Alex" });
                _local.Slots.Add(new LocalPlayers.Slot { Device = padB, Team = 1, Colour = 1, Name = "Sam" });
                _local.AssignTeams();
                _mainMenu.Show(MainMenu.Page.None);
                StartMatch(false);
                yield return new WaitForSecondsRealtime(1f);
                UnityEngine.InputSystem.InputSystem.RemoveDevice(padA);
                UnityEngine.InputSystem.InputSystem.RemoveDevice(padB);
                var padC = UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.Gamepad>("Test Controller C");
                _local.TakeBack(padC);
                yield return new WaitForSecondsRealtime(0.5f);
                yield return Shot("padguess-claimed");
                _local.PassOn(padC);
                yield return new WaitForSecondsRealtime(0.5f);
                yield return Shot("padguess-passed-on");
                UnityEngine.InputSystem.InputSystem.RemoveDevice(padC);
                GoMainMenu();
            }

            if (want("touch") && TouchControls.Pad != null)
            {
                // phones (run with ULTRAPUCK_TOUCH=1): the on-screen stick and buttons in a match, then in the menus
                _local.Slots.Add(new LocalPlayers.Slot { Device = TouchControls.Pad, Team = 0, Colour = 0 });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 1, Colour = 1, Demo = true });
                _local.AssignTeams();
                _mainMenu.Show(MainMenu.Page.None);
                StartMatch(false);
                yield return new WaitForSecondsRealtime(4.5f);
                yield return Shot("touch-match-0");
                TouchControls.ShotStick = new Vector2(0.7f, -0.45f); // the stick pushed up and right, Shoot held
                TouchControls.ShotHeld = 1;
                yield return new WaitForSecondsRealtime(0.1f);
                yield return Shot("touch-match-1");
                TouchControls.ShotStick = null;
                TouchControls.ShotHeld = 0;
                GoMainMenu();
                yield return new WaitForSecondsRealtime(0.5f);
                yield return Shot("touch-menu");
            }

            if (want("goal"))
            {
                // the puck put in the blue net: the explosion a moment in, and a little later
                _local.Slots.Add(new LocalPlayers.Slot { Device = kb, Team = 0, Colour = 0 });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 1, Colour = 1, Demo = true });
                _local.AssignTeams();
                _mainMenu.Show(MainMenu.Page.None);
                StartMatch(false);
                yield return new WaitForSecondsRealtime(3.5f);
                var g = _map.Goals.Find(x => x.Team == 1);
                _state.Carrier = -1;
                _state.PuckPos = new FixVec2((g.Min.X + g.Max.X) * Fix.Half, (g.Min.Y + g.Max.Y) * Fix.Half);
                _state.PuckVel = FixVec2.Zero;
                yield return new WaitForSecondsRealtime(0.18f);
                yield return Shot("goal-1");
                yield return new WaitForSecondsRealtime(0.25f);
                yield return Shot("goal-2");
                GoMainMenu();
            }

            if (want("finalgoal"))
            {
                // the goal that wins the match, with goal replays on: confetti and fireworks first, then its replay,
                // then the end of the match (pictures along the way; the log says what's on screen)
                _local.Slots.Add(new LocalPlayers.Slot { Device = kb, Team = 0, Colour = 0 });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 1, Colour = 1, Demo = true });
                _local.AssignTeams();
                _mainMenu.Show(MainMenu.Page.None);
                StartMatch(false);
                _sim.T.Replays = true;
                _sim.T.CelebrateTime = Tuning.ReplayCelebrateTime;
                _sim.T.CardsAfterGoals = false;
                _sim.T.TimeLimit = Fix.Zero; // (first a match to a score, whatever the saved setting)
                if (_sim.T.GoalsToWin <= 0) _sim.T.GoalsToWin = 5;
                yield return new WaitForSecondsRealtime(4f);
                _state.Score[0] = _sim.T.GoalsToWin - 1;
                var fg = _map.Goals.Find(x => x.Team == 1);
                _state.Carrier = -1;
                _state.PuckPos = new FixVec2((fg.Min.X + fg.Max.X) * Fix.Half, (fg.Min.Y + fg.Max.Y) * Fix.Half);
                _state.PuckVel = FixVec2.Zero;
                var began = Time.realtimeSinceStartup;
                foreach (var at in new[] { 2f, 6f, 9.5f, 12f, 16f, 20.5f })
                {
                    while (Time.realtimeSinceStartup - began < at) yield return null;
                    Debug.Log("Ultra Puck final goal at " + at + " s: phase " + _state.Phase + ", replay " + (_replay != null) + ", wipe " + _wipe.Active + ", confetti " + _celebration.Active);
                    yield return Shot("finalgoal-" + at.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture));
                }
                GoMainMenu();
                yield return new WaitForSecondsRealtime(1f);

                // then a timed match that runs out of time 1 : 0: confetti, its last goal again, then the stats
                _local.Slots.Add(new LocalPlayers.Slot { Device = kb, Team = 0, Colour = 0 });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 1, Colour = 1, Demo = true });
                _local.AssignTeams();
                _mainMenu.Show(MainMenu.Page.None);
                StartMatch(false);
                _sim.T.Replays = true;
                _sim.T.CelebrateTime = Tuning.ReplayCelebrateTime;
                _sim.T.CardsAfterGoals = false;
                _sim.T.TimeLimit = Fix.FromInt(300);
                _state.Clock = _sim.T.TimeLimit;
                yield return new WaitForSecondsRealtime(4f);
                var tg = _map.Goals.Find(x => x.Team == 1);
                _state.Carrier = -1;
                _state.PuckPos = new FixVec2((tg.Min.X + tg.Max.X) * Fix.Half, (tg.Min.Y + tg.Max.Y) * Fix.Half);
                _state.PuckVel = FixVec2.Zero;
                yield return new WaitForSecondsRealtime(3.5f); // (long enough after the goal for it to be kept)
                if (_state.Phase == Phase.Scored) _state.PhaseTime = Fix.Ratio(1, 10); // (no need to sit through its replay)
                var waited = Time.realtimeSinceStartup;
                while (_state.Phase != Phase.Play && Time.realtimeSinceStartup - waited < 10f) yield return null;
                _state.Clock = Fix.Ratio(1, 5);
                began = Time.realtimeSinceStartup;
                foreach (var at in new[] { 2f, 7.5f, 10f, 18f })
                {
                    while (Time.realtimeSinceStartup - began < at) yield return null;
                    Debug.Log("Ultra Puck time up at " + at + " s: phase " + _state.Phase + ", score " + _state.Score[0] + ":" + _state.Score[1] + ", replay " + (_replay != null) + ", wipe " + _wipe.Active + ", confetti " + _celebration.Active + ", stats held " + _hud.HoldStats);
                    yield return Shot("timeup-" + at.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture));
                }
                GoMainMenu();
            }

            if (want("cards"))
            {
                // a card pick with 4 and with 5 offered: they should fan out in an arc
                foreach (var count in new[] { 4, 5 })
                {
                    _local.Slots.Add(new LocalPlayers.Slot { Device = kb, Team = 0 });
                    _mainMenu.Show(MainMenu.Page.None);
                    StartMatch(true);
                    _sim.T.CardsOffered = count;
                    yield return new WaitForSecondsRealtime(0.8f);
                    PickACard();
                    if (count == 4 && _cards != null && _state.Players.Length > 0)
                    {
                        // the newest cards, so their faces get looked at
                        var ids = new[] { "ultrapuck.icetrail", "ultrapuck.friendlyfire", "ultrapuck.counter", "ultrapuck.loyal" };
                        var offer = new List<int>();
                        foreach (var id in ids) { var c = _cards.ById(id); if (c != null) offer.Add(c.Index); }
                        _state.Players[0].Offer = offer.ToArray();
                    }
                    yield return new WaitForSecondsRealtime(2.2f);
                    yield return Shot("cards-" + count);
                    GoMainMenu();
                    yield return new WaitForSecondsRealtime(0.5f);
                }
            }

            if (want("rinkmaker"))
            {
                // the rink maker: the Custom Rinks screen, making a rink (a pillar, a bump, some stray ice), testing it,
                // and the rink screen's Custom Rinks (LB / RB)
                OpenCustomRinks();
                yield return new WaitForSecondsRealtime(0.8f);
                yield return Shot("rinkmaker-library");
                _maker.CloseLibrary();
                var plan = RinkPlan.Starter();
                plan.Name = "Pillar Park";
                for (var cy = 4; cy < 8; cy++) for (var cx = -3; cx < 3; cx++) plan.SetIce(cx, cy, false);
                for (var cy = 13; cy < 17; cy++) for (var cx = -7; cx < 7; cx++) plan.SetIce(cx, cy, true);
                for (var cy = 18; cy < 21; cy++) for (var cx = 30; cx < 34; cx++) plan.SetIce(cx, cy, true);
                // wall lines: a mirrored L in each half, and a short divider in front of each net
                foreach (var side in new[] { -1, 1 })
                {
                    for (var x = 8; x < 14; x++) plan.SetWall(side < 0 ? -x - 1 : x, -6, false, true);
                    for (var y = -6; y < -2; y++) plan.SetWall(side * 14, y, true, true);
                    for (var y = 5; y < 9; y++) plan.SetWall(side * 17, y, true, true);
                }
                EditRink(plan, null);
                yield return new WaitForSecondsRealtime(1.2f);
                yield return Shot("rinkmaker-edit");
                TestRink(plan, kb);
                yield return new WaitForSecondsRealtime(3f);
                yield return Shot("rinkmaker-test");
                BackToMaker();
                yield return new WaitForSecondsRealtime(0.8f);
                yield return Shot("rinkmaker-back");
                // saved (only with ULTRAPUCK_RINK_DIR set: a screenshot run doesn't touch the real folder), and an unfinished one
                if (!string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable("ULTRAPUCK_RINK_DIR")))
                {
                    CustomRinks.Save(plan, null);
                    var half = RinkPlan.Starter();
                    half.Name = "Half Done";
                    half.Nets[1].Placed = false;
                    CustomRinks.Save(half, null);
                }
                MakerClosed();
                yield return new WaitForSecondsRealtime(0.8f);
                yield return Shot("rinkmaker-saved");
                _maker.CloseLibrary();
                GoMainMenu();
                yield return new WaitForSecondsRealtime(0.5f);
                _local.Slots.Add(new LocalPlayers.Slot { Device = kb, Team = 0 });
                GoLocalLobby();
                _play.Open(PlayScreens.Page.Map);
                yield return new WaitForSecondsRealtime(0.8f);
                yield return Shot("rinkmaker-rinkscreen");
                OpenCustomPick();
                _play.Open(PlayScreens.Page.Custom);
                yield return new WaitForSecondsRealtime(0.8f);
                yield return Shot("rinkmaker-pick");
                _maker.CloseLibrary();
                GoMainMenu();
                yield return new WaitForSecondsRealtime(0.5f);
            }

            if (want("editor"))
            {
                // free play's card editor, two a row, on the bottom row (the raised card stays on screen) and
                // three a row; the controls down the left side
                _local.Slots.Add(new LocalPlayers.Slot { Device = kb, Team = 0 });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 1, Colour = 1, Demo = true }); // (a bot: "{swapmenu} Next player" shows)
                _mainMenu.Show(MainMenu.Page.None);
                StartMatch(true);
                yield return new WaitForSecondsRealtime(0.8f);
                EditCards();
                yield return new WaitForSecondsRealtime(1.2f);
                _cardScreen.ShotGrid(2, 3);
                yield return new WaitForSecondsRealtime(1.2f);
                yield return Shot("editor-2");
                _cardScreen.ShotGrid(3, 4);
                yield return new WaitForSecondsRealtime(1.2f);
                yield return Shot("editor-3");
                GoMainMenu();
                yield return new WaitForSecondsRealtime(0.5f);
            }

            if (want("watchhold"))
            {
                // the other team picking on its own: the one watched picks, their hand stays up (the pick lit) while
                // their teammate's pick comes in at the side
                _local.Slots.Add(new LocalPlayers.Slot { Device = kb, Team = 0, Name = "FancyDuck" });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 1, Demo = true, Name = "Bot" });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 1, Demo = true, Name = "Bot" });
                _mainMenu.Show(MainMenu.Page.None);
                StartMatch(true);
                _sim.T.CardsOffered = 3;
                yield return new WaitForSecondsRealtime(0.8f);
                _sim.StartPicking(_state, new[] { 1, 2 });
                _state.Players[2].Rerolls = 2; // (a bot waits longer after re-rolls: the teammate picks a few seconds later)
                for (var k = 1; k <= 8; k++)
                {
                    yield return new WaitForSecondsRealtime(0.7f);
                    yield return Shot("watchhold-" + k);
                }
                GoMainMenu();
                yield return new WaitForSecondsRealtime(0.5f);
            }

            if (want("minis"))
            {
                // others' picks at the side: you choosing while bots on both teams pick (theirs come in small, your
                // teammates' on the left, the other team's on the right), one clicked up to full size, and the other
                // team picking on its own (nothing dealt to watch, just who's choosing and their picks)
                _local.Slots.Add(new LocalPlayers.Slot { Device = kb, Team = 0, Name = "FancyDuck" });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 0, Demo = true, Name = "Bot" });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 1, Demo = true, Name = "Bot" });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 1, Demo = true, Name = "Bot" });
                _mainMenu.Show(MainMenu.Page.None);
                StartMatch(true);
                _sim.T.CardsOffered = 3;
                yield return new WaitForSecondsRealtime(0.8f);
                _sim.StartPicking(_state, new[] { 0, 1, 2, 3 });
                yield return new WaitForSecondsRealtime(3.5f);
                yield return Shot("minis-choosing");
                _cardScreen.ShotBigMini();
                yield return new WaitForSecondsRealtime(1f);
                yield return Shot("minis-big");
                _cardScreen.ShotBigMini();
                _cardScreen.ShotConfirm = true;
                yield return new WaitForSecondsRealtime(3f);
                _sim.StartPicking(_state, new[] { 2, 3 });
                yield return new WaitForSecondsRealtime(1.2f);
                yield return Shot("minis-watching");
                yield return new WaitForSecondsRealtime(2.5f);
                yield return Shot("minis-watching-2");
                GoMainMenu();
                yield return new WaitForSecondsRealtime(0.5f);
            }

            if (want("pickcounts"))
            {
                // cards held, shown as have/max: Choose's deck, the free-play editor, and the card lists held up
                // over a hand (View / Tab)
                var choose = _cards != null ? _cards.ById("ultrapuck.choose") : null;
                _local.Slots.Add(new LocalPlayers.Slot { Device = kb, Team = 0, Name = "One" });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 1, Demo = true, Name = "Bot" });
                _mainMenu.Show(MainMenu.Page.None);
                StartMatch(true);
                _sim.T.CardsOffered = 5; // a fanned hand: the badges lean with the cards
                _sim.T.ChaosPerMille = 0;
                yield return new WaitForSecondsRealtime(0.8f);
                var give = new List<int>();
                foreach (var id in new[] { "ultrapuck.doubledash", "ultrapuck.speedup", "ultrapuck.speedup", "ultrapuck.quickrecharge", "ultrapuck.powershot" })
                { var c = _cards.ById(id); if (c != null) give.Add(c.Index); }
                _state.Players[0].Cards = give.ToArray();
                var theirs = new List<int>();
                foreach (var id in new[] { "ultrapuck.heavyweight", "ultrapuck.shockwave" }) { var c = _cards.ById(id); if (c != null) theirs.Add(c.Index); }
                if (_state.Players.Length > 1) _state.Players[1].Cards = theirs.ToArray();
                _cards.Recompute(_state);
                _sim.StartPicking(_state, new[] { 0 });
                if (choose != null)
                {
                    var offer = new List<int>(_state.Players[0].Offer);
                    offer.Remove(choose.Index);
                    offer[Mathf.Min(1, offer.Count - 1)] = choose.Index;
                    _state.Players[0].Offer = offer.ToArray();
                }
                yield return new WaitForSecondsRealtime(1.2f);
                yield return Shot("pickcounts-hand");
                _shotPickBoard = true;
                yield return new WaitForSecondsRealtime(0.2f);
                yield return Shot("pickcounts-held");
                _shotPickBoard = false;
                GoMainMenu();
                yield return new WaitForSecondsRealtime(1.5f);
                // Choose's deck, put straight in (the pick itself needs input, which a screenshot run doesn't have)
                _local.Slots.Add(new LocalPlayers.Slot { Device = kb, Team = 0, Name = "One" });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 1, Demo = true, Name = "Bot" });
                _mainMenu.Show(MainMenu.Page.None);
                StartMatch(true);
                _sim.T.ChaosPerMille = 0;
                yield return new WaitForSecondsRealtime(0.8f);
                _state.Players[0].Cards = give.ToArray();
                _cards.Recompute(_state);
                _sim.StartPicking(_state, new[] { 0 });
                _state.Players[0].Offer = _cards.DeckOffer(_state, 0, _sim.T.CardsOff);
                _state.Players[0].PickKind = 1;
                _state.Players[0].PickHeld = true;
                yield return new WaitForSecondsRealtime(2.5f);
                yield return Shot("pickcounts-deck");
                GoMainMenu();
                yield return new WaitForSecondsRealtime(1.5f);
                // free play's editor with the same cards
                _local.Slots.Add(new LocalPlayers.Slot { Device = kb, Team = 0, Name = "One" });
                _mainMenu.Show(MainMenu.Page.None);
                StartMatch(true);
                yield return new WaitForSecondsRealtime(0.8f);
                _state.Players[0].Cards = give.ToArray();
                _cards.Recompute(_state);
                EditCards();
                yield return new WaitForSecondsRealtime(1.5f);
                yield return Shot("pickcounts-editor");
                GoMainMenu();
                yield return new WaitForSecondsRealtime(0.5f);
            }

            if (want("coopchoose"))
            {
                // two people on this PC on one team: the first takes Choose, and their deck comes up before the second's hand
                var choose = _cards != null ? _cards.ById("ultrapuck.choose") : null;
                _local.Slots.Add(new LocalPlayers.Slot { Device = kb, Team = 0, Name = "One" });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 0, Name = "Two" });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 1, Demo = true, Name = "Bot" });
                _mainMenu.Show(MainMenu.Page.None);
                StartMatch(true);
                _sim.T.CardsOffered = 3;
                _sim.T.ChaosPerMille = 0;
                yield return new WaitForSecondsRealtime(0.8f);
                _sim.StartPicking(_state, new[] { 0, 1 });
                if (choose != null)
                {
                    var offer = new List<int>(_state.Players[0].Offer);
                    offer.Remove(choose.Index);
                    offer[Mathf.Min(1, offer.Count - 1)] = choose.Index;
                    _state.Players[0].Offer = offer.ToArray();
                }
                yield return new WaitForSecondsRealtime(1.2f);
                _cardScreen.ShotConfirm = true;
                yield return new WaitForSecondsRealtime(2.5f);
                yield return Shot("coopchoose-deck");
                GoMainMenu();
                yield return new WaitForSecondsRealtime(0.5f);
                // and Double Card: its two cards before the second person's hand
                var dbl2 = _cards != null ? _cards.ById("ultrapuck.doublecard") : null;
                _local.Slots.Add(new LocalPlayers.Slot { Device = kb, Team = 0, Name = "One" });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 0, Name = "Two" });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 1, Demo = true, Name = "Bot" });
                _mainMenu.Show(MainMenu.Page.None);
                StartMatch(true);
                _sim.T.CardsOffered = 3;
                _sim.T.ChaosPerMille = 0;
                yield return new WaitForSecondsRealtime(0.8f);
                _sim.StartPicking(_state, new[] { 0, 1 });
                if (dbl2 != null)
                {
                    var offer = new List<int>(_state.Players[0].Offer);
                    offer.Remove(dbl2.Index);
                    offer[Mathf.Min(1, offer.Count - 1)] = dbl2.Index;
                    _state.Players[0].Offer = offer.ToArray();
                }
                yield return new WaitForSecondsRealtime(1.2f);
                _cardScreen.ShotConfirm = true;
                yield return new WaitForSecondsRealtime(2.2f);
                yield return Shot("coopdouble-gifts");
                GoMainMenu();
                yield return new WaitForSecondsRealtime(0.5f);
            }

            if (want("held"))
            {
                // picked before a teammate: your cards stay (the one taken lit, the rest dimmed) while a bot teammate
                // takes Double Card (its two cards stacked at the side); then you take Double Card (its two cards
                // dealt straight away)
                var dbl = _cards != null ? _cards.ById("ultrapuck.doublecard") : null;
                _local.Slots.Add(new LocalPlayers.Slot { Device = kb, Team = 0, Name = "FancyDuck" });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 0, Demo = true, Name = "Bot" });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 1, Demo = true, Name = "Bot" });
                _mainMenu.Show(MainMenu.Page.None);
                StartMatch(true);
                _sim.T.CardsOffered = 3;
                yield return new WaitForSecondsRealtime(0.8f);
                _sim.StartPicking(_state, new[] { 0, 1 });
                if (dbl != null) _state.Players[1].Offer = new[] { dbl.Index };
                yield return new WaitForSecondsRealtime(1.0f);
                _cardScreen.ShotConfirm = true;
                yield return new WaitForSecondsRealtime(0.6f);
                yield return Shot("held-waiting");
                yield return new WaitForSecondsRealtime(0.7f);
                yield return Shot("held-teammate-double");
                _cardScreen.ShotBigMini(); // (their two cards side by side, full size)
                yield return new WaitForSecondsRealtime(0.35f);
                yield return Shot("held-double-big");
                _cardScreen.ShotBigMini();
                yield return new WaitForSecondsRealtime(3f);
                if (dbl != null)
                {
                    _sim.T.ChaosPerMille = 0; // (three cards, no chaos card on top)
                    _sim.StartPicking(_state, new[] { 0 });
                    var offer = new List<int>(_state.Players[0].Offer);
                    if (!offer.Contains(dbl.Index)) offer[Mathf.Min(1, offer.Count - 1)] = dbl.Index; // in the middle, where the focus starts
                    else { offer.Remove(dbl.Index); offer.Insert(Mathf.Min(1, offer.Count), dbl.Index); }
                    _state.Players[0].Offer = offer.ToArray();
                    yield return new WaitForSecondsRealtime(2.2f);
                    _cardScreen.ShotConfirm = true;
                    yield return new WaitForSecondsRealtime(1.0f);
                    yield return Shot("held-double-gifts");
                }
                GoMainMenu();
                yield return new WaitForSecondsRealtime(0.5f);
            }

            if (want("purify"))
            {
                // Purification flying into the corner of a pick (its green healing aura, no glitch)
                _local.Slots.Clear();
                _local.Slots.Add(new LocalPlayers.Slot { Device = kb, Team = 0 });
                _mainMenu.Show(MainMenu.Page.None);
                StartMatch(true);
                _sim.T.CardsOffered = 3;
                yield return new WaitForSecondsRealtime(0.8f);
                PickACard();
                if (_cards != null && _state.Players.Length > 0)
                {
                    var offer = new List<int>();
                    foreach (var id in new[] { "ultrapuck.momentum", "ultrapuck.loyal", "ultrapuck.portalgun", "ultrapuck.purification" }) { var c = _cards.ById(id); if (c != null) offer.Add(c.Index); }
                    _state.Players[0].Offer = offer.ToArray();
                }
                yield return new WaitForSecondsRealtime(2.2f);
                yield return Shot("purify-1");
                yield return new WaitForSecondsRealtime(0.8f);
                yield return Shot("purify-2");
                GoMainMenu();
            }

            if (want("lag"))
            {
                // online lag: a player whose controls aren't arriving, dimmed with a black line through them
                _local.Slots.Clear();
                _local.Slots.Add(new LocalPlayers.Slot { Device = kb, Team = 0 });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 1, Demo = true, Name = "Bot" });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 0, Demo = true, Name = "Bot" });
                _mainMenu.Show(MainMenu.Page.None);
                StartMatch(true);
                yield return new WaitForSecondsRealtime(2.5f);
                for (var k = 1; k < 30; k++) { _state.Players[1].Lagging = true; yield return null; }
                yield return Shot("lag");
                GoMainMenu();
            }

            if (want("newmap"))
            {
                // New Map on offer, then the match moved to another rink (the face-off on it)
                _local.Slots.Clear();
                _local.Slots.Add(new LocalPlayers.Slot { Device = kb, Team = 0 });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 1, Demo = true, Name = "Bot" });
                _mainMenu.Show(MainMenu.Page.None);
                StartMatch(true);
                _sim.T.CardsOffered = 3;
                yield return new WaitForSecondsRealtime(0.8f);
                PickACard();
                if (_cards != null && _state.Players.Length > 0)
                {
                    var offer = new List<int>();
                    foreach (var id in new[] { "ultrapuck.momentum", "ultrapuck.loyal", "ultrapuck.portalgun", "ultrapuck.newmap" }) { var c = _cards.ById(id); if (c != null) offer.Add(c.Index); }
                    _state.Players[0].Offer = offer.ToArray();
                }
                yield return new WaitForSecondsRealtime(2.2f);
                yield return Shot("newmap-1");
                _state.Players[0].Offer = new int[0];
                _sim.NewMap(_state);
                _sim.FaceOff(_state);
                _prev = _state.Clone();
                yield return new WaitForSecondsRealtime(2.5f);
                yield return Shot("newmap-2");
                GoMainMenu();
            }

            if (want("chaos"))
            {
                // chaos cards: Giant Nets flying into the corner of a pick (a hand of three and the chaos card last), in free play's card
                // editor grid, then held, with both nets twice as wide
                _local.Slots.Add(new LocalPlayers.Slot { Device = kb, Team = 0 });
                _mainMenu.Show(MainMenu.Page.None);
                StartMatch(true);
                _sim.T.CardsOffered = 3;
                yield return new WaitForSecondsRealtime(0.8f);
                PickACard();
                var wide = _cards != null ? _cards.ById("ultrapuck.widenets") : null;
                // "pureBlack" on More Pucks for this run only (beside Giant Nets without it, to compare)
                var oled = _cards != null ? _cards.ById("ultrapuck.morepucks") : null;
                var wasBlack = oled != null && oled.PureBlack;
                if (oled != null) oled.PureBlack = true;
                if (wide != null && _state.Players.Length > 0)
                {
                    var offer = new List<int>();
                    foreach (var id in new[] { "ultrapuck.momentum", "ultrapuck.loyal", "ultrapuck.portalgun", "ultrapuck.widenets" }) { var c = _cards.ById(id); if (c != null) offer.Add(c.Index); }
                    _state.Players[0].Offer = offer.ToArray();
                }
                // the chaos card on its way down from the top
                yield return new WaitForSecondsRealtime(1.2f);
                yield return Shot("chaos-drop");
                yield return new WaitForSecondsRealtime(1.0f);
                // eight moments half a second apart: calm most of the time, a twitch now and then
                for (var k = 1; k <= 8; k++)
                {
                    yield return Shot("chaos-pick-" + k);
                    yield return new WaitForSecondsRealtime(0.5f);
                }
                GoMainMenu();
                yield return new WaitForSecondsRealtime(0.5f);
                _local.Slots.Add(new LocalPlayers.Slot { Device = kb, Team = 0 });
                _mainMenu.Show(MainMenu.Page.None);
                StartMatch(true);
                yield return new WaitForSecondsRealtime(0.8f);
                EditCards();
                yield return new WaitForSecondsRealtime(1.2f);
                _cardScreen.ShotGrid(3, 999);
                yield return new WaitForSecondsRealtime(1.2f);
                yield return Shot("chaos-editor");
                if (oled != null) oled.PureBlack = wasBlack;
                GoMainMenu();
                yield return new WaitForSecondsRealtime(0.5f);
                _local.Slots.Add(new LocalPlayers.Slot { Device = kb, Team = 0 });
                _mainMenu.Show(MainMenu.Page.None);
                StartMatch(true);
                yield return new WaitForSecondsRealtime(2f);
                yield return Shot("chaos-nets-before");
                if (wide != null && _state.Players.Length > 0) { _sim.GiveCard(_state, _state.Players[0], wide.Index); _cards.Recompute(_state); }
                yield return new WaitForSecondsRealtime(1.2f);
                yield return Shot("chaos-nets");
                // Giant Nets stacks: a second copy, three times as wide
                if (wide != null && _state.Players.Length > 0) { _sim.GiveCard(_state, _state.Players[0], wide.Index); _cards.Recompute(_state); }
                yield return new WaitForSecondsRealtime(1.2f);
                yield return Shot("chaos-nets-3x");
                // More Pucks: an extra puck beside the kick-off spot
                var more = _cards != null ? _cards.ById("ultrapuck.morepucks") : null;
                if (more != null && _state.Players.Length > 0) { _sim.GiveCard(_state, _state.Players[0], more.Index); _cards.Recompute(_state); _sim.ResetPuck(_state); }
                yield return new WaitForSecondsRealtime(1.2f);
                yield return Shot("chaos-pucks");
                // two copies: three pucks, one on the spot and one either side
                if (more != null && _state.Players.Length > 0) { _sim.GiveCard(_state, _state.Players[0], more.Index); _cards.Recompute(_state); _sim.ResetPuck(_state); }
                yield return new WaitForSecondsRealtime(1.2f);
                yield return Shot("chaos-pucks-3");
                GoMainMenu();
                yield return new WaitForSecondsRealtime(0.5f);
            }

            if (want("chaosfree"))
            {
                // up goes to the chaos card in the corner; taking it, the rest of the hand is still yours to pick from
                _local.Slots.Add(new LocalPlayers.Slot { Device = kb, Team = 0 });
                _mainMenu.Show(MainMenu.Page.None);
                StartMatch(true);
                _sim.T.CardsOffered = 3;
                yield return new WaitForSecondsRealtime(0.8f);
                PickACard();
                if (_cards != null && _state.Players.Length > 0)
                {
                    var offer = new List<int>();
                    foreach (var id in new[] { "ultrapuck.rage", "ultrapuck.speedup", "ultrapuck.featherweight", "ultrapuck.widenets" }) { var c = _cards.ById(id); if (c != null) offer.Add(c.Index); }
                    _state.Players[0].Offer = offer.ToArray();
                }
                yield return new WaitForSecondsRealtime(2.2f);
                yield return Shot("chaosfree-hand");
                _cardScreen.ShotUp();
                yield return new WaitForSecondsRealtime(0.8f);
                yield return Shot("chaosfree-up");
                _cardScreen.ShotConfirm = true;
                yield return new WaitForSecondsRealtime(0.3f);
                yield return Shot("chaosfree-flying");
                yield return new WaitForSecondsRealtime(0.2f);
                // (the pick handed to the game directly: a screenshot run's window may not have the keyboard)
                if (_state.Phase == Phase.Picking && _state.Players[0].Offer.Length == 4) { var inp = new PlayerInput[_state.Players.Length]; inp[0].Pick = 4; _sim.Step(_state, inp); }
                yield return new WaitForSecondsRealtime(2.5f);
                yield return Shot("chaosfree-after");
                GoMainMenu();
                yield return new WaitForSecondsRealtime(0.5f);
            }

            if (want("freematch"))
            {
                // free play's pause menu: Match settings, with just Cards and Misc (Uncapped hits, Knocked flying)
                _local.Slots.Add(new LocalPlayers.Slot { Device = kb, Team = 0 });
                _mainMenu.Show(MainMenu.Page.None);
                StartMatch(true);
                yield return new WaitForSecondsRealtime(1.5f);
                _menus.OpenPause("Free play");
                yield return new WaitForSecondsRealtime(0.5f);
                yield return Shot("freematch-pause");
                _menus.ShowMatchSettings();
                _menus.MatchTab = 1;
                _menus.ShotFocus("Knocked flying");
                yield return new WaitForSecondsRealtime(0.5f);
                yield return Shot("freematch-misc");
                _menus.Close();
                GoMainMenu();
                yield return new WaitForSecondsRealtime(0.5f);
            }

            if (want("speed"))
            {
                // Show speed: km/h under the FPS in the top-left (shown here without changing the player's settings)
                Hud.ShotOverlay = true;
                _local.Slots.Add(new LocalPlayers.Slot { Device = kb, Team = 0 });
                _mainMenu.Show(MainMenu.Page.None);
                StartMatch(true);
                yield return new WaitForSecondsRealtime(4.5f);
                for (var k = 0; k < 20; k++) { if (_state.Players.Length > 0) _state.Players[0].Vel = new FixVec2(Fix.FromInt(10), Fix.Zero); yield return null; }
                yield return Shot("speed");
                Hud.ShotOverlay = false;
                GoMainMenu();
                yield return new WaitForSecondsRealtime(0.5f);
            }

            if (want("outlines"))
            {
                // every body look in a row, close up, each holding a full pre-charge (the ring wraps right round and
                // crosses the wedge): the wedge's dark outline should show as thick as the body's, and the charge ring
                // should go under the wedge's outline as well as the wedge. Wedge looks Classic, Gradient, Solid in turn.
                _local.Slots.Clear();
                for (var k = 0; k < 6; k++) _local.Slots.Add(new LocalPlayers.Slot { Device = k == 0 ? kb : null, Team = k & 1, Colour = k & 1, Demo = k > 0, Name = Cosmetics.BodyNames[k] });
                _local.AssignTeams();
                _mainMenu.Show(MainMenu.Page.None);
                StartMatch(false);
                yield return null;
                _shotNoInput = true;
                _shotColours = new int[6];
                for (var k = 0; k < 6; k++) _shotColours[k] = (k % 3) << 14 | k << 28;
                while (_state != null && _state.Phase == Phase.Countdown) yield return null;
                _shotHoldCharge = true;
                _shotCamSize = 4.2f;
                _shotCamAt = new Vector2(0f, 0.8f);
                for (var outline = 1; outline >= 0; outline--)
                {
                    Settings.ShotWedgeOutline = outline; // (shown only: nothing saved)
                    var began = Time.realtimeSinceStartup;
                    while (Time.realtimeSinceStartup - began < 2.5f && _state != null)
                    {
                        // a row across centre ice, all facing up-right, the puck out of the way
                        for (var k = 0; k < _state.Players.Length && k < 6; k++)
                        {
                            var q = _state.Players[k];
                            q.Pos = new FixVec2(Fix.Ratio(-625 + k * 250, 100), Fix.Zero);
                            q.Vel = FixVec2.Zero;
                            q.Facing = new FixVec2(Fix.Ratio(8, 10), Fix.Ratio(6, 10));
                        }
                        _state.Carrier = -1;
                        _state.PuckPos = new FixVec2(Fix.Zero, Fix.FromInt(-6));
                        _state.PuckVel = FixVec2.Zero;
                        yield return null;
                    }
                    Debug.Log("Ultra Puck outlines: charge " + (_state != null && _state.Players.Length > 0 ? _state.Players[0].Charge.ToFloat().ToString("0.00") : "none"));
                    yield return Shot(outline == 1 ? "outlines" : "outlines-off");
                }
                Settings.ShotWedgeOutline = -1;
                _shotHoldCharge = false;
                _shotCamSize = 0f;
                _shotColours = null;
                _shotNoInput = false;
                GoMainMenu();
                yield return new WaitForSecondsRealtime(0.5f);
            }

            if (want("alarm"))
            {
                // a timed match's last ten seconds: the clock goes red and an alarm beeps on each second from 10 to 1
                // (silent here: the log line for each picture counts ClockAlarm; it should read x1, x8, then x10)
                _local.Slots.Add(new LocalPlayers.Slot { Device = kb, Team = 0, Colour = 0 });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 1, Colour = 1, Demo = true });
                _local.AssignTeams();
                _mainMenu.Show(MainMenu.Page.None);
                StartMatch(false);
                _shotNoInput = true;
                _sim.T.TimeLimit = Fix.FromInt(300);
                _state.Clock = _sim.T.TimeLimit;
                while (_state != null && _state.Phase == Phase.Countdown) yield return null;
                _state.Clock = Fix.FromInt(12);
                foreach (var at in new[] { 9.5f, 2.5f })
                {
                    while (_state != null && _state.Phase == Phase.Play && _state.Clock.ToFloat() > at) yield return null;
                    Debug.Log("Ultra Puck alarm at clock " + (_state != null ? _state.Clock.ToFloat().ToString("0.00") : "none") + ", phase " + (_state != null ? _state.Phase.ToString() : "none"));
                    yield return Shot("alarm-" + at.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture));
                }
                var stop = Time.realtimeSinceStartup;
                while (_state != null && _state.Phase == Phase.Play && Time.realtimeSinceStartup - stop < 5f) yield return null;
                yield return new WaitForSecondsRealtime(0.3f);
                yield return Shot("alarm-end");
                _shotNoInput = false;
                GoMainMenu();
                yield return new WaitForSecondsRealtime(0.5f);
            }

            if (want("chaosreveal"))
            {
                // a chaos card picked in a match: shown to everyone before the countdown, with who took it
                _local.Slots.Add(new LocalPlayers.Slot { Device = kb, Team = 0, Name = "One" });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 1, Demo = true, Name = "Bot" });
                _mainMenu.Show(MainMenu.Page.None);
                StartMatch(true);
                _sim.T.CardsOffered = 3;
                _sim.T.ChaosPerMille = 0;
                yield return new WaitForSecondsRealtime(0.8f);
                // (free play carries straight on after a pick: as in a match here, so the countdown comes after it)
                _sim.T.FreePlay = false;
                _sim.T.CountdownTime = Fix.FromInt(3);
                _sim.StartPicking(_state, new[] { 0 });
                var nets = _cards != null ? _cards.ById("ultrapuck.widenets") : null;
                if (nets != null && _state.Players.Length > 0) _state.Players[0].Offer = new[] { nets.Index };
                yield return new WaitForSecondsRealtime(1.2f);
                _cardScreen.ShotConfirm = true;
                yield return new WaitForSecondsRealtime(0.5f);
                // (the pick handed to the game directly: a screenshot run's window may not have the keyboard)
                if (_state.Phase == Phase.Picking) { var inp = new PlayerInput[_state.Players.Length]; inp[0].Pick = 1; _sim.Step(_state, inp); }
                for (var k = 1; k <= 6; k++)
                {
                    yield return new WaitForSecondsRealtime(0.8f);
                    yield return Shot("chaosreveal-" + k);
                }
                GoMainMenu();
                yield return new WaitForSecondsRealtime(0.5f);
            }

            if (want("cardfx"))
            {
                // the animated finishes (borealis, rainbow), put on two cards for this run only (not saved), at two moments
                _local.Slots.Add(new LocalPlayers.Slot { Device = kb, Team = 0 });
                _mainMenu.Show(MainMenu.Page.None);
                StartMatch(true);
                _sim.T.CardsOffered = 4;
                yield return new WaitForSecondsRealtime(0.8f);
                var fx = new[] { "ultrapuck.momentum", "ultrapuck.loyal" };
                var was = new string[fx.Length];
                for (var k = 0; k < fx.Length; k++) { var c = _cards != null ? _cards.ById(fx[k]) : null; if (c != null) { was[k] = c.Finish; c.Finish = k == 0 ? "borealis" : "rainbow"; } }
                // and the text outline on the first (as "textOutline": true would)
                var outlineCard = _cards != null ? _cards.ById(fx[0]) : null;
                var hadOutline = outlineCard != null && outlineCard.TextOutline;
                if (outlineCard != null) outlineCard.TextOutline = true;
                PickACard();
                if (_cards != null && _state.Players.Length > 0)
                {
                    var offer = new List<int>();
                    foreach (var id in new[] { "ultrapuck.momentum", "ultrapuck.loyal", "ultrapuck.portalgun", "ultrapuck.stonewall" }) { var c = _cards.ById(id); if (c != null) offer.Add(c.Index); }
                    _state.Players[0].Offer = offer.ToArray();
                }
                yield return new WaitForSecondsRealtime(2.2f);
                yield return Shot("cardfx-1");
                yield return new WaitForSecondsRealtime(2.5f);
                yield return Shot("cardfx-2");
                for (var k = 0; k < fx.Length; k++) { var c = _cards != null ? _cards.ById(fx[k]) : null; if (c != null) c.Finish = was[k]; }
                if (outlineCard != null) outlineCard.TextOutline = hadOutline;
                GoMainMenu();
                yield return new WaitForSecondsRealtime(0.5f);
            }

            if (want("mirror"))
            {
                // the infinity mirror finish (Laser Sights) in a hand, flat and tilted both ways
                _local.Slots.Add(new LocalPlayers.Slot { Device = kb, Team = 0 });
                _mainMenu.Show(MainMenu.Page.None);
                StartMatch(true);
                _sim.T.CardsOffered = 3;
                yield return new WaitForSecondsRealtime(0.8f);
                PickACard();
                if (_cards != null && _state.Players.Length > 0)
                {
                    var offer = new List<int>();
                    foreach (var id in new[] { "ultrapuck.lasersight", "ultrapuck.wavedash", "ultrapuck.portalgun" }) { var c = _cards.ById(id); if (c != null) offer.Add(c.Index); }
                    _state.Players[0].Offer = offer.ToArray();
                }
                yield return new WaitForSecondsRealtime(2.2f);
                yield return Shot("mirror-flat");
                CardScreen.ShotTilt = new Vector2(0.7f, 0.35f);
                yield return new WaitForSecondsRealtime(0.3f);
                yield return Shot("mirror-right");
                CardScreen.ShotTilt = new Vector2(-0.6f, -0.45f);
                yield return new WaitForSecondsRealtime(0.3f);
                yield return Shot("mirror-left");
                CardScreen.ShotTilt = Vector2.zero;
                GoMainMenu();
                yield return new WaitForSecondsRealtime(0.5f);
            }

            if (want("cardlook"))
            {
                // the card look tests (the card list's keys 1 / 2) in a real pick: today's look, then Bigger card text with
                // the cards' own looks (soft shadow; long names shrunk to fit; glare under the words), then each look test
                for (var look = -1; look < CardScreen.LookFxNames.Length; look++)
                {
                    Settings.ShotBiggerCardText = look < 0 ? 0 : 1;
                    CardScreen.LookFx = look < 0 ? 0 : look;
                    _local.Slots.Add(new LocalPlayers.Slot { Device = kb, Team = 0 });
                    _mainMenu.Show(MainMenu.Page.None);
                    StartMatch(true);
                    _sim.T.CardsOffered = 4;
                    yield return new WaitForSecondsRealtime(0.8f);
                    PickACard();
                    if (_cards != null && _state.Players.Length > 0)
                    {
                        var offer = new List<int>();
                        foreach (var id in look == 0 ? new[] { "ultrapuck.newhand", "ultrapuck.doublecard", "ultrapuck.quickrecharge", "ultrapuck.counter" } : new[] { "ultrapuck.counter", "ultrapuck.portalgun", "ultrapuck.speedup", "ultrapuck.loyal" }) { var c = _cards.ById(id); if (c != null) offer.Add(c.Index); }
                        _state.Players[0].Offer = offer.ToArray();
                    }
                    yield return new WaitForSecondsRealtime(2.2f);
                    CardScreen.ShotTilt = new Vector2(0.35f, 0.2f);
                    yield return new WaitForSecondsRealtime(0.3f);
                    yield return Shot(look < 0 ? "cardlook-today" : "cardlook-" + look + "-" + CardScreen.LookFxNames[look].Replace(" ", "").Replace("+", "-").Replace("'", "").ToLowerInvariant());
                    CardScreen.ShotTilt = Vector2.zero;
                    GoMainMenu();
                    yield return new WaitForSecondsRealtime(0.5f);
                }
                // the card list, switched to a new look while it's open (as keys 1 / 2 do)
                Settings.ShotBiggerCardText = 0;
                CardScreen.LookFx = 0;
                for (var wait = 0; wait < 40 && _cardScreen.Showing; wait++) yield return new WaitForSecondsRealtime(0.1f);
                OpenCards();
                yield return new WaitForSecondsRealtime(2f);
                Settings.ShotBiggerCardText = 1;
                CardScreen.LookFx = 4;
                _cardScreen.RebuildBrowser();
                yield return new WaitForSecondsRealtime(1f);
                yield return Shot("cardlook-list");
                _cardScreen.CloseBrowser();
                yield return new WaitForSecondsRealtime(1.5f);
                Settings.ShotBiggerCardText = -1;
                CardScreen.LookFx = 0;
            }

            if (want("cardfx"))
            {
                // [rainbow] / [glow] card text, tried on a few cards' face values (in memory only: the card file isn't touched)
                var tries = new[]
                {
                    ("ultrapuck.speedup", "[rainbow]+500%[/]"), ("ultrapuck.quickrecharge", "[glow]-90%[/]"),
                    ("ultrapuck.counter", "[glow rainbow]x10[/]"), ("ultrapuck.doublecard", "[glow pink]3 random[/]"),
                };
                var was = new List<(CardDef, string)>();
                foreach (var (id, text) in tries) { var c = _cards?.ById(id); if (c != null && c.Face.Count > 0) { was.Add((c, c.Face[0].Value)); c.Face[0].Value = text; } }
                Settings.ShotBiggerCardText = 1;
                _local.Slots.Add(new LocalPlayers.Slot { Device = kb, Team = 0 });
                _mainMenu.Show(MainMenu.Page.None);
                StartMatch(true);
                _sim.T.CardsOffered = 4;
                yield return new WaitForSecondsRealtime(0.8f);
                PickACard();
                if (_cards != null && _state.Players.Length > 0)
                {
                    var offer = new List<int>();
                    foreach (var (id, _) in tries) { var c = _cards.ById(id); if (c != null) offer.Add(c.Index); }
                    _state.Players[0].Offer = offer.ToArray();
                }
                yield return new WaitForSecondsRealtime(2.2f);
                CardScreen.ShotTilt = new Vector2(0.35f, 0.2f);
                yield return new WaitForSecondsRealtime(0.3f);
                yield return Shot("cardfx-a");
                yield return new WaitForSecondsRealtime(0.7f);
                yield return Shot("cardfx-b");
                CardScreen.ShotTilt = Vector2.zero;
                GoMainMenu();
                yield return new WaitForSecondsRealtime(0.5f);
                foreach (var (c, value) in was) c.Face[0].Value = value;
                Settings.ShotBiggerCardText = -1;
            }

            if (want("swapart"))
            {
                // Swap's wide picture in a card pick, beside square ones
                _local.Slots.Add(new LocalPlayers.Slot { Device = kb, Team = 0 });
                _mainMenu.Show(MainMenu.Page.None);
                StartMatch(true);
                _sim.T.CardsOffered = 3;
                yield return new WaitForSecondsRealtime(0.8f);
                PickACard();
                if (_cards != null && _state.Players.Length > 0)
                {
                    var offer = new List<int>();
                    foreach (var id in new[] { "ultrapuck.speedup", "ultrapuck.swap", "ultrapuck.counter" }) { var c = _cards.ById(id); if (c != null) offer.Add(c.Index); }
                    _state.Players[0].Offer = offer.ToArray();
                }
                yield return new WaitForSecondsRealtime(2.5f);
                yield return Shot("swapart");
                // tilted both ways: the foreground layer (the hands) floats against the picture behind
                CardScreen.ShotTilt = new Vector2(1.2f, 0.8f);
                yield return new WaitForSecondsRealtime(0.3f);
                yield return Shot("swapart-tilt-a");
                CardScreen.ShotTilt = new Vector2(-1.2f, -0.8f);
                yield return new WaitForSecondsRealtime(0.3f);
                yield return Shot("swapart-tilt-b");
                CardScreen.ShotTilt = Vector2.zero;
                GoMainMenu();
                yield return new WaitForSecondsRealtime(0.5f);
            }

            if (want("dip"))
            {
                // the new cards in a hand (Double Dip a chaos card), then the pause menu opened over the card screen
                _local.Slots.Add(new LocalPlayers.Slot { Device = kb, Team = 0, Colour = 0 });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 1, Colour = 1, Demo = true });
                _local.AssignTeams();
                _mainMenu.Show(MainMenu.Page.None);
                StartMatch(false);
                yield return new WaitForSecondsRealtime(0.8f);
                var hand = _cards != null ? _cards.ById("ultrapuck.newhand") : null; // (so the re-roll prompt shows)
                if (hand != null && _state.Players.Length > 0) { _sim.GiveCard(_state, _state.Players[0], hand.Index); _cards.Recompute(_state); }
                _sim.StartPicking(_state, new List<int> { 0 });
                if (_cards != null && _state.Players.Length > 0)
                {
                    var offer = new List<int>();
                    foreach (var id in new[] { "ultrapuck.counter", "ultrapuck.teamplay", "ultrapuck.doubledip" }) { var c = _cards.ById(id); if (c != null) offer.Add(c.Index); }
                    _state.Players[0].Offer = offer.ToArray();
                }
                yield return new WaitForSecondsRealtime(2.4f);
                yield return Shot("dip-hand");
                _menus.FreePlay = false;
                _menus.OpenPause("Shot");
                yield return new WaitForSecondsRealtime(0.5f);
                yield return Shot("dip-pause");
                _menus.Close();
                GoMainMenu();
                yield return new WaitForSecondsRealtime(0.5f);
            }

            if (want("everygoal"))
            {
                // a new random rink every goal: a goal, then the next face-off on a new rink (twice)
                _local.Slots.Add(new LocalPlayers.Slot { Device = kb, Team = 0, Colour = 0 });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 1, Colour = 1, Demo = true });
                _local.AssignTeams();
                _mainMenu.Show(MainMenu.Page.None);
                StartMatch(false);
                _sim.T.RinkEveryGoal = true; _sim.T.CardsAfterGoals = false; _sim.T.Replays = false; // (just for the pictures)
                _shotNoInput = true;
                for (var goal = 0; goal < 2; goal++)
                {
                    while (_state != null && _state.Phase != Phase.Play) yield return null;
                    yield return new WaitForSecondsRealtime(0.3f);
                    var net = _sim.Map.Goals.Find(x => x.Team == 1);
                    _state.Carrier = -1;
                    _state.PuckPos = new FixVec2(net.Min.X - Fix.FromInt(2), (net.Min.Y + net.Max.Y) * Fix.Half);
                    _state.PuckVel = new FixVec2(Fix.FromInt(30), Fix.Zero);
                    while (_state.Phase == Phase.Play) yield return null;
                    while (_state.Phase == Phase.Scored) yield return null;
                    yield return new WaitForSecondsRealtime(0.4f);
                    yield return Shot("everygoal-" + goal);
                }
                _shotNoInput = false;
                GoMainMenu();
                yield return new WaitForSecondsRealtime(0.5f);
            }

            if (want("rinkgen"))
            {
                // random rinks: a sheet of seeds (each in free play), then the pause menu on one (Generate, Copy seed)
                _local.Slots.Add(new LocalPlayers.Slot { Device = kb, Team = 0, Colour = 0 });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 1, Colour = 1, Demo = true });
                _local.AssignTeams();
                _mainMenu.Show(MainMenu.Page.None);
                _shotNoInput = true;
                var seeds = new[] { 1, 7, 42, 99, 314, 777, 1234, 4242, 9001, 12345, 48213, 65536, 99999, 271828, 500000, 999999 };
                foreach (var seed in seeds)
                {
                    GenerateRink(seed);
                    yield return new WaitForSecondsRealtime(0.7f);
                    yield return Shot("rinkgen-" + seed);
                }
                _menus.FreePlay = true;
                _menus.OpenPause("Free play");
                yield return new WaitForSecondsRealtime(0.6f);
                yield return Shot("rinkgen-pause");
                _menus.Close();
                _menus.OpenSettings(false);
                _menus.Tab = 5;
                _menus.ShotFocus("Random rink seed");
                yield return new WaitForSecondsRealtime(0.5f);
                yield return Shot("rinkgen-setting");
                _menus.Close();
                _shotNoInput = false;
                GoMainMenu();
                yield return new WaitForSecondsRealtime(0.5f);
            }

            if (want("smash"))
            {
                // Smash: the damage boxes beside the score (0, 75 and 160 %, with their pop-ups), a tech off the boards, then a knock-out
                _local.Slots.Add(new LocalPlayers.Slot { Device = kb, Team = 0, Colour = 0 });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 1, Colour = 1, Demo = true });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 1, Colour = 1, Demo = true });
                _local.AssignTeams();
                _mainMenu.Show(MainMenu.Page.None);
                StartMatch(false);
                _shotNoInput = true;
                while (_state != null && _state.Phase == Phase.Countdown) yield return null;
                yield return new WaitForSecondsRealtime(0.3f);
                var card = _cards != null ? _cards.ById("ultrapuck.smash") : null;
                if (card != null && _state.Players.Length > 2)
                {
                    _sim.GiveCard(_state, _state.Players[0], card.Index);
                    _cards.Recompute(_state);
                    _state.Players[1].Damage = Fix.FromInt(75); _state.Players[1].SmashHits++;
                    _state.Players[2].Damage = Fix.FromInt(160); _state.Players[2].SmashHits++;
                    yield return new WaitForSecondsRealtime(0.15f);
                    yield return Shot("smash-meters");
                    // a hit: +12 % pops up beside them
                    _state.Players[1].Damage = Fix.FromInt(87); _state.Players[1].SmashHits++;
                    yield return new WaitForSecondsRealtime(0.2f);
                    yield return Shot("smash-pop");
                    // a tech: flying at the top boards with brake just pressed
                    var top = _sim.Map.BoundsMax.Y;
                    var v = _state.Players[1];
                    v.Pos = new FixVec2(Fix.FromInt(-4), top - Fix.FromInt(3)); v.Vel = new FixVec2(Fix.Zero, Fix.FromInt(30));
                    v.SmashFlight = Fix.One; v.TechWindow = Fix.One; v.HitLag = Fix.Zero;
                    yield return new WaitForSecondsRealtime(0.18f);
                    yield return Shot("smash-tech");
                    // a knock-out: 160 % sent flying into the boards
                    var k = _state.Players[2];
                    k.Pos = new FixVec2(Fix.FromInt(4), top - Fix.FromInt(3)); k.Vel = new FixVec2(Fix.Zero, Fix.FromInt(40));
                    k.SmashFlight = Fix.One; k.TechWindow = Fix.Zero; k.HitLag = Fix.Zero;
                    yield return new WaitForSecondsRealtime(0.15f);
                    yield return Shot("smash-out");
                    yield return new WaitForSecondsRealtime(0.4f);
                    yield return Shot("smash-out-later");
                }
                _shotNoInput = false;
                GoMainMenu();
                yield return new WaitForSecondsRealtime(0.5f);
            }

            if (want("counter"))
            {
                // Counter: the flash as it starts (two moments), the player purple meanwhile, then the bigger burst of
                // a counter that turned a check back
                _local.Slots.Add(new LocalPlayers.Slot { Device = kb, Team = 0, Colour = 0 });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 1, Colour = 1, Demo = true });
                _local.AssignTeams();
                _mainMenu.Show(MainMenu.Page.None);
                StartMatch(false);
                _shotNoInput = true;
                while (_state != null && _state.Phase == Phase.Countdown) yield return null;
                yield return new WaitForSecondsRealtime(0.3f);
                var card = _cards != null ? _cards.ById("ultrapuck.counter") : null;
                if (card != null && _state.Players.Length > 1)
                {
                    _sim.GiveCard(_state, _state.Players[0], card.Index);
                    _cards.Recompute(_state);
                    var me = _state.Players[0];
                    me.CounterTime = _sim.T.CounterTime * 4; // (held a little longer, just for the pictures)
                    me.Counters++;
                    yield return new WaitForSecondsRealtime(0.03f);
                    yield return Shot("counter-flash-1");
                    yield return new WaitForSecondsRealtime(0.1f);
                    yield return Shot("counter-flash-2");
                    me.CounterHits++;
                    yield return new WaitForSecondsRealtime(0.08f);
                    yield return Shot("counter-hit");
                    yield return new WaitForSecondsRealtime(0.5f);
                    yield return Shot("counter-after");
                }
                _shotNoInput = false;
                GoMainMenu();
                yield return new WaitForSecondsRealtime(0.5f);
            }

            if (want("puckgun"))
            {
                // Puck Gun shots in each team's colour (no white middle), drifting slowly so they stay in the picture
                _local.Slots.Add(new LocalPlayers.Slot { Device = kb, Team = 0, Colour = 0 });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 1, Colour = 1, Demo = true });
                _local.AssignTeams();
                _mainMenu.Show(MainMenu.Page.None);
                StartMatch(false);
                _shotNoInput = true;
                while (_state != null && _state.Phase == Phase.Countdown) yield return null;
                yield return new WaitForSecondsRealtime(0.3f);
                if (_state.Players.Length > 1)
                {
                    var slow = Fix.Ratio(1, 10);
                    _state.Shots = new[]
                    {
                        new Shot { Pos = new FixVec2(Fix.FromInt(-2), Fix.FromInt(2)), Vel = new FixVec2(slow, Fix.Zero), Owner = 0, Life = Fix.FromInt(30) },
                        new Shot { Pos = new FixVec2(Fix.FromInt(-1), Fix.FromInt(2)), Vel = new FixVec2(slow, Fix.Zero), Owner = 0, Life = Fix.FromInt(30) },
                        new Shot { Pos = new FixVec2(Fix.FromInt(1), Fix.FromInt(-2)), Vel = new FixVec2(-slow, Fix.Zero), Owner = 1, Life = Fix.FromInt(30) },
                        new Shot { Pos = new FixVec2(Fix.FromInt(2), Fix.FromInt(-2)), Vel = new FixVec2(-slow, Fix.Zero), Owner = 1, Life = Fix.FromInt(30) },
                    };
                    yield return new WaitForSecondsRealtime(0.1f);
                    yield return Shot("puckgun-shots");
                }
                _shotNoInput = false;
                GoMainMenu();
                yield return new WaitForSecondsRealtime(0.5f);
            }

            if (want("ukulele") && _cards != null && _cards.ById("ultrapuck.ukulele") != null && _cards.ById("ultrapuck.critglasses") != null) // (both out of the game since 0.2.23)
            {
                // Ukulele lightning jumping down a line of the other team, and Crit Glasses' "CRIT!" on each
                _local.Slots.Add(new LocalPlayers.Slot { Device = kb, Team = 0, Colour = 0 });
                for (var k = 0; k < 4; k++) _local.Slots.Add(new LocalPlayers.Slot { Team = 1, Colour = 1, Demo = true });
                _local.AssignTeams();
                _mainMenu.Show(MainMenu.Page.None);
                StartMatch(false);
                _shotNoInput = true;
                while (_state != null && _state.Phase == Phase.Countdown) yield return null;
                yield return new WaitForSecondsRealtime(0.3f);
                if (_state.Players.Length > 4)
                {
                    _state.Players[0].Cards = new[] { _cards.ById("ultrapuck.ukulele").Index, _cards.ById("ultrapuck.critglasses").Index, _cards.ById("ultrapuck.critglasses").Index, _cards.ById("ultrapuck.critglasses").Index };
                    _cards.Recompute(_state);
                    var spots = new[] { new FixVec2(Fix.FromInt(-5), Fix.Zero), new FixVec2(Fix.FromInt(-3), Fix.Zero), new FixVec2(Fix.FromInt(-1), Fix.FromInt(3)), new FixVec2(Fix.FromInt(2), Fix.Ratio(5, 2)), new FixVec2(Fix.FromInt(4), Fix.FromInt(-1)) };
                    for (var k = 0; k < 5; k++) { var q = _state.Players[k]; q.Pos = spots[k]; q.Vel = FixVec2.Zero; q.Facing = k == 0 ? FixVec2.Right : -FixVec2.Right; }
                    _state.Carrier = -1; _state.PuckPos = new FixVec2(Fix.Zero, Fix.FromInt(-6)); _state.PuckVel = FixVec2.Zero;
                    var me = _state.Players[0];
                    me.Vel = FixVec2.Right * (_sim.T.DashSpeed * Fix.Ratio(3, 2)); me.DashTime = _sim.T.DashHitTime;
                    for (var f = 0; f < 40 && _state.Players[2].ZapHits == 0; f++) yield return null;
                    yield return Shot("ukulele-bolts");
                    yield return new WaitForSecondsRealtime(0.2f);
                    yield return Shot("ukulele-crits");
                }
                _shotNoInput = false;
                GoMainMenu();
                yield return new WaitForSecondsRealtime(0.5f);
            }

            if (want("samedraw"))
            {
                // Same Draw: you and a bot teammate get the same cards; the bot's cursor locks in (green border)
                _local.Slots.Add(new LocalPlayers.Slot { Device = kb, Team = 0, Colour = 0 });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 0, Colour = 0, Demo = true });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 1, Colour = 1, Demo = true });
                _mainMenu.Show(MainMenu.Page.None);
                StartMatch(true);
                _sim.T.SameDraw = true;
                yield return new WaitForSecondsRealtime(0.8f);
                _sim.StartPicking(_state, new List<int> { 0, 1 });
                yield return new WaitForSecondsRealtime(2.4f);
                yield return Shot("samedraw");
                GoMainMenu();
                yield return new WaitForSecondsRealtime(0.5f);
            }

            if (want("pausemenu"))
            {
                // a local match's pause menu and its match settings page
                _local.Slots.Add(new LocalPlayers.Slot { Device = kb, Team = 0, Colour = 0 });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 1, Colour = 1, Demo = true });
                _local.AssignTeams();
                _mainMenu.Show(MainMenu.Page.None);
                StartMatch(false);
                yield return new WaitForSecondsRealtime(0.5f);
                _menus.FreePlay = false;
                _menus.OpenPause("Shot");
                yield return new WaitForSecondsRealtime(0.5f);
                yield return Shot("pause");
                _menus.ShowMatchSettings();
                yield return new WaitForSecondsRealtime(0.5f);
                yield return Shot("match-settings");
                _menus.ShotSwap();
                yield return new WaitForSecondsRealtime(0.5f);
                yield return Shot("match-settings-swapped");
                _menus.ShotSwap();
                yield return new WaitForSecondsRealtime(0.5f);
                _menus.MatchTab = 1;
                _menus.ShotFocus("Multiple chaos cards"); // (a long hint: on two lines)
                yield return new WaitForSecondsRealtime(0.5f);
                yield return Shot("match-settings-chaos");
                _menus.ShotFocus("Pick mode");
                yield return new WaitForSecondsRealtime(0.5f);
                yield return Shot("match-settings-picking");
                _menus.MatchTab = 3;
                _menus.ShotFocus("Wedge-only pick-ups");
                yield return new WaitForSecondsRealtime(0.5f);
                yield return Shot("match-settings-wedge");
                _menus.MatchTab = 4;
                yield return new WaitForSecondsRealtime(0.5f);
                yield return Shot("match-settings-players");
                _menus.ShowManagePlayers();
                yield return new WaitForSecondsRealtime(0.5f);
                yield return Shot("manage-players");
                _menus.ShowMatchSettings();
                _menus.MatchTab = 1;
                _menus.ShowCardList();
                yield return new WaitForSecondsRealtime(1.6f);
                yield return Shot("card-list");
                _cardScreen.ShotChaosStart();
                yield return new WaitForSecondsRealtime(1f);
                yield return Shot("card-list-chaos");
                _cardScreen.CloseGrid();
                yield return new WaitForSecondsRealtime(0.8f);
                _menus.MatchTab = 2;
                yield return new WaitForSecondsRealtime(0.5f);
                yield return Shot("match-settings-chaos-tab");
                _menus.ShowChaosCards();
                yield return new WaitForSecondsRealtime(1.6f);
                yield return Shot("starting-chaos-cards");
                _cardScreen.CloseGrid();
                yield return new WaitForSecondsRealtime(0.8f);
                _menus.Close();
                GoMainMenu();
            }

            if (want("mainmenu"))
            {
                // the main menu settled: the name and the small line under it (its shadow hugging the letters)
                GoMainMenu();
                yield return new WaitForSecondsRealtime(2f);
                yield return Shot("main-menu");
            }

            if (want("nowplaying"))
            {
                // the now-playing pop-up in the main menu, after a skip, the playlists window, and over the pause menu
                GoMainMenu();
                yield return new WaitForSecondsRealtime(1f);
                _music.ShowNow(false);
                yield return new WaitForSecondsRealtime(0.6f);
                yield return Shot("music-toaster");
                Sound.Skip();
                _music.ShowNow(false);
                yield return new WaitForSecondsRealtime(0.6f);
                yield return Shot("music-skipped");
                _music.ShowNow(true);
                yield return new WaitForSecondsRealtime(0.4f);
                yield return Shot("music-playlists");
                _local.Slots.Add(new LocalPlayers.Slot { Device = kb, Team = 0, Colour = 0 });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 1, Colour = 1, Demo = true });
                _local.AssignTeams();
                _mainMenu.Show(MainMenu.Page.None);
                StartMatch(false);
                yield return new WaitForSecondsRealtime(0.5f);
                _menus.FreePlay = false;
                _menus.OpenPause("Shot");
                _music.ShowNow(false);
                yield return new WaitForSecondsRealtime(0.6f);
                yield return Shot("music-pause");
                _menus.Close();
                GoMainMenu();
            }

            if (want("teampage"))
            {
                // a local match's pause menu: Change team (under Match settings), then the match settings scrolled to the
                // bottom (Carry-through and Knock-away)
                _local.Slots.Add(new LocalPlayers.Slot { Device = kb, Team = 0, Colour = 0 });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 1, Colour = 1, Demo = true });
                _local.AssignTeams();
                _mainMenu.Show(MainMenu.Page.None);
                StartMatch(false);
                yield return new WaitForSecondsRealtime(0.5f);
                _menus.FreePlay = false;
                _menus.OpenPause("Shot");
                _menus.ShotFocus("Change team");
                yield return new WaitForSecondsRealtime(0.5f);
                yield return Shot("pause-change-team");
                _menus.OpenTeam();
                yield return new WaitForSecondsRealtime(0.5f);
                yield return Shot("change-team");
                _menus.ShowMatchSettings();
                _menus.ShotFocus("");
                yield return new WaitForSecondsRealtime(0.6f);
                yield return Shot("match-settings-bottom");
                _menus.Close();
                GoMainMenu();
                yield return new WaitForSecondsRealtime(0.5f);
            }

            if (want("freepause"))
            {
                // free play's pause menu: the bot count and rink with arrows either side
                _local.Slots.Add(new LocalPlayers.Slot { Device = kb, Team = 0, Colour = 0 });
                _mainMenu.Show(MainMenu.Page.None);
                StartMatch(true);
                yield return new WaitForSecondsRealtime(0.5f);
                _menus.FreePlay = true;
                _menus.OpenPause("Free play");
                yield return new WaitForSecondsRealtime(0.5f);
                yield return Shot("freeplay-pause");
                _menus.Close();
                GoMainMenu();
                yield return new WaitForSecondsRealtime(0.5f);
            }

            if (want("freebots"))
            {
                // free play's Bots menu (red and blue bots, what they do), then the bots skating in to bump you
                _local.Slots.Add(new LocalPlayers.Slot { Device = kb, Team = 0, Colour = 0 });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 1, Colour = 1, Demo = true });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 1, Colour = 1, Demo = true });
                _local.AssignTeams();
                _mainMenu.Show(MainMenu.Page.None);
                StartMatch(true);
                yield return new WaitForSecondsRealtime(0.5f);
                _menus.FreePlay = true;
                _menus.OpenPause("Free play");
                _menus.ShotFocus("Bots");
                yield return new WaitForSecondsRealtime(0.5f);
                yield return Shot("freeplay-pause-bots");
                _botMode = BotMode.Bump;
                _state.BotMode = _botMode;
                _menus.OpenBots();
                _menus.ShotFocus("Behaviour");
                yield return new WaitForSecondsRealtime(0.5f);
                yield return Shot("freeplay-bots");
                _menus.Close();
                yield return new WaitForSecondsRealtime(1.6f);
                yield return Shot("freeplay-bump");
                // Shoot at player: they fetch the puck and fire it at you
                _botMode = BotMode.ShootAt;
                _state.BotMode = _botMode;
                _menus.OpenBots();
                _menus.ShotFocus("Behaviour");
                yield return new WaitForSecondsRealtime(0.3f);
                yield return Shot("freeplay-bots-shootat");
                _menus.Close();
                yield return new WaitForSecondsRealtime(3.5f);
                yield return Shot("freeplay-shootat");
                _botMode = BotMode.Normal; // (the session's choice, not saved: back as it was)
                GoMainMenu();
                yield return new WaitForSecondsRealtime(0.5f);
            }

            if (want("catchup"))
            {
                // a local match where you've just come in part-way: two card rounds to catch up on while the bots play
                _local.Slots.Add(new LocalPlayers.Slot { Device = kb, Team = 0, Colour = 0 });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 0, Colour = 0, Demo = true });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 1, Colour = 1, Demo = true });
                _local.AssignTeams();
                _mainMenu.Show(MainMenu.Page.None);
                StartMatch(false);
                _sim.T.TeamVote = false; _sim.T.SameDraw = false;
                yield return new WaitForSecondsRealtime(4.5f); // past the countdown
                _state.TeamRounds[0] = 2;
                _state.Players[0].CatchingUp = true;
                yield return new WaitForSecondsRealtime(2.4f);
                yield return Shot("catchup-local-1");
                _cardScreen.ShotConfirm = true;
                yield return new WaitForSecondsRealtime(3.4f);
                yield return Shot("catchup-local-2");
                _cardScreen.ShotConfirm = true;
                yield return new WaitForSecondsRealtime(3.0f);
                yield return Shot("catchup-local-done");
                Debug.Log("Ultra Puck shots: catch-up local: cards " + _state.Players[0].Cards.Length + ", catching up " + Simulation.CatchingUp(_state, 0));
                GoMainMenu();
                yield return new WaitForSecondsRealtime(0.5f);
            }

            if (want("hostlate"))
            {
                // two copies of the game (see joinlate): this one hosts by IP with bots until a card round has been, then
                // says which side had it (a file next to the shots) for the other copy to join part-way
                _shotRules = true;
                HostIp();
                _local.Slots.Add(new LocalPlayers.Slot { Device = kb, Colour = 0, Symbol = 2, Name = "Host", Ready = true });
                yield return new WaitForSecondsRealtime(0.5f);
                if (_session != null) _session.Bots = 3;
                yield return new WaitForSecondsRealtime(2f);
                StartOnlineMatch();
                var waited = 0f;
                while (waited < 300f && (_state == null || _session == null || !OnlinePlaying || _state.Phase == Phase.Picking || _state.TeamRounds[0] + _state.TeamRounds[1] == 0))
                { yield return new WaitForSecondsRealtime(1f); waited += 1f; }
                var team = _state != null && _state.TeamRounds[1] > _state.TeamRounds[0] ? 1 : 0;
                Debug.Log("Ultra Puck shots: host: card rounds " + (_state != null ? _state.TeamRounds[0] + "/" + _state.TeamRounds[1] : "none") + " after " + waited + " s");
                yield return Shot("host-after-round");
                File.WriteAllText(Path.Combine(ShotDir, "late-team.txt"), _session.TeamColours[team].ToString());
                var players = _state.Players.Length;
                waited = 0f;
                while (waited < 120f && (_state == null || _state.Players.Length <= players)) { yield return new WaitForSecondsRealtime(1f); waited += 1f; }
                yield return new WaitForSecondsRealtime(2f);
                yield return Shot("host-joiner-picking");
                yield return new WaitForSecondsRealtime(40f); // the other copy takes its shots
                yield return Shot("host-later");
                Debug.Log("Ultra Puck shots: host: players " + _state.Players.Length + ", last one's cards " + _state.Players[_state.Players.Length - 1].Cards.Length);
                LeaveOnline(null);
                GoMainMenu();
            }

            if (want("joinlate"))
            {
                // the other copy (see hostlate): joins the match part-way once a card round has been
                var file = Path.Combine(ShotDir, "late-team.txt");
                var waited = 0f;
                while (waited < 360f && !File.Exists(file)) { yield return new WaitForSecondsRealtime(1f); waited += 1f; }
                int colour;
                int.TryParse(File.Exists(file) ? File.ReadAllText(file).Trim() : "0", out colour);
                JoinIp("127.0.0.1");
                _local.Slots.Add(new LocalPlayers.Slot { Device = kb, Colour = colour, Symbol = 4, Name = "Late", Ready = false });
                yield return new WaitForSecondsRealtime(2.5f);
                yield return Shot("join-lobby");
                _mainMenu.ShowOptions(true);
                yield return new WaitForSecondsRealtime(0.6f);
                yield return Shot("join-lobby-options");
                _mainMenu.ShowOptions(false);
                _local.Slots[0].Ready = true;
                waited = 0f;
                while (waited < 60f && !OnlinePlaying) { yield return new WaitForSecondsRealtime(0.5f); waited += 0.5f; }
                yield return new WaitForSecondsRealtime(2.4f);
                yield return Shot("join-catchup-1");
                _cardScreen.ShotConfirm = true;
                yield return new WaitForSecondsRealtime(3.4f);
                yield return Shot("join-catchup-2");
                for (var k = 0; k < 6 && _state != null && _session != null && Simulation.CatchingUp(_state, _session.PlayerOf(0)); k++)
                { _cardScreen.ShotConfirm = true; yield return new WaitForSecondsRealtime(3f); }
                yield return new WaitForSecondsRealtime(1f);
                yield return Shot("join-caught-up");
                if (_state != null && _session != null)
                {
                    var me = _session.PlayerOf(0);
                    Debug.Log("Ultra Puck shots: joiner: player " + me + ", cards " + (me >= 0 ? _state.Players[me].Cards.Length : -1) + ", team rounds "
                        + _state.TeamRounds[0] + "/" + _state.TeamRounds[1] + ", catching up " + Simulation.CatchingUp(_state, me) + ", problem " + _session.Problem);
                }
                _menus.FreePlay = false;
                _menus.OpenPause("Online  ·  the match keeps going");
                _menus.ShotFocus("Change team");
                yield return new WaitForSecondsRealtime(0.5f);
                yield return Shot("join-pause");
                _menus.ShowMatchSettings();
                yield return new WaitForSecondsRealtime(0.6f);
                yield return Shot("join-match-settings");
                _menus.ShotFocus("");
                yield return new WaitForSecondsRealtime(0.6f);
                yield return Shot("join-match-settings-bottom");
                _menus.OpenTeam();
                yield return new WaitForSecondsRealtime(0.5f);
                yield return Shot("join-change-team");
                _menus.Close();
                LeaveOnline(null);
                GoMainMenu();
            }

            if (want("settings"))
            {
                // the Gameplay settings (the keyboard and controller options are at the top)
                _menus.OpenSettings(false);
                _menus.Tab = 0;
                yield return new WaitForSecondsRealtime(0.6f);
                yield return Shot("settings-graphics");
                _menus.ShotFocus("FX");
                yield return new WaitForSecondsRealtime(0.5f);
                yield return Shot("settings-fx");
                // further down: the Visibility section
                _menus.ShotFocus("Puck ping");
                yield return new WaitForSecondsRealtime(0.5f);
                yield return Shot("settings-visibility");
                _menus.Tab = 1;
                yield return new WaitForSecondsRealtime(0.6f);
                yield return Shot("settings-gameplay");
                // Camera: aim line length is here
                _menus.Tab = 2;
                yield return new WaitForSecondsRealtime(0.4f);
                yield return Shot("settings-camera");
                // the Sound settings: volume, music, sound effects
                _menus.Tab = 3;
                yield return new WaitForSecondsRealtime(0.4f);
                yield return Shot("settings-sound");
                // Controls: rebind keys and buttons
                _menus.Tab = 4;
                _menus.ShotFocus("Shoot / check"); // (a binding row: its bind / alt bind / clear hints)
                InputMode.ShotOverride = InputMode.Family.Keyboard;
                yield return new WaitForSecondsRealtime(0.4f);
                yield return Shot("settings-controls");
                // the same with a controller in hand: only its buttons, as pictures
                InputMode.ShotOverride = InputMode.Family.PlayStation;
                yield return new WaitForSecondsRealtime(0.3f);
                yield return Shot("settings-controls-ps");
                InputMode.ShotOverride = InputMode.Family.Xbox;
                yield return new WaitForSecondsRealtime(0.3f);
                yield return Shot("settings-controls-xbox");
                InputMode.ShotOverride = InputMode.Family.Keyboard;
                // the crosshair picker (looking only: nothing is applied)
                _menus.ShowCrosshairs();
                yield return new WaitForSecondsRealtime(0.5f);
                yield return Shot("settings-crosshair");
                InputMode.ShotOverride = null;
                _menus.Close();
                // the same from the players screen, where there are six tabs across (Match as well)
                _menus.OpenSettings(true);
                _menus.Tab = 3;
                yield return new WaitForSecondsRealtime(0.4f);
                yield return Shot("settings-sound-lobby");
                _menus.Close();
            }

            if (want("maps"))
            {
                // every rink, whole, with bots playing on it for a few seconds
                _shotWholeRink = true;
                var startMap = _mapIndex; // choosing a rink saves it: put the player's own back afterwards
                for (var m = 0; m < _maps.Count; m++)
                {
                    UseMap(m);
                    _local.Slots.Clear();
                    for (var b = 0; b < 4; b++) _local.Slots.Add(new LocalPlayers.Slot { Team = b & 1, Colour = b & 1, Demo = true, Name = "Bot" });
                    _local.AssignTeams();
                    _mainMenu.Show(MainMenu.Page.None);
                    StartMatch(true);
                    yield return new WaitForSecondsRealtime(4f);
                    yield return Shot("map-" + Path.GetFileNameWithoutExtension(_mapFiles[m]));
                    GoMainMenu();
                }
                _shotWholeRink = false;
                UseMap(startMap);
            }

            if (want("rage"))
            {
                // RAGE: the meter under your own player at 5 of 7 (twitching), then raging (big and green)
                _shotWholeRink = false;
                _local.Slots.Clear();
                _local.Slots.Add(new LocalPlayers.Slot { Device = kb, Team = 0, Colour = 0, Name = "Ava" });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 1, Colour = 1, Demo = true });
                _local.AssignTeams();
                _mainMenu.Show(MainMenu.Page.None);
                StartMatch(false);
                yield return null;
                _shotNoInput = true;
                _state.Players[0].Cards = new[] { _sim.Cards.ById("ultrapuck.rage").Index };
                _sim.Cards.Recompute(_state);
                while (_state.Phase == Phase.Countdown) yield return null;
                _state.Players[0].RageFill = Fix.FromInt(4); _state.Players[0].RageNeed = 5;
                yield return new WaitForSecondsRealtime(0.5f);
                yield return Shot("rage-meter");
                _state.Players[0].RageFill = Fix.Zero; _state.Players[0].RageNeed = 0;
                _state.Players[0].RageTime = _sim.T.RageTime;
                _sim.Cards.Recompute(_state);
                yield return new WaitForSecondsRealtime(1f);
                yield return Shot("rage-on");
                _state.Players[0].RageTime = Fix.Zero; _state.Players[0].RageCooldown = Fix.FromInt(14);
                _sim.Cards.Recompute(_state);
                yield return new WaitForSecondsRealtime(0.5f);
                yield return Shot("rage-cooldown");
                _state.Players[0].RageCooldown = Fix.Zero;
                // a knock-out through the right-hand boards: the blast in from the screen edge, then the respawn pillar
                var right = new FixVec2(_sim.Map.BoundsMax.X - Fix.One, Fix.Zero);
                _state.Players[1].Pos = right - new FixVec2(Fix.Two, Fix.Zero);
                _sim.KnockOut(_state, 1, right, FixVec2.Right);
                yield return new WaitForSecondsRealtime(0.12f);
                yield return Shot("knockout-1");
                yield return new WaitForSecondsRealtime(0.25f);
                yield return Shot("knockout-2");
                while (_state.Players[1].OutTime > Fix.Zero) yield return null;
                yield return new WaitForSecondsRealtime(0.15f);
                yield return Shot("respawn-1");
                yield return new WaitForSecondsRealtime(0.35f);
                yield return Shot("respawn-2");
                // the countdown on your own screen when it's you who's out
                _sim.KnockOut(_state, 0, new FixVec2(_sim.Map.BoundsMin.X + Fix.One, Fix.Zero), new FixVec2(-Fix.One, Fix.Zero));
                yield return new WaitForSecondsRealtime(1.4f);
                yield return Shot("knockout-countdown");
                _shotNoInput = false;
                GoMainMenu();
            }

            if (want("agent"))
            {
                // Double Agent on the Backwards Rink: the face-off groups behind the turned-round nets, Ava starting on
                // blue's side in blue under a blue player's name, then shifting back to orange and her own name
                var startMap = _mapIndex;
                var back = _mapFiles.IndexOf("backwards-rink.json");
                if (back >= 0) UseMap(back, false); // only for the pictures: not saved as the rink to play on
                _shotWholeRink = true;
                _local.Slots.Clear();
                _local.Slots.Add(new LocalPlayers.Slot { Device = kb, Team = 0, Colour = 0, Name = "Ava" });
                // people with no controller (not bots, whose tags all say "Bot"), so the borrowed name shows
                _local.Slots.Add(new LocalPlayers.Slot { Team = 0, Colour = 0, Name = "Ben" });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 1, Colour = 1, Name = "Cleo" });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 1, Colour = 1, Name = "Dex" });
                _local.AssignTeams();
                _mainMenu.Show(MainMenu.Page.None);
                StartMatch(false);
                yield return null;
                _shotNoInput = true;
                // everyone in their own look, so Ava's borrowed one shows (bits: blue swatch, red << 7, wedge << 14, body << 28)
                _shotColours = new[] { 2 << 7, 0, 3 | 2 << 14 | 1 << 28, 6 | 1 << 14 | 4 << 28 };
                for (var round = 0; round < 2; round++)
                {
                    _state.Players[0].Cards = new[] { _sim.Cards.ById("ultrapuck.doubleagent").Index };
                    _sim.Cards.Recompute(_state);
                    _sim.FaceOff(_state);
                    yield return new WaitForSecondsRealtime(1f);
                    yield return Shot("agent-" + round + "-faceoff");
                }
                while (_state.Phase == Phase.Countdown) yield return null;
                yield return new WaitForSecondsRealtime(1.75f);
                yield return Shot("agent-fading");
                yield return new WaitForSecondsRealtime(1.2f);
                yield return Shot("agent-back");
                _shotColours = null;
                GoMainMenu();
                // with nobody on the other team at this PC, Ava keeps her own colour on her own screen (Cleo and Dex,
                // bots here, would still see her in blue on theirs)
                _local.Slots.Clear();
                _local.Slots.Add(new LocalPlayers.Slot { Device = kb, Team = 0, Colour = 0, Name = "Ava" });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 0, Colour = 0, Demo = true });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 1, Colour = 1, Demo = true });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 1, Colour = 1, Demo = true });
                _local.AssignTeams();
                _mainMenu.Show(MainMenu.Page.None);
                StartMatch(false);
                yield return null;
                _state.Players[0].Cards = new[] { _sim.Cards.ById("ultrapuck.doubleagent").Index };
                _sim.Cards.Recompute(_state);
                _sim.FaceOff(_state);
                yield return new WaitForSecondsRealtime(1f);
                yield return Shot("agent-own-colour");
                // a bot teammate as the agent: Ava (on his team) sees him in red too
                _state.Players[0].Cards = new int[0];
                _state.Players[1].Cards = new[] { _sim.Cards.ById("ultrapuck.doubleagent").Index };
                _sim.Cards.Recompute(_state);
                _sim.FaceOff(_state);
                yield return new WaitForSecondsRealtime(1f);
                yield return Shot("agent-mate-colour");
                _shotNoInput = false;
                _shotWholeRink = false;
                GoMainMenu();
                UseMap(startMap, false);
            }

            if (want("glow"))
            {
                // Settings > Graphics > Puck glow and Player glow (shown for the pictures only, nothing saved): you
                // (the keyboard player, red) and the puck, plus an extra puck from More Pucks
                _local.Slots.Clear();
                _local.Slots.Add(new LocalPlayers.Slot { Device = kb, Team = 0, Colour = 0 });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 0, Colour = 0, Demo = true });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 1, Colour = 1, Demo = true });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 1, Colour = 1, Demo = true });
                _local.AssignTeams();
                _mainMenu.Show(MainMenu.Page.None);
                StartMatch(false);
                yield return null;
                _shotNoInput = true;
                _state.Players[2].Cards = new[] { _sim.Cards.ById("ultrapuck.morepucks").Index };
                _sim.Cards.Recompute(_state);
                _sim.FaceOff(_state);
                yield return new WaitForSecondsRealtime(0.4f);
                yield return Shot("glow-off");
                Settings.ShotGlows = true;
                yield return new WaitForSecondsRealtime(0.4f);
                yield return Shot("glow-countdown");
                while (_state != null && _state.Phase == Phase.Countdown) yield return null;
                yield return new WaitForSecondsRealtime(1.5f);
                yield return Shot("glow-play");
                Settings.ShotGlows = false;
                _shotNoInput = false;
                GoMainMenu();
            }

            if (want("wedges"))
            {
                // Settings > Graphics > Visibility > Wedge outline: off and on in a match (shown only, nothing saved)
                _local.Slots.Clear();
                _local.Slots.Add(new LocalPlayers.Slot { Device = kb, Team = 0, Colour = 0 });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 0, Colour = 0, Demo = true });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 1, Colour = 1, Demo = true });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 1, Colour = 1, Demo = true });
                _local.AssignTeams();
                _mainMenu.Show(MainMenu.Page.None);
                StartMatch(false);
                yield return null;
                while (_state != null && _state.Phase == Phase.Countdown) yield return null;
                yield return new WaitForSecondsRealtime(1.2f);
                for (var k = 0; k < 2; k++)
                {
                    Settings.ShotWedgeOutline = k; // (shown only: nothing saved)
                    yield return new WaitForSecondsRealtime(0.15f);
                    yield return Shot(k == 1 ? "wedge-outline" : "wedge-plain");
                    yield return new WaitForSecondsRealtime(0.35f);
                }
                Settings.ShotWedgeOutline = -1;
                GoMainMenu();
            }

            if (want("markers"))
            {
                // Settings > Graphics > Head marker, Coloured name tag and Puck ping (shown for the pictures only, nothing saved)
                _local.Slots.Clear();
                _local.Slots.Add(new LocalPlayers.Slot { Device = kb, Team = 0, Colour = 0 });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 0, Colour = 0, Demo = true });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 1, Colour = 1, Demo = true });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 1, Colour = 1, Demo = true });
                _local.AssignTeams();
                _mainMenu.Show(MainMenu.Page.None);
                Settings.ShotMarkers = true;
                StartMatch(false);
                yield return null;
                _shotNoInput = true;
                yield return new WaitForSecondsRealtime(0.4f);
                yield return Shot("markers-countdown");
                while (_state != null && _state.Phase == Phase.Countdown) yield return null;
                yield return new WaitForSecondsRealtime(1.5f);
                yield return Shot("markers-play-1");
                yield return new WaitForSecondsRealtime(0.25f);
                yield return Shot("markers-play-2");
                yield return new WaitForSecondsRealtime(0.25f);
                // a used boost, so its bar shows under the head marker
                if (_state != null && _state.Players.Length > 0) _state.Players[0].DashCharge = Fix.Ratio(1, 3);
                yield return new WaitForSecondsRealtime(0.1f);
                yield return Shot("markers-play-3");
                // Cannon Ball charging: motes drawn into the puck
                _shotAbsorb = 0.7f;
                yield return new WaitForSecondsRealtime(0.6f);
                yield return Shot("markers-cannon");
                // full: no more sparks, a soft glow
                _shotAbsorb = 1f;
                yield return new WaitForSecondsRealtime(1.0f);
                yield return Shot("markers-cannon-full");
                _shotAbsorb = 0f;
                Settings.ShotMarkers = false;
                _shotNoInput = false;
                GoMainMenu();
            }

            if (want("clip"))
            {
                // carried puck pulled into the player against the boards (drawn on top of the body)
                _shotWholeRink = true;
                _local.Slots.Add(new LocalPlayers.Slot { Device = kb, Team = 0, Colour = 0, Name = "FancyDuck" });
                _local.AssignTeams();
                _mainMenu.Show(MainMenu.Page.None);
                StartMatch(true);
                yield return new WaitForSecondsRealtime(0.4f);
                var top = _sim.Map.BoundsMax.Y;
                _state.Players[0].Pos = new FixVec2(Fix.Zero, top - Fix.FromInt(2));
                _state.Players[0].Facing = new FixVec2(Fix.Zero, Fix.One);
                _state.Players[0].Vel = FixVec2.Zero;
                _state.Carrier = 0;
                _state.PuckPos = _state.Players[0].Pos;
                for (var t = 0; t < 120; t++)
                {
                    _sim.Step(_state, new[] { new PlayerInput { MoveY = 127 } });
                    if (_sim.PuckClippedInCarrier(_state)) break;
                }
                Debug.Log("Ultra Puck clip shot: clipped=" + _sim.PuckClippedInCarrier(_state) + " carrier=" + _state.Carrier
                    + " puck=" + _state.PuckPos + " player=" + _state.Players[0].Pos);
                yield return new WaitForSecondsRealtime(0.2f);
                yield return Shot("puck-clip");
                _shotWholeRink = false;
                GoMainMenu();
            }

            if (want("ice"))
            {
                // a few ice trails, then the camera moved: the sheen should have slid along them
                _local.Slots.Add(new LocalPlayers.Slot { Device = kb, Team = 0 });
                _mainMenu.Show(MainMenu.Page.None);
                StartMatch(true);
                yield return new WaitForSecondsRealtime(1f);
                var ice = new List<IcePoint>();
                for (var t = 0; t < 3; t++)
                    for (var k = 0; k < 30; k++)
                    {
                        var a = new Vector2(-8f + t * 7f, -6f + t * 2f) + new Vector2(0.55f, 0.8f - t * 0.6f).normalized * (k * 0.4f);
                        ice.Add(new IcePoint { Pos = new FixVec2(Fix.FromDecimal((decimal)a.x), Fix.FromDecimal((decimal)a.y)), Trail = 900 + t, Team = 1, Slow = Fix.Ratio(1, 10), Melt = Fix.FromInt(60) });
                    }
                _state.Ice = ice.ToArray();
                _state.IceTrails = 903;
                yield return new WaitForSecondsRealtime(0.6f);
                yield return Shot("ice-1");
                _shotNudge = new Vector2(3f, 1.5f);
                yield return new WaitForSecondsRealtime(1.5f);
                yield return Shot("ice-2");
                _shotNudge = Vector2.zero;
                GoMainMenu();
            }

            if (want("stone"))
            {
                // Stone Wall: one standing, one crumbling; and a crowd round the puck (their name tags fade)
                _shotWholeRink = true;
                _local.Slots.Add(new LocalPlayers.Slot { Device = kb, Team = 0, Colour = 0 });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 0, Colour = 2, Demo = true });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 1, Colour = 1, Demo = true });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 1, Colour = 1, Demo = true });
                _local.AssignTeams();
                _mainMenu.Show(MainMenu.Page.None);
                StartMatch(false);
                yield return new WaitForSecondsRealtime(3.5f);
                _shotNoInput = true;
                System.Func<double, double, FixVec2> at = (x, y) => new FixVec2(Fix.FromDecimal((decimal)x), Fix.FromDecimal((decimal)y));
                var stones = new List<Stone>();
                for (var k = 0; k < 10; k++)
                    stones.Add(new Stone { A = at(-14 + k * 0.8, -7 + k * 0.35), B = at(-14 + (k + 1) * 0.8, -7 + (k + 1) * 0.35), Life = Fix.FromDecimal(3.5m - k * 0.05m), Wall = 900 });
                for (var k = 0; k < 6; k++)
                    stones.Add(new Stone { A = at(-12 + k * 0.8, 6), B = at(-12 + (k + 1) * 0.8, 6), Life = Fix.FromDecimal(0.38m - k * 0.01m), Wall = 901 });
                _state.Stones = stones.ToArray();
                _state.StoneWalls = 901;
                // the crowd
                var spots = new[] { at(6, 0.6), at(4.9, 2.4), at(7.2, 2.6), at(6.1, 3.9) };
                for (var j = 0; j < _state.Players.Length && j < spots.Length; j++) { _state.Players[j].Pos = spots[j]; _state.Players[j].Vel = FixVec2.Zero; }
                _state.Carrier = -1;
                _state.PuckPos = at(6, 2.3);
                _state.PuckVel = FixVec2.Zero;
                // sped up (orange arrows) and slowed (black arrows)
                if (_state.Players.Length > 2) { _state.Players[1].Fast = Fix.Ratio(6, 10); _state.Players[1].FastTime = Fix.FromInt(9); _state.Players[2].Slow = Fix.Ratio(1, 10); _state.Players[2].SlowTime = Fix.FromInt(9); }
                yield return new WaitForSecondsRealtime(0.15f);
                yield return Shot("stone-1");
                yield return new WaitForSecondsRealtime(0.3f);
                yield return Shot("stone-2");
                _shotNoInput = false;
                _shotWholeRink = false;
                GoMainMenu();
            }

            if (want("extrapucks"))
            {
                // More Pucks: an extra puck shot at a full charge (Stone Wall, Ice Trail, Cannon Ball), another carried by
                // the other team, the puck loose: all drawn the same
                _shotWholeRink = true;
                _local.Slots.Add(new LocalPlayers.Slot { Device = kb, Team = 0, Colour = 0 });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 1, Colour = 1, Demo = true });
                _local.AssignTeams();
                _mainMenu.Show(MainMenu.Page.None);
                StartMatch(false);
                _shotNoInput = true;
                while (_state != null && _state.Phase == Phase.Countdown) yield return null;
                if (_state.Players.Length > 1)
                {
                    foreach (var id in new[] { "ultrapuck.icetrail", "ultrapuck.stonewall", "ultrapuck.cannonball", "ultrapuck.morepucks", "ultrapuck.morepucks" })
                    {
                        var c = _cards != null ? _cards.ById(id) : null;
                        if (c != null) _sim.GiveCard(_state, _state.Players[0], c.Index);
                    }
                    _cards.Recompute(_state);
                    _sim.FaceOff(_state);
                    while (_state.Phase == Phase.Countdown) yield return null;
                    System.Func<double, double, FixVec2> at = (x, y) => new FixVec2(Fix.FromDecimal((decimal)x), Fix.FromDecimal((decimal)y));
                    var me = _state.Players[0];
                    var them = _state.Players[1];
                    me.Pos = at(-12, -4); me.Vel = FixVec2.Zero; me.Facing = new FixVec2(Fix.One, Fix.Ratio(1, 5)).Normalized;
                    them.Pos = at(6, 6); them.Vel = FixVec2.Zero;
                    _state.Carrier = -1; _state.PuckPos = at(2, 8); _state.PuckVel = FixVec2.Zero;
                    if (_state.ExtraPucks.Length >= 2)
                    {
                        _state.ExtraPucks[0].Carrier = 1; _state.ExtraPucks[0].Pos = them.Pos;
                        _state.ExtraPucks[1].Carrier = 0; _state.ExtraPucks[1].Pos = me.Pos;
                        me.Charge = Fix.One; // (let go next tick: a full-charge shot)
                    }
                    yield return new WaitForSecondsRealtime(0.35f);
                    yield return Shot("extrapucks-1");
                    yield return new WaitForSecondsRealtime(0.4f);
                    yield return Shot("extrapucks-2");
                }
                _shotNoInput = false;
                _shotWholeRink = false;
                GoMainMenu();
            }

            if (want("browse"))
            {
                // the main menu's card list, with some made-up pick counts from two other players (not saved)
                var fake = new CardStatsTable();
                var names = new[] { "Alex", "Sam" };
                for (var who = 0; who < names.Length; who++)
                {
                    var person = new CardStatsTable.Person { Name = names[who] };
                    for (var c = 0; c < _cards.Cards.Count; c++) if ((c + who) % 3 != 0) person.Picks[_cards.Cards[c].Id] = 1 + (c * 7 + who * 3) % 9;
                    fake.People["test:" + who] = person;
                }
                CardStats.In(fake.ToBytes());
                OpenCards();
                yield return new WaitForSecondsRealtime(2f);
                yield return Shot("card-stats");
                _cardScreen.CloseBrowser();
                yield return new WaitForSecondsRealtime(1.5f);
            }

            if (want("slots"))
            {
                // Slot Machine reels: one spinning, one stopping, one landed on a win, one landed on nothing
                _shotWholeRink = true;
                _local.Slots.Add(new LocalPlayers.Slot { Device = kb, Team = 0, Colour = 0 });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 0, Colour = 0, Demo = true });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 1, Colour = 1, Demo = true });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 1, Colour = 1, Demo = true });
                _local.AssignTeams();
                _mainMenu.Show(MainMenu.Page.None);
                StartMatch(false);
                yield return new WaitForSecondsRealtime(3.5f);
                _shotNoInput = true;
                var sm = _sim.Cards.ById("ultrapuck.slotmachine").Index;
                System.Func<double, double, FixVec2> at = (x, y) => new FixVec2(Fix.FromDecimal((decimal)x), Fix.FromDecimal((decimal)y));
                var spots = new[] { at(-12, 4), at(-4, 4), at(4, 4), at(12, 4) };
                for (var j = 0; j < _state.Players.Length && j < 4; j++)
                {
                    var p = _state.Players[j];
                    p.Cards = new[] { sm };
                    p.Pos = spots[j]; p.Vel = FixVec2.Zero;
                }
                _sim.Cards.Recompute(_state);
                var spin = _sim.T.SlotSpinTime;
                // spinning, nearly stopped (two reels landed), a win on Speed Up, three different (a loss)
                int[] reels = { 1 | (5 << 4) | (7 << 8), 2 | (2 << 4) | (6 << 8), 1 | (1 << 4) | (1 << 8), 3 | (8 << 4) | (4 << 8) };
                Fix[] left = { spin * Fix.Ratio(9, 10), spin * Fix.Ratio(15, 100), Fix.Ratio(1, 120), Fix.Ratio(1, 120) };
                int[] won = { 0, 0, 1, 0 };
                for (var j = 0; j < _state.Players.Length && j < 4; j++)
                {
                    var p = _state.Players[j];
                    p.SlotReels = reels[j]; p.SlotSpin = left[j]; p.SlotWin = won[j]; p.SlotSpins++;
                }
                yield return new WaitForSecondsRealtime(0.25f);
                yield return Shot("slots-1");
                yield return new WaitForSecondsRealtime(0.4f);
                yield return Shot("slots-2");
                _shotNoInput = false;
                _shotWholeRink = false;
                GoMainMenu();
            }

            if (want("swaptrail"))
            {
                _shotWholeRink = true;
                _local.Slots.Add(new LocalPlayers.Slot { Device = kb, Team = 0, Colour = 0 });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 0, Colour = 0, Demo = true });
                _local.AssignTeams();
                _mainMenu.Show(MainMenu.Page.None);
                StartMatch(true);
                yield return new WaitForSecondsRealtime(0.6f);
                _shotNoInput = true;
                _state.Players[0].Pos = new FixVec2(Fix.FromInt(-12), Fix.FromInt(-4));
                _state.Players[1].Pos = new FixVec2(Fix.FromInt(10), Fix.FromInt(5));
                yield return new WaitForSecondsRealtime(0.2f);
                _effects.SwapTrail(_players[0].Root.transform.localPosition, _players[1].Root.transform, Palette.Team(0));
                yield return new WaitForSecondsRealtime(0.18f);
                yield return Shot("swaptrail-1");
                yield return new WaitForSecondsRealtime(0.3f);
                yield return Shot("swaptrail-2");
                _shotNoInput = false;
                _shotWholeRink = false;
                GoMainMenu();
            }

            if (want("swapburst"))
            {
                // the Swap teleport burst in each team's colour: red on the left, blue on the right
                _shotWholeRink = true;
                _local.Slots.Add(new LocalPlayers.Slot { Device = kb, Team = 0, Colour = 0 });
                _local.AssignTeams();
                _mainMenu.Show(MainMenu.Page.None);
                StartMatch(true);
                yield return new WaitForSecondsRealtime(0.6f);
                _shotNoInput = true;
                _effects.SwapBurst(new Vector2(-14f, 4f), new Vector2(-6f, -4f), Palette.TeamColour(0));
                _effects.SwapBurst(new Vector2(6f, 4f), new Vector2(14f, -4f), Palette.TeamColour(1));
                yield return new WaitForSecondsRealtime(0.12f);
                yield return Shot("swapburst");
                _shotNoInput = false;
                _shotWholeRink = false;
                GoMainMenu();
            }

            if (want("portal"))
            {
                // the face-off groups in front of the nets; then two portals (one on a curved corner, one on the back of
                // a net) and the puck going through
                _shotWholeRink = true;
                _local.Slots.Add(new LocalPlayers.Slot { Device = kb, Team = 0, Colour = 0 });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 0, Colour = 0, Demo = true });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 0, Colour = 0, Demo = true });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 1, Colour = 1, Demo = true });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 1, Colour = 1, Demo = true });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 1, Colour = 1, Demo = true });
                _local.AssignTeams();
                _mainMenu.Show(MainMenu.Page.None);
                StartMatch(false);
                yield return new WaitForSecondsRealtime(0.6f);
                yield return Shot("faceoff");
                yield return new WaitForSecondsRealtime(3f);
                _shotNoInput = true;
                System.Func<double, double, FixVec2> at = (x, y) => new FixVec2(Fix.FromDecimal((decimal)x), Fix.FromDecimal((decimal)y));
                var mn = _sim.Map.BoundsMin; var mx = _sim.Map.BoundsMax;
                var corner = new FixVec2(mn.X + Fix.FromInt(3), mx.Y - Fix.FromInt(3));
                var from0 = at(-14, 2);
                var behind = Fix.Zero;
                foreach (var g in _sim.Map.Goals) if (g.Team == 1) behind = g.Max.X + Fix.FromInt(3);
                _state.PortalShots = new[]
                {
                    new Shot { Pos = from0, Vel = (corner - from0).Normalized * _sim.T.PortalShotSpeed, Owner = 0, Life = Fix.FromInt(3), Kind = 0 },
                    new Shot { Pos = new FixVec2(behind, Fix.Zero), Vel = new FixVec2(-_sim.T.PortalShotSpeed, Fix.Zero), Owner = 0, Life = Fix.FromInt(3), Kind = 1 },
                };
                yield return new WaitForSecondsRealtime(0.8f);
                Debug.Log("Ultra Puck portal shot: portals=" + _state.Portals.Length);
                if (_state.Portals.Length > 1)
                {
                    // slowly, so the shots catch them half way: the puck into one portal, a player into the other
                    var wh = _sim.T.WallThickness * Fix.Half;
                    var po = _state.Portals[0];
                    _state.Carrier = -1;
                    _state.PuckPos = po.Pos + po.Normal * (wh + Fix.Ratio(45, 100));
                    _state.PuckVel = -po.Normal * Fix.FromInt(3);
                    var pq = _state.Portals[1];
                    var who = _state.Players.Length - 1;
                    _state.Players[who].Pos = pq.Pos + pq.Normal * (wh + Fix.Ratio(7, 10));
                    _state.Players[who].Vel = -pq.Normal * Fix.FromInt(3);
                }
                yield return new WaitForSecondsRealtime(0.2f);
                yield return Shot("portal-1");
                yield return new WaitForSecondsRealtime(0.15f);
                yield return Shot("portal-2");
                _shotNoInput = false;
                _shotWholeRink = false;
                GoMainMenu();
            }

            if (want("portalwall"))
            {
                // a random rink with round posts and deflectors beside the nets: a portal shot at a post (none sticks)
                // and one at a deflector (it sits in the deflector's middle)
                var seed = 0; int post = -1, defl = -1;
                for (var sd = 1; sd < 5000 && seed == 0; sd++)
                {
                    var m = RinkGen.Make(sd);
                    post = -1; defl = -1;
                    for (var w = 1; w < m.WallLines.Count; w++)
                    {
                        if (m.WallClosed[w] && m.WallLines[w].Length == 8 && m.LineLength(w).ToFloat() < 10f) post = w;
                        if (!m.WallClosed[w] && m.WallLines[w].Length == 2 && Mathf.Abs(m.LineLength(w).ToFloat() - (float)RinkGen.DeflectorLength) < 0.05f
                            && m.WallLines[w][0].X > Fix.Zero && m.WallLines[w][0].Y > Fix.Zero) defl = w;
                    }
                    if (post >= 0 && defl >= 0) seed = sd;
                }
                Debug.Log("Ultra Puck portalwall shot: seed " + seed);
                if (seed > 0)
                {
                    _shotWholeRink = true;
                    UseSeedRink(seed);
                    _local.Slots.Add(new LocalPlayers.Slot { Device = kb, Team = 0, Colour = 0 });
                    _local.AssignTeams();
                    _mainMenu.Show(MainMenu.Page.None);
                    StartMatch(true); // free play: stays on this rink (a match would load the saved rink)
                    yield return new WaitForSecondsRealtime(4f);
                    _shotNoInput = true;
                    var map = _sim.Map;
                    var a = map.WallLines[defl][0]; var b = map.WallLines[defl][1];
                    var mid = (a + b) / Fix.Two;
                    var along = (b - a).Normalized;
                    var n = new FixVec2(-along.Y, along.X);
                    if (FixVec2.Dot(n, -mid) < Fix.Zero) n = -n;
                    var c = FixVec2.Zero;
                    foreach (var p in map.WallLines[post]) c += p;
                    c = c / Fix.FromInt(map.WallLines[post].Length);
                    Debug.Log("Ultra Puck portalwall shot: rink seed " + map.Seed + ", post at " + c.X.ToFloat() + ", " + c.Y.ToFloat() + ", deflector middle at " + mid.X.ToFloat() + ", " + mid.Y.ToFloat());
                    var fromD = mid + along * Fix.One + n * Fix.FromInt(4); // off its middle on purpose: it snaps to the middle
                    var fromP = c + new FixVec2(Fix.Zero, -Fix.FromInt(4));
                    _state.Players[0].Pos = fromD;
                    _state.PortalShots = new[]
                    {
                        new Shot { Pos = fromD, Vel = -n * _sim.T.PortalShotSpeed, Owner = 0, Life = Fix.FromInt(3), Kind = 0 },
                        new Shot { Pos = fromP, Vel = new FixVec2(Fix.Zero, _sim.T.PortalShotSpeed), Owner = 0, Life = Fix.FromInt(3), Kind = 1 },
                    };
                    yield return new WaitForSecondsRealtime(0.8f);
                    foreach (var po in _state.Portals) Debug.Log("Ultra Puck portalwall shot: portal on wall " + po.Wall + " (deflector " + defl + ", post " + post + ") " + (po.Pos - mid).Length.ToFloat() + " from the deflector's middle");
                    yield return Shot("portal-wall");
                    _shotNoInput = false;
                    _shotWholeRink = false;
                    GoMainMenu();
                    UseMap(Mathf.Max(0, _mapFiles.IndexOf(PlayerPrefs.GetString("map_file", "hockey-rink.json"))), false);
                }
            }

            if (want("newrinks"))
            {
                // the first few Pinwheel and Two bowls random rinks, each in free play from above
                foreach (var kind in new[] { RinkGen.Pinwheel, RinkGen.Bowls })
                {
                    var shown = 0;
                    for (var sd = 1; sd < 2000 && shown < 4; sd++)
                    {
                        if (RinkGen.KindOf(sd) != kind) continue;
                        shown++;
                        _shotWholeRink = true;
                        UseSeedRink(sd);
                        _local.Slots.Clear();
                        _local.Slots.Add(new LocalPlayers.Slot { Device = kb, Team = 0, Colour = 0 });
                        _local.AssignTeams();
                        _mainMenu.Show(MainMenu.Page.None);
                        StartMatch(true);
                        yield return new WaitForSecondsRealtime(2.5f);
                        yield return Shot("rink-" + (kind == RinkGen.Pinwheel ? "pinwheel" : "bowls") + "-" + sd);
                        if (kind == RinkGen.Pinwheel)
                        {
                            // a moment later: the blades have turned
                            yield return new WaitForSecondsRealtime(1f);
                            yield return Shot("rink-pinwheel-" + sd + "-later");
                        }
                        _shotWholeRink = false;
                        GoMainMenu();
                    }
                }
                UseMap(Mathf.Max(0, _mapFiles.IndexOf(PlayerPrefs.GetString("map_file", "hockey-rink.json"))), false);
            }

            if (want("carry"))
            {
                // Friendly Fire: orange carrying a teammate who has the puck, then the throw; blue's pylon goalie with
                // three cards (55% bigger each) in front of its net
                _shotWholeRink = true;
                _local.Slots.Add(new LocalPlayers.Slot { Device = kb, Team = 0, Colour = 0 });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 0, Colour = 2, Demo = true });
                _local.Slots.Add(new LocalPlayers.Slot { Team = 1, Colour = 1, Demo = true });
                _local.AssignTeams();
                _mainMenu.Show(MainMenu.Page.None);
                StartMatch(false);
                yield return new WaitForSecondsRealtime(3.5f);
                Debug.Log("Ultra Puck carry shot: cards " + (_sim.Cards != null));
                int ff = _sim.Cards.ById("ultrapuck.friendlyfire").Index, pg = _sim.Cards.ById("ultrapuck.pylongoalie").Index;
                // whoever ended up on player 0's team is the one carried; the other side gets the pylon cards
                int mate = -1, foe = -1;
                for (var j = 1; j < _state.Players.Length; j++)
                    if (_state.Players[j].Team == _state.Players[0].Team) { if (mate < 0) mate = j; } else if (foe < 0) foe = j;
                if (mate < 0 || foe < 0) { Debug.Log("Ultra Puck carry shot: teams didn't come out 2v1"); mate = 1; foe = 2; }
                _state.Players[0].Cards = new[] { ff };
                _state.Players[foe].Cards = new[] { pg, pg, pg };
                _sim.Cards.Recompute(_state);
                _sim.PlacePylons(_state);
                _state.Players[0].Pos = new FixVec2(Fix.FromInt(-4), Fix.FromInt(-3));
                _state.Players[0].Facing = FixVec2.Right;
                _state.Players[0].Vel = FixVec2.Zero;
                _state.Players[mate].HeldBy = 0;
                _state.Players[foe].Pos = new FixVec2(Fix.FromInt(-12), Fix.FromInt(8));
                _state.Carrier = mate;
                _state.PuckTeam = _state.Players[0].Team;
                _seenCarrier = mate; // (no handing the human over to the carrier)
                _shotNoInput = true;
                _state.PuckPos = _state.Players[0].Pos + FixVec2.Right * Fix.Two;
                Debug.Log("Ultra Puck carry shot: pylons=" + _state.Pylons.Length + (_state.Pylons.Length > 0 ? " radius=" + _state.Pylons[0].Radius : ""));
                yield return new WaitForSecondsRealtime(0.2f);
                yield return new WaitForSecondsRealtime(0.1f);
                yield return Shot("carry-1");
                // the throw: a half charge let go
                _state.Players[0].Charge = Fix.Half;
                _sim.Step(_state, new PlayerInput[_state.Players.Length]);
                Debug.Log("Ultra Puck carry shot: held by " + _state.Players[mate].HeldBy + ", toss " + _state.Players[mate].TossTime + ", carrier " + _state.Carrier + " (mate " + mate + "), vel " + _state.Players[mate].Vel);
                yield return new WaitForSecondsRealtime(0.25f);
                yield return Shot("carry-2");
                _shotNoInput = false;
                _shotWholeRink = false;
                GoMainMenu();
            }

            if (want("dash"))
            {
                // dashing up while looking right (Dash direction: Where you move): the streaks trail below, not to the left
                _shotWholeRink = true;
                _local.Slots.Add(new LocalPlayers.Slot { Device = kb, Team = 0, Colour = 0 });
                _local.AssignTeams();
                _mainMenu.Show(MainMenu.Page.None);
                StartMatch(true);
                yield return new WaitForSecondsRealtime(0.6f);
                _shotNoInput = true;
                var me = _state.Players[0];
                me.Pos = FixVec2.Zero;
                me.Facing = FixVec2.Right;
                me.Vel = new FixVec2(Fix.Zero, Fix.FromInt(3));
                me.DashDir = new FixVec2(Fix.Zero, Fix.One);
                me.DashTime = _sim.T.DashHitTime * Fix.Ratio(3, 10);
                me.DashCoast = Fix.Zero;
                yield return null;
                yield return Shot("dash");
                // a fresh dash to the right: the bow shock at its widest, sparks flying off it
                _shotWholeRink = false;
                me.Pos = new FixVec2(Fix.FromInt(-3), Fix.Zero);
                me.Vel = FixVec2.Right * _sim.T.DashSpeed;
                me.DashDir = FixVec2.Right;
                me.DashTime = _sim.T.DashHitTime;
                for (var f = 0; f < 4; f++) yield return null;
                yield return Shot("dash-check");
                _shotNoInput = false;
                _shotWholeRink = false;
                GoMainMenu();
            }

            Debug.Log("Ultra Puck: screenshots done in " + ShotDir);
            Application.Quit();
        }

        private int _videoFrame;

        /// <summary>Screenshot runs: <paramref name="count"/> frames in a row, as JPGs numbered on from the last (for a video).</summary>
        private System.Collections.IEnumerator VideoFrames(string dir, int count)
        {
            for (var k = 0; k < count; k++)
            {
                yield return new WaitForEndOfFrame();
                var tex = ScreenCapture.CaptureScreenshotAsTexture();
                File.WriteAllBytes(Path.Combine(dir, "f" + _videoFrame.ToString("D5") + ".jpg"), tex.EncodeToJPG(90));
                Destroy(tex);
                _videoFrame++;
            }
        }

        /// <summary>Screenshot runs without controls: nobody presses anything, or everyone holds charge/brake.</summary>
        private PlayerInput[] ShotInputs(int n)
        {
            var inputs = new PlayerInput[n];
            if (_shotHoldCharge) for (var k = 0; k < n; k++) inputs[k].Buttons = PlayerInput.ChargeBrake;
            return inputs;
        }

        private System.Collections.IEnumerator Shot(string name)
        {
            // nobody can hear a screenshot run: the log says which sounds each scene set off, and what the music is doing
            Debug.Log("Ultra Puck sound at " + name + ": " + Sound.Report());
            yield return new WaitForEndOfFrame();
            ScreenCapture.CaptureScreenshot(Path.Combine(ShotDir, name + ".png"));
            yield return null;
            yield return null;
        }

        /// <summary>The controllers the game can see, in the log (for working out controller problems).</summary>
        private static void LogDevices(string when)
        {
            var names = new List<string>();
            foreach (var g in UnityEngine.InputSystem.Gamepad.all) names.Add(g.displayName + " (" + g.layout + ")");
            Debug.Log("Ultra Puck: controllers " + when + ": " + (names.Count == 0 ? "none" : string.Join(", ", names.ToArray())));
        }

        // ------------------------------------------------------------------ card text while running

        // Saving in the card editor (Tools/card_editor.py, which copies the file into the local builds too) shows
        // up without a restart: every half second the card files' save times are looked at, and when one changes
        // its words and looks are copied onto the cards already loaded and any cards on screen are made again.
        // Never the rules (stats, limits, odds, tier, chaos): those could change a match half way, or split an
        // online game. They wait for the next start.
        private float _cardsCheckAt;
        private System.DateTime _cardsStamp;

        private void WatchCards()
        {
            if (_cards == null || Time.unscaledTime < _cardsCheckAt) return;
            _cardsCheckAt = Time.unscaledTime + 0.5f;
            try
            {
                if (!Directory.Exists(CardsFolder)) return;
                var files = Directory.GetFiles(CardsFolder, "*.json");
                System.Array.Sort(files, System.StringComparer.Ordinal);
                var stamp = System.DateTime.MinValue;
                foreach (var f in files) { var t = File.GetLastWriteTimeUtc(f); if (t > stamp) stamp = t; }
                if (_cardsStamp == System.DateTime.MinValue) { _cardsStamp = stamp; return; } // (the first look: as loaded)
                if (stamp == _cardsStamp) return;
                _cardsStamp = stamp;
                var fresh = new CardLibrary();
                foreach (var f in files) fresh.AddJson(File.ReadAllText(f), Path.GetFileName(f));
                var n = 0;
                foreach (var c in _cards.Cards)
                {
                    var d = fresh.ById(c.Id);
                    if (d == null) continue;
                    CopyLooks(d, c);
                    n++;
                }
                _cardScreen.Remake();
                Debug.Log("Ultra Puck: card file saved, " + n + " cards' words and looks updated");
            }
            catch (System.Exception ex)
            {
                // most likely caught half written: look again next time
                Debug.LogWarning("Ultra Puck: card file changed but couldn't be read yet (" + ex.Message + ")");
                _cardsStamp = new System.DateTime(1);
            }
        }

        /// <summary>A card's words and looks (display only) from a newer copy of it.</summary>
        private static void CopyLooks(CardDef from, CardDef to)
        {
            to.Name = from.Name; to.Text = from.Text; to.Art = from.Art; to.Flavor = from.Flavor; to.Color = from.Color;
            to.Finish = from.Finish; to.Glare = from.Glare; to.TextBoxes = from.TextBoxes; to.TextOutline = from.TextOutline;
            to.SoftShadow = from.SoftShadow; to.ShadowPool = from.ShadowPool; to.PureBlack = from.PureBlack; to.Aura = from.Aura;
            to.TextAlign = from.TextAlign;
            to.Face.Clear();
            to.Face.AddRange(from.Face);
        }

        /// <summary>Every card file in StreamingAssets/Cards, in name order (so every PC numbers the cards the same).</summary>
        private CardLibrary LoadCards()
        {
            var lib = new CardLibrary();
            try
            {
                if (!Directory.Exists(CardsFolder)) return lib;
                var files = Directory.GetFiles(CardsFolder, "*.json");
                System.Array.Sort(files, System.StringComparer.Ordinal);
                foreach (var f in files) lib.AddJson(File.ReadAllText(f), Path.GetFileName(f));
                Debug.Log("Ultra Puck: " + lib.Cards.Count + " cards from " + files.Length + " file(s)");
            }
            catch (System.Exception ex)
            {
                // a broken card file shouldn't stop the game: play without cards and say why
                Debug.LogError("Ultra Puck: couldn't load the cards: " + ex.Message);
                _error = null;
                return null;
            }
            return lib;
        }

        private void SetUpCamera()
        {
            _cam = Camera.main;
            if (_cam == null) _cam = new GameObject("Camera").AddComponent<Camera>();
            _cam.orthographic = true;
            _cam.clearFlags = CameraClearFlags.SolidColor;
            _cam.backgroundColor = Palette.Background;
            _cam.cullingMask &= ~(1 << CardScreen.Layer);
            _cam.transform.position = new Vector3(0f, 0f, -10f);
            _cam.transform.rotation = Quaternion.identity;
            UpdateCamera(false, true);
        }

        // ------------------------------------------------------------------ camera

        private const float RinkMargin = 1.2f, ScoreBarShare = 0.09f;
        private Vector2 _camPos, _camVel;
        private float _camSize, _camSizeVel;

        /// <summary>
        /// The dynamic camera: frames every player and the puck with room around them, zooming out as they spread
        /// and in as they bunch up, eased so it never jerks; never shows more than the whole rink, and never pans
        /// past its edges. The zoom and smoothing settings set how close it gets and how quickly it follows. With
        /// <paramref name="follow"/> off (lobby, or the "whole rink" setting) it shows the whole rink.
        /// </summary>
        private void UpdateCamera(bool follow, bool snap = false)
        {
            var rink = PlayRink;
            var mapMin = V.Of(rink.BoundsMin) - Vector2.one * RinkMargin;
            var mapMax = V.Of(rink.BoundsMax) + Vector2.one * RinkMargin;
            var aspect = Mathf.Max(0.1f, _cam.aspect);
            var keep = 1f - ScoreBarShare; // the part of the screen below the score bar
            var zoom = Settings.CameraZoom;
            var padding = Mathf.Lerp(3.5f, 9f, zoom);        // room around the action
            var minHalfHeight = Mathf.Lerp(7.5f, 14f, zoom); // the closest it gets

            Vector2 lo = mapMin, hi = mapMax;
            var goalHero = GoalZoomHero();
            if (goalHero)
            {
                // ease onto the scorer (not a hard cut, not a close-up) and keep following them
                var at = V.Of3(_players[_state.LastGoalPlayer].Root.transform.position);
                // swallowed by their own Black Hole: watch the hole they went into, not where their body was
                var scorer = _state.Players[_state.LastGoalPlayer];
                if (scorer.Swallowed && scorer.OutTime > Fix.Zero) at = V.Of(scorer.OutFrom);
                var pad = 5.5f;
                lo = at - Vector2.one * pad;
                hi = at + Vector2.one * pad;
                minHalfHeight = Mathf.Min(minHalfHeight, 6.8f);
            }
            else if (_mode == Mode.Replay && _viewer.Following >= 0 && _viewer.Following < _players.Count && _players[_viewer.Following].Root != null)
            {
                // a replay's camera on one player
                var at = V.Of3(_players[_viewer.Following].Root.transform.position);
                lo = at - Vector2.one * 6f;
                hi = at + Vector2.one * 6f;
                minHalfHeight = Mathf.Min(minHalfHeight, 7.5f);
            }
            else if (follow && _players.Count > 0)
            {
                lo = hi = V.Of3(_puck.Root.transform.position);
                foreach (var p in _players)
                {
                    if (p.Out) continue; // knocked out of the rink: the camera stays on the ice
                    var at = V.Of3(p.Root.transform.position);
                    lo = Vector2.Min(lo, at); hi = Vector2.Max(hi, at);
                }
                lo -= Vector2.one * padding; hi += Vector2.one * padding;
            }
            var normalSize = Mathf.Max((hi.y - lo.y) / 2f / keep, (hi.x - lo.x) / 2f / aspect, minHalfHeight);

            // Charge Zoom: while someone on this PC charges a shot, pull back until the goal they're attacking is in view
            var goal = Vector2.zero; var charge = 0f;
            var zooming = follow && !goalHero && Settings.ChargeZoom && LocalCharge(out goal, out charge);
            if (zooming)
            {
                var gLo = Vector2.Min(lo, goal - Vector2.one * 2.5f);
                var gHi = Vector2.Max(hi, goal + Vector2.one * 2.5f);
                // most of the way out early in the charge, so the net is in view while you line the shot up
                var k = Mathf.Clamp01(charge / 0.4f);
                k = 1f - (1f - k) * (1f - k);
                lo = Vector2.Lerp(lo, gLo, k);
                hi = Vector2.Lerp(hi, gHi, k);
            }

            // half the view height that fits the box below the score bar, not closer than the minimum, not wider than the rink
            var whole = Mathf.Max((mapMax.y - mapMin.y) / 2f / keep, (mapMax.x - mapMin.x) / 2f / aspect);
            var size = Mathf.Max((hi.y - lo.y) / 2f / keep, (hi.x - lo.x) / 2f / aspect, minHalfHeight);
            if (zooming && Settings.ChargeZoomMax > 0) size = Mathf.Min(size, normalSize * Settings.ChargeZoomMax / 100f);
            size = Mathf.Min(size, whole);

            // centre on the box, then keep the view inside the rink (centred when the view is wider than the rink)
            var halfW = size * aspect;
            var halfH = size * keep;
            var c = (lo + hi) / 2f;
            if (goalHero)
            {
                // stay locked on the scorer — never jump the view to rink centre
                if (halfW * 2f < mapMax.x - mapMin.x) c.x = Mathf.Clamp(c.x, mapMin.x + halfW, mapMax.x - halfW);
                if (halfH * 2f < mapMax.y - mapMin.y) c.y = Mathf.Clamp(c.y, mapMin.y + halfH, mapMax.y - halfH);
            }
            else
            {
                c.x = halfW * 2f >= mapMax.x - mapMin.x ? (mapMin.x + mapMax.x) / 2f : Mathf.Clamp(c.x, mapMin.x + halfW, mapMax.x - halfW);
                c.y = halfH * 2f >= mapMax.y - mapMin.y ? (mapMin.y + mapMax.y) / 2f : Mathf.Clamp(c.y, mapMin.y + halfH, mapMax.y - halfH);
            }
            var pos = new Vector2(c.x, c.y + size * ScoreBarShare); // shift up so the score bar sits over empty space
            pos += _shotNudge;

            if (_shotCamSize > 0f) { pos = _shotCamAt; size = _shotCamSize; snap = true; }
            if (snap) { _camPos = pos; _camSize = size; _camVel = Vector2.zero; _camSizeVel = 0f; }
            else
            {
                var smooth = Mathf.Lerp(0.12f, 0.8f, Settings.CameraSmoothing);
                if (zooming) smooth *= 0.5f; // pulling back for a shot shouldn't lag behind it
                if (goalHero) smooth = Mathf.Max(smooth, 0.45f); // ease in on the scorer (no hard cut)
                _camPos = Vector2.SmoothDamp(_camPos, pos, ref _camVel, smooth, Mathf.Infinity, Clock.Dt);
                _camSize = Mathf.SmoothDamp(_camSize, size, ref _camSizeVel, smooth * 1.3f, Mathf.Infinity, Clock.Dt);
            }

            // screen shake after hits: a quick random jolt that dies away (scaled with the zoom, so it feels the same)
            _shake = Mathf.MoveTowards(_shake * Mathf.Exp(-Clock.Dt * 9f), 0f, Clock.Dt * 0.05f);
            var amount = Settings.ShakeAmount;
            var jolt = _shake > 0.001f && amount > 0.01f ? Random.insideUnitCircle * _shake * amount * (_camSize / 12f) : Vector2.zero;
            _cam.transform.position = new Vector3(_camPos.x + jolt.x, _camPos.y + jolt.y, -10f);
            _cam.orthographicSize = _camSize;
            Shader.SetGlobalVector("_UltraPuckCam", new Vector4(_camPos.x, _camPos.y, 0f, 0f)); // the ice's reflection moves with the view
        }

        /// <summary>Live celebration before the replay wipe: frame the player who scored.</summary>
        private bool GoalZoomHero()
        {
            if (_state == null || _puck == null || _puck.Root == null) return false;
            if (_state.Phase != Phase.Scored) return false;
            if (_replay != null || _wipe.Active || _replayExit) return false;
            if (Clock.Now >= _goalZoomUntil) return false;
            var i = _state.LastGoalPlayer;
            return i >= 0 && i < _players.Count && _players[i].Root != null;
        }

        private void Update()
        {
            if (_sim == null) return;
            SteamNet.Update();
            WatchCards();
            TouchControls.Playing = InMatch && !_menus.IsOpen && !_cardScreen.Showing; // (the on-screen stick and buttons only show while you play)
            if (_mode == Mode.Online) OnlineColours();
            RinkColours();
            // the now-playing pop-up and the playlists window (menus, lobbies and the pause menu); while the window is
            // open, nothing else takes the controls
            var musicHere = _mode == Mode.Menu || _mode == Mode.Lobby || (_mode == Mode.Online && !OnlinePlaying) || (_menus.IsOpen && _mode != Mode.Editor);
            var replaysPage = _mode == Mode.Menu && (_mainMenu.Current == MainMenu.Page.Replays || _mainMenu.Current == MainMenu.Page.Saved || _mainMenu.Current == MainMenu.Page.History);
            _music.Tick(musicHere && !Updater.Busy, !replaysPage); // (N deletes a replay there)
            LobbySeedRink();
            // (screenshot runs take no input at all: a controller in use by a game the owner is playing mustn't change things, or saved settings)
            LocalPlayers.Blocked = SteamNet.OverlayOpen || _music.Busy || ShotDir != null;
            LocalPlayers.KeepDevicesOn();
            _local.ClaimPresses(); // (a controller pressed by someone whose controller dropped out takes their player back)
            InputMode.Update();
            if (Updater.Busy) { Cursor.visible = true; KeepMouseIn(false); AttractUpdate(); UpdateCamera(false); return; } // updating: the bots play on behind, nothing else
            var playing = _mode == Mode.Match || (_mode == Mode.Online && OnlinePlaying);
            WireMouseAim(playing);
            if (_mode == Mode.Editor)
            {
                // the rink maker: it runs the screen (and the camera) itself
                _maker.Tick();
                if (_mode == Mode.Editor)
                {
                    _maker.Frame(_cam);
                    _hud.enabled = false;
                    Cursor.visible = true;
                    KeepMouseIn(false);
                    Sound.Music(false, "");
                    _cardScreen.Frame(null);
                    return;
                }
            }
            _hud.enabled = true;
            CelebrateFrame();
            var menuWasOpen = _menus.IsOpen; // (a click on Resume closes it this frame: the cards mustn't take that click too)
            if (_mode == Mode.Online) OnlineUpdate();
            else if (_menus.IsOpen) _menus.Tick(MenusInput());
            else if (_mode == Mode.Menu)
            {
                if (_maker.Current == RinkMaker.State.Library) _maker.Tick(); // the Custom Rinks screen
                else _mainMenu.Tick();
                // only if the menu is still up: a button may just have started free play, and running the menu's
                // match now would put its bots (and its card-less rules) back in place of the new game
                if (_mode == Mode.Menu) AttractUpdate();
            }
            else if (_mode == Mode.Lobby) LobbyUpdate();
            else if (_mode == Mode.Replay) ReplayUpdate();
            else MatchUpdate();
            if (_mode == Mode.Menu && _menus.IsOpen) AttractUpdate();
            if (_mode == Mode.Lobby && _menus.IsOpen) LobbyArena(); // (the match settings are over it: the rink behind still shows them)
            if (_menus.IsOpen && _mode == Mode.Match) Show(_state, _state, 0f); // paused: hold the picture still
            UpdateCamera(_mode == Mode.Replay ? _viewer.CamMode != 1 : playing && Settings.FollowCamera && !_shotWholeRink);
            for (var k = _ripples.Count - 1; k >= 0; k--)
            {
                if (Clock.Now < _ripples[k].When) continue;
                var r = _ripples[k];
                _effects.Ripple(r.At, r.Colour, r.Size, r.Life);
                _ripples.RemoveAt(k);
            }
            DashPreview();
            _effects.Update();
            _styleFx.Update();
            if (ShotDir != null) CardStats.NoSave = true; // screenshot runs leave the player's card stats alone
            NotePicks();
            CardStats.Tick();
            // free play: the d-pad runs the puck drills (not with a menu or the cards up)
            LocalPlayers.PuckDrills = _free && _state != null && !_menus.IsOpen && !_cardScreen.Showing;
            _cardScreen.Sim = _sim;
            HostEndPick(playing);
            _cardScreen.InputOff = menuWasOpen || _menus.IsOpen;
            if (!_cardScreen.Showing) _cardMenuAt = -1f; // (a press from a pick that has ended doesn't open the menu on the next one)
            _cardScreen.Frame(playing ? _state : null);
            // the theme plays through the menus and lobbies; a match plays its own songs, one after another (see Sound)
            // (a rink's own song: first in a match there, and the theme while it's the main menu's rink)
            // (free play too, from a random song: not the rink's own, which a real match there starts with)
            Sound.Music(InMatch, _map != null && ((InMatch && !_free) || _mode == Mode.Menu) ? _map.Music : "");
            Sound.HoldMusic = _mainMenu.Current == MainMenu.Page.Loading; // no music until loading is done
            Sound.QuietMusic = _menus.IsOpen; // pause menu (and settings from it): music at half volume
            Sound.HearingMusic = _menus.HearingMusic; // unless you're on the Music slider
            // free play: match settings changed from the pause menu take effect as it closes (no restart needed)
            if (_free && _mode == Mode.Match && _sim != null && _state != null)
            {
                if (_menus.IsOpen) _freeRulesOpen = true;
                else if (_freeRulesOpen)
                {
                    _freeRulesOpen = false;
                    _sim.T.TakeRules(MatchTuning(true));
                    if (_cards != null) _cards.Recompute(_state); // (Wavedash for everyone)
                }
            }
            else _freeRulesOpen = false;
            // Show speed: this PC's first player (in a replay, whoever the camera follows)
            _hud.SpeedPlayer = _mode == Mode.Replay ? _viewer.Following : _mode == Mode.Online ? (_session != null ? _session.PlayerOf(0) : -1) : _mode == Mode.Match && _local.Slots.Count > 0 ? 0 : -1;
            _hud.Show(false, _free, _local, _state, _sim, _error, _menus.IsOpen || _cardScreen.Showing || (!playing && _mode != Mode.Replay));
            _hud.ReplaySave = _finished == null || _mode == Mode.Replay ? 0 : _finishedSaved ? 2 : 1;
            _hud.GameOverGuest = _mode == Mode.Online && (_session == null || !_session.IsHost);
            // hold View / Tab in a match: the scoreboard (cards and stats)
            _hud.Board = InMatch && !_free && !_menus.IsOpen && !_cardScreen.Showing && !Menus.Typing && (_local.SettingsHeld() || _shotBoard);
            // the same button while picking a card: the cards everyone holds, over the hand
            _hud.PickBoard = InMatch && !_menus.IsOpen && _cardScreen.Showing && !_cardScreen.Editing && !Menus.Typing && (_local.SettingsHeld() || _shotPickBoard);
            _cardScreen.ShowCounts = _hud.PickBoard;
            var onlineNow = _mode == Mode.Online && _session != null && OnlinePlaying;
            _hud.Banner = onlineNow ? OnlineBanner() : null;
            // the ping goes in the top-left under the FPS (it used to sit under the score, over the match clock);
            // the screenshot overlay shows a made-up one so the corner can be checked offline
            _hud.Ping = onlineNow ? "Ping " + Mathf.RoundToInt(_session.Ping * 1000f) + " ms" : Hud.ShotOverlay ? "Ping 42 ms" : null;
        }

        /// <summary>Mouse aiming for keyboard players, and a reticle instead of the system cursor in a match.</summary>
        private void WireMouseAim(bool playing)
        {
            var menus = _menus.IsOpen;
            var cards = _cardScreen.Showing;
            var open = menus || cards;
            _local.AllowMouseButtons = playing && !open && !LocalPlayers.Blocked;
            _local.MouseWorld = () =>
            {
                if (_cam == null) return null;
                var m = UnityEngine.InputSystem.Mouse.current;
                if (m == null) return null;
                var sp = m.position.ReadValue();
                // distance from the camera to the rink plane (z = 0)
                var w = _cam.ScreenToWorldPoint(new Vector3(sp.x, sp.y, Mathf.Abs(_cam.transform.position.z)));
                return new Vector2(w.x, w.y);
            };
            // local slot → match player (online seats aren't in the same order as this PC's slots)
            _local.PlayerWorld = i =>
            {
                var p = i;
                if (_mode == Mode.Online && _session != null)
                {
                    p = _session.PlayerOf(i);
                    if (p < 0) return Vector2.zero;
                }
                if (_state == null || p < 0 || p >= _state.Players.Length) return Vector2.zero;
                var steer = Simulation.Steers(_state, p); // swapped onto a bot teammate: aim from them
                if (steer >= 0) p = steer;
                return V.Of(_state.Players[p].Pos);
            };
            // reticle in a match (KBM); system cursor for menus and the card pick
            var reticle = playing && !open && !InputMode.Pad && _local.AnyKeyboardHuman();
            _hud.Reticle = reticle;
            // the one place the pointer is shown or hidden (it used to be left hidden after a match, e.g. back in the lobby):
            // always shown off the ice (menus, lobbies, players screens) and over menus / the card pick; hidden under the
            // reticle; otherwise in a match shown only while the mouse and keyboard were used last
            bool show;
            if (!playing || open) show = true;
            else if (reticle) show = false;
            else show = InputMode.Current == InputMode.Family.Keyboard;
            if (Cursor.visible != show) Cursor.visible = show;
            KeepMouseIn(reticle);
        }

        /// <summary>Settings > Controls > Keep mouse in window: the pointer can't leave the window (while playing, or always).</summary>
        private static void KeepMouseIn(bool playing)
        {
            var keep = Settings.KeepMouseIn;
            var want = Application.isFocused && !InputMode.Pad && (keep == 2 || (keep == 1 && playing)) ? CursorLockMode.Confined : CursorLockMode.None;
            if (Cursor.lockState != want) Cursor.lockState = want;
        }


        private void OnApplicationQuit()
        {
            CardStats.Save();
            if (_session != null) _session.Dispose();
            SteamNet.Shutdown();
        }

        // ------------------------------------------------------------------ main menu

        /// <summary>Bots playing a match behind the main menu.</summary>
        private void AttractUpdate()
        {
            var dt = 1f / _attractSim.T.TicksPerSecond;
            _attractAcc += Mathf.Min(Clock.Dt, 0.25f);
            var inputs = new PlayerInput[_attract.Players.Length];
            while (_attractAcc >= dt)
            {
                _attractPrev = _attract.Clone();
                Bot.AssignRoles(_attractSim, _attract); // (who chases, as in a match)
                for (var i = 0; i < inputs.Length; i++) inputs[i] = Bot.Think(_attractSim, _attract, i);
                _attractSim.Step(_attract, inputs);
                _attractAcc -= dt;
            }
            _sim = _attractSim;
            _state = _attract;
            Show(_attractPrev, _attract, _attractAcc / dt);
        }

        public void GoMainMenu()
        {
            DropRecording();
            _play.Open(PlayScreens.Page.None);
            if (_session != null) LeaveOnline(null);
            _local.Slots.Clear();
            _mode = Mode.Menu;
            _free = false;
            _sim = _matchSim;
            _mainMenu.Show(MainMenu.Page.Main);
        }

        public void GoLocalLobby()
        {
            PlayersRink();
            _mainMenu.Show(MainMenu.Page.None);
            _mainMenu.Message = null;
            _local.Slots.Clear();
            _sim = _matchSim;
            _mode = Mode.Lobby;
            _play.Open(PlayScreens.Page.Join);
        }

        public void StartFreePlayFrom(UnityEngine.InputSystem.InputDevice device)
        {
            _mainMenu.Show(MainMenu.Page.None);
            _mainMenu.Message = null;
            PlayersRink();
            _local.Slots.Clear(); // no bots to start with: add them from the pause menu when you want them
            _local.JoinDevice(device ?? (UnityEngine.InputSystem.InputDevice)UnityEngine.InputSystem.Keyboard.current);
            StartMatch(true);
        }

        public void OpenSettings() { _menus.OpenSettings(true); }

        /// <summary>
        /// The match is won (the winning goal goes in, or time runs out): confetti in the winners' colours and
        /// fireworks, once a match. Cleared on leaving the match.
        /// </summary>
        private void CelebrateFrame()
        {
            if (!InMatch || _free || _state == null || _sim == null)
            {
                if (_celebration.Active) _celebration.Stop();
                _celebrated = false;
                return;
            }
            var ph = _state.Phase;
            if (ph == Phase.Countdown || ph == Phase.Play || ph == Phase.Picking) { _celebrated = false; return; }
            if (_celebrated) return;
            if (ph == Phase.GameOver || (ph == Phase.Scored && _sim.FinalGoal(_state)))
            {
                _celebrated = true;
                _celebration.Begin(Palette.Team(_state.Score[0] > _state.Score[1] ? 0 : 1));
                Debug.Log("Ultra Puck: the match is won: confetti");
            }
        }

        /// <summary>The menus' controls this frame (none while a card grid is up over them: it reads them itself).</summary>
        private LocalPlayers.MenuInput MenusInput() { return _menus.Current == Menus.Page.Grid ? new LocalPlayers.MenuInput() : _local.Menu(); }

        /// <summary>The main menu's card list (with how often each is picked online).</summary>
        public void OpenCards()
        {
            if (_cards == null || _cards.Cards.Count == 0 || _cardScreen.Showing) { Debug.Log("Ultra Puck: card list not opened (cards " + (_cards != null) + ", card screen busy " + _cardScreen.Showing + ")"); return; }
            _mainMenu.Show(MainMenu.Page.None);
            _cardScreen.OnBrowseClosed = () => _mainMenu.Show(MainMenu.Page.Main);
            _cardScreen.OpenBrowser(CardScreen.WithSample(_cards));
        }

        private float _picksAt;

        /// <summary>Online: the cards this PC's people hold, noted for the card stats (once a second, in play).</summary>
        private void NotePicks()
        {
            if (_mode != Mode.Online || _session == null || _state == null || _sim == null || _sim.Cards == null || _state.Phase != Phase.Play) return;
            if (Clock.Now < _picksAt) return;
            _picksAt = Clock.Now + 1f;
            var held = new Dictionary<string, int>();
            for (var i = 0; i < _state.Players.Length && i < _session.Seats.Count; i++)
            {
                var seat = _session.Seats[i];
                if (seat.Bot || seat.Peer != _session.MyPeer || _state.Players[i].Bot) continue;
                foreach (var c in _state.Players[i].Cards)
                {
                    if (c < 0 || c >= _sim.Cards.Cards.Count) continue;
                    var id = _sim.Cards.Cards[c].Id;
                    int n;
                    held.TryGetValue(id, out n);
                    held[id] = n + 1;
                }
            }
            if (held.Count > 0) CardStats.SeeMatch(_session.MatchId + ":" + _session.Seed, held);
        }

        // ------------------------------------------------------------------ online

        private bool OnlinePlaying { get { return _session != null && _session.Current == NetSession.Stage.Playing && _session.Match != null; } }

        private Simulation MakeOnlineSim()
        {
            // the host's choice of rink (everyone has the same list: the fingerprint check makes sure; custom rinks aren't on it)
            // (or the host's random rink: everyone makes it from the seed in the rules)
            var seed = RulesView.SeedOf(_session != null ? _session.Rules : null);
            if (seed > 0) UseSeedRink(seed);
            else if (_session != null && (_session.Map != _mapIndex || _map.Seed >= 0)) UseMap(_session.Map < _builtinMaps ? _session.Map : Mathf.Max(0, _mapFiles.IndexOf("hockey-rink.json")));
            return Pooled(new Simulation(_map, RulesTuning(_session != null ? _session.Rules : null, false), _cards));
        }

        // ------------------------------------------------------------------ rinks

        private readonly List<MapDef> _maps = new List<MapDef>();
        private readonly List<string> _mapFiles = new List<string>();
        private string _mapProblem;
        private int _mapIndex;
        private RinkView _rink;

        public int MapIndex { get { return _mapIndex; } }
        public int MapCount { get { return _maps.Count; } }
        public string MapName(int i)
        {
            if (i < 0 || i >= _maps.Count) return "?";
            // a look of a rink goes by the look's own name ("Underwater"), the owner's pick
            if (!string.IsNullOrEmpty(_maps[i].Variant)) return _maps[i].Variant;
            return string.IsNullOrEmpty(_maps[i].Name) ? _mapFiles[i] : _maps[i].Name;
        }

        /// <summary>A rink's name without its look ("Hockey Rink"), and the look's ("Underwater", or "Classic").</summary>
        public string RinkName(int i) { return i >= 0 && i < _maps.Count ? (string.IsNullOrEmpty(_maps[i].Name) ? _mapFiles[i] : _maps[i].Name) : "?"; }
        public string LookName(int i) { return i >= 0 && i < _maps.Count && !string.IsNullOrEmpty(_maps[i].Variant) ? _maps[i].Variant : "Classic"; }

        /// <summary>The map file each map is a look of (its own for an ordinary map).</summary>
        private readonly List<string> _mapBase = new List<string>();

        /// <summary>Rink <paramref name="i"/>'s looks (the plain one first, then its variants), as map indexes.</summary>
        public List<int> Looks(int i)
        {
            var list = new List<int>();
            if (i < 0 || i >= _maps.Count) return list;
            for (var k = 0; k < _maps.Count; k++) if (_mapBase[k] == _mapBase[i]) list.Add(k);
            return list;
        }

        /// <summary>New Map (a chaos card): the rinks a match can move to, the game's own plain ones (the same on every PC).</summary>
        private Simulation Pooled(Simulation sim)
        {
            var list = new List<MapDef>();
            foreach (var k in Rinks()) list.Add(_maps[k]);
            sim.MapPool = list.ToArray();
            return sim;
        }

        /// <summary>The rink being played on: the one the match started on, or where New Map moved it.</summary>
        private MapDef PlayRink
        {
            get { return _sim != null && _state != null && _state.MapNow != 0 && (InMatch || _mode == Mode.Replay) ? _sim.RinkOf(_state) : _map; }
        }

        /// <summary>The plain rinks (no variants), as map indexes, in order.</summary>
        public List<int> Rinks()
        {
            var list = new List<int>();
            for (var k = 0; k < _builtinMaps; k++) if (string.IsNullOrEmpty(_maps[k].Variant)) list.Add(k); // (the game's own: custom rinks have their own screen)
            return list;
        }

        /// <summary>The rink screen: the next / previous rink (its plain look).</summary>
        public void StepRink(int d)
        {
            var rinks = Rinks();
            if (rinks.Count == 0) return;
            var here = rinks.IndexOf(Looks(_mapIndex).Count > 0 ? Looks(_mapIndex)[0] : _mapIndex);
            UseMap(rinks[((Mathf.Max(0, here) + d) % rinks.Count + rinks.Count) % rinks.Count]);
        }

        /// <summary>The rink screen: the next / previous look of this rink (its own looks, then its custom arenas).</summary>
        public void StepLook(int d)
        {
            var n = LookCount();
            if (n < 2) return;
            var to = ((LookHere() + d) % n + n) % n;
            var looks = Looks(_mapIndex);
            var arenas = ArenasFor(_mapIndex);
            if (to < looks.Count) { ChooseArena(_mapIndex, null); UseMap(looks[to]); }
            else { var plain = looks.Count > 0 ? looks[0] : _mapIndex; ChooseArena(plain, arenas[to - looks.Count]); UseMap(plain); }
        }

        /// <summary>Screenshots: a made-up arena for <paramref name="map"/> as a zip (a striped background, a mown-grass
        /// floor over the whole canvas (only the rink's part shows), a dark band and pillars in front along the edges, a
        /// soft shadow under them).</summary>
        private static byte[] TestArenaZip(MapDef map)
        {
            var at = ArenaSkin.Canvas(map);
            const float ppu = 16f;
            int w = Mathf.RoundToInt(at.width * ppu), h = Mathf.RoundToInt(at.height * ppu);
            var back = new Texture2D(w, h, TextureFormat.RGBA32, false);
            var front = new Texture2D(w, h, TextureFormat.RGBA32, false);
            var shade = new Texture2D(w, h, TextureFormat.RGBA32, false);
            var floor = new Texture2D(w, h, TextureFormat.RGBA32, false);
            var bp = new Color32[w * h]; var fp = new Color32[w * h]; var sp = new Color32[w * h]; var gp = new Color32[w * h];
            for (var y = 0; y < h; y++)
                for (var x = 0; x < w; x++)
                {
                    var i = y * w + x;
                    float u = x / (float)w, v = y / (float)h;
                    var stripe = ((x + y) / 24) % 2 == 0 ? 0.06f : 0f;
                    bp[i] = new Color(0.1f + stripe, 0.32f + 0.2f * v + stripe, 0.18f + stripe, 1f);
                    gp[i] = (int)(u * 14f) % 2 == 0 ? new Color(0.36f, 0.62f, 0.26f, 1f) : new Color(0.3f, 0.55f, 0.22f, 1f);
                    // in front: a dark band along the bottom and a pillar in each top corner
                    var band = v < 0.16f;
                    var pillar = v > 0.55f && (u < 0.13f || u > 0.87f);
                    fp[i] = band || pillar ? new Color(0.05f, 0.05f, 0.08f, 1f) : new Color(0f, 0f, 0f, 0f);
                    // its shadow, falling just above the band
                    var d = Mathf.Clamp01((v - 0.16f) / 0.06f);
                    sp[i] = v >= 0.16f && v < 0.22f ? new Color(0f, 0f, 0f, 0.45f * (1f - d)) : new Color(0f, 0f, 0f, 0f);
                }
            back.SetPixels32(bp); front.SetPixels32(fp); shade.SetPixels32(sp); floor.SetPixels32(gp);
            var files = new[] { new KeyValuePair<string, byte[]>("Background.png", back.EncodeToPNG()), new KeyValuePair<string, byte[]>("Foreground.png", front.EncodeToPNG()),
                new KeyValuePair<string, byte[]>("Shadows.png", shade.EncodeToPNG()), new KeyValuePair<string, byte[]>("Floor.png", floor.EncodeToPNG()), new KeyValuePair<string, byte[]>("arena.json", System.Text.Encoding.UTF8.GetBytes("{ \"name\": \"Test Arena\", \"rink\": \"hockey-rink\" }")) };
            Destroy(back); Destroy(front); Destroy(shade); Destroy(floor);
            using (var m = new MemoryStream())
            {
                using (var zip = new System.IO.Compression.ZipArchive(m, System.IO.Compression.ZipArchiveMode.Create, true))
                    foreach (var f in files)
                        using (var s = zip.CreateEntry(f.Key).Open()) s.Write(f.Value, 0, f.Value.Length);
                return m.ToArray();
            }
        }

        /// <summary>How many looks this rink has (its own looks and its custom arenas), which one is on, and each one's name.</summary>
        public int LookCount() { return Looks(_mapIndex).Count + ArenasFor(_mapIndex).Count; }
        public int LookHere()
        {
            var looks = Looks(_mapIndex);
            var a = ChosenArena(_mapIndex);
            if (a != null) return looks.Count + ArenasFor(_mapIndex).IndexOf(a);
            return Mathf.Max(0, looks.IndexOf(_mapIndex));
        }
        public string LookLabel(int k)
        {
            var looks = Looks(_mapIndex);
            if (k < looks.Count) return LookName(looks[k]);
            var arenas = ArenasFor(_mapIndex);
            return k - looks.Count < arenas.Count ? arenas[k - looks.Count].Name : "?";
        }

        // ------------------------------------------------------------------ custom rinks (the rink maker)

        private RinkMaker _maker;
        /// <summary>How many maps came with the game: the custom rinks (and a rink being tested, last) come after them.</summary>
        private int _builtinMaps;
        /// <summary>The last map is a rink from the maker being tested.</summary>
        private bool _testMapLoaded;
        /// <summary>Playing a rink from the maker to test it (the menu button goes back to the maker).</summary>
        private bool _testing;
        /// <summary>The main menu's rink before the maker opened, to go back to.</summary>
        private int _beforeMaker = -1;
        private const string CustomPrefix = "custom:", TestMapFile = "rink-maker-test";

        public float WallThickness { get { return _matchSim.T.WallThickness.ToFloat(); } }
        private int PlayableMaps { get { return _maps.Count - (_testMapLoaded ? 1 : 0) - (_genMapLoaded ? 1 : 0); } }
        /// <summary>The last map is a random rink (RinkGen) being played in free play.</summary>
        private bool _genMapLoaded;

        /// <summary>
        /// Free play's "Generate random rink": a new seed, its rink loaded after the others (out of the Rink list, like
        /// a rink being tested), and free play started again on it. Nothing is saved: the seed can be copied to keep it.
        /// </summary>
        private void GenerateRink() { GenerateRink(UnityEngine.Random.Range(1, RinkGen.MaxSeed + 1)); }

        /// <summary>
        /// The random rink for <paramref name="seed"/> as the rink in use (loaded after the others, out of the Rink list;
        /// already on it: nothing). Online, the host's chosen rink number stays as it was.
        /// </summary>
        private void UseSeedRink(int seed)
        {
            if (_map != null && _map.Seed == seed) return;
            MapDef map;
            try { map = RinkGen.Make(seed); }
            catch (System.Exception ex) { Debug.LogWarning("Ultra Puck: random rink " + seed + " couldn't be made: " + ex.Message); return; }
            var keep = _session != null && _session.IsHost ? _session.Map : -1;
            LoadCustomMaps();
            _maps.Add(map); _mapFiles.Add("random:" + seed); _mapBase.Add("random:" + seed);
            _genMapLoaded = true;
            ForceMap(_maps.Count - 1);
            if (keep >= 0) _session.Map = keep;
            Debug.Log("Ultra Puck: random rink, seed " + seed);
        }

        /// <summary>
        /// In a lobby: the rink behind it follows the random rink seed (the host's own setting, or online the host's
        /// rules), and goes back to the chosen rink when it's off.
        /// </summary>
        private void LobbySeedRink()
        {
            var online = _mode == Mode.Online && !OnlinePlaying;
            if (_mode != Mode.Lobby && !online) return;
            var seed = online && _session != null && !_session.IsHost ? RulesView.SeedOf(_session.LobbyRules) : Settings.RinkSeed;
            if (seed > 0) { if (_map == null || _map.Seed != seed) UseSeedRink(seed); return; }
            if (_map == null || _map.Seed < 0) return;
            if (online && _session != null) UseMap(_session.Map < _builtinMaps ? _session.Map : Mathf.Max(0, _mapFiles.IndexOf("hockey-rink.json")), false);
            else UseMap(Mathf.Max(0, _mapFiles.IndexOf(PlayerPrefs.GetString("map_file", "hockey-rink.json"))), false);
        }

        private void GenerateRink(int seed)
        {
            UseSeedRink(seed); // (drops an older random rink or test rink)
            if (_map == null || _map.Seed != seed) { Toasts.Show("Couldn't make that rink.", 4f); return; }
            StartMatch(true);
            UpdateCamera(false, true);
        }
        /// <summary>The rink chosen is one from the maker.</summary>
        public bool MapIsCustom { get { return _mapIndex >= _builtinMaps; } }

        /// <summary>The finished rinks in Custom_Rinks as maps, after the game's own (any there before, and a test map, dropped).</summary>
        private void LoadCustomMaps()
        {
            while (_maps.Count > _builtinMaps)
            {
                var k = _maps.Count - 1;
                Texture2D old;
                if (_previews.TryGetValue(_maps[k], out old)) { if (old != null) Destroy(old); _previews.Remove(_maps[k]); }
                _maps.RemoveAt(k); _mapFiles.RemoveAt(k); _mapBase.RemoveAt(k);
            }
            _testMapLoaded = false;
            _genMapLoaded = false;
            if (!RinkMakerOn) return; // (not in releases yet)
            foreach (var e in CustomRinks.Load())
            {
                if (e.Map == null) continue;
                _maps.Add(e.Map); _mapFiles.Add(CustomPrefix + e.File); _mapBase.Add(CustomPrefix + e.File);
            }
        }

        /// <summary>The custom rinks read again (one was saved or deleted), and the rink on now rebuilt.</summary>
        private void ReloadCustomRinks(int show)
        {
            var file = show >= 0 && show < _mapFiles.Count ? _mapFiles[show] : null;
            LoadCustomMaps();
            var at = file != null ? _mapFiles.IndexOf(file) : -1;
            ForceMap(at >= 0 ? at : 0);
        }

        /// <summary>UseMap, even if it's the same index (the map there may have changed).</summary>
        private void ForceMap(int index)
        {
            if (_rink != null) { Destroy(_rink.Root); _rink = null; }
            UseMap(index, false);
        }

        /// <summary>The rink, the players and the arena on or off (the maker draws its own rink).</summary>
        private void ShowWorld(bool on)
        {
            if (_rink != null) _rink.Root.SetActive(on);
            if (_entities != null) _entities.gameObject.SetActive(on);
            if (_arenaView != null) _arenaView.Root.SetActive(on);
        }

        /// <summary>The main menu's Custom Rinks: the grid of rinks made so far, + to make a new one.</summary>
        public void OpenCustomRinks()
        {
            _mainMenu.Show(MainMenu.Page.None);
            _mainMenu.Message = null;
            _maker.OpenLibrary(false);
        }

        /// <summary>The rink screen's Custom Rinks (LB / RB): pick one of them to play on.</summary>
        public void OpenCustomPick() { _maker.OpenLibrary(true); }
        public void TickMaker() { _maker.Tick(); }

        /// <summary>Out of the Custom Rinks screen: back to the rink screen, or the main menu.</summary>
        public void LibraryClosed(bool pick)
        {
            if (pick) _play.Open(PlayScreens.Page.Map);
            else _mainMenu.Show(MainMenu.Page.Main);
        }

        /// <summary>A custom rink picked on the rink screen: on to the rules.</summary>
        public void CustomRinkPicked(string file)
        {
            var at = _mapFiles.IndexOf(CustomPrefix + file);
            if (at < 0) { Sound.Deny(); _maker.OpenLibrary(true); return; }
            UseMap(at);
            _play.Open(PlayScreens.Page.Rules);
        }

        /// <summary>A rink was deleted (or saved) from the Custom Rinks screen.</summary>
        public void CustomRinksChanged() { ReloadCustomRinks(_mapIndex); }

        /// <summary>Into the maker, with a rink (a new one: <paramref name="file"/> null).</summary>
        public void EditRink(RinkPlan plan, string file)
        {
            if (_beforeMaker < 0) _beforeMaker = _mapIndex;
            _mainMenu.Show(MainMenu.Page.None);
            _mode = Mode.Editor;
            ShowWorld(false);
            _maker.OpenEditor(plan, file);
        }

        /// <summary>Out of the maker: back to the Custom Rinks screen, the main menu's rink behind it again.</summary>
        public void MakerClosed()
        {
            _testing = false;
            _local.Slots.Clear();
            _mode = Mode.Menu;
            var back = _beforeMaker >= 0 && _beforeMaker < _builtinMaps ? _beforeMaker : 0;
            _beforeMaker = -1;
            LoadCustomMaps();
            ForceMap(back);
            ShowWorld(true);
            _sim = _attractSim;
            UpdateCamera(false, true);
            _maker.OpenLibrary(false);
        }

        /// <summary>The maker's Test: free play on the rink against a bot; the menu button comes back.</summary>
        public void TestRink(RinkPlan plan, UnityEngine.InputSystem.InputDevice device)
        {
            MapDef map;
            try { map = MapDef.FromJson(plan.ToJson()); }
            catch (System.Exception ex) { Debug.LogWarning("Ultra Puck: the rink to test couldn't be loaded: " + ex.Message); Toasts.Show("Couldn't test it: " + ex.Message, 5f); return; }
            LoadCustomMaps(); // (drops an older test map)
            _maps.Add(map); _mapFiles.Add(TestMapFile); _mapBase.Add(TestMapFile);
            _testMapLoaded = true;
            ForceMap(_maps.Count - 1);
            _maker.StartTesting();
            ShowWorld(true);
            _local.Slots.Clear();
            _local.Slots.Add(new LocalPlayers.Slot { Device = device ?? UnityEngine.InputSystem.Keyboard.current, Team = 0, Colour = 0 });
            _local.Slots.Add(new LocalPlayers.Slot { Team = 1, Colour = 1, Demo = true, Name = "Bot" });
            _testing = true;
            StartMatch(true);
            UpdateCamera(false, true);
        }

        private void BackToMaker()
        {
            Sound.Back();
            DropRecording();
            _testing = false;
            _local.Slots.Clear();
            _free = false;
            _menus.FreePlay = false;
            _mode = Mode.Editor;
            ShowWorld(false);
            _maker.ResumeEditing();
        }

        // ------------------------------------------------------------------ custom arenas

        /// <summary>The arena skins in the Custom_Arenas folder.</summary>
        private List<ArenaSkin> _arenas = new List<ArenaSkin>();
        private ArenaView _arenaView;
        private ArenaSkin _arenaShown;
        private int _arenaMap = -1;
        /// <summary>Online, not hosting: the host's arena once this PC has it (its hash looked for, to look only once).</summary>
        private ArenaSkin _hostArena;
        private ulong _hostArenaFor;
        /// <summary>Screenshots and the arena maker's "Test in game": the arena to show, whatever's saved.</summary>
        private ArenaSkin _shotArena;

        private List<string> PlainMapFiles()
        {
            var list = new List<string>();
            foreach (var i in Rinks()) list.Add(_mapFiles[i]);
            return list;
        }

        private string RinkNameOf(string file) { return RinkName(_mapFiles.IndexOf(file)); }

        /// <summary>Rink <paramref name="i"/>'s custom arenas (any of its looks: they're all the same rink).</summary>
        private List<ArenaSkin> ArenasFor(int i)
        {
            var list = new List<ArenaSkin>();
            if (i < 0 || i >= _mapBase.Count) return list;
            foreach (var a in _arenas) if (a.Rink == _mapBase[i]) list.Add(a);
            return list;
        }

        /// <summary>The arena picked for rink <paramref name="i"/> (saved per rink), shown on its plain look only; null for none.</summary>
        private ArenaSkin ChosenArena(int i)
        {
            if (i < 0 || i >= _mapBase.Count) return null;
            var looks = Looks(i);
            if (looks.Count > 0 && looks[0] != i) return null;
            if (_shotArena != null) return _shotArena.Rink == _mapBase[i] ? _shotArena : null;
            var file = PlayerPrefs.GetString("arena_" + _mapBase[i], "");
            if (file.Length == 0) return null;
            foreach (var a in ArenasFor(i)) if (a.File == file) return a;
            return null;
        }

        private void ChooseArena(int i, ArenaSkin a)
        {
            if (i < 0 || i >= _mapBase.Count || ShotDir != null || _shotArena != null) return;
            PlayerPrefs.SetString("arena_" + _mapBase[i], a != null ? a.File : "");
        }

        /// <summary>Online lobby, hosting: the arena for this rink, and changing it (none, then each of its arenas).</summary>
        public bool HasArenas { get { return _arenas.Count > 0; } }
        public string ArenaLabel() { var a = ChosenArena(_mapIndex); return a != null ? a.Name : ArenasFor(_mapIndex).Count > 0 ? "None" : "None (none for this rink)"; }
        public void StepArena(int d)
        {
            var looks = Looks(_mapIndex);
            var plain = looks.Count > 0 ? looks[0] : _mapIndex;
            var arenas = ArenasFor(plain);
            if (arenas.Count == 0) return;
            var here = ChosenArena(_mapIndex);
            var at = here != null ? arenas.IndexOf(here) + 1 : 0; // 0 = none
            var to = ((at + d) % (arenas.Count + 1) + arenas.Count + 1) % (arenas.Count + 1);
            ChooseArena(plain, to == 0 ? null : arenas[to - 1]);
            if (plain != _mapIndex) UseMap(plain);
        }

        /// <summary>Online lobby, joined: the host's arena, and whether it's here yet.</summary>
        public string HostArenaText()
        {
            var s = _session;
            if (s == null || s.ArenaHash == 0) return "None";
            var name = string.IsNullOrEmpty(s.ArenaName) ? "Custom" : s.ArenaName;
            if (!Settings.OtherArenas) return name + " (off in Settings)";
            if (_hostArena != null && _hostArena.Hash == s.ArenaHash) return name;
            if (s.ArenaSize > NetSession.ArenaMax) return name + " (too big to send)";
            return name + " (downloading " + Mathf.FloorToInt(s.ArenaProgress * 100f) + "%)";
        }

        /// <summary>
        /// Every frame: which arena should be on the rink, and put it there if it changed. Online, joined: the host's
        /// (downloaded from them if need be, when Settings allows). Otherwise: the one picked for this rink. Hosting
        /// also tells everyone which it is.
        /// </summary>
        private void RefreshArena()
        {
            ArenaSkin want = null;
            var s = _session;
            if (s != null && !s.IsHost && s.Current != NetSession.Stage.Closed)
            {
                s.WantArena = false;
                if (Settings.OtherArenas && s.ArenaHash != 0)
                {
                    if (_hostArenaFor != s.ArenaHash)
                    {
                        _hostArenaFor = s.ArenaHash;
                        _hostArena = _arenas.Find(a => a.Hash == s.ArenaHash) ?? ArenaSkin.FromDownloads(s.ArenaHash, PlainMapFiles(), RinkNameOf);
                    }
                    if (_hostArena == null && s.ArenaDone != null)
                    {
                        var bytes = s.ArenaDone;
                        s.ArenaDone = null;
                        try
                        {
                            var a = ArenaSkin.FromZip(bytes, (s.ArenaName ?? "arena") + ".zip", PlainMapFiles(), RinkNameOf);
                            if (a != null && a.Hash == s.ArenaHash) { ArenaSkin.Keep(a); _hostArena = a; }
                            if (a != null) Debug.Log("Ultra Puck: got the host's arena " + a.Name + " (" + bytes.Length / 1024 + " KB)");
                        }
                        catch (System.Exception ex) { Debug.LogWarning("Ultra Puck: the host's arena couldn't be read: " + ex.Message); }
                    }
                    if (_hostArena == null) s.WantArena = true;
                    var looks = Looks(_mapIndex);
                    if (_hostArena != null && _hostArena.Rink == _mapBase[_mapIndex] && (looks.Count == 0 || looks[0] == _mapIndex)) want = _hostArena;
                }
            }
            else
            {
                want = ChosenArena(_mapIndex);
                if (s != null && s.IsHost) s.SetArena(want != null ? want.Name : null, want != null ? want.Bytes : null);
            }
            if (PlayRink != _map) want = null; // (New Map moved the match: the arena was made for the other rink)
            if (want == _arenaShown && _arenaMap == _mapIndex && (want == null) == (_arenaView == null)) return;
            if (_arenaView != null) { _arenaView.Destroy(); _arenaView = null; }
            if (_arenaShown != null && _arenaShown != want) _arenaShown.Unload();
            _arenaShown = want;
            _arenaMap = _mapIndex;
            if (want != null) _arenaView = new ArenaView(_map, want);
        }

        /// <summary>Every map in the Maps folder (the Test Rink first, then the rest by file name).</summary>
        private void LoadMaps()
        {
            var files = Directory.Exists(MapsFolder) ? Directory.GetFiles(MapsFolder, "*.json") : new string[0];
            System.Array.Sort(files, System.StringComparer.Ordinal);
            var list = new List<string>(files);
            var test = list.FindIndex(f => Path.GetFileName(f) == "test-rink.json");
            if (test > 0) { var t = list[test]; list.RemoveAt(test); list.Insert(0, t); }
            // ordinary maps first; then each variant (a look for one of them) right after its base
            var variants = new List<string>();
            foreach (var f in list)
            {
                try
                {
                    var text = File.ReadAllText(f);
                    if (MapDef.BaseOf(text) != null) { variants.Add(f); continue; }
                    _maps.Add(MapDef.FromJson(text)); _mapFiles.Add(Path.GetFileName(f)); _mapBase.Add(Path.GetFileName(f));
                }
                catch (System.Exception ex) { _mapProblem = Path.GetFileName(f) + ": " + ex.Message; Debug.LogWarning("Ultra Puck: couldn't load map " + _mapProblem); }
            }
            foreach (var f in variants)
            {
                try
                {
                    var text = File.ReadAllText(f);
                    var baseFile = MapDef.BaseOf(text);
                    var at = _mapFiles.IndexOf(baseFile);
                    if (at < 0) throw new System.Exception("its base map \"" + baseFile + "\" isn't there");
                    var m = MapDef.FromVariant(text, File.ReadAllText(Path.Combine(MapsFolder, baseFile)));
                    // after the base and any variants of it already in
                    var pos = at + 1;
                    while (pos < _maps.Count && _mapBase[pos] == baseFile) pos++;
                    _maps.Insert(pos, m); _mapFiles.Insert(pos, Path.GetFileName(f)); _mapBase.Insert(pos, baseFile);
                }
                catch (System.Exception ex) { _mapProblem = Path.GetFileName(f) + ": " + ex.Message; Debug.LogWarning("Ultra Puck: couldn't load map " + _mapProblem); }
            }
        }

        private void BuildSims(int index)
        {
            _mapIndex = Mathf.Clamp(index, 0, _maps.Count - 1);
            _map = _maps[_mapIndex];
            _matchSim = Pooled(new Simulation(_map, MatchTuning(false), _cards));
            _freeSim = Pooled(new Simulation(_map, MatchTuning(true), _cards));
            _sim = _matchSim;
            _attractSim = new Simulation(_map, Tuning.ForFreePlay());
            _attract = _attractSim.NewGame(new[] { 0, 1, 0, 1 }, (uint)System.Environment.TickCount | 1u);
            _attractPrev = _attract.Clone();
        }

        // ------------------------------------------------------------------ match rules

        /// <summary>The rules from the Match settings (rounds, picking, cards offered, pick time, cards switched off).</summary>
        private Tuning MatchTuning(bool free) { return RulesTuning(PackRules(), free); }

        /// <summary>Free play: the pause menu was open (its match settings are taken on when it closes).</summary>
        private bool _freeRulesOpen;

        /// <summary>The match rules as a few bytes, to send to everyone online (the host's rules apply).</summary>
        /// <summary>Screenshots (hostlate): rounds mode on, each player picking, 3 s to pick, whatever the settings say (they aren't touched).</summary>
        private static bool _shotRules;

        private byte[] PackRules()
        {
            var b = new List<byte>();
            b.Add((byte)((Settings.Rounds ? 1 : 0) | (Settings.TeamVote ? 2 : 0) | (Settings.Replays ? 4 : 0) | (Settings.MultiUtility ? 8 : 0) | (Settings.PickMode == 1 ? 16 : 0)));
            if (_shotRules) b[0] = (byte)((b[0] | 1) & ~(2 | 4 | 16));
            b.Add((byte)Settings.CardsOffered);
            b.Add((byte)(_shotRules ? 3 : Mathf.Clamp(Settings.PickTime, 0, 255)));
            b.Add((byte)Settings.MatchMode);
            b.Add((byte)Settings.GoalsToWin);
            b.Add((byte)Settings.MatchMinutes);
            var off = new List<byte>();
            if (_cards != null) foreach (var c in _cards.Cards) if (!Settings.CardOn(c.Id) && c.Index < 256) off.Add((byte)c.Index);
            b.Add((byte)off.Count);
            b.AddRange(off);
            // after the card list (older rules simply end there): Carry-through, 0 = off, else its strength in %
            b.Add((byte)(Settings.CarryThrough ? Settings.CarryPercent : 0));
            // then Knock-away, in 5% steps (0..100 = 0..500%)
            b.Add((byte)(Settings.KnockAwayPercent / 5));
            // then a few more rules' bits: 1 = multiple chaos cards, 2 = Wavedash for everyone, 4 = a new random rink every goal,
            // 8 = wedge-only pick-ups, 16 = uncapped hits, 32 = knocked flying
            b.Add((byte)((Settings.MultiChaos ? 1 : 0) | (Settings.WavedashForAll ? 2 : 0) | (Settings.RinkEveryGoal ? 4 : 0) | (Settings.WedgeOnly ? 8 : 0)
                | (Settings.NoSpeedCap ? 16 : 0) | (Settings.KnockedFlying ? 32 : 0)));
            // then the random rink seed, three bytes (0: the chosen rink)
            var seed = Settings.RinkSeed;
            b.Add((byte)(seed & 255)); b.Add((byte)((seed >> 8) & 255)); b.Add((byte)((seed >> 16) & 255));
            // then the starting chaos cards, if on (RulesView.ChaosOf): the mark, a count, each card's index and copies
            if (Settings.StartChaos && _cards != null)
            {
                var chaos = new List<byte>();
                var n = 0;
                foreach (var c in _cards.Cards)
                {
                    var copies = c.Chaos ? Mathf.Min(9, Settings.StartChaosCount(c.Id)) : 0;
                    if (copies <= 0 || n >= 40) continue;
                    chaos.Add((byte)(c.Index & 255)); chaos.Add((byte)((c.Index >> 8) & 255)); chaos.Add((byte)copies);
                    n++;
                }
                if (n > 0) { b.Add(RulesView.ChaosMark); b.Add((byte)n); b.AddRange(chaos); }
            }
            // then the starting cards, if any (RulesView.StartCardsOf): the mark, a count, each card's index
            if (_cards != null)
            {
                var start = new List<byte>();
                var n = 0;
                foreach (var c in _cards.Cards)
                {
                    if (c.Chaos || !Settings.StartCardOn(c.Id) || n >= 255) continue;
                    start.Add((byte)(c.Index & 255)); start.Add((byte)((c.Index >> 8) & 255));
                    n++;
                }
                if (n > 0) { b.Add(RulesView.StartMark); b.Add((byte)n); b.AddRange(start); }
            }
            return b.ToArray();
        }

        private static Tuning RulesTuning(byte[] rules, bool free)
        {
            var t = free ? Tuning.ForFreePlay() : new Tuning();
            if (rules == null || rules.Length < 4) return t;
            if (!free) t.CardsAfterGoals = (rules[0] & 1) != 0;
            if (!free && (rules[0] & 4) != 0) { t.Replays = true; t.CelebrateTime = Tuning.ReplayCelebrateTime; } // the explosion, then the replay
            t.TeamVote = (rules[0] & 2) != 0;
            t.SameDraw = !t.TeamVote && (rules[0] & 16) != 0;
            t.MultiUtility = (rules[0] & 8) != 0;
            t.CardsOffered = Mathf.Clamp(rules[1], 1, 5);
            t.PickTime = Fix.FromInt(rules[2]);
            if (rules.Length < 7) return t;
            if (!free)
            {
                // how it's won: first to N goals, or most goals when the clock runs out (level: next goal wins)
                if (rules[3] == 1) { t.TimeLimit = Fix.FromInt(Mathf.Clamp(rules[5], 1, 15) * 60); t.GoalsToWin = 0; }
                else t.GoalsToWin = Mathf.Clamp(rules[4], 1, 20);
            }
            var n = Mathf.Min(rules[6], rules.Length - 7);
            t.CardsOff = new int[n];
            for (var k = 0; k < n; k++) t.CardsOff[k] = rules[7 + k];
            if (rules.Length > 7 + n && rules[7 + n] > 0) { t.CarryThrough = true; t.CarryPercent = Mathf.Clamp(rules[7 + n], 1, 100); }
            if (rules.Length > 8 + n) t.KnockAwayPercent = Mathf.Clamp(rules[8 + n] * 5, 0, 500);
            if (rules.Length > 9 + n) { t.MultiChaos = (rules[9 + n] & 1) != 0; t.WavedashForAll = (rules[9 + n] & 2) != 0; t.RinkEveryGoal = (rules[9 + n] & 4) != 0; t.WedgeOnly = (rules[9 + n] & 8) != 0;
                t.NoSpeedCap = (rules[9 + n] & 16) != 0; t.KnockedFlying = (rules[9 + n] & 32) != 0; }
            t.StartChaos = RulesView.ChaosOf(rules);
            t.StartCards = RulesView.StartCardsOf(rules);
            return t;
        }

        /// <summary>Switch rinks (between matches): new rules objects, the new rink drawn, the camera reset.</summary>
        public void UseMap(int index)
        {
            // picking a rink (the rink screen, the Rink rows, a restart on another rink) turns the random rink seed off,
            // or the seed would put its rink straight back
            if (Settings.RinkSeed > 0 && index != _mapIndex) Settings.RinkSeed = 0;
            UseMap(index, true);
        }

        /// <summary><see cref="UseMap(int)"/>; <paramref name="remember"/>: as the rink you play on (saved), not just the menu's backdrop.</summary>
        private void UseMap(int index, bool remember)
        {
            if (_maps.Count == 0) return;
            index = ((index % _maps.Count) + _maps.Count) % _maps.Count;
            if (remember) _menuRink = false;
            if (index == _mapIndex && _rink != null) return;
            BuildSims(index);
            if (remember) PlayerPrefs.SetString("map_file", _mapFiles[_mapIndex]);
            if (_rink != null) Destroy(_rink.Root);
            _rink = new RinkView(_map, _matchSim.T.WallThickness.ToFloat()); _rinkDrawn = _map;
            if (_session != null && _session.IsHost) _session.Map = _mapIndex;
            if (_cam != null) UpdateCamera(false, true);
        }

        /// <summary>The main menu shows a random rink (any of them, looks too), not the one you play on.</summary>
        private bool _menuRink;

        // the rink behind the menu before Edit character put the Hockey Rink there (-1: it didn't)
        private int _beforeCharacter = -1;

        /// <summary>
        /// Profile > Edit character: the Hockey Rink behind it whatever rink the menu had (<paramref name="on"/>), and
        /// the menu's own rink back when it's left. Only as the backdrop: never saved as the rink you play on.
        /// </summary>
        public void CharacterRink(bool on)
        {
            if (on)
            {
                var hockey = _mapFiles.IndexOf("hockey-rink.json");
                if (hockey < 0 || _mode != Mode.Menu) return;
                if (_beforeCharacter < 0) _beforeCharacter = _mapIndex;
                UseMap(hockey, false);
            }
            else if (_beforeCharacter >= 0)
            {
                var back = _beforeCharacter;
                _beforeCharacter = -1;
                if (_mode == Mode.Menu) UseMap(back, false);
            }
        }

        /// <summary>Leaving the main menu to play: back to the rink you picked last time.</summary>
        private void PlayersRink()
        {
            if (!_menuRink) return;
            _menuRink = false;
            var i = _mapFiles.IndexOf(PlayerPrefs.GetString("map_file", "test-rink.json"));
            UseMap(Mathf.Max(0, i), true);
        }

        /// <summary>Next / previous rink.</summary>
        public void StepMap(int d) { UseMap(((Mathf.Min(_mapIndex, _builtinMaps - 1) + d) % _builtinMaps + _builtinMaps) % _builtinMaps); } // (online: the game's own rinks)

        /// <summary>A hash of the map and card files: everyone in an online game must have the same ones.</summary>
        private uint Fingerprint()
        {
            var h = 2166136261u;
            var files = new List<string>();
            for (var k = 0; k < _builtinMaps; k++) files.Add(Path.Combine(MapsFolder, _mapFiles[k])); // (not the custom rinks: they stay on this PC)
            if (Directory.Exists(CardsFolder)) { var c = Directory.GetFiles(CardsFolder, "*.json"); System.Array.Sort(c, System.StringComparer.Ordinal); files.AddRange(c); }
            foreach (var f in files)
                foreach (var b in File.ReadAllBytes(f)) { h ^= b; h *= 16777619u; }
            return h;
        }

        public void HostSteam()
        {
            if (!SteamNet.Ready) return;
            StartOnline(NetSession.Host(SteamTransport.Host(), MakeOnlineSim, _fingerprint), true);
            SteamNet.Host(NetSession.MaxPlayers);
        }

        public void JoinSteam(Steamworks.CSteamID lobby)
        {
            _mainMenu.Message = null;
            SteamNet.Join(lobby); // OnJoined connects once Steam has us in the lobby
        }

        public void HostIp()
        {
            try { StartOnline(NetSession.Host(UdpTransport.Host(), MakeOnlineSim, _fingerprint)); }
            catch (System.Exception ex) { _mainMenu.Message = "Couldn't host: " + ex.Message + " (is another copy already hosting on this PC?)"; }
        }

        public void JoinIp(string address)
        {
            try { StartOnline(NetSession.Join(UdpTransport.Join(address), MakeOnlineSim, _fingerprint)); }
            catch (System.Exception ex) { _mainMenu.Message = "Couldn't join: " + ex.Message; }
        }

        private void StartOnline(NetSession session, bool steam = false)
        {
            if (_session != null) _session.Dispose();
            PlayersRink();
            _session = session;
            if (_mapIndex >= _builtinMaps) UseMap(Mathf.Max(0, _mapFiles.IndexOf("hockey-rink.json"))); // custom rinks are for this PC only
            if (session.IsHost) session.Map = _mapIndex;
            _mainMenu.Session = session;
            _mainMenu.Message = null;
            _local.Slots.Clear();
            _mode = Mode.Online;
            // the host's people work on the host's bots; on someone else's game there are none to change
            _local.Bots = session.IsHost ? new SessionBots(session) : null;
            session.CardStatsOut = CardStats.Out;
            session.CardStatsIn = CardStats.In;
            // a desync: this PC's whole game at that tick to a file (compare it with the other PC's to see what differs)
            session.Desynced = (tick, state, mine, theirs) => DesyncDump.Write(session, tick, state, mine, theirs);
            session.Log = line => Debug.Log("Ultra Puck net: " + line);
            // a Steam game goes on if the host leaves mid-match: the next PC hosts (and gets the lobby), the rest join it
            // (a game over an address can't: nobody else's address is known)
            if (steam)
                session.Migrate = (account, me) =>
                {
                    SteamNet.WantOwner = account;
                    return me ? (ITransport)SteamTransport.Host() : SteamTransport.Join(new Steamworks.CSteamID(account));
                };
            // a restart from the kick-off: the score and cards come in the rules, for every PC to put in the same way
            session.Prepare = (sim, game) =>
            {
                int red, blue; int[][] cards;
                if (RulesView.CarryOf(session.Rules, out red, out blue, out cards)) sim.CarryOver(game, cards, red, blue);
            };
            _local.OnlineSides = () => session.TeamColours;
            _local.OnlineRecolour = session.RequestRecolour;
            _seenRecolours = 0;
            _mainMenu.Show(MainMenu.Page.OnlineLobby);
            _onlineMatchId = -1;
            OnlineCardPicks();
        }

        public void StartOnlineMatch()
        {
            if (_session == null || !_session.IsHost) return;
            _session.Rules = PackRules();
            _session.StartMatch((uint)System.Environment.TickCount * 2654435761u | 1u);
        }

        /// <summary>Leave the online game (with a reason to show, if it ended badly).</summary>
        public void LeaveOnline(string why)
        {
            if (_session != null) { _session.Dispose(); _session = null; }
            SteamNet.Leave();
            _mainMenu.Session = null;
            _local.Slots.Clear();
            _local.Bots = new LocalPlayers.SlotBots(_local);
            _local.OnlineSides = null; _local.OnlineRecolour = null;
            LocalCardPicks();
            _menus.Close();
            _mode = Mode.Menu;
            _sim = _matchSim;
            _mainMenu.Show(MainMenu.Page.Private);
            _mainMenu.Message = why;
        }

        /// <summary>The online host's bots, for the players screen.</summary>
        private sealed class SessionBots : LocalPlayers.IBotEditor
        {
            private readonly NetSession _s;
            public SessionBots(NetSession s) { _s = s; }
            public int Count { get { return _s.Bots; } }
            public void SwitchTeam(int i) { var l = _s.BotLook(i); _s.SetBot(i, (l & 7) == 1 ? 0 : 1, (l >> 3) & 7); SetPlace(i, 0); }
            public void NextSymbol(int i) { var l = _s.BotLook(i); _s.SetBot(i, l & 7, (((l >> 3) & 7) + 1) % Symbols.Count); }
            public bool Add() { if (_s.Seats.Count >= NetSession.MaxPlayers) return false; _s.Bots = _s.Bots + 1; return true; }
            public bool AddTo(int team, int place)
            {
                if (!Add()) return false;
                var i = _s.Bots - 1;
                _s.SetBot(i, _s.TeamColours[team & 1], (_s.BotLook(i) >> 3) & 7);
                SetPlace(i, place + 1);
                return true;
            }
            public void Remove(int i) { _s.RemoveBot(i); if (i < _places.Count) _places.RemoveAt(i); }

            // where each bot was put on the host's players screen (only the host's screen: the others fill from the top)
            private readonly List<int> _places = new List<int>();
            public int PlaceOf(int i)
            {
                if (_places.Count > _s.Bots) _places.RemoveRange(_s.Bots, _places.Count - _s.Bots); // (bots taken away elsewhere)
                return i >= 0 && i < _places.Count ? _places[i] : 0;
            }
            private void SetPlace(int i, int place)
            {
                if (_places.Count > _s.Bots) _places.RemoveRange(_s.Bots, _places.Count - _s.Bots);
                while (_places.Count <= i) _places.Add(0);
                _places[i] = place;
            }
        }

        private int _onlineMatchId = -1;
        private int _seenRecolours;
        private bool _sampleFailed;
        private float _onlineAcc;

        private void OnlineUpdate()
        {
            var s = _session;
            s.Update(Time.realtimeSinceStartupAsDouble);
            if (s.Notice != null) { Toasts.Show(s.Notice); s.Notice = null; }
            if (s.Current == NetSession.Stage.Closed) { LeaveOnline(s.Problem ?? "The game ended."); return; }
            if (s.IsHost && _local.Bots == null) _local.Bots = new SessionBots(s); // (hosting now: the host left mid-match)
            SteamNet.Describe(s.Seats.Count, s.Current == NetSession.Stage.Playing);

            if (!OnlinePlaying)
            {
                // the online lobby: people on this PC join and pick sides here; bots play behind the menu
                if (_menus.IsOpen && !_menus.MatchFromLobby) _menus.Close();
                if (_mainMenu.Current != MainMenu.Page.Friends) _mainMenu.Show(MainMenu.Page.OnlineLobby);
                _mainMenu.Message = s.Problem;
                if (_menus.IsOpen) _menus.Tick(MenusInput()); // the match settings window
                else _mainMenu.Tick(); // before joining: pressing A to join mustn't also press the highlighted button
                if (_mode != Mode.Online || _session == null) return;
                TakeMoves(s);
                var busy = _mainMenu.LobbyBusy || _menus.IsOpen; // the match settings or the invite page is on top
                if (!busy)
                {
                    _local.LobbyUpdate();
                    if (_local.LeaveLobbyHeld() || PlayScreens.TakeBackClick()) { Sound.Back(); LeaveOnline(null); return; }
                    if (_local.InvitePressed()) _mainMenu.InviteFriends();
                    StepLobbyRink(_local.RinkPressed());
                }
                // a side got a new colour (anyone may ask): put this PC's players in their side's colour
                if (s.Recolours != _seenRecolours)
                {
                    _seenRecolours = s.Recolours;
                    for (var k = 0; k < _local.Slots.Count; k++)
                        foreach (var seat in s.Seats)
                            if (!seat.Bot && seat.Peer == s.MyPeer && seat.Local == k) { _local.Slots[k].Colour = s.TeamColours[seat.Team & 1]; break; }
                }
                foreach (var sl in _local.Slots) sl.Watching = false; // (watching is for the match that's on)
                SendLocalPlayers(s);
                if (s.IsHost) s.LobbyRules = PackRules();
                if (!busy && s.IsHost && _local.Slots.Count > 0 && _local.StartPressed() && s.Seats.Count >= 2 && !s.TooManyTeams && s.AllReady) { Sound.Select(); StartOnlineMatch(); }
                AttractUpdate();
                return;
            }

            // the match (everyone readies up again in the lobby afterwards)
            if (_mainMenu.Current != MainMenu.Page.None) _mainMenu.Show(MainMenu.Page.None);
            if (_menus.IsOpen && _menus.MatchFromLobby) _menus.Close(); // (the host started it while the lobby's match settings were up)
            TakeMoves(s);
            _local.UnreadyAll();
            SendLocalPlayers(s); // (someone changing team or going to watch)
            if (s.IsHost) s.LobbyRules = PackRules();
            var match = s.Match;
            if (s.MatchId != _onlineMatchId) { _onlineMatchId = s.MatchId; _onlineAcc = 0f; foreach (var sl in _local.Slots) sl.Latched = 0; _sim = match.Sim; _state = match.State; BeginRecording(); }
            _sim = match.Sim;
            _state = match.State;

            if (_menus.IsOpen) _menus.Tick(MenusInput());
            else if (_state.Phase == Phase.GameOver)
            {
                if (_local.SaveReplayPressed()) SaveLastReplay();
                if (s.IsHost && _local.StartPressed()) { Sound.Select(); StartOnlineMatch(); return; }
                if (_local.BackPressed()) { Sound.Back(); if (s.IsHost) s.BackToLobby(); else LeaveOnline(null); return; }
            }
            else if (_cardScreen.Showing ? CardMenuTapped() : _local.MenuPressed())
            {
                // online: the host's pause stops the game for everyone; anyone else just stands still while theirs is open
                Sound.Select();
                _menus.FreePlay = false;
                _menus.OpenPause(s.IsHost ? "Online  ·  paused for everyone" : "Online  ·  the match keeps going");
            }

            _local.LatchPresses();
            var dt = 1f / _sim.T.TicksPerSecond;
            _onlineAcc += Mathf.Min(Clock.Dt, 0.25f);
            // if we're ahead of the others, slow down a touch so nobody has to rewind further than needed
            var ahead = s.Advantage;
            if (ahead > 1.5f) _onlineAcc -= Clock.Dt * Mathf.Min(0.25f, (ahead - 1.5f) * 0.04f);
            // behind the host (after a hitch): run a little faster until caught up, up to twice as fast
            var behind = s.Behind;
            if (behind > 2f) _onlineAcc += Clock.Dt * Mathf.Min(1f, (behind - 2f) * 0.1f);
            var steps = 0;
            var simClock = System.Diagnostics.Stopwatch.StartNew();
            while (_onlineAcc >= dt && steps < 12)
            {
                PlayerInput[] inputs;
                // never let reading the controls stop the match: if it fails, this PC plays no input for the tick
                // (everyone else would otherwise sit waiting for this PC)
                try { inputs = _menus.IsOpen ? new PlayerInput[_local.Slots.Count] : _local.Sample(_sim, _state); }
                catch (System.Exception ex) { inputs = new PlayerInput[_local.Slots.Count]; if (!_sampleFailed) { _sampleFailed = true; Debug.LogException(ex); } }
                // the host's commands and pause go with the first of the host's people who has a seat (not one watching)
                var cmdSlot = -1;
                for (var k = 0; k < inputs.Length && cmdSlot < 0; k++) if (s.PlayerOf(k) >= 0) cmdSlot = k;
                if (s.IsHost && _menus.IsOpen && cmdSlot >= 0) inputs[cmdSlot].Buttons |= PlayerInput.Pause; // the host's menu pauses everyone
                // (during a card pick only the host's End the pick: the rest wait for play)
                var sendCmd = _pendingCmds.Count > 0 && cmdSlot >= 0 && (_state.Phase != Phase.Picking || _pendingCmds.Peek() == PlayerInput.EndPick);
                var leaving = -1; // a bot being taken out: which player (worked out now, as the game stands)
                if (sendCmd)
                {
                    var cmd = _pendingCmds.Peek();
                    if (cmd == RemoveRedSoon || cmd == RemoveBlueSoon)
                    {
                        leaving = OnlineBotToRemove(cmd == RemoveBlueSoon ? 1 : 0);
                        if (leaving < 0) { _pendingCmds.Dequeue(); sendCmd = false; }
                        else cmd = (byte)(PlayerInput.RemoveBot + leaving);
                    }
                    if (sendCmd) inputs[cmdSlot].Pick = cmd;
                }
                if (!s.Step(inputs))
                {
                    // waiting for the others: keep the time owed (up to a quarter of a second) so we catch up when their
                    // controls arrive, instead of staying behind for good (which slows everyone else down to match)
                    _onlineAcc = Mathf.Min(_onlineAcc, 0.25f);
                    _netStalls++;
                    break;
                }
                if (sendCmd) { _pendingCmds.Dequeue(); if (leaving >= 0) s.BotLeftMatch(leaving); }
                _onlineAcc -= dt;
                steps++;
            }
            NetStats((float)simClock.Elapsed.TotalMilliseconds);
            _state = match.State;
            Recorder.Record(_state);
            RecordFrame();
            if (ReplayFrame(false)) return;
            Show(match.Previous, match.State, Mathf.Clamp01(_onlineAcc / dt));
        }

        // network stats, written to the log every 10 s during an online match (for working out lag)
        private int _netStalls, _netFrames, _netRewinds;
        private long _netMsgs, _netBytes;
        private float _netStatsAt, _netSimMs, _netWorstFrame;

        private void NetStats(float simMs)
        {
            _netFrames++;
            _netSimMs += simMs;
            _netWorstFrame = Mathf.Max(_netWorstFrame, Clock.Dt);
            if (Clock.Now - _netStatsAt < 10f) return;
            var s = _session;
            var m = s != null ? s.Match : null;
            if (m != null && _netStatsAt > 0f)
            {
                var secs = Clock.Now - _netStatsAt;
                Debug.Log("Ultra Puck net: " + s.Seats.Count + " players, ping " + Mathf.RoundToInt(s.Ping * 1000f) + " ms, ahead " + s.Advantage.ToString("0.0") +
                    " ticks, behind " + s.Behind.ToString("0.0") + " ticks, resynced " + s.Resynced + " times, waited " + _netStalls + " times, rewinds " + (m.Rewinds - _netRewinds) + " (longest " + m.LongestRewind + " ticks), " +
                    Mathf.RoundToInt(_netFrames / secs) + " fps (worst frame " + Mathf.RoundToInt(_netWorstFrame * 1000f) + " ms), game " +
                    (_netSimMs / Mathf.Max(1, _netFrames)).ToString("0.00") + " ms a frame, confirmed " + (m.Tick - m.Confirmed) + " ticks back, sent " +
                    Mathf.RoundToInt((s.MessagesSent - _netMsgs) / secs) + " messages a second (" + ((s.BytesSent - _netBytes) / secs / 1024f).ToString("0.0") + " KB/s)");
            }
            _netStatsAt = Clock.Now;
            _netStalls = 0; _netFrames = 0; _netSimMs = 0f; _netWorstFrame = 0f;
            if (m != null) { _netRewinds = m.Rewinds; m.LongestRewind = 0; }
            if (s != null) { _netMsgs = s.MessagesSent; _netBytes = s.BytesSent; }
        }

        /// <summary>The line under the score online: a desync or waiting warning, or null (the ping is in the corner).</summary>
        private string OnlineBanner()
        {
            var s = _session;
            if (s.DesyncTick >= 0) return s.Problem;
            if (!s.Match.CanAdvance) return "Waiting for the other players...";
            return null;
        }

        /// <summary>Card picks in a local game: player numbers are controller slots.</summary>
        private void LocalCardPicks()
        {
            _cardScreen.SlotOf = p => p;
            _local.PickFor = slot => _cardScreen.PickFor(slot);
            _local.HoverFor = slot => _cardScreen.HoverFor(slot);
            _cardScreen.NameOf = NameOf;
        }

        /// <summary>Card picks online: this PC's players are some of the match's players.</summary>
        private void OnlineCardPicks()
        {
            _cardScreen.SlotOf = p =>
            {
                if (_session == null || p < 0 || p >= _session.Seats.Count) return -1;
                var seat = _session.Seats[p];
                return !seat.Bot && seat.Peer == _session.MyPeer ? seat.Local : -1;
            };
            _local.PickFor = slot => _session == null ? (byte)0 : _cardScreen.PickFor(_session.PlayerOf(slot));
            _local.HoverFor = slot => _session == null ? (byte)0 : _cardScreen.HoverFor(_session.PlayerOf(slot));
            _cardScreen.NameOf = NameOf;
        }

        // ------------------------------------------------------------------ lobby

        /// <summary>Setting up a local match: the join screen, then the rink, then how to win (see <see cref="PlayScreens"/>).</summary>
        private void LobbyUpdate()
        {
            if (_play.Current == PlayScreens.Page.None) _play.Open(PlayScreens.Page.Join);
            _play.Tick();
            if (_mode != Mode.Lobby) return;
            LobbyArena();
        }

        /// <summary>
        /// The rink behind the players screen: everyone who has joined, standing at their spawn, with the starting
        /// chaos cards as they're set right now (Giant Nets, More Pucks).
        /// </summary>
        private void LobbyArena()
        {
            _local.AssignTeams();
            _matchSim.T.StartChaos = RulesView.ChaosOf(PackRules());
            _state = _matchSim.NewGame(_local.Teams());
            Show(_state, _state, 0f);
        }

        /// <summary>This PC picks the lobby's rink (here: always; online: the host).</summary>
        public bool CanPickLobbyRink { get { return _mode != Mode.Online || (_session != null && _session.IsHost); } }

        /// <summary>The players screen: the next (+1) or previous (-1) rink, if this PC picks it (0: nothing).</summary>
        public void StepLobbyRink(int d)
        {
            if (d == 0 || !CanPickLobbyRink || _menus.LobbyStepRink == null) return;
            _menus.LobbyStepRink(d);
            Sound.Move();
        }

        /// <summary>The players screen's Match settings (a window over it).</summary>
        public void OpenMatchSettings() { _menus.FreePlay = false; _menus.OpenMatch(true); } // (from a lobby: never the free play tabs, even straight after free play)

        /// <summary>A window (the match settings) is over the players screen: its mouse is the window's.</summary>
        public bool MenusOpen { get { return _menus.IsOpen; } }

        public void CloseMenus() { if (_menus.IsOpen) _menus.Close(); }

        /// <summary>The rink the lobby will play on (online, someone else's: the host's), for its picture.</summary>
        public MapDef LobbyMap()
        {
            if (_mode == Mode.Online && _session != null && !_session.IsHost && RulesView.SeedOf(_session.LobbyRules) <= 0 && _session.Map >= 0 && _session.Map < _maps.Count) return _maps[_session.Map];
            return _map;
        }

        /// <summary>"Hockey Rink", or a random rink's seed, for the lobby.</summary>
        public string LobbyRinkText()
        {
            var online = _mode == Mode.Online && _session != null;
            var seed = online && !_session.IsHost ? RulesView.SeedOf(_session.LobbyRules) : Settings.RinkSeed;
            if (seed > 0) return Settings.RinkSeedText(seed);
            if (online) return MapName(!_session.IsHost ? _session.Map : _mapIndex);
            return MapName(_mapIndex);
        }

        /// <summary>"First to 10" or "5 minutes", for the lobby (online, the host's).</summary>
        public string LobbyMatchText()
        {
            if (_mode == Mode.Online && _session != null && !_session.IsHost)
            {
                var r = RulesView.Read(_session.LobbyRules);
                return r != null ? r.MatchText : "";
            }
            return Settings.MatchText;
        }

        private MapDef _spawnMap;
        private string _spawnKey;
        private readonly List<Vector2> _spawnSpots = new List<Vector2>();

        /// <summary>
        /// The lobby's rink picture in <paramref name="r"/> (16:9), with a disc where each player starts: in their team's
        /// colour, with their symbol (<paramref name="teams"/> and <paramref name="symbols"/> in player order).
        /// </summary>
        public void DrawLobbyRink(Rect r, int[] teams, int[] symbols, float alpha)
        {
            var map = LobbyMap();
            if (map == null || Event.current.type != EventType.Repaint) return;
            var tex = PreviewOf(map);
            var old = GUI.color;
            GUI.color = new Color(1f, 1f, 1f, alpha);
            if (tex != null) GUI.DrawTexture(r, tex, ScaleMode.StretchToFill);
            GUI.color = old;
            // where everyone starts: the game's own kick-off spots for these teams
            var key = string.Join(",", System.Array.ConvertAll(teams, t => t.ToString()));
            if (_spawnMap != map || _spawnKey != key)
            {
                _spawnMap = map; _spawnKey = key;
                _spawnSpots.Clear();
                if (teams.Length > 0)
                {
                    try
                    {
                        var game = new Simulation(map, new Tuning()).NewGame(teams, 1u);
                        foreach (var p in game.Players) _spawnSpots.Add(V.Of(p.Pos));
                    }
                    catch (System.Exception ex) { Debug.LogWarning("Ultra Puck: lobby spawns: " + ex.Message); }
                }
            }
            Vector2 min, max; float scale; Vector2 off;
            PreviewFrame(map, out min, out max, out scale, out off);
            var d = Mathf.Clamp(r.width * 0.026f, 7f, 13f);
            for (var i = 0; i < _spawnSpots.Count && i < teams.Length; i++)
            {
                var w = _spawnSpots[i];
                var px = ((w.x - min.x) * scale + off.x) / PreviewW;
                var py = ((w.y - min.y) * scale + off.y) / PreviewH;
                var c = new Vector2(r.x + px * r.width, r.y + (1f - py) * r.height);
                // a small filled circle in the team's colour (no puck or symbol: just where they start)
                var colour = Palette.Colours[teams[i] & 1];
                Ui.Disc(new Rect(c.x - d / 2f, c.y - d / 2f, d, d), new Color(colour.r, colour.g, colour.b, alpha));
            }
        }

        /// <summary>The play screens are done: start the match with the rink and rules they chose.</summary>
        public void StartLocalMatch()
        {
            _local.AssignTeams();
            StartMatch(false);
        }

        private readonly Dictionary<MapDef, Texture2D> _previews = new Dictionary<MapDef, Texture2D>();
        private const int PreviewW = 384, PreviewH = 216;

        /// <summary>A small picture of rink <paramref name="i"/> for the rink select screen: the floor, walls and goals.</summary>
        public Texture2D MapPreview(int i) { return i < 0 || i >= _maps.Count ? null : PreviewOf(_maps[i]); }

        /// <summary>Where a rink's picture puts the world: its corners (with a margin), pixels a unit, and the offset that centres it.</summary>
        private static void PreviewFrame(MapDef map, out Vector2 min, out Vector2 max, out float scale, out Vector2 off)
        {
            min = V.Of(map.BoundsMin) - Vector2.one; max = V.Of(map.BoundsMax) + Vector2.one;
            scale = Mathf.Min(PreviewW / (max.x - min.x), PreviewH / (max.y - min.y));
            off = new Vector2((PreviewW - (max.x - min.x) * scale) / 2f, (PreviewH - (max.y - min.y) * scale) / 2f);
        }

        /// <summary>A small picture of <paramref name="map"/>: the floor, walls and goals.</summary>
        private Texture2D PreviewOf(MapDef map)
        {
            if (map == null) return null;
            Texture2D tex;
            if (_previews.TryGetValue(map, out tex) && tex != null) return tex;
            const int W = PreviewW, H = PreviewH;
            Vector2 min, max, off; float scale;
            PreviewFrame(map, out min, out max, out scale, out off);
            var outline = new List<Vector2>();
            foreach (var p in map.WallLines[0]) outline.Add(V.Of(p));
            var half = _matchSim.T.WallThickness.ToFloat() / 2f;
            var px = new Color32[W * H];
            Color32 floor = Palette.Floor, wall = new Color(0.62f, 0.62f, 0.64f);
            var wet = map.Theme == Underwater.Theme;
            if (map.Theme == Underwater.ForestTheme)
            {
                // in the forest: grass, wooden boards, darker forest floor all round
                floor = Underwater.Grass; wall = Underwater.Wood;
                for (var y = 0; y < H; y++)
                {
                    Color32 c = Color.Lerp(Underwater.ForestDark, Underwater.ForestLight, (float)y / H);
                    for (var x = 0; x < W; x++) px[y * W + x] = c;
                }
            }
            else if (wet)
            {
                // under the sea: sand, blue-grey boards, deep water all round (lighter towards the top)
                floor = Underwater.Sand; wall = Underwater.Wall;
                for (var y = 0; y < H; y++)
                {
                    Color32 c = Color.Lerp(Underwater.DeepWater, Underwater.ShallowWater, (float)y / H);
                    for (var x = 0; x < W; x++) px[y * W + x] = c;
                }
            }
            System.Func<float, int> toX = wx => Mathf.RoundToInt((wx - min.x) * scale + off.x);
            System.Func<float, int> toY = wy => Mathf.RoundToInt((wy - min.y) * scale + off.y);

            // the floor, a row at a time: where the row crosses the outline, fill between pairs of crossings
            var xs = new List<float>();
            for (var y = 0; y < H; y++)
            {
                var wy = (y + 0.5f - off.y) / scale + min.y;
                xs.Clear();
                for (int e = 0, f = outline.Count - 1; e < outline.Count; f = e++)
                {
                    Vector2 a = outline[e], b = outline[f];
                    if ((a.y > wy) == (b.y > wy)) continue;
                    xs.Add(a.x + (wy - a.y) * (b.x - a.x) / (b.y - a.y));
                }
                xs.Sort();
                for (var k = 0; k + 1 < xs.Count; k += 2)
                {
                    int x0 = Mathf.Max(0, Mathf.CeilToInt((xs[k] - min.x) * scale + off.x - 0.5f)), x1 = Mathf.Min(W - 1, Mathf.FloorToInt((xs[k + 1] - min.x) * scale + off.x - 0.5f));
                    for (var x = x0; x <= x1; x++) px[y * W + x] = floor;
                }
            }
            // the goals: their boxes
            foreach (var g in map.Goals)
            {
                Color32 gc = Palette.Goal(g.Team);
                int x0 = Mathf.Max(0, toX(g.Min.X.ToFloat())), x1 = Mathf.Min(W - 1, toX(g.Max.X.ToFloat()));
                int y0 = Mathf.Max(0, toY(g.Min.Y.ToFloat())), y1 = Mathf.Min(H - 1, toY(g.Max.Y.ToFloat()));
                for (var y = y0; y <= y1; y++) for (var x = x0; x <= x1; x++) px[y * W + x] = gc;
            }
            // the walls: each piece paints only the pixels round it
            var pieces = new List<Vector2[]>();
            foreach (var sg in map.Segments) pieces.Add(new[] { V.Of(sg.A), V.Of(sg.B) });
            foreach (var sp in map.Spinners) foreach (var l in sp.Lines) for (var k = 0; k + 1 < l.Length; k++) pieces.Add(new[] { V.Of(l[k]), V.Of(l[k + 1]) }); // (spinning walls where they start)
            foreach (var sg in pieces)
            {
                Vector2 a = sg[0], b = sg[1], ab = b - a;
                var len2 = Mathf.Max(1e-6f, ab.sqrMagnitude);
                int x0 = Mathf.Max(0, toX(Mathf.Min(a.x, b.x) - half) - 1), x1 = Mathf.Min(W - 1, toX(Mathf.Max(a.x, b.x) + half) + 1);
                int y0 = Mathf.Max(0, toY(Mathf.Min(a.y, b.y) - half) - 1), y1 = Mathf.Min(H - 1, toY(Mathf.Max(a.y, b.y) + half) + 1);
                for (var y = y0; y <= y1; y++)
                    for (var x = x0; x <= x1; x++)
                    {
                        var p = new Vector2((x + 0.5f - off.x) / scale + min.x, (y + 0.5f - off.y) / scale + min.y);
                        var t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / len2);
                        if ((p - (a + ab * t)).sqrMagnitude <= half * half) px[y * W + x] = wall;
                    }
            }
            tex = new Texture2D(W, H, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            tex.SetPixels32(px);
            tex.Apply();
            _previews[map] = tex;
            return tex;
        }

        /// <summary>Draws every rink's preview in the background at start, one a frame, so the rink screen opens at once.</summary>
        private System.Collections.IEnumerator WarmPreviews()
        {
            for (var i = 0; i < _maps.Count; i++)
            {
                var clock = System.Diagnostics.Stopwatch.StartNew();
                MapPreview(i);
                Debug.Log("Ultra Puck: rink picture " + _mapFiles[i] + " in " + clock.ElapsedMilliseconds + " ms");
                yield return null;
            }
        }

        private static bool InsidePoly(List<Vector2> poly, Vector2 p)
        {
            var inside = false;
            for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
                if ((poly[i].y > p.y) != (poly[j].y > p.y) && p.x < (poly[j].x - poly[i].x) * (p.y - poly[i].y) / (poly[j].y - poly[i].y) + poly[i].x) inside = !inside;
            return inside;
        }

        private void StartMatch(bool free)
        {
            // a local match: the random rink seed from the match settings, if there is one (else off a random rink)
            if (!free && _mode != Mode.Online)
            {
                if (Settings.RinkSeed > 0) UseSeedRink(Settings.RinkSeed);
                else if (_map != null && _map.Seed >= 0) UseMap(Mathf.Max(0, _mapFiles.IndexOf(PlayerPrefs.GetString("map_file", "hockey-rink.json"))), false);
            }
            _free = free;
            // the settings may have changed since: the rules come from them now
            _matchSim = Pooled(new Simulation(_map, MatchTuning(false), _cards));
            _freeSim = Pooled(new Simulation(_map, MatchTuning(true), _cards));
            _sim = free ? _freeSim : _matchSim;
            // a fresh seed every match, so games (and the cards offered) don't replay the same way each time
            var bots = new bool[_local.Slots.Count];
            for (var i = 0; i < bots.Length; i++) bots[i] = _local.Slots[i].Demo;
            _state = _sim.NewGame(_local.Teams(), (uint)System.Environment.TickCount * 2654435761u | 1u, bots);
            if (free) _state.BotMode = _botMode;
            _prev = _state.Clone();
            _acc = 0f;
            _seenCarrier = -1;
            Recorder.Clear();
            _replay = null;
            _replayPending = false;
            _replayExit = false;
            _replayStarted = false;
            _replayHoldA = _replayHoldB = null;
            _wipe.Stop();
            _mode = Mode.Match;
            _menus.FreePlay = free;
            foreach (var s in _local.Slots) s.Latched = 0;
            if (free) DropRecording(); else BeginRecording();
        }

        private void BackToLobby()
        {
            DropRecording();
            // back to the join screen with everyone (and the bots) still there, to ready up again
            _local.UnreadyAll();
            _mode = Mode.Lobby;
            _play.Open(PlayScreens.Page.Join);
            _free = false;
            _sim = _matchSim;
        }

        // ------------------------------------------------------------------ free play

        private void FreePlayJoins()
        {
            if (_local.JoinMidGame() == 0) return;
            for (var i = _state.Players.Length; i < _local.Slots.Count; i++) _sim.AddPlayer(_state, _local.Slots[i].Team);
            _prev = _state.Clone(); // nothing to slide between
        }

        // online: a bot the host asked for, sent with the host's controls on the next tick (so every PC adds it on the same tick)
        private readonly Queue<byte> _pendingCmds = new Queue<byte>();
        private bool _shotBoard; // screenshots: the scoreboard as if View were held
        private bool _shotPickBoard; // screenshots: the card lists over the card pick as if View were held

        /// <summary>Match settings (the host): kick-off or a score fix. Online it goes with the host's controls, one a tick.</summary>
        // anyone holding the menu button through a card pick ends it (someone stuck, or no time limit)
        private const float EndPickHold = 1.5f;
        private float _endPickHeld;
        private bool _endPickSent;

        /// <summary>When Start / Esc went down while the cards were up (-1: not since).</summary>
        private float _cardMenuAt = -1f;

        /// <summary>
        /// The pause menu over the card screen: Start / Esc tapped (let go within a moment), since holding it ends the
        /// pick instead (HostEndPick). Not in free play's card editor, where Esc goes back.
        /// </summary>
        private bool CardMenuTapped()
        {
            if (_cardScreen.Editing) { _cardMenuAt = -1f; return false; }
            if (_local.MenuPressed()) _cardMenuAt = Time.unscaledTime;
            if (_cardMenuAt < 0f) return false;
            if (_local.MenuHeld())
            {
                if (Time.unscaledTime - _cardMenuAt > CardMenuTap) _cardMenuAt = -1f; // held: that's ending the pick
                return false;
            }
            _cardMenuAt = -1f;
            return true;
        }

        private const float CardMenuTap = 0.4f;

        private void HostEndPick(bool playing)
        {
            var can = playing && _state != null && _state.Phase == Phase.Picking && !_free && !_menus.IsOpen
                && (_mode == Mode.Match || (_mode == Mode.Online && _session != null));
            if (!can) { _endPickHeld = 0f; _endPickSent = false; _cardScreen.HostEnd = -1f; return; }
            if (!_local.MenuHeld()) { _endPickHeld = 0f; _endPickSent = false; }
            else if (!_endPickSent)
            {
                _endPickHeld += Time.unscaledDeltaTime;
                if (_endPickHeld >= EndPickHold)
                {
                    _endPickSent = true;
                    Sound.Select();
                    Debug.Log("Ultra Puck cards: ended the pick (held the menu button)");
                    // (any player's End the pick counts, so someone who isn't the host sends it with their own controls)
                    if (_mode == Mode.Online && !_session.IsHost) _pendingCmds.Enqueue(PlayerInput.EndPick);
                    else HostCommand(PlayerInput.EndPick);
                }
            }
            _cardScreen.HostEnd = _endPickSent ? 1f : Mathf.Clamp01(_endPickHeld / EndPickHold);
        }

        private void HostCommand(byte cmd)
        {
            if (_state == null) return;
            if (_mode == Mode.Online)
            {
                if (_session == null || !_session.IsHost) return;
                var range = cmd >= PlayerInput.CarryStrength && cmd <= PlayerInput.CarryStrength + 20 ? PlayerInput.CarryStrength
                    : cmd >= PlayerInput.KnockAway && cmd <= PlayerInput.KnockAway + 20 ? PlayerInput.KnockAway : -1;
                if (range >= 0)
                {
                    // dragging a slider: only its newest value needs to go
                    var keep = new List<byte>(_pendingCmds);
                    keep.RemoveAll(c => c >= range && c <= range + 20);
                    _pendingCmds.Clear();
                    foreach (var c in keep) _pendingCmds.Enqueue(c);
                }
                _pendingCmds.Enqueue(cmd);
                return;
            }
            _sim.HostCommand(_state, cmd);
            if (cmd == PlayerInput.KickOff) { _seenCarrier = -1; _prev = _state.Clone(); }
        }

        /// <summary>
        /// Match settings: restart from the kick-off with the settings as they are now (on rink <paramref name="map"/>):
        /// a new match, but with the score and everyone's cards (any switched off now are left out). Online the host
        /// sends both with the rules, so every PC sets the new match up the same.
        /// </summary>
        private void RestartFromKickOff(int map)
        {
            if (_state == null) return;
            var old = _state;
            var red = old.Score[0] + PendingScore(0);
            var blue = old.Score[1] + PendingScore(1);
            if (_mode == Mode.Online)
            {
                if (_session == null || !_session.IsHost) return;
                // who had which cards: people by their PC and number there, bots by their place among their team's bots
                var had = new Dictionary<string, int[]>();
                var bots = new int[2];
                var seats = _session.Seats;
                for (var i = 0; i < old.Players.Length; i++)
                {
                    var p = old.Players[i];
                    var person = i < seats.Count && !seats[i].Bot;
                    var key = person ? "p" + seats[i].Peer + ":" + seats[i].Local : "b" + (p.Team & 1) + ":" + bots[p.Team & 1]++;
                    had[key] = (int[])p.Cards.Clone();
                }
                _session.BeforeStart = () =>
                {
                    var now = _session.Seats;
                    var cards = new int[now.Count][];
                    var nb = new int[2];
                    for (var k = 0; k < now.Count; k++)
                    {
                        var key = now[k].Bot ? "b" + (now[k].Team & 1) + ":" + nb[now[k].Team & 1]++ : "p" + now[k].Peer + ":" + now[k].Local;
                        int[] c;
                        cards[k] = had.TryGetValue(key, out c) ? c : new int[0];
                    }
                    _session.Rules = WithCarry(_session.Rules, red, blue, cards);
                };
                _pendingCmds.Clear();
                try
                {
                    if (map != _mapIndex) UseMap(map);
                    StartOnlineMatch();
                }
                finally { _session.BeforeStart = null; }
                return;
            }
            var carried = new int[old.Players.Length][];
            for (var i = 0; i < carried.Length; i++) carried[i] = (int[])old.Players[i].Cards.Clone();
            if (map != _mapIndex) UseMap(map);
            StartMatch(false);
            _sim.CarryOver(_state, carried, red, blue);
            _prev = _state.Clone();
        }

        /// <summary>The rules with the score and each player's cards on the end (see <see cref="RulesView.CarryOf"/>).</summary>
        private static byte[] WithCarry(byte[] rules, int red, int blue, int[][] cards)
        {
            var b = new List<byte>(rules ?? new byte[0]);
            b.Add(RulesView.CarryMark);
            b.Add((byte)(red & 255)); b.Add((byte)((red >> 8) & 255));
            b.Add((byte)(blue & 255)); b.Add((byte)((blue >> 8) & 255));
            b.Add((byte)cards.Length);
            foreach (var c in cards)
            {
                var n = Mathf.Min(255, c.Length);
                b.Add((byte)n);
                for (var k = 0; k < n; k++) { b.Add((byte)(c[k] & 255)); b.Add((byte)((c[k] >> 8) & 255)); }
            }
            return b.ToArray();
        }

        /// <summary>Online: player <paramref name="i"/> is a person (not a bot), on some PC.</summary>
        private bool ManagedPerson(int i)
        {
            if (_mode == Mode.Online) return _session != null && i < _session.Seats.Count && !_session.Seats[i].Bot;
            return i < _local.Slots.Count && !_local.Slots[i].Demo;
        }

        /// <summary>Manage players: "Bot", "You", "This PC", "Online".</summary>
        private string ManagedTag(int i)
        {
            if (_mode == Mode.Online && _session != null)
            {
                if (i >= _session.Seats.Count || _session.Seats[i].Bot) return "Bot";
                var seat = _session.Seats[i];
                if (seat.Peer == _session.MyPeer) return seat.Local == FirstPerson() ? "You" : "This PC";
                return seat.Away ? "Online, away" : "Online";
            }
            if (i >= _local.Slots.Count || _local.Slots[i].Demo) return "Bot";
            return _local.Slots[i].Label;
        }

        // online: a team asked for someone on another PC, shown until the re-seat does it (match player -> team)
        private readonly Dictionary<int, int> _movesSent = new Dictionary<int, int>();
        private int _movesMatch = -1;

        private int ManagedTeam(int i)
        {
            if (_state == null || i >= _state.Players.Length) return 0;
            if (_mode == Mode.Online && _session != null)
            {
                if (_movesMatch != _session.MatchId) { _movesSent.Clear(); _movesMatch = _session.MatchId; }
                if (i < _session.Seats.Count && !_session.Seats[i].Bot && _session.Seats[i].Peer == _session.MyPeer) return SlotTeam(_session.Seats[i].Local);
                int asked;
                if (_movesSent.TryGetValue(i, out asked))
                {
                    if (asked >= 0 && (_state.Players[i].Team & 1) == asked) _movesSent.Remove(i);
                    else return asked;
                }
            }
            return _state.Players[i].Team & 1;
        }

        private void SetManagedTeam(int i, int team)
        {
            if (_state == null || i >= _state.Players.Length) return;
            if (_mode != Mode.Online) { SetSlotTeam(i, team); return; }
            var s = _session;
            if (s == null || !s.IsHost) return;
            if (i >= s.Seats.Count || s.Seats[i].Bot)
            {
                Sound.Deny();
                Toasts.Show("Online, bots change team at the next restart: use Red bots / Blue bots to swap one.", 3f);
                return;
            }
            var seat = s.Seats[i];
            if (seat.Peer == s.MyPeer) { SetSlotTeam(seat.Local, team); return; }
            s.Move(seat.Peer, seat.Local, team);
            _movesSent[i] = team;
        }

        private string ManagedKickText(int i)
        {
            if (_state == null || i >= _state.Players.Length) return null;
            if (_mode != Mode.Online) return i < _local.Slots.Count && _local.Slots[i].Demo && _state.Phase != Phase.Picking ? "remove this bot" : null;
            var s = _session;
            if (s == null || !s.IsHost) return null;
            if (i >= s.Seats.Count || s.Seats[i].Bot) return CanRemoveBot(_state.Players[i].Team & 1) ? "remove a " + Palette.TeamName(_state.Players[i].Team & 1) + " bot" : null;
            if (s.Seats[i].Peer == s.MyPeer) return null; // (people here leave themselves)
            return "remove " + s.Seats[i].Name + "'s PC from the game";
        }

        private void KickManaged(int i)
        {
            if (_state == null || i >= _state.Players.Length || ManagedKickText(i) == null) { Sound.Deny(); return; }
            Sound.Select();
            if (_mode != Mode.Online)
            {
                _local.Slots.RemoveAt(i);
                _sim.RemovePlayer(_state, i);
                _seenCarrier = -1;
                if (_cards != null) _cards.Recompute(_state);
                _prev = _state.Clone();
                return;
            }
            if (i >= _session.Seats.Count || _session.Seats[i].Bot) { RemoveBotNow(_state.Players[i].Team & 1); return; }
            _session.Kick(_session.Seats[i].Peer);
        }

        /// <summary>Online: the host asked for one of this PC's players to change team (or watch).</summary>
        private void TakeMoves(NetSession s)
        {
            while (s.MovesAsked.Count > 0)
            {
                var m = s.MovesAsked.Dequeue();
                if (m.Key < 0 || m.Key >= _local.Slots.Count) continue;
                if (OnlinePlaying && _state != null) SetSlotTeam(m.Key, m.Value);
                else if (m.Value >= 0) { _local.Slots[m.Key].Colour = s.TeamColours[m.Value & 1]; _local.Slots[m.Key].Watching = false; }
                Toasts.Show(m.Value < 0 ? "The host set " + SlotName(m.Key) + " to watch." : "The host moved " + SlotName(m.Key) + " to " + Palette.TeamName(m.Value & 1) + ".", 3f);
            }
        }

        /// <summary>Score changes queued but not sent yet (so the menu shows the score it will be).</summary>
        private int PendingScore(int team)
        {
            var d = 0;
            foreach (var c in _pendingCmds)
            {
                if (team == 0) d += c == PlayerInput.RedUp ? 1 : c == PlayerInput.RedDown ? -1 : 0;
                else d += c == PlayerInput.BlueUp ? 1 : c == PlayerInput.BlueDown ? -1 : 0;
            }
            return d;
        }

        /// <summary>Match settings: a bot joins <paramref name="team"/> mid-match.</summary>
        private void AddBotNow(int team)
        {
            if (_state == null) return;
            if (_mode == Mode.Online)
            {
                if (_session == null || !_session.IsHost) return;
                _pendingCmds.Enqueue(team == 1 ? PlayerInput.AddBotBlue : PlayerInput.AddBotRed);
                _session.BotJoinedMatch(team);
                return;
            }
            if (!_local.AddBotTo(team)) return;
            _sim.AddPlayer(_state, team & 1, true);
            if (_cards != null) _cards.Recompute(_state);
            _prev = _state.Clone();
        }

        // (queued, not sent: the bot to take out is picked when the command goes)
        private const byte RemoveRedSoon = 230, RemoveBlueSoon = 231;

        /// <summary>Match settings: take a bot off <paramref name="team"/> mid-match (the last one on it).</summary>
        private void RemoveBotNow(int team)
        {
            if (_state == null || !CanRemoveBot(team)) return;
            if (_mode == Mode.Online)
            {
                if (_session == null || !_session.IsHost) return;
                // a bot with only bots after it goes with the host's controls; one with a person after it (someone who
                // joined part-way) at the next re-seat, which hands every PC the game with it gone
                if (OnlineBotToRemove(team) >= 0) _pendingCmds.Enqueue(team == 1 ? RemoveBlueSoon : RemoveRedSoon);
                else _session.BotLeavesAtReseat(team);
                return;
            }
            for (var i = Mathf.Min(_local.Slots.Count, _state.Players.Length) - 1; i >= 0; i--)
            {
                if (!_local.Slots[i].Demo || (_state.Players[i].Team & 1) != (team & 1)) continue;
                _local.Slots.RemoveAt(i);
                _sim.RemovePlayer(_state, i);
                break;
            }
            _seenCarrier = -1;
            if (_cards != null) _cards.Recompute(_state);
            _prev = _state.Clone();
        }

        /// <summary>Is there a bot on <paramref name="team"/> that can be taken out now?</summary>
        private bool CanRemoveBot(int team)
        {
            if (_state == null || _state.Phase == Phase.Picking) return false;
            if (_mode == Mode.Online) return _session != null && _session.IsHost && (OnlineBotToRemove(team) >= 0 || OnlineBots(team) > _session.BotsLeaving(team));
            for (var i = 0; i < _local.Slots.Count && i < _state.Players.Length; i++)
                if (_local.Slots[i].Demo && (_state.Players[i].Team & 1) == (team & 1)) return true;
            return false;
        }

        /// <summary>Online: how many bots are on <paramref name="team"/> (seated bots, not people the bot plays while they're away).</summary>
        private int OnlineBots(int team)
        {
            if (_session == null || _state == null) return 0;
            var seats = _session.Seats;
            var n = 0;
            for (var i = 0; i < _state.Players.Length; i++)
                if ((i >= seats.Count || seats[i].Bot) && _state.Players[i].Bot && (_state.Players[i].Team & 1) == (team & 1)) n++;
            return n;
        }

        /// <summary>
        /// Online: the last bot on <paramref name="team"/> that can go, or -1. Only one with nothing but bots after it, so
        /// no person's player number moves (every PC lines its people up by number). Any other bot goes at a re-seat
        /// (<see cref="NetSession.BotLeavesAtReseat"/>).
        /// </summary>
        private int OnlineBotToRemove(int team)
        {
            if (_session == null || _state == null) return -1;
            var seats = _session.Seats;
            for (var i = _state.Players.Length - 1; i >= 0; i--)
            {
                var seatBot = i >= seats.Count || seats[i].Bot;
                if (!seatBot || !_state.Players[i].Bot) return -1; // a person (here or away): nothing before them can go
                if ((_state.Players[i].Team & 1) == (team & 1)) return i;
            }
            return -1;
        }

        /// <summary>Online: tell the session who plays on this PC (names, colours, ready, watching).</summary>
        private void SendLocalPlayers(NetSession s)
        {
            var mine = new List<KeyValuePair<string, int>>();
            for (var k = 0; k < _local.Slots.Count; k++)
            {
                var sl = _local.Slots[k];
                mine.Add(new KeyValuePair<string, int>(SlotName(k), NetSession.Look(sl.Colour, sl.Symbol, sl.Ready, sl.Watching)));
            }
            s.SetLocalPlayers(mine);
            var looks = new List<int>();
            var accounts = new List<ulong>();
            // two numbers a player: the look, then its colours
            for (var k = 0; k < _local.Slots.Count; k++)
            {
                var me = k == FirstPerson();
                looks.Add(me ? Cosmetics.Mine : 0);
                looks.Add(me ? Cosmetics.MyColours : 0);
                accounts.Add(me ? SteamNet.MyId : 0);
            }
            s.SetLocalStyles(looks, accounts);
        }

        /// <summary>The name of the person on this PC's slot <paramref name="k"/>.</summary>
        private string SlotName(int k)
        {
            if (k < 0 || k >= _local.Slots.Count) return "";
            var sl = _local.Slots[k];
            return !string.IsNullOrEmpty(sl.Name) ? sl.Name : Settings.PlayerName + (k > 0 ? " (" + (k + 1) + ")" : "");
        }

        /// <summary>The people on this PC who can change team from the pause menu (their slots).</summary>
        private List<int> TeamPlayers()
        {
            var list = new List<int>();
            if (!InMatch || _free) return list;
            for (var k = 0; k < _local.Slots.Count; k++) if (!_local.Slots[k].Demo) list.Add(k);
            return list;
        }

        /// <summary>Slot <paramref name="k"/>'s team in the match (-1 watching). Online, what they asked for until the host has done it.</summary>
        private int SlotTeam(int k)
        {
            var sl = _local.Slots[k];
            if (_mode == Mode.Online && _session != null)
            {
                if (sl.Watching) return -1;
                var t = _session.TeamColours[0] == sl.Colour ? 0 : _session.TeamColours[1] == sl.Colour ? 1 : -1;
                if (t >= 0) return t;
                var p = _session.PlayerOf(k);
                return p >= 0 && p < _session.Seats.Count ? _session.Seats[p].Team : 0;
            }
            return k < _state.Players.Length ? _state.Players[k].Team : sl.Team;
        }

        /// <summary>
        /// Pause menu: slot <paramref name="k"/> goes to <paramref name="team"/> (-1 = watch, online only). Online the host
        /// re-seats the match (soon, once any card pick is over); here it's straight away.
        /// </summary>
        private void SetSlotTeam(int k, int team)
        {
            if (k < 0 || k >= _local.Slots.Count || _state == null) return;
            var sl = _local.Slots[k];
            if (_mode == Mode.Online && _session != null)
            {
                if (team < 0) { sl.Watching = true; return; }
                sl.Watching = false;
                sl.Colour = _session.TeamColours[team & 1];
                return;
            }
            if (team < 0 || k >= _state.Players.Length || _state.Phase == Phase.Picking) { Sound.Deny(); return; }
            if (_state.Players[k].Team == (team & 1)) return;
            sl.Team = team & 1;
            sl.Colour = Palette.TeamColour(team & 1);
            _sim.ChangeTeam(_state, k, team & 1);
            if (_cards != null) _cards.Recompute(_state);
            _prev = _state.Clone();
        }

        /// <summary>Free play: the card editor, for everyone here (not the bots), to try any cards out.</summary>
        private void EditCards()
        {
            if (!_free || _state == null) return;
            // everyone in free play, the people on this PC first, then the bots: Y / Triangle goes round them all
            var people = new List<int>();
            for (var i = 0; i < _local.Slots.Count && i < _state.Players.Length; i++) if (!_local.Slots[i].Demo) people.Add(i);
            for (var i = 0; i < _state.Players.Length; i++) if (!people.Contains(i)) people.Add(i);
            _cardScreen.OpenEditor(_sim, _state, people);
        }

        /// <summary>Free play: everyone here (not the bots) picks a card, to try the cards out.</summary>
        private void PickACard()
        {
            if (!_free || _state == null || _state.Phase == Phase.Picking) return;
            var people = new List<int>();
            for (var i = 0; i < _local.Slots.Count && i < _state.Players.Length; i++) if (!_local.Slots[i].Demo) people.Add(i);
            _sim.StartPicking(_state, people);
        }

        // ------------------------------------------------------------------ match

        private void MatchUpdate()
        {
            if (_cardScreen.Editing)
            {
                // free play's card editor: the match waits (the card screen runs it)
                Show(_state, _state, 0f);
                return;
            }
            if (!_free && _state.Phase == Phase.GameOver)
            {
                if (_local.SaveReplayPressed()) SaveLastReplay();
                if (_local.StartPressed()) { Sound.Select(); StartMatch(false); return; }
                if (_local.BackPressed()) { Sound.Back(); BackToLobby(); return; }
            }
            else if (_testing && _local.MenuPressed() && !_cardScreen.Showing) { BackToMaker(); return; } // testing a rink: straight back to the maker
            else if (_cardScreen.Showing ? CardMenuTapped() : _local.MenuPressed())
            {
                Sound.Select();
                _menus.FreePlay = _free;
                _menus.OpenPause(_free ? "Free play" : Palette.TeamName(0) + "  " + _state.Score[0] + " : " + _state.Score[1] + "  " + Palette.TeamName(1));
                foreach (var s in _local.Slots) s.Latched = 0; // presses in the menu don't carry into play
                return;
            }
            if (_free) FreePlayJoins();

            _local.LatchPresses();
            var dt = 1f / _sim.T.TicksPerSecond;
            _acc += Mathf.Min(Time.deltaTime, 0.25f); // after a long hitch, don't try to catch up forever
            while (_acc >= dt)
            {
                _prev = _state.Clone();
                // who steers whom (swaps onto bot teammates, being handed a bot that gets the puck) is worked out in
                // Route, part of the game, so it plays the same here and online
                _sim.Step(_state, _shotNoInput ? ShotInputs(_state.Players.Length) : _sim.Route(_state, _local.Sample(_sim, _state)));
                _seenCarrier = _state.Carrier;
                Recorder.Record(_state);
                RecordFrame();
                _acc -= dt;
            }
            if (!_free && ReplayFrame(true)) return;
            Show(_prev, _state, _acc / dt);

            if (CardScreen.TestMode && _free && _state.Phase == Phase.Play && !_cardScreen.Showing)
            {
                _testPause += Time.deltaTime;
                if (_testPause > 1.5f) { _testPause = 0f; PickACard(); }
            }
        }

        private float _testPause;

        // ------------------------------------------------------------------ goal replays

        private ReplayBuffer _recorder;
        private ReplayBuffer Recorder { get { return _recorder ?? (_recorder = new ReplayBuffer(_sim.T.TicksPerSecond)); } }
        private GoalReplay _replay;
        private bool _replayPending;
        private bool _replayExit;
        private bool _replayStarted;
        private float _replayStartAt;
        private float _goalZoomUntil;
        private int _goalTick;
        private Phase _lastPhase;
        private readonly ReplayTransition _wipe = new ReplayTransition();
        private ReplayTransition.Style _wipeStyle;
        private GameState _replayHoldA, _replayHoldB;
        private float _replayHoldT;

        // the match's last goal, kept for the end of a match that runs out of time
        private List<GameState> _lastGoalFrames;
        private int _lastGoalTick = -1, _lastGoalScorer;
        private bool _finalPending, _finalShowing;

        /// <summary>
        /// The end of a match (with replays on). One won by a goal already showed it (the goal's own replay, after its
        /// confetti). One that ran out of time hasn't: the confetti and fireworks first (as long as a winning goal's),
        /// then the wipe, the match's last goal again, the wipe back out, and only then the match's stats. A press of
        /// confirm (A / Cross) on this PC skips it. Only drawing, so each PC shows it in its own time.
        /// </summary>
        private bool FinalReplayFrame(bool local)
        {
            var tps = _sim.T.TicksPerSecond;
            var dt = Clock.Dt;
            if (_lastPhase != Phase.GameOver)
            {
                // ended by a goal (its replay is done) or with nothing kept: straight to the stats
                var byClock = _lastPhase != Phase.Scored;
                _lastPhase = Phase.GameOver;
                _replay = null;
                _replayExit = false;
                _replayHoldA = _replayHoldB = null;
                _finalShowing = false;
                _finalPending = byClock && _sim.T.Replays && _lastGoalFrames != null && _lastGoalFrames.Count > 1;
                if (_finalPending)
                {
                    _replayStartAt = Clock.Now + _sim.T.FinalGoalExtra.ToFloat();
                    _wipeStyle = ReplayTransition.PickStyle(_lastGoalTick + _state.LastScorer * 17);
                }
                else _wipe.Stop();
            }
            _hud.Wipe = _wipe;
            _hud.FinalReplay = _finalPending || _finalShowing;
            _hud.HoldStats = _finalPending || _finalShowing;
            if (!_finalPending && !_finalShowing) { _hud.Replay = false; return false; }

            // a press of A / Cross (Space) on this PC skips it (straight to the wipe back out)
            var skip = _finalShowing && _local.Menu().Confirm;

            if (_finalPending)
            {
                if (Clock.Now < _replayStartAt) { _hud.Replay = false; return false; } // (the confetti, live)
                _finalPending = false;
                _finalShowing = true;
                _wipe.Begin(_wipeStyle, ReplayTransition.GreyStripeColours());
            }
            if (_wipe.Active) _wipe.Tick(dt);

            // cover the end of the match, start the replay underneath, reveal it
            if (!_replayExit && _replay == null)
            {
                if (_wipe.Covered) _replay = new GoalReplay(_lastGoalFrames, _lastGoalScorer, _sim, 10f);
                Show(_state, _state, 0f);
                return true;
            }
            if (_replayExit)
            {
                if (_wipe.Covered) _replayHoldA = _replayHoldB = null;
                if (_wipe.Active)
                {
                    if (_replayHoldA != null) Show(_replayHoldA, _replayHoldB ?? _replayHoldA, _replayHoldT, true);
                    else Show(_state, _state, 0f);
                    _hud.Replay = _replayHoldA != null;
                    return true;
                }
                _replayExit = false;
                _finalShowing = false;
                _hud.Replay = false;
                _hud.FinalReplay = _hud.HoldStats = false;
                return false;
            }

            GameState a, b;
            float t;
            _replay.Advance(dt, tps, out a, out b, out t);
            if (_replay.Done || a == null || skip)
            {
                _replay = null;
                _replayExit = true;
                _wipe.Begin(_wipeStyle, ReplayTransition.GreyStripeColours());
                if (_replayHoldA != null) Show(_replayHoldA, _replayHoldB ?? _replayHoldA, _replayHoldT, true);
                else Show(_state, _state, 0f);
                return true;
            }
            _replayHoldA = a;
            _replayHoldB = b;
            _replayHoldT = t;
            ReplayCover(a, b, t);
            _hud.Replay = true;
            _hud.ReplaySkippable = true;
            _hud.ReplaySlow = _replay.Slow < 0.9f;
            Show(a, b, t, true);
            return true;
        }

        /// <summary>
        /// After a goal (with replays on): the explosion plays live, then a team-colour wipe, the replay, and the same
        /// wipe back out. Returns true while the replay or its wipes are what's on screen.
        /// </summary>
        private bool ReplayFrame(bool local)
        {
            if (_state == null || _sim == null) return false;
            _hud.Wipe = _wipe;
            var tps = _sim.T.TicksPerSecond;
            var dt = Clock.Dt;

            // no goals yet this match: nothing to show at the end of it
            if (_state.Score[0] + _state.Score[1] == 0) { _lastGoalFrames = null; _lastGoalTick = -1; } // (ticks start again each match)
            if (_state.Phase == Phase.GameOver) return FinalReplayFrame(local);
            _hud.FinalReplay = false;
            _hud.HoldStats = false;

            if (_state.Phase != Phase.Scored)
            {
                // celebration over (cards, face-off, game over, skip): drop the wipe immediately — never run it
                // over the card pick or the next face-off
                _lastPhase = _state.Phase;
                _replay = null;
                _replayPending = false;
                _replayExit = false;
                _replayStarted = false;
                _replayHoldA = _replayHoldB = null;
                _wipe.Stop();
                _hud.Replay = false;
                return false;
            }

            if (_lastPhase != Phase.Scored)
            {
                _lastPhase = Phase.Scored;
                _goalTick = _state.Tick;
                _replayPending = _sim.T.Replays;
                _replayExit = false;
                _replayStarted = false;
                _replayHoldA = _replayHoldB = null;
                _wipeStyle = ReplayTransition.PickStyle(_goalTick + _state.LastScorer * 17);
                // zoom on the scorer, then wipe in (the goal that wins the match: a longer look first, with confetti)
                _replayStartAt = Clock.Now + _sim.T.ReplaySkipFrom.ToFloat() + (_sim.FinalGoal(_state) ? _sim.T.FinalGoalExtra.ToFloat() : 0f);
                _goalZoomUntil = _replayStartAt;
            }

            // keep the goal (up to 2.7 s after it went in), for showing again if it turns out to be the match's last
            if (_lastGoalTick != _goalTick && _state.Tick >= _goalTick + tps * 27 / 10)
            {
                _lastGoalTick = _goalTick;
                _lastGoalScorer = _state.LastScorer;
                _lastGoalFrames = Recorder.Before(_goalTick + tps * 27 / 10, tps);
            }

            if (_replayPending && Clock.Now >= _replayStartAt)
            {
                _replayPending = false;
                _wipe.Begin(_wipeStyle, ReplayTransition.GreyStripeColours());
            }

            if (_wipe.Active) _wipe.Tick(dt);

            // cover the live goal, then start the replay underneath and reveal it
            if (!_replayExit && _wipe.Active && _replay == null)
            {
                if (_wipe.Covered)
                {
                    var frames = Recorder.Before(_goalTick + tps * 27 / 10, tps); // (on for 2.7 s after it goes in)
                    _replay = new GoalReplay(frames, _state.LastScorer, _sim, _state.PhaseTime.ToFloat() - 0.4f);
                    _replayStarted = true;
                }
                Show(_state, _state, 0f);
                return true;
            }

            if (_replayExit)
            {
                if (_wipe.Covered) _replayHoldA = _replayHoldB = null;
                if (_wipe.Active)
                {
                    if (_replayHoldA != null) Show(_replayHoldA, _replayHoldB ?? _replayHoldA, _replayHoldT, true);
                    else Show(_state, _state, 0f);
                    _hud.Replay = _replayHoldA != null;
                    return true;
                }
                _replayExit = false;
                _replayStarted = false;
                _hud.Replay = false;
                return false;
            }

            if (_replay == null) return false;

            GameState a, b;
            float t;
            _replay.Advance(dt, tps, out a, out b, out t);
            if (_replay.Done || a == null)
            {
                _replay = null;
                _replayExit = true;
                _wipe.Begin(_wipeStyle, ReplayTransition.GreyStripeColours());
                if (_replayHoldA != null) Show(_replayHoldA, _replayHoldB ?? _replayHoldA, _replayHoldT, true);
                else Show(_state, _state, 0f);
                return true;
            }
            _replayHoldA = a;
            _replayHoldB = b;
            _replayHoldT = t;
            ReplayCover(a, b, t);
            _hud.Replay = true;
            _hud.ReplaySkippable = true;
            _hud.ReplaySlow = _replay.Slow < 0.9f;
            Show(a, b, t, true);
            return true;
        }

        /// <summary>
        /// Draw one puck (the puck, or one of More Pucks' extra ones) between two moments: Invisible Shot's outline or
        /// hiding, Cannon Ball's charge drawn into it, its team colour and trail. Returns where it's drawn.
        /// </summary>
        private Vector2 DrawPuck(PuckView view, PuckSlot pa, PuckSlot pb, float t, bool main, out int ghost)
        {
            var pa2 = V.Of(pa.Pos); var pb2 = V.Of(pb.Pos);
            // Invisible Shot: hidden from a screen with only the other team on it; an outline for the shooter's
            // team (and in replays, so everyone can follow it)
            ghost = 0;
            if (pb.Hidden > Fix.Zero && pb.HiddenTeam >= 0 && pb.Carrier < 0)
            {
                bool red, blue;
                LocalTeams(out red, out blue);
                var mine = pb.HiddenTeam == 0 ? red : blue;
                var theirs = pb.HiddenTeam == 0 ? blue : red;
                ghost = theirs && !mine && !_hud.Replay ? 2 : 1;
            }
            view.Ghost(ghost);
            // Cannon Ball: energy drawn into the puck while its carrier charges
            var absorb = 0f; var absorbFull = false; var absorbColour = Color.white;
            var players = _drawPlayers;
            if (pb.Carrier >= 0 && players != null && pb.Carrier < players.Length)
            {
                var cp = players[pb.Carrier];
                if (cp.Stats.CannonBall > 0 && cp.Charge > Fix.Zero)
                {
                    // full is 1 plus Over Charge (as the sim has it)
                    var top = Fix.One + Fix.Clamp(cp.Stats.OverCharge, Fix.Zero, Fix.FromInt(5));
                    absorb = (cp.Charge / top).ToFloat(); absorbFull = cp.Charge >= top; absorbColour = Palette.Team(cp.Team);
                }
            }
            if (main && _shotAbsorb > 0f) { absorb = Mathf.Min(1f, _shotAbsorb); absorbFull = _shotAbsorb >= 1f; absorbColour = Palette.Team(0); }
            view.Absorb(absorb, absorbFull, absorbColour);
            // a puck that just jumped (face-off) shouldn't slide across the rink
            var at = (pb2 - pa2).sqrMagnitude > 4f ? pb2 : Vector2.Lerp(pa2, pb2, t);
            view.Look(_rink != null ? _rink.Dress : null);
            view.Show(at, pb.PuckTeam);
            return at;
        }

        /// <summary>The players of the moment being drawn (for <see cref="DrawPuck"/>).</summary>
        private PlayerState[] _drawPlayers;

        /// <summary>Where the replay's puck(s) and players are drawn (the HUD fades the scorer's banner over them).</summary>
        private void ReplayCover(GameState a, GameState b, float t)
        {
            var list = _hud.ReplayWorld;
            list.Clear();
            if (a == null || b == null) return;
            System.Func<FixVec2, FixVec2, Vector2> mix = (p, q) => Vector2.Lerp(V.Of(p), V.Of(q), t);
            list.Add(mix(a.PuckPos, b.PuckPos));
            for (var i = 0; i < a.Players.Length && i < b.Players.Length; i++) list.Add(mix(a.Players[i].Pos, b.Players[i].Pos));
            for (var i = 0; i < a.ExtraPucks.Length && i < b.ExtraPucks.Length; i++) list.Add(mix(a.ExtraPucks[i].Pos, b.ExtraPucks[i].Pos));
        }

        /// <summary>A person on this PC (not a bot) who's charging a shot: the goal they're attacking and how far charged (0..1, Over Charge doesn't add).</summary>
        private bool LocalCharge(out Vector2 goal, out float charge)
        {
            goal = Vector2.zero; charge = 0f;
            if (_state == null || _sim == null || _state.Carrier < 0 || _state.Carrier >= _state.Players.Length) return false;
            var i = _state.Carrier;
            var p = _state.Players[i];
            if (p.Charge <= Fix.Zero) return false;
            if (!IsLocalPerson(i)) return false;
            goal = V.Of(Bot.GoalCentre(_sim.Map, 1 - p.Team));
            charge = Mathf.Clamp01(p.Charge.ToFloat());
            return true;
        }

        /// <summary>
        /// Double Agent: this PC sees player <paramref name="i"/>'s true colours and name: someone on their team plays
        /// here (themselves or a teammate) and nobody here plays for the other team (who must still be fooled).
        /// </summary>
        /// <summary>
        /// While a dash counts as a check: sparks thrown back off the bow shock in front of the player (an even
        /// stream, across the arc as wide as it is drawn).
        /// </summary>
        private void BowSparks(int i, Vector2 pos, Vector2 dir, float radius, float dashing)
        {
            if (i >= _bowAcc.Length) System.Array.Resize(ref _bowAcc, i + 8);
            if (dashing <= 0f || dir.sqrMagnitude < 1e-6f || Time.deltaTime <= 0f) { _bowAcc[i] = 0f; return; }
            dir.Normalize();
            var side = new Vector2(-dir.y, dir.x);
            var half = PlayerView.BowHalf(dashing);
            _bowAcc[i] += Time.deltaTime * 55f;
            while (_bowAcc[i] >= 1f)
            {
                _bowAcc[i] -= 1f;
                var a = Random.Range(-half, half);
                var round = dir * Mathf.Cos(a) + side * Mathf.Sin(a);
                var at = pos + round * radius * 1.33f;
                var vel = (-dir * Random.Range(4f, 11f) + side * Mathf.Sin(a) * 9f) * radius;
                _effects.BowSpark(at, vel, Random.value < 0.3f ? Color.white : new Color(1f, 0.82f, 0.48f), Random.Range(0.18f, 0.3f));
            }
        }

        private bool SeesThroughDisguise(GameState b, int i)
        {
            if (i < 0 || i >= b.Players.Length) return false;
            var team = b.Players[i].Team;
            var mate = false;
            for (var j = 0; j < b.Players.Length; j++)
            {
                if (!IsLocalPerson(j)) continue;
                if (b.Players[j].Team != team) return false;
                mate = true;
            }
            return mate;
        }

        /// <summary>Match player <paramref name="i"/> is a person playing on this PC (not a bot, not someone online).</summary>
        private bool IsLocalPerson(int i)
        {
            if (i < 0) return false;
            // swapped onto a bot teammate: that's the one you play now
            var d = _state != null && i < _state.Players.Length ? Simulation.DriverOf(_state, i) : i;
            if (d < 0) return false;
            if (_mode == Mode.Online && _session != null) return d < _session.Seats.Count && !_session.Seats[d].Bot && _session.Seats[d].Peer == _session.MyPeer;
            return _mode == Mode.Match && d < _local.Slots.Count && !_local.Slots[d].Demo;
        }

        // ------------------------------------------------------------------ sounds

        /// <summary>A match is on (here or online), not the menus or a lobby.</summary>
        private bool InMatch { get { return _mode == Mode.Match || (_mode == Mode.Online && OnlinePlaying); } }

        // what the match looked like the last time its sounds were worked out
        private int _heardTick = int.MinValue;
        private Phase _heardPhase;
        private int _heardCount, _heardKnocks;
        /// <summary>The lowest second of a timed match's last ten that has had its alarm (11: none yet).</summary>
        private int _alarmHeard = 11;
        private float _heardMovingAt;
        private readonly List<int> _heardHits = new List<int>(), _heardShots = new List<int>(), _heardSwaps = new List<int>();
        private readonly List<float> _heardDashes = new List<float>(), _heardGuns = new List<float>();

        /// <summary>Where a spot on the rink sits between the speakers: a little left or right of centre, never hard over.</summary>
        /// <summary>The Experimental body-check burst's colour for a hit of <paramref name="power"/>: 0 yellow (the lightest that shows) to 1 red (lightning-heavy).</summary>
        private static float HitHeat(float power) { return Mathf.InverseLerp(0.35f, 0.85f, power); }

        /// <summary>How big the Experimental Shockwave burst plays for a wave of <paramref name="reach"/> (its glow is about 3 units out at 1x).</summary>
        private static float ShockFxSize(float reach) { return Mathf.Max(0.4f, reach / 3f); }

        private float Pan(Vector2 at)
        {
            if (_cam == null) return 0f;
            return Mathf.Clamp((at.x - _camPos.x) / Mathf.Max(1f, _camSize * _cam.aspect), -1f, 1f) * 0.5f;
        }

        /// <summary>
        /// The match's sounds, from what's on screen now next to what was there last frame: new hits, shots and
        /// dashes (the players' counters going up), a goal, and the hum of a shot being charged. Goal replays are
        /// heard as well as seen. When the picture jumps (a new match, a replay starting or ending) there's nothing
        /// to compare with, so that frame is silent.
        /// </summary>
        private void MatchSounds(GameState s)
        {
            var n = s.Players.Length;
            var jump = _heardTick == int.MinValue || s.Tick < _heardTick || s.Tick - _heardTick > 60 || n != _heardHits.Count;
            if (s.Tick != _heardTick) _heardMovingAt = Clock.Now;
            if (!jump)
            {
                bool orange, blue;
                LocalTeams(out orange, out blue);
                var hit = 0f;
                var hitAt = Vector2.zero;
                for (var i = 0; i < n; i++)
                {
                    var p = s.Players[i];
                    var at = V.Of(p.Pos);
                    var mine = IsLocalPerson(i);
                    // both players in a hit report it: one sound, as hard as the harder report
                    if (p.Hits > _heardHits[i] && p.HitPower.ToFloat() > hit) { hit = p.HitPower.ToFloat(); hitAt = at; }
                    if (p.ShotsFired > _heardShots[i])
                    {
                        // a harder shot is louder and lower
                        var k = p.ShotStrength.ToFloat();
                        Sound.Play(Sfx.Shoot, Mathf.Lerp(0.5f, 1f, k) * (mine ? 1f : 0.75f), Mathf.Lerp(1.15f, 0.85f, k) * Random.Range(0.97f, 1.03f), Pan(at));
                    }
                    if (_heardDashes[i] - p.DashCharge.ToFloat() > 0.5f)
                    {
                        // an invisible opponent's dash would give them away
                        var unseen = p.InvisibleTime > Fix.Zero && (p.Team == 0 ? blue && !orange : orange && !blue);
                        if (!unseen) Sound.Play(Sfx.Dash, mine ? 0.55f : 0.36f, Random.Range(0.94f, 1.06f), Pan(at));
                    }
                    if (p.Swaps > _heardSwaps[i])
                        Sound.Play(Sfx.Swap, mine ? 0.7f : 0.5f, Random.Range(0.97f, 1.03f), Pan(at));
                    // Puck Gun: its cooldown only goes up when it fires; kept quiet (it can fire a lot)
                    if (p.GunCooldown.ToFloat() - _heardGuns[i] > 0.3f)
                        Sound.Play(Sfx.PuckGun, mine ? 0.45f : 0.32f, Random.Range(0.96f, 1.04f), Pan(at));
                }
                // the big checks (the ones with lightning) get the heavy sound; light bumps a soft thud
                if (hit >= 0.75f) Sound.Play(Sfx.BigHit, Mathf.Lerp(0.8f, 1f, (hit - 0.75f) / 0.25f), Random.Range(0.95f, 1.05f), Pan(hitAt));
                else if (hit > 0.1f) Sound.Play(Sfx.Hit, Mathf.Lerp(0.25f, 0.85f, hit / 0.75f), Mathf.Lerp(1.2f, 0.92f, hit / 0.75f) * Random.Range(0.96f, 1.04f), Pan(hitAt));
                // the puck off the boards: higher and louder the faster it was going
                if (s.PuckKnocks > _heardKnocks && _sim != null)
                {
                    var v = s.PuckKnockSpeed.ToFloat();
                    if (v > 3f) Sound.Bounce((v - 3f) / Mathf.Max(1f, _sim.T.ChargedShotMax.ToFloat() - 3f), Pan(V.Of(s.PuckPos)));
                }
                if (s.Phase == Phase.Scored && _heardPhase != Phase.Scored) Sound.Play(Sfx.Goal, 0.55f, 1f, Pan(V.Of(s.PuckPos))); // it's a long, thick sound: at full level it drowned everything else
            }

            // the countdown: a beep on each number, a brighter one (and START on screen) as play begins
            var count = s.Phase == Phase.Countdown && _sim != null && s.PhaseTime <= _sim.T.CountdownTime ? Mathf.CeilToInt(s.PhaseTime.ToFloat() - 0.001f) : 0;
            if (count > 0 && count != _heardCount && !_hud.Replay) Sound.Play(Sfx.CountBeep, 0.6f, 1f, 0f);
            if (s.Phase == Phase.Play && _heardPhase == Phase.Countdown && !_free && !jump)
            {
                Sound.Play(Sfx.CountGo, 0.7f, 1f, 0f);
                _hud.StartAt = Clock.Now;
            }
            _heardCount = count;

            // a timed match running out: an alarm on each whole second from 10 down to 1, once each (only ever on a
            // second lower than the last one heard, so a rollback that winds the clock back a little can't repeat it)
            // (not in goal replays: an earlier clock there would reset it and the live match would beep again)
            if (_sim != null && _sim.T.TimeLimit > Fix.Zero && !_free && !s.Overtime && !_hud.Replay)
            {
                var left = Mathf.CeilToInt(s.Clock.ToFloat());
                if (left > 10) _alarmHeard = 11;
                else if (s.Phase == Phase.Play && left >= 1 && left < _alarmHeard)
                {
                    _alarmHeard = left;
                    Sound.Play(Sfx.ClockAlarm, 0.5f, 1f, 0f); // (the same every second: the owner didn't want 3-2-1 higher)
                }
            }

            // a Shockwave being held hums, higher as it grows (the loudest one: yours, if you're holding one)
            if (!s.Paused && Clock.Now - _heardMovingAt < 0.15f && _sim != null)
                for (var k = 0; k < n; k++)
                    if (s.Players[k].ShockHold > Fix.Zero && s.Players[k].InvisibleTime <= Fix.Zero)
                        Sound.ShockCharge(s.Players[k].ShockHold.ToFloat() / Mathf.Max(0.01f, _sim.T.ShockChargeTime.ToFloat()),
                            IsLocalPerson(k) ? 1f : 0.6f, Pan(V.Of(s.Players[k].Pos)));

            // charging a shot hums while the game is actually running (not paused, not waiting for other players)
            // (with the puck, or one of More Pucks' extra ones; the strongest charge if several are charging)
            var c = -1;
            for (var k = 0; k < n; k++)
                if (s.Players[k].Charge > Fix.Zero && Simulation.HoldsAPuck(s, k) && (c < 0 || s.Players[k].Charge > s.Players[c].Charge)) c = k;
            if (c >= 0 && !s.Paused && Clock.Now - _heardMovingAt < 0.15f)
                Sound.Charge(s.Players[c].Charge.ToFloat(), IsLocalPerson(c) ? 1f : 0.6f, Pan(V.Of(s.Players[c].Pos)));

            _heardTick = s.Tick;
            _heardPhase = s.Phase;
            _heardKnocks = s.PuckKnocks;
            // hits: the highest heard stays (online, a corrected guess can dip the count back, then the same hit comes again)
            var keepHits = !jump && _heardHits.Count == s.Players.Length ? _heardHits.ToArray() : null;
            _heardHits.Clear(); _heardShots.Clear(); _heardDashes.Clear(); _heardSwaps.Clear(); _heardGuns.Clear();
            foreach (var p in s.Players)
            {
                _heardHits.Add(keepHits != null ? Mathf.Max(keepHits[_heardHits.Count], p.Hits) : p.Hits); _heardShots.Add(p.ShotsFired); _heardDashes.Add(p.DashCharge.ToFloat());
                _heardSwaps.Add(p.Swaps); _heardGuns.Add(p.GunCooldown.ToFloat());
            }
        }

        /// <summary>Draw the moment <paramref name="t"/> of the way from <paramref name="a"/> to <paramref name="b"/>.</summary>
        /// <summary>Which teams have a person on this PC (to decide who can see an invisible player).</summary>
        private void LocalTeams(out bool orange, out bool blue)
        {
            orange = blue = false;
            if (_mode == Mode.Online && _session != null)
            {
                foreach (var seat in _session.Seats) if (!seat.Bot && seat.Peer == _session.MyPeer) { if (seat.Team == 0) orange = true; else blue = true; }
                return;
            }
            if (_mode != Mode.Match) return;
            foreach (var sl in _local.Slots) if (!sl.Demo) { if (sl.Team == 0) orange = true; else blue = true; }
        }

        /// <summary>Someone on team <paramref name="team"/> plays at this PC (their screen shows team-only things).</summary>
        private bool TeamHere(int team)
        {
            bool orange, blue;
            LocalTeams(out orange, out blue);
            return team == 0 ? orange : blue;
        }

        /// <summary>Card effects for one player: invisibility, slowed / boosted, cooldown bars, shockwave and Team Play bursts.</summary>
        private bool CardEffects(int i, PlayerState p, Vector2 pos)
        {
            bool orange, blue;
            LocalTeams(out orange, out blue);
            var invisible = p.InvisibleTime > Fix.Zero;
            var teammateHere = p.Team == 0 ? orange : blue;
            var opponentHere = p.Team == 0 ? blue : orange;
            // hidden from a screen with only opponents on it; an outline for a teammate (or nobody, like the menu).
            // Replays always show the outline so everyone can follow who was invisible.
            var hidden = invisible && opponentHere && !teammateHere && !_hud.Replay;
            var faint = invisible && !hidden;
            var gunFull = _sim.T.GunCooldown.ToFloat() + (p.Bot || Simulation.DriverOf(_state, i) < 0 ? _sim.T.GunBotExtra.ToFloat() : 0f);
            _cooldowns[0] = p.Stats.PuckGun > 0 ? 1f - p.GunCooldown.ToFloat() / Mathf.Max(0.01f, gunFull)
                : p.Stats.PortalGun > 0 ? 1f - p.PortalCooldown.ToFloat() / Mathf.Max(0.01f, _sim.T.PortalCooldown.ToFloat())
                : p.Stats.SlotMachine > 0 ? SlotBar(p)
                : -1f;
            _cooldowns[1] = p.Stats.Invisibility > 0 ? (invisible ? 0f : 1f - p.InvisCooldown.ToFloat() / _sim.T.InvisCooldown.ToFloat())
                : p.Stats.Counter > 0 ? (p.CounterTime > Fix.Zero ? 0f : 1f - p.CounterCooldown.ToFloat() / Mathf.Max(0.01f, _sim.DashRecharge(p).ToFloat()))
                : -1f;
            _cooldowns[2] = p.Stats.Shockwave > 0 ? (p.ShockHold > Fix.Zero ? p.ShockHold.ToFloat() / Mathf.Max(0.01f, _sim.T.ShockChargeTime.ToFloat()) : 1f)
                : p.Stats.Swap > 0 ? 1f // Swap has no cooldown — always ready
                : -1f;
            _players[i].Status(hidden, faint, p.SlowTime > Fix.Zero, p.FastTime > Fix.Zero || (p.SlotPrizeTime > Fix.Zero && p.SlotPrize == CardLibrary.SlotSpeed), _cooldowns,
                // (a teammate thrown with Friendly Fire counts as checking too, but gets no dash streaks or bow shock)
                p.Stun > Fix.Zero, p.TossTime > Fix.Zero ? 0f : p.DashTime.ToFloat() / Mathf.Max(0.01f, _sim.T.DashHitTime.ToFloat()), p.HitLag > Fix.Zero,
                _state != null && _state.Carrier == i, V.Of(p.DashDir));

            // Thruster: a flame behind anyone a thruster is strapped on
            _thrusters.Show(i, _players[i], p.ThrustTime > Fix.Zero && !hidden,
                V.Of(Simulation.ThrustWorld(p, _sim.T.ThrustTurns)), _sim.RadiusOf(p).ToFloat(), p.Thrusts, pos);

            // Shockwave being held: a faint ring showing how big it'll be
            _players[i].ShockCharge(p.ShockHold > Fix.Zero && !hidden ? _sim.ShockRadius(p.ShockHold).ToFloat() : 0f);
            while (_seenShocks.Count <= i) { _seenShocks.Add(-1); _seenRefreshes.Add(-1); _seenSwaps.Add(-1); }
            if (_seenShocks[i] >= 0 && p.Shocks > _seenShocks[i])
            {
                // the blast: bigger waves boom deeper and louder
                var big = Mathf.Clamp01(p.ShockRadius.ToFloat() / Mathf.Max(0.01f, _sim.T.ShockMax.ToFloat()));
                Sound.Play(Sfx.ShockBlast, Mathf.Lerp(0.45f, 0.95f, big), Mathf.Lerp(1.25f, 0.85f, big), Pan(pos));
            }
            if (_seenShocks[i] >= 0 && p.Shocks > _seenShocks[i] && Settings.HitEffects)
            {
                // thin expanding ring stuck to the caster, sized to the real hit radius; Experimental FX: in blue, with the
                // Cartoon FX "Impact Glowing (Blue)" burst (its flare cut to a third) sized to the radius too
                var reach = p.ShockRadius.ToFloat();
                if (Settings.ExperimentalFx)
                {
                    _effects.Particles("ShockwaveBlue", pos, ShockFxSize(reach), _players[i].Root.transform);
                    _effects.Shockwave(_players[i].Root.transform, reach, new Color(0.45f, 0.78f, 1f), 0.35f);
                }
                else _effects.Shockwave(_players[i].Root.transform, reach, new Color(1f, 0.25f, 0.22f), 0.35f);
                _shake = Mathf.Max(_shake, 0.22f);
            }
            if (_seenSwaps[i] >= 0 && p.Swaps > _seenSwaps[i] && Settings.HitEffects)
            {
                // in the team's colour (a Double Agent's disguise shows the team they look like)
                var shownTeam = p.Team;
                if (p.Disguised && _state != null && p.DisguiseAs >= 0 && p.DisguiseAs < _state.Players.Length && !SeesThroughDisguise(_state, i))
                    shownTeam = _state.Players[p.DisguiseAs].Team;
                _effects.SwapBurst(V.Of(p.SwapFrom), V.Of(p.SwapTo), Palette.TeamColour(shownTeam)); // (no screen shake: it's your own move, often)
            }
            if (_seenRefreshes[i] >= 0 && p.Refreshes > _seenRefreshes[i])
                _effects.Ring(pos, 0.6f, new Color(0.35f, 0.95f, 0.55f), 1.3f, 0.5f);
            // Counter: a flash of light as it starts, a bigger one (and a hit sound) when it turns something back
            while (_seenCounters.Count <= i) { _seenCounters.Add(-1); _seenCounterHits.Add(-1); }
            if (_seenCounters[i] >= 0 && p.Counters > _seenCounters[i] && !hidden)
            {
                _effects.CounterFlash(_players[i].Root.transform, _sim.RadiusOf(p).ToFloat() * 3.2f, false);
                Sound.Play(Sfx.Swap, 0.35f, 1.6f, Pan(pos));
            }
            if (_seenCounterHits[i] >= 0 && p.CounterHits > _seenCounterHits[i])
            {
                _effects.CounterFlash(_players[i].Root.transform, _sim.RadiusOf(p).ToFloat() * 3.2f, true);
                Sound.Play(Sfx.BigHit, 0.9f, 1.25f, Pan(pos));
                _shake = Mathf.Max(_shake, 0.25f);
            }
            // Crit Glasses: "CRIT!", a red burst and a heavy hit; Ukulele: a bolt from whoever the lightning jumped from
            while (_seenCrits.Count <= i) { _seenCrits.Add(-1); _seenZaps.Add(-1); }
            if (_seenCrits[i] >= 0 && p.CritHits > _seenCrits[i])
            {
                var red = new Color(1f, 0.2f, 0.15f);
                _hud.Crits.Add(new Hud.CritPop { World = pos, At = Clock.Now });
                _effects.Sparks(pos, 1f, red, 26);
                _effects.Ring(pos, 1f, red, 1.6f, 0.3f);
                Sound.Play(Sfx.Crit, 1f, 1f, Pan(pos));
                _shake = Mathf.Max(_shake, 0.35f);
            }
            if (_seenZaps[i] >= 0 && p.ZapHits > _seenZaps[i])
            {
                var zapBlue = new Color(0.45f, 0.75f, 1f);
                foreach (var z in _state.Zaps)
                {
                    if (z.To != i || z.From < 0 || z.From >= _players.Count || _players[z.From].Root == null) continue;
                    var at = _players[z.From].Root.transform.localPosition;
                    _effects.ChainBolt(new Vector2(at.x, at.y), pos, zapBlue);
                    break;
                }
                Sound.Play(Sfx.Shoot, 0.5f, 1.9f, Pan(pos));
            }
            _seenCrits[i] = p.CritHits;
            _seenZaps[i] = p.ZapHits;
            // Smash: a tech off the boards flashes and clacks
            while (_seenTechs.Count <= i) _seenTechs.Add(-1);
            if (_seenTechs[i] >= 0 && p.Techs > _seenTechs[i])
            {
                _effects.CounterFlash(_players[i].Root.transform, _sim.RadiusOf(p).ToFloat() * 2.6f, false);
                Sound.Play(Sfx.Hit, 0.7f, 1.7f, Pan(pos));
            }
            _seenTechs[i] = p.Techs;
            _seenCounters[i] = p.Counters;
            _seenCounterHits[i] = p.CounterHits;
            _seenShocks[i] = p.Shocks;
            _seenRefreshes[i] = p.Refreshes;
            _seenSwaps[i] = p.Swaps;
            return hidden;
        }

        private readonly List<int> _steering = new List<int>();

        /// <summary>
        /// Swap trail (a setting, off by default): when someone on this PC swaps to another body (a bot teammate, or back
        /// to their own), a trail flies from the body they left to the one they're on now.
        /// </summary>
        private void SwapTrails(GameState b)
        {
            while (_steering.Count < b.Players.Length) _steering.Add(-1);
            for (var h = 0; h < b.Players.Length; h++)
            {
                var now = b.Players[h].Bot ? -1 : Simulation.Steers(b, h);
                var was = _steering[h];
                _steering[h] = now;
                if (!Settings.SwapTrail || was < 0 || now < 0 || was == now || !IsLocalPerson(now)) continue;
                if (was >= _players.Count || now >= _players.Count || _players[was].Root == null || _players[now].Root == null) continue;
                var from = (Vector2)_players[was].Root.transform.localPosition;
                _effects.SwapTrail(from, _players[now].Root.transform, Palette.Team(b.Players[now].Team));
            }
            if (_steering.Count > b.Players.Length) _steering.RemoveRange(b.Players.Length, _steering.Count - b.Players.Length);
        }

        /// <summary>
        /// Slot Machine's bar under the player: a prize running down while it lasts, filling while a spin goes and during
        /// the wait after a loss, full when it's ready to spin.
        /// </summary>
        private float SlotBar(PlayerState p)
        {
            var T = _sim.T;
            if (p.SlotPrizeTime > Fix.Zero)
            {
                var full = p.SlotPrize == CardLibrary.SlotSpeed ? T.SlotSpeedTime : p.SlotPrize == CardLibrary.SlotGiant ? T.SlotGiantTime
                    : p.SlotPrize == CardLibrary.SlotInvisible ? T.SlotInvisibleTime : T.SlotStrongTime;
                return p.SlotPrizeTime.ToFloat() / Mathf.Max(0.01f, full.ToFloat());
            }
            if (p.SlotSpin > Fix.Zero) return 1f - p.SlotSpin.ToFloat() / Mathf.Max(0.01f, T.SlotSpinTime.ToFloat());
            if (p.SlotWait > Fix.Zero) return 1f - p.SlotWait.ToFloat() / Mathf.Max(0.01f, T.SlotWait.ToFloat());
            return 1f;
        }

        /// <summary>Player <paramref name="i"/>'s symbol: their online seat's, or their slot's on this PC.</summary>
        private int SymbolOf(int i)
        {
            if (_mode == Mode.Replay && _viewer.Replay != null) { var c = ReplayCast(); return c != null && i < c.Symbols.Length ? c.Symbols[i] : i & 7; }
            if (_mode == Mode.Online && _session != null) return i < _session.Seats.Count ? _session.Seats[i].Symbol : i & 7;
            return i < _local.Slots.Count ? _local.Slots[i].Symbol : i & 7;
        }

        /// <summary>Online: the teams' colours are the ones their players picked.</summary>
        private void OnlineColours()
        {
            if (_session == null) return;
            int c0 = -1, c1 = -1;
            foreach (var seat in _session.Seats) { if (seat.Team == 0 && c0 < 0) c0 = seat.Colour; if (seat.Team == 1 && c1 < 0) c1 = seat.Colour; }
            Palette.SetTeams(c0 < 0 ? (c1 == 0 ? 1 : 0) : c0, c1 < 0 ? (c0 == 1 ? 0 : 1) : c1);
        }

        private int _rinkColours = -1;
        /// <summary>Screenshot scenes only: Cannon Ball motes round the puck at this charge (0 = as in the game).</summary>
        private float _shotAbsorb;

        /// <summary>The rink's goals are drawn in team colours: build it again when they change.</summary>
        private void RinkColours()
        {
            if (_rinkColours == Palette.Version || _map == null) return;
            _rinkColours = Palette.Version;
            if (_rink != null) Destroy(_rink.Root);
            _rink = new RinkView(_map, _matchSim.T.WallThickness.ToFloat()); _rinkDrawn = _map;
        }

        /// <summary>The map the rink on screen was drawn from (the loaded one, or its wide-net copy).</summary>
        private MapDef _rinkDrawn;

        /// <summary>Giant Nets (a chaos card): draw the rink again when the nets on screen change size.</summary>
        private void RinkNets(GameState b)
        {
            if (_rink == null || _sim == null || b == null) return;
            var want = _sim.MapFor(b);
            if (_rinkDrawn == null) _rinkDrawn = _map;
            if (want == _rinkDrawn) return;
            Destroy(_rink.Root);
            _rink = new RinkView(want, _sim.T.WallThickness.ToFloat());
            _rinkDrawn = want;
        }

        /// <summary>The name over player <paramref name="i"/>: their online name, yours (then P2, P3...) on this PC, or Bot.</summary>
        private string NameOf(int i)
        {
            // the name goes with the person: over the bot teammate they swapped onto, and "Bot" over their own player meanwhile
            if (_state != null && i >= 0 && i < _state.Players.Length && _state.Phase != Phase.Picking)
            {
                var d = Simulation.DriverOf(_state, i);
                if (d < 0) return BotSeat(i) ? SeatName(i) : "Bot"; // (a bot's own name; a person who swapped off it: "Bot")
                i = d;
            }
            return SeatName(i);
        }

        /// <summary>Is player <paramref name="i"/>'s own seat a bot's (not a person's)?</summary>
        private bool BotSeat(int i)
        {
            if (_mode == Mode.Replay && _viewer.Replay != null)
            {
                var c = ReplayCast();
                var n = c != null && i < c.Names.Length ? c.Names[i] : "Bot";
                return BotNames.Unnamed(n) || System.Array.IndexOf(BotNames.Pool, n) >= 0;
            }
            if (_mode == Mode.Online && _session != null) return i >= _session.Seats.Count || _session.Seats[i].Bot;
            return i < _local.Slots.Count && _local.Slots[i].Demo;
        }

        /// <summary>The name of player <paramref name="i"/>'s own seat.</summary>
        private string SeatName(int i)
        {
            if (_mode == Mode.Replay && _viewer.Replay != null) { var c = ReplayCast(); return c != null && i < c.Names.Length ? c.Names[i] : "Bot"; }
            if (_mode == Mode.Online && _session != null) return i < _session.Seats.Count ? _session.Seats[i].Name : "Bot";
            if (i >= _local.Slots.Count) return "";
            var s = _local.Slots[i];
            if (s.Demo && BotNames.Unnamed(s.Name)) _local.NameBots();
            if (!string.IsNullOrEmpty(s.Name)) return s.Name;
            if (s.Demo) return "Bot";
            for (var k = 0; k < i; k++) if (!_local.Slots[k].Demo) return "P" + (i + 1);
            return Settings.PlayerName;
        }

        /// <summary>
        /// Goals blown up so far in what's shown live (the scored total), and whether the replay on screen has had its
        /// explosion: a frame often covers two ticks or more (120 a second against 60 fps), so the goal is noticed on
        /// the first frame that shows it, not only when that frame's two ticks straddle it.
        /// </summary>
        private int _boomGoals;
        private bool _replayBoomed;

        /// <summary>
        /// How much of a Double Agent's own colour shows (0: all the other team's, 1: their own), from the sim's disguise
        /// clock (blended between the two ticks on screen), so every PC shows the same.
        /// </summary>
        private float DisguiseShown(PlayerState pa, PlayerState pb, float t)
        {
            if (!pb.Disguised) return 1f;
            var time = pa.Disguised ? Mathf.Lerp(pa.DisguiseTime.ToFloat(), pb.DisguiseTime.ToFloat(), t) : pb.DisguiseTime.ToFloat();
            return Mathf.Clamp01((time - _sim.T.DisguiseHold.ToFloat()) / Mathf.Max(0.01f, _sim.T.DisguiseFade.ToFloat()));
        }

        private readonly List<int> _seenLaunches = new List<int>(), _seenRespawns = new List<int>();
        private readonly List<bool> _seenRaging = new List<bool>();
        // knock-out booms waiting for the flight to reach the boards: (when, x, y)
        private readonly List<Vector3> _launchBooms = new List<Vector3>();
        /// <summary>How fast a knocked-out player is shown flying (units a second).</summary>
        private const float LaunchSpeed = 80f;

        /// <summary>
        /// Knock-outs, respawns and rages for player <paramref name="i"/>: the blast and its sound as they go out, the
        /// pillar of light and its sound as they come back, the roar as a rage starts. (Counters in the state: a rewind
        /// that takes one back just catches up, so nothing goes off twice.)
        /// </summary>
        private void KnockOutEffects(int i, PlayerState pa, PlayerState pb, Vector2 pos, float radius, float t)
        {
            while (_seenLaunches.Count <= i) { _seenLaunches.Add(-1); _seenRespawns.Add(-1); _seenRaging.Add(false); }
            if (_seenLaunches[i] >= 0 && pb.Launches > _seenLaunches[i])
            {
                // the blast (and its boom) when the flight leaves the rink
                var delay = (V.Of(pb.OutAt) - V.Of(pb.OutFrom)).magnitude / LaunchSpeed;
                _hud.Blasts.Add(new Hud.Blast { World = V.Of(pb.OutAt), Dir = V.Of(pb.OutDir), Colour = Palette.Team(pb.Team), At = Clock.Now + delay, Seed = i * 7919 + pb.Launches });
                _launchBooms.Add(new Vector3(Clock.Now + delay, pb.OutAt.X.ToFloat(), pb.OutAt.Y.ToFloat()));
                Sound.Play(Sfx.BigHit, 1f, 0.8f, Pan(pos));
            }
            for (var k = _launchBooms.Count - 1; k >= 0; k--)
                if (Clock.Now >= _launchBooms[k].x)
                {
                    Sound.Play(Sfx.Launch, 0.95f, Random.Range(0.97f, 1.03f), Pan(new Vector2(_launchBooms[k].y, _launchBooms[k].z)));
                    _shake = Mathf.Max(_shake, 0.45f);
                    _launchBooms.RemoveAt(k);
                }
            if (_seenRespawns[i] >= 0 && pb.Respawns > _seenRespawns[i])
                Sound.Play(Sfx.Respawn, 0.75f, 1f, Pan(pos));
            var raging = pb.RageTime > Fix.Zero;
            if (raging && !_seenRaging[i] && _seenLaunches[i] >= 0)
            {
                Sound.Play(Sfx.RageUp, 0.3f, Random.Range(0.97f, 1.03f), Pan(pos));
                _shake = Mathf.Max(_shake, 0.3f);
            }
            if (pb.OutTime > Fix.Zero && !pb.Swallowed && IsLocalPerson(i)) _hud.OutCountdown = Mathf.Max(_hud.OutCountdown, pb.OutTime.ToFloat());
            _seenLaunches[i] = pb.Launches;
            _seenRespawns[i] = pb.Respawns;
            _seenRaging[i] = raging;
            // the pillar of light while they come back
            if (pb.RespawnTime > Fix.Zero && pb.OutTime <= Fix.Zero)
            {
                var left = pa.RespawnTime > Fix.Zero ? Mathf.Lerp(pa.RespawnTime.ToFloat(), pb.RespawnTime.ToFloat(), t) : pb.RespawnTime.ToFloat();
                _hud.Pillars.Add(new Hud.Pillar { World = new Vector3(pos.x, pos.y, 0f), Radius = radius, T = 1f - left / _sim.T.RespawnShow.ToFloat(), Colour = Palette.Team(pb.Team) });
            }
        }

        /// <summary>RAGE: how green player <paramref name="p"/> is (in over its first and out over its last third of a second).</summary>
        private float RageShown(PlayerState p)
        {
            if (p.RageTime <= Fix.Zero) return 0f;
            var left = p.RageTime.ToFloat();
            var gone = _sim.T.RageTime.ToFloat() - left;
            return Mathf.Clamp01(Mathf.Min(gone, left) / 0.3f);
        }

        /// <summary>
        /// RAGE: past half full the player twitches, more often the nearer they are (every 1.8 s down to 0.8 s): a quick
        /// shake to the side and a jerk of the head, timed by the match clock so every PC sees it alike. Only the body
        /// moves (<see cref="PlayerView.TwitchOffset"/>): the player's place, aim line, bars and the camera don't.
        /// </summary>
        private void Twitch(GameState b, int i, float t, float radius, Vector2 facing, out Vector2 offset, out float turnDeg)
        {
            offset = Vector2.zero; turnDeg = 0f;
            var p = b.Players[i];
            if (p.Stats.Rage <= 0 || p.RageTime > Fix.Zero || p.RageNeed <= 0) return;
            var full = Mathf.Clamp01(p.RageFill.ToFloat() / Mathf.Max(0.01f, _sim.RageFull(p).ToFloat()));
            if (full < 0.5f) return;
            var near = Mathf.Clamp01((full - 0.5f) / 0.4f);
            var interval = Mathf.Lerp(1.8f, 0.8f, near);
            var now = (b.Tick + t) / _sim.T.TicksPerSecond + i * 0.37f;
            var phase = now % interval;
            const float length = 0.22f;
            if (phase > length) return;
            var k = phase / length;
            var shake = Mathf.Sin(k * Mathf.PI * 6f) * (1f - k);
            var side = facing.sqrMagnitude > 0.0001f ? new Vector2(-facing.y, facing.x).normalized : Vector2.up;
            offset = side * shake * radius * Mathf.Lerp(0.14f, 0.24f, near);
            turnDeg = shake * 12f;
        }

        private void Show(GameState a, GameState b, float t, bool replay = false)
        {
            if (_rink != null && _sim != null) _rink.Spin(a.Tick + (b.Tick - a.Tick) * (double)t, _sim.T.TicksPerSecond);
            _hud.Tags.Clear();
            _hud.Rages.Clear();
            _lasers.Begin();
            _hud.Pillars.Clear();
            _hud.OutCountdown = 0f;
            _hud.Under.Clear();
            _hud.Cam = _cam;
            while (_players.Count > b.Players.Length) { Destroy(_players[_players.Count - 1].Root); _players.RemoveAt(_players.Count - 1); }
            for (var i = 0; i < b.Players.Length; i++)
            {
                var pb = b.Players[i];
                var pa = i < a.Players.Length ? a.Players[i] : pb;
                var radius = _sim.RadiusOf(pb).ToFloat();
                var symbol = SymbolOf(i);
                var key = "Player" + pb.Team + "_" + Mathf.RoundToInt(radius * 1000f) + "_" + symbol + "_" + Palette.Version;
                if (i >= _players.Count || _players[i].Root.name != key)
                {
                    // new player, or their size, symbol or team colour changed: build them again
                    var view = new PlayerView(pb.Team, radius, _entities, symbol);
                    view.Root.name = key;
                    if (i < _players.Count) { Destroy(_players[i].Root); _players[i] = view; }
                    else _players.Add(view);
                }
                var pos = (V.Of(pb.Pos) - V.Of(pa.Pos)).sqrMagnitude > 4f ? V.Of(pb.Pos) : Vector2.Lerp(V.Of(pa.Pos), V.Of(pb.Pos), t);
                var facing = Vector2.Lerp(V.Of(pa.Facing), V.Of(pb.Facing), t);
                Vector2 twitchBy; float twitchTurn;
                Twitch(b, i, t, radius, facing, out twitchBy, out twitchTurn);
                _players[i].TwitchOffset = twitchBy;
                _players[i].TwitchTurn = twitchTurn;
                // knocked out: flying from where they were hit, out through the boards, then gone until the respawn
                var outNow = pb.OutTime > Fix.Zero;
                var flown = outNow ? (_sim.T.RespawnTime - pb.OutTime).ToFloat() * LaunchSpeed : 0f;
                var flight = outNow ? (V.Of(pb.OutAt) - V.Of(pb.OutFrom)).magnitude + 4f : 0f;
                if (outNow) pos = V.Of(pb.OutFrom) + V.Of(pb.OutDir) * flown;
                if (outNow && pb.Swallowed) flight = 0f; // swallowed by a Black Hole: just gone
                _players[i].Out = outNow;
                if (_players[i].Root.activeSelf != (!outNow || flown < flight)) _players[i].Root.SetActive(!outNow || flown < flight);
                KnockOutEffects(i, pa, pb, pos, radius, t);
                var full = Simulation.MaxDashes(pb).ToFloat();
                Vector2 hitAt;
                var hit = _players[i].Show(pos, facing, pb.DashCharge.ToFloat(), Mathf.RoundToInt(full), pb.Charge.ToFloat(), pb.Hits, pb.HitPower.ToFloat(), V.Of(pb.HitDir), out hitAt);
                // their own colours (Profile > Edit character > Colors): body on this team, and the symbol
                var colours = ColoursOf(i);
                _players[i].Paint(Cosmetics.Body(colours, pb.Team), Cosmetics.Accent(colours));
                _players[i].Look(Cosmetics.BodyOf(colours));
                _players[i].Wedge(Cosmetics.WedgeOf(colours));
                // online lag: dimmed with a black line through them while their controls aren't arriving (eased in and out)
                _players[i].Lag = Mathf.MoveTowards(_players[i].Lag, pb.Lagging ? 1f : 0f, Clock.Dt * 6f);
                // a Double Agent keeps their own colours for their own team (unless someone on the other team shares the screen);
                // to the rest they wear the look of the opponent whose name they borrow, shifting back to their own
                var maskAs = pb.Disguised && pb.DisguiseAs >= 0 && pb.DisguiseAs < b.Players.Length && !SeesThroughDisguise(b, i) ? pb.DisguiseAs : -1;
                if (maskAs >= 0)
                {
                    var theirs = ColoursOf(maskAs);
                    _players[i].Mask(Cosmetics.Body(theirs, b.Players[maskAs].Team), Cosmetics.Accent(theirs), Cosmetics.BodyOf(theirs), Cosmetics.WedgeOf(theirs));
                }
                else _players[i].Unmask();
                _players[i].Disguise(SeesThroughDisguise(b, i) ? 1f : DisguiseShown(pa, pb, t), RageShown(pb), pb.CounterTime > Fix.Zero ? 1f : 0f);
                _players[i].Glow(Settings.PlayerGlow && IsLocalPerson(i));
                // RAGE: the meter, for the person holding the card only
                if (pb.Stats.Rage > 0 && IsLocalPerson(i))
                    _hud.Rages.Add(new Hud.RageBar
                    {
                        World = new Vector3(pos.x, pos.y - radius - 0.32f, 0f),
                        Raging = pb.RageTime > Fix.Zero ? pb.RageTime.ToFloat() / _sim.T.RageTime.ToFloat() : 0f,
                        Cooling = pb.RageCooldown > Fix.Zero ? pb.RageCooldown.ToFloat() / _sim.T.RageCooldown.ToFloat() : 0f,
                    });
                var look = StyleOf(i);
                _players[i].DashColour = Cosmetics.DashTint(Cosmetics.Dash(look), Palette.Team(pb.Team));
                var hiddenNow = CardEffects(i, pb, pos);
                // Laser Sights: charging a shot with the puck, a laser along where it would go, seen by their own team
                // only (a screen with one of them on it; replays show it to everyone)
                if (pb.Stats.LaserSight > 0 && Simulation.HoldsAPuck(b, i) && pb.Charge > Fix.Zero && !hiddenNow && !outNow && b.Phase == Phase.Play && (replay || TeamHere(pb.Team)))
                {
                    _sim.LaserPath(b, i, _laserPath);
                    _lasers.Show(i, _laserPath);
                }
                if (!hiddenNow && !outNow)
                {
                    if (i >= _dashAcc.Length) System.Array.Resize(ref _dashAcc, i + 8);
                    // (none for a teammate thrown with Friendly Fire: their DashTime is the throw's, not a dash)
                    var dashing = pb.TossTime > Fix.Zero ? 0f : Mathf.Clamp01(pb.DashTime.ToFloat() / Mathf.Max(0.01f, _sim.T.DashHitTime.ToFloat()));
                    _styleFx.DashTrail(Cosmetics.Dash(look), pos, V.Of(pb.DashDir), radius, dashing, Palette.Team(pb.Team), ref _dashAcc[i]);
                    // (no sparks off the bow shock any more: the owner didn't like them; BowSparks is kept, unused)
                }
                // Slot Machine: the reels under them while they spin (and a moment after, to see what came up)
                _slots.Show(i, pb, pos, radius, _sim.T.SlotSpinTime.ToFloat(), hiddenNow);
                if (!hiddenNow && !outNow)
                {
                    // Double Agent: under a borrowed name from the other team until the colour has shifted back
                    // (but not to themselves: a person playing here sees their own name, unless someone on the other
                    // team is at this PC too and would see it)
                    var named = pb.Disguised && pb.DisguiseAs >= 0 && pb.DisguiseAs < b.Players.Length && !SeesThroughDisguise(b, i) ? pb.DisguiseAs : i;
                    _hud.Tags.Add(new Hud.Tag { World = new Vector3(pos.x, pos.y + radius + 0.62f, 0f), Name = NameOf(named), Team = pb.Team, Owner = i, Mine = IsLocalPerson(i) });
                    _hud.Under.Add(new Vector4(pos.x, pos.y, radius, i));
                }
                if (hit > 0f)
                {
                    _hitsThisFrame.Add(new Vector3(hitAt.x, hitAt.y, hit));
                    _shake = Mathf.Max(_shake, 0.06f + 0.22f * hit * hit);
                }
            }
            // both players in a hit report it: one effect per contact, as hard as the harder report
            _hitsThisFrame.Sort((p, q) => q.z.CompareTo(p.z));
            foreach (var h in _hitsThisFrame)
            {
                var at = new Vector2(h.x, h.y);
                var near = false;
                foreach (var o in _impactsThisFrame) if ((o - at).sqrMagnitude < 0.6f) near = true;
                // small bumps only squash; sparks for every real hit; lightning only for the big ones (a much heavier checker)
                if (near || h.z < 0.35f || !Settings.HitEffects) continue;
                if (Settings.ExperimentalFx) _effects.Particles("HitA", at, Mathf.Lerp(1f, 1.6f, (h.z - 0.35f) / 0.65f), null, HitHeat(h.z)); // Cartoon FX "Hit A (Red)": bigger, and yellow through to red, the harder the check
                else _effects.Sparks(at, h.z, new Color(1f, 0.85f, 0.4f));
                if (h.z >= 0.75f) _effects.Lightning(at, h.z, new Color(0.85f, 0.08f, 0.1f), new Color(0.16f, 0.02f, 0.03f));
                _impactsThisFrame.Add(at);
            }
            _hitsThisFrame.Clear();
            _impactsThisFrame.Clear();
            _slots.Trim(b.Players.Length);
            if (_seenShocks.Count > b.Players.Length)
            {
                _seenShocks.RemoveRange(b.Players.Length, _seenShocks.Count - b.Players.Length);
                _seenRefreshes.RemoveRange(b.Players.Length, _seenRefreshes.Count - b.Players.Length);
                if (_seenSwaps.Count > b.Players.Length) _seenSwaps.RemoveRange(b.Players.Length, _seenSwaps.Count - b.Players.Length);
                if (_seenTechs.Count > b.Players.Length) _seenTechs.RemoveRange(b.Players.Length, _seenTechs.Count - b.Players.Length);
                if (_seenCounters.Count > b.Players.Length) { _seenCounters.RemoveRange(b.Players.Length, _seenCounters.Count - b.Players.Length); _seenCounterHits.RemoveRange(b.Players.Length, _seenCounterHits.Count - b.Players.Length); }
                if (_seenCrits.Count > b.Players.Length) { _seenCrits.RemoveRange(b.Players.Length, _seenCrits.Count - b.Players.Length); _seenZaps.RemoveRange(b.Players.Length, _seenZaps.Count - b.Players.Length); }
            }
            _shots.Show(b, _sim.T.ShotRadius.ToFloat());
            _pylons.Show(b, _sim.T.PylonRadius.ToFloat());
            _rocks.Dress = _rink != null ? _rink.Dress : null;
            _rocks.Show(b, _sim.T.RockRadius.ToFloat(), SymbolOf, i => Palette.Team(b.Players[i].Team), IsLocalPerson, _sim.T.RockFlash.ToFloat(), _sim.T.PuckRadius.ToFloat());
            _lasers.End();
            _ice.Show(b, _sim.T.IceRadius.ToFloat());
            _stones.Show(b, _sim.T.WallThickness.ToFloat() * 0.5f, _sim.T.StoneLife.ToFloat());
            _portals.Show(b, _sim.Map, _sim.T.PortalLength.ToFloat(), _sim.T.WallThickness.ToFloat() * 0.5f, _sim.T.PortalShotRadius.ToFloat());
            // a puck that just jumped (face-off) shouldn't slide across the rink
            var pa2 = V.Of(a.PuckPos); var pb2 = V.Of(b.PuckPos);
            // a goal: the puck blows up in the net, and stays gone until the next face-off
            var boom = false;
            if (replay)
            {
                if (b.Phase != Phase.Scored) _replayBoomed = false;
                else if (!_replayBoomed) { _replayBoomed = true; boom = true; }
            }
            else
            {
                var goals = b.Score[0] + b.Score[1];
                if (b.Phase != Phase.Scored && goals < _boomGoals) _boomGoals = goals; // a new match (or a score fixed down)
                if (b.Phase == Phase.Scored && goals > _boomGoals) { _boomGoals = goals; boom = true; }
                _replayBoomed = false;
            }
            if (boom)
            {
                // the scorer's own goal explosion (Profile); an own goal gets the usual one
                var boomLook = b.LastGoalBy >= 0 && b.LastGoalBy < b.Players.Length ? Cosmetics.Boom(StyleOf(b.LastGoalBy)) : 0;
                _styleFx.Goal(boomLook, pb2, b.LastScorer >= 0 ? Palette.Team(b.LastScorer) : Color.white);
                _shake = Mathf.Max(_shake, 0.7f);
            }
            _puck.Visible(b.Phase != Phase.Scored);
            RinkNets(b);
            if (_rink != null) _rink.Settle();
            RefreshArena();
            int ghost;
            _drawPlayers = b.Players;
            var puckAt = DrawPuck(_puck, a.MainPuck(), b.MainPuck(), t, true, out ghost);
            // More Pucks: every extra puck drawn just like the puck
            while (_extraPucks.Count < b.ExtraPucks.Length) _extraPucks.Add(new PuckView(_sim.T.PuckRadius.ToFloat(), _entities));
            var extraAt = new Vector2[b.ExtraPucks.Length];
            var extraGhost = new int[b.ExtraPucks.Length];
            for (var k = 0; k < _extraPucks.Count; k++)
            {
                if (k >= b.ExtraPucks.Length) { _extraPucks[k].Visible(false); continue; }
                _extraPucks[k].Visible(true);
                var xb = b.ExtraPucks[k];
                var xa = k < a.ExtraPucks.Length ? a.ExtraPucks[k] : xb;
                extraAt[k] = DrawPuck(_extraPucks[k], xa, xb, t, false, out extraGhost[k]);
            }
            // anything half way through a portal: cut at one, coming out of the other
            var wallHalf = _sim.T.WallThickness.ToFloat() * 0.5f;
            SwapTrails(b);
            _split.Begin();
            for (var i = 0; i < b.Players.Length && i < _players.Count; i++) _split.Show(_players[i].Root, b.Players[i].PortalVia, b, wallHalf);
            _split.Show(_puck.Root, b.PuckPortal, b, wallHalf);
            for (var k = 0; k < b.ExtraPucks.Length && k < _extraPucks.Count; k++) _split.Show(_extraPucks[k].Root, b.ExtraPucks[k].Portal, b, wallHalf);
            for (var k = 0; k < b.Rocks.Length; k++) _split.Show(_rocks.At(k), b.Rocks[k].Carrier < 0 ? b.Rocks[k].PortalVia : 0, b, wallHalf);
            _split.End();
            if (b.Phase != Phase.Scored && ghost != 2) _hud.Under.Add(new Vector4(puckAt.x, puckAt.y, _sim.T.PuckRadius.ToFloat(), -1));
            for (var k = 0; k < extraAt.Length; k++) if (extraGhost[k] != 2) _hud.Under.Add(new Vector4(extraAt[k].x, extraAt[k].y, _sim.T.PuckRadius.ToFloat(), -1));
            if (InMatch) MatchSounds(b); // the bots playing behind the menus are silent
        }
    }

    internal static class Boot
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Start()
        {
            if (Object.FindAnyObjectByType<GameRunner>() != null) return;
#if UNITY_EDITOR
            // in the editor, only the game's own scene starts the game, so other scenes (an asset pack's demo) play on their own
            if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().name != "Rink" && Object.FindAnyObjectByType<ThrusterLab>() == null) return;
#endif
            GamePaths.Unpack(); // Android: the game's files out of the APK first
            var go = new GameObject("UltraPuck");
            TouchControls.Attach(go); // phones and handhelds: on-screen stick and buttons (Settings > Controls)
            go.AddComponent<GameRunner>();
        }
    }
}
