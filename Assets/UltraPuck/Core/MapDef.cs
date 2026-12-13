using System;
using System.Collections.Generic;

namespace UltraPuck.Core
{
    /// <summary>
    /// One straight piece of wall. Curves are made of several short ones. The ends are stored in a fixed order
    /// (nearer the middle line first), so a wall and its mirror image are worked out with exactly mirrored maths.
    /// <see cref="Side"/> is a unit vector off the side the wall was drawn with (left of A→B as written in the map),
    /// used only when something sits exactly on the line.
    /// </summary>
    public struct WallSegment
    {
        public FixVec2 A, B, Side;
        /// <summary>The box round the wall's line, for skipping walls that are nowhere near (much faster on big maps).</summary>
        public FixVec2 Min, Max;

        public WallSegment(FixVec2 a, FixVec2 b)
        {
            var ab = b - a;
            Side = new FixVec2(-ab.Y, ab.X).Normalized;
            if (Before(b, a)) { A = b; B = a; } else { A = a; B = b; }
            Min = new FixVec2(Fix.Min(a.X, b.X), Fix.Min(a.Y, b.Y));
            Max = new FixVec2(Fix.Max(a.X, b.X), Fix.Max(a.Y, b.Y));
        }

        /// <summary>
        /// Is <paramref name="p"/> further than <paramref name="r"/> from the wall's box along x or y? Then it's
        /// certainly further than r from the wall itself, and the exact (slower) check would say so too.
        /// </summary>
        public bool FarFrom(FixVec2 p, Fix r)
        {
            // a hair of slack: the nearest point is worked out from the wall's middle and can round a step outside the box
            r += Fix.FromRaw(8);
            return p.X < Min.X - r || p.X > Max.X + r || p.Y < Min.Y - r || p.Y > Max.Y + r;
        }

        /// <summary>Order by distance from the middle line, then height, then side: the same for a point and its mirror.</summary>
        private static bool Before(FixVec2 p, FixVec2 q)
        {
            long ap = Math.Abs(p.X.Raw), aq = Math.Abs(q.X.Raw);
            if (ap != aq) return ap < aq;
            if (p.Y.Raw != q.Y.Raw) return p.Y.Raw < q.Y.Raw;
            return p.X.Raw < q.X.Raw;
        }

        /// <summary>
        /// Sorting key for the list of walls, so walls are always checked in an order that is the same on both halves
        /// of a mirrored map (by distance of the middle from the centre line, then height).
        /// </summary>
        internal static int Compare(WallSegment s, WallSegment t)
        {
            long sx = Math.Abs(s.A.X.Raw + s.B.X.Raw), tx = Math.Abs(t.A.X.Raw + t.B.X.Raw);
            if (sx != tx) return sx < tx ? -1 : 1;
            long sy = s.A.Y.Raw + s.B.Y.Raw, ty = t.A.Y.Raw + t.B.Y.Raw;
            if (sy != ty) return sy < ty ? -1 : 1;
            long sa = s.A.X.Raw + s.B.X.Raw, ta = t.A.X.Raw + t.B.X.Raw;
            if (sa != ta) return sa < ta ? -1 : 1;
            long dy = (s.B.Y.Raw - s.A.Y.Raw) - (t.B.Y.Raw - t.A.Y.Raw);
            return dy < 0 ? -1 : dy > 0 ? 1 : 0;
        }
    }

    /// <summary>A goal: the puck touching the box scores against <see cref="Team"/>.</summary>
    public sealed class GoalDef
    {
        public int Team;
        public FixVec2 Min, Max;
        /// <summary>Which way the net's mouth opens (towards the ice), if the map says; bots skate round to that side to shoot.</summary>
        public FixVec2 Facing;
        public bool HasFacing;
        /// <summary>
        /// Which side of the net its team's face-off group stands, if the map says (a net turned round to open towards
        /// the end wall: the group still stands on the middle side). Otherwise the mouth's side.
        /// </summary>
        public FixVec2 FaceOff;
        public bool HasFaceOff;
        public bool Contains(FixVec2 p) { return p.X >= Min.X && p.X <= Max.X && p.Y >= Min.Y && p.Y <= Max.Y; }

