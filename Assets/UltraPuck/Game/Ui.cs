using UnityEngine;

namespace UltraPuck.Game
{
    /// <summary>
    /// Drawing helpers for menus and on-screen text: rounded panels, labels with shadows, and the colours they use.
    /// Everything is laid out on a 1280 x 720 canvas scaled to the window and the UI size setting (see <see cref="Begin"/>).
    /// </summary>
    internal static class Ui
    {
        public static readonly Color Text = new Color(0.95f, 0.95f, 0.95f);
        public static readonly Color TextDim = new Color(1f, 1f, 1f, 0.55f);
        public static readonly Color Panel = new Color(0.075f, 0.075f, 0.08f, 0.96f);
        public static readonly Color Row = new Color(1f, 1f, 1f, 0.045f);
        public static readonly Color RowFocus = new Color(1f, 1f, 1f, 0.13f);
        public static readonly Color Accent = new Color(0.96f, 0.96f, 0.96f);
        public static readonly Color Track = new Color(1f, 1f, 1f, 0.14f);
        public static readonly Color Dim = new Color(0f, 0f, 0f, 0.6f);

        private static Texture2D _round, _white, _roundBig;
        private static GUIStyle _roundStyle, _roundBigStyle;
        private static GUIStyle[] _fonts = new GUIStyle[0];

        /// <summary>Width and height of the canvas this frame (1280 x 720 at UI size 100% on a 16:9 window).</summary>
        public static float W, H;

        /// <summary>Set up scaling for this OnGUI call. <paramref name="scale"/> multiplies the UI size setting.</summary>
        public static void Begin(float scale = 1f)
        {
            var k = Screen.height / 720f * Settings.UiScale * scale;
            GUI.matrix = Matrix4x4.Scale(new Vector3(k, k, 1f));
            UseInter();
            W = Screen.width / k;
            H = Screen.height / k;
        }

        /// <summary>The mouse position on the canvas.</summary>
        public static Vector2 Mouse
        {
            get
            {
                var k = Screen.height / 720f * Settings.UiScale;
                var m = UnityEngine.InputSystem.Mouse.current;
                if (m == null) return new Vector2(-1f, -1f);
                var p = m.position.ReadValue();
                return new Vector2(p.x / k, (Screen.height - p.y) / k);
            }
        }

        public static bool MouseMoved
        {
            // a real move only: a resting mouse (or a bumped desk) mustn't pull the focus away from a controller, and
            // the wheel isn't a move (scrolling over a row would otherwise snap the focus straight back to that row)
            get { InputMode.Update(); return InputMode.MouseUsed && InputMode.MouseMovedNow && !LocalPlayers.Blocked; }
        }

        /// <summary>The pointer moved this frame, by any amount (hovering follows even a very slow mouse).</summary>
        public static bool MouseMovedNow
        {
            get { InputMode.Update(); return InputMode.MouseMovedNow && !LocalPlayers.Blocked; }
        }

        /// <summary>
        /// A left click this frame. A press within <see cref="ClickGap"/> of the last one is ignored: a worn mouse
        /// button can bounce and send two clicks for one, which would press a menu row twice.
        /// </summary>
        public static bool Clicked
        {
            get
            {
                var m = UnityEngine.InputSystem.Mouse.current;
                if (m == null || !m.leftButton.wasPressedThisFrame || LocalPlayers.Blocked) return false;
                // (decided once a frame: OnGUI asks several times)
                if (_pressFrame != Time.frameCount)
                {
                    _pressFrame = Time.frameCount;
                    _pressOk = Time.unscaledTime - _lastPress >= ClickGap;
                    if (_pressOk) _lastPress = Time.unscaledTime;
                }
                return _pressOk;
            }
        }
        /// <summary>The shortest time between two clicks that both count (seconds): shorter than any deliberate double click.</summary>
        public const float ClickGap = 0.12f;
        private static int _pressFrame = -1;
        private static bool _pressOk;
        private static float _lastPress = -10f;

