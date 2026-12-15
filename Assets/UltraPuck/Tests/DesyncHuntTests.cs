using System.Collections.Generic;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using UltraPuck.Core;
using UltraPuck.Core.Net;
using UnityEngine;

namespace UltraPuck.Tests
{
    /// <summary>
    /// Long online matches the way people play them (cards after goals, chaos cards, bots, a bad network) with every
    /// PC's game compared every 30 ticks: the first difference fails the test and names the fields that differ.
    /// </summary>
    public class DesyncHuntTests
    {
        private static MapDef Rink(string file)
        {
            return MapDef.FromJson(File.ReadAllText(Path.Combine(Application.streamingAssetsPath, "Maps", file)));
        }

        private static CardLibrary Cards()
        {
            var lib = new CardLibrary();
            var files = Directory.GetFiles(Path.Combine(Application.streamingAssetsPath, "Cards"), "*.json");
            System.Array.Sort(files, System.StringComparer.Ordinal);
            foreach (var f in files) lib.AddJson(File.ReadAllText(f), Path.GetFileName(f));
            return lib;
        }

        /// <summary>A person's controls: random, held for a few ticks, every button now and then, picking cards.</summary>
        private static PlayerInput Person(int who, int tick)
        {
            var r = new System.Random(who * 7919 + tick / 6);
            return new PlayerInput
            {
                MoveX = (sbyte)r.Next(-127, 128), MoveY = (sbyte)r.Next(-127, 128),
                AimX = (sbyte)r.Next(-127, 128), AimY = (sbyte)r.Next(-127, 128),
                Buttons = (byte)(r.Next(0, 256) & ~(PlayerInput.Pause | PlayerInput.ResetPuck)), // (no pausing, no puck resets: free play's)
                Pick = (byte)(r.Next(3) == 0 ? r.Next(1, 4) : 0),
            };
        }

        [TestCase("hockey-rink.json", 11u, false, false), TestCase("hockey-rink.json", 23u, true, false), TestCase("hockey-rink.json", 41u, false, true), TestCase("hockey-rink.json", 53u, true, true)]
        [Timeout(900000)]
        public void LongCardMatchesStayIdentical(string rink, uint seed, bool lateJoin, bool spikes)
        {
            Hunt(rink, seed, lateJoin, spikes, spikes); // (with hitches a PC may need the host's game handed over)
        }