        /// <summary>Whether a circle (the puck) at <paramref name="p"/> with radius <paramref name="r"/> touches the box.</summary>
        public bool Touches(FixVec2 p, Fix r)
        {
            var near = new FixVec2(Fix.Clamp(p.X, Min.X, Max.X), Fix.Clamp(p.Y, Min.Y, Max.Y));
            return (p - near).SqrLength <= r * r;
        }
    }

    /// <summary>
    /// Walls that turn round a point at a steady speed (a Pinwheel rink's blades). Where they are depends only on
    /// the tick (<see cref="Simulation.SpinAngle"/>), so every PC, a rollback and a replay all see them in the same place.
    /// <see cref="Lines"/> are the walls as they stand at tick 0, in rink coordinates.
    /// </summary>
    public sealed class SpinnerDef
    {
        public FixVec2 Centre;
        /// <summary>Degrees a second, anticlockwise (minus: clockwise).</summary>
        public Fix Speed;
        public readonly List<FixVec2[]> Lines = new List<FixVec2[]>();
        /// <summary>How far the walls reach from the centre (the circle they sweep).</summary>
        public Fix Reach
        {
            get
            {
                var r = Fix.Zero;
                foreach (var l in Lines) foreach (var p in l) r = Fix.Max(r, (p - Centre).Length);
                return r;
            }
        }
    }

    public sealed class SpawnDef
    {
        public int Team;
        public FixVec2 Pos;
        public FixVec2 Facing;
    }

    /// <summary>
    /// A map, read from a .json file (see Assets/StreamingAssets/Maps). The future map editor writes the same format.
    /// Walls are lists of points joined by straight lines ("closed": true joins the last point back to the first);
    /// the floor is the area inside the first wall loop.
    /// </summary>
    public sealed class MapDef
    {
        public string Name = "Untitled";
        public string Author = "";
        /// <summary>A rink made by <see cref="RinkGen"/>: its seed (-1: a rink from a file or the maker).</summary>
        public int Seed = -1;
        /// <summary>
        /// A look for a rink: "" for the plain one, or a variant's (from a variant file: one naming a "base" map, with a
        /// "variant" name and a "theme", e.g. "underwater"). Only looks: a variant plays exactly as its base.
        /// </summary>
        public string Theme = "", Variant = "";
        /// <summary>A variant's dressing: the prefab (Resources/UltraPuck/Themes/&lt;name&gt;) with the scenery round the rink.</summary>
        public string Dressing = "";
        /// <summary>A rink's own song (Resources/UltraPuck/Music/Rinks/&lt;name&gt;): first in a match there, and the menu theme while it's the menu's rink.</summary>
        public string Music = "";

        /// <summary>The map file a variant file is a look for (its "base"), or null for an ordinary map file.</summary>
        public static string BaseOf(string json)
        {
            var root = Json.Parse(json) as System.Collections.Generic.Dictionary<string, object>;
            return root == null ? null : Json.Str(Json.Get(root, "base"), null);
        }