        /// <summary>
        /// True once per frame when the left mouse was pressed (consumes the click so OnGUI can't fire it twice).
        /// Use this for menu buttons instead of <see cref="Clicked"/> + Repaint.
        /// </summary>
        public static bool TakeClick()
        {
            if (!Clicked || _clickFrame == Time.frameCount) return false;
            _clickFrame = Time.frameCount;
            return true;
        }
        private static int _clickFrame = -1;

        public static bool MouseHeld
        {
            get { var m = UnityEngine.InputSystem.Mouse.current; return m != null && m.leftButton.isPressed && !LocalPlayers.Blocked; }
        }

        // ------------------------------------------------------------------ shapes

        private static void Init()
        {
            if (_round != null) return;
            _white = Texture2D.whiteTexture;
            // a white rounded square, drawn 9-sliced so corners stay round at any size
            const int size = 64, r = 16;
            _round = new Texture2D(size, size, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[size * size];
            for (var y = 0; y < size; y++)
                for (var x = 0; x < size; x++)
                {
                    float cx = Mathf.Clamp(x + 0.5f, r, size - r), cy = Mathf.Clamp(y + 0.5f, r, size - r);
                    var d = Mathf.Sqrt((x + 0.5f - cx) * (x + 0.5f - cx) + (y + 0.5f - cy) * (y + 0.5f - cy));
                    var a = Mathf.Clamp01(r - d + 0.5f);
                    px[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255));
                }
            _round.SetPixels32(px);
            _round.Apply();
            _roundStyle = new GUIStyle { normal = { background = _round }, border = new RectOffset(r, r, r, r) };
            // a big one for big curves (circles on the player cards), so they stay sharp
            const int bigSize = 256, br = 96;
            _roundBig = new Texture2D(bigSize, bigSize, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            var bpx = new Color32[bigSize * bigSize];
            for (var y = 0; y < bigSize; y++)
                for (var x = 0; x < bigSize; x++)
                {
                    float cx = Mathf.Clamp(x + 0.5f, br, bigSize - br), cy = Mathf.Clamp(y + 0.5f, br, bigSize - br);
                    var d = Mathf.Sqrt((x + 0.5f - cx) * (x + 0.5f - cx) + (y + 0.5f - cy) * (y + 0.5f - cy));
                    var a = Mathf.Clamp01(br - d + 0.5f);
                    bpx[y * bigSize + x] = new Color32(255, 255, 255, (byte)(a * 255));
                }
            _roundBig.SetPixels32(bpx);
            _roundBig.Apply();
            _roundBigStyle = new GUIStyle { normal = { background = _roundBig }, border = new RectOffset(br, br, br, br) };
        }

        private static Texture2D _glow;
        private static GUIStyle _glowStyle;

        /// <summary>
        /// A soft glow filling <paramref name="r"/>: brightest along its middle, fading smoothly to nothing at the top
        /// and bottom, and over <paramref name="ends"/> at either end (one smooth texture, so no rings or bands).
        /// </summary>
        public static void Glow(Rect r, Color c, float ends)
        {
            if (Event.current.type != EventType.Repaint || r.width <= 0f || r.height <= 0f) return;
            if (_glow == null)
            {
                const int n = 64;
                _glow = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.DontSave };
                var px = new Color32[n * n];
                for (var y = 0; y < n; y++)
                for (var x = 0; x < n; x++)
                {
                    var gx = Mathf.SmoothStep(0f, 1f, Mathf.Min(x, n - 1 - x) / (n / 2f - 1f));
                    var d = (y - (n - 1) / 2f) / ((n - 1) / 2f);
                    var gy = Mathf.Exp(-d * d * 4.5f) * (1f - d * d);
                    px[y * n + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(255f * gx * gy));
                }
                _glow.SetPixels32(px);
                _glow.Apply();
                // one 9-slice quad (ends kept, middle stretched): drawn as separate pieces, a pixel between them could
                // go undrawn and show as a dark line
                _glowStyle = new GUIStyle { normal = { background = _glow }, border = new RectOffset(n / 2 - 1, n / 2 - 1, 0, 0) };
            }
            var old = GUI.color;
            GUI.color = c;
            ends = Mathf.Max(0.5f, Mathf.Min(ends, r.width / 2f));
            var kx = ends / 31f;
            var ky = r.height / 64f;
            var m = GUI.matrix;
            GUI.matrix = m * Matrix4x4.TRS(new Vector3(r.x, r.y, 0f), Quaternion.identity, new Vector3(kx, ky, 1f));
            _glowStyle.Draw(new Rect(0f, 0f, r.width / kx, 64f), false, false, false, false);
            GUI.matrix = m;
            GUI.color = old;
        }

