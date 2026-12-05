using System.Collections.Generic;
using UltraPuck.Core;
using UnityEngine;
using UnityEngine.InputSystem;

namespace UltraPuck.Game
{
    /// <summary>
    /// Setting up a match on this PC, one screen after another:
    /// <list type="number">
    /// <item>Join: everyone presses A (or Space) to get a player card. Left / right picks a team colour (the same
    /// colour = the same team), Triangle / Y types a name on an on-screen keyboard, Square / X changes the player's
    /// symbol, LB / RB takes away or adds a bot. Start / Enter carries on.</item>
    /// <item>Rink: pick the map.</item>
    /// <item>Rules: first to so many goals, or a time limit.</item>
    /// </list>
    /// B goes back a screen; on the join screen, B gives up your card and holding it (with no card) leaves.
    /// </summary>
    internal sealed class PlayScreens : MonoBehaviour
    {
        public enum Page { None, Join, Map, Rules, Custom }
        public Page Current { get; private set; }

        public GameRunner Runner;
        public LocalPlayers Local;

        private float _openedAt;
        private string _problem;
        private float _problemAt;
        private int _rulesRow;

        public void Open(Page page)
        {
            if (page != Current) _openedAt = Time.unscaledTime;
            Current = page;
            _problem = null;
            CloseKeyboard(false);
        }

        // ------------------------------------------------------------------ input

        /// <summary>One frame of the screens. Returns false if they're closed.</summary>
        public bool Tick()
        {
            if (_typist != null) { KeyboardTick(); return true; }
            if (Current == Page.None) return false;
            switch (Current)
            {
                case Page.Join: JoinTick(); break;
                case Page.Map: MapTick(); break;
                case Page.Rules: RulesTick(); break;
                case Page.Custom: Runner.TickMaker(); break; // the Custom Rinks screen (the rink maker runs it)
            }
            return true;
        }

        private void JoinTick()
        {
            if (Local.SettingsPressed()) { Sound.Select(); Runner.OpenMatchSettings(); return; }
            Runner.StepLobbyRink(Local.RinkPressed());
            Local.LobbyUpdate();
            if (Local.LeaveLobbyHeld() || TakeBackClick()) { Sound.Back(); Runner.GoMainMenu(); return; }
            if (Local.HumanCount > 0 && Local.StartPressed()) Continue();
        }

        private void Continue()
        {
            {
                if (!Local.AllReady) { Problem("Everyone presses " + (InputMode.Pad ? "A" : "Space") + " when they're ready."); return; }
                var colours = Local.AssignTeams();
                if (colours > 2) Problem("Only two teams: red and blue.");
                else if (colours < 2 && Local.Slots.Count > 1) Problem("Everyone's on the same team: pick another colour, or add a bot with " + (InputMode.Pad ? "RB" : "="));
                else if (Local.Slots.Count < 2) Problem("Add a bot (" + (InputMode.Pad ? "RB" : "=") + ") or another player to play against.");
                else
                {
                    // the rink and how to win are in the match settings now: straight into the match
                    Sound.Select();
                    PlayerPrefs.Save();
                    Open(Page.None);
                    Runner.StartLocalMatch();
                }
            }
        }

        private void MapTick()
        {
            var m = Local.MenuJoined();
            if (m.Back) { Sound.Back(); Open(Page.Join); return; }
            // LB / RB (Q / E): your own rinks, from the rink maker
            if (m.Tab != 0 && GameRunner.RinkMakerOn) { Sound.Select(); Runner.OpenCustomPick(); Open(Page.Custom); return; }
            if (m.X != 0) { Runner.StepRink(m.X); Sound.Step(m.X); _lookSlide = 0f; }
            // up / down: the rink's looks (Classic, Underwater...)
            if (m.Y != 0 && Runner.LookCount() > 1) { Runner.StepLook(-m.Y); Sound.Step(-m.Y); _lookSlide = m.Y; }
            if (m.Confirm || Local.StartPressed()) { Sound.Select(); Open(Page.Rules); }
        }

        private void RulesTick()
        {
            var m = Local.MenuJoined();
            if (m.Back)
            {
                Sound.Back();
                if (Runner.MapIsCustom) { Runner.OpenCustomPick(); Open(Page.Custom); } else Open(Page.Map);
                return;
            }
            if (m.Y != 0) { _rulesRow = (_rulesRow + 2 - m.Y) % 2; Sound.Move(); }
            if (m.X != 0)
            {
                Settings.MatchMode = _rulesRow;
                if (_rulesRow == 0) Settings.GoalsToWin += m.X;
                else Settings.MatchMinutes += m.X;
                Sound.Step(m.X);
            }
            if (m.Confirm || Local.StartPressed())
            {
                Sound.Select();
                Settings.MatchMode = _rulesRow;
                PlayerPrefs.Save();
                Open(Page.None);
                Runner.StartLocalMatch();
            }
        }

        private void Problem(string text) { _problem = text; _problemAt = Time.unscaledTime; Sound.Deny(); }

        // ------------------------------------------------------------------ the name keyboard

        private static readonly string[] Keys = { "1234567890", "QWERTYUIOP", "ASDFGHJKL-", "ZXCVBNM_.!" };
        private const int SpecialRow = 4; // Aa, space, delete, OK
        private LocalPlayers.Slot _typist;
        private string _buffer = "";
        private int _kx, _ky;
        private bool _lower;

        /// <summary>Someone's typing a name on the on-screen keyboard.</summary>
        public bool Typing { get { return _typist != null; } }

        /// <summary>The device a player types their name with: the one that asked (the keyboard types for real).</summary>
        private static InputDevice Typer(LocalPlayers.Slot s) { return s.TypingDevice != null && s.Has(s.TypingDevice) ? s.TypingDevice : s.Device; }

        /// <summary>The name keyboard for a player (also used in the online lobby).</summary>
        public void OpenKeyboard(LocalPlayers.Slot s)
        {
            if (s == null || s.Demo) return;
            CloseKeyboard(false);
            _typist = s;
            s.Typing = true;
            _buffer = s.Name ?? "";
            _kx = 0; _ky = 1;
            _lower = true;
            var kb = Typer(s) as Keyboard;
            if (kb != null) kb.onTextInput += OnText;
        }