        private void Hunt(string rink, uint seed, bool lateJoin, bool spikes, bool allowResync)
        {
            var map = Rink(rink);
            var cards = Cards();
            System.Func<Simulation> make = () =>
            {
                var t = new Tuning { ChaosPerMille = 600, MultiChaos = true, PickTime = Fix.FromInt(4), GoalsToWin = 0, TimeLimit = Fix.FromInt(60 * 60) };
                return new Simulation(map, t, cards);
            };
            var net = new FakeNetwork((int)seed) { Latency = 0.04, Jitter = 0.03, Loss = 0.04 };
            var host = NetSession.Host(net.Add(), make, 3u);
            var guest = NetSession.Join(net.Add(), make, 3u);
            host.SetLocalPlayers(new[] { new KeyValuePair<string, int>("H", 0) });
            guest.SetLocalPlayers(new[] { new KeyValuePair<string, int>("G", 1) });
            host.Bots = 2;
            const double dt = 1.0 / 120.0;
            var now = 0.0;
            var all = new List<NetSession> { host, guest };
            // lag spikes: now and then a guest's PC freezes for 0.2-0.7 s (no updates, no steps), like a hitch on a real PC
            var frozen = new Dictionary<NetSession, int>();
            var spikeRng = new System.Random((int)seed);
            System.Func<NetSession, bool> stuck = x => frozen.ContainsKey(x) && frozen[x] > 0;
            System.Action tick = () =>
            {
                now += dt; net.Advance(dt);
                if (spikes)
                    foreach (var x in all)
                    {
                        if (x == host) continue;
                        if (stuck(x)) frozen[x]--;
                        else if (x.Current == NetSession.Stage.Playing && spikeRng.Next(600) == 0) frozen[x] = 24 + spikeRng.Next(60);
                    }
                foreach (var s in all) if (!stuck(s)) s.Update(now);
            };
            for (var k = 0; k < 900 && !(guest.Current == NetSession.Stage.Lobby && guest.Seats.Count == 4); k++) tick();
            host.StartMatch(seed);
            for (var k = 0; k < 900 && guest.Current != NetSession.Stage.Playing; k++) tick();
            Assert.AreEqual(NetSession.Stage.Playing, guest.Current);

            var catchUp = new Dictionary<NetSession, float>();
            var lastCompared = -1;
            int pendingAt = -1, pendingSince = 0, lasting = 0;
            var picks = 0;
            var wasPicking = false;
            NetSession late = null;
            for (var k = 0; k < 120 * 240; k++)
            {
                tick();
                for (var i = 0; i < all.Count; i++)
                {
                    var x = all[i];
                    if (stuck(x) || x.Current != NetSession.Stage.Playing || x.Match == null) continue;
                    // as the game does: one tick a step, a little faster while behind the host (up to twice as fast)
                    var behind = x.Behind;
                    float owed;
                    catchUp.TryGetValue(x, out owed);
                    if (behind > 2f) owed += System.Math.Min(1f, (behind - 2f) * 0.1f);
                    var n = 1;
                    while (owed >= 1f) { owed -= 1f; n++; }
                    catchUp[x] = owed;
                    for (var k2 = 0; k2 < n; k2++) x.Step(new[] { Person(10 + i, x.Match.LocalInputTick) });
                }
                if (lateJoin && late == null && k == 120 * 60)
                {
                    late = NetSession.Join(net.Add(), make, 3u);
                    late.SetLocalPlayers(new[] { new KeyValuePair<string, int>("L", NetSession.Look(0, 2, true)) }); // (ready: in at once)
                    all.Add(late);
                }
                var picking = host.Match.State.Phase == Phase.Picking;
                if (picking && !wasPicking) picks++;
                wasPicking = picking;
                // compare every PC that's playing at the newest tick all of them have settled
                var playing = all.FindAll(s => s.Current == NetSession.Stage.Playing && s.Match != null);
                var upTo = int.MaxValue;
                foreach (var s in playing) upTo = System.Math.Min(upTo, s.Match.Confirmed - 1);
                var at = pendingAt >= 0 ? pendingAt : upTo - upTo % 30;
                if (at > lastCompared)
                {
                    var a = host.Match.SavedAt(at);
                    if (a != null)
                    {
                        var ok = true;
                        foreach (var s in playing)
                        {
                            if (s == host) continue;
                            var b = s.Match.SavedAt(at);
                            if (b == null) { ok = false; break; }
                            if (a.Checksum() != b.Checksum())
                            {
                                // (a PC may not have heard yet that the host had its player coasting: it plays that
                                // tick again when it does; only a difference that lasts is a desync)
                                if (pendingAt != at) { pendingAt = at; pendingSince = k; }
                                else if (k - pendingSince > 150 && allowResync) { lasting++; pendingAt = -1; lastCompared = at; } // (the PCs' own checks put it right)
                                else if (k - pendingSince > 150)
                                    Assert.Fail("PC " + all.IndexOf(s) + " differs from the host at tick " + at + " (" + picks + " picks so far):\n" + Diff(a, b));
                                ok = false;
                                break;
                            }
                        }
                        if (ok) { lastCompared = at; pendingAt = -1; }
                    }
                    else if (pendingAt >= 0) pendingAt = -1; // (gone from the host's history: the PCs' own checks cover it)
                }
                foreach (var s in all)
                    if (s.DesyncTick >= 0 && !allowResync)
                    {
                        var t = s.DesyncTick;
                        var a2 = host.Match.SavedAt(t);
                        var info = "";
                        foreach (var o in all)
                            info += "\n  PC " + all.IndexOf(o) + ": tick " + (o.Match != null ? o.Match.Tick : -1) + ", confirmed " + (o.Match != null ? o.Match.Confirmed : -1) + ", desync " + o.DesyncTick;
                        foreach (var o in all)
                        {
                            if (o == host || o.Match == null) continue;
                            var b2 = o.Match.SavedAt(t);
                            if (a2 != null && b2 != null) info += "\n PC " + all.IndexOf(o) + " vs host at " + t + ":\n" + Diff(a2, b2);
                            else info += "\n PC " + all.IndexOf(o) + ": state at " + t + " not kept (host " + (a2 != null) + ", it " + (b2 != null) + ")";
                        }
                        Assert.Fail(s.Problem + info);
                    }
            }
            foreach (var o in all) Debug.Log("Desync hunt PC " + all.IndexOf(o) + ": tick " + o.Match.Tick + ", confirmed " + o.Match.Confirmed);
            Debug.Log("Desync hunt " + rink + " seed " + seed + ": " + host.Match.Tick + " ticks, " + picks + " picks, score " +
                      host.Match.State.Score[0] + "-" + host.Match.State.Score[1] + ", compared up to " + lastCompared + ", phase " + host.Match.State.Phase + ", players " + host.Match.State.Players.Length + ", puck " + host.Match.State.PuckPos.X.ToDouble() + "," + host.Match.State.PuckPos.Y.ToDouble() + ", clock " + host.Match.State.Clock.ToDouble());
            Debug.Log("Desync hunt seed " + seed + ": lasting differences " + lasting + ", resyncs " + string.Join(", ", all.ConvertAll(x => x.Resynced.ToString()).ToArray()) + ", compared " + string.Join(", ", all.ConvertAll(x => x.ChecksCompared.ToString()).ToArray()));
            // at the end: every PC on the same game, and no desync left on screen
            var end = host.Match.Tick - 20;
            for (var k = 0; k < 1200; k++)
            {
                var done = true;
                foreach (var x in all) done &= x.Match.Confirmed >= end;
                if (done) break;
                tick();
                foreach (var x in all) if (!stuck(x) && x.Current == NetSession.Stage.Playing) x.Step(new[] { default(PlayerInput) });
            }
            for (var k = 0; k <= Rollback.RewindEvery; k++) { tick(); foreach (var x in all) if (!stuck(x)) x.Step(new[] { default(PlayerInput) }); }
            var hs = host.Match.SavedAt(end);
            foreach (var x in all)
            {
                if (x == host) continue;
                var xs = x.Match.SavedAt(end);
                Assert.IsNotNull(xs, "PC " + all.IndexOf(x) + " has the end tick");
                Assert.AreEqual(hs.Checksum(), xs.Checksum(), "PC " + all.IndexOf(x) + " ends on the host's game:\n" + Diff(hs, xs));
            }
            foreach (var x in all) Assert.AreEqual(-1, x.DesyncTick, "no desync left showing: " + x.Problem);
            Assert.Greater(lastCompared, 120 * 60, "compared most of the match");
        }