        /// <summary>A variant: its base map (read from <paramref name="baseJson"/>) with the variant file's name and theme.</summary>
        public static MapDef FromVariant(string json, string baseJson)
        {
            var m = FromJson(baseJson);
            var root = Json.Obj(Json.Parse(json), "variant");
            m.Variant = Json.Str(Json.Get(root, "variant"), "Variant");
            m.Theme = Json.Str(Json.Get(root, "theme"), "");
            m.Dressing = Json.Str(Json.Get(root, "dressing"), "");
            m.Music = Json.Str(Json.Get(root, "music"), "");
            return m;
        }
        /// <summary>Each wall as its points (for drawing); <see cref="Segments"/> is the same walls split into pieces.</summary>
        public readonly List<FixVec2[]> WallLines = new List<FixVec2[]>();
        public readonly List<bool> WallClosed = new List<bool>();
        public readonly List<WallSegment> Segments = new List<WallSegment>();
        public readonly List<GoalDef> Goals = new List<GoalDef>();
        public readonly List<SpawnDef> Spawns = new List<SpawnDef>();
        public FixVec2 PuckSpot = FixVec2.Zero;
        /// <summary>
        /// Points down the middle of the ice from team 0's goal to team 1's, for maps where the goals can't be seen
        /// from everywhere (an S, a U): bots follow it when a wall is in the way. Empty on open rinks.
        /// </summary>
        public readonly List<FixVec2> Route = new List<FixVec2>();
        /// <summary>Spinning walls (not in <see cref="WallLines"/> or <see cref="Segments"/>: those never move).</summary>
        public readonly List<SpinnerDef> Spinners = new List<SpinnerDef>();
        /// <summary>Area that holds the whole map (for the camera).</summary>
        public FixVec2 BoundsMin, BoundsMax;
        private bool _hasBounds;
        /// <summary>The bots' ways round walls on this map (<see cref="UltraPuck.Core.BotPaths.For"/> makes it the first time it's needed).</summary>
        internal BotPaths BotPaths;