        private void CloseKeyboard(bool keep)
        {
            if (_typist == null) return;
            var s = _typist;
            _typist = null;
            s.Typing = false;
            var kb = Typer(s) as Keyboard;
            if (kb != null) kb.onTextInput -= OnText;
            if (!keep) return;
            var name = Settings.Clean(_buffer);
            if (name.Length == 0) return;
            s.Name = name;
            // the first person on this PC: that's you, so it's your name everywhere
            var first = Local.Slots.Find(o => !o.Demo);
            if (first == s) Settings.PlayerName = name;
            PlayerPrefs.Save();
        }

        private void OnText(char c)
        {
            if (_typist == null || char.IsControl(c) || c == '<' || c == '>') return;
            if (_buffer.Length < Settings.MaxNameLength) _buffer += c;
        }

        private void KeyboardTick()
        {
            if (!Local.Slots.Contains(_typist)) { CloseKeyboard(false); return; }
            var kb = Typer(_typist) as Keyboard;
            if (kb != null)
            {
                // a real keyboard: just type
                if (kb.backspaceKey.wasPressedThisFrame && _buffer.Length > 0) _buffer = _buffer.Substring(0, _buffer.Length - 1);
                if (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame) { Sound.Select(); CloseKeyboard(true); }
                else if (kb.escapeKey.wasPressedThisFrame) { Sound.Back(); CloseKeyboard(false); }
                return;
            }
            var slot = Local.Slots.IndexOf(_typist);
            var m = Local.MenuFor(slot);
            var g = Typer(_typist) as Gamepad;
            if (m.X != 0) _kx = (_kx + m.X + 10) % 10;
            if (m.Y != 0) _ky = (_ky - m.Y + SpecialRow + 1) % (SpecialRow + 1);
            if (m.X != 0 || m.Y != 0) Sound.Move();
            if (g != null && g.startButton.wasPressedThisFrame) { Sound.Select(); CloseKeyboard(true); return; }
            if (g != null && g.buttonNorth.wasPressedThisFrame) { _lower = !_lower; Sound.Move(); return; }
            if (m.Back)
            {
                // B: rub out a letter; with nothing left, put the keyboard away
                Sound.Back();
                if (_buffer.Length > 0) _buffer = _buffer.Substring(0, _buffer.Length - 1);
                else CloseKeyboard(false);
                return;
            }
            if (m.Confirm) Press(_kx, _ky);
        }

        private void Press(int x, int y)
        {
            if (y < SpecialRow)
            {
                var ch = Keys[y][x];
                if (_lower && char.IsLetter(ch)) ch = char.ToLowerInvariant(ch);
                if (_buffer.Length < Settings.MaxNameLength) { _buffer += ch; Sound.Step(1); }
                else Sound.Deny();
                return;
            }
            // the bottom row: Aa (0-1), space (2-6), delete (7-8), OK (9)
            if (x <= 1) { _lower = !_lower; Sound.Move(); }
            else if (x <= 6) { if (_buffer.Length > 0 && _buffer.Length < Settings.MaxNameLength) { _buffer += ' '; Sound.Step(1); } }
            else if (x <= 8) { if (_buffer.Length > 0) { _buffer = _buffer.Substring(0, _buffer.Length - 1); Sound.Back(); } }
            else { Sound.Select(); CloseKeyboard(true); }
        }

        // ------------------------------------------------------------------ drawing

        private void OnGUI()
        {
            if ((Current == Page.None && _typist == null) || CardScreen.GridUp) return;
            GUI.depth = 3;
            Ui.Begin();
            if (Current == Page.None) { DrawKeyboard(Ui.W, Ui.H); return; }
            float w = Ui.W, h = Ui.H;
            var appear = Ui.EaseOut((Time.unscaledTime - _openedAt) / 0.3f);
            switch (Current)
            {
                case Page.Join: Ui.Flat = true; Glyphs.Backed = true; try { DrawJoin(w, h, appear); } finally { Ui.Flat = false; Glyphs.Backed = false; } break;
                case Page.Map: DrawMap(w, h, appear); break;
                case Page.Rules: DrawRules(w, h, appear); break;
                // Page.Custom: drawn by the rink maker
            }
            if (!string.IsNullOrEmpty(_problem) && Time.unscaledTime - _problemAt < 4f)
            {
                var a = Mathf.Clamp01(4f - (Time.unscaledTime - _problemAt));
                Ui.Box(new Rect(w / 2 - 330, 150, 660, 46), new Color(0.6f, 0.15f, 0.15f, 0.92f * a), 12f);
                Ui.Label(new Rect(w / 2 - 330, 150, 660, 46), _problem, Ui.Font(17, true, TextAnchor.MiddleCenter), new Color(1f, 1f, 1f, a));
            }
            if (_typist != null) DrawKeyboard(w, h);
        }

        public static void Title(float w, string title, string sub, float appear)
        {
            Ui.Label(new Rect(0, 26 - (1f - appear) * 20f, w, 60), title, Ui.Font(44, true, TextAnchor.MiddleCenter), new Color(1f, 1f, 1f, appear));
            if (sub != null) Ui.Label(new Rect(0, 82, w, 30), sub, Ui.Font(17, false, TextAnchor.MiddleCenter), new Color(1f, 1f, 1f, 0.6f * appear));
        }

        // the join screen on this PC: the two teams either side of the rink, like the online lobby
        private void DrawJoin(float w, float h, float appear)
        {
            Ui.Box(new Rect(0, 0, w, h), Palette.Background, 0f); // a plain backdrop: the rink moving behind is too busy here
            VersusBackdrop(w, h, appear);
            Title(w, "LOCAL MATCH", "Up to " + LocalPlayers.MaxPlayers + " players, red against blue", appear);
            BackHint(Local.NobodyLeaving, appear, !Runner.MenusOpen);

            var tiles = new List<Tile>();
            var person = 0;
            var bot = 0;
            for (var i = 0; i < Local.Slots.Count; i++)
            {
                var s = Local.Slots[i];
                var tag = s.Demo ? "Bot" : "P" + (++person); // (no controller name: it doesn't matter which is whose)
                tiles.Add(new Tile
                {
                    Team = (s.Colour & 7) == 1 ? 1 : 0, Symbol = s.Symbol, Name = string.IsNullOrEmpty(s.Name) ? (s.Demo ? "Bot" : "P" + person) : s.Name,
                    Tag = tag, Mine = !s.Demo, Ready = s.Demo || s.Ready, Bot = s.Demo, Device = s.Device, BotIndex = s.Demo ? bot++ : -1, Place = s.Demo ? s.Place : 0,
                });
            }
            var live = !Runner.MenusOpen;
            var click = TeamsView(w, 150f, h - 128f, tiles, Local.Slots.Count < LocalPlayers.MaxPlayers, appear,
                Local.FirstReady && Local.Bots != null, live && Local.Bots != null, c => LobbyCentre(c, Runner, tiles, appear));
            BotClicks(Local, click);

            var fy = h - 100f;
            var ready = Local.AllReady;
            if (Chip(new Rect(w / 2f - 290f, fy, 280f, 46f), "{settings} Settings", true, false, live)) { Sound.Select(); Runner.OpenMatchSettings(); }
            if (Chip(new Rect(w / 2f + 10f, fy, 280f, 46f), ready ? "{start} Start match" : Local.HumanCount == 0 ? "Press {join} to join" : "Press {join} when ready", ready, true, live) && ready) Continue();
        }

