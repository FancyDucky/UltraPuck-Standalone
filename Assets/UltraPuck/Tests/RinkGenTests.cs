using System.IO;
using NUnit.Framework;
using UnityEngine;
using UltraPuck.Core;

namespace UltraPuck.Tests
{
    /// <summary>Random rinks (<see cref="RinkGen"/>): the same seed makes the same rink, and every one can be played on.</summary>
    public class RinkGenTests
    {
        [Test]
        public void TheSameSeedMakesTheSameRink()
        {
            foreach (var seed in new[] { 1, 42, 48213, 999999 })
            {
                Assert.AreEqual(RinkGen.Json(seed), RinkGen.Json(seed), "seed " + seed);
                var m = RinkGen.Make(seed);
                Assert.AreEqual(seed, m.Seed);
                Assert.AreEqual("Random Rink " + seed, m.Name);
            }
            Assert.AreNotEqual(RinkGen.Json(1), RinkGen.Json(2), "different seeds, different rinks");
        }

        [Test]
        public void EveryRinkIsPlayable()
        {
            // a few hundred seeds: each makes a rink with two nets on opposite ends, mirrored, whose face-off spots
            // and puck spot are on the ice; and a match on it runs (players skate, the puck slides) without anyone
            // ending up outside the rink
            var shapes = new System.Collections.Generic.HashSet<string>();
            int free = 0, set = 0;
            for (var seed = 1; seed <= 300; seed++)
            {
                var m = RinkGen.Make(seed * 3331 % RinkGen.MaxSeed + 1);
                Assert.AreEqual(2, m.Goals.Count);
                Assert.AreEqual(8, m.Spawns.Count);
                Assert.IsTrue(m.Inside(m.PuckSpot), "the puck's spot is on the ice");
                foreach (var sp in m.Spawns) Assert.IsTrue(m.Inside(sp.Pos), "a face-off spot is on the ice");
                Assert.AreEqual(-m.Goals[0].Min.X.ToDouble(), m.Goals[1].Max.X.ToDouble(), 0.001, "the nets mirror each other");
                shapes.Add(m.WallLines.Count + ":" + m.WallLines[0].Length);
                // a net standing out on the ice has boards well behind it; one set into the boards doesn't
                if (m.BoundsMax.X.ToDouble() - m.Goals[1].Max.X.ToDouble() > 3) free++; else set++;
                if (seed % 25 != 0) continue;
                var sim = new Simulation(m, Tuning.ForFreePlay());
                var s = sim.NewGame(new[] { 0, 1, 0, 1 }, (uint)seed);
                for (var t = 0; t < 600; t++) sim.Step(s, new PlayerInput[4]);
                foreach (var p in s.Players) Assert.IsTrue(m.Inside(p.Pos), "bots stay on the ice (seed " + seed + ")");
            }
            Assert.Greater(shapes.Count, 20, "plenty of different rinks");
            Assert.Greater(free, 120, "most rinks have free-standing nets");
            Assert.Greater(set, 40, "some have nets set into the boards");
        }

        [Test]
        public void PinwheelsAndTwoBowls()
        {
            // a sixth of seeds make a Pinwheel (turned half round, not mirrored) and a sixth Two bowls (mirrored, round)
            int pin = 0, bowls = 0, classic = 0;
            for (var seed = 1; seed <= 600; seed++)
            {
                var kind = RinkGen.KindOf(seed);
                if (kind == RinkGen.Classic) { classic++; continue; }
                var m = RinkGen.Make(seed);
                var pts = new System.Collections.Generic.List<FixVec2>();
                foreach (var w in m.WallLines) pts.AddRange(w);
                foreach (var sp in m.Spinners) foreach (var w in sp.Lines) pts.AddRange(w); // (a Pinwheel's blades, where they start)
                System.Func<double, double, bool> has = (x, y) =>
                {
                    foreach (var q in pts) if (System.Math.Abs(q.X.ToDouble() - x) < 0.01 && System.Math.Abs(q.Y.ToDouble() - y) < 0.01) return true;
                    return false;
                };
                var turned = true; var mirrored = true;
                foreach (var q in pts)
                {
                    if (!has(-q.X.ToDouble(), -q.Y.ToDouble())) turned = false;
                    if (!has(q.X.ToDouble(), -q.Y.ToDouble())) mirrored = false;
                }
                Assert.IsTrue(turned, "every wall has its twin half way round (seed " + seed + ")");
                if (kind == RinkGen.Pinwheel) { pin++; Assert.IsFalse(mirrored, "a pinwheel isn't mirrored (seed " + seed + ")"); }
                else { bowls++; Assert.IsTrue(mirrored, "two bowls are mirrored (seed " + seed + ")"); Assert.Greater(m.WallLines[0].Length, 40, "round bowls (seed " + seed + ")"); }
            }
            Assert.Greater(pin, 70); Assert.Greater(bowls, 70); Assert.Greater(classic, 300);
        }

