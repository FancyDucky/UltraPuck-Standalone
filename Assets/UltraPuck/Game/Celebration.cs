using System.Collections.Generic;
using UnityEngine;

namespace UltraPuck.Game
{
    /// <summary>
    /// The match is won: confetti in the winning team's colours falls from the top of the screen, and fireworks go
    /// up from the bottom and burst. Drawn over the game (under the menus) in screen space, so it looks the same
    /// whatever the camera does. <see cref="Begin"/> starts it; it ends by itself.
    /// </summary>
    internal sealed class Celebration : MonoBehaviour
    {
        private sealed class Bit
        {
            public Vector2 Pos, Vel;
            public float Rot, Spin, Flip, FlipSpeed, W, H, Age, Life, Sway;
            public Color Colour;
        }

        private sealed class Rocket
        {
            public Vector2 Pos, Vel;
            public float BurstY;
            public Color Colour;
            public readonly List<Vector2> Trail = new List<Vector2>();
        }

        private sealed class Spark
        {
            public Vector2 Pos, Vel;
            public float Age, Life, Size;
            public Color Colour;
        }

        private readonly List<Bit> _confetti = new List<Bit>();
        private readonly List<Rocket> _rockets = new List<Rocket>();
        private readonly List<Spark> _sparks = new List<Spark>();
        private readonly List<Vector3> _flashes = new List<Vector3>(); // x, y, age
        private Color[] _colours = { Color.white };

        /// <summary>
        /// Experimental FX: plays the Cartoon FX pack's firework (in the game world, at a point, a size, a colour)
        /// where a rocket bursts, in place of the drawn sparks. Set by the GameRunner.
        /// </summary>
        public System.Action<Vector2, float, Color> PackBurst;
        private float _startedAt = -100f, _nextRocket;

        /// <summary>How long confetti keeps falling, and fireworks keep going up.</summary>
        public const float ConfettiFor = 7f, FireworksFor = 6.5f;

        public bool Active { get { return Time.unscaledTime - _startedAt < ConfettiFor || _confetti.Count > 0 || _rockets.Count > 0 || _sparks.Count > 0; } }

        /// <summary>Start the celebration in <paramref name="team"/>'s colours.</summary>
        public void Begin(Color team)
        {
            _colours = new[]
            {
                team, team, Color.Lerp(team, Color.white, 0.45f), Color.Lerp(team, Color.black, 0.3f),
                Color.white, new Color(1f, 0.85f, 0.35f), // (a little white and gold through it)
            };
            _startedAt = Time.unscaledTime;
            _nextRocket = _startedAt + 0.15f;
            // a first big handful, already spread over the top of the screen
            for (var k = 0; k < 90; k++) AddConfetti(Random.Range(-Ui.H * 0.5f, 0f));
        }

        /// <summary>Clear it all away at once (leaving the match).</summary>
        public void Stop()
        {
            _startedAt = -100f;
            _confetti.Clear(); _rockets.Clear(); _sparks.Clear(); _flashes.Clear();
        }

        private Color Pick() { return _colours[Random.Range(0, _colours.Length)]; }

        private void AddConfetti(float y)
        {
            var w = Mathf.Max(Ui.W, 1f);
            _confetti.Add(new Bit
            {
                Pos = new Vector2(Random.Range(-20f, w + 20f), y - Random.Range(10f, 60f)),
                Vel = new Vector2(Random.Range(-40f, 40f), Random.Range(60f, 160f)),
                Rot = Random.Range(0f, 360f), Spin = Random.Range(-260f, 260f),
                Flip = Random.Range(0f, 6.3f), FlipSpeed = Random.Range(4f, 11f),
                W = Random.Range(7f, 13f), H = Random.Range(10f, 19f),
                Life = Random.Range(5f, 8f), Sway = Random.Range(0f, 6.3f),
                Colour = Pick(),
            });
        }