        /// <summary>A filled rounded rectangle. <paramref name="radius"/> is in canvas units (0 = square corners).</summary>
        public static void Box(Rect r, Color c, float radius = 10f)
        {
            if (Event.current.type != EventType.Repaint) return;
            Init();
            var old = GUI.color;
            GUI.color = c;
            if (radius <= 0.5f) GUI.DrawTexture(r, _white);
            else
            {
                // the 9-slice border is 16 px (96 for big curves); scale the drawn rect so the corner comes out at the asked radius
                var big = radius > 20f;
                var k = radius / (big ? 96f : 16f);
                var m = GUI.matrix;
                GUI.matrix = m * Matrix4x4.TRS(new Vector3(r.x, r.y, 0f), Quaternion.identity, new Vector3(k, k, 1f));
                (big ? _roundBigStyle : _roundStyle).Draw(new Rect(0f, 0f, r.width / k, r.height / k), false, false, false, false);
                GUI.matrix = m;
            }
            GUI.color = old;
        }

        private static Texture2D _disc;

        /// <summary>
        /// A filled circle in <paramref name="r"/> (one smooth texture: a rounded <see cref="Box"/> as wide as its curve
        /// has no middle and showed a seam down the centre).
        /// </summary>
        public static void Disc(Rect r, Color c)
        {
            if (Event.current.type != EventType.Repaint || r.width <= 0f) return;
            if (_disc == null)
            {
                const int n = 256;
                _disc = new Texture2D(n, n, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear, hideFlags = HideFlags.DontSave };
                var px = new Color32[n * n];
                for (var y = 0; y < n; y++)
                for (var x = 0; x < n; x++)
                {
                    var dx = x + 0.5f - n / 2f; var dy = y + 0.5f - n / 2f;
                    var a = Mathf.Clamp01(n / 2f - Mathf.Sqrt(dx * dx + dy * dy));
                    px[y * n + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(255f * a));
                }
                _disc.SetPixels32(px);
                _disc.Apply(true);
            }
            var old = GUI.color;
            GUI.color = c;
            GUI.DrawTexture(r, _disc);
            GUI.color = old;
        }

        private static Texture2D _ring;

        /// <summary>A thin circle of radius <paramref name="r"/> round <paramref name="c"/> (its line about an eighth of the radius).</summary>
        public static void Ring(Vector2 c, float r, Color col)
        {
            if (Event.current.type != EventType.Repaint || r <= 0f) return;
            if (_ring == null)
            {
                const int n = 256;
                _ring = new Texture2D(n, n, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear, hideFlags = HideFlags.DontSave };
                var px = new Color32[n * n];
                const float outer = n / 2f - 1f, inner = outer - 16f;
                for (var y = 0; y < n; y++)
                for (var x = 0; x < n; x++)
                {
                    var dx = x + 0.5f - n / 2f; var dy = y + 0.5f - n / 2f;
                    var d = Mathf.Sqrt(dx * dx + dy * dy);
                    var a = Mathf.Clamp01(outer - d) * Mathf.Clamp01(d - inner);
                    px[y * n + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(255f * a));
                }
                _ring.SetPixels32(px);
                _ring.Apply(true);
            }
            var old = GUI.color;
            GUI.color = col;
            GUI.DrawTexture(new Rect(c.x - r, c.y - r, r * 2f, r * 2f), _ring);
            GUI.color = old;
        }