        [Test]
        public void PinwheelBladesSpin()
        {
            // the integer sine table the blades turn by: close to the real thing, and exactly opposite half a turn on
            for (var a = 0; a < 65536; a += 97)
            {
                Assert.AreEqual(-Simulation.SinTurn(a).Raw, Simulation.SinTurn(a + 0x8000).Raw, "half a turn on: " + a);
                Assert.AreEqual(System.Math.Sin(a * 2 * System.Math.PI / 65536), Simulation.SinTurn(a).ToDouble(), 0.0003, "sin " + a);
            }
            Assert.AreEqual(Fix.One, Simulation.SinTurn(0x4000));
            Assert.AreEqual(Fix.One, Simulation.CosTurn(0));

            // every Pinwheel has one spinner round centre ice, its blades in half-turned pairs; no other kind has one
            var pinSeed = -1;
            for (var seed = 1; seed <= 300; seed++)
            {
                var m = RinkGen.Make(seed);
                if (RinkGen.KindOf(seed) != RinkGen.Pinwheel) { Assert.AreEqual(0, m.Spinners.Count, "seed " + seed); continue; }
                if (pinSeed < 0) pinSeed = seed;
                Assert.AreEqual(1, m.Spinners.Count, "seed " + seed);
                var sp = m.Spinners[0];
                Assert.AreEqual(FixVec2.Zero, sp.Centre);
                var speed = System.Math.Abs(sp.Speed.ToDouble());
                Assert.IsTrue(speed >= 25 && speed <= 50, "a steady, fairly slow turn (seed " + seed + ")");
                var pts = new System.Collections.Generic.List<FixVec2>();
                foreach (var l in sp.Lines) pts.AddRange(l);
                foreach (var q in pts)
                    Assert.IsTrue(pts.Exists(o => System.Math.Abs(o.X.ToDouble() + q.X.ToDouble()) < 0.01 && System.Math.Abs(o.Y.ToDouble() + q.Y.ToDouble()) < 0.01),
                        "each blade has a twin half way round (seed " + seed + ")");
                foreach (var f in m.Spawns) Assert.Greater((f.Pos - sp.Centre).Length.ToDouble(), sp.Reach.ToDouble() + 1, "face-off spots clear of the blades (seed " + seed + ")");
            }
            Assert.Greater(pinSeed, 0);

            // a still puck in the blades' way gets swatted, the same way on two PCs
            var map = RinkGen.Make(pinSeed);
            var blade = map.Spinners[0].Lines[0];
            var mid = ((blade[0] - map.Spinners[0].Centre).Length + (blade[blade.Length - 1] - map.Spinners[0].Centre).Length) / 2;
            var ends = new FixVec2[2];
            for (var k = 0; k < 2; k++)
            {
                var sim = new Simulation(map, new Tuning { CardsAfterGoals = false });
                var s = sim.NewGame(new[] { 0, 1 }, 5u);
                s.Phase = Phase.Play; s.PhaseTime = Fix.Zero;
                s.Carrier = -1;
                var start = new FixVec2(Fix.Zero, mid);
                s.PuckPos = start; s.PuckVel = FixVec2.Zero;
                var moved = 0.0;
                for (var t = 0; t < 960 && s.Phase == Phase.Play; t++)
                {
                    sim.Step(s, new PlayerInput[2]);
                    moved = System.Math.Max(moved, (s.PuckPos - start).Length.ToDouble());
                }
                Assert.Greater(moved, 1.0, "the blades knock the puck along");
                ends[k] = s.PuckPos;
            }
            Assert.AreEqual(ends[0], ends[1], "both PCs agree where it went");
        }

        [Test]
        public void ANewRandomRinkEveryGoal()
        {
            // two PCs playing the same match: after a goal both move to the same new random rink, and the face-off
            // puts everyone on its ice
            var map = MapDef.FromJson(File.ReadAllText(Path.Combine(Application.streamingAssetsPath, "Maps", "test-rink.json")));
            GameState[] states = new GameState[2];
            Simulation[] sims = new Simulation[2];
            for (var k = 0; k < 2; k++)
            {
                var sim = new Simulation(map, new Tuning { RinkEveryGoal = true, CardsAfterGoals = false });
                var s = sim.NewGame(new[] { 0, 1 }, 777u);
                for (var t = 0; t < 400 && s.Phase != Phase.Play; t++) sim.Step(s, new PlayerInput[2]);
                Assert.AreEqual(Phase.Play, s.Phase);
                Assert.AreEqual(0, s.MapNow, "the match starts on its own rink");
                // the puck slides into the right net
                s.Carrier = -1;
                s.PuckPos = new FixVec2(Fix.FromInt(20), Fix.Zero);
                s.PuckVel = new FixVec2(Fix.FromInt(30), Fix.Zero);
                for (var t = 0; t < 60 && s.Phase == Phase.Play; t++) sim.Step(s, new PlayerInput[2]);
                Assert.AreEqual(Phase.Scored, s.Phase, "a goal");
                for (var t = 0; t < 2000 && s.Phase == Phase.Scored; t++) sim.Step(s, new PlayerInput[2]);
                states[k] = s; sims[k] = sim;
            }
            Assert.Less(states[0].MapNow, 0, "on a random rink now");
            Assert.AreEqual(states[0].MapNow, states[1].MapNow, "both PCs rolled the same rink");
            var rink = sims[0].RinkOf(states[0]);
            Assert.AreEqual(-states[0].MapNow, rink.Seed);
            Assert.AreEqual(rink, sims[0].Map, "the simulation plays on it");
            foreach (var p in states[0].Players) Assert.IsTrue(rink.Inside(p.Pos), "face-off spots on the new ice");
            Assert.IsTrue(rink.Inside(states[0].PuckPos), "the puck on the new ice");
            Assert.AreEqual(states[0].Checksum(), states[1].Checksum(), "the two PCs agree");
        }

        [Test]
        public void AMapFileCanNameASeed()
        {
            var m = MapDef.FromJson("// a favourite\n{ \"seed\": 48213, \"name\": \"Pinball\" }");
            Assert.AreEqual(48213, m.Seed);
            Assert.AreEqual("Pinball", m.Name);
            Assert.AreEqual(RinkGen.Make(48213).WallLines[0].Length, m.WallLines[0].Length);
        }
    }
}
