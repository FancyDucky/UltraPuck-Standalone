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
    /// People coming and going in a long online card match: guests quit (saying so) or vanish (no word: timed out),
    /// come back, strangers join part-way, people change team, the host removes someone, at random moments (the card
    /// pick, a replay, the countdown). After all of it every PC still in plays the host's game, nobody's stuck, nobody
    /// sees a desync, and everyone who came back is on their own seat.
    /// </summary>
    public class NetChurnTests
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

        private static PlayerInput Person(int who, int tick)
        {
            var r = new System.Random(who * 7919 + tick / 6);
            return new PlayerInput
            {
                MoveX = (sbyte)r.Next(-127, 128), MoveY = (sbyte)r.Next(-127, 128),
                AimX = (sbyte)r.Next(-127, 128), AimY = (sbyte)r.Next(-127, 128),
                Buttons = (byte)(r.Next(0, 256) & ~(PlayerInput.Pause | PlayerInput.ResetPuck)),
                Pick = (byte)(r.Next(3) == 0 ? r.Next(1, 4) : 0),
            };
        }

        private sealed class Pc
        {
            public NetSession S;
            public string Name;
            public int Colour, Symbol;
            public bool Gone;     // quit or vanished (not updated any more)
            public bool Frozen;   // vanished: not updated, not disposed (the host times it out)
            public int Who;       // for its controls
            public float Owed;
        }

        [TestCase(7u, false), TestCase(19u, false), TestCase(29u, true), TestCase(37u, true)]
        [Timeout(900000)]
        public void PeopleComingAndGoingKeepEveryoneOnOneGame(uint seed, bool spikes)
        {
            var map = Rink("hockey-rink.json");
            var cards = Cards();
            System.Func<Simulation> make = () =>
            {
                var t = new Tuning { ChaosPerMille = 400, MultiChaos = true, PickTime = Fix.FromInt(4), GoalsToWin = 0, TimeLimit = Fix.FromInt(60 * 60) };
                return new Simulation(map, t, cards);
            };
            var net = new FakeNetwork((int)seed) { Latency = 0.04, Jitter = 0.03, Loss = 0.04 };
            var rng = new System.Random((int)seed * 31 + 1);
            const double dt = 1.0 / 120.0;
            var now = 0.0;
            var host = new Pc { S = NetSession.Host(net.Add(), make, 3u), Name = "H", Colour = 0, Symbol = 0, Who = 1 };
            var pcs = new List<Pc> { host };
            var log = new List<string>();
            System.Action<Pc> setPlayers = pc => pc.S.SetLocalPlayers(new[] { new KeyValuePair<string, int>(pc.Name, NetSession.Look(pc.Colour, pc.Symbol, true)) });
            setPlayers(host);
            host.S.SetLocalStyles(new[] { 0, 0 }, new[] { AccountOf("H") });
            // each game handed over (tick, fingerprint): does the host's own game at that tick stay what it sent?
            var sent = new List<KeyValuePair<int, ulong>>();
            host.S.Log = line =>
            {
                log.Add("  (H at tick " + (host.S.Match != null ? host.S.Match.Tick : -1) + ": " + line + ")");
                var m = System.Text.RegularExpressions.Regex.Match(line, @"at tick (\d+) fingerprint ([0-9a-f]+)");
                if (m.Success) sent.Add(new KeyValuePair<int, ulong>(int.Parse(m.Groups[1].Value), System.Convert.ToUInt64(m.Groups[2].Value, 16)));
            };
            var whoNext = 2;
            System.Func<string, int, Pc> join = (name, colour) =>
            {
                var pc = new Pc { S = NetSession.Join(net.Add(), make, 3u), Name = name, Colour = colour, Symbol = whoNext % 8, Who = whoNext++ };
                setPlayers(pc);
                pc.S.SetLocalStyles(new[] { 0, 0 }, new[] { AccountOf(name) }); // (each person their own account, as on Steam)
                pc.S.Log =line => log.Add("  (" + name + " at host tick " + (pcs[0].S.Match != null ? pcs[0].S.Match.Tick : -1) + ": " + line + ")");
                pcs.Add(pc);
                return pc;
            };
            join("A", 1);
            join("B", 0);
            host.S.Bots = 1;

            var frozenFor = new Dictionary<Pc, int>();
            System.Func<Pc, bool> stuck = pc => frozenFor.ContainsKey(pc) && frozenFor[pc] > 0;
            System.Action tick = () =>
            {
                now += dt; net.Advance(dt);
                foreach (var pc in pcs)
                {
                    if (pc.Gone) continue;
                    if (spikes && pc != host)
                    {
                        if (stuck(pc)) frozenFor[pc]--;
                        else if (pc.S.Current == NetSession.Stage.Playing && rng.Next(900) == 0) frozenFor[pc] = 24 + rng.Next(48);
                    }
                    if (!stuck(pc)) pc.S.Update(now);
                }
            };
            System.Action play = () =>
            {
                tick();
                foreach (var pc in pcs)
                {
                    var x = pc.S;
                    if (pc.Gone || stuck(pc) || x.Current != NetSession.Stage.Playing || x.Match == null) continue;
                    var behind = x.Behind;
                    if (behind > 2f) pc.Owed += System.Math.Min(1f, (behind - 2f) * 0.1f);
                    var n = 1;
                    while (pc.Owed >= 1f) { pc.Owed -= 1f; n++; }
                    for (var k = 0; k < n; k++) x.Step(new[] { Person(pc.Who, x.Match.LocalInputTick) });
                }
            };

            for (var k = 0; k < 900 && pcs.Exists(p => p != host && p.S.Seats.Count != 4); k++) tick();
            Assert.AreEqual(4, host.S.Seats.Count);
            host.S.StartMatch(seed);
            for (var k = 0; k < 900 && pcs.Exists(p => p.S.Current != NetSession.Stage.Playing); k++) tick();
            foreach (var pc in pcs) Assert.AreEqual(NetSession.Stage.Playing, pc.S.Current, pc.Name + " playing");

            var lasting = 0;
            var lastCompared = -1;
            int pendingAt = -1, pendingSince = 0;
            var pendingInfo = "";
            // every PC's game at each tick as it finally stood (just before it leaves the history), with what fed it
            var history = new Dictionary<NetSession, Dictionary<int, KeyValuePair<ulong, string>>>();
            var recorded = new Dictionary<NetSession, int>();
            var wasSameFor = new Dictionary<NetSession, bool>();
            var caught = 0;
            System.Action record = () =>
            {
                foreach (var pc in pcs)
                {
                    var x = pc.S;
                    if (pc.Gone || x.Current != NetSession.Stage.Playing || x.Match == null) continue;
                    Dictionary<int, KeyValuePair<ulong, string>> h;
                    if (!history.TryGetValue(x, out h)) { h = new Dictionary<int, KeyValuePair<ulong, string>>(); history[x] = h; recorded[x] = x.Match.Tick; }
                    var upTo = x.Match.Tick - Rollback.Ring + 1; // (the oldest a rewind can no longer change)
                    for (var t = recorded[x]; t <= upTo; t++)
                    {
                        var st = x.Match.SavedAt(t);
                        if (st == null) continue;
                        var sb = new System.Text.StringBuilder();
                        for (var p = 0; p < x.Match.Players; p++)
                        {
                            PlayerInput u;
                            x.Match.UsedAt(p, t, out u);
                            sb.Append(" p" + p + "=" + Str(u) + (x.Match.AwayAt(p, t) ? (x.Match.CoastOf(p) ? "C" : "A") : "") + (x.Match.LaggedAt(p, t) ? "L" : "") + (st.Players[p].Bot ? "b" : "") + (st.Players[p].Lagging ? "g" : ""));
                        }
                        h[t] = new KeyValuePair<ulong, string>(st.Checksum(), "L" + x.Layout + sb);
                        // a PC parting from the host: what differs, while both still have the tick before
                        if (pc != host && x.Layout == host.S.Layout && caught < 4)
                        {
                            var hs0 = host.S.Match.SavedAt(t);
                            var same = hs0 == null || hs0.Checksum() == st.Checksum();
                            bool before;
                            if (!same && (!wasSameFor.TryGetValue(x, out before) || before))
                            {
                                caught++;
                                var sb2 = new System.Text.StringBuilder("  [" + pc.Name + " parts at " + t + ", its tick " + x.Match.Tick + ", host tick " + host.S.Match.Tick + "]\n" + Diff(hs0, st) + "\n");
                                for (var p = 0; p < x.Match.Players; p++)
                                {
                                    PlayerInput ua, ub, ra, rb;
                                    var hu = host.S.Match.UsedAt(p, t - 1, out ua); var xu = x.Match.UsedAt(p, t - 1, out ub);
                                    var hr = host.S.Match.TryGetInput(p, t - 1, out ra); var xr = x.Match.TryGetInput(p, t - 1, out rb);
                                    sb2.Append("   p" + p + " at " + (t - 1) + ": used " + (hu ? Str(ua) : "?") + " / " + (xu ? Str(ub) : "?") + " have " + (hr ? Str(ra) : "-") + " / " + (xr ? Str(rb) : "-") +
                                               " away " + Span(host.S.Match, p) + " / " + Span(x.Match, p) + " lagged " + host.S.Match.LaggedAt(p, t - 1) + "/" + x.Match.LaggedAt(p, t - 1) + "\n");
                                }
                                Dictionary<int, KeyValuePair<ulong, string>> hh0;
                                if (history.TryGetValue(host.S, out hh0))
                                    for (var t2 = t - 3; t2 < t; t2++)
                                    {
                                        KeyValuePair<ulong, string> e1, e2;
                                        if (hh0.TryGetValue(t2, out e1)) sb2.Append("   host " + t2 + " " + e1.Key.ToString("x") + e1.Value + "\n");
                                        if (h.TryGetValue(t2, out e2)) sb2.Append("   them " + t2 + " " + e2.Key.ToString("x") + e2.Value + "\n");
                                    }
                                var prevH = host.S.Match.SavedAt(t - 1); var prevX = x.Match.SavedAt(t - 1);
                                sb2.Append("   the tick before: " + (prevH == null || prevX == null ? "not kept" : prevH.Checksum() == prevX.Checksum() ? "same" : "different too"));
                                log.Add(sb2.ToString());
                            }
                            wasSameFor[x] = same;
                        }
                    }
                    recorded[x] = System.Math.Max(recorded[x], upTo + 1);
                }
            };
            var nextEvent = 120 * 8;
            var strangers = 0;
            const int total = 120 * 200;
            for (var k = 0; k < total; k++)
            {
                play();
                record();
                // a game handed over that the host itself later played differently
                for (var i = sent.Count - 1; i >= 0; i--)
                {
                    Dictionary<int, KeyValuePair<ulong, string>> hh1;
                    KeyValuePair<ulong, string> fin;
                    if (!history.TryGetValue(host.S, out hh1) || !hh1.TryGetValue(sent[i].Key, out fin)) continue;
                    if (fin.Key != sent[i].Value) log.Add("  !! the host handed over tick " + sent[i].Key + " as " + sent[i].Value.ToString("x16") + " but finally played it as " + fin.Key.ToString("x16"));
                    sent.RemoveAt(i);
                }

                // something happens now and then (no new events in the last 40 s: everything settles)
                if (k == nextEvent && k < total - 120 * 40)
                {
                    nextEvent = k + 120 * (6 + rng.Next(10));
                    var guests = pcs.FindAll(p => p != host && !p.Gone && p.S.Current == NetSession.Stage.Playing);
                    var gone = pcs.FindAll(p => p.Gone && p.Name != null);
                    var phase = host.S.Match.State.Phase;
                    var what = rng.Next(6);
                    if (what == 0 && guests.Count > 0)
                    {
                        var g = guests[rng.Next(guests.Count)];
                        log.Add(k + " " + phase + ": " + g.Name + " quits");
                        g.S.Dispose(); g.Gone = true;
                    }
                    else if (what == 1 && guests.Count > 0)
                    {
                        var g = guests[rng.Next(guests.Count)];
                        log.Add(k + " " + phase + ": " + g.Name + " vanishes");
                        g.Gone = true; g.Frozen = true;
                    }
                    else if (what == 2 && gone.Count > 0)
                    {
                        var g = gone[rng.Next(gone.Count)];
                        log.Add(k + " " + phase + ": " + g.Name + " comes back");
                        var name = g.Name; g.Name = null; // (that PC is done with; its person is on a new one)
                        join(name, g.Colour);
                    }
                    else if (what == 3 && strangers < 2)
                    {
                        strangers++;
                        var name = "S" + strangers;
                        log.Add(k + " " + phase + ": " + name + " joins");
                        join(name, rng.Next(2));
                    }
                    else if (what == 4 && guests.Count > 0)
                    {
                        var g = guests[rng.Next(guests.Count)];
                        g.Colour = 1 - g.Colour;
                        log.Add(k + " " + phase + ": " + g.Name + " changes team");
                        setPlayers(g);
                    }
                    else if (what == 5 && guests.Count > 0)
                    {
                        var g = guests[rng.Next(guests.Count)];
                        log.Add(k + " " + phase + ": host removes " + g.Name);
                        host.S.Kick(g.S.MyPeer);
                        g.Gone = true; g.Name = null; // (not coming back)
                    }
                }

                // the same patient check as the desync hunt, between PCs on the host's seating
                var playing = pcs.FindAll(p => !p.Gone && !stuck(p) && p.S.Current == NetSession.Stage.Playing && p.S.Match != null && p.S.Layout == host.S.Layout);
                var upTo = int.MaxValue;
                foreach (var p in playing) upTo = System.Math.Min(upTo, p.S.Match.Confirmed - 1);
                var at = pendingAt >= 0 ? pendingAt : upTo - upTo % 30;
                if (at > lastCompared)
                {
                    var a = host.S.Match.SavedAt(at);
                    if (a != null)
                    {
                        var ok = true;
                        foreach (var p in playing)
                        {
                            if (p == host) continue;
                            var b = p.S.Match.SavedAt(at);
                            if (b == null || b.Players.Length != a.Players.Length) { ok = false; break; }
                            if (a.Checksum() != b.Checksum())
                            {
                                if (pendingAt != at) { pendingAt = at; pendingSince = k; pendingInfo = FirstSplit(host.S, p.S, at); }
                                else if (k - pendingSince > 150)
                                {
                                    lasting++;
                                    log.Add(k + ": " + p.Name + " differs from the host at " + at + ":\n" + Diff(a, b) + "\n" + pendingInfo);
                                    pendingAt = -1; lastCompared = at;
                                }
                                ok = false;
                                break;
                            }
                        }
                        if (ok) { lastCompared = at; pendingAt = -1; }
                    }
                    else if (pendingAt >= 0) pendingAt = -1;
                }
            }

            // the end: everyone still here settles on the host's game
            var here = pcs.FindAll(p => !p.Gone);
            for (var k = 0; k < 120 * 10; k++) { play(); if (here.TrueForAll(p => p.S.Current == NetSession.Stage.Playing && p.S.Layout == host.S.Layout)) break; }
            frozenFor.Clear();
            var end = host.S.Match.Tick - 20;
            for (var k = 0; k < 2400; k++)
            {
                if (here.TrueForAll(p => p.S.Match != null && p.S.Match.Confirmed >= end)) break;
                play();
            }
            for (var k = 0; k <= Rollback.RewindEvery + 1; k++) play();
            var report = "events:\n  " + string.Join("\n  ", log.ToArray());
            Debug.Log("Churn seed " + seed + ": lasting differences " + lasting + ", resyncs " + string.Join(", ", here.ConvertAll(p => p.Name + " " + p.S.Resynced).ToArray()) + ", tick " + host.S.Match.Tick + "\n" + report);
            // where the PCs' finished games first parted, and what each fed the game there
            var split = "";
            Dictionary<int, KeyValuePair<ulong, string>> hh;
            if (history.TryGetValue(host.S, out hh))
                foreach (var kv in history)
                {
                    if (kv.Key == host.S) continue;
                    var ticks = new List<int>(kv.Value.Keys);
                    ticks.Sort();
                    var shown = 0;
                    var wasSame = true;
                    foreach (var t in ticks)
                    {
                        KeyValuePair<ulong, string> mine;
                        if (!hh.TryGetValue(t, out mine)) { wasSame = true; continue; }
                        var same = mine.Key == kv.Value[t].Key;
                        var parts = !same && wasSame;
                        wasSame = same;
                        if (!parts || shown >= 8) continue;
                        shown++;
                        var nm = pcs.Find(q => q.S == kv.Key);
                        split += "\n" + (nm != null ? (nm.Name ?? "") + "#" + nm.Who : "?") + " parts from the host at " + t + ":";
                        for (var t2 = t - 3; t2 <= t + 1; t2++)
                        {
                            KeyValuePair<ulong, string> x1, x2;
                            if (hh.TryGetValue(t2, out x1)) split += "\n  host " + t2 + " " + x1.Key.ToString("x") + x1.Value;
                            if (kv.Value.TryGetValue(t2, out x2)) split += "\n  them " + t2 + " " + x2.Key.ToString("x") + x2.Value;
                        }
                    }
                }
            Debug.Log("Churn seed " + seed + " splits:" + split);
            for (var k = 0; k < 240 && !here.TrueForAll(p => p.S.Match.SavedAt(end) != null); k++) play(); // (a replay waiting to run hides the ticks after it)
            var hs = host.S.Match.SavedAt(end);
            foreach (var p in here)
            {
                Assert.AreEqual(NetSession.Stage.Playing, p.S.Current, p.Name + " still in the match (" + p.S.Problem + ")\n" + report);
                Assert.AreEqual(host.S.Layout, p.S.Layout, p.Name + " on the host's seating\n" + report);
                Assert.AreEqual(-1, p.S.DesyncTick, p.Name + ": " + p.S.Problem + "\n" + report);
                if (p == host) continue;
                var ps = p.S.Match.SavedAt(end);
                Assert.IsNotNull(ps, p.Name + " has the end tick " + end + " (its tick " + p.S.Match.Tick + ", confirmed " + p.S.Match.Confirmed + ", behind " + p.S.Behind + ")\n" + report);
                Assert.AreEqual(hs.Checksum(), ps.Checksum(), p.Name + " ends on the host's game:\n" + Diff(hs, ps) + "\n" + report);
                // their seat is theirs (same name), on the host and on their own PC
                var seat = p.S.PlayerOf(0);
                if (seat >= 0)
                {
                    Assert.AreEqual(p.Name, host.S.Seats[seat].Name, p.Name + "'s seat on the host\n" + report);
                    Assert.IsFalse(host.S.Seats[seat].Away, p.Name + " not away\n" + report);
                }
            }
            Assert.AreEqual(0, lasting, "differences that lasted\n" + split + "\n" + report);
            // nobody needed the host's game handed to them to put a split right
            foreach (var p in pcs) Assert.AreEqual(0, p.S.Resynced, "PC #" + p.Who + " (" + p.Name + ") was resynced\n" + split + "\n" + report);
            // everyone who came back is on their old seat: one seat a person, none of theirs left waiting
            foreach (var p in here)
            {
                if (p == host) continue;
                var mine = host.S.Seats.FindAll(x => !x.Bot && x.Name == p.Name);
                Assert.AreEqual(1, mine.Count, p.Name + " has exactly one seat (" + mine.Count + ")\n" + report);
            }
        }

        /// <summary>The first tick (in what's still kept) where two PCs' games differ, and what each fed every player on the tick before.</summary>
        private static string FirstSplit(NetSession h, NetSession o, int at)
        {
            var first = -1;
            for (var t = at; t > at - Rollback.Ring + 2; t--)
            {
                var a = h.Match.SavedAt(t); var b = o.Match.SavedAt(t);
                if (a == null || b == null) break;
                if (a.Checksum() != b.Checksum()) first = t; else break;
            }
            if (first < 0) return "(first split not kept)";
            var t0 = first - 1;
            var sb = new System.Text.StringBuilder("first split at " + first + " (host tick " + h.Match.Tick + " confirmed " + h.Match.Confirmed + ", other tick " + o.Match.Tick + " confirmed " + o.Match.Confirmed + ", layouts " + h.Layout + "/" + o.Layout + ")\n");
            for (var p = 0; p < h.Match.Players; p++)
            {
                PlayerInput ia, ib, ra, rb;
                var ua = h.Match.UsedAt(p, t0, out ia); var ub = o.Match.UsedAt(p, t0, out ib);
                var ha = h.Match.TryGetInput(p, t0, out ra); var hb = o.Match.TryGetInput(p, t0, out rb);
                sb.Append("  p" + p + " " + (p < h.Seats.Count ? h.Seats[p].Name + (h.Seats[p].Bot ? "(bot)" : "") + (h.Seats[p].Away ? "(away)" : "") : "?") +
                          ": used " + (ua ? Str(ia) : "-") + " / " + (ub ? Str(ib) : "-") +
                          (ia.Equals(ib) ? "" : "  <-- DIFFERENT") +
                          " | have " + (ha ? Str(ra) : "-") + " / " + (hb ? Str(rb) : "-") +
                          " | away " + Span(h.Match, p) + " / " + Span(o.Match, p) +
                          " | lagged " + h.Match.LaggedAt(p, t0) + "/" + o.Match.LaggedAt(p, t0) +
                          " past [" + string.Join(",", System.Array.ConvertAll(h.Match.PastLag(p), x => x.ToString())) + "] / [" + string.Join(",", System.Array.ConvertAll(o.Match.PastLag(p), x => x.ToString())) + "]" +
                          " known " + h.Match.KnownUpTo(p) + "/" + o.Match.KnownUpTo(p) + "\n");
            }
            return sb.ToString();
        }

        /// <summary>
        /// Seats go by Steam account: someone whose PC dropped comes back before their old connection timed out and
        /// gets their own seat (the old connection is let go, no second seat); a stranger joining while a seat waits
        /// gets a new seat of their own, never the waiting one; the person it belongs to gets it back, renamed or not.
        /// </summary>
        [Test, Timeout(300000)]
        public void ComingBackGetsYourOwnSeatAndNobodyElses()
        {
            var map = Rink("hockey-rink.json");
            var cards = Cards();
            System.Func<Simulation> make = () => new Simulation(map, new Tuning { GoalsToWin = 0, TimeLimit = Fix.FromInt(60 * 60) }, cards);
            var net = new FakeNetwork(5) { Latency = 0.04, Jitter = 0.02, Loss = 0.03 };
            const double dt = 1.0 / 120.0;
            var now = 0.0;
            var all = new List<NetSession>();
            var frozen = new List<NetSession>();
            var netLog = new List<string>();
            System.Func<NetSession, string, ulong, int, NetSession> person = (s, name, account, colour) =>
            {
                s.SetLocalPlayers(new[] { new KeyValuePair<string, int>(name, NetSession.Look(colour, 1, true)) });
                s.SetLocalStyles(new[] { 0, 0 }, new[] { account });
                s.Log = line => netLog.Add(name + "#" + all.IndexOf(s) + " at " + now.ToString("F2") + ": " + line);
                all.Add(s);
                return s;
            };
            var host = person(NetSession.Host(net.Add(), make, 3u), "H", 11, 0);
            var a = person(NetSession.Join(net.Add(), make, 3u), "A", 22, 1);
            var b = person(NetSession.Join(net.Add(), make, 3u), "B", 33, 0);
            System.Action tick = () => { now += dt; net.Advance(dt); foreach (var s in all) if (!frozen.Contains(s)) s.Update(now); };
            System.Action play = () =>
            {
                tick();
                for (var i = 0; i < all.Count; i++)
                    if (!frozen.Contains(all[i]) && all[i].Current == NetSession.Stage.Playing && all[i].Match != null)
                        all[i].Step(new[] { Person(70 + i, all[i].Match.LocalInputTick) });
            };
            for (var k = 0; k < 900 && !(a.Seats.Count == 3 && b.Seats.Count == 3); k++) tick();
            host.StartMatch(9u);
            for (var k = 0; k < 900 && all.Exists(s => s.Current != NetSession.Stage.Playing); k++) tick();
            for (var k = 0; k < 3 * 120; k++) play();
            var seatA = host.Seats.FindIndex(x => x.Name == "A");
            var seatB = host.Seats.FindIndex(x => x.Name == "B");

            // A's PC drops without a word and is back 2 s later (the old connection hasn't timed out yet)
            frozen.Add(a);
            for (var k = 0; k < 2 * 120; k++) play();
            var a2 = person(NetSession.Join(net.Add(), make, 3u), "A", 22, 1);
            for (var k = 0; k < 6 * 120 && a2.Current != NetSession.Stage.Playing; k++) play();
            for (var k = 0; k < 3 * 120; k++) play();
            Assert.AreEqual(NetSession.Stage.Playing, a2.Current, "A is back in");
            Assert.AreEqual(seatA, a2.PlayerOf(0), "on their own seat");
            Assert.AreEqual(1, host.Seats.FindAll(x => !x.Bot && x.Name == "A").Count, "one seat for A, not two");
            Assert.IsFalse(host.Seats[seatA].Away);

            // B quits; a stranger joins while B's seat waits: they get a seat of their own
            b.Dispose(); all.Remove(b);
            for (var k = 0; k < 2 * 120; k++) play();
            Assert.IsTrue(host.Seats[seatB].Away, "B's seat waits");
            var stranger = person(NetSession.Join(net.Add(), make, 3u), "B", 44, 0); // (even with B's name)
            for (var k = 0; k < 8 * 120 && stranger.Current != NetSession.Stage.Playing; k++) play();
            for (var k = 0; k < 3 * 120; k++) play();
            Assert.AreEqual(NetSession.Stage.Playing, stranger.Current, "the stranger is playing");
            Assert.AreNotEqual(seatB, stranger.PlayerOf(0), "not on B's seat");
            Assert.IsTrue(host.Seats[seatB].Away, "B's seat still waits for B");

            // B comes back, renamed: their seat by their account
            var b2 = person(NetSession.Join(net.Add(), make, 3u), "Bee", 33, 0);
            for (var k = 0; k < 8 * 120 && b2.Current != NetSession.Stage.Playing; k++) play();
            for (var k = 0; k < 3 * 120; k++) play();
            Assert.AreEqual(seatB, b2.PlayerOf(0), "B has their own seat back");
            Assert.AreEqual("Bee", host.Seats[seatB].Name);

            // and everyone on one game
            all.RemoveAll(s => frozen.Contains(s));
            var settle = host.Match.Tick;
            for (var k = 0; k < 3000 && !all.TrueForAll(s => s.Match.Confirmed >= settle); k++) play();
            for (var k = 0; k <= Rollback.RewindEvery + 1; k++) play();
            var h = host.Match.SavedAt(settle).Checksum();
            foreach (var s in all) { Assert.AreEqual(host.Layout, s.Layout); Assert.AreEqual(h, s.Match.SavedAt(settle).Checksum(), "the same game"); Assert.AreEqual(-1, s.DesyncTick, s.Problem); Assert.AreEqual(0, s.Resynced, "resynced: " + string.Join(" | ", netLog.ToArray())); }
        }

        /// <summary>
        /// The host leaves mid-match (quitting, or its PC just gone: timed out): the match goes on with the next PC
        /// hosting, everyone else handed its game and on their own seats, the old host's seat played by the bot; and the
        /// old host can come back (as a guest) to their own seat.
        /// </summary>
        [TestCase(true), TestCase(false)]
        [Timeout(300000)]
        public void TheMatchGoesOnWhenTheHostLeaves(bool quits)
        {
            var map = Rink("hockey-rink.json");
            var cards = Cards();
            System.Func<Simulation> make = () => new Simulation(map, new Tuning { ChaosPerMille = 400, PickTime = Fix.FromInt(4), GoalsToWin = 0, TimeLimit = Fix.FromInt(60 * 60) }, cards);
            var net = new FakeNetwork(quits ? 61 : 67) { Latency = 0.04, Jitter = 0.02, Loss = 0.03 };
            const double dt = 1.0 / 120.0;
            var now = 0.0;
            var all = new List<NetSession>();
            var frozen = new List<NetSession>();
            var netLog = new List<string>();
            // the new host's node, made by whichever PC asks first (the new host itself, or a PC joining it)
            var hosts = new Dictionary<ulong, FakeTransport>();
            System.Func<ulong, bool, ITransport> migrate = (account, me) =>
            {
                FakeTransport t;
                if (!hosts.TryGetValue(account, out t)) { t = net.Add(-1); hosts[account] = t; }
                return me ? t : net.Add(t.Node);
            };
            System.Func<NetSession, string, int, NetSession> person = (s, name, colour) =>
            {
                s.SetLocalPlayers(new[] { new KeyValuePair<string, int>(name, NetSession.Look(colour, 1, true)) });
                s.SetLocalStyles(new[] { 0, 0 }, new[] { AccountOf(name) });
                s.Migrate = migrate;
                s.Log = line => netLog.Add(name + " at " + now.ToString("F2") + ": " + line);
                all.Add(s);
                return s;
            };
            var host = person(NetSession.Host(net.Add(), make, 3u), "H", 0);
            var a = person(NetSession.Join(net.Add(), make, 3u), "A", 1);
            var b = person(NetSession.Join(net.Add(), make, 3u), "B", 0);
            host.Bots = 1;
            System.Action tick = () => { now += dt; net.Advance(dt); foreach (var s in all) if (!frozen.Contains(s)) s.Update(now); };
            System.Action play = () =>
            {
                tick();
                for (var i = 0; i < all.Count; i++)
                    if (!frozen.Contains(all[i]) && all[i].Current == NetSession.Stage.Playing && all[i].Match != null)
                        all[i].Step(new[] { Person(90 + i, all[i].Match.LocalInputTick) });
            };
            for (var k = 0; k < 900 && !(a.Seats.Count == 4 && b.Seats.Count == 4); k++) tick();
            host.StartMatch(21u);
            for (var k = 0; k < 900 && all.Exists(s => s.Current != NetSession.Stage.Playing); k++) tick();
            for (var k = 0; k < 6 * 120; k++) play();
            var seatH = host.Seats.FindIndex(x => x.Name == "H");
            var seatB = host.Seats.FindIndex(x => x.Name == "B");
            var score = host.Match.State.Score[0] + host.Match.State.Score[1];

            // the host goes
            if (quits) { host.Dispose(); all.Remove(host); }
            else frozen.Add(host);
            for (var k = 0; k < 14 * 120; k++) play();
            var report = string.Join("\n", netLog.ToArray());
            Assert.IsTrue(a.IsHost, "A hosts now (the lowest number)\n" + report);
            Assert.AreEqual(NetSession.Stage.Playing, a.Current, a.Problem + "\n" + report);
            Assert.AreEqual(NetSession.Stage.Playing, b.Current, b.Problem + "\n" + report);
            Assert.IsFalse(b.Migrating, "B was handed the game\n" + report);
            Assert.AreEqual(seatB, b.PlayerOf(0), "B on their own seat\n" + report);
            Assert.IsTrue(a.Seats[seatH].Away, "the old host's seat: the bot plays it");
            Assert.GreaterOrEqual(a.Match.State.Score[0] + a.Match.State.Score[1], score, "the same match (the score kept)");

            // the old host comes back, as a guest, to their own seat
            all.RemoveAll(s => frozen.Contains(s));
            var h2 = person(NetSession.Join(net.Add(hosts[AccountOf("A")].Node), make, 3u), "H", 0);
            for (var k = 0; k < 8 * 120 && h2.Current != NetSession.Stage.Playing; k++) play();
            for (var k = 0; k < 3 * 120; k++) play();
            report = string.Join("\n", netLog.ToArray());
            Assert.AreEqual(seatH, h2.PlayerOf(0), "the old host on their own seat\n" + report);
            Assert.IsFalse(a.Seats[seatH].Away);

            // and everyone on one game
            var settle = a.Match.Tick;
            for (var k = 0; k < 3000 && !all.TrueForAll(s => s.Match.Confirmed >= settle); k++) play();
            for (var k = 0; k <= Rollback.RewindEvery + 1; k++) play();
            var hs = a.Match.SavedAt(settle).Checksum();
            foreach (var s in all)
            {
                Assert.AreEqual(a.Layout, s.Layout);
                Assert.AreEqual(hs, s.Match.SavedAt(settle).Checksum(), "the same game\n" + report);
                Assert.AreEqual(-1, s.DesyncTick, s.Problem + "\n" + report);
                Assert.AreEqual(0, s.Resynced, report);
            }
        }

        private static ulong AccountOf(string name) { ulong h = 76561190000000000UL; foreach (var c in name) h = h * 31 + c; return h; }

        private static string Str(PlayerInput i) { return i.MoveX + "," + i.MoveY + "," + i.Buttons + "," + i.Pick; }
        private static string Span(Rollback r, int p) { return (r.AwayFrom(p) == int.MaxValue ? "-" : r.AwayFrom(p).ToString()) + ".." + (r.AwayUntil(p) == int.MaxValue ? "-" : r.AwayUntil(p).ToString()) + (r.CoastOf(p) ? "c" : ""); }

        private static string Diff(GameState a, GameState b)
        {
            var lines = new List<string>();
            Walk("state", typeof(GameState), a, b, lines, 0);
            return string.Join("\n", lines.ToArray());
        }

        private static void Walk(string path, System.Type t, object a, object b, List<string> lines, int depth)
        {
            if (lines.Count >= 30 || depth > 8) return;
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
