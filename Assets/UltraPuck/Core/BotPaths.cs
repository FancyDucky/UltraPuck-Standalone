using System.Collections.Generic;

namespace UltraPuck.Core
{
    /// <summary>
    /// How bots find their way round walls out on the ice (random rinks' side lanes, stubs, deflectors, islands and
    /// pillars). Worked out once per map: a waypoint a player's width off every corner and wall end, and the shortest
    /// way between every two of them (Floyd-Warshall). A bot that can't skate straight to where it wants to go then
    /// only checks which waypoints it can see from where it is and from where it's going, and heads for the first
    /// waypoint of the shortest way round. Fixed-point maths only and no allocation per call, so bots stay in step on
    /// every PC. Maps with no walls out on the ice (only boards and nets) aren't <see cref="Active"/>: their bots
    /// keep the older net and route steering.
    /// </summary>
    public sealed class BotPaths
    {
        private readonly MapDef _map;
        private readonly int _segments;
        private readonly long _wall, _radius;

        /// <summary>Wall pieces off the boards (nets included): their ends and boxes.</summary>
        private readonly FixVec2[] _a, _b, _lo, _hi;
        /// <summary>Is that piece part of a net (not counted when checking whether a shot's way is clear)?</summary>
        private readonly bool[] _net;
        /// <summary>Closed walls out on the ice (islands, pillars): nobody can stand inside one.</summary>
        private readonly List<FixVec2[]> _islands = new List<FixVec2[]>();

        /// <summary>The waypoints.</summary>
        public readonly FixVec2[] Nodes;
        private readonly Fix[] _dist;   // shortest way from node a to node b (row a), Never if there's none
        private readonly short[] _next; // the first node after a on that way
        private readonly Fix[] _fromStart, _toEnd, _rest;
        private readonly short[] _restEnd;

        /// <summary>How far a player's middle keeps from a wall's line: half its thickness and most of a player.</summary>
        private readonly Fix _reach;
        /// <summary>How far out from a corner the waypoints sit.</summary>
        private readonly Fix _off;
        private readonly Fix _halfWall;

        /// <summary>Does this map have walls out on the ice (not just boards and nets), so bots should use these paths?</summary>
        public readonly bool Active;

        private static readonly Fix Never = Fix.FromInt(1000000);

        /// <summary>The paths for <paramref name="map"/> with these player and wall sizes (made once, then kept with the map).</summary>
        public static BotPaths For(MapDef map, Tuning t)
        {
            var p = map.BotPaths;
            if (p != null && p._segments == map.Segments.Count && p._wall == t.WallThickness.Raw && p._radius == t.PlayerRadius.Raw) return p;
            p = new BotPaths(map, t);
            map.BotPaths = p;
            return p;
        }

