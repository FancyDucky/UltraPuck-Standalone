using UnityEngine;
using UnityEngine.InputSystem;

namespace UltraPuck.Game
{
    /// <summary>
    /// The now-playing pop-up and the playlists window, in the menus, the lobbies and the pause menu (not while
    /// playing). The pop-up slides in at the bottom right when a new song starts or when someone presses the right
    /// stick in (N on the keyboard), and goes after <see cref="Life"/> seconds. Pressing again while it's up skips to
    /// the next song; holding it opens the playlists window, where each playlist can be turned on and off (one always
    /// stays on). <see cref="GameRunner"/> calls <see cref="Tick"/> each frame.
    /// </summary>
    internal sealed class MusicPlayer : MonoBehaviour
    {
        /// <summary>Seconds the pop-up stays, and to hold the button to open the playlists.</summary>
        private const float Life = 10f, HoldTime = 0.5f, Slide = 0.3f;
        private const float CardW = 470f, CardH = 92f, Margin = 18f;
        /// <summary>The pop-up is drawn at this size (its layout is in full-size units).</summary>
        private const float CardScale = 0.78f;

        /// <summary>The playlists window is open (or was this frame): everything else ignores the controls.</summary>
        public bool Busy { get { return _open || _closedFrame == Time.frameCount; } }

        /// <summary>For the screenshot mode: show the pop-up, and the playlists window.</summary>
        public void ShowNow(bool window) { _shownAt = Time.unscaledTime; _allowed = true; if (window) Open(); }

        private bool _allowed, _open;
        private float _shownAt = -100f, _downAt = -1f;
        private bool _holdOpened;
        private int _seenChanges = -1, _focus, _closedFrame = -10;
        private float _skippedAt = -100f;
        /// <summary>When the launch hold on the music (Sound.HoldMusic, the loading screen) let go: -1 while it holds.</summary>
        private float _heldUntil = -1f;
        /// <summary>Song changes this soon after the launch hold lets go are the launch song: no pop-up for them.</summary>
        private const float LaunchQuiet = 2f;

        /// <summary>
        /// Each frame: <paramref name="allowed"/> is true in the menus, the lobbies and the pause menu.
        /// <paramref name="keyboardN"/>: N may be used (not on a page where N means something else).
        /// </summary>
        public void Tick(bool allowed, bool keyboardN)
        {
            _allowed = allowed;
            if (Sound.HoldMusic) _heldUntil = -1f;
            else if (_heldUntil < 0f) _heldUntil = Time.unscaledTime;
            var changes = Sound.SongChanges;
            if (changes != _seenChanges)
            {
                // a new song: show it, but not the one the game starts with (N or the right stick shows it then)
                var launch = Sound.HoldMusic || _heldUntil < 0f || Time.unscaledTime - _heldUntil < LaunchQuiet;
                if (allowed && !launch) _shownAt = Time.unscaledTime;
                _seenChanges = changes;
            }
            if (!allowed)
            {
                if (_open) Close();
                _shownAt = -100f;
                _downAt = -1f;
                return;
            }

            var down = ButtonDown(keyboardN && !Menus.Typing);
            if (down && _downAt < 0f) { _downAt = Time.unscaledTime; _holdOpened = false; }
            if (down && _downAt >= 0f && !_holdOpened && !_open && Time.unscaledTime - _downAt >= HoldTime)
            {
                _holdOpened = true;
                Open();
            }
            if (!down && _downAt >= 0f)
            {
                // let go: a tap
                if (!_holdOpened)
                {
                    if (_open) Close();
                    else if (Showing) { Sound.Skip(); _skippedAt = Time.unscaledTime; Sound.Select(); }
                    else _shownAt = Time.unscaledTime;
                }
                _downAt = -1f;
            }
            if (_open)
            {
                _shownAt = Time.unscaledTime; // (the pop-up stays while the window is open)
                WindowInput();
            }
        }

        private bool Showing { get { return Time.unscaledTime - _shownAt < Life; } }

        /// <summary>The now-playing card (or the playlists window) is on screen at the bottom right.</summary>
        public static bool CardUp { get { return _instance != null && _instance._allowed && (_instance._open || _instance.Showing); } }
        /// <summary>Its top edge, on the usual UI canvas (for whatever sits above it).</summary>
        public static float CardTop { get { return Ui.H - Margin - CardH * CardScale; } }
        private static MusicPlayer _instance;
        private void Awake() { _instance = this; }