        /// <summary>
        /// Top left of the players screens: "Hold B to go back", with how far the hold has got. Clicking it goes back
        /// too (<paramref name="live"/>: not while a menu is open over the screen); read with <see cref="TakeBackClick"/>.
        /// </summary>
        public static void BackHint(float leaving, float appear, bool live)
        {
            if (HintButton(new Rect(28f, 22f, 420f, 30f), "Hold {back} to go back", 17, appear, TextAnchor.MiddleLeft, live)) _backClicked = true;
            leaving = Mathf.Max(leaving, Hud.ShotLeaving);
            if (leaving <= 0.02f) return;
            var bar = new Rect(28f, 56f, 220f, 6f);
            Ui.Box(bar, new Color(1f, 1f, 1f, 0.15f), 3f);
            Ui.Box(new Rect(bar.x, bar.y, bar.width * Mathf.Clamp01(leaving), bar.height), new Color(0.9f, 0.3f, 0.3f, 0.9f), 3f);
        }

        private static bool _backClicked;

        /// <summary>The back hint was clicked since the last call (the players screen's update leaves then).</summary>
        public static bool TakeBackClick() { var b = _backClicked; _backClicked = false; return b; }

        /// <summary>
        /// A button hint (like "{invite} Invite friends") that can be clicked: brighter under the mouse. Returns true
        /// when it's clicked (and <paramref name="live"/>).
        /// </summary>
        public static bool HintButton(Rect r, string text, int size, float appear, TextAnchor align, bool live)
        {
            var tw = Glyphs.Width(text, size) + 16f;
            var x = align == TextAnchor.MiddleLeft ? r.x - 8f : align == TextAnchor.MiddleRight ? r.xMax - tw + 8f : r.center.x - tw / 2f;
            var hit = new Rect(x, r.y - 4f, tw, r.height + 8f);
            var over = live && hit.Contains(Ui.Mouse);
            if (over) Ui.Box(hit, new Color(1f, 1f, 1f, 0.12f * appear), 10f);
            Glyphs.Hint(r, text, size, new Color(1f, 1f, 1f, (over ? 1f : 0.7f) * appear), align);
            return over && Ui.TakeClick();
        }

        /// <summary>What the mouse did on the players screen: a left click on an empty place adds a bot there, a right click on a bot removes it.</summary>
        public static void BotClicks(LocalPlayers local, LobbyClick click)
        {
            var bots = local.Bots;
            if (bots == null) return;
            if (click.AddTo >= 0) { if (bots.AddTo(click.AddTo, click.AddAt)) Sound.Select(); else Sound.Deny(); }
            if (click.RemoveBot >= 0 && click.RemoveBot < bots.Count) { bots.Remove(click.RemoveBot); Sound.Back(); }
        }

        /// <summary>
        /// The middle of the players screen: a picture of the rink with everyone's starting spot, then the rink's
        /// name and how the match is won.
        /// </summary>
        public static void LobbyCentre(Rect c, GameRunner runner, List<Tile> tiles, float appear)
        {
            var pic = new Rect(c.x, c.y + 4f, c.width, c.width * 9f / 16f);
            // left click: the next rink, right click: the one before (whoever picks the rink)
            var pick = runner.CanPickLobbyRink && !runner.MenusOpen && pic.Contains(Ui.Mouse);
            if (pick && Ui.TakeClick()) runner.StepLobbyRink(1);
            else if (pick && TakeRightClick()) runner.StepLobbyRink(-1);
            // a triangle either side of the picture (like the value steppers): click for the rink before / after
            if (runner.CanPickLobbyRink)
            {
                const float scale = 1.6f;
                float aw = Ui.ArrowW * scale, ah = Ui.ArrowH * scale, gapA = 10f; // (from the picture's white frame, 4 out)
                for (var d = -1; d <= 1; d += 2)
                {
                    var ar = new Rect(d < 0 ? pic.x - 4f - gapA - aw : pic.xMax + 4f + gapA, pic.center.y - ah / 2f, aw, ah);
                    var hit = new Rect(ar.x - 12f, ar.y - 16f, ar.width + 24f, ar.height + 32f);
                    var over = !runner.MenusOpen && hit.Contains(Ui.Mouse);
                    if (over && Ui.TakeClick()) runner.StepLobbyRink(d);
                    Ui.Arrow(ar, d, new Color(1f, 1f, 1f, (over ? 1f : 0.8f) * appear));
                }
            }
            Ui.Box(new Rect(pic.x - 4f, pic.y - 4f, pic.width + 8f, pic.height + 8f), new Color(1f, 1f, 1f, (pick ? 1f : 0.85f) * appear), 16f);
            Ui.Box(pic, new Color(0.08f, 0.08f, 0.09f, 1f), 13f);
            var teams = new int[tiles.Count];
            var symbols = new int[tiles.Count];
            for (var i = 0; i < tiles.Count; i++) { teams[i] = tiles[i].Team; symbols[i] = tiles[i].Symbol; }
            runner.DrawLobbyRink(new Rect(pic.x + 8f, pic.y + 8f, pic.width - 16f, pic.height - 16f), teams, symbols, appear);
            Ui.Label(new Rect(c.x - 60f, pic.yMax + 14f, c.width + 120f, 38f), runner.LobbyRinkText() + "   ·   " + runner.LobbyMatchText(), Ui.Font(24, true, TextAnchor.MiddleCenter), new Color(1f, 1f, 1f, appear));
        }

        // ------------------------------------------------------------------ the teams (this PC's join screen and the online lobby)