        /// <summary>
        /// A guest's game is knocked off (as a bug would): the desync is caught and reported (the Desynced callback, for
        /// the file), the host hands the guest its game, and from then on both are identical again with no desync showing.
        /// </summary>
        [Test, Timeout(300000)]
        public void ADesyncIsPutRightFromTheHost()
        {
            var map = Rink("hockey-rink.json");
            var cards = Cards();
            System.Func<Simulation> make = () => new Simulation(map, new Tuning(), cards);
            var net = new FakeNetwork(17) { Latency = 0.04, Jitter = 0.02, Loss = 0.03 };
            var host = NetSession.Host(net.Add(), make, 3u);
            var guest = NetSession.Join(net.Add(), make, 3u);
            host.SetLocalPlayers(new[] { new KeyValuePair<string, int>("H", 0) });
            guest.SetLocalPlayers(new[] { new KeyValuePair<string, int>("G", 1) });
            host.Bots = 2;
            var reports = new List<string>();
            host.Desynced = (t, st, a, b) => reports.Add("host " + t);
            guest.Desynced = (t, st, a, b) => reports.Add("guest " + t);
            const double dt = 1.0 / 120.0;
            var now = 0.0;
            var all = new[] { host, guest };
            System.Action tick = () => { now += dt; net.Advance(dt); foreach (var s in all) s.Update(now); };
            System.Action play = () => { tick(); for (var i = 0; i < all.Length; i++) if (all[i].Current == NetSession.Stage.Playing) all[i].Step(new[] { Person(30 + i, all[i].Match.LocalInputTick) }); };
            for (var k = 0; k < 900 && !(guest.Current == NetSession.Stage.Lobby && guest.Seats.Count == 4); k++) tick();
            host.StartMatch(5u);
            for (var k = 0; k < 900 && guest.Current != NetSession.Stage.Playing; k++) tick();
            for (var k = 0; k < 5 * 120; k++) play();
            Assert.AreEqual(0, guest.Resynced);

            // a bug: the guest's own game moves a bot a little (nobody else's does)
            var p = guest.Match.State.Players[2];
            p.Pos = new FixVec2(p.Pos.X + Fix.FromInt(1), p.Pos.Y);
            for (var k = 0; k < 8 * 120; k++) play();
            Assert.Greater(reports.Count, 0, "the desync was reported (for the file)");
            Assert.AreEqual(1, guest.Resynced, "the guest was handed the host's game once");

            // and from then on, the same game
            for (var k = 0; k < 5 * 120; k++) play();
            var settle = host.Match.Tick - 30;
            for (var k = 0; k < 600 && (host.Match.Confirmed < settle || guest.Match.Confirmed < settle); k++) play();
            var h = host.Match.SavedAt(settle);
            var g = guest.Match.SavedAt(settle);
            Assert.IsNotNull(h); Assert.IsNotNull(g);
            Assert.AreEqual(h.Checksum(), g.Checksum(), "identical again:\n" + Diff(h, g));
            Assert.AreEqual(-1, host.DesyncTick, "no desync showing on the host");
            Assert.AreEqual(-1, guest.DesyncTick, "nor on the guest");
        }

