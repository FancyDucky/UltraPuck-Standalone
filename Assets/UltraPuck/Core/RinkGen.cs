using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace UltraPuck.Core
{
    /// <summary>
    /// Random rinks from a seed: the same seed always makes the same rink, on any PC (only + - x / on doubles and a
    /// table for the round corners, no sin or cos; the result is written as a map file and read back like any other).
    /// A rink is an outline (rounded, cut corners, an hourglass pinch or round ends, in a few sizes) with a net in each
    /// end wall, plus one or two features (pillars, a centre island, side lanes, deflectors beside the nets, stubs at
    /// centre ice), always mirrored left to right and top to bottom so neither team has it easier. Every rink is checked
    /// before it's used: everyone's face-off spot, the puck's and both net mouths must be reachable by a player from
    /// each other, with no gap narrower than a player; one that isn't is rolled again (the next numbers from the same
    /// seed). One seed in six makes a Pinwheel instead (walls spinning round centre ice, turned half round rather than
    /// mirrored) and one in six Two bowls (round ends joined by a narrow neck); see <see cref="KindOf"/>.
    /// A map file can name a seed instead of walls (<c>{ "seed": 48213, "name": "..." }</c>): that rink, made here.
    /// </summary>
    public static class RinkGen
    {
        /// <summary>Seeds are 1 .. this (six digits at most, easy to copy).</summary>
        public const int MaxSeed = 999999;

        /// <summary>The rink for <paramref name="seed"/>, as a map (its <see cref="MapDef.Seed"/> set).</summary>
        public static MapDef Make(int seed)
        {
            var m = MapDef.FromJson(Json(seed));
            m.Seed = seed;
            return m;
        }

        /// <summary>The rink for <paramref name="seed"/>, as map-file text.</summary>
        public static string Json(int seed)
        {
            var rng = new Rng(seed);
            var kind = KindOf(seed);
            for (var attempt = 0; attempt < 60; attempt++)
            {
                var plan = kind == Pinwheel ? RollPinwheel(rng) : kind == Bowls ? RollBowls(rng) : Roll(rng);
                if (Playable(plan)) return plan.ToJson("Random Rink " + seed, seed);
            }
            // (never seen: a plain rink rather than nothing)
            var plain = new Plan { W = 24, H = 13.5, Shape = 0, Corner = 6 };
            plain.Build();
            return plain.ToJson("Random Rink " + seed, seed);
        }

        /// <summary>The kinds of rink: the usual mirrored one, a Pinwheel (turned half round, not mirrored) and Two bowls.</summary>
        public const int Classic = 0, Pinwheel = 1, Bowls = 2;

        /// <summary>
        /// Which kind of rink <paramref name="seed"/> makes: one seed in six a Pinwheel, one in six Two bowls, the rest the
        /// usual kind. This is its own roll (not the rink's numbers), so every usual-kind seed makes the same rink it always did.
        /// </summary>
        public static int KindOf(int seed)
        {
            var k = new Rng(seed ^ 0x2C1B3C6D).Int(6);
            return k == 0 ? Pinwheel : k == 1 ? Bowls : Classic;
        }

        // ------------------------------------------------------------------ rolling one

        private const double NetHalf = 1.745, NetMouth = 2.085, NetDepth = 2.368;
        /// <summary>
        /// A deflector's length: a portal (Tuning.PortalLength 3.172) plus the wall's thickness (0.68, half at each rounded
        /// end) and a little over, so a portal shot onto one sits in its middle with all of it on the straight part.
        /// </summary>
        public const double DeflectorLength = 3.9;

        private sealed class Rng
        {
            private uint _s;
            public Rng(int seed) { _s = (uint)seed * 2654435761u ^ 0x9E3779B9u; if (_s == 0) _s = 1; for (var k = 0; k < 4; k++) Next(); }
            public uint Next() { var x = _s; x ^= x << 13; x ^= x >> 17; x ^= x << 5; _s = x; return x; }
            public int Int(int n) { return (int)(Next() % (uint)n); }
            /// <summary>One of <paramref name="steps"/> evenly spaced values from <paramref name="lo"/> to <paramref name="hi"/>.</summary>
            public double Step(double lo, double hi, int steps) { return steps <= 1 ? lo : lo + (hi - lo) * Int(steps) / (steps - 1); }
        }

        private sealed class Plan
        {
            public double W, H;          // net mouths at x = ±W; the ice's half width
            public bool FreeNets;        // nets standing out on the ice (Hockey Rink style), not set into the end boards
            public double Behind;        // free-standing nets: room between the back of the net and the end boards
            /// <summary>Where the end boards are: at the net mouths, or behind free-standing nets.</summary>
            public double Outer { get { return FreeNets ? W + NetDepth + Behind : W; } }
            public readonly List<List<double[]>> Cages = new List<List<double[]>>();     // free-standing nets' walls (open)
            public int Shape;            // 0 rounded, 1 cut corners, 2 hourglass, 3 round ends
            public double Corner, Pinch;
            public readonly List<double[]> Outline = new List<double[]>();
            public readonly List<List<double[]>> Islands = new List<List<double[]>>(); // closed
            public readonly List<double[]> IslandRound = new List<double[]>();          // each island's middle and reach (x, y, r)
            public readonly List<List<double[]>> Lines = new List<List<double[]>>();   // open
            public double PuckY;
            public readonly List<double[]> Spawns = new List<double[]>(); // x, y, team

            public int Kind;             // Classic, Pinwheel or Bowls
            public double BowlX, BowlR, Neck; // Two bowls: each bowl's middle (±BowlX, 0) and radius; the neck's half height
            public readonly List<List<double[]>> Spin = new List<List<double[]>>(); // Pinwheel: blades turning round centre ice (open)
            public double SpinSpeed;     // degrees a second, anticlockwise (minus: clockwise)
            /// <summary>How far the spinning blades reach from centre ice (0: none).</summary>
            public double SpinReach
            {
                get
                {
                    var r = 0.0;
                    foreach (var l in Spin) foreach (var q in l) r = Math.Max(r, Math.Sqrt(q[0] * q[0] + q[1] * q[1]));
                    return r;
                }
            }

            public void Build()
            {
                Outline.Clear();
                if (Kind == Bowls) BuildBowls(); else BuildBoards();
                Finish();
            }

            /// <summary>
            /// Two round bowls joined by a straight neck at centre ice, anticlockwise from the right end of the top of the
            /// neck: round the left bowl, along the bottom of the neck, round the right bowl. The nets stand out in the bowls.
            /// </summary>
            private void BuildBowls()
            {
                var join = BowlX - Math.Sqrt(BowlR * BowlR - Neck * Neck); // where the neck meets each bowl
                var lim = Neck / BowlR;
                Outline.Add(new[] { join, Neck });
                Outline.Add(new[] { -join, Neck });
                for (var k = 0; k < 64; k++) // the left bowl, all but the part facing the neck
                {
                    double c, s; Round(k, out c, out s);
                    if (c > 0 && Math.Abs(s) <= lim + 0.02) continue;
                    Outline.Add(new[] { -BowlX + BowlR * c, BowlR * s });
                }
                Outline.Add(new[] { -join, -Neck });
                Outline.Add(new[] { join, -Neck });
                for (var k = 32; k < 96; k++) // the right bowl, from the bottom of the neck round
                {
                    double c, s; Round(k % 64, out c, out s);
                    if (c < 0 && Math.Abs(s) <= lim + 0.02) continue;
                    Outline.Add(new[] { BowlX + BowlR * c, BowlR * s });
                }
            }

            /// <summary>Cos and sin of k × 5.625 degrees (k 0 .. 63), from the fine quarter table.</summary>
            private static void Round(int k, out double c, out double s)
            {
                c = FineCos[k % 16]; s = FineSin[k % 16];
                for (var q = 0; q < k / 16; q++) { var t = c; c = -s; s = t; }
            }

            private void BuildBoards()
            {
                var q = Quarter();
                // the full loop, anticlockwise from the top of the right net's notch
                Add(q, 1, 1, false);
                Add(q, -1, 1, true);
                if (!FreeNets) { Outline.Add(new[] { -W - NetDepth, NetMouth }); Outline.Add(new[] { -W - NetDepth, -NetMouth }); }
                Add(q, -1, -1, false);
                Add(q, 1, -1, true);
                if (!FreeNets) { Outline.Add(new[] { W + NetDepth, -NetMouth }); Outline.Add(new[] { W + NetDepth, NetMouth }); }
            }

            private void Finish()
            {
                // tidy: no point twice in a row (nor the last the same as the first)
                for (var k = Outline.Count - 1; k > 0; k--)
                    if (Same(Outline[k], Outline[k - 1])) Outline.RemoveAt(k);
                if (Outline.Count > 1 && Same(Outline[Outline.Count - 1], Outline[0])) Outline.RemoveAt(Outline.Count - 1);
                // free-standing nets: an open box round each goal, the open side towards centre ice
                Cages.Clear();
                if (FreeNets)
                    foreach (var end in new[] { -1, 1 })
                        Cages.Add(new List<double[]> { new[] { end * W, NetMouth }, new[] { end * (W + NetDepth), NetMouth }, new[] { end * (W + NetDepth), -NetMouth }, new[] { end * W, -NetMouth } });
                // face-off spots: the Test Rink's, stretched to this size
                Spawns.Clear();
                var sx = W / 24.0;
                var sy = Math.Min(1.0, (H - 3.0) / 10.5);
                for (var team = 0; team < 2; team++)
                {
                    var side = team == 0 ? -1 : 1;
                    Spawns.Add(new[] { side * 9 * sx, 0, team });
                    Spawns.Add(new[] { side * 12.5 * sx, 5 * sy, team });
                    Spawns.Add(new[] { side * 12.5 * sx, -5 * sy, team });
                    Spawns.Add(new[] { side * 17 * sx, 0, team });
                }
            }

            /// <summary>The top right quarter of the outline, from the top of the net notch round to the middle of the top wall.</summary>
            private List<double[]> Quarter()
            {
                var p = new List<double[]>();
                var o = Outer;
                p.Add(FreeNets ? new[] { o, 0.0 } : new[] { W, NetMouth });
                if (Shape == 1)
                {
                    p.Add(new[] { o, H - Corner });
                    p.Add(new[] { o - Corner, H });
                }
                else
                {
                    var r = Corner;
                    p.Add(new[] { o, H - r });
                    for (var k = 1; k <= 8; k++) p.Add(new[] { o - r + r * Cos[k], H - r + r * Sin[k] });
                }
                if (Shape == 2)
                {
                    // the hourglass: the top wall dips in towards centre ice
                    var from = Math.Min(o - Corner, 7.0);
                    p.Add(new[] { from, H });
                    p.Add(new[] { from * 0.45, H - Pinch * 0.8 });
                    p.Add(new[] { 0, H - Pinch });
                }
                else p.Add(new[] { 0, H });
                return p;
            }

            private void Add(List<double[]> q, int fx, int fy, bool backwards)
            {
                for (var k = 0; k < q.Count; k++)
                {
                    var pt = q[backwards ? q.Count - 1 - k : k];
                    Outline.Add(new[] { pt[0] * fx, pt[1] * fy });
                }
            }

            public string ToJson(string name, int seed)
            {
                var sb = new StringBuilder();
                sb.Append("// A random rink (RinkGen), seed ").Append(seed).Append('\n');
                sb.Append("{\n  \"name\": \"").Append(name).Append("\",\n  \"author\": \"Rink generator\",\n  \"walls\": [\n");
                sb.Append("    { \"closed\": true, \"points\": ").Append(Pts(Outline)).Append(" }");
                foreach (var isl in Islands) sb.Append(",\n    { \"closed\": true, \"points\": ").Append(Pts(isl)).Append(" }");
                foreach (var ln in Lines) sb.Append(",\n    { \"closed\": false, \"points\": ").Append(Pts(ln)).Append(" }");
                foreach (var cg in Cages) sb.Append(",\n    { \"closed\": false, \"points\": ").Append(Pts(cg)).Append(" }");
                sb.Append("\n  ],\n  \"goals\": [\n");
                sb.Append("    { \"team\": 0, \"min\": [").Append(N(-W - NetDepth + 0.34)).Append(", ").Append(N(-NetHalf)).Append("], \"max\": [").Append(N(-W)).Append(", ").Append(N(NetHalf)).Append("], \"facing\": [1, 0] },\n");
                sb.Append("    { \"team\": 1, \"min\": [").Append(N(W)).Append(", ").Append(N(-NetHalf)).Append("], \"max\": [").Append(N(W + NetDepth - 0.34)).Append(", ").Append(N(NetHalf)).Append("], \"facing\": [-1, 0] }\n");
                sb.Append("  ],\n  \"spawns\": [\n");
                for (var k = 0; k < Spawns.Count; k++)
                {
                    var s = Spawns[k];
                    sb.Append("    { \"team\": ").Append((int)s[2]).Append(", \"pos\": [").Append(N(s[0])).Append(", ").Append(N(s[1])).Append("], \"facing\": [").Append(s[2] < 0.5 ? "1" : "-1").Append(", 0] }");
                    sb.Append(k + 1 < Spawns.Count ? ",\n" : "\n");
                }
                sb.Append("  ],\n  \"puck\": [0, ").Append(N(PuckY)).Append("]");
                if (Spin.Count > 0)
                {
                    sb.Append(",\n  \"spinners\": [\n    { \"centre\": [0, 0], \"speed\": ").Append(N(SpinSpeed)).Append(", \"walls\": [\n");
                    for (var k = 0; k < Spin.Count; k++)
                        sb.Append("      { \"points\": ").Append(Pts(Spin[k])).Append(" }").Append(k + 1 < Spin.Count ? ",\n" : "\n");
                    sb.Append("    ] }\n  ]");
                }
                sb.Append("\n}\n");
                return sb.ToString();
            }
        }

        private static bool Same(double[] a, double[] b) { return Math.Abs(a[0] - b[0]) < 1e-6 && Math.Abs(a[1] - b[1]) < 1e-6; }

        /// <summary>A quarter circle in 8 steps (cos and sin of 0, 11.25, … 90 degrees), so no trig is needed.</summary>
        private static readonly double[] Cos = { 1, 0.98079, 0.92388, 0.83147, 0.70711, 0.55557, 0.38268, 0.19509, 0 };
        private static readonly double[] Sin = { 0, 0.19509, 0.38268, 0.55557, 0.70711, 0.83147, 0.92388, 0.98079, 1 };
        /// <summary>A quarter circle in 16 steps (5.625 degrees each), for Two bowls' big round ends.</summary>
        private static readonly double[] FineCos = { 1, 0.99518, 0.98079, 0.95694, 0.92388, 0.88192, 0.83147, 0.77301, 0.70711, 0.63439, 0.55557, 0.47140, 0.38268, 0.29028, 0.19509, 0.09802, 0 };
        private static readonly double[] FineSin = { 0, 0.09802, 0.19509, 0.29028, 0.38268, 0.47140, 0.55557, 0.63439, 0.70711, 0.77301, 0.83147, 0.88192, 0.92388, 0.95694, 0.98079, 0.99518, 1 };

        private static Plan Roll(Rng rng)
        {
            var p = new Plan();
            // two rinks in three: nets standing out on the ice with room behind; otherwise set into the end boards
            p.FreeNets = rng.Int(3) != 0;
            p.Behind = rng.Step(4.5, 8, 4);
            p.W = p.FreeNets ? rng.Step(17, 23, 4) : rng.Step(20, 28, 5);
            p.H = rng.Step(11, 15.5, 4);
            p.Shape = rng.Int(4);
            var most = p.FreeNets ? p.H - 1.0 : p.H - NetMouth - 1.0;
            p.Corner = p.Shape == 3 ? most : p.Shape == 1 ? rng.Step(4, 8, 5) : rng.Step(4, 8.5, 4);
            p.Corner = Math.Min(p.Corner, most);
            p.Pinch = rng.Step(2.5, 4.5, 3);
            p.Build();

            // one or two features, each mirrored four ways
            var count = 1 + rng.Int(2);
            var used = new bool[5];
            for (var n = 0; n < count; n++)
            {
                var f = rng.Int(5);
                if (used[f]) continue;
                if ((f == 2 && used[4]) || (f == 4 && used[2])) continue; // (a stub would run through a side lane's wall)
                used[f] = true;
                switch (f)
                {
                    case 0: // pillars: four round posts, or two on the centre line
                        {
                            var r = rng.Step(0.8, 1.4, 4);
                            var py = rng.Step(3.5, Math.Max(3.5, p.H - 4.5), 4);
                            if (rng.Int(3) == 0) { AddPost(p, 0, py, r); AddPost(p, 0, -py, r); }
                            else
                            {
                                var px = rng.Step(4.5, Math.Max(4.5, p.W - 10), 4);
                                foreach (var sx in new[] { -1, 1 }) foreach (var sy in new[] { -1, 1 }) AddPost(p, px * sx, py * sy, r);
                            }
                            break;
                        }
                    case 1: // a centre island (the face-off moves above it)
                        {
                            var iw = rng.Step(2, 5, 4);
                            var ih = rng.Step(1.5, 3, 4);
                            p.Islands.Add(Octagon(0, 0, iw, ih));
                            p.IslandRound.Add(new[] { 0, 0, Math.Max(iw, ih) });
                            p.PuckY = ih + 2.5;
                            break;
                        }
                    case 2: // side lanes: a long wall along each side, a lane between it and the boards
                        {
                            var gap = rng.Step(3.2, 4.5, 3);
                            var lx = rng.Step(5, Math.Max(5, p.W - 11), 4);
                            var ly = p.H - gap;
                            if (p.Shape == 2) ly = Math.Min(ly, p.H - p.Pinch - 3.0);
                            p.Lines.Add(new List<double[]> { new[] { -lx, ly }, new[] { lx, ly } });
                            p.Lines.Add(new List<double[]> { new[] { -lx, -ly }, new[] { lx, -ly } });
                            break;
                        }
                    case 3: // deflectors: angled walls beside each net, just long enough for a portal (DeflectorLength)
                        {
                            var a = rng.Step(4.5, 7, 3);
                            rng.Step(1.8, 2.8, 3); // (was the length; still rolled so every other rink stays the same)
                            var d = DeflectorLength * 0.70711;
                            foreach (var sx in new[] { -1, 1 }) foreach (var sy in new[] { -1, 1 })
                                p.Lines.Add(new List<double[]> { new[] { sx * (p.W - a), sy * 3.6 }, new[] { sx * (p.W - a - d), sy * (3.6 + d) } });
                            break;
                        }
                    case 4: // stubs: short walls into centre ice from the top and bottom boards
                        {
                            if (p.Shape == 2) break; // (the hourglass has its pinch)
                            var l = rng.Step(2, 4, 3);
                            p.Lines.Add(new List<double[]> { new[] { 0, p.H }, new[] { 0, p.H - l } });
                            p.Lines.Add(new List<double[]> { new[] { 0, -p.H }, new[] { 0, -p.H + l } });
                            break;
                        }
                }
            }
            return p;
        }

        /// <summary>
        /// A Pinwheel: the usual boards with walls that spin round centre ice. Nothing is mirrored; everything is turned
        /// half round instead (x, y to -x, -y), so each team still has the same rink, just upside down.
        /// </summary>
        private static Plan RollPinwheel(Rng rng)
        {
            var p = new Plan { Kind = Pinwheel };
            p.FreeNets = rng.Int(3) != 0;
            p.Behind = rng.Step(4.5, 8, 4);
            p.W = p.FreeNets ? rng.Step(17, 23, 4) : rng.Step(20, 28, 5);
            p.H = rng.Step(11.5, 15.5, 3);
            p.Shape = new[] { 0, 1, 3 }[rng.Int(3)];
            var most = p.FreeNets ? p.H - 1.0 : p.H - NetMouth - 1.0;
            p.Corner = Math.Min(p.Shape == 3 ? most : rng.Step(4, 8, 5), most);
            p.Build();

            // the pinwheel itself: blades round the face-off that turn round centre ice (a hole in the middle for the puck)
            if (rng.Int(3) != 0)
            {
                // four blades, each a quarter turn on from the last
                var b = rng.Step(2.4, 3.2, 3);
                var l = rng.Step(2.5, 3.5, 3);
                for (var q = 0; q < 4; q++)
                    p.Spin.Add(new List<double[]> { Turn(b, b, q), Turn(b - 0.31623 * l, b + 0.94868 * l, q) });
            }
            else
            {
                // two long arms, straight out either side
                var b = rng.Step(2.5, 3, 2);
                var l = rng.Step(3, 4, 3);
                foreach (var q in new[] { 0, 2 })
                    p.Spin.Add(new List<double[]> { Turn(b, -0.4, q), Turn(b + l, 0.4, q) });
            }
            p.SpinSpeed = rng.Step(25, 50, 6) * (rng.Int(2) == 0 ? 1 : -1);
            // walls in from the top boards on the left and the bottom boards on the right
            var straight = p.Outer - p.Corner - 1.0;
            if (rng.Int(2) == 0 && straight >= 3)
            {
                var s = rng.Step(3, Math.Max(3, Math.Min(straight, p.W - 10)), 3);
                var l = rng.Step(2, 4, 3);
                p.Lines.Add(new List<double[]> { new[] { -s, p.H }, new[] { -s, p.H - l } });
                p.Lines.Add(new List<double[]> { new[] { s, -p.H }, new[] { s, -p.H + l } });
            }
            // a pair of posts, turned half round from each other
            if (rng.Int(2) == 0)
            {
                var r = rng.Step(0.8, 1.2, 3);
                var px = rng.Step(6, Math.Max(6, p.W - 8), 3);
                var py = rng.Step(3, Math.Max(3, p.H - 4), 3);
                AddPost(p, px, py, r); AddPost(p, -px, -py, r);
            }
            return p;
        }

        /// <summary>(x, y) turned <paramref name="quarters"/> quarter turns anticlockwise round centre ice.</summary>
        private static double[] Turn(double x, double y, int quarters)
        {
            for (var q = 0; q < quarters; q++) { var t = x; x = -y; y = t; }
            return new[] { x, y };
        }

        /// <summary>Two bowls: two round ends joined by a narrow neck at centre ice, the nets standing out in the bowls.</summary>
        private static Plan RollBowls(Rng rng)
        {
            var p = new Plan { Kind = Bowls, FreeNets = true };
            p.BowlR = rng.Step(15, 20, 6);
            p.Neck = rng.Step(3.5, 6, 3);
            var neck = rng.Step(4, 10, 4); // the neck's length (room for a portal on it, with a little over)
            p.BowlX = Math.Sqrt(p.BowlR * p.BowlR - p.Neck * p.Neck) + neck * 0.5;
            p.Behind = rng.Step(3.5, 6, 3);
            p.W = p.BowlX + p.BowlR - NetDepth - p.Behind;
            p.H = p.BowlR;
            p.Build();
            if (rng.Int(2) == 0)
            {
                // a post above and below each bowl's middle
                var r = rng.Step(1, 1.6, 3);
                var px = p.BowlX - rng.Step(0, p.BowlR * 0.3, 3);
                var py = p.BowlR * rng.Step(0.45, 0.6, 3);
                foreach (var sx in new[] { -1, 1 }) foreach (var sy in new[] { -1, 1 }) AddPost(p, px * sx, py * sy, r);
            }
            return p;
        }

        private static void AddPost(Plan p, double x, double y, double r) { p.Islands.Add(Octagon(x, y, r, r)); p.IslandRound.Add(new[] { x, y, r }); }

        /// <summary>An eight-sided shape <paramref name="hw"/> by <paramref name="hh"/> (half sizes) round (x, y).</summary>
        private static List<double[]> Octagon(double x, double y, double hw, double hh)
        {
            var o = new List<double[]>();
            var c = 0.41421;
            o.Add(new[] { x + hw, y + hh * c }); o.Add(new[] { x + hw * c, y + hh });
            o.Add(new[] { x - hw * c, y + hh }); o.Add(new[] { x - hw, y + hh * c });
            o.Add(new[] { x - hw, y - hh * c }); o.Add(new[] { x - hw * c, y - hh });
            o.Add(new[] { x + hw * c, y - hh }); o.Add(new[] { x + hw, y - hh * c });
            return o;
        }

        // ------------------------------------------------------------------ is it playable?

        /// <summary>
        /// On a half-unit grid: the spots a player fits (inside the outline, clear of every wall by a player's radius
        /// and a bit), filled out from the first face-off spot. Every face-off spot, the puck's spot and both net
        /// mouths must be among them; and nothing may sit on a face-off spot.
        /// </summary>
        private static bool Playable(Plan p)
        {
            var segs = new List<double[]>();
            AddSegs(segs, p.Outline, true);
            foreach (var i in p.Islands) AddSegs(segs, i, true);
            foreach (var l in p.Lines) AddSegs(segs, l, false);
            foreach (var c in p.Cages) AddSegs(segs, c, false);
            const double step = 0.5, clear = 0.62;
            var reachX = Math.Max(p.Outer, p.W + NetDepth);
            var x0 = -reachX; var y0 = -p.H;
            var nx = (int)((2 * reachX) / step) + 2;
            var ny = (int)((2 * p.H) / step) + 2;
            var free = new bool[nx, ny];
            for (var i = 0; i < nx; i++)
                for (var j = 0; j < ny; j++)
                {
                    double x = x0 + i * step, y = y0 + j * step;
                    if (!Inside(p.Outline, x, y)) continue;
                    if (InsideAny(p.Islands, x, y)) continue;
                    free[i, j] = Clearance(segs, x, y) >= clear;
                }
            foreach (var s in p.Spawns) if (Clearance(segs, s[0], s[1]) < 1.1 || InsideAny(p.Islands, s[0], s[1])) return false;
            // features don't touch: an island stands clear of the boards, of every inner wall and of the other islands
            var walls = new List<double[]>();
            AddSegs(walls, p.Outline, true);
            foreach (var l in p.Lines) AddSegs(walls, l, false);
            foreach (var c in p.Cages) AddSegs(walls, c, false);
            for (var a = 0; a < p.IslandRound.Count; a++)
            {
                var ia = p.IslandRound[a];
                if (Clearance(walls, ia[0], ia[1]) < ia[2] + 1.6) return false;
                for (var b = a + 1; b < p.IslandRound.Count; b++)
                {
                    var ib = p.IslandRound[b];
                    double dx = ia[0] - ib[0], dy = ia[1] - ib[1];
                    if (dx * dx + dy * dy < (ia[2] + ib[2] + 1.6) * (ia[2] + ib[2] + 1.6)) return false;
                }
            }
            if (Clearance(segs, 0, p.PuckY) < 1.1) return false;
            // spinning blades: room for a player all round the circle they sweep (nothing gets squashed against a wall),
            // and the face-off spots clear of it (the puck's spot sits in the hole in the middle)
            if (p.Spin.Count > 0)
            {
                var sweep = p.SpinReach + 0.34;
                if (Clearance(segs, 0, 0) < sweep + 1.6) return false;
                foreach (var s in p.Spawns) if (Math.Sqrt(s[0] * s[0] + s[1] * s[1]) < sweep + 1.1) return false;
            }
            Func<double, double, int[]> cell = (x, y) => new[] { (int)Math.Round((x - x0) / step), (int)Math.Round((y - y0) / step) };
            var start = cell(p.Spawns[0][0], p.Spawns[0][1]);
            if (!free[start[0], start[1]]) return false;
            var seen = new bool[nx, ny];
            var todo = new Stack<int[]>();
            todo.Push(start); seen[start[0], start[1]] = true;
            while (todo.Count > 0)
            {
                var c = todo.Pop();
                for (var d = 0; d < 4; d++)
                {
                    var a = c[0] + (d == 0 ? 1 : d == 1 ? -1 : 0);
                    var b = c[1] + (d == 2 ? 1 : d == 3 ? -1 : 0);
                    if (a < 0 || b < 0 || a >= nx || b >= ny || seen[a, b] || !free[a, b]) continue;
                    seen[a, b] = true;
                    todo.Push(new[] { a, b });
                }
            }
            Func<double, double, bool> reach = (x, y) =>
            {
                var c = cell(x, y);
                // (the nearest free cell within a step counts)
                for (var a = c[0] - 1; a <= c[0] + 1; a++)
                    for (var b = c[1] - 1; b <= c[1] + 1; b++)
                        if (a >= 0 && b >= 0 && a < nx && b < ny && seen[a, b]) return true;
                return false;
            };
            foreach (var s in p.Spawns) if (!reach(s[0], s[1])) return false;
            if (!reach(0, p.PuckY)) return false;
            if (!reach(p.W - 1.2, 0) || !reach(-p.W + 1.2, 0)) return false;
            if (p.FreeNets && (!reach(p.W + NetDepth + p.Behind * 0.5, 0) || !reach(-p.W - NetDepth - p.Behind * 0.5, 0))) return false; // (room round the back)
            return true;
        }

        private static void AddSegs(List<double[]> segs, List<double[]> pts, bool closed)
        {
            for (var k = 0; k + 1 < pts.Count; k++) segs.Add(new[] { pts[k][0], pts[k][1], pts[k + 1][0], pts[k + 1][1] });
            if (closed && pts.Count > 2) segs.Add(new[] { pts[pts.Count - 1][0], pts[pts.Count - 1][1], pts[0][0], pts[0][1] });
        }

        private static double Clearance(List<double[]> segs, double x, double y)
        {
            var best = double.MaxValue;
            foreach (var s in segs)
            {
                double ax = s[0], ay = s[1], bx = s[2], by = s[3];
                double dx = bx - ax, dy = by - ay;
                var len = dx * dx + dy * dy;
                var t = len > 0 ? ((x - ax) * dx + (y - ay) * dy) / len : 0;
                t = t < 0 ? 0 : t > 1 ? 1 : t;
                double cx = ax + dx * t - x, cy = ay + dy * t - y;
                var d = cx * cx + cy * cy;
                if (d < best) best = d;
            }
            return Math.Sqrt(best);
        }

        private static bool InsideAny(List<List<double[]>> shapes, double x, double y)
        {
            foreach (var s in shapes) if (Inside(s, x, y)) return true;
            return false;
        }

        private static bool Inside(List<double[]> poly, double x, double y)
        {
            var inside = false;
            for (int k = 0, j = poly.Count - 1; k < poly.Count; j = k++)
            {
                double ax = poly[k][0], ay = poly[k][1], bx = poly[j][0], by = poly[j][1];
                if ((ay > y) == (by > y)) continue;
                var cx = ax + (y - ay) * (bx - ax) / (by - ay);
                if (x < cx) inside = !inside;
            }
            return inside;
        }

        private static string Pts(List<double[]> pts)
        {
            var sb = new StringBuilder("[");
            for (var k = 0; k < pts.Count; k++) { if (k > 0) sb.Append(", "); sb.Append('[').Append(N(pts[k][0])).Append(", ").Append(N(pts[k][1])).Append(']'); }
            return sb.Append(']').ToString();
        }

        private static string N(double v) { return Math.Round(v, 3).ToString("0.###", CultureInfo.InvariantCulture); }
    }
}