        /// <summary>One player on the players screen.</summary>
        public struct Tile
        {
            public int Team, Symbol;
            public string Name, Tag;
            /// <summary>Played on this PC (their tile is outlined and shows their buttons).</summary>
            public bool Mine;
            public bool Ready, Bot;
            public InputDevice Device;
            /// <summary>Bots: which bot this is (a right click removes it), else -1.</summary>
            public int BotIndex;
            /// <summary>The place on its side this player was put in (1 = the top one), or 0: the first free place.</summary>
            public int Place;
        }

        /// <summary>What the mouse did to the teams this frame (-1: nothing).</summary>
        public struct LobbyClick
        {
            /// <summary>A bot for this team (0 red, 1 blue), in place <see cref="AddAt"/> on that side (0 = the top).</summary>
            public int AddTo, AddAt, RemoveBot;
        }

        /// <summary>
        /// The players screen's backdrop: red on the left, blue on the right, split by a jagged line down the middle,
        /// with the team names huge and faint behind (drawn first, under the title).
        /// </summary>
        public static void VersusBackdrop(float w, float h, float appear)
        {
            if (Event.current.type == EventType.Repaint)
            {
                Color red = Palette.Darker(Palette.Colours[0], 0.3f), blue = Palette.Darker(Palette.Colours[1], 0.3f);
                red.a = blue.a = 1f;
                Ui.Box(new Rect(0f, 0f, w, h), red, 0f);
                DrawSplit(w, h, blue);
            }
            var faint = new Color(1f, 1f, 1f, 0.07f * appear);
            Ui.Label(new Rect(w * 0.02f, h * 0.06f, w * 0.6f, 230f), Palette.ColourNames[0].ToUpperInvariant(), Ui.Font(210, true, TextAnchor.UpperLeft), faint, false);
            Ui.Label(new Rect(w * 0.38f, h * 0.94f - 230f, w * 0.6f, 230f), Palette.ColourNames[1].ToUpperInvariant(), Ui.Font(210, true, TextAnchor.LowerRight), faint, false);
        }

        // the blue side's outline (fractions of the screen; y down): across the top from 56%, down the right, back along
        // the bottom to 44%, then up the zig-zag
        private static readonly Vector2[] Split =
        {
            new Vector2(0.56f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0.44f, 1f), new Vector2(0.52f, 0.55f), new Vector2(0.47f, 0.5f), // (the kink sits behind the rink picture)
        };

        private static Material _flat;

        /// <summary>
        /// The blue side and the light line along the split, drawn as shapes at the screen's own resolution (sharp at
        /// any size). The line is solid in the middle and fades out at its edges, which also smooths the fill's edge.
        /// </summary>
        private static void DrawSplit(float w, float h, Color blue)
        {
            if (_flat == null)
            {
                var shader = Shader.Find("Sprites/Default");
                if (shader == null) return;
                _flat = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            }
            var m = GUI.matrix;
            var pts = new Vector3[Split.Length];
            for (var i = 0; i < Split.Length; i++) pts[i] = m.MultiplyPoint3x4(new Vector3(Split[i].x * w, Split[i].y * h, 0f));
            GL.PushMatrix();
            _flat.SetPass(0);
            GL.LoadPixelMatrix(0f, Screen.width, Screen.height, 0f);
            // the blue side: a fan from the top right corner, which sees every other corner
            GL.Begin(GL.TRIANGLES);
            GL.Color(blue);
            for (var i = 2; i < pts.Length; i++) { GL.Vertex(pts[1]); GL.Vertex(pts[i]); GL.Vertex(pts[(i + 1) % pts.Length]); }
            GL.End();
            // the line along the zig-zag (bottom, the two kinks, the top)
            var scale = m.m00;
            float core = 1.4f * scale, fade = 2.2f * scale;
            int[] chain = { 3, 4, 5, 0 };
            GL.Begin(GL.QUADS);
            for (var k = 0; k + 1 < chain.Length; k++)
            {
                Vector3 p = pts[chain[k]], q = pts[chain[k + 1]];
                var dir = (q - p).normalized;
                var n = new Vector3(-dir.y, dir.x, 0f);
                // (a little past each end, so the joins at the kinks have no gaps)
                p -= dir * core; q += dir * core;
                for (var side = -1; side <= 1; side += 2)
                {
                    var solid = new Color(1f, 1f, 1f, 0.55f);
                    var clear = new Color(1f, 1f, 1f, 0f);
                    Vector3 a0 = p + n * (side * core), a1 = q + n * (side * core);
                    Vector3 b0 = p + n * (side * (core + fade)), b1 = q + n * (side * (core + fade));
                    GL.Color(solid); GL.Vertex(p); GL.Vertex(q); GL.Vertex(a1); GL.Vertex(a0);
                    GL.Color(solid); GL.Vertex(a0); GL.Vertex(a1); GL.Color(clear); GL.Vertex(b1); GL.Vertex(b0);
                }
            }
            GL.End();
            GL.PopMatrix();
        }

        /// <summary>
        /// The two teams, versus style: each side's players as plates sliding in from its own edge (red left, blue
        /// right), a big VS in the middle and <paramref name="centre"/> (the rink) under it. Under the plates, a plate
        /// saying how to join or (<paramref name="botHint"/>) how to add a bot. <paramref name="mouseBots"/>: a left
        /// click on that plate adds a bot to that team, a right click on a bot removes it (what happened is returned).
        /// </summary>
        public static LobbyClick TeamsView(float w, float top, float bottom, List<Tile> tiles, bool canJoin, float appear, bool botHint, bool mouseBots, System.Action<Rect> centre)
        {
            var click = new LobbyClick { AddTo = -1, AddAt = -1, RemoveBot = -1 };
            var red = new List<Tile>();
            var blue = new List<Tile>();
            foreach (var t in tiles) (t.Team == 1 ? blue : red).Add(t);
            var pw = Mathf.Min(w * 0.36f, 680f);
            TeamPlates(w, top, bottom, pw, 0, red, canJoin, botHint, mouseBots, appear, ref click);
            TeamPlates(w, top, bottom, pw, 1, blue, canJoin, botHint, mouseBots, appear, ref click);
            // VS, then the rink under it
            var mid = top + (bottom - top) * 0.2f;
            Ui.Label(new Rect(w / 2f - 200f, mid - 80f, 400f, 160f), "VS", Ui.Font(120, true, TextAnchor.MiddleCenter), new Color(1f, 1f, 1f, appear));
            var cw = Mathf.Clamp(w * 0.21f, 260f, 440f);
            if (centre != null) centre(new Rect(w / 2f - cw / 2f, mid + 96f, cw, bottom - mid - 96f));
            return click;
        }