        private BotPaths(MapDef map, Tuning t)
        {
            _map = map;
            _segments = map.Segments.Count;
            _wall = t.WallThickness.Raw;
            _radius = t.PlayerRadius.Raw;
            _halfWall = t.WallThickness * Fix.Half;
            _reach = _halfWall + t.PlayerRadius * Fix.Ratio(9, 10);
            _off = _halfWall + t.PlayerRadius + Fix.Ratio(2, 5);

            // the boards: the first closed wall (as MapDef.Inside has it); every other wall is out on the ice
            var boards = -1;
            for (var w = 0; w < map.WallLines.Count; w++) if (map.WallClosed[w]) { boards = w; break; }
            var a = new List<FixVec2>();
            var b = new List<FixVec2>();
            var net = new List<bool>();
            var open = false; // anything out on the ice that isn't a net?
            for (var w = 0; w < map.WallLines.Count; w++)
            {
                if (w == boards) continue;
                var pts = map.WallLines[w];
                var closed = map.WallClosed[w];
                if (closed && pts.Length > 2) _islands.Add(pts);
                var n = closed && pts.Length > 2 ? pts.Length : pts.Length - 1;
                for (var k = 0; k < n; k++)
                {
                    var p = pts[k];
                    var q = pts[(k + 1) % pts.Length];
                    var isNet = InNet(map, p, t.WallThickness) && InNet(map, q, t.WallThickness);
                    a.Add(p); b.Add(q); net.Add(isNet);
                    if (!isNet) open = true;
                }
            }
            _a = a.ToArray(); _b = b.ToArray(); _net = net.ToArray();
            _lo = new FixVec2[_a.Length]; _hi = new FixVec2[_a.Length];
            for (var k = 0; k < _a.Length; k++)
            {
                _lo[k] = new FixVec2(Fix.Min(_a[k].X, _b[k].X), Fix.Min(_a[k].Y, _b[k].Y));
                _hi[k] = new FixVec2(Fix.Max(_a[k].X, _b[k].X), Fix.Max(_a[k].Y, _b[k].Y));
            }
            Active = open && map.Route.Count <= 1;
            if (!Active)
            {
                Nodes = new FixVec2[0];
                _dist = new Fix[0]; _next = new short[0];
                _fromStart = _toEnd = _rest = new Fix[0]; _restEnd = new short[0];
                return;
            }

            // waypoints: off the outside of every corner (a corner that bends away from us: the boards' bends into the
            // ice too), and two past each end of an open wall, one either side
            var nodes = new List<FixVec2>();
            for (var w = 0; w < map.WallLines.Count; w++)
            {
                var pts = map.WallLines[w];
                var closed = map.WallClosed[w] && pts.Length > 2;
                for (var k = 0; k < pts.Length; k++)
                {
                    var v = pts[k];
                    var hasPrev = closed || k > 0;
                    var hasNext = closed || k + 1 < pts.Length;
                    if (hasPrev && hasNext)
                    {
                        var u1 = (v - pts[(k - 1 + pts.Length) % pts.Length]).Normalized;
                        var u2 = (v - pts[(k + 1) % pts.Length]).Normalized;
                        var s = u1 + u2; // points out of the corner, away from the angle between the two walls
                        if (s.SqrLength < Fix.Ratio(1, 100)) continue; // (straight on: no corner)
                        var dir = s.Normalized;
                        if (!TryNode(nodes, v + dir * _off)) TryNode(nodes, v + dir * (_off * Fix.Ratio(8, 5)));
                    }
                    else if (hasPrev || hasNext)
                    {
                        var e = (v - pts[hasPrev ? k - 1 : k + 1]).Normalized; // on past the end
                        var side = new FixVec2(-e.Y, e.X);
                        TryNode(nodes, v + (e + side) * _off);
                        TryNode(nodes, v + (e - side) * _off);
                    }
                }
            }
            // in a fixed order (by distance from the middle line, then height): the same on every PC and both halves
            nodes.Sort((p, q) =>
            {
                long ap = System.Math.Abs(p.X.Raw), aq = System.Math.Abs(q.X.Raw);
                if (ap != aq) return ap < aq ? -1 : 1;
                if (p.Y.Raw != q.Y.Raw) return p.Y.Raw < q.Y.Raw ? -1 : 1;
                return p.X.Raw.CompareTo(q.X.Raw);
            });
            if (nodes.Count > 200) nodes.RemoveRange(200, nodes.Count - 200); // (a map maker's maze: enough)
            Nodes = nodes.ToArray();
            var count = Nodes.Length;
            _dist = new Fix[count * count];
            _next = new short[count * count];
            for (var i = 0; i < count; i++)
                for (var j = 0; j < count; j++)
                {
                    var at = i * count + j;
                    if (i == j) { _dist[at] = Fix.Zero; _next[at] = (short)j; continue; }
                    if (j < i) { _dist[at] = _dist[j * count + i]; _next[at] = _dist[at] < Never ? (short)j : (short)-1; continue; }
                    var see = Clear(Nodes[i], Nodes[j]);
                    _dist[at] = see ? (Nodes[j] - Nodes[i]).Length : Never;
                    _next[at] = see ? (short)j : (short)-1;
                }
            for (var k = 0; k < count; k++)
                for (var i = 0; i < count; i++)
                {
                    var ik = _dist[i * count + k];
                    if (ik >= Never) continue;
                    for (var j = 0; j < count; j++)
                    {
                        var via = ik + _dist[k * count + j];
                        if (via < _dist[i * count + j]) { _dist[i * count + j] = via; _next[i * count + j] = _next[i * count + k]; }
                    }
                }
            _fromStart = new Fix[count];
            _toEnd = new Fix[count];
            _rest = new Fix[count];
            _restEnd = new short[count];
        }