        /// <summary>
        /// The host starts another match with the same people: the new match is checked against itself, not against the
        /// other PC's fingerprints from the last one (every rematch used to show a "Desync" that wasn't one).
        /// </summary>
        [Test, Timeout(300000)]
        public void ARematchIsNotCheckedAgainstTheLastMatch()
        {
            NetSession host, guest; List<string> reports; System.Action play;
            TwoPcs(out host, out guest, out reports, out play);
            for (var match = 0; match < 3; match++)
            {
                Start(host, guest, play, (uint)(5 + match * 100));
                var before = host.ChecksCompared;
                for (var k = 0; k < 8 * 120; k++) play();
                Assert.Greater(host.ChecksCompared, before + 3, "the games were compared in match " + (match + 1));
                Assert.AreEqual(0, reports.Count, "match " + (match + 1) + ": " + string.Join(", ", reports));
                Assert.AreEqual(0, guest.Resynced, "nothing to put right in match " + (match + 1));
            }
        }

        /// <summary>
        /// A PC put right late in one match is still checked from the start of the next one (the host used to ignore its
        /// fingerprints there until the tick it was put right at).
        /// </summary>
        [Test, Timeout(300000)]
        public void ARealDesyncEarlyInARematchIsStillCaught()
        {
            NetSession host, guest; List<string> reports; System.Action play;
            TwoPcs(out host, out guest, out reports, out play);
            System.Action knock = () => { var p = guest.Match.State.Players[2]; p.Pos = new FixVec2(p.Pos.X + Fix.FromInt(1), p.Pos.Y); };
            Start(host, guest, play, 5u);
            for (var k = 0; k < 20 * 120; k++) play();
            knock();
            for (var k = 0; k < 6 * 120; k++) play();
            Assert.AreEqual(1, guest.Resynced, "put right once in the first match");

            Start(host, guest, play, 105u);
            for (var k = 0; k < 4 * 120; k++) play();
            Assert.AreEqual(1, guest.Resynced, "the rematch starts clean");
            knock();
            for (var k = 0; k < 6 * 120; k++) play();
            Assert.Less(host.Match.Tick, 20 * 120, "still earlier than when it was put right in the first match");
            Assert.AreEqual(2, guest.Resynced, "and put right in the second");
            Assert.AreEqual(-1, host.DesyncTick, "no desync left showing");
        }

        /// <summary>A host and a guest in the lobby with two bots; <paramref name="play"/> runs a tick on both.</summary>
        private static void TwoPcs(out NetSession host, out NetSession guest, out List<string> reports, out System.Action play)
        {
            var map = Rink("hockey-rink.json");
            var cards = Cards();
            System.Func<Simulation> make = () => new Simulation(map, new Tuning(), cards);
            var net = new FakeNetwork(17) { Latency = 0.04, Jitter = 0.02, Loss = 0.03 };
            var h = NetSession.Host(net.Add(), make, 3u);
            var g = NetSession.Join(net.Add(), make, 3u);
            h.SetLocalPlayers(new[] { new KeyValuePair<string, int>("H", 0) });
            g.SetLocalPlayers(new[] { new KeyValuePair<string, int>("G", 1) });
            h.Bots = 2;
            var seen = new List<string>();
            h.Desynced = (t, st, a, b) => seen.Add("host " + t);
            g.Desynced = (t, st, a, b) => seen.Add("guest " + t);
            const double dt = 1.0 / 120.0;
            var now = 0.0;
            var all = new[] { h, g };
            play = () =>
            {
                now += dt; net.Advance(dt);
                foreach (var s in all) s.Update(now);
                for (var i = 0; i < all.Length; i++) if (all[i].Current == NetSession.Stage.Playing) all[i].Step(new[] { Person(30 + i, all[i].Match.LocalInputTick) });
            };
            for (var k = 0; k < 900 && !(g.Current == NetSession.Stage.Lobby && g.Seats.Count == 4); k++) play();
            Assert.AreEqual(4, g.Seats.Count, "the guest got in");
            host = h; guest = g; reports = seen;
        }

