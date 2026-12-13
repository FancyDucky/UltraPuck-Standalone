using System.Collections.Generic;
using UnityEngine;

namespace UltraPuck.Game
{
    /// <summary>
    /// How the Thruster card's flame looks. Plain settings, so the Thruster lab scene (<see cref="ThrusterLab"/>) can
    /// change them while it plays.
    /// </summary>
    public static class ThrusterLook
    {
        /// <summary>The flame effect (null: the game's own, Resources/Fx/Thruster, a copy of Cartoon FX "Fire Breath").</summary>
        public static GameObject Prefab;
        /// <summary>The flame's size, and how far behind the player's edge it sits (in player radii).</summary>
        public static float Scale = 0.45f, Behind = 0.9f;
        /// <summary>Recolours the flame (when <see cref="Tinted"/>), its white-hot middle only a little.</summary>
        public static Color Tint = new Color(0.3f, 0.6f, 1f, 1f);
        public static bool Tinted;
        /// <summary>How long the flame's smoke trail is (its puffs live this many times as long), and how much smoke (0: none).</summary>
        public static float SmokeLength = 1f, SmokeAmount = 1f;
        /// <summary>How far the fire (not the smoke) reaches out: its flames live this many times as long (1: as made).</summary>
        public static float FlameLength = 1f;
        /// <summary>How fast the flame plays (1: as made).</summary>
        public static float Speed = 1.4f;
        /// <summary>The whoosh when a thruster goes on (0: none).</summary>
        public static float Volume = 0.5f;
        /// <summary>The fire's light on the ice: its reach (units), brightness (0-1), flicker (0-1) and colour (the tint's when tinted).</summary>
        public static float GlowSize = 2.23f, GlowBrightness = 0.535f, GlowFlicker = 0.35f;
        public static Color GlowColour = new Color(1f, 0.55f, 0.18f, 1f);
        /// <summary>The shadow their body throws from the flame, out past them: how long (units) and how dark (0-1).</summary>
        public static float CastLength = 2.15f, CastDarkness = 0.077f;
        /// <summary>How brightly the side of their body facing the flame is lit (0-1).</summary>
        public static float RimBrightness = 0.504f;
        /// <summary>Bumped whenever a setting changes, so flames already burning are made again with it.</summary>
        public static int Version;
    }

    /// <summary>
    /// Draws the Thruster card's flame: while a thruster burns on a player, a fire jet sits behind them, pointing
    /// away from where it pushes them, and a whoosh plays as it goes on.
    /// </summary>
    internal sealed class ThrusterFx
    {
        private sealed class Flame
        {
            public GameObject Go; public ParticleSystem[] Parts; public int Version = -1; public bool On; public int Seen = -1;
            // the light it throws: a soft glow on the ice, faded in and out (Light), and the way it last pushed
            public GameObject Glow; public Material GlowMat; public float Light; public Vector2 Dir = Vector2.up;
            // the shadow their body throws from the flame, and the lit rim on the side facing it
            public GameObject Cast, Rim; public Mesh CastMesh; public Material CastMat, RimMat; public float RimFor = -1f;
        }
        private static Mesh _glowMesh;
        private readonly List<Flame> _flames = new List<Flame>();
        private GameObject _own;