        /// <summary>A waypoint if it's somewhere a player fits: on the ice, not in an island or a net, clear of every wall.</summary>
        private bool TryNode(List<FixVec2> nodes, FixVec2 p)
        {
            if (!_map.Inside(p) || InIsland(p) >= 0) return false;
            foreach (var g in _map.Goals) if (g.Touches(p, _halfWall)) return false;
            var need = _halfWall + Fix.FromRaw(_radius) + Fix.Ratio(3, 20);
            var need2 = need * need;
            foreach (var w in _map.Segments)
            {
                if (w.FarFrom(p, need)) continue;
                if (PointSeg2(p, w.A, w.B) < need2) return false;
            }
            nodes.Add(p);
            return true;
        }

        private static bool InNet(MapDef map, FixVec2 p, Fix slack)
        {
            foreach (var g in map.Goals) if (g.Touches(p, slack + Fix.Ratio(1, 10))) return true;
            return false;
        }

        /// <summary>Which island <paramref name="p"/> is inside, or -1.</summary>
        private int InIsland(FixVec2 p)
        {
            for (var k = 0; k < _islands.Count; k++)
            {
                var pts = _islands[k];
                var inside = false;
                for (int m = 0, j = pts.Length - 1; m < pts.Length; j = m++)
                {
                    FixVec2 a = pts[m], b = pts[j];
                    if ((a.Y > p.Y) == (b.Y > p.Y)) continue;
                    var x = a.X + (p.Y - a.Y) * (b.X - a.X) / (b.Y - a.Y);
                    if (p.X < x) inside = !inside;
                }
                if (inside) return k;
            }
            return -1;
        }

        /// <summary>
        /// A spot inside an island or pillar (nobody can get there): moved out past its nearest side instead.
        /// Anywhere else stays where it is.
        /// </summary>
        public FixVec2 OutOfIslands(FixVec2 p)
        {
            var k = InIsland(p);
            if (k < 0) return p;
            var pts = _islands[k];
            var best = p;
            var bestD = Never;
            for (var m = 0; m < pts.Length; m++)
            {
                var q = Closest(p, pts[m], pts[(m + 1) % pts.Length]);
                var d = (q - p).SqrLength;
                if (d < bestD) { bestD = d; best = q; }
            }
            var outward = (best - p).Normalized;
            return best + outward * _off;
        }

        /// <summary>
        /// Can a player skate straight from <paramref name="a"/> to <paramref name="b"/>? No wall crossed, and the way
        /// stays a player's width off every wall out on the ice (the boards only mustn't be crossed: skating along them
        /// is fine). A wall an end already touches only counts if it's crossed (a bot leaning on one, a puck against one).
        /// </summary>
        public bool Clear(FixVec2 a, FixVec2 b)
        {
            if (_map.Blocked(a, b)) return false;
            var r2 = _reach * _reach;
            var lo = new FixVec2(Fix.Min(a.X, b.X) - _reach, Fix.Min(a.Y, b.Y) - _reach);
            var hi = new FixVec2(Fix.Max(a.X, b.X) + _reach, Fix.Max(a.Y, b.Y) + _reach);
            for (var k = 0; k < _a.Length; k++)
            {
                if (_hi[k].X < lo.X || _lo[k].X > hi.X || _hi[k].Y < lo.Y || _lo[k].Y > hi.Y) continue;
                if (PointSeg2(a, _a[k], _b[k]) < r2 || PointSeg2(b, _a[k], _b[k]) < r2) continue; // (touching it already)
                if (PointSeg2(_a[k], a, b) < r2 || PointSeg2(_b[k], a, b) < r2) return false;
            }
            return true;
        }

