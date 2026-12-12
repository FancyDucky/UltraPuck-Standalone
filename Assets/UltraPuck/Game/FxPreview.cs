using UnityEngine;

namespace UltraPuck.Game
{
    /// <summary>
    /// Editor-only helper for choosing effects (Ultra Puck > FX preview): plays particle effects side by side (a row,
    /// or a grid with <see cref="Columns"/>), over and over, seen from above as in a match, each next to a player-sized
    /// disc and named underneath. Nothing plays by itself: click an effect's disc to play it, and click it again while
    /// it's playing to cut it off and start it over; right-click it to stop it. In Play mode: WASD / arrow keys or a
    /// right-drag (away from the discs) move the view, the
    /// mouse wheel zooms, Space plays every effect. Never used by the game.
    /// </summary>
    public sealed class FxPreview : MonoBehaviour
    {
        public GameObject[] Prefabs = new GameObject[0];
        public string[] Names = new string[0];
        /// <summary>Per effect: lay it flat towards the camera (for effects made to lie on a 3D floor).</summary>
        public bool[] Flat = new bool[0];
        /// <summary>
        /// Per effect: turn it for the game's view. The pack's effects are made for a world whose floor is flat with
        /// up along +Y; the rink is the X-Y plane seen from -Z, so "up" has to point at the camera (-Z) and the
        /// floor's far direction (+Z) up the screen (+Y): a turn of -90 degrees round X, on top of the effect's own.
        /// </summary>
        public bool[] Turn = new bool[0];
        public float Spacing = 4f, Every = 1.6f, Size = 1f;
        /// <summary>Effects per row (0: all in one row).</summary>
        public int Columns;

        private bool[] _looping = new bool[0];
        private GameObject[] _kept = new GameObject[0];
        private Vector3 _dragFrom;
        private bool _dragging;

        /// <summary>Where effect <paramref name="i"/> plays.</summary>
        public Vector3 Spot(int i)
        {
            var cols = Columns > 0 ? Mathf.Min(Columns, Prefabs.Length) : Prefabs.Length;
            cols = Mathf.Max(1, cols);
            var rows = Mathf.Max(1, (Prefabs.Length + cols - 1) / cols);
            var c = i % cols;
            var r = i / cols;
            return new Vector3((c - (cols - 1) * 0.5f) * Spacing, ((rows - 1) * 0.5f - r) * Spacing, 0f);
        }

        private void Start()
        {
            _looping = new bool[Prefabs.Length];
            _kept = new GameObject[Prefabs.Length];
            for (var i = 0; i < Prefabs.Length; i++)
            {
                if (Prefabs[i] == null) continue;
                foreach (var ps in Prefabs[i].GetComponentsInChildren<ParticleSystem>(true))
                    if (ps.main.loop) _looping[i] = true;
            }
        }

        /// <summary>Starts effect <paramref name="i"/> once at its spot (also used by the editor's pictures of the grid).</summary>
        public GameObject Play(int i)
        {
            var go = Instantiate(Prefabs[i], Spot(i), Prefabs[i].transform.rotation);
            if (i < Flat.Length && Flat[i]) go.transform.rotation = Quaternion.identity;
            go.transform.rotation = Quaternion.Euler(Angles[AngleOf(i)]) * go.transform.rotation;
            go.transform.localScale = Vector3.one * Size;
            foreach (var l in go.GetComponentsInChildren<Light>(true)) l.enabled = false; // (as in the game, which is unlit)
            return go;
        }

        /// <summary>The angles R steps through (on top of the effect's own), and what each is called on screen.</summary>
        private static readonly Vector3[] Angles = { new Vector3(-90f, 0f, 0f), Vector3.zero, new Vector3(90f, 0f, 0f), new Vector3(0f, 90f, 0f) };
        private static readonly string[] AngleNames = { "X -90", "as made", "X +90", "Y +90" };
        private int[] _angle = new int[0];

        /// <summary>Which of <see cref="Angles"/> effect <paramref name="i"/> plays at (R on its disc changes it).</summary>
        private int AngleOf(int i)
        {
            if (i < _angle.Length && _angle[i] >= 0) return _angle[i];
            return i < Turn.Length && Turn[i] ? 0 : 1;
        }

        /// <summary>Where effect <paramref name="i"/>'s player-sized disc sits (clicking it plays the effect).</summary>
        public Vector3 DiscSpot(int i) { return Spot(i) + new Vector3(-1.2f, 0f, 0f); }