        /// <summary>
        /// Player <paramref name="i"/> this frame: <paramref name="burning"/> (with a thruster pushing them along
        /// <paramref name="dir"/>), <paramref name="thrusts"/> thrusters had so far.
        /// </summary>
        public void Show(int i, PlayerView view, bool burning, Vector2 dir, float radius, int thrusts, Vector2 pos)
        {
            while (_flames.Count <= i) _flames.Add(new Flame());
            var f = _flames[i];
            var root = view != null ? view.Root.transform : null;
            Shine(i, f, view, burning, dir, radius);
            if (f.Seen >= 0 && thrusts > f.Seen && ThrusterLook.Volume > 0f)
                Sound.Play(Sfx.Launch, 0.35f * ThrusterLook.Volume, Random.Range(1.5f, 1.7f), Mathf.Clamp(pos.x / 20f, -0.7f, 0.7f));
            f.Seen = thrusts;
            if (root == null) return;
            if (f.Go != null && f.Version != ThrusterLook.Version) { Object.Destroy(f.Go); f.Go = null; }
            if (!burning)
            {
                // checked every frame, not only as it goes out: a flame switched off while hidden (knocked out, a
                // replay) must not light again when its player shows again
                if (f.Go != null && f.Parts != null)
                    foreach (var ps in f.Parts) if (ps != null && ps.isEmitting) ps.Stop(false, ParticleSystemStopBehavior.StopEmitting);
                f.On = false;
                return;
            }
            if (f.Go == null || f.Go.transform.parent != root)
            {
                if (f.Go != null) Object.Destroy(f.Go);
                f.Go = Make(root);
                f.Version = ThrusterLook.Version;
                f.On = true;
                if (f.Go == null) return;
                f.Parts = f.Go.GetComponentsInChildren<ParticleSystem>(true);
                foreach (var ps in f.Parts) ps.Play(false);
            }
            else if (!f.On)
            {
                foreach (var ps in f.Parts) if (ps != null) ps.Play(false);
                f.On = true;
            }
            // behind them, the jet pointing back (the pack's flame comes out along its +Z)
            var back = dir.sqrMagnitude > 0.0001f ? -dir.normalized : Vector2.down;
            f.Go.transform.position = root.position + (Vector3)(back * radius * ThrusterLook.Behind);
            f.Go.transform.rotation = Quaternion.LookRotation(new Vector3(back.x, back.y, 0f), Vector3.back);
        }

        /// <summary>
        /// The fire's light, faded in and out with it: a glow on the ice that falls off like light does (bright near the
        /// flame, a long soft edge), the player's body blocking it (a shadow thrown from the flame out past them, darkest
        /// at their edge), their lit side catching it (a warm rim on the body facing the flame), and their usual drop
        /// shadow nudged away from the flame.
        /// </summary>
        private void Shine(int i, Flame f, PlayerView view, bool burning, Vector2 dir, float radius)
        {
            if (view == null) return;
            if (burning && dir.sqrMagnitude > 0.0001f) f.Dir = dir.normalized;
            // (fades in quickly as it lights, out a little slower as it dies)
            f.Light = Mathf.MoveTowards(f.Light, burning ? 1f : 0f, Time.deltaTime / (burning ? 0.12f : 0.3f));
            view.ShadowFade(f.Light); // (the fire throws their shadow now: the usual one goes)
            var root = view.Root.transform;
            if (f.Light <= 0f)
            {
                if (f.Glow != null && f.Glow.activeSelf) { f.Glow.SetActive(false); f.Cast.SetActive(false); f.Rim.SetActive(false); }
                return;
            }
            if (f.Glow == null || f.Glow.transform.parent != root || !Mathf.Approximately(f.RimFor, radius))
            {
                if (f.Glow != null) { Object.Destroy(f.Glow); Object.Destroy(f.Cast); Object.Destroy(f.Rim); }
                if (_glowMesh == null) _glowMesh = Falloff();
                f.Glow = Draw.Make("ThrusterGlow", root, _glowMesh, 5).gameObject; // (on the ice, under everything on it)
                f.GlowMat = OwnMaterial(f.Glow);
                f.CastMesh = new Mesh();
                f.Cast = Draw.Make("ThrusterShadow", root, f.CastMesh, 6).gameObject; // (over the glow, under the body)
                f.CastMat = OwnMaterial(f.Cast);
                f.Rim = Draw.Make("ThrusterRim", root, RimMesh(radius), 14).gameObject; // (over the body)
                f.RimMat = OwnMaterial(f.Rim);
                f.RimFor = radius;
            }
            if (!f.Glow.activeSelf) { f.Glow.SetActive(true); f.Cast.SetActive(true); f.Rim.SetActive(true); }
            var flicker = 1f - ThrusterLook.GlowFlicker * Mathf.PerlinNoise(Time.time * 14f, i * 7.3f);
            var colour = ThrusterLook.Tinted ? ThrusterLook.Tint : ThrusterLook.GlowColour;
            var back = -f.Dir;
            var light = back * radius * (1f + ThrusterLook.Behind); // the flame, from their middle

            // the glow on the ice, centred on the flame (and wobbling with it a touch)
            var c = colour;
            c.a = Mathf.Clamp01(ThrusterLook.GlowBrightness * f.Light * flicker);
            f.GlowMat.color = c;
            var size = ThrusterLook.GlowSize * (0.9f + 0.1f * flicker);
            f.Glow.transform.localPosition = new Vector3(light.x, light.y, 0f);
            f.Glow.transform.localScale = new Vector3(size, size, 1f);

            // their body blocking it: from the two points where the flame's light just grazes them, out and away
            var d = light.magnitude;
            if (d > radius * 1.01f && ThrusterLook.CastLength > 0f)
            {
                var u = light / d;
                var spread = Mathf.Acos(radius / d);
                var t1 = Turn(u, spread) * radius;
                var t2 = Turn(u, -spread) * radius;
                var e1 = (t1 - light).normalized * ThrusterLook.CastLength;
                var e2 = (t2 - light).normalized * ThrusterLook.CastLength;
                _castV[0] = t1; _castV[1] = t2; _castV[2] = t2 + e2; _castV[3] = t1 + e1;
                f.CastMesh.Clear();
                f.CastMesh.SetVertices(_castV);
                f.CastMesh.SetColors(_castC);
                f.CastMesh.SetTriangles(CastTris, 0);
                var k = new Color(0f, 0f, 0f, Mathf.Clamp01(ThrusterLook.CastDarkness * f.Light * (0.85f + 0.15f * flicker)));
                f.CastMat.color = k;
            }
            else f.CastMat.color = Color.clear;

            // the side facing the flame lit up
            var rc = colour;
            rc.a = Mathf.Clamp01(ThrusterLook.RimBrightness * f.Light * flicker);
            f.RimMat.color = rc;
            f.Rim.transform.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(back.y, back.x) * Mathf.Rad2Deg);
        }

