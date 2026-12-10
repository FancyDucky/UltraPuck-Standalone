using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UltraPuck.Core;

namespace UltraPuck.Tests
{
    /// <summary>
    /// Bots on random rinks find their way round the walls out on the ice (<see cref="BotPaths"/>), instead of skating
    /// into a wall at a puck on the other side of it.
    /// </summary>
    public class BotPathTests
    {
        private const int TicksPerSecond = 120;

        private static void Play(GameState s) { s.Phase = Phase.Play; s.PhaseTime = Fix.Zero; }

        private static Vector2 V(FixVec2 p) { return new Vector2(p.X.ToFloat(), p.Y.ToFloat()); }

        /// <summary>How far <paramref name="p"/> is from the nearest wall's line.</summary>
        private static Fix Clearance(MapDef m, FixVec2 p)
        {
            var best = Fix.FromInt(1000);
            foreach (var w in m.Segments) best = Fix.Min(best, (p - BotPaths.Closest(p, w.A, w.B)).Length);
            return best;
        }

        private static bool NearANet(MapDef m, FixVec2 p)
        {
            foreach (var g in m.Goals) if (g.Touches(p, Fix.FromInt(3))) return true;
            return false;
        }

        /// <summary>
        /// For every wall out on the ice (not the boards, not a net) on the first random rinks that have them: a bot just
        /// behind the middle of the wall, the loose puck just in front of it. Each one gets to the puck, in good time.
        /// </summary>
        [Test, Timeout(120000)]
        public void ABotBehindAWallGoesRoundItToThePuck()
        {
            int cases = 0, lanes = 0, islands = 0, worst = 0;
            var slow = new List<string>();
            for (var seed = 1; seed <= 400 && cases < 24; seed++)
            {
                var map = RinkGen.Make(seed);
                var boards = -1;
                for (var w = 0; w < map.WallLines.Count; w++) if (map.WallClosed[w]) { boards = w; break; }
                for (var w = 0; w < map.WallLines.Count && cases < 24; w++)
                {
                    if (w == boards) continue;
                    var pts = map.WallLines[w];
                    var closed = map.WallClosed[w];
                    FixVec2 mid, across;
                    Fix behind, ahead;
                    if (closed)
                    {
                        // an island or pillar: behind it is above it, the puck below it (from its middle, past its edges)
                        FixVec2 lo = pts[0], hi = pts[0];
                        foreach (var p in pts) { lo = new FixVec2(Fix.Min(lo.X, p.X), Fix.Min(lo.Y, p.Y)); hi = new FixVec2(Fix.Max(hi.X, p.X), Fix.Max(hi.Y, p.Y)); }
                        if (hi.X - lo.X < Fix.FromInt(3)) continue; // (small posts: going round one is easy; islands are the test)
                        mid = (lo + hi) * Fix.Half;
                        across = new FixVec2(Fix.Zero, Fix.One);
                        behind = (hi.Y - lo.Y) * Fix.Half + Fix.Ratio(3, 2);
                        ahead = (hi.Y - lo.Y) * Fix.Half + Fix.Ratio(5, 2);
                    }
                    else
                    {
                        if (pts.Length != 2) continue;
                        var d = pts[1] - pts[0];
                        if (d.Length < Fix.FromInt(3)) continue; // (stubs and deflectors are short: a long wall is the test)
                        mid = (pts[0] + pts[1]) * Fix.Half;
                        across = new FixVec2(-d.Y, d.X).Normalized;
                        // "behind": the side away from the middle of the rink (a side lane, between the wall and the boards)
                        if (FixVec2.Dot(across, mid) < Fix.Zero) across = -across;
                        behind = Fix.Ratio(3, 2);
                        ahead = Fix.Ratio(5, 2);
                    }
                    var botAt = mid + across * behind;
                    var puckAt = mid - across * ahead;
                    var safe = Fix.Ratio(11, 10);
                    if (!map.Inside(botAt) || !map.Inside(puckAt) || Clearance(map, botAt) < safe || Clearance(map, puckAt) < safe
                        || NearANet(map, botAt) || NearANet(map, puckAt)) continue;
                    Assert.IsTrue(map.Blocked(botAt, puckAt), "the wall is between them (seed " + seed + ")");
                    cases++;
                    if (closed) islands++; else lanes++;

                    var sim = new Simulation(map, Tuning.ForFreePlay());
                    var s = sim.NewGame(new[] { 0 }, (uint)seed, new[] { true });
                    Play(s);
                    s.Players[0].Pos = botAt;
                    s.Players[0].Vel = FixVec2.Zero;
                    s.Carrier = -1;
                    s.PuckPos = puckAt;
                    s.PuckVel = FixVec2.Zero;
                    var got = -1;
                    var trail = new List<FixVec2> { botAt };
                    for (var t = 0; t < 8 * TicksPerSecond; t++)
                    {
                        if (s.Carrier < 0) { s.PuckPos = puckAt; s.PuckVel = FixVec2.Zero; } // (the puck waits there)
                        sim.Step(s, sim.Route(s, new PlayerInput[1]));
                        trail.Add(s.Players[0].Pos);
                        if (s.Carrier == 0) { got = t; break; }
                    }
                    Picture(map, trail, puckAt, "seed" + seed + "-" + (closed ? "island" : "wall") + w);
                    var what = (closed ? "island" : "wall") + " on seed " + seed + " (bot " + botAt + ", puck " + puckAt + ")";
                    Assert.GreaterOrEqual(got, 0, "the bot got round the " + what + " to the puck within 8 s; it ended at " + s.Players[0].Pos);
                    worst = System.Math.Max(worst, got);
                    if (got > 4 * TicksPerSecond) slow.Add(what + ": " + (got / (double)TicksPerSecond).ToString("0.0") + " s");
                }
            }
            TestContext.WriteLine(cases + " walls (" + lanes + " long walls, " + islands + " islands), slowest " + (worst / (double)TicksPerSecond).ToString("0.0") + " s");
            foreach (var w in slow) TestContext.WriteLine("  slow: " + w);
            Assert.Greater(lanes, 3, "some side-lane walls were tried");
            Assert.Greater(islands, 1, "some islands were tried");
        }