        public static MapDef FromJson(string json)
        {
            var root = Json.Obj(Json.Parse(json), "map");
            // a file that only names a seed: that random rink (RinkGen), under the file's name if it gives one
            if (Json.Get(root, "seed") != null && Json.Get(root, "walls") == null)
            {
                var g = RinkGen.Make(Json.Int(Json.Get(root, "seed"), "seed"));
                g.Name = Json.Str(Json.Get(root, "name"), g.Name);
                g.Author = Json.Str(Json.Get(root, "author"), g.Author);
                return g;
            }
            var m = new MapDef();
            m.Name = Json.Str(Json.Get(root, "name"), m.Name);
            m.Author = Json.Str(Json.Get(root, "author"), m.Author);

            var walls = Json.Arr(Json.Get(root, "walls"), "walls");
            for (var w = 0; w < walls.Count; w++)
            {
                var what = "walls[" + w + "]";
                var wo = Json.Obj(walls[w], what);
                var pts = Json.Arr(Json.Get(wo, "points"), what + ".points");
                if (pts.Count < 2) throw new FormatException(what + ": needs at least 2 points");
                var line = new FixVec2[pts.Count];
                for (var k = 0; k < pts.Count; k++) line[k] = Json.Vec(pts[k], what + ".points[" + k + "]");
                var closed = Json.Get(wo, "closed") is bool && (bool)Json.Get(wo, "closed");
                m.AddWall(line, closed);
            }

            var goals = Json.Arr(Json.Get(root, "goals"), "goals");
            for (var g = 0; g < goals.Count; g++)
            {
                var what = "goals[" + g + "]";
                var go = Json.Obj(goals[g], what);
                var a = Json.Vec(Json.Get(go, "min"), what + ".min");
                var b = Json.Vec(Json.Get(go, "max"), what + ".max");
                var goal = new GoalDef
                {
                    Team = Json.Int(Json.Get(go, "team"), what + ".team"),
                    Min = new FixVec2(Fix.Min(a.X, b.X), Fix.Min(a.Y, b.Y)),
                    Max = new FixVec2(Fix.Max(a.X, b.X), Fix.Max(a.Y, b.Y)),
                };
                if (Json.Get(go, "facing") != null)
                {
                    goal.Facing = Json.Vec(Json.Get(go, "facing"), what + ".facing").Normalized;
                    goal.HasFacing = goal.Facing.SqrLength.Raw > 0;
                }
                if (Json.Get(go, "faceoff") != null)
                {
                    goal.FaceOff = Json.Vec(Json.Get(go, "faceoff"), what + ".faceoff").Normalized;
                    goal.HasFaceOff = goal.FaceOff.SqrLength.Raw > 0;
                }
                m.Goals.Add(goal);
            }

            var spawns = Json.Arr(Json.Get(root, "spawns"), "spawns");
            for (var s = 0; s < spawns.Count; s++)
            {
                var what = "spawns[" + s + "]";
                var so = Json.Obj(spawns[s], what);
                var facing = Json.Get(so, "facing") != null ? Json.Vec(Json.Get(so, "facing"), what + ".facing").Normalized : FixVec2.Right;
                m.Spawns.Add(new SpawnDef
                {
                    Team = Json.Int(Json.Get(so, "team"), what + ".team"),
                    Pos = Json.Vec(Json.Get(so, "pos"), what + ".pos"),
                    Facing = facing.SqrLength.Raw > 0 ? facing : FixVec2.Right,
                });
            }

            if (Json.Get(root, "puck") != null) m.PuckSpot = Json.Vec(Json.Get(root, "puck"), "puck");
            if (Json.Get(root, "route") != null)
            {
                var route = Json.Arr(Json.Get(root, "route"), "route");
                for (var k = 0; k < route.Count; k++) m.Route.Add(Json.Vec(route[k], "route[" + k + "]"));
            }
            // spinning walls: { "centre": [x, y], "speed": degrees a second, "walls": [ { "points": [...] } ] }
            if (Json.Get(root, "spinners") != null)
            {
                var spinners = Json.Arr(Json.Get(root, "spinners"), "spinners");
                for (var k = 0; k < spinners.Count; k++)
                {
                    var what = "spinners[" + k + "]";
                    var so = Json.Obj(spinners[k], what);
                    var sp = new SpinnerDef
                    {
                        Centre = Json.Get(so, "centre") != null ? Json.Vec(Json.Get(so, "centre"), what + ".centre") : FixVec2.Zero,
                        Speed = Json.Get(so, "speed") != null ? Json.Num(Json.Get(so, "speed"), what + ".speed") : Fix.FromInt(30),
                    };
                    var sw = Json.Arr(Json.Get(so, "walls"), what + ".walls");
                    for (var w = 0; w < sw.Count; w++)
                    {
                        var pts = Json.Arr(Json.Get(Json.Obj(sw[w], what + ".walls[" + w + "]"), "points"), what + ".walls[" + w + "].points");
                        if (pts.Count < 2) throw new FormatException(what + ".walls[" + w + "]: needs at least 2 points");
                        var line = new FixVec2[pts.Count];
                        for (var p = 0; p < pts.Count; p++) line[p] = Json.Vec(pts[p], what + ".walls[" + w + "].points[" + p + "]");
                        sp.Lines.Add(line);
                    }
                    if (sp.Lines.Count > 0) m.Spinners.Add(sp);
                }
            }
            m.Validate();
            return m;
        }

        /// <summary>
        /// Is <paramref name="p"/> on the floor, inside the first closed wall (the rink's outline)? Counts how many
        /// outline edges a line from the point crosses: odd means inside. A map with no closed wall has no outside.
        /// </summary>
        public bool Inside(FixVec2 p)
        {
            FixVec2[] outline = null;
            for (var w = 0; w < WallLines.Count; w++) if (WallClosed[w]) { outline = WallLines[w]; break; }
            if (outline == null) return true;
            var inside = false;
            for (int k = 0, j = outline.Length - 1; k < outline.Length; j = k++)
            {
                FixVec2 a = outline[k], b = outline[j];
                if ((a.Y > p.Y) == (b.Y > p.Y)) continue;
                var x = a.X + (p.Y - a.Y) * (b.X - a.X) / (b.Y - a.Y);
                if (p.X < x) inside = !inside;
            }
            return inside;
        }