        private static void Start(NetSession host, NetSession guest, System.Action play, uint seed)
        {
            host.StartMatch(seed);
            for (var k = 0; k < 900 && !(guest.Current == NetSession.Stage.Playing && guest.MatchId == host.MatchId); k++) play();
            Assert.AreEqual(host.MatchId, guest.MatchId, "the guest is in the new match");
        }

        /// <summary>
        /// A copy of the game (the state handed to a PC joining or put right: StateCodec, and the one a rewind starts
        /// from: Clone) plays on exactly as the original does, for a long card match with chaos cards (portals, rocks,
        /// ice, walls...): a field either one misses would split the PCs after every hand-over or rewind.
        /// </summary>
        [Test, Timeout(600000)]
        public void ACopiedGamePlaysOnTheSame()
        {
            var map = Rink("hockey-rink.json");
            var cards = Cards();
            var t = new Tuning { ChaosPerMille = 600, MultiChaos = true, PickTime = Fix.FromInt(2), GoalsToWin = 0, TimeLimit = Fix.FromInt(60 * 60) };
            var sim = new Simulation(map, t, cards);
            var s = sim.NewGame(new[] { 0, 1, 0, 1 }, 77u, new[] { false, false, true, true });
            System.Func<GameState, int, PlayerInput[]> inputs = (st, tick) =>
            {
                var a = new PlayerInput[st.Players.Length];
                for (var p = 0; p < a.Length; p++) a[p] = st.Players[p].Bot ? default(PlayerInput) : Person(50 + p, tick);
                return a;
            };
            var checkedAt = 0;
            for (var tick = 0; tick < 120 * 300; tick++)
            {
                if (tick % 157 == 0)
                {
                    foreach (var how in new[] { "StateCodec", "Clone" })
                    {
                        var a = s.Clone();
                        var b = how == "Clone" ? s.Clone() : StateCodec.Read(StateCodec.Write(s));
                        Assert.AreEqual(a.Checksum(), b.Checksum(), how + " at " + tick + ":\n" + Diff(a, b));
                        for (var k = 0; k < 240; k++)
                        {
                            var i = inputs(a, tick + k);
                            sim.Step(a, sim.Route(a, i));
                            sim.Step(b, sim.Route(b, i));
                            if (a.Checksum() != b.Checksum())
                                Assert.Fail(how + " copy at tick " + tick + " parts " + (k + 1) + " ticks later:\n" + Diff(a, b));
                        }
                    }
                    checkedAt++;
                }
                sim.Step(s, sim.Route(s, inputs(s, tick)));
            }
            Debug.Log("Copies checked " + checkedAt + " times; score " + s.Score[0] + "-" + s.Score[1] + ", portals " + s.Portals.Length + ", rocks " + s.Rocks.Length);
        }

        /// <summary>The fields of two states that differ (paths and both values), at most 40.</summary>
        private static string Diff(GameState a, GameState b)
        {
            var lines = new List<string>();
            Walk("state", typeof(GameState), a, b, lines, 0);
            return string.Join("\n", lines.ToArray());
        }

        private static void Walk(string path, System.Type t, object a, object b, List<string> lines, int depth)
        {
            if (lines.Count >= 40 || depth > 8) return;
            if (a == null || b == null) { if ((a == null) != (b == null)) lines.Add(path + ": " + (a ?? "null") + " / " + (b ?? "null")); return; }
            if (t.IsPrimitive || t.IsEnum || t == typeof(string)) { if (!a.Equals(b)) lines.Add(path + ": " + a + " / " + b); return; }
            if (t == typeof(Fix)) { if (!a.Equals(b)) lines.Add(path + ": " + ((Fix)a).ToDouble() + " / " + ((Fix)b).ToDouble()); return; }
            if (t.IsArray)
            {
                var x = (System.Array)a; var y = (System.Array)b;
                if (x.Length != y.Length) { lines.Add(path + ".Length: " + x.Length + " / " + y.Length); return; }
                for (var i = 0; i < x.Length; i++) Walk(path + "[" + i + "]", t.GetElementType(), x.GetValue(i), y.GetValue(i), lines, depth + 1);
                return;
            }
            foreach (var f in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                Walk(path + "." + f.Name, f.FieldType, f.GetValue(a), f.GetValue(b), lines, depth + 1);
        }
    }
}