        private static readonly List<Vector3> _castV = new List<Vector3> { Vector3.zero, Vector3.zero, Vector3.zero, Vector3.zero };
        private static readonly List<Color> _castC = new List<Color> { Color.white, Color.white, new Color(1f, 1f, 1f, 0f), new Color(1f, 1f, 1f, 0f) };
        private static readonly int[] CastTris = { 0, 1, 2, 0, 2, 3, 0, 2, 1, 0, 3, 2 }; // (both windings: it's seen whichever way it turns)

        private static Vector2 Turn(Vector2 v, float a)
        {
            float cs = Mathf.Cos(a), sn = Mathf.Sin(a);
            return new Vector2(v.x * cs - v.y * sn, v.x * sn + v.y * cs);
        }

        private static Material OwnMaterial(GameObject go)
        {
            var r = go.GetComponent<MeshRenderer>();
            var m = new Material(r.sharedMaterial);
            r.sharedMaterial = m;
            return m;
        }

        /// <summary>A disc of radius 1, white, its alpha falling off like light: strong in the middle, a long soft fade.</summary>
        private static Mesh Falloff()
        {
            const int rings = 10, segs = 48;
            var v = new List<Vector3> { Vector3.zero };
            var col = new List<Color> { Color.white };
            var t = new List<int>();
            for (var r = 1; r <= rings; r++)
            {
                var d = r / (float)rings;
                var a = Mathf.Pow(1f - d, 2.2f);
                for (var s = 0; s < segs; s++)
                {
                    var ang = s * Mathf.PI * 2f / segs;
                    v.Add(new Vector3(Mathf.Cos(ang), Mathf.Sin(ang), 0f) * d);
                    col.Add(new Color(1f, 1f, 1f, a));
                }
            }
            for (var s = 0; s < segs; s++) { t.Add(0); t.Add(1 + (s + 1) % segs); t.Add(1 + s); }
            for (var r = 1; r < rings; r++)
                for (var s = 0; s < segs; s++)
                {
                    int a0 = 1 + (r - 1) * segs + s, a1 = 1 + (r - 1) * segs + (s + 1) % segs;
                    int b0 = a0 + segs, b1 = a1 + segs;
                    t.Add(a0); t.Add(a1); t.Add(b1);
                    t.Add(a0); t.Add(b1); t.Add(b0);
                }
            var m = new Mesh();
            m.SetVertices(v); m.SetColors(col); m.SetTriangles(t, 0);
            return m;
        }