        public static void Fill(Color c) { Box(new Rect(0f, 0f, W, H), c, 0f); }

        private static Texture2D _arrow;

        /// <summary>
        /// A solid triangle filling <paramref name="r"/>, pointing left (<paramref name="dir"/> &lt; 0) or right: the
        /// arrows on value steppers. One smooth texture, so its edges stay soft at any size.
        /// </summary>
        public static void Arrow(Rect r, int dir, Color c)
        {
            if (Event.current.type != EventType.Repaint || r.width <= 0f) return;
            if (_arrow == null)
            {
                const int n = 128;
                const float lo = 2f, hi = n - 2f;
                _arrow = new Texture2D(n, n, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear, hideFlags = HideFlags.DontSave };
                var px = new Color32[n * n];
                // pointing right: corners (lo, lo), (lo, hi), (hi, n/2); each pixel's alpha is how far inside the nearest edge it is
                var a = new Vector2(lo, lo); var b = new Vector2(lo, hi); var tip = new Vector2(hi, n / 2f);
                // (a -> tip -> b goes anticlockwise, so each edge's left-hand normal points inside)
                var e1 = new Vector2(-(tip.y - a.y), tip.x - a.x).normalized; // the lower edge, a -> tip
                var e2 = new Vector2(-(b.y - tip.y), b.x - tip.x).normalized; // the upper edge, tip -> b
                for (var y = 0; y < n; y++)
                for (var x = 0; x < n; x++)
                {
                    var p = new Vector2(x + 0.5f, y + 0.5f);
                    var d = Mathf.Min(p.x - lo, Mathf.Min(Vector2.Dot(p - a, e1), Vector2.Dot(p - tip, e2)));
                    px[y * n + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(255f * Mathf.Clamp01(d + 0.5f)));
                }
                _arrow.SetPixels32(px);
                _arrow.Apply(true);
            }
            var old = GUI.color;
            GUI.color = c;
            if (dir < 0) GUI.DrawTextureWithTexCoords(r, _arrow, new Rect(1f, 0f, -1f, 1f));
            else GUI.DrawTexture(r, _arrow);
            GUI.color = old;
        }

        /// <summary>Size of the stepper arrows (<see cref="StepArrows"/>): width, height, and the gap to the edge.</summary>
        public const float ArrowW = 13f, ArrowH = 20f, ArrowInset = 16f;

        /// <summary>
        /// A value stepper's two arrows: solid triangles just inside the left and right edges of <paramref name="r"/>
        /// (the value goes centred between them).
        /// </summary>
        public static void StepArrows(Rect r, Color c, float scale = 1f)
        {
            float aw = ArrowW * scale, ah = ArrowH * scale, inset = ArrowInset * scale;
            var y = r.center.y - ah / 2f;
            Arrow(new Rect(r.x + inset, y, aw, ah), -1, c);
            Arrow(new Rect(r.xMax - inset - aw, y, aw, ah), 1, c);
        }

        // ------------------------------------------------------------------ text

        /// <summary>While set (the players screens): every label is bold and has no drop shadow.</summary>
        public static bool Flat;

        private static Font _regular, _bold;

        /// <summary>Inter, the game's font (the Regular and the real Bold: Unity thickening a regular font for bold left notches in the letters).</summary>
        public static Font Regular { get { if (_regular == null) _regular = Resources.Load<Font>("Fonts/Inter-Regular"); return _regular; } }
        public static Font Bold { get { if (_bold == null) _bold = Resources.Load<Font>("Fonts/Inter-Bold"); return _bold; } }

        /// <summary>Every GUI style that doesn't pick a font (buttons, text fields, plain labels) uses Inter too.</summary>
        public static void UseInter()
        {
            if (GUI.skin.font != Regular && Regular != null) GUI.skin.font = Regular;
        }