        /// <summary>The right stick pressed in on any controller, or N.</summary>
        private static bool ButtonDown(bool keyboard)
        {
            if (SteamNet.OverlayOpen) return false;
            foreach (var g in Gamepad.all) if (g.rightStickButton.isPressed) return true;
            var kb = Keyboard.current;
            return keyboard && kb != null && kb.nKey.isPressed;
        }

        private void Open()
        {
            if (_open) return;
            _open = true;
            _focus = 0;
            Sound.Select();
        }

        private void Close()
        {
            if (!_open) return;
            _open = false;
            _closedFrame = Time.frameCount;
            Sound.Back();
        }

        // ------------------------------------------------------------------ the playlists window

        private void WindowInput()
        {
            var n = Sound.PlaylistCount;
            var kb = Keyboard.current;
            int dx = 0, dy = 0;
            bool toggle = false, back = false;
            foreach (var g in Gamepad.all)
            {
                if (g.dpad.left.wasPressedThisFrame) dx--;
                if (g.dpad.right.wasPressedThisFrame) dx++;
                if (g.dpad.up.wasPressedThisFrame) dy--;
                if (g.dpad.down.wasPressedThisFrame) dy++;
                var st = g.leftStick.ReadValue();
                var was = _stickWas.ContainsKey(g) && _stickWas[g];
                var now = st.magnitude > 0.6f;
                if (now && !was)
                {
                    if (Mathf.Abs(st.x) > Mathf.Abs(st.y)) dx += st.x > 0 ? 1 : -1;
                    else dy += st.y > 0 ? -1 : 1;
                }
                _stickWas[g] = now ? true : st.magnitude > 0.3f && was;
                if (g.buttonSouth.wasPressedThisFrame) toggle = true;
                if (g.buttonEast.wasPressedThisFrame || g.startButton.wasPressedThisFrame) back = true;
            }
            if (kb != null)
            {
                if (kb.leftArrowKey.wasPressedThisFrame || kb.aKey.wasPressedThisFrame) dx--;
                if (kb.rightArrowKey.wasPressedThisFrame || kb.dKey.wasPressedThisFrame) dx++;
                if (kb.upArrowKey.wasPressedThisFrame || kb.wKey.wasPressedThisFrame) dy--;
                if (kb.downArrowKey.wasPressedThisFrame || kb.sKey.wasPressedThisFrame) dy++;
                if (kb.enterKey.wasPressedThisFrame || kb.spaceKey.wasPressedThisFrame) toggle = true;
                if (kb.escapeKey.wasPressedThisFrame) back = true;
            }
            var move = dx + dy * Columns;
            if (move != 0)
            {
                var to = Mathf.Clamp(_focus + move, 0, n - 1);
                if (to != _focus) { _focus = to; Sound.Move(); }
            }
            if (toggle) Toggle(_focus);
            if (back) Close();

            // the mouse: hover to focus, click a playlist to turn it on or off, the X (or anywhere outside) to close
            var m = Mouse.current;
            if (m == null) return;
            var at = Ui.Mouse;
            for (var k = 0; k < n; k++)
                if (TileRect(k).Contains(at) && Ui.MouseMovedNow && _focus != k) { _focus = k; Sound.Move(); }
            if (m.leftButton.wasPressedThisFrame)
            {
                for (var k = 0; k < n; k++)
                    if (TileRect(k).Contains(at)) { _focus = k; Toggle(k); return; }
                if (CloseRect().Contains(at) || !WindowRect().Contains(at)) Close();
            }
        }
        private readonly System.Collections.Generic.Dictionary<Gamepad, bool> _stickWas = new System.Collections.Generic.Dictionary<Gamepad, bool>();

        /// <summary>Turn playlist <paramref name="k"/> on or off (not the last one on).</summary>
        private static void Toggle(int k)
        {
            var name = Sound.PlaylistName(k);
            var on = Settings.PlaylistOn(name);
            if (on)
            {
                var others = 0;
                for (var j = 0; j < Sound.PlaylistCount; j++) if (j != k && Settings.PlaylistOn(Sound.PlaylistName(j))) others++;
                if (others == 0) { Sound.Deny(); return; } // something has to play
            }
            Settings.SetPlaylistOn(name, !on);
            Sound.Select();
        }

        /// <summary>Playlists across: up to three, fewer when there aren't that many.</summary>
        private static int Columns { get { return Mathf.Clamp(Sound.PlaylistCount, 1, 3); } }
        private const float Tile = 112f, Gap = 10f, Pad = 14f, Header = 44f, Footer = 58f;