        /// <summary>
        /// The lit side of a body of <paramref name="radius"/>: a band just inside its edge, facing +X (turned to face
        /// the flame), brightest at the edge and in the middle, fading towards the body's middle and round the sides.
        /// </summary>
        private static Mesh RimMesh(float radius)
        {
            const int segs = 24;
            const float half = 75f * Mathf.Deg2Rad;
            var v = new List<Vector3>();
            var col = new List<Color>();
            var t = new List<int>();
            for (var s = 0; s <= segs; s++)
            {
                var k = s / (float)segs;
                var ang = Mathf.Lerp(-half, half, k);
                var d = new Vector3(Mathf.Cos(ang), Mathf.Sin(ang), 0f);
                var a = Mathf.Sin(k * Mathf.PI); // (fading round the sides)
                v.Add(d * radius * 0.45f); col.Add(new Color(1f, 1f, 1f, 0f));
                v.Add(d * radius * 1.0f); col.Add(new Color(1f, 1f, 1f, a));
                if (s > 0)
                {
                    var i = s * 2;
                    t.Add(i - 2); t.Add(i + 1); t.Add(i - 1);
                    t.Add(i - 2); t.Add(i); t.Add(i + 1);
                    t.Add(i - 2); t.Add(i - 1); t.Add(i + 1);
                    t.Add(i - 2); t.Add(i + 1); t.Add(i);
                }
            }
            var m = new Mesh();
            m.SetVertices(v); m.SetColors(col); m.SetTriangles(t, 0);
            return m;
        }

        private GameObject Make(Transform root)
        {
            var prefab = ThrusterLook.Prefab;
            if (prefab == null)
            {
                if (_own == null) _own = Resources.Load<GameObject>("Fx/Thruster");
                prefab = _own;
            }
            if (prefab == null) return null;
            var go = Object.Instantiate(prefab, root, false);
            go.transform.localScale = Vector3.one * ThrusterLook.Scale;
            // (the pack's clean-up script would delete it once a stopped flame dies out: this one is kept and lit again)
            foreach (var b in go.GetComponentsInChildren<MonoBehaviour>(true)) if (b.GetType().Name == "CFXR_Effect") Object.Destroy(b);
            foreach (var l in go.GetComponentsInChildren<Light>(true)) l.enabled = false; // (the game is unlit)
            foreach (var r in go.GetComponentsInChildren<ParticleSystemRenderer>(true)) r.sortingOrder = 30;
            foreach (var ps in go.GetComponentsInChildren<ParticleSystem>(true))
            {
                var main = ps.main;
                main.loop = true;
                main.playOnAwake = false; // (only lit by Show: otherwise a stopped flame lights again whenever its player is shown again)
                // (the pack's fire rises up the screen by its own gravity: right for a flame pointing north, but one
                // pointing south curled back into the player, so it goes the way the jet points instead)
                main.gravityModifier = 0f;
                main.simulationSpeed = ThrusterLook.Speed;
                if (ps.gameObject.name.IndexOf("Smoke", System.StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    // the smoke: left behind on the ice as they go (a trail, longer the longer its puffs live), as much as asked
                    main.simulationSpace = ParticleSystemSimulationSpace.World;
                    main.startLifetimeMultiplier *= Mathf.Max(0.05f, ThrusterLook.SmokeLength);
                    var em = ps.emission;
                    if (ThrusterLook.SmokeAmount <= 0f) em.enabled = false;
                    else em.rateOverTimeMultiplier *= ThrusterLook.SmokeAmount;
                }
                else main.startLifetimeMultiplier *= Mathf.Max(0.05f, ThrusterLook.FlameLength); // (the fire: longer-lived flames fly further out)
                // (the fire's shader multiplies its colour by 8, so a gentle tint would wash out to white: this one
                // recolours the white-hot parts most of the way too)
                if (ThrusterLook.Tinted) Effects.TintTo(ps, ThrusterLook.Tint, 0.25f);
            }
            return go;
        }
    }
}