        public static GUIStyle Font(int size, bool bold = false, TextAnchor align = TextAnchor.MiddleLeft)
        {
            if (Flat) bold = true;
            UseInter();
            var face = bold ? Bold : Regular;
            foreach (var f in _fonts) if (f.fontSize == size && f.font == face) { f.alignment = align; return f; }
            var s = new GUIStyle(GUI.skin.label) { font = face, fontSize = size, fontStyle = FontStyle.Normal, alignment = align, wordWrap = false, richText = true, clipping = TextClipping.Overflow };
            s.normal.textColor = Color.white;
            var list = new System.Collections.Generic.List<GUIStyle>(_fonts) { s };
            _fonts = list.ToArray();
            return s;
        }

        /// <summary>Text with a soft shadow, so it reads over anything.</summary>
        public static void Label(Rect r, string text, GUIStyle style, Color c, bool shadow = true)
        {
            Label(r, text, style, c, shadow ? ShadowFor(style.fontSize) : Vector2.zero);
        }

        /// <summary>Big text's drop shadow (36 px and up).</summary>
        public static readonly Vector2 Shadow = new Vector2(1.5f, 2f);

        /// <summary>
        /// A label's shadow: big text's, shrunk in step with smaller text so it hugs the letters, but never less than
        /// 1 down and 0.6 across (the owner's pick, "option C").
        /// </summary>
        public static Vector2 ShadowFor(int size)
        {
            var k = Mathf.Min(1f, size / 36f);
            return new Vector2(Mathf.Max(0.6f, Shadow.x * k), Mathf.Max(1f, Shadow.y * k));
        }

        /// <summary>Text with its shadow this far down and right (zero: none).</summary>
        public static void Label(Rect r, string text, GUIStyle style, Color c, Vector2 shadowOffset)
        {
            var old = style.normal.textColor;
            if (shadowOffset != Vector2.zero && !Flat)
            {
                style.normal.textColor = new Color(0f, 0f, 0f, 0.6f * c.a);
                GUI.Label(new Rect(r.x + shadowOffset.x, r.y + shadowOffset.y, r.width, r.height), StripColors(text), style);
            }
            style.normal.textColor = c;
            GUI.Label(r, text, style);
            style.normal.textColor = old;
        }

        /// <summary>The same text without colour tags (for shadows).</summary>
        public static string StripColors(string s)
        {
            if (s.IndexOf('<') < 0) return s;
            var sb = new System.Text.StringBuilder(s.Length);
            for (var i = 0; i < s.Length; i++)
            {
                if (s[i] == '<')
                {
                    var end = s.IndexOf('>', i);
                    var tag = end > i ? s.Substring(i, end - i + 1) : "";
                    if (tag.StartsWith("<color") || tag == "</color>") { i = end; continue; }
                }
                sb.Append(s[i]);
            }
            return sb.ToString();
        }

        /// <summary>A team's colour, as a small rounded square (with the team's colour name shown next to it wherever it matters).</summary>
        public static void Swatch(Rect r, int team)
        {
            Box(r, Palette.Team(team), r.width * 0.22f);
        }

        /// <summary>A player symbol (see <see cref="Symbols"/>) in a colour.</summary>
        public static void Symbol(Rect r, int symbol, Color c)
        {
            if (Event.current.type != EventType.Repaint) return;
            var old = GUI.color;
            GUI.color = c;
            GUI.DrawTexture(r, Symbols.Texture(symbol));
            GUI.color = old;
        }

        /// <summary>Ease-out curve (fast start, gentle stop) for 0..1.</summary>
        public static float EaseOut(float t) { t = Mathf.Clamp01(t); return 1f - (1f - t) * (1f - t) * (1f - t); }

        /// <summary>Overshoots a little before settling: the "pop" used on menus and cards.</summary>
        public static float EaseOutBack(float t)
        {
            t = Mathf.Clamp01(t);
            const float c1 = 1.70158f, c3 = c1 + 1f;
            return 1f + c3 * Mathf.Pow(t - 1f, 3f) + c1 * Mathf.Pow(t - 1f, 2f);
        }
    }
}