        /// <summary>A box leaning like the split down the middle (its top further right than its bottom).</summary>
        private static void Leaning(Rect r, Color c, float radius)
        {
            if (Event.current.type != EventType.Repaint) return;
            var m = GUI.matrix;
            var shear = Matrix4x4.identity;
            shear.m01 = -Lean;
            GUI.matrix = m * Matrix4x4.Translate(new Vector3(r.center.x, r.center.y, 0f)) * shear * Matrix4x4.Translate(new Vector3(-r.center.x, -r.center.y, 0f));
            Ui.Box(r, c, radius);
            GUI.matrix = m;
        }

        private const float Lean = 0.27f;

        private static void TeamPlates(float w, float top, float bottom, float pw, int team, List<Tile> tiles, bool canJoin, bool botHint, bool mouseBots, float appear, ref LobbyClick click)
        {
            var left = team == 0;
            var colour = Palette.Colours[team];
            // the team's name and count over its plates, at its own edge
            var head = new Rect(left ? 40f : w - 40f - pw, top, pw, 34f);
            Ui.Label(head, Palette.ColourNames[team].ToUpperInvariant() + "   ·   " + (tiles.Count == 1 ? "1 player" : tiles.Count + " players"),
                Ui.Font(20, true, left ? TextAnchor.MiddleLeft : TextAnchor.MiddleRight), new Color(1f, 1f, 1f, 0.85f * appear));
            var rows = Mathf.Max(SlotsPerSide, tiles.Count);
            const float gap = 16f;
            var area = top + 50f;
            var ph = Mathf.Min(86f, (bottom - area - gap * (rows - 1)) / rows);
            var slide = (1f - appear) * pw;
            var mouse = Ui.Mouse;
            // who goes where: anyone put in a place (a bot added by clicking that place) keeps it, the rest fill the
            // free places from the top
            var at = new int[rows];
            for (var i = 0; i < rows; i++) at[i] = -1;
            for (var k = 0; k < tiles.Count; k++)
            {
                var p = tiles[k].Place - 1;
                if (p >= 0 && p < rows && at[p] < 0) at[p] = k;
            }
            for (var k = 0; k < tiles.Count; k++)
            {
                if (System.Array.IndexOf(at, k) >= 0) continue;
                for (var i = 0; i < rows; i++) if (at[i] < 0) { at[i] = k; break; }
            }
            var firstOpen = System.Array.IndexOf(at, -1);
            for (var i = 0; i < rows; i++)
            {
                // from beyond the screen's edge to pw in (sliding in as the screen opens)
                var y = area + i * (ph + gap);
                var r = left ? new Rect(-60f - slide, y, pw + 60f, ph) : new Rect(w - pw + slide, y, pw + 60f, ph);
                if (at[i] >= 0)
                {
                    var t = tiles[at[i]];
                    Plate(r, team, t, left);
                    if (mouseBots && t.Bot && r.Contains(mouse) && TakeRightClick()) click.RemoveBot = t.BotIndex;
                    continue;
                }
                // an open place: the first says how to join (or add a bot); the mouse adds a bot to any
                var hover = mouseBots && r.Contains(mouse);
                Leaning(new Rect(r.x - 2f, r.y - 2f, r.width + 4f, r.height + 4f), new Color(1f, 1f, 1f, hover ? 0.4f : 0.16f), 10f);
                Leaning(r, Palette.Darker(colour, 0.22f), 9f);
                if (hover && Ui.TakeClick()) { click.AddTo = team; click.AddAt = i; }
                var inner = left ? new Rect(r.x + 90f, r.y, r.width - 150f, r.height) : new Rect(r.x + 60f, r.y, r.width - 150f, r.height);
                var anchor = left ? TextAnchor.MiddleLeft : TextAnchor.MiddleRight;
                if (i == firstOpen && (botHint || canJoin))
                {
                    var text = botHint ? (InputMode.Pad ? "Press {addbot} to add a bot" : "Click to add a bot") : "Press {join} to join";
                    Glyphs.Hint(inner, text, 19, new Color(1f, 1f, 1f, Pulse(team)), anchor);
                }
                else if (hover) Glyphs.Hint(inner, "Click to add a bot", 19, new Color(1f, 1f, 1f, 0.7f), anchor);
                else Ui.Label(inner, "Open", Ui.Font(18, false, anchor), new Color(1f, 1f, 1f, 0.25f));
            }
        }

        private static readonly Color ReadyGreen = new Color(0.4f, 0.88f, 0.45f);

        /// <summary>How many places each side shows, filled or not (so it's clear how many can join).</summary>
        private const int SlotsPerSide = 4;

        /// <summary>The fade in and out of a prompt waiting for a press ("Press A to join", "A Ready").</summary>
        private static float Pulse(int seed) { return 0.5f + 0.35f * (0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 3f + seed)); }

        private static readonly Dictionary<int, GUIStyle> _readyStyles = new Dictionary<int, GUIStyle>();

        /// <summary>READY: bold and italic (its own style, so the shared one isn't changed).</summary>
        private static GUIStyle ReadyStyle(int size, TextAnchor align)
        {
            var key = size * 16 + (int)align;
            GUIStyle st;
            if (!_readyStyles.TryGetValue(key, out st)) { st = new GUIStyle(Ui.Font(size, true, align)) { fontStyle = FontStyle.BoldAndItalic }; _readyStyles[key] = st; }
            return st;
        }