        public void AddWall(FixVec2[] line, bool closed)
        {
            WallLines.Add(line);
            WallClosed.Add(closed);
            for (var k = 0; k + 1 < line.Length; k++) Segments.Add(new WallSegment(line[k], line[k + 1]));
            if (closed && line.Length > 2) Segments.Add(new WallSegment(line[line.Length - 1], line[0]));
            Segments.Sort(WallSegment.Compare);
            foreach (var p in line)
            {
                if (!_hasBounds) { BoundsMin = p; BoundsMax = p; _hasBounds = true; }
                BoundsMin = new FixVec2(Fix.Min(BoundsMin.X, p.X), Fix.Min(BoundsMin.Y, p.Y));
                BoundsMax = new FixVec2(Fix.Max(BoundsMax.X, p.X), Fix.Max(BoundsMax.Y, p.Y));
            }
        }

        private void Validate()
        {
            if (Segments.Count == 0) throw new FormatException("map: no walls");
            for (var t = 0; t < 2; t++)
            {
                if (!Goals.Exists(g => g.Team == t)) throw new FormatException("map: no goal for team " + t);
                if (!Spawns.Exists(s => s.Team == t)) throw new FormatException("map: no spawn for team " + t);
            }
        }

        /// <summary>Does the straight line from <paramref name="a"/> to <paramref name="b"/> cross a wall?</summary>
        public bool Blocked(FixVec2 a, FixVec2 b)
        {
            var d = b - a;
            var lo = new FixVec2(Fix.Min(a.X, b.X), Fix.Min(a.Y, b.Y));
            var hi = new FixVec2(Fix.Max(a.X, b.X), Fix.Max(a.Y, b.Y));
            foreach (var w in Segments)
            {
                if (w.Max.X < lo.X || w.Min.X > hi.X || w.Max.Y < lo.Y || w.Min.Y > hi.Y) continue; // boxes apart: can't cross
                var e = w.B - w.A;
                var den = FixVec2.Cross(d, e);
                if (den.Raw == 0) continue;
                var t = FixVec2.Cross(w.A - a, e) / den;
                var u = FixVec2.Cross(w.A - a, d) / den;
                if (t >= Fix.Zero && t <= Fix.One && u >= Fix.Zero && u <= Fix.One) return true;
            }
            return false;
        }

        /// <summary>How long wall line <paramref name="w"/> is, all the way along (round the loop, for a closed one).</summary>
        public Fix LineLength(int w)
        {
            var pts = WallLines[w];
            var n = WallClosed[w] ? pts.Length : pts.Length - 1;
            var total = Fix.Zero;
            for (var k = 0; k < n; k++) total += (pts[(k + 1) % pts.Length] - pts[k]).Length;
            return total;
        }

        /// <summary>
        /// The point <paramref name="u"/> along wall line <paramref name="w"/> (from its first point), and the way the line
        /// runs there. A closed line wraps round; an open one stops at its ends.
        /// </summary>
        public FixVec2 PointAlong(int w, Fix u, out FixVec2 dir)
        {
            var pts = WallLines[w];
            var closed = WallClosed[w];
            var n = closed ? pts.Length : pts.Length - 1;
            dir = FixVec2.Right;
            if (n <= 0) return pts[0];
            if (closed)
            {
                var total = LineLength(w);
                if (total > Fix.Zero) { while (u < Fix.Zero) u += total; while (u >= total) u -= total; }
            }
            for (var k = 0; k < n; k++)
            {
                var a = pts[k];
                var e = pts[(k + 1) % pts.Length] - a;
                var len = e.Length;
                if (len.Raw == 0) continue;
                dir = e / len;
                if (u <= len || k == n - 1) return a + dir * Fix.Clamp(u, Fix.Zero, len);
                u -= len;
            }
            return pts[0];
        }

        /// <summary>The route point nearest <paramref name="p"/> (its index), or -1 with no route.</summary>
        public int NearestOnRoute(FixVec2 p)
        {
            var best = -1;
            var bestD = Fix.Zero;
            for (var k = 0; k < Route.Count; k++)
            {
                var dd = (Route[k] - p).SqrLength;
                if (best < 0 || dd < bestD) { best = k; bestD = dd; }
            }
            return best;
        }

