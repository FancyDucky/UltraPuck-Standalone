using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace UltraPuck.Game
{
    /// <summary>
    /// On-screen controls for phones and handhelds (Android). They work as a pretend controller (<see cref="Pad"/>,
    /// an Input System <see cref="Gamepad"/>), so joining, the menus, matches and the card pick treat a thumb on the
    /// screen exactly like a controller: nothing else in the game needs to know about touch.
    /// <list type="bullet">
    /// <item>In a match: a move stick that appears where the left thumb lands (you aim where you move), and Shoot,
    /// Charge, Use (utility card) and Swap on the right, Pause top left. The buttons press whatever the controller
    /// bindings (Settings > Controls) say.</item>
    /// <item>Everywhere else: taps act as a mouse (a pretend <see cref="Mouse"/>, since Android gives the Input System
    /// no mouse for touches), plus OK and Back buttons bottom right (A and B) for the players screen and lobbies.</item>
    /// </list>
    /// <see cref="Settings.TouchControls"/>: Off, Auto (hidden while a real controller is connected, like a handheld's
    /// own buttons) or On. Only made on phones and tablets, or with env var ULTRAPUCK_TOUCH=1 (drawn, always on: for
    /// screenshot runs on Windows).
    /// </summary>
    internal sealed class TouchControls : MonoBehaviour
    {
        /// <summary>Set by GameRunner each frame: a match is being played on screen (not a menu or the card pick).</summary>
        public static bool Playing;

        /// <summary>ULTRAPUCK_TOUCH=1: made and drawn on any platform, whatever the setting (screenshots on Windows).</summary>
        public static readonly bool Forced = System.Environment.GetEnvironmentVariable("ULTRAPUCK_TOUCH") == "1";

        /// <summary>Can this device have touch controls at all (Settings > Controls shows the choice only then)?</summary>
        public static bool Possible { get { return Application.isMobilePlatform || Forced; } }

        /// <summary>The pretend controller (null where touch controls are not possible).</summary>
        public static Gamepad Pad { get; private set; }

        /// <summary>The on-screen controls are on right now (setting, and no real controller in Auto).</summary>
        public static bool Active { get; private set; }

        /// <summary>Screenshots: draw the stick pushed this way (canvas units, y down) and these buttons held.</summary>
        internal static Vector2? ShotStick;
        internal static int ShotHeld;

        private Mouse _mouse; // only on phones: Windows has a real one

        // ------------------------------------------------------------------ layout (a 720-high canvas, like Ui)

        private enum Btn { Shoot, Charge, Use, Swap, Pause, Ok, Back, Count }
        private static readonly string[] Names = { "SHOOT", "CHARGE", "USE", "SWAP", "II", "OK", "BACK" };
        private const float StickRange = 110f, StickBase = 130f, Knob = 56f;

        private static float _k = 1f, _w = 1280f;
        private static readonly Vector2 StickHome = new Vector2(220f, 720f - 210f);

        /// <summary>Where each button sits on the canvas (centre) and its radius; zero radius: not shown now.</summary>
        private static Vector3 Place(Btn b, bool playing)
        {
            var w = _w;
            if (playing)
                switch (b)
                {
                    case Btn.Shoot: return new Vector3(w - 150f, 720f - 150f, 80f);
                    case Btn.Charge: return new Vector3(w - 330f, 720f - 100f, 56f);
                    case Btn.Swap: return new Vector3(w - 320f, 720f - 270f, 50f);
                    case Btn.Use: return new Vector3(w - 150f, 720f - 340f, 56f);
                    case Btn.Pause: return new Vector3(64f, 64f, 40f);
                    default: return Vector3.zero;
                }
            switch (b)
            {
                // up the right edge: the bottom right is the now-playing pop-up's
                case Btn.Ok: return new Vector3(w - 80f, 330f, 52f);
                case Btn.Back: return new Vector3(w - 80f, 470f, 44f);
                default: return Vector3.zero;
            }
        }

        // ------------------------------------------------------------------ fingers

        private enum Role { None, Stick, Button, Mouse }
        private struct Finger { public int Id; public Role Role; public Btn Button; public Vector2 At; }
        private readonly Finger[] _fingers = new Finger[10];
        private int _fingerCount;
        private Vector2 _stickOrigin, _stick;
        private bool _stickDown;
        private readonly bool[] _held = new bool[(int)Btn.Count];

        public static void Attach(GameObject go)
        {
            if (!Possible) return;
            go.AddComponent<TouchControls>();
        }

        private void Awake()
        {
            Pad = InputSystem.AddDevice<Gamepad>("Touch controls");
            Active = true; // (the first Update takes it away again if it isn't wanted)
            if (Application.isMobilePlatform) _mouse = InputSystem.AddDevice<Mouse>("Touch screen");
            Debug.Log("Ultra Puck: touch controls ready (" + (Forced ? "ULTRAPUCK_TOUCH" : Application.platform.ToString()) + ")");
        }

        private void OnDestroy()
        {
            if (Pad != null && Pad.added) InputSystem.RemoveDevice(Pad);
            if (_mouse != null && _mouse.added) InputSystem.RemoveDevice(_mouse);
            Pad = null;
        }

        /// <summary>The setting, and in Auto: no real controller connected.</summary>
        private static bool Wanted()
        {
            if (Forced) return true;
            var mode = Settings.TouchControls;
            if (mode == 0) return false;
            if (mode == 2) return true;
            foreach (var g in Gamepad.all) if (g != Pad) return false; // Auto: a real controller is here
            return true;
        }

        private void Update()
        {
            var want = Wanted();
            if (want != Active)
            {
                Active = want;
                // away, the pretend controller can't join or press anything; back, its player takes it back (LocalPlayers.DeviceAdded)
                if (want && !Pad.added) InputSystem.AddDevice(Pad);
                if (!want && Pad.added) InputSystem.RemoveDevice(Pad);
                Debug.Log("Ultra Puck: touch controls " + (want ? "on" : "off"));
                ReleaseAll();
            }
            _k = Screen.height / 720f;
            _w = Screen.width / _k;
            ReadFingers();
            if (Active && Pad.added) SendPad();
        }

        private void ReleaseAll()
        {
            _fingerCount = 0;
            _stickDown = false;
            _stick = Vector2.zero;
            for (var i = 0; i < _held.Length; i++) _held[i] = false;
        }

        private static Vector2 Canvas(Vector2 screen) { return new Vector2(screen.x / _k, (Screen.height - screen.y) / _k); }

        private void ReadFingers()
        {
            var ts = Touchscreen.current;
            if (ts == null) return;
            var playing = Playing;
            for (var i = 0; i < _held.Length; i++) _held[i] = false;
            var mouseFinger = -1;
            var mouseAt = Vector2.zero;
            var touches = ts.touches;
            // fingers that have lifted go first
            for (var f = _fingerCount - 1; f >= 0; f--)
            {
                var still = false;
                for (var t = 0; t < touches.Count; t++)
                    if (touches[t].isInProgress && touches[t].touchId.ReadValue() == _fingers[f].Id) { still = true; break; }
                if (still) continue;
                if (_fingers[f].Role == Role.Stick) { _stickDown = false; _stick = Vector2.zero; }
                if (_fingers[f].Role == Role.Mouse) SendMouse(_fingers[f].At, false);
                _fingers[f] = _fingers[--_fingerCount];
            }
            for (var t = 0; t < touches.Count; t++)
            {
                var touch = touches[t];
                if (!touch.isInProgress) continue;
                var id = touch.touchId.ReadValue();
                var at = Canvas(touch.position.ReadValue());
                var f = Find(id);
                if (f < 0)
                {
                    if (_fingerCount >= _fingers.Length) continue;
                    f = _fingerCount++;
                    _fingers[f] = new Finger { Id = id, Role = NewRole(at, playing), At = at };
                    if (_fingers[f].Role == Role.Button) _fingers[f].Button = HitButton(at, playing);
                    if (_fingers[f].Role == Role.Stick)
                    {
                        _stickDown = true;
                        // the base where the thumb landed, kept fully on screen
                        _stickOrigin = new Vector2(Mathf.Clamp(at.x, StickBase, _w * 0.5f), Mathf.Clamp(at.y, StickBase, 720f - StickBase));
                    }
                }
                _fingers[f].At = at;
                switch (_fingers[f].Role)
                {
                    case Role.Stick:
                        var d = (at - _stickOrigin) / StickRange;
                        _stick = Vector2.ClampMagnitude(new Vector2(d.x, -d.y), 1f);
                        break;
                    case Role.Button: _held[(int)_fingers[f].Button] = true; break;
                    case Role.Mouse: mouseFinger = f; mouseAt = at; break;
                }
            }
            if (mouseFinger >= 0) SendMouse(mouseAt, true);
        }

        private int Find(int id)
        {
            for (var f = 0; f < _fingerCount; f++) if (_fingers[f].Id == id) return f;
            return -1;
        }

        private Role NewRole(Vector2 at, bool playing)
        {
            if (Active && HitButton(at, playing) != Btn.Count) return Role.Button;
            if (playing) return Active && at.x < _w * 0.5f ? Role.Stick : Role.None; // (no mouse while playing: a stray tap mustn't shoot)
            for (var f = 0; f < _fingerCount; f++) if (_fingers[f].Role == Role.Mouse) return Role.None; // one pointer
            return Role.Mouse;
        }

        private static Btn HitButton(Vector2 at, bool playing)
        {
            var best = Btn.Count;
            var bestD = float.MaxValue;
            for (var b = 0; b < (int)Btn.Count; b++)
            {
                var p = Place((Btn)b, playing);
                if (p.z <= 0f) continue;
                var d = Vector2.Distance(at, new Vector2(p.x, p.y));
                if (d < p.z * 1.2f && d < bestD) { best = (Btn)b; bestD = d; } // a little bigger than drawn: thumbs miss
            }
            return best;
        }

        private void SendMouse(Vector2 canvas, bool down)
        {
            if (_mouse == null) return;
            var state = new MouseState { position = new Vector2(canvas.x * _k, Screen.height - canvas.y * _k) };
            if (down) state = state.WithButton(MouseButton.Left);
            InputSystem.QueueStateEvent(_mouse, state);
            if (Mouse.current != _mouse) _mouse.MakeCurrent();
        }

        private void SendPad()
        {
            var playing = Playing;
            var stick = playing ? _stick : Vector2.zero;
            var state = new GamepadState { leftStick = stick, rightStick = stick }; // aim where you move
            if (playing)
            {
                Press(ref state, Controls.PadOf(Controls.Act.Shoot), _held[(int)Btn.Shoot]);
                Press(ref state, Controls.PadOf(Controls.Act.Charge), _held[(int)Btn.Charge]);
                Press(ref state, Controls.PadOf(Controls.Act.Utility), _held[(int)Btn.Use]);
                Press(ref state, Controls.PadOf(Controls.Act.Swap), _held[(int)Btn.Swap]);
                Press(ref state, Controls.Pad.Start, _held[(int)Btn.Pause]);
            }
            else
            {
                Press(ref state, Controls.Pad.South, _held[(int)Btn.Ok]);
                Press(ref state, Controls.Pad.East, _held[(int)Btn.Back]);
            }
            InputSystem.QueueStateEvent(Pad, state);
        }

        private static void Press(ref GamepadState s, Controls.Pad p, bool down)
        {
            if (!down) return;
            switch (p)
            {
                case Controls.Pad.South: s = s.WithButton(GamepadButton.South); break;
                case Controls.Pad.East: s = s.WithButton(GamepadButton.East); break;
                case Controls.Pad.West: s = s.WithButton(GamepadButton.West); break;
                case Controls.Pad.North: s = s.WithButton(GamepadButton.North); break;
                case Controls.Pad.LeftShoulder: s = s.WithButton(GamepadButton.LeftShoulder); break;
                case Controls.Pad.RightShoulder: s = s.WithButton(GamepadButton.RightShoulder); break;
                case Controls.Pad.LeftTrigger: s.leftTrigger = 1f; break;
                case Controls.Pad.RightTrigger: s.rightTrigger = 1f; break;
                case Controls.Pad.Select: s = s.WithButton(GamepadButton.Select); break;
                case Controls.Pad.Start: s = s.WithButton(GamepadButton.Start); break;
                case Controls.Pad.LeftStick: s = s.WithButton(GamepadButton.LeftStick); break;
                case Controls.Pad.RightStick: s = s.WithButton(GamepadButton.RightStick); break;
            }
        }

        // ------------------------------------------------------------------ drawing

        private void OnGUI()
        {
            if (!Active || Event.current.type != EventType.Repaint) return;
            GUI.depth = -100; // over the HUD and menus
            var old = GUI.matrix;
            _k = Screen.height / 720f;
            _w = Screen.width / _k;
            GUI.matrix = Matrix4x4.Scale(new Vector3(_k, _k, 1f));
            var playing = Playing;
            if (playing)
            {
                var stickDown = _stickDown || ShotStick.HasValue;
                var origin = _stickDown ? _stickOrigin : StickHome;
                var push = ShotStick ?? new Vector2(_stick.x, -_stick.y);
                Ui.Disc(Around(origin, StickBase), new Color(1f, 1f, 1f, stickDown ? 0.14f : 0.07f));
                Ui.Disc(Around(origin + push * StickRange, Knob), new Color(1f, 1f, 1f, stickDown ? 0.5f : 0.22f));
            }
            for (var b = 0; b < (int)Btn.Count; b++)
            {
                var p = Place((Btn)b, playing);
                if (p.z <= 0f) continue;
                var held = _held[b] || (ShotHeld & (1 << b)) != 0;
                var r = Around(new Vector2(p.x, p.y), p.z);
                Ui.Disc(r, new Color(1f, 1f, 1f, held ? 0.4f : 0.12f));
                var size = Mathf.RoundToInt(p.z * (Names[b].Length > 5 ? 0.3f : Names[b].Length > 2 ? 0.36f : 0.46f));
                Ui.Label(r, Names[b], Ui.Font(size, true, TextAnchor.MiddleCenter), new Color(1f, 1f, 1f, held ? 1f : 0.8f));
            }
            GUI.matrix = old;
        }

        private static Rect Around(Vector2 c, float radius) { return new Rect(c.x - radius, c.y - radius, radius * 2f, radius * 2f); }
    }
}