        private void Update()
        {
            var dt = Mathf.Min(Time.unscaledDeltaTime, 1f / 20f);
            var t = Time.unscaledTime - _startedAt;
            if (Ui.W <= 0f) return;
            // confetti: a steady fall from the top while it lasts (thinning out at the end)
            if (t < ConfettiFor)
            {
                var rate = Mathf.Lerp(70f, 10f, t / ConfettiFor);
                var n = Mathf.FloorToInt(rate * dt + Random.value);
                for (var k = 0; k < n && _confetti.Count < 320; k++) AddConfetti(0f);
            }
            for (var k = _confetti.Count - 1; k >= 0; k--)
            {
                var c = _confetti[k];
                c.Age += dt;
                c.Vel.y = Mathf.MoveTowards(c.Vel.y, 120f, 160f * dt);    // falls at a gentle steady pace
                c.Vel.x *= 1f - 0.8f * dt;
                c.Pos += c.Vel * dt + new Vector2(Mathf.Sin(c.Age * 2.4f + c.Sway) * 38f * dt, 0f); // flutters side to side
                c.Rot += c.Spin * dt;
                c.Flip += c.FlipSpeed * dt;
                if (c.Pos.y > Ui.H + 40f || c.Age > c.Life) _confetti.RemoveAt(k);
            }
            // fireworks: rockets up from the bottom, every half second or so
            if (t < FireworksFor && Time.unscaledTime >= _nextRocket)
            {
                _nextRocket = Time.unscaledTime + Random.Range(0.3f, 0.7f);
                var x = Random.Range(Ui.W * 0.12f, Ui.W * 0.88f);
                _rockets.Add(new Rocket
                {
                    Pos = new Vector2(x, Ui.H + 10f),
                    Vel = new Vector2(Random.Range(-60f, 60f), -Random.Range(620f, 820f)),
                    BurstY = Random.Range(Ui.H * 0.12f, Ui.H * 0.45f),
                    Colour = Pick(),
                });
                Sound.Play(Sfx.Shoot, 0.12f, 1.7f, Mathf.Clamp((x / Ui.W - 0.5f) * 1.4f, -0.7f, 0.7f));
            }
            for (var k = _rockets.Count - 1; k >= 0; k--)
            {
                var r = _rockets[k];
                r.Vel.y += 260f * dt;
                r.Pos += r.Vel * dt;
                r.Trail.Add(r.Pos);
                if (r.Trail.Count > 10) r.Trail.RemoveAt(0);
                if (r.Pos.y > r.BurstY && r.Vel.y < -120f) continue;
                Burst(r.Pos, r.Colour);
                _rockets.RemoveAt(k);
            }
            for (var k = _sparks.Count - 1; k >= 0; k--)
            {
                var s = _sparks[k];
                s.Age += dt;
                s.Vel *= 1f - 1.6f * dt;
                s.Vel.y += 120f * dt;
                s.Pos += s.Vel * dt;
                if (s.Age > s.Life) _sparks.RemoveAt(k);
            }
            for (var k = _flashes.Count - 1; k >= 0; k--)
            {
                var f = _flashes[k];
                f.z += dt;
                if (f.z > 0.35f) _flashes.RemoveAt(k); else _flashes[k] = f;
            }
        }