        /// <summary>
        /// With ULTRAPUCK_BOTPATHS set to a folder: a picture of the rink (walls white, nets orange, the waypoints grey)
        /// and the way the bot skated (green, from its start to where it took the puck, red).
        /// </summary>
        private static void Picture(MapDef map, List<FixVec2> trail, FixVec2 puck, string name)
        {
            var folder = System.Environment.GetEnvironmentVariable("ULTRAPUCK_BOTPATHS");
            if (string.IsNullOrEmpty(folder)) return;
            System.IO.Directory.CreateDirectory(folder);
            const int scale = 16;
            var lo = V(map.BoundsMin) - new Vector2(1, 1);
            var hi = V(map.BoundsMax) + new Vector2(1, 1);
            int w = (int)((hi.x - lo.x) * scale), h = (int)((hi.y - lo.y) * scale);
            var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
            var px = new Color32[w * h];
            for (var k = 0; k < px.Length; k++) px[k] = new Color32(18, 22, 30, 255);
            System.Action<Vector2, Color32, int> dot = (p, c, r) =>
            {
                int cx = (int)((p.x - lo.x) * scale), cy = (int)((p.y - lo.y) * scale);
                for (var dy = -r; dy <= r; dy++)
                    for (var dx = -r; dx <= r; dx++)
                    {
                        int x = cx + dx, y = cy + dy;
                        if (x >= 0 && y >= 0 && x < w && y < h && dx * dx + dy * dy <= r * r) px[y * w + x] = c;
                    }
            };
            System.Action<Vector2, Vector2, Color32, int> line = (a, b, c, r) =>
            {
                var n = Mathf.Max(1, (int)((b - a).magnitude * scale));
                for (var k = 0; k <= n; k++) dot(Vector2.Lerp(a, b, k / (float)n), c, r);
            };
            foreach (var seg in map.Segments)
            {
                var isNet = false;
                foreach (var g in map.Goals) if (g.Touches(seg.A, Fix.One) && g.Touches(seg.B, Fix.One)) isNet = true;
                line(V(seg.A), V(seg.B), isNet ? new Color32(240, 150, 40, 255) : new Color32(230, 230, 235, 255), 5);
            }
            var paths = BotPaths.For(map, Tuning.ForFreePlay());
            foreach (var n in paths.Nodes) dot(V(n), new Color32(110, 115, 130, 255), 3);
            for (var k = 1; k < trail.Count; k++) line(V(trail[k - 1]), V(trail[k]), new Color32(60, 220, 110, 255), 2);
            dot(V(trail[0]), new Color32(60, 220, 110, 255), 8);
            dot(V(puck), new Color32(240, 60, 60, 255), 6);
            tex.SetPixels32(px);
            tex.Apply();
            System.IO.File.WriteAllBytes(System.IO.Path.Combine(folder, name + ".png"), tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
        }

        /// <summary>
        /// The waypoints are worked out the same on every PC and every time: building them twice for a rink gives the
        /// same list, and a way asked for twice comes back the same.
        /// </summary>
        [Test]
        public void TheWaysRoundAreTheSameEveryTime()
        {
            for (var seed = 1; seed <= 40; seed++)
            {
                var t = Tuning.ForFreePlay();
                var a = BotPaths.For(RinkGen.Make(seed), t);
                var b = BotPaths.For(RinkGen.Make(seed), t);
                Assert.AreEqual(a.Active, b.Active);
                Assert.AreEqual(a.Nodes.Length, b.Nodes.Length);
                for (var k = 0; k < a.Nodes.Length; k++) Assert.AreEqual(a.Nodes[k], b.Nodes[k]);
                if (!a.Active) continue;
                var from = new FixVec2(Fix.FromInt(-6), Fix.FromInt(9));
                var to = new FixVec2(Fix.FromInt(5), Fix.FromInt(-2));
                FixVec2 w1, w2;
                Assert.AreEqual(a.Way(from, to, out w1), b.Way(from, to, out w2));
                Assert.AreEqual(w1, w2);
            }
        }

        /// <summary>Two PCs playing bots against bots on random rinks with walls out on the ice stay exactly in step.</summary>
        [Test, Timeout(120000)]
        public void BotsOnRandomRinksStayInStep()
        {
            var played = 0;
            for (var seed = 1; seed <= 200 && played < 4; seed++)
            {
                var map = RinkGen.Make(seed);
                if (!BotPaths.For(map, Tuning.ForFreePlay()).Active) continue;
                played++;
                var states = new GameState[2];
                for (var k = 0; k < 2; k++)
                {
                    // each PC loads the rink itself
                    var sim = new Simulation(RinkGen.Make(seed), Tuning.ForFreePlay());
                    var s = sim.NewGame(new[] { 0, 1, 0, 1 }, (uint)seed, new[] { true, true, true, true });
                    for (var t = 0; t < 20 * TicksPerSecond; t++) sim.Step(s, sim.Route(s, new PlayerInput[4]));
                    states[k] = s;
                }
                Assert.AreEqual(states[0].Checksum(), states[1].Checksum(), "seed " + seed);
            }
            Assert.Greater(played, 0);
        }
    }
}