        private static Rect CardRect(float slide)
        {
            var m = Margin / CardScale;
            return new Rect(Ui.W - CardW - m + slide, Ui.H - CardH - m, CardW, CardH);
        }

        private static Rect WindowRect()
        {
            var rows = Mathf.Max(1, (Sound.PlaylistCount + Columns - 1) / Columns);
            var w = Mathf.Max(Pad * 2f + Columns * Tile + (Columns - 1) * Gap, 290f);
            var h = Header + rows * Tile + (rows - 1) * Gap + Footer;
            return new Rect(Ui.W - Margin - w, Ui.H - CardH * CardScale - Margin - 12f - h, w, h);
        }

        private static Rect TileRect(int k)
        {
            var r = WindowRect();
            var across = Columns * Tile + (Columns - 1) * Gap;
            var left = r.x + (r.width - across) / 2f;
            return new Rect(left + (k % Columns) * (Tile + Gap), r.y + Header + (k / Columns) * (Tile + Gap), Tile, Tile);
        }

        private static Rect CloseRect()
        {
            var r = WindowRect();
            return new Rect(r.xMax - 38f, r.y + 8f, 28f, 28f);
        }

        // ------------------------------------------------------------------ drawing

        private static readonly Color Back = new Color(0.04f, 0.06f, 0.1f, 0.94f);
        private static readonly Color Edge = new Color(0.35f, 0.75f, 1f);

        private void OnGUI()
        {
            GUI.depth = -60; // (set on every event, or the order against the other screens isn't kept)
            if (Event.current.type != EventType.Repaint) return;
            if (!_allowed) return;
            var age = Time.unscaledTime - _shownAt;
            if (age >= Life && !_open) return;
            GUI.color = Color.white; // (another screen may have left it faded)
            Ui.Begin();
            var inT = Mathf.Clamp01(age / Slide);
            var outT = Mathf.Clamp01((Life - age) / Slide);
            var a = _open ? 1f : Mathf.Min(inT, outT);
            var slide = (1f - Ui.EaseOut(Mathf.Min(inT, outT))) * (CardW * 0.6f);
            if (_open) slide = 0f;
            Ui.Begin(CardScale);
            DrawCard(CardRect(slide), a);
            Ui.Begin();
            if (_open) DrawWindow();
        }

        private void DrawCard(Rect r, float a)
        {
            string title, playlist;
            Texture art;
            if (!Sound.NowPlaying(out title, out playlist, out art)) { title = "No music"; playlist = ""; art = null; }
            Ui.Glow(new Rect(r.x - 4f, r.y - 4f, r.width + 8f, r.height + 8f), new Color(Edge.r, Edge.g, Edge.b, 0.25f * a), 12f);
            Ui.Box(r, new Color(Back.r, Back.g, Back.b, Back.a * a), 8f);
            // the picture, with a thin glowing edge
            var pic = new Rect(r.x + 6f, r.y + 6f, r.height - 12f, r.height - 12f);
            Ui.Box(new Rect(pic.x - 2f, pic.y - 2f, pic.width + 4f, pic.height + 4f), new Color(Edge.r, Edge.g, Edge.b, 0.85f * a), 4f);
            if (art != null) { var was = GUI.color; GUI.color = new Color(1f, 1f, 1f, a); GUI.DrawTexture(pic, art, ScaleMode.ScaleAndCrop); GUI.color = was; }
            else Ui.Box(pic, new Color(0.15f, 0.2f, 0.3f, a), 3f);
            // the song and its playlist
            var x = pic.xMax + 14f;
            var right = 150f;
            var name = new Rect(x, r.y + 12f, r.xMax - x - right + 30f, 36f);
            var fresh = Time.unscaledTime - _skippedAt < 0.25f ? 1f - (Time.unscaledTime - _skippedAt) / 0.25f : 0f;
            Ui.Label(name, Fit(title, 26, name.width), Ui.Font(26, false), new Color(1f, 1f, 1f, a * (1f - 0.5f * fresh)));
            if (!string.IsNullOrEmpty(playlist))
            {
                var note = new Rect(x, r.y + 50f, 18f, 18f);
                Ui.Disc(note, new Color(Edge.r, Edge.g, Edge.b, a));
                Ui.Label(new Rect(note.x, note.y - 1f, note.width, note.height), "♪", Ui.Font(13, true, TextAnchor.MiddleCenter), new Color(Back.r, Back.g, Back.b, a), false);
                Ui.Label(new Rect(note.xMax + 6f, r.y + 46f, r.xMax - note.xMax - right, 26f), playlist, Ui.Font(18, false), new Color(Edge.r, Edge.g, Edge.b, a));
            }
            // what the button does
            var hints = new Rect(r.xMax - right - 10f, r.y + 14f, right, 30f);
            Glyphs.Hint(hints, "SKIP {music}", 15, new Color(1f, 1f, 1f, 0.95f * a), TextAnchor.MiddleRight);
            Ui.Label(new Rect(r.xMax - right - 60f, r.y + 46f, right + 50f, 24f), "HOLD FOR PLAYLISTS", Ui.Font(12, false, TextAnchor.MiddleRight), new Color(1f, 1f, 1f, 0.8f * a), false);
        }