        /// <summary>A player's plate: their puck, name and tag at the outside edge, READY (or what to press) towards the middle.</summary>
        private static void Plate(Rect r, int team, Tile t, bool left)
        {
            var colour = Palette.Colours[team];
            // the frame: green when ready, white for your own player
            if (t.Ready) Leaning(new Rect(r.x - 4f, r.y - 4f, r.width + 8f, r.height + 8f), ReadyGreen, 12f);
            else if (t.Mine) Leaning(new Rect(r.x - 3f, r.y - 3f, r.width + 6f, r.height + 6f), new Color(1f, 1f, 1f, 0.9f), 11f);
            Leaning(r, t.Mine ? colour : Palette.Darker(colour, 0.8f), 9f);
            var d = r.height - 18f;
            // the visible part of the plate starts at the screen's edge (the plate runs past it)
            var inX = left ? r.x + 60f : r.xMax - 60f;
            var disc = left ? new Rect(inX + 22f, r.y + 9f, d, d) : new Rect(inX - 22f - d, r.y + 9f, d, d);
            Ui.Disc(new Rect(disc.x - 3f, disc.y - 3f, d + 6f, d + 6f), Color.white);
            Ui.Disc(disc, Palette.Darker(colour, 0.75f));
            Ui.Symbol(new Rect(disc.x + d * 0.2f, disc.y + d * 0.2f, d * 0.6f, d * 0.6f), t.Symbol, Color.white);
            var side = t.Mine && !t.Ready ? 270f : 170f; // (room for "Press A to ready up")
            var textW = r.width - 60f - (22f + d + 16f) - side - 50f;
            var nameR = left ? new Rect(disc.xMax + 16f, r.y + 4f, textW, r.height * 0.58f) : new Rect(disc.x - 16f - textW, r.y + 4f, textW, r.height * 0.58f);
            var tagR = new Rect(nameR.x, r.y + r.height * 0.52f, textW, r.height * 0.42f);
            var align = left ? TextAnchor.MiddleLeft : TextAnchor.MiddleRight;
            Ui.Label(nameR, t.Name ?? "", Ui.Font(25, true, align), Color.white);
            Ui.Label(tagR, t.Tag ?? "", Ui.Font(15, false, align), new Color(1f, 1f, 1f, 0.7f));
            // towards the middle: READY or what to press (inside the plate's slanted end)
            var sideR = left ? new Rect(r.xMax - side - 30f, r.y, side, r.height) : new Rect(r.x + 30f, r.y, side, r.height);
            var sideAlign = left ? TextAnchor.MiddleRight : TextAnchor.MiddleLeft;
            if (t.Ready) Ui.Label(sideR, "READY", ReadyStyle(24, sideAlign), ReadyGreen);
            else if (t.Mine) Glyphs.Hint(new Rect(sideR.x, r.y + r.height * 0.4f, sideR.width, r.height * 0.6f), "Press {join} to ready up", 22, new Color(1f, 1f, 1f, Pulse(left ? 0 : 1)), sideAlign, t.Device); // (low, level with the tag: clear of the name)
            else Ui.Label(sideR, "Not ready", Ui.Font(17, false, sideAlign), new Color(1f, 1f, 1f, 0.55f));
        }

        /// <summary>A right click this frame (once a frame, like Ui.TakeClick).</summary>
        public static bool TakeRightClick()
        {
            var m = UnityEngine.InputSystem.Mouse.current;
            if (m == null || !m.rightButton.wasPressedThisFrame || _rightFrame == Time.frameCount) return false;
            _rightFrame = Time.frameCount;
            return true;
        }
        private static int _rightFrame = -1;

        /// <summary>A button along the bottom of the players screen; returns true when it's clicked.</summary>
        public static bool Chip(Rect r, string text, bool on, bool main, bool clickable)
        {
            var hover = on && r.Contains(Ui.Mouse);
            var lit = false; // ready or not, the main button stays the same grey as the others (no white)
            var bg = lit ? new Color(1f, 1f, 1f, hover ? 1f : 0.9f) : new Color(1f, 1f, 1f, hover ? 0.2f : on ? 0.12f : 0.05f);
            Ui.Box(r, bg, 14f);
            // on the white button: dark bold text, no shadow (a shadow smudges dark text)
            Glyphs.Hint(r, text, 17, lit ? new Color(0.06f, 0.08f, 0.12f, 1f) : new Color(1f, 1f, 1f, on ? 0.9f : 0.45f), TextAnchor.MiddleCenter, null, true, !lit);
            return clickable && on && r.Contains(Ui.Mouse) && Ui.TakeClick();
        }

        // ------------------------------------------------------------------ player cards (the join screen and the online lobby)

        /// <summary>Where card <paramref name="i"/> goes: rows of four, as big as fits in <paramref name="area"/>.</summary>
        public static Rect CardRect(Rect area, int i, int count)
        {
            const int cols = 4;
            const float gap = 14f;
            var rows = (count + cols - 1) / cols;
            var cw = Mathf.Min(270f, (area.width - gap * (cols - 1)) / cols);
            var ch = Mathf.Min(cw * 0.95f, (area.height - gap * (rows - 1)) / rows);
            var x0 = area.center.x - (cw * cols + gap * (cols - 1)) / 2;
            var y0 = area.center.y - (ch * rows + gap * (rows - 1)) / 2;
            return new Rect(x0 + (i % cols) * (cw + gap), y0 + (i / cols) * (ch + gap), cw, ch);
        }

        /// <summary>
        /// A player's card: their symbol on a disc in their team colour, the colour's name (with arrows if they can
        /// change it), their name, and a line at the bottom (button hints for <paramref name="device"/>, or plain text).
        /// </summary>
        public static void Card(Rect r, string tag, int colourIndex, int symbol, string name, bool arrows, string footer, bool footerIsHint, UnityEngine.InputSystem.InputDevice device)
        {
            var colour = Palette.Colours[colourIndex & 7];
            var band = r.height * 0.56f;
            Ui.Box(new Rect(r.x - 3, r.y - 3, r.width + 6, r.height + 6), new Color(1f, 1f, 1f, 0.9f), 18f);
            Ui.Box(r, Palette.Darker(colour, 0.55f), 16f);
            Ui.Box(new Rect(r.x, r.y, r.width, band), colour, 16f);
            Ui.Box(new Rect(r.x, r.y + band - 16f, r.width, 16f), colour, 0f);
            // player number and kind
            Ui.Box(new Rect(r.x + 10, r.y + 10, 50, 26), new Color(0f, 0f, 0f, 0.35f), 8f);
            Ui.Label(new Rect(r.x + 10, r.y + 10, 50, 26), tag, Ui.Font(16, true, TextAnchor.MiddleCenter), Color.white);
            // the symbol, big, on a puck-like disc in the team colour
            var d = Mathf.Min(band - 22f, r.width * 0.42f, 110f);
            var disc = new Rect(r.center.x - d / 2, r.y + band / 2 - d / 2, d, d);
            Ui.Box(new Rect(disc.x - 4, disc.y - 4, d + 8, d + 8), Palette.PlayerRim, (d + 8) / 2f);
            Ui.Box(disc, Palette.Darker(colour, 0.8f), d / 2f);
            Ui.Symbol(new Rect(disc.x + d * 0.18f, disc.y + d * 0.18f, d * 0.64f, d * 0.64f), symbol, Color.white);
            // colour (left / right changes it), name, and the line at the bottom
            var cy = r.y + band + 2f;
            var cname = Palette.ColourNames[colourIndex & 7];
            Ui.Label(new Rect(r.x, cy, r.width, 24), arrows ? "‹   " + cname + "   ›" : cname, Ui.Font(17, true, TextAnchor.MiddleCenter), Color.white);
            Ui.Label(new Rect(r.x + 6, cy + 24, r.width - 12, 32), name, Ui.Font(21, true, TextAnchor.MiddleCenter), Color.white);
            var foot = new Rect(r.x, r.yMax - 26, r.width, 22);
            if (footerIsHint) Glyphs.Hint(foot, footer, 12, new Color(1f, 1f, 1f, 0.75f), TextAnchor.MiddleCenter, device);
            else Ui.Label(foot, footer, Ui.Font(13, false, TextAnchor.MiddleCenter), new Color(1f, 1f, 1f, 0.6f));
        }