        private void Update()
        {
            Steer();
            var kb = UnityEngine.InputSystem.Keyboard.current;
            if (kb != null && kb.spaceKey.wasPressedThisFrame)
                for (var i = 0; i < Prefabs.Length; i++) Restart(i);
            var mouse = UnityEngine.InputSystem.Mouse.current;
            var cam = Camera.main;
            if (mouse == null || cam == null) return;
            if (kb != null && kb.rKey.wasPressedThisFrame)
            {
                // R on a disc: play that effect at the next angle
                var turn = DiscAt(cam.ScreenToWorldPoint(mouse.position.ReadValue()));
                if (turn >= 0)
                {
                    if (_angle.Length != Prefabs.Length)
                    {
                        var was = _angle.Length;
                        System.Array.Resize(ref _angle, Prefabs.Length);
                        for (var k = was; k < _angle.Length; k++) _angle[k] = -1;
                    }
                    _angle[turn] = (AngleOf(turn) + 1) % Angles.Length;
                    Restart(turn);
                }
            }
            var left = mouse.leftButton.wasPressedThisFrame;
            var right = mouse.rightButton.wasPressedThisFrame;
            if (!left && !right) return;
            var hit = DiscAt(cam.ScreenToWorldPoint(mouse.position.ReadValue()));
            if (hit < 0) return;
            if (left) Restart(hit);
            else { Stop(hit); _dragging = false; } // (a right-click on a disc stops it rather than starting a drag)
        }

        /// <summary>The disc under a world point (a little bigger than it's drawn, so it's easy to hit), or -1.</summary>
        private int DiscAt(Vector3 at)
        {
            for (var i = 0; i < Prefabs.Length; i++)
            {
                var d = DiscSpot(i);
                if (new Vector2(at.x - d.x, at.y - d.y).sqrMagnitude <= 0.7f * 0.7f) return i;
            }
            return -1;
        }

        /// <summary>Stops effect <paramref name="i"/> at once, if it's playing.</summary>
        private void Stop(int i)
        {
            if (i >= _kept.Length || _kept[i] == null) return;
            Destroy(_kept[i]);
            _kept[i] = null;
        }

        /// <summary>Cuts effect <paramref name="i"/> off if it's still playing and starts it from the beginning.</summary>
        private void Restart(int i)
        {
            if (i >= Prefabs.Length || Prefabs[i] == null) return;
            if (_kept.Length != Prefabs.Length) System.Array.Resize(ref _kept, Prefabs.Length);
            if (_kept[i] != null) Destroy(_kept[i]);
            _kept[i] = Play(i);
            // a one-off clears itself; this is a backstop (a loop keeps going until it's clicked again)
            if (i >= _looping.Length || !_looping[i]) Destroy(_kept[i], 8f);
        }

        /// <summary>Move and zoom the view (Play mode).</summary>
        private void Steer()
        {
            var cam = Camera.main;
            if (cam == null) return;
            var kb = UnityEngine.InputSystem.Keyboard.current;
            var mouse = UnityEngine.InputSystem.Mouse.current;
            var move = Vector2.zero;
            if (kb != null)
            {
                if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) move.x -= 1f;
                if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) move.x += 1f;
                if (kb.sKey.isPressed || kb.downArrowKey.isPressed) move.y -= 1f;
                if (kb.wKey.isPressed || kb.upArrowKey.isPressed) move.y += 1f;
            }
            cam.transform.position += (Vector3)(move * cam.orthographicSize * 1.2f * Time.unscaledDeltaTime);
            if (mouse == null) return;
            var scroll = mouse.scroll.ReadValue().y;
            if (scroll != 0f) cam.orthographicSize = Mathf.Clamp(cam.orthographicSize * (scroll > 0f ? 0.88f : 1.14f), 1.5f, 60f);
            var at = cam.ScreenToWorldPoint(mouse.position.ReadValue());
            if (mouse.rightButton.wasPressedThisFrame) { _dragFrom = at; _dragging = true; }
            else if (mouse.rightButton.isPressed && _dragging) cam.transform.position += new Vector3(_dragFrom.x - at.x, _dragFrom.y - at.y, 0f);
        }

        private void OnGUI()
        {
            var cam = Camera.main;
            if (cam == null) return;
            // (names shrink as the view zooms out, so a grid of them stays readable)
            var size = Mathf.RoundToInt(Mathf.Clamp(36f / cam.orthographicSize * Screen.height / 540f, 9f, 20f));
            var style = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.UpperCenter, fontSize = size, wordWrap = true };
            var wide = Spacing / (cam.orthographicSize * 2f) * Screen.height;
            for (var i = 0; i < Prefabs.Length; i++)
            {
                var p = cam.WorldToScreenPoint(Spot(i) + new Vector3(0f, -Spacing * 0.36f, 0f));
                var label = i < Names.Length ? Names[i] : "";
                if (i < _angle.Length && _angle[i] >= 0) label += "\n(turned: " + AngleNames[_angle[i]] + ")";
                GUI.Label(new Rect(p.x - wide / 2f, Screen.height - p.y, wide, size * 4f), label, style);
            }
            if (Columns > 0) GUI.Label(new Rect(10f, 10f, 900f, 24f), "WASD / arrows or right-drag: move   Wheel: zoom   Left-click a disc: play it (again)   Right-click a disc: stop it   R on a disc: turn it   Space: play every effect");
        }
    }
}