        /// <summary>A name cut short with "…" to fit <paramref name="w"/>.</summary>
        private static string Fit(string s, int size, float w)
        {
            var style = Ui.Font(size, false);
            if (style.CalcSize(new GUIContent(s)).x <= w) return s;
            while (s.Length > 1 && style.CalcSize(new GUIContent(s + "…")).x > w) s = s.Substring(0, s.Length - 1);
            return s.TrimEnd() + "…";
        }

        private void DrawWindow()
        {
            var r = WindowRect();
            Ui.Glow(new Rect(r.x - 4f, r.y - 4f, r.width + 8f, r.height + 8f), new Color(Edge.r, Edge.g, Edge.b, 0.3f), 12f);
            Ui.Box(r, Back, 8f);
            Ui.Box(new Rect(r.x, r.y, r.width, 2f), new Color(Edge.r, Edge.g, Edge.b, 0.9f), 1f);
            Ui.Label(new Rect(r.x + Pad, r.y + 6f, r.width - 60f, 34f), "PLAYLISTS", Ui.Font(22, false), new Color(Edge.r, Edge.g, Edge.b));
            // the X
            var x = CloseRect();
            var hot = x.Contains(Ui.Mouse);
            Ui.Box(x, new Color(1f, 1f, 1f, hot ? 0.3f : 0.14f), 4f);
            Ui.Label(x, "✕", Ui.Font(16, true, TextAnchor.MiddleCenter), Color.white, false);

            for (var k = 0; k < Sound.PlaylistCount; k++)
            {
                var t = TileRect(k);
                var on = Settings.PlaylistOn(Sound.PlaylistName(k));
                var art = Sound.PlaylistArt(k);
                var focus = k == _focus;
                if (focus) Ui.Box(new Rect(t.x - 3f, t.y - 3f, t.width + 6f, t.height + 6f), Color.white, 6f);
                if (art != null)
                {
                    var was = GUI.color;
                    GUI.color = on ? Color.white : new Color(0.45f, 0.45f, 0.45f, 1f);
                    GUI.DrawTexture(t, art, ScaleMode.ScaleAndCrop);
                    GUI.color = was;
                }
                else Ui.Box(t, new Color(0.15f, 0.2f, 0.3f), 3f);
                // the name across the bottom of the picture
                Ui.Box(new Rect(t.x, t.yMax - 24f, t.width, 24f), new Color(0f, 0f, 0f, 0.6f), 0f);
                Ui.Label(new Rect(t.x + 4f, t.yMax - 24f, t.width - 8f, 24f), Sound.PlaylistName(k), Ui.Font(14, true, TextAnchor.MiddleCenter), on ? Color.white : new Color(1f, 1f, 1f, 0.55f), true);
                if (on)
                {
                    var c = new Rect(t.center.x - 20f, t.y + (t.height - 24f) / 2f - 20f, 40f, 40f);
                    Ui.Label(c, "✔", Ui.Font(40, true, TextAnchor.MiddleCenter), Color.white, new Vector2(2f, 2f));
                }
            }
            var fk = Mathf.Clamp(_focus, 0, Sound.PlaylistCount - 1);
            var songs = Sound.PlaylistSongs(fk);
            var info = Sound.PlaylistName(fk) + "  ·  " + songs + (songs == 1 ? " song" : " songs");
            var last = TileRect(Sound.PlaylistCount - 1);
            var fy = Mathf.Max(last.yMax, TileRect(0).yMax) + 6f;
            Ui.Label(new Rect(r.x + Pad, fy, r.width - Pad * 2f, 22f), info, Ui.Font(15, false), new Color(Edge.r, Edge.g, Edge.b), false);
            Glyphs.Hint(new Rect(r.x + Pad, fy + 22f, r.width - Pad * 2f, 24f), "{confirm} On / off     {back} Close", 13, new Color(1f, 1f, 1f, 0.75f), TextAnchor.MiddleLeft);
        }
    }
}