        /// <summary>
        /// Would a puck sent from <paramref name="a"/> to <paramref name="b"/> hit a wall out on the ice (not a net's)
        /// on the way? (Checks the puck's width: <paramref name="lane"/> past the wall's face.)
        /// </summary>
        public bool ShotBlocked(FixVec2 a, FixVec2 b, Fix lane)
        {
            var reach = _halfWall + lane;
            var r2 = reach * reach;
            var lo = new FixVec2(Fix.Min(a.X, b.X) - reach, Fix.Min(a.Y, b.Y) - reach);
            var hi = new FixVec2(Fix.Max(a.X, b.X) + reach, Fix.Max(a.Y, b.Y) + reach);
            for (var k = 0; k < _a.Length; k++)
            {
                if (_net[k] || _hi[k].X < lo.X || _lo[k].X > hi.X || _hi[k].Y < lo.Y || _lo[k].Y > hi.Y) continue;
                if (Crosses(a, b, _a[k], _b[k])) return true;
                if (PointSeg2(_a[k], a, b) < r2 || PointSeg2(_b[k], a, b) < r2) return true;
                if (PointSeg2(b, _a[k], _b[k]) < r2 && PointSeg2(a, _a[k], _b[k]) >= r2) return true; // (the far end right on it)
            }
            return false;
        }

        /// <summary>
        /// Where to head for to get from <paramref name="pos"/> to <paramref name="target"/>: 0 straight there (way is
        /// the target), 1 a waypoint round the walls in between, -1 no way found (way is the target).
        /// </summary>
        public int Way(FixVec2 pos, FixVec2 target, out FixVec2 way)
        {
            way = target;
            if (Clear(pos, target)) return 0;
            var count = Nodes.Length;
            if (count == 0) return -1;
            for (var n = 0; n < count; n++)
            {
                _fromStart[n] = Clear(pos, Nodes[n]) ? (Nodes[n] - pos).Length : Never;
                _toEnd[n] = Clear(Nodes[n], target) ? (target - Nodes[n]).Length : Never;
            }
            // from each node: the shortest rest of the way (to a node that sees the target, then the target)
            for (var a = 0; a < count; a++)
            {
                var best = Never;
                short end = -1;
                for (var b = 0; b < count; b++)
                {
                    if (_toEnd[b] >= Never) continue;
                    var d = _dist[a * count + b];
                    if (d >= Never) continue;
                    if (d + _toEnd[b] < best) { best = d + _toEnd[b]; end = (short)b; }
                }
                _rest[a] = best;
                _restEnd[a] = end;
            }
            var first = -1;
            var firstCost = Never;
            for (var a = 0; a < count; a++)
            {
                if (_fromStart[a] >= Never || _rest[a] >= Never) continue;
                var cost = _fromStart[a] + _rest[a];
                // (a dead heat: the nearer waypoint, so both teams choose alike on a mirrored rink)
                if (first < 0 || cost < firstCost || (cost == firstCost && _fromStart[a] < _fromStart[first])) { first = a; firstCost = cost; }
            }
            if (first < 0) return -1;
            // skip ahead along the way while the next stop is in sight (or we're already at this one)
            var hop = first;
            var last = _restEnd[first];
            for (var step = 0; step < 4; step++)
            {
                var here = (Nodes[hop] - pos).SqrLength < Fix.One;
                if (hop == last)
                {
                    if (here) return 0; // (at the last waypoint: the target's in sight from here)
                    break;
                }
                var nxt = _next[hop * count + last];
                if (nxt < 0) break;
                if (!here && !Clear(pos, Nodes[nxt])) break;
                hop = nxt;
            }
            way = Nodes[hop];
            return 1;
        }

        /// <summary>The nearest point to <paramref name="p"/> on the piece of wall from <paramref name="a"/> to <paramref name="b"/>.</summary>
        public static FixVec2 Closest(FixVec2 p, FixVec2 a, FixVec2 b)
        {
            var d = b - a;
            var len2 = FixVec2.Dot(d, d);
            if (len2.Raw <= 0) return a;
            var t = Fix.Clamp01(FixVec2.Dot(p - a, d) / len2);
            return a + d * t;
        }

        private static Fix PointSeg2(FixVec2 p, FixVec2 a, FixVec2 b) { return (p - Closest(p, a, b)).SqrLength; }

        private static bool Crosses(FixVec2 a, FixVec2 b, FixVec2 c, FixVec2 e)
        {
            var d = b - a;
            var f = e - c;
            var den = FixVec2.Cross(d, f);
            if (den.Raw == 0) return false;
            var t = FixVec2.Cross(c - a, f) / den;
            var u = FixVec2.Cross(c - a, d) / den;
            return t >= Fix.Zero && t <= Fix.One && u >= Fix.Zero && u <= Fix.One;
        }
    }
}