        /// <summary>
        /// A copy of this map with every net <paramref name="times"/> as wide (the Giant Nets chaos card): each goal
        /// box grows across its mouth about its middle, and the wall points round it (the net's sides, or the notch in
        /// the boards on a rink whose nets sit in the outline) move out with its sides, so the gap to the box stays.
        /// </summary>
        public MapDef WithWideNets(int times)
        {
            var m = new MapDef
            {
                Name = Name, Author = Author, Theme = Theme, Variant = Variant, Dressing = Dressing, Music = Music,
                PuckSpot = PuckSpot,
            };
            var near = Fix.Ratio(3, 5); // how far from a goal box a wall point still belongs to its net
            var grow = new Fix[Goals.Count];
            var acrossY = new bool[Goals.Count];
            for (var g = 0; g < Goals.Count; g++)
            {
                var o = Goals[g];
                // across the mouth: from the way it faces, else the box's long side
                acrossY[g] = o.HasFacing ? Fix.Abs(o.Facing.X) >= Fix.Abs(o.Facing.Y) : (o.Max.Y - o.Min.Y) >= (o.Max.X - o.Min.X);
                var half = acrossY[g] ? (o.Max.Y - o.Min.Y) / 2 : (o.Max.X - o.Min.X) / 2;
                grow[g] = half * (times - 1);
                var n = new GoalDef { Team = o.Team, Min = o.Min, Max = o.Max, Facing = o.Facing, HasFacing = o.HasFacing, FaceOff = o.FaceOff, HasFaceOff = o.HasFaceOff };
                if (acrossY[g]) { n.Min = new FixVec2(o.Min.X, o.Min.Y - grow[g]); n.Max = new FixVec2(o.Max.X, o.Max.Y + grow[g]); }
                else { n.Min = new FixVec2(o.Min.X - grow[g], o.Min.Y); n.Max = new FixVec2(o.Max.X + grow[g], o.Max.Y); }
                m.Goals.Add(n);
            }
            for (var w = 0; w < WallLines.Count; w++)
            {
                var src = WallLines[w];
                var pts = new FixVec2[src.Length];
                for (var k = 0; k < src.Length; k++)
                {
                    var p = src[k];
                    for (var g = 0; g < Goals.Count; g++)
                    {
                        var o = Goals[g];
                        if (p.X < o.Min.X - near || p.X > o.Max.X + near || p.Y < o.Min.Y - near || p.Y > o.Max.Y + near) continue;
                        if (acrossY[g]) p = new FixVec2(p.X, p.Y + (p.Y * 2 >= o.Min.Y + o.Max.Y ? grow[g] : -grow[g]));
                        else p = new FixVec2(p.X + (p.X * 2 >= o.Min.X + o.Max.X ? grow[g] : -grow[g]), p.Y);
                        break;
                    }
                    pts[k] = p;
                }
                m.AddWall(pts, WallClosed[w]);
            }
            foreach (var s in Spawns) m.Spawns.Add(new SpawnDef { Team = s.Team, Pos = s.Pos, Facing = s.Facing });
            m.Route.AddRange(Route);
            m.Spinners.AddRange(Spinners);
            return m;
        }

        /// <summary>Where the <paramref name="index"/>-th player of a team starts (extra players line up behind the last spawn).</summary>
        public SpawnDef SpawnFor(int team, int index)
        {
            var list = Spawns.FindAll(s => s.Team == team);
            if (index < list.Count) return list[index];
            var last = list[list.Count - 1];
            var extra = index - list.Count + 1;
            var side = new FixVec2(-last.Facing.Y, last.Facing.X);
            return new SpawnDef { Team = team, Facing = last.Facing, Pos = last.Pos + side * Fix.FromInt(((extra & 1) == 1 ? 1 : -1) * ((extra + 1) / 2) * 2) };
        }
    }
}