        /// <summary>An empty seat: "Press A to join" (or just "Open" when nobody here can join).</summary>
        public static void EmptyCard(Rect r, string tag, int i, bool canJoin)
        {
            var pulse = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 3f + i);
            Ui.Box(r, new Color(1f, 1f, 1f, 0.05f + 0.03f * pulse), 16f);
            Ui.Box(new Rect(r.x + 10, r.y + 10, 50, 26), new Color(1f, 1f, 1f, 0.06f), 8f);
            Ui.Label(new Rect(r.x + 10, r.y + 10, 50, 26), tag, Ui.Font(16, true, TextAnchor.MiddleCenter), new Color(1f, 1f, 1f, 0.35f));
            if (!canJoin) { Ui.Label(new Rect(r.x, r.center.y - 15, r.width, 30), "Open", Ui.Font(18, false, TextAnchor.MiddleCenter), new Color(1f, 1f, 1f, 0.35f)); return; }
            Glyphs.Hint(new Rect(r.x, r.center.y - 28, r.width, 32), "Press {join}", 18, new Color(1f, 1f, 1f, 0.55f + 0.35f * pulse));
            Ui.Label(new Rect(r.x, r.center.y + 4, r.width, 26), "to join", Ui.Font(16, false, TextAnchor.MiddleCenter), new Color(1f, 1f, 1f, 0.45f));
        }

        // the look carousel slides when it changes: +1 / -1 just after, easing back to 0
        private float _lookSlide;

        // the rink: a big preview of the one chosen, with its neighbours either side, and above it the rink's looks
        // (Classic, Underwater...) as a little vertical carousel, changed with up / down
        private void DrawMap(float w, float h, float appear)
        {
            Ui.Box(new Rect(0, 0, w, h), Palette.Background, 0f);
            Title(w, "CHOOSE A RINK", null, appear);
            var rinks = Runner.Rinks();
            var looks = Runner.Looks(Runner.MapIndex);
            var lookCount = Runner.LookCount();
            var count = rinks.Count;
            var at = rinks.IndexOf(looks.Count > 0 ? looks[0] : Runner.MapIndex);
            if (at < 0) at = 0;
            _lookSlide = Mathf.MoveTowards(_lookSlide, 0f, Time.unscaledDeltaTime * 6f);
            if (lookCount > 1) DrawLooks(w, h, lookCount);
            for (var k = -1; k <= 1; k++)
            {
                if (count < 2 && k != 0) continue;
                var i = k == 0 ? Runner.MapIndex : rinks[((at + k) % count + count) % count];
                var big = k == 0;
                var cw = big ? 620f : 300f;
                var chh = cw * 9f / 16f;
                var cx = w / 2 + k * 520f;
                var r = new Rect(cx - cw / 2, h / 2 - chh / 2 - (big ? 10f : -20f) + (lookCount > 1 ? 28f : 0f), cw, chh);
                var a = big ? 1f : 0.45f;
                if (big) Ui.Box(new Rect(r.x - 4, r.y - 4, r.width + 8, r.height + 8), new Color(1f, 1f, 1f, 0.9f), 18f);
                Ui.Box(r, new Color(0.08f, 0.08f, 0.09f, 1f), 14f);
                var tex = Runner.MapPreview(i);
                if (tex != null && Event.current.type == EventType.Repaint)
                {
                    var old = GUI.color; GUI.color = new Color(1f, 1f, 1f, a);
                    GUI.DrawTexture(new Rect(r.x + 10, r.y + 10, r.width - 20, r.height - 20), tex, ScaleMode.ScaleToFit);
                    GUI.color = old;
                }
                Ui.Label(new Rect(r.x, r.yMax + 8, r.width, 40), Runner.RinkName(i), Ui.Font(big ? 28 : 18, big, TextAnchor.MiddleCenter), new Color(1f, 1f, 1f, a));
            }
            if (count > 1)
            {
                var dy = lookCount > 1 ? 28f : 0f;
                Ui.Label(new Rect(w / 2 - 380, h / 2 - 40 + dy, 40, 60), "‹", Ui.Font(54, true, TextAnchor.MiddleCenter), Color.white);
                Ui.Label(new Rect(w / 2 + 340, h / 2 - 40 + dy, 40, 60), "›", Ui.Font(54, true, TextAnchor.MiddleCenter), Color.white);
            }
            Glyphs.Hint(new Rect(0, h - 52, w, 30), (lookCount > 1 ? "{updown} Look      " : "") + "{side} Rink      " + (GameRunner.RinkMakerOn ? "{tabs} Custom rinks      " : "") + "{confirm} Choose      {back} Back", 17, new Color(1f, 1f, 1f, 0.8f));
        }

        /// <summary>The rink's looks (custom arenas too), stacked: the chosen one in the middle (bright, between up and down arrows), the ones before and after it faint above and below.</summary>
        private void DrawLooks(float w, float h, int count)
        {
            var here = Runner.LookHere();
            var cx = w / 2f;
            const float mid = 140f, step = 30f;
            var shift = _lookSlide * step;
            for (var k = -1; k <= 1; k++)
            {
                if (count < 3 && k != 0 && (here + k < 0 || here + k >= count)) continue;
                var i = ((here + k) % count + count) % count;
                var y = mid + k * step + shift;
                var big = k == 0;
                var a = big ? 1f : 0.35f;
                if (big) Ui.Box(new Rect(cx - 120f, y - 15f, 240f, 30f), new Color(1f, 1f, 1f, 0.12f), 15f);
                Ui.Label(new Rect(cx - 200f, y - 15f, 400f, 30f), Runner.LookLabel(i), Ui.Font(big ? 20 : 15, big, TextAnchor.MiddleCenter), new Color(1f, 1f, 1f, a));
            }
        }

        // the rules: first to so many goals, or a time limit
        private void DrawRules(float w, float h, float appear)
        {
            Ui.Box(new Rect(0, 0, w, h), Palette.Background, 0f);
            Title(w, "HOW TO WIN", Runner.MapName(Runner.MapIndex), appear);
            var labels = new[] { "Score", "Time" };
            var values = new[] { "First to  ‹ " + Settings.GoalsToWin + " ›  goals", "‹ " + Settings.MatchMinutes + " ›  " + (Settings.MatchMinutes == 1 ? "minute" : "minutes") };
            var notes = new[] { "The first team to score this many wins.", "Most goals when time runs out wins. Level: next goal wins." };
            for (var k = 0; k < 2; k++)
            {
                var on = k == _rulesRow;
                var r = new Rect(w / 2 - 340, h / 2 - 120 + k * 130, 680, 110);
                if (on) Ui.Box(new Rect(r.x - 3, r.y - 3, r.width + 6, r.height + 6), new Color(1f, 1f, 1f, 0.9f), 18f);
                Ui.Box(r, on ? new Color(0.16f, 0.16f, 0.18f, 1f) : new Color(1f, 1f, 1f, 0.06f), 16f);
                Ui.Label(new Rect(r.x + 30, r.y + 12, 200, 50), labels[k], Ui.Font(32, true), new Color(1f, 1f, 1f, on ? 1f : 0.6f));
                Ui.Label(new Rect(r.x + 230, r.y + 12, 420, 50), values[k], Ui.Font(28, on, TextAnchor.MiddleRight), new Color(1f, 1f, 1f, on ? 1f : 0.6f));
                Ui.Label(new Rect(r.x + 30, r.y + 62, 620, 30), notes[k], Ui.Font(16), new Color(1f, 1f, 1f, on ? 0.65f : 0.35f));
            }
            Glyphs.Hint(new Rect(0, h - 52, w, 30), "{nav} Score or time      {side} Change      {confirm} Start the match      {back} Back", 17, new Color(1f, 1f, 1f, 0.8f));
        }

        private void DrawKeyboard(float w, float h)
        {
            Ui.Box(new Rect(0, 0, w, h), new Color(0f, 0f, 0f, 0.6f), 0f);
            var pw = 720f; var ph = 420f;
            var p = new Rect(w / 2 - pw / 2, h / 2 - ph / 2, pw, ph);
            var colour = Palette.Colours[_typist.Colour & 7];
            Ui.Box(new Rect(p.x - 3, p.y - 3, pw + 6, ph + 6), colour, 20f);
            Ui.Box(p, Ui.Panel, 18f);
            var i = Local.Slots.IndexOf(_typist);
            Ui.Label(new Rect(p.x, p.y + 14, pw, 34), "P" + (i + 1) + "'s name", Ui.Font(22, true, TextAnchor.MiddleCenter), Color.white);
            // the name so far
            var field = new Rect(p.x + 60, p.y + 56, pw - 120, 52);
            Ui.Box(field, new Color(1f, 1f, 1f, 0.1f), 12f);
            var caret = (Time.unscaledTime * 2f) % 2f < 1.2f ? "|" : " ";
            Ui.Label(field, _buffer + caret, Ui.Font(30, true, TextAnchor.MiddleCenter), Color.white);

            var real = Typer(_typist) is Keyboard;
            if (real)
            {
                Ui.Label(new Rect(p.x, p.y + 150, pw, 40), "Type your name", Ui.Font(22, false, TextAnchor.MiddleCenter), Ui.TextDim);
                Glyphs.Hint(new Rect(p.x, p.yMax - 50, pw, 30), "{confirm} Done      {back} Cancel", 17, new Color(1f, 1f, 1f, 0.8f), TextAnchor.MiddleCenter, Typer(_typist));
                return;
            }
            const float kw = 58f, kh = 48f, gap = 6f;
            var x0 = p.x + pw / 2 - (10 * kw + 9 * gap) / 2;
            var y0 = p.y + 126;
            for (var ky = 0; ky < SpecialRow; ky++)
                for (var kx = 0; kx < 10; kx++)
                {
                    var r = new Rect(x0 + kx * (kw + gap), y0 + ky * (kh + gap), kw, kh);
                    var on = kx == _kx && ky == _ky;
                    Ui.Box(r, on ? Color.white : new Color(1f, 1f, 1f, 0.08f), 8f);
                    var ch = Keys[ky][kx];
                    if (_lower && char.IsLetter(ch)) ch = char.ToLowerInvariant(ch);
                    Ui.Label(r, ch.ToString(), Ui.Font(22, true, TextAnchor.MiddleCenter), on ? new Color(0.08f, 0.08f, 0.09f) : Color.white, !on);
                }
            // bottom row: Aa, space, delete, OK
            var by = y0 + SpecialRow * (kh + gap);
            var specials = new[] { new[] { 0, 1 }, new[] { 2, 6 }, new[] { 7, 8 }, new[] { 9, 9 } };
            var names = new[] { _lower ? "ABC" : "abc", "Space", "Delete", "OK" };
            for (var k = 0; k < 4; k++)
            {
                var a = specials[k][0]; var b = specials[k][1];
                var r = new Rect(x0 + a * (kw + gap), by, (b - a + 1) * kw + (b - a) * gap, kh);
                var on = _ky == SpecialRow && _kx >= a && _kx <= b;
                Ui.Box(r, on ? Color.white : (k == 3 ? new Color(colour.r, colour.g, colour.b, 0.5f) : new Color(1f, 1f, 1f, 0.08f)), 8f);
                Ui.Label(r, names[k], Ui.Font(19, true, TextAnchor.MiddleCenter), on ? new Color(0.08f, 0.08f, 0.09f) : Color.white, !on);
            }
            Glyphs.Hint(new Rect(p.x, p.yMax - 40, pw, 30), "{confirm} Type      {back} Delete      {profile} abc / ABC      {start} Done", 15, new Color(1f, 1f, 1f, 0.75f), TextAnchor.MiddleCenter, Typer(_typist));
        }
    }
}