        private void Burst(Vector2 at, Color colour)
        {
            var cam = Camera.main;
            if (Settings.ExperimentalFx && PackBurst != null && cam != null && cam.orthographic)
            {
                // the burst's screen point (UI units, y down) in the world, sized to about the drawn burst's spread
                var k = Screen.height / 720f * Settings.UiScale;
                var world = cam.ScreenToWorldPoint(new Vector3(at.x * k, Screen.height - at.y * k, 0f));
                var worldPerUi = 2f * cam.orthographicSize * k / Mathf.Max(1f, Screen.height);
                PackBurst(new Vector2(world.x, world.y), Mathf.Clamp(160f * worldPerUi / 3f, 0.6f, 6f), colour);
                _flashes.Add(new Vector3(at.x, at.y, 0f));
                Sound.Play(Sfx.BigHit, 0.16f, Random.Range(0.55f, 0.75f), Mathf.Clamp((at.x / Ui.W - 0.5f) * 1.4f, -0.7f, 0.7f));
                return;
            }
            var n = Random.Range(42, 64);
            var speed = Random.Range(240f, 360f);
            var second = Random.value < 0.5f ? Color.white : Pick();
            for (var k = 0; k < n; k++)
            {
                var a = (k + Random.value * 0.5f) / n * Mathf.PI * 2f;
                var sp = speed * Random.Range(0.75f, 1.05f);
                _sparks.Add(new Spark
                {
                    Pos = at, Vel = new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * sp,
                    Life = Random.Range(0.9f, 1.5f), Size = Random.Range(4f, 7f),
                    Colour = k % 4 == 0 ? second : colour,
                });
            }
            _flashes.Add(new Vector3(at.x, at.y, 0f));
            Sound.Play(Sfx.BigHit, 0.16f, Random.Range(0.55f, 0.75f), Mathf.Clamp((at.x / Ui.W - 0.5f) * 1.4f, -0.7f, 0.7f));
        }

        private void OnGUI()
        {
            if (_confetti.Count == 0 && _rockets.Count == 0 && _sparks.Count == 0 && _flashes.Count == 0) return;
            if (Event.current.type != EventType.Repaint) return;
            GUI.depth = 4; // over the game and its HUD, under the menus and the card screen
            Ui.Begin();
            var saved = GUI.matrix;
            // fireworks first (behind the confetti)
            foreach (var f in _flashes)
            {
                var a = 1f - f.z / 0.35f;
                var size = 40f + f.z * 260f;
                Ui.Disc(new Rect(f.x - size / 2f, f.y - size / 2f, size, size), new Color(1f, 1f, 1f, 0.35f * a));
            }
            foreach (var r in _rockets)
                for (var k = 0; k < r.Trail.Count; k++)
                {
                    var a = (k + 1f) / r.Trail.Count;
                    var size = 2f + 4f * a;
                    var p = r.Trail[k];
                    Ui.Disc(new Rect(p.x - size / 2f, p.y - size / 2f, size, size), new Color(Mathf.Lerp(1f, r.Colour.r, 0.4f), Mathf.Lerp(0.9f, r.Colour.g, 0.4f), Mathf.Lerp(0.6f, r.Colour.b, 0.4f), a));
                }
            foreach (var s in _sparks)
            {
                var a = 1f - s.Age / s.Life;
                var size = s.Size * (0.6f + 0.4f * a);
                var c = s.Colour;
                // twinkle as they fade
                c.a = a * (a < 0.4f ? 0.6f + 0.4f * Mathf.Sin(s.Age * 40f + s.Pos.x) : 1f);
                Ui.Disc(new Rect(s.Pos.x - size / 2f, s.Pos.y - size / 2f, size, size), c);
            }
            // confetti: little turning, flipping rectangles
            foreach (var c in _confetti)
            {
                var fade = Mathf.Clamp01((c.Life - c.Age) / 0.6f);
                var flip = Mathf.Abs(Mathf.Cos(c.Flip));
                var w = c.W * Mathf.Max(0.15f, flip);
                var col = Color.Lerp(c.Colour * 0.65f, c.Colour, flip);
                col.a = fade;
                var at = new Vector3(c.Pos.x, c.Pos.y, 0f);
                GUI.matrix = saved * Matrix4x4.Translate(at) * Matrix4x4.Rotate(Quaternion.Euler(0f, 0f, c.Rot)) * Matrix4x4.Translate(-at);
                Ui.Box(new Rect(c.Pos.x - w / 2f, c.Pos.y - c.H / 2f, w, c.H), col, 1.5f);
            }
            GUI.matrix = saved;
        }
    }
}
