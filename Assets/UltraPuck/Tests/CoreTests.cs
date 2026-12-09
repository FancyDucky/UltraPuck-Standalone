using System.IO;
using NUnit.Framework;
using UltraPuck.Core;
using UnityEngine;

namespace UltraPuck.Tests
{
    public class CoreTests
    {
        private static MapDef LoadRink()
        {
            return MapDef.FromJson(File.ReadAllText(Path.Combine(Application.streamingAssetsPath, "Maps", "test-rink.json")));
        }

        /// <summary>Random but repeatable controls for <paramref name="players"/> players at <paramref name="tick"/>.</summary>
        private static PlayerInput[] Inputs(int seed, int tick, int players)
        {
            var r = new System.Random(seed * 100003 + tick / 6); // hold each input for a few ticks, like a person
            var a = new PlayerInput[players];
            for (var i = 0; i < players; i++)
                a[i] = new PlayerInput
                {
                    MoveX = (sbyte)r.Next(-127, 128), MoveY = (sbyte)r.Next(-127, 128),
                    AimX = r.Next(3) == 0 ? (sbyte)r.Next(-127, 128) : (sbyte)0, AimY = (sbyte)r.Next(-127, 128),
                    Buttons = (byte)r.Next(0, 8),
                };
            return a;
        }

        private static void PlayNow(GameState s) { s.Phase = Phase.Play; s.PhaseTime = Fix.Zero; }

        [Test]
        public void MapLoads()
        {
            var m = LoadRink();
            Assert.AreEqual("Test Rink", m.Name);
            Assert.Greater(m.Segments.Count, 10);
            Assert.AreEqual(2, m.Goals.Count);
        }

        [Test]
        public void FixedPointMaths()
        {
            Assert.AreEqual(Fix.FromInt(3), Fix.Sqrt(Fix.FromInt(9)));
            Assert.AreEqual(Fix.Ratio(3, 2), Fix.Parse("1.5"));
            Assert.AreEqual(Fix.FromInt(-6), Fix.FromInt(2) * Fix.FromInt(-3));
            Assert.AreEqual(Fix.Ratio(1, 4), Fix.One / Fix.FromInt(4));
            var n = new FixVec2(Fix.FromInt(3), Fix.FromInt(4)).Normalized;
            Assert.AreEqual(0.6, n.X.ToDouble(), 1e-4);
        }

        /// <summary>Two separate runs with the same inputs must agree on every tick (what online play needs).</summary>
        [Test]
        public void SameInputsSameResult()
        {
            var map = LoadRink();
            var teams = new[] { 0, 1, 0, 1 };
            Simulation a = new Simulation(map), b = new Simulation(LoadRink());
            GameState sa = a.NewGame(teams), sb = b.NewGame(teams);
            var played = 0;
            for (var t = 0; t < 6000; t++)
            {
                var input = Inputs(7, t, teams.Length);
                a.Step(sa, input);
                b.Step(sb, input);
                if (sa.Phase == Phase.Play) played++;
                Assert.AreEqual(sa.Checksum(), sb.Checksum(), "drifted apart at tick " + t);
            }
            Assert.Greater(played, 1000, "the game actually ran");
        }

        /// <summary>Save, play on, go back to the save and replay: the result must be identical (rollback).</summary>
        [Test]
        public void RollbackReplaysExactly()
        {
            var sim = new Simulation(LoadRink());
            var teams = new[] { 0, 1, 1 };
            var s = sim.NewGame(teams);
            for (var t = 0; t < 150; t++) sim.Step(s, Inputs(3, t, 3));
            var saved = s.Clone();
            for (var t = 150; t < 400; t++) sim.Step(s, Inputs(3, t, 3));
            var expected = s.Checksum();

            // a different future first, to prove the save wasn't touched
            var other = saved.Clone();
            for (var t = 150; t < 400; t++) sim.Step(other, Inputs(99, t, 3));
            Assert.AreNotEqual(expected, other.Checksum());

            var replay = saved.Clone();
            for (var t = 150; t < 400; t++) sim.Step(replay, Inputs(3, t, 3));
            Assert.AreEqual(expected, replay.Checksum());
        }

        [Test]
        public void PuckInEachGoalScoresForTheOtherTeam()
        {
            var sim = new Simulation(LoadRink());
            for (var goalTeam = 0; goalTeam < 2; goalTeam++)
            {
                var s = sim.NewGame(new[] { 0, 1 });
                PlayNow(s);
                OutOfTheWay(s);
                var dir = goalTeam == 1 ? 1 : -1; // team 1 defends the right goal
                s.PuckPos = new FixVec2(Fix.FromInt(13 * dir), Fix.Zero);
                s.PuckVel = new FixVec2(Fix.FromInt(20 * dir), Fix.Zero);
                for (var t = 0; t < 240 && s.Phase == Phase.Play; t++) sim.Step(s, null);
                Assert.AreEqual(Phase.Scored, s.Phase, "goal " + goalTeam);
                Assert.AreEqual(1, s.Score[1 - goalTeam], "goal " + goalTeam);
                Assert.AreEqual(0, s.Score[goalTeam], "goal " + goalTeam);

                for (var t = 0; t < 600 && s.Phase == Phase.Scored; t++) sim.Step(s, null);
                Assert.AreEqual(Phase.Countdown, s.Phase);
                Assert.AreEqual(sim.Map.PuckSpot, s.PuckPos);
                Assert.AreEqual(-1, s.Carrier);
            }
        }

        /// <summary>Players stand in front of their nets at a face-off: move them off the puck's way to the net.</summary>
        private static void OutOfTheWay(GameState s)
        {
            for (var i = 0; i < s.Players.Length; i++)
                s.Players[i].Pos = new FixVec2(Fix.FromInt(-6 + 3 * i), Fix.FromInt(i % 2 == 0 ? 8 : -8));
        }

        [Test]
        public void FirstToFiveWins()
        {
            var sim = new Simulation(LoadRink());
            var s = sim.NewGame(new[] { 0, 1 });
            s.Score[0] = 4;
            PlayNow(s);
            OutOfTheWay(s);
            s.PuckPos = new FixVec2(Fix.FromInt(13), Fix.Zero);
            s.PuckVel = new FixVec2(Fix.FromInt(20), Fix.Zero);
            for (var t = 0; t < 900 && s.Phase != Phase.GameOver; t++) sim.Step(s, null);
            Assert.AreEqual(Phase.GameOver, s.Phase);
            Assert.AreEqual(0, s.LastScorer);
        }

        /// <summary>Free play: a goal counts, but there's no winner and only the puck goes back to its spot.</summary>
        [Test]
        public void FreePlayGoalsNeverEndTheGame()
        {
            var sim = new Simulation(LoadRink(), Tuning.ForFreePlay());
            var s = sim.NewGame(new[] { 0 });
            sim.Step(s, null); // no countdown in free play
            Assert.AreEqual(Phase.Play, s.Phase);
            s.Score[0] = 99;
            var spot = new FixVec2(Fix.FromInt(-5), Fix.FromInt(3));
            s.Players[0].Pos = spot;
            s.PuckPos = new FixVec2(Fix.FromInt(13), Fix.Zero);
            s.PuckVel = new FixVec2(Fix.FromInt(20), Fix.Zero);
            for (var t = 0; t < 240 && s.Phase == Phase.Play; t++) sim.Step(s, null);
            Assert.AreEqual(Phase.Scored, s.Phase);
            Assert.AreEqual(100, s.Score[0]);
            for (var t = 0; t < 600 && s.Phase == Phase.Scored; t++) sim.Step(s, null);
            Assert.AreEqual(Phase.Play, s.Phase);
            Assert.AreEqual(sim.Map.PuckSpot, s.PuckPos);
            Assert.AreEqual(spot, s.Players[0].Pos, "players stay where they are");
        }

        [Test]
        public void FreePlayCallsThePuckBack()
        {
            var sim = new Simulation(LoadRink(), Tuning.ForFreePlay());
            var s = sim.NewGame(new[] { 0 });
            sim.Step(s, null);
            s.PuckPos = new FixVec2(Fix.FromInt(10), Fix.FromInt(5));
            s.PuckVel = new FixVec2(Fix.FromInt(3), Fix.Zero);
            sim.Step(s, new[] { new PlayerInput { Buttons = PlayerInput.ResetPuck } });
            Assert.AreEqual(sim.Map.PuckSpot, s.PuckPos);
            Assert.AreEqual(FixVec2.Zero, s.PuckVel);

            // the same button does nothing in a normal match
            var match = new Simulation(LoadRink());
            var m = match.NewGame(new[] { 0 });
            PlayNow(m);
            var away = new FixVec2(Fix.FromInt(10), Fix.FromInt(5));
            m.PuckPos = away;
            match.Step(m, new[] { new PlayerInput { Buttons = PlayerInput.ResetPuck } });
            Assert.AreNotEqual(match.Map.PuckSpot, m.PuckPos);
        }

        [Test]
        public void PlayersCanJoinAndLeaveMidGame()
        {
            var sim = new Simulation(LoadRink(), Tuning.ForFreePlay());
            var s = sim.NewGame(new[] { 0 });
            for (var t = 0; t < 30; t++) sim.Step(s, null);
            var i = sim.AddPlayer(s, 1);
            Assert.AreEqual(1, i);
            Assert.AreEqual(2, s.Players.Length);
            Assert.AreEqual(1, s.Players[1].Team);
            s.Carrier = 1;
            for (var t = 0; t < 30; t++) sim.Step(s, new PlayerInput[2]);
            sim.RemovePlayer(s, 0);
            Assert.AreEqual(1, s.Players.Length);
            Assert.AreEqual(0, s.Carrier, "the carrier moved down a place with everyone else");
            sim.RemovePlayer(s, 0);
            Assert.AreEqual(-1, s.Carrier);
            for (var t = 0; t < 30; t++) sim.Step(s, null); // an empty rink still runs
        }

        /// <summary>Dashing into a wall over and over, and a puck at top speed, never end up outside the rink.</summary>
        [Test]
        public void NothingGoesThroughWalls()
        {
            var sim = new Simulation(LoadRink());
            var s = sim.NewGame(new[] { 0, 1 });
            PlayNow(s);
            s.PuckPos = FixVec2.Zero;
            s.PuckVel = new FixVec2(Fix.FromInt(28), Fix.FromInt(28)); // ~40, the cap, toward a corner
            s.Players[1].Pos = new FixVec2(Fix.FromInt(-2), Fix.FromInt(-6));
            var r = sim.RadiusOf(s.Players[0]).ToDouble();
            for (var t = 0; t < 600; t++)
            {
                // player 0 holds up and dashes whenever it can
                var up = new PlayerInput { MoveY = 127, Buttons = (byte)((t % 2 == 0) ? PlayerInput.ShootCheck : 0) };
                sim.Step(s, new[] { up, default(PlayerInput) });
                Assert.LessOrEqual(s.Players[0].Pos.Y.ToDouble() + r, sim.Map.BoundsMax.Y.ToDouble() + 0.02, "player through the top wall at tick " + t);
                Assert.LessOrEqual(System.Math.Abs(s.PuckPos.Y.ToDouble()), sim.Map.BoundsMax.Y.ToDouble(), "puck out at tick " + t);
                Assert.LessOrEqual(System.Math.Abs(s.PuckPos.X.ToDouble()), sim.Map.BoundsMax.X.ToDouble(), "puck out at tick " + t);
                if (s.Phase != Phase.Play) PlayNow(s);
            }
        }

        [Test]
        public void CheckingTheCarrierKnocksThePuckLoose()
        {
            var sim = new Simulation(LoadRink());
            var s = sim.NewGame(new[] { 0, 1 });
            PlayNow(s);
            s.Players[1].Pos = new FixVec2(Fix.FromInt(2), Fix.Zero);
            s.Players[1].Facing = new FixVec2(Fix.Zero, Fix.One);
            s.Carrier = 1;
            s.Players[0].Pos = new FixVec2(Fix.FromInt(-1), Fix.Zero);
            s.Players[0].Facing = FixVec2.Right;
            sim.Step(s, new[] { new PlayerInput { Buttons = PlayerInput.ShootCheck }, default(PlayerInput) });
            for (var t = 0; t < 60 && s.Carrier == 1; t++) sim.Step(s, new[] { new PlayerInput { MoveX = 127 }, default(PlayerInput) });
            Assert.AreEqual(-1, s.Carrier, "knocked loose: nobody has it");
            Assert.Greater(s.Players[0].NoPickup.ToDouble(), 0.0, "the checker can't just scoop it up in the same instant");
            Assert.Greater(s.Players[1].NoPickup.ToDouble(), 0.0, "the old carrier can't grab it straight back");
            Assert.AreEqual(Fix.Zero, s.Players[1].Stun, "a check doesn't daze (only the Puck Gun does): hit lag is the pause");
            Assert.Greater(s.Players[1].Hits, 0, "the hit was recorded for the animation");
            Assert.Greater(s.Players[0].Hits, 0, "the checker feels it too");
            // an even check is a solid hit, but not a lightning one (that takes a much heavier checker)
            Assert.GreaterOrEqual(s.Players[1].HitPower.ToDouble(), 0.39);
            Assert.Less(s.Players[1].HitPower.ToDouble(), 0.75);
        }

        /// <summary>Knock-away (match setting): how hard a check pops the puck away from its carrier, changed by the host mid-match.</summary>
        [Test]
        public void KnockAwaySetsHowFarACheckSendsThePuck()
        {
            System.Func<int, double> popped = pct =>
            {
                var sim = new Simulation(LoadRink());
                var s = sim.NewGame(new[] { 0, 1 });
                PlayNow(s);
                sim.HostCommand(s, (byte)(PlayerInput.KnockAway + pct / 25));
                Assert.AreEqual(pct, s.KnockPercent);
                s.Players[1].Pos = new FixVec2(Fix.FromInt(2), Fix.Zero);
                s.Players[1].Facing = new FixVec2(Fix.Zero, Fix.One);
                s.Carrier = 1;
                s.Players[0].Pos = new FixVec2(Fix.FromInt(-1), Fix.Zero);
                s.Players[0].Facing = FixVec2.Right;
                sim.Step(s, new[] { new PlayerInput { Buttons = PlayerInput.ShootCheck }, default(PlayerInput) });
                for (var t = 0; t < 60 && s.Carrier == 1; t++) sim.Step(s, new[] { new PlayerInput { MoveX = 127 }, default(PlayerInput) });
                Assert.AreEqual(-1, s.Carrier, "knocked loose");
                return (s.PuckVel - s.Players[1].Vel).X.ToDouble(); // how fast it leaves the old carrier
            };
            var none = popped(0);
            var usual = popped(100);
            var big = popped(300);
            Assert.Greater(usual, none + 2.0, "the usual pop");
            Assert.Greater(big, usual + 6.0, "300% sends it much further");
            // the rules start it, and the checksum and Clone see it
            var sim2 = new Simulation(LoadRink(), new Tuning { KnockAwayPercent = 250 });
            var g = sim2.NewGame(new[] { 0, 1 });
            Assert.AreEqual(250, g.KnockPercent);
            Assert.AreEqual(100, new Simulation(LoadRink()).NewGame(new[] { 0, 1 }).KnockPercent, "100% unless the rules say otherwise");
            var before = g.Checksum();
            sim2.HostCommand(g, (byte)(PlayerInput.KnockAway + 2));
            Assert.AreEqual(50, g.KnockPercent);
            Assert.AreNotEqual(before, g.Checksum());
            Assert.AreEqual(50, g.Clone().KnockPercent);
        }

        [Test]
        public void ReachingTheCarriedPuckWithYourWedgeStealsIt()
        {
            var sim = new Simulation(LoadRink());
            var s = sim.NewGame(new[] { 0, 1 });
            PlayNow(s);
            s.Players[1].Pos = new FixVec2(Fix.FromInt(2), Fix.Zero);
            s.Players[1].Facing = new FixVec2(-Fix.One, Fix.Zero); // the puck sits on the side facing the checker
            s.Carrier = 1;
            s.Players[0].Pos = new FixVec2(Fix.FromInt(-1), Fix.Zero);
            s.Players[0].Facing = FixVec2.Right;
            sim.Step(s, new[] { new PlayerInput { Buttons = PlayerInput.ShootCheck }, default(PlayerInput) });
            for (var t = 0; t < 60 && s.Carrier == 1; t++) sim.Step(s, new[] { new PlayerInput { MoveX = 127 }, default(PlayerInput) });
            Assert.AreEqual(0, s.Carrier, "the wedge got to the puck: it's stolen, no bump needed");
            Assert.Greater(s.Players[1].NoPickup.ToDouble(), 0.0, "the old carrier can't snatch it straight back");
        }

        [Test]
        public void CarryingIntoTheBoardsKeepsThePuckEvenInsideYou()
        {
            var sim = new Simulation(LoadRink());
            var s = sim.NewGame(new[] { 0 });
            PlayNow(s);
            var top = sim.Map.BoundsMax.Y;
            s.Players[0].Pos = new FixVec2(Fix.Zero, top - Fix.FromInt(3));
            s.Players[0].Facing = new FixVec2(Fix.Zero, Fix.One);
            s.Carrier = 0;
            var puckR = sim.T.PuckRadius.ToDouble();
            var clipped = false;
            for (var t = 0; t < 360; t++)
            {
                sim.Step(s, new[] { new PlayerInput { MoveY = 127 } });
                Assert.AreEqual(0, s.Carrier, "you keep the puck against the boards (tick " + t + ")");
                foreach (var w in sim.Map.Segments)
                {
                    var ab = w.B - w.A;
                    var tt = Fix.Clamp01(FixVec2.Dot(s.PuckPos - w.A, ab) / ab.SqrLength);
                    var d = (s.PuckPos - (w.A + ab * tt)).Length.ToDouble();
                    Assert.GreaterOrEqual(d, puckR - 0.01, "puck in the wall at tick " + t);
                }
                if (sim.PuckClippedInCarrier(s)) clipped = true;
            }
            Assert.IsTrue(clipped, "pressed into the boards, the puck sat inside the player at some point");
        }

        [Test]
        public void DashCoastsWithLighterDrag()
        {
            var sim = new Simulation(LoadRink());
            var s = sim.NewGame(new[] { 0, 1 });
            PlayNow(s);
            s.Players[0].Pos = new FixVec2(Fix.Zero, Fix.Zero);
            s.Players[0].Facing = FixVec2.Right;
            s.Players[0].Vel = FixVec2.Zero;
            s.Players[0].DashCharge = Fix.One;
            sim.Step(s, new[] { Press(PlayerInput.ShootCheck), default(PlayerInput) });
            Assert.Greater(s.Players[0].DashCoast.ToDouble(), 0.4, "coast starts after a dash");
            Assert.Greater(s.Players[0].Vel.X.ToDouble(), 5.0, "dashed right");
            var afterDash = s.Players[0].Vel.X.ToDouble();
            // a few ticks of coasting: still faster than the same ticks at full drag would leave you
            for (var t = 0; t < 20; t++) sim.Step(s, new[] { default(PlayerInput), default(PlayerInput) });
            Assert.Greater(s.Players[0].Vel.X.ToDouble(), afterDash * 0.55, "kept more speed while coasting");
        }

        [Test]
        public void HoldingShootAfterAQuickShotDoesNotDash()
        {
            var sim = new Simulation(LoadRink());
            var s = Carrying(sim);
            // press and keep holding Shoot/check: shoots, then must not check on later ticks
            for (var t = 0; t < 30; t++)
            {
                sim.Step(s, new[] { Press(PlayerInput.ShootCheck) });
                Assert.AreEqual(Fix.One, s.Players[0].DashCharge, "no check after the shot while still holding (tick " + t + ")");
                Assert.AreEqual(Fix.Zero, s.Players[0].DashTime);
            }
            Assert.AreEqual(-1, s.Carrier, "it shot");
            // let go, then press again: that is a check
            sim.Step(s, new[] { default(PlayerInput) });
            sim.Step(s, new[] { Press(PlayerInput.ShootCheck) });
            Assert.AreEqual(Fix.Zero, s.Players[0].DashCharge, "a fresh press after letting go checks");
            Assert.Greater(s.Players[0].DashTime.ToDouble(), 0.0);
        }

        [Test]
        public void AnotherPlayersBodyCanPushTheCarriedPuckAway()
        {
            var sim = new Simulation(LoadRink());
            var s = sim.NewGame(new[] { 0, 1 });
            PlayNow(s);
            // the carrier faces right; an opponent backs into the puck, body first (facing away, so it isn't a steal)
            s.Players[0].Pos = new FixVec2(Fix.FromInt(-2), Fix.Ratio(1, 10));
            s.Players[0].Facing = FixVec2.Right;
            s.Carrier = 0;
            s.Players[1].Pos = new FixVec2(Fix.FromInt(1), Fix.Zero);
            s.Players[1].Facing = FixVec2.Right;
            for (var t = 0; t < 240 && s.Carrier == 0; t++)
            {
                sim.Step(s, new[] { default(PlayerInput), new PlayerInput { MoveX = -127, AimX = 127 } });
            }
            Assert.AreEqual(-1, s.Carrier, "the body pushed the puck off the wedge: loose, not handed over");
        }

        /// <summary>Hit lag: a check freezes both players for a moment, then the one hit flies off.</summary>
        [Test]
        public void ACheckFreezesBothPlayersForAMoment()
        {
            var sim = new Simulation(LoadRink());
            var s = sim.NewGame(new[] { 0, 1 });
            PlayNow(s);
            s.Players[0].Pos = new FixVec2(Fix.FromInt(-1), Fix.Zero); s.Players[0].Facing = FixVec2.Right;
            s.Players[1].Pos = new FixVec2(Fix.FromInt(1), Fix.Zero);
            // dash and keep skating in: so the check window still covers the hit
            sim.Step(s, new[] { new PlayerInput { Buttons = PlayerInput.ShootCheck, MoveX = 127 }, default(PlayerInput) });
            var peak = 0.0;
            for (var t = 0; t < 60; t++)
            {
                sim.Step(s, new[] { new PlayerInput { MoveX = 127 }, default(PlayerInput) });
                peak = System.Math.Max(peak, s.Players[1].HitLag.ToDouble());
                if (peak > 0.05) break;
            }
            Assert.Greater(peak, 0.05, "the one checked is frozen");
            Assert.Greater(s.Players[0].HitLag.ToDouble(), 0.05, "and so is the checker");
            var frozenAt = s.Players[1].Pos;
            sim.Step(s, new PlayerInput[2]);
            Assert.AreEqual(frozenAt, s.Players[1].Pos, "frozen: not moving");
            for (var t = 0; t < 40; t++) sim.Step(s, new PlayerInput[2]);
            Assert.Greater((s.Players[1].Pos - frozenAt).Length.ToDouble(), 0.5, "then knocked away");
        }

        /// <summary>A timed match: the team ahead when the clock runs out wins; level, the next goal wins.</summary>
        [Test]
        public void TimedMatchesEndOnTheClockOrInOvertime()
        {
            var sim = new Simulation(LoadRink(), new Tuning { TimeLimit = Fix.FromInt(2), GoalsToWin = 0, CardsAfterGoals = false });
            var s = sim.NewGame(new[] { 0, 1 });
            PlayNow(s);
            s.Score[1] = 1;
            for (var t = 0; t < 3 * sim.T.TicksPerSecond && s.Phase != Phase.GameOver; t++) sim.Step(s, new PlayerInput[2]);
            Assert.AreEqual(Phase.GameOver, s.Phase, "time's up");
            Assert.AreEqual(1, s.LastScorer, "the team ahead won");

            var level = sim.NewGame(new[] { 0, 1 });
            PlayNow(level);
            level.Players[0].Pos = new FixVec2(Fix.Zero, Fix.FromInt(10)); level.Players[1].Pos = new FixVec2(Fix.Zero, Fix.FromInt(-10));
            for (var t = 0; t < 3 * sim.T.TicksPerSecond; t++) sim.Step(level, new PlayerInput[2]);
            Assert.IsTrue(level.Overtime, "level at the end: overtime");
            Assert.AreEqual(Phase.Play, level.Phase);
            level.PuckPos = new FixVec2(Fix.FromInt(-20), Fix.Zero);
            level.PuckVel = new FixVec2(Fix.FromInt(-30), Fix.Zero);
            for (var t = 0; t < 10 * sim.T.TicksPerSecond && level.Phase != Phase.GameOver; t++) sim.Step(level, new PlayerInput[2]);
            Assert.AreEqual(Phase.GameOver, level.Phase, "the next goal won it");
            Assert.AreEqual(1, level.LastScorer);
        }

        [Test]
        public void CheckingIntoALoosePuckPicksItUp()
        {
            var sim = new Simulation(LoadRink());
            var s = sim.NewGame(new[] { 0 });
            PlayNow(s);
            s.Players[0].Pos = new FixVec2(Fix.FromInt(-3), Fix.Zero);
            s.Players[0].Facing = FixVec2.Right;
            s.PuckPos = FixVec2.Zero;
            sim.Step(s, new[] { new PlayerInput { Buttons = PlayerInput.ShootCheck } });
            for (var t = 0; t < 60 && s.Carrier != 0; t++) sim.Step(s, null);
            Assert.AreEqual(0, s.Carrier);
            Assert.Less(s.PuckVel.Length.ToDouble(), 12.0, "carried along, not knocked away");
        }

        /// <summary>A carrier and nobody else, already playing, facing right.</summary>
        private static GameState Carrying(Simulation sim)
        {
            var s = sim.NewGame(new[] { 0 });
            PlayNow(s);
            s.Players[0].Pos = FixVec2.Zero;
            s.Players[0].Facing = FixVec2.Right;
            s.Carrier = 0;
            sim.Step(s, null);
            return s;
        }

        private static PlayerInput Press(byte buttons) { return new PlayerInput { Buttons = buttons }; }

        [Test]
        public void ShootCheckWithThePuckShootsInsteadOfChecking()
        {
            var sim = new Simulation(LoadRink());
            var s = Carrying(sim);
            sim.Step(s, new[] { Press(PlayerInput.ShootCheck) });
            Assert.AreEqual(-1, s.Carrier, "it shot");
            Assert.AreEqual(Fix.One, s.Players[0].DashCharge, "no check while carrying");
            Assert.AreEqual(Fix.Zero, s.Players[0].DashTime);
            Assert.Greater(s.PuckVel.X.ToDouble(), 10.0, "shot forward");
        }

        [Test]
        public void ChargeShotFiresWhenLetGoAndIsFaster()
        {
            var quick = new Simulation(LoadRink());
            var q = Carrying(quick);
            quick.Step(q, new[] { Press(PlayerInput.ShootCheck) });
            var quickSpeed = q.PuckVel.Length.ToDouble();

            var sim = new Simulation(LoadRink());
            var s = Carrying(sim);
            for (var t = 0; t < (int)(0.75 * sim.T.TicksPerSecond); t++) sim.Step(s, new[] { Press(PlayerInput.ChargeBrake) });
            Assert.AreEqual(0, s.Carrier, "still holding it while charging");
            Assert.Greater(s.Players[0].Charge.ToDouble(), 0.5);
            sim.Step(s, new[] { default(PlayerInput) });
            Assert.AreEqual(-1, s.Carrier, "let go: it fired");
            Assert.Greater(s.PuckVel.Length.ToDouble(), quickSpeed + 5.0, "a charged shot is faster");
        }

        /// <summary>Every shot is counted (the sound side plays one when the count goes up), with how hard it was.</summary>
        [Test]
        public void ShotsAreCountedWithTheirStrength()
        {
            var sim = new Simulation(LoadRink());
            var s = Carrying(sim);
            Assert.AreEqual(0, s.Players[0].ShotsFired, "nothing shot yet");
            sim.Step(s, new[] { Press(PlayerInput.ShootCheck) });
            Assert.AreEqual(1, s.Players[0].ShotsFired, "a quick shot counts");
            var quick = s.Players[0].ShotStrength.ToDouble();
            Assert.AreEqual(sim.T.ShotSpeed.ToDouble() / sim.T.ChargedShotMax.ToDouble(), quick, 0.01, "a quick shot's strength");

            var full = Carrying(sim);
            for (var t = 0; t < 2 * sim.T.TicksPerSecond; t++) sim.Step(full, new[] { Press(PlayerInput.ChargeBrake) });
            Assert.AreEqual(0, full.Players[0].ShotsFired, "charging isn't shooting");
            sim.Step(full, new[] { default(PlayerInput) });
            Assert.AreEqual(1, full.Players[0].ShotsFired, "letting go counts");
            Assert.AreEqual(1.0, full.Players[0].ShotStrength.ToDouble(), 0.001, "a fully charged shot is as strong as it gets");

            // losing the puck to a check isn't a shot
            var two = sim.NewGame(new[] { 0, 1 });
            PlayNow(two);
            two.Players[1].Pos = new FixVec2(Fix.FromInt(2), Fix.Zero);
            two.Players[1].Facing = new FixVec2(Fix.Zero, Fix.One);
            two.Carrier = 1;
            two.Players[0].Pos = new FixVec2(Fix.FromInt(-1), Fix.Zero);
            two.Players[0].Facing = FixVec2.Right;
            sim.Step(two, new[] { new PlayerInput { Buttons = PlayerInput.ShootCheck }, default(PlayerInput) });
            for (var t = 0; t < 60 && two.Carrier == 1; t++) sim.Step(two, new[] { new PlayerInput { MoveX = 127 }, default(PlayerInput) });
            Assert.AreEqual(-1, two.Carrier, "knocked loose");
            Assert.AreEqual(0, two.Players[1].ShotsFired, "knocked loose, not shot");
        }

        /// <summary>Charged shot speed follows how long charge was held, in a straight line, from a tap to full.</summary>
        [Test]
        public void ChargePowerFollowsHoldTime()
        {
            foreach (var held in new[] { 0.0, 0.225, 0.45, 0.675, 0.9, 1.5 })
            {
                var sim = new Simulation(LoadRink());
                var s = Carrying(sim);
                var ticks = System.Math.Max(1, (int)System.Math.Round(held * sim.T.TicksPerSecond));
                for (var t = 0; t < ticks; t++) sim.Step(s, new[] { Press(PlayerInput.ChargeBrake) });
                sim.Step(s, new[] { default(PlayerInput) });
                Assert.AreEqual(-1, s.Carrier, "fired after " + held + " s");
                double min = sim.T.ChargedShotMin.ToDouble(), max = sim.T.ChargedShotMax.ToDouble();
                var heldFor = ticks / (double)sim.T.TicksPerSecond;
                var expected = min + (max - min) * System.Math.Min(1.0, heldFor / sim.T.ChargeTime.ToDouble());
                expected *= 1.0 - sim.T.PuckDrag.ToDouble() / sim.T.TicksPerSecond; // the puck's drag during the tick it was fired
                Assert.AreEqual(expected, s.PuckVel.Length.ToDouble(), 0.12, "held " + held + " s");
            }
        }

        /// <summary>Over Charge past full scales a full shot: 1.5 → 1.5× Max, and the puck is allowed to go that fast.</summary>
        [Test]
        public void OverChargeScalesPastAFullShot()
        {
            var sim = new Simulation(LoadRink());
            var s = Carrying(sim);
            s.Players[0].Stats.OverCharge = Fix.Ratio(1, 2); // one Over Charge copy
            // hold until the meter is past full (Over Charge lets it go to 1.5)
            for (var t = 0; t < 3 * sim.T.TicksPerSecond; t++) sim.Step(s, new[] { Press(PlayerInput.ChargeBrake) });
            Assert.AreEqual(1.5, s.Players[0].Charge.ToDouble(), 0.02, "meter fills past full");
            sim.Step(s, new[] { default(PlayerInput) });
            var expected = sim.T.ChargedShotMax.ToDouble() * 1.5;
            expected *= 1.0 - sim.T.PuckDrag.ToDouble() / sim.T.TicksPerSecond;
            Assert.AreEqual(expected, s.PuckVel.Length.ToDouble(), 0.2, "1.5× a full charge");
            Assert.Less(s.PuckVel.Length.ToDouble(), sim.T.PuckMaxSpeed.ToDouble(), "under the puck speed cap");
        }

        [Test]
        public void HoldingChargeWhenYouPickUpThePuckStartsCharging()
        {
            var sim = new Simulation(LoadRink());
            var s = sim.NewGame(new[] { 0 });
            PlayNow(s);
            s.Players[0].Pos = FixVec2.Zero;
            s.PuckPos = new FixVec2(Fix.Ratio(7, 10), Fix.Zero); // touching
            for (var t = 0; t < 10; t++) sim.Step(s, new[] { Press(PlayerInput.ChargeBrake) }); // braking, then picks it up
            Assert.AreEqual(0, s.Carrier);
            Assert.Greater(s.Players[0].Charge.ToDouble(), 0.0, "charging from the moment of the pickup");
            sim.Step(s, new[] { default(PlayerInput) }); // let go
            Assert.AreEqual(-1, s.Carrier, "letting go fires the charged shot");
        }

        /// <summary>The host's pause: while anyone's controls hold Pause, nothing moves and no clock runs; then it carries on.</summary>
        [Test]
        public void ThePauseStopsEverything()
        {
            var sim = new Simulation(LoadRink());
            var s = sim.NewGame(new[] { 0, 1 });
            PlayNow(s);
            s.PuckVel = new FixVec2(Fix.FromInt(10), Fix.Zero);
            s.Players[0].Vel = new FixVec2(Fix.FromInt(3), Fix.Zero);
            var puck = s.PuckPos;
            var me = s.Players[0].Pos;
            var pause = new[] { new PlayerInput { Buttons = PlayerInput.Pause }, default(PlayerInput) };
            for (var t = 0; t < 120; t++) sim.Step(s, pause);
            Assert.IsTrue(s.Paused);
            Assert.AreEqual(puck, s.PuckPos, "the puck stood still");
            Assert.AreEqual(me, s.Players[0].Pos, "and so did the player");
            sim.Step(s, new[] { default(PlayerInput), default(PlayerInput) });
            Assert.IsFalse(s.Paused);
            Assert.AreNotEqual(puck, s.PuckPos, "it carries on where it was");
        }

        /// <summary>Quick off the mark (faster than plain push-and-drag would be), but the same top speed.</summary>
        [Test]
        public void PlayersGetGoingQuicklyButKeepTheirTopSpeed()
        {
            var sim = new Simulation(LoadRink());
            var s = sim.NewGame(new[] { 0 });
            PlayNow(s);
            var p = s.Players[0];
            p.Pos = new FixVec2(Fix.FromInt(-15), Fix.Zero); p.Vel = FixVec2.Zero;
            var right = new PlayerInput { MoveX = 127 };
            for (var t = 0; t < 30; t++) sim.Step(s, new[] { right }); // a quarter of a second
            var top = sim.T.MoveForce / sim.T.Drag;
            Assert.Greater(p.Vel.X.ToDouble(), top.ToDouble() * 0.6, "most of the way to top speed in a quarter of a second");
            for (var t = 0; t < 120; t++) { p.Pos = new FixVec2(Fix.FromInt(-15), Fix.Zero); sim.Step(s, new[] { right }); }
            Assert.AreEqual(top.ToDouble(), p.Vel.X.ToDouble(), 0.25, "top speed as before");
        }

        /// <summary>A defender may carry the puck into their own net; letting it go in there is a goal for the other team.</summary>
        [Test]
        public void CarryingIntoYourOwnNetIsSafeUntilYouLetGo()
        {
            var sim = new Simulation(LoadMap("hockey-rink.json"));
            var s = sim.NewGame(new[] { 0, 1 });
            PlayNow(s);
            var g = sim.Map.Goals.Find(x => x.Team == 0); // red's own net, on the left, open to the right
            var p = s.Players[0];
            p.Pos = new FixVec2(g.Max.X + Fix.Ratio(3, 10), Fix.Zero);
            p.Facing = new FixVec2(-Fix.One, Fix.Zero); // facing into the net
            p.Vel = FixVec2.Zero;
            s.Players[1].Pos = new FixVec2(Fix.FromInt(10), Fix.FromInt(8));
            s.Carrier = 0;
            s.PuckPos = p.Pos - new FixVec2(RadiusAndPuck(sim), Fix.Zero);
            for (var t = 0; t < 60; t++) sim.Step(s, new[] { default(PlayerInput), default(PlayerInput) });
            Assert.IsTrue(g.Touches(s.PuckPos, sim.T.PuckRadius), "the carried puck is in red's own net");
            Assert.AreEqual(Phase.Play, s.Phase, "no goal while red holds it there");
            Assert.AreEqual(0, s.Score[0] + s.Score[1]);
            sim.Step(s, new[] { new PlayerInput { Buttons = PlayerInput.ShootCheck }, default(PlayerInput) });
            sim.Step(s, new[] { default(PlayerInput), default(PlayerInput) });
            Assert.AreEqual(Phase.Scored, s.Phase, "let go in there: a goal");
            Assert.AreEqual(1, s.Score[1], "for blue");
        }

        private static Fix RadiusAndPuck(Simulation sim) { return sim.T.PlayerRadius + sim.T.PuckRadius; }

        /// <summary>A loose puck touching the wedge (not the body) is picked up; one beside it isn't.</summary>
        [Test]
        public void TheWedgePicksUpThePuck()
        {
            var sim = new Simulation(LoadRink());
            foreach (var y in new[] { 0.0, 0.25, -0.25 })
            {
                var s = sim.NewGame(new[] { 0, 1 });
                PlayNow(s);
                s.Players[0].Pos = new FixVec2(Fix.Zero, Fix.FromInt(-5)); s.Players[0].Facing = FixVec2.Right; s.Players[0].Vel = FixVec2.Zero;
                s.Players[1].Pos = new FixVec2(Fix.FromInt(10), Fix.FromInt(8));
                // past the body's reach (0.84) but on the wedge, whose tip is 0.9 ahead
                s.PuckPos = new FixVec2(Fix.FromDecimal(1.05m), Fix.FromInt(-5) + Fix.FromDecimal((decimal)y));
                s.PuckVel = FixVec2.Zero;
                sim.Step(s, new[] { default(PlayerInput), default(PlayerInput) });
                Assert.AreEqual(0, s.Carrier, "picked up off the wedge at y " + y);
            }
            var far = sim.NewGame(new[] { 0, 1 });
            PlayNow(far);
            far.Players[0].Pos = new FixVec2(Fix.Zero, Fix.FromInt(-5)); far.Players[0].Facing = FixVec2.Right; far.Players[0].Vel = FixVec2.Zero;
            far.Players[1].Pos = new FixVec2(Fix.FromInt(10), Fix.FromInt(8));
            far.PuckPos = new FixVec2(Fix.FromDecimal(1.05m), Fix.FromInt(-5) + Fix.One);
            far.PuckVel = FixVec2.Zero;
            sim.Step(far, new[] { default(PlayerInput), default(PlayerInput) });
            Assert.AreEqual(-1, far.Carrier, "beside the wedge: not picked up");
        }

        /// <summary>Picking up reaches a little past the wedge's tip (as far as its outline is drawn), no further.</summary>
        [Test]
        public void TheWedgeReachesALittlePastItsTip()
        {
            var sim = new Simulation(LoadRink());
            foreach (var past in new[] { 0.6, 1.4 })
            {
                var s = sim.NewGame(new[] { 0, 1 });
                PlayNow(s);
                var p = s.Players[0];
                p.Pos = new FixVec2(Fix.Zero, Fix.FromInt(-5)); p.Facing = FixVec2.Right; p.Vel = FixVec2.Zero;
                s.Players[1].Pos = new FixVec2(Fix.FromInt(10), Fix.FromInt(8));
                var R = sim.RadiusOf(p);
                // the puck's edge this many reaches past the tip (0.6: inside the reach, 1.4: beyond it)
                var gap = R * sim.T.WedgeReach * Fix.FromDecimal((decimal)past);
                s.PuckPos = new FixVec2(R * sim.T.WedgeTip + sim.T.PuckRadius + gap, Fix.FromInt(-5));
                s.PuckVel = FixVec2.Zero;
                sim.Step(s, new[] { default(PlayerInput), default(PlayerInput) });
                Assert.AreEqual(past < 1 ? 0 : -1, s.Carrier, past < 1 ? "just past the tip: picked up" : "further: not picked up");
            }
        }

        /// <summary>Wedge-only pick-ups: a puck touching the back or side of the body is only bumped; the front (the wedge) still takes it.</summary>
        [Test]
        public void WedgeOnlyPickupsNeedTheWedge()
        {
            int Carrier(bool wedgeOnly, Fix x, Fix y)
            {
                var sim = new Simulation(LoadRink(), new Tuning { WedgeOnly = wedgeOnly });
                var s = sim.NewGame(new[] { 0, 1 });
                PlayNow(s);
                s.Players[0].Pos = new FixVec2(Fix.Zero, Fix.FromInt(-5)); s.Players[0].Facing = FixVec2.Right; s.Players[0].Vel = FixVec2.Zero;
                s.Players[1].Pos = new FixVec2(Fix.FromInt(10), Fix.FromInt(8));
                s.PuckPos = new FixVec2(x, Fix.FromInt(-5) + y);
                s.PuckVel = FixVec2.Zero;
                for (var t = 0; t < 30 && s.Carrier < 0; t++) sim.Step(s, new[] { default(PlayerInput), default(PlayerInput) });
                return s.Carrier;
            }
            var touching = RadiusAndPuck(new Simulation(LoadRink())) - Fix.Ratio(1, 20);
            Assert.AreEqual(0, Carrier(false, -touching, Fix.Zero), "normally the back of the body picks it up");
            Assert.AreEqual(-1, Carrier(true, -touching, Fix.Zero), "wedge only: behind, not picked up");
            Assert.AreEqual(-1, Carrier(true, Fix.Zero, touching), "wedge only: at the side, not picked up");
            Assert.AreEqual(0, Carrier(true, touching, Fix.Zero), "wedge only: in front, picked up");
            Assert.AreEqual(0, Carrier(true, Fix.FromDecimal(1.05m), Fix.Zero), "wedge only: on the wedge's tip, picked up");
        }

        /// <summary>A pass caught by a teammate gives them a push along the puck's way, bigger for a harder pass.</summary>
        [Test]
        public void APassCarriesTheTeammateOn()
        {
            var sim = new Simulation(LoadRink());
            Fix Caught(int speed)
            {
                var s = sim.NewGame(new[] { 0, 0 });
                PlayNow(s);
                s.Players[0].Pos = new FixVec2(Fix.FromInt(-10), Fix.FromInt(8));
                s.Players[1].Pos = new FixVec2(Fix.FromInt(5), Fix.FromInt(-5)); s.Players[1].Facing = new FixVec2(-Fix.One, Fix.Zero); s.Players[1].Vel = FixVec2.Zero;
                s.PuckPos = new FixVec2(Fix.Zero, Fix.FromInt(-5));
                s.PuckVel = new FixVec2(Fix.FromInt(speed), Fix.Zero);
                s.PassFrom = 0;
                for (var t = 0; t < 120 && s.Carrier != 1; t++) sim.Step(s, new[] { default(PlayerInput), default(PlayerInput) });
                Assert.AreEqual(1, s.Carrier, "caught the pass");
                return s.Players[1].Vel.X;
            }
            var soft = Caught(12);
            var hard = Caught(40);
            Assert.Greater(soft.ToDouble(), 1.0, "a soft pass gives a little push");
            Assert.Greater(hard.ToDouble(), soft.ToDouble() + 1.0, "a hard pass gives more");
            Assert.LessOrEqual(hard.ToDouble(), 6.1, "but not more than the most");
        }

        [Test]
        public void TheGoalCountsWhenThePuckTouchesTheGoalBox()
        {
            var sim = new Simulation(LoadRink());
            var s = sim.NewGame(new[] { 0, 1 });
            PlayNow(s);
            var g = sim.Map.Goals.Find(x => x.Team == 1);
            // the puck's edge just over the box's front, its centre still outside
            s.PuckPos = new FixVec2(g.Min.X - sim.T.PuckRadius + Fix.Ratio(1, 50), Fix.Zero);
            s.PuckVel = FixVec2.Zero;
            sim.Step(s, new[] { default(PlayerInput), default(PlayerInput) });
            Assert.AreEqual(Phase.Scored, s.Phase);
            Assert.AreEqual(1, s.Score[0]);
        }

        [Test]
        public void GoalExplosionPushesEveryoneAway()
        {
            var sim = new Simulation(LoadRink());
            var s = sim.NewGame(new[] { 0, 1 });
            PlayNow(s);
            var g = sim.Map.Goals.Find(x => x.Team == 1);
            // stand near the net (test rink goals are around ±24)
            s.Players[0].Pos = new FixVec2(g.Min.X - Fix.FromInt(4), Fix.Zero);
            s.Players[0].Vel = FixVec2.Zero;
            s.Players[1].Pos = new FixVec2(g.Min.X - Fix.FromInt(2), Fix.FromInt(2));
            s.Players[1].Vel = FixVec2.Zero;
            s.PassFrom = 0;
            s.PuckPos = new FixVec2(g.Min.X + Fix.Half, Fix.Zero);
            s.PuckVel = FixVec2.Zero;
            sim.Step(s, new[] { default(PlayerInput), default(PlayerInput) });
            Assert.AreEqual(Phase.Scored, s.Phase);
            Assert.AreEqual(0, s.LastGoalPlayer, "the shooter is remembered");
            Assert.Less(s.Players[0].Vel.X.ToDouble(), -2.0, "scorer shoved back from the net");
            Assert.Less(s.Players[1].Vel.X.ToDouble(), -1.0, "defender shoved away too");
        }

        [Test]
        public void EveryonePressingShootSkipsTheReplayAndBotsAgree()
        {
            var tuning = new Tuning { Replays = true, CelebrateTime = Tuning.ReplayCelebrateTime };
            var sim = new Simulation(LoadRink(), tuning);
            var s = sim.NewGame(new[] { 0, 1, 1 }, 0, new[] { false, false, true });
            PlayNow(s);
            var g = sim.Map.Goals.Find(x => x.Team == 1);
            s.PuckPos = new FixVec2(g.Min.X + Fix.Half, Fix.Zero);
            s.PuckVel = FixVec2.Zero;
            var none = new[] { default(PlayerInput), default(PlayerInput), default(PlayerInput) };
            sim.Step(s, none);
            Assert.AreEqual(Phase.Scored, s.Phase);
            // before the replay starts, presses don't count
            sim.Step(s, new[] { Press(PlayerInput.ShootCheck), Press(PlayerInput.ShootCheck), default(PlayerInput) });
            Assert.IsFalse(s.Players[0].SkipVote);
            for (var t = 0; t < 120 * 5; t++) sim.Step(s, none); // 4 s zoom, then skip votes open
            // one person wants to skip: it keeps going
            sim.Step(s, new[] { Press(PlayerInput.ShootCheck), default(PlayerInput), default(PlayerInput) });
            Assert.AreEqual(Phase.Scored, s.Phase);
            Assert.IsTrue(s.Players[0].SkipVote);
            Assert.IsTrue(s.Players[2].SkipVote, "the bot agrees straight away");
            // the other person too: it ends there and then
            sim.Step(s, none);
            sim.Step(s, new[] { default(PlayerInput), Press(PlayerInput.ShootCheck), default(PlayerInput) });
            Assert.AreNotEqual(Phase.Scored, s.Phase);
        }

        [Test]
        public void ChargeBrakeWithoutThePuckBrakes()
        {
            var sim = new Simulation(LoadRink());
            Fix free = Fix.Zero, braked = Fix.Zero;
            for (var k = 0; k < 2; k++)
            {
                var s = sim.NewGame(new[] { 0 });
                PlayNow(s);
                s.Players[0].Pos = new FixVec2(Fix.Zero, Fix.FromInt(-5)); // away from the puck
                s.Players[0].Vel = new FixVec2(Fix.FromInt(6), Fix.Zero);
                for (var t = 0; t < 40; t++) sim.Step(s, new[] { Press(k == 1 ? PlayerInput.ChargeBrake : (byte)0) });
                if (k == 0) free = s.Players[0].Vel.Length; else braked = s.Players[0].Vel.Length;
            }
            Assert.Less(braked.ToDouble(), free.ToDouble() * 0.6);
        }

        [Test]
        public void AimStickOverridesWhereYouFace()
        {
            var sim = new Simulation(LoadRink());
            var s = sim.NewGame(new[] { 0 });
            PlayNow(s);
            s.Players[0].Pos = new FixVec2(Fix.Zero, Fix.FromInt(-5));
            for (var t = 0; t < 40; t++) sim.Step(s, new[] { new PlayerInput { MoveX = 127, AimY = 127 } });
            Assert.Greater(s.Players[0].Facing.Y.ToDouble(), 0.95, "facing the aim stick (up) while moving right");
            Assert.Greater(s.Players[0].Vel.X.ToDouble(), 1.0, "still moving right");
            for (var t = 0; t < 60; t++) sim.Step(s, new[] { new PlayerInput { MoveX = 127 } });
            Assert.Greater(s.Players[0].Facing.X.ToDouble(), 0.95, "aim stick let go: facing where you move again");
        }

        [Test]
        public void HardBumpsKnockThePuckLoose()
        {
            var sim = new Simulation(LoadRink());
            var s = sim.NewGame(new[] { 0, 1 });
            PlayNow(s);
            s.Players[0].Pos = new FixVec2(-Fix.Ratio(7, 10), Fix.FromInt(-5));
            s.Players[1].Pos = new FixVec2(Fix.Ratio(7, 10), Fix.FromInt(-5));
            s.Players[0].Vel = new FixVec2(Fix.FromInt(7), Fix.Zero);
            s.Players[1].Vel = new FixVec2(Fix.FromInt(-7), Fix.Zero);
            s.Players[1].Facing = new FixVec2(Fix.Zero, Fix.One);
            s.Carrier = 1;
            for (var t = 0; t < 60 && s.Players[1].Hits == 0; t++) sim.Step(s, null);
            Assert.AreEqual(1, s.Players[0].Hits, "a hard bump shows as a hit");
            Assert.AreEqual(1, s.Players[1].Hits);
            Assert.AreNotEqual(1, s.Carrier, "and it knocked the puck loose");
            for (var t = 0; t < 30; t++) sim.Step(s, null);
            Assert.Less(s.Players[0].Vel.X.ToDouble(), 0.0, "they bounced apart");
        }

        [Test]
        public void SoftBumpsShowNothing()
        {
            var sim = new Simulation(LoadRink());
            var s = sim.NewGame(new[] { 0, 1 });
            PlayNow(s);
            s.Players[0].Pos = new FixVec2(Fix.FromInt(-1), Fix.FromInt(-5));
            s.Players[1].Pos = new FixVec2(Fix.FromInt(1), Fix.FromInt(-5));
            s.Players[0].Vel = new FixVec2(Fix.FromInt(3), Fix.Zero);
            s.Players[1].Vel = new FixVec2(Fix.FromInt(-2), Fix.Zero);
            s.Players[1].Facing = new FixVec2(Fix.Zero, Fix.One);
            s.Carrier = 1;
            for (var t = 0; t < 60; t++) sim.Step(s, null);
            Assert.AreEqual(0, s.Players[0].Hits, "a soft bump shows no hit (no sparks, sound or squash)");
            Assert.AreEqual(0, s.Players[1].Hits);
            Assert.AreEqual(1, s.Carrier, "and the carrier keeps the puck");
        }

        // ------------------------------------------------------------------ fairness

        /// <summary>A whole bot match (or until <paramref name="maxSeconds"/>); returns the score.</summary>
        private static int[] BotMatch(Simulation sim, int[] teams, uint seed, int maxSeconds = 300)
        {
            var s = sim.NewGame(teams);
            s.Rng = seed;
            var inputs = new PlayerInput[teams.Length];
            for (var t = 0; t < maxSeconds * sim.T.TicksPerSecond && s.Phase != Phase.GameOver; t++)
            {
                for (var i = 0; i < teams.Length; i++) inputs[i] = Bot.Think(sim, s, i);
                sim.Step(s, inputs);
            }
            return s.Score;
        }

        /// <summary>
        /// A match and its mirror image (left and right swapped, teams swapped) must play out as exact mirror images,
        /// down to the last bit: the rules may not favour a side. Bots on both, so it's a real game.
        /// </summary>
        [Test]
        public void MirroredMatchesStayMirrored() { Mirrored(LoadRink()); }

        [Test]
        public void MirroredMatchesStayMirroredOnTheHockeyRink() { Mirrored(LoadMap("hockey-rink.json")); }

        [Test]
        public void MirroredMatchesStayMirroredOnTheBackwardsRink() { Mirrored(LoadMap("backwards-rink.json")); }

        /// <summary>
        /// The Backwards Rink is the Hockey Rink with each net turned round where it stands: the same boards, nets in the
        /// same place, but open towards the end wall behind them, with room to skate round and shoot in.
        /// </summary>
        [Test]
        public void TheBackwardsRinksNetsOpenTowardsTheEndWalls()
        {
            var hockey = LoadMap("hockey-rink.json");
            var map = LoadMap("backwards-rink.json");
            Assert.AreEqual("Backwards Rink", map.Name);
            Assert.AreEqual(hockey.WallLines[0].Length, map.WallLines[0].Length, "the same boards");
            foreach (var g in map.Goals)
            {
                var h = hockey.Goals.Find(x => x.Team == g.Team);
                var mid = new FixVec2((g.Min.X + g.Max.X) / 2, (g.Min.Y + g.Max.Y) / 2);
                var hmid = new FixVec2((h.Min.X + h.Max.X) / 2, (h.Min.Y + h.Max.Y) / 2);
                Assert.AreEqual(hmid.X.ToDouble(), mid.X.ToDouble(), 0.35, "standing where the Hockey Rink's net does (the box is inset at its back wall)");
                Assert.AreEqual(-h.Facing.X.ToDouble(), g.Facing.X.ToDouble(), 1e-3, "turned round");
                Assert.Greater(FixVec2.Dot(g.Facing, mid - map.PuckSpot).ToDouble(), 0.0, "open away from the middle");
                Assert.IsTrue(g.HasFaceOff);
                Assert.Less(FixVec2.Dot(g.FaceOff, mid - map.PuckSpot).ToDouble(), 0.0, "the face-off on the middle side");
                Assert.IsTrue(map.Inside(mid + g.Facing * Fix.FromInt(5)), "ice between the mouth and the end wall");
                Assert.IsFalse(map.Blocked(mid, mid + g.Facing * Fix.FromInt(5)), "the mouth is open");
                Assert.IsTrue(map.Blocked(mid, mid - g.Facing * Fix.FromInt(5)), "the back (towards the middle) is closed");
            }
        }

        /// <summary>On the Backwards Rink a shot from the middle hits the back of the net; one into the mouth from behind scores.</summary>
        [Test]
        public void TheBackwardsNetsScoreOnlyThroughTheMouth()
        {
            var sim = new Simulation(LoadMap("backwards-rink.json"));
            var s = sim.NewGame(new[] { 0 });
            PlayNow(s);
            s.Players[0].Pos = new FixVec2(Fix.Zero, Fix.FromInt(10));
            var goal = sim.Map.Goals[0].Team == 1 ? sim.Map.Goals[0] : sim.Map.Goals[1]; // the right net (team 1's)
            s.PuckPos = new FixVec2(goal.Min.X - Fix.FromInt(6), Fix.Zero);
            s.PuckVel = new FixVec2(Fix.FromInt(40), Fix.Zero);
            for (var t = 0; t < 60; t++) sim.Step(s, null);
            Assert.AreEqual(0, s.Score[0] + s.Score[1], "no goal through the back");
            Assert.Less(s.PuckPos.X.ToDouble(), goal.Min.X.ToDouble(), "it stayed on the middle side of the net");
            // from the end wall side, into the mouth
            s.PuckPos = new FixVec2(goal.Max.X + Fix.FromInt(5), Fix.Zero);
            s.PuckVel = new FixVec2(Fix.FromInt(-30), Fix.Zero);
            for (var t = 0; t < 60 && s.Phase == Phase.Play; t++) sim.Step(s, null);
            Assert.AreEqual(1, s.Score[0], "a shot into the mouth scores for the team attacking that net");
            // off the end wall and back into it counts too
            var s2 = sim.NewGame(new[] { 0 });
            PlayNow(s2);
            s2.Players[0].Pos = new FixVec2(Fix.Zero, Fix.FromInt(10));
            s2.PuckPos = new FixVec2(goal.Max.X + Fix.FromInt(2), Fix.Zero);
            s2.PuckVel = new FixVec2(Fix.FromInt(25), Fix.Zero);
            for (var t = 0; t < 240 && s2.Phase == Phase.Play; t++) sim.Step(s2, null);
            Assert.AreEqual(1, s2.Score[0], "off the end wall and in");
        }

        /// <summary>The Backwards Rink: bots go round the nets to shoot into them, and both teams score.</summary>
        [Test]
        public void BotsScoreOnTheBackwardsRink()
        {
            var sim = new Simulation(LoadMap("backwards-rink.json"));
            int[] goals = new int[2];
            for (var k = 0; k < 20; k++)
            {
                var score = BotMatch(sim, new[] { 0, 1, 0, 1 }, 0x51ED27u + (uint)k * 7919u, 240);
                goals[0] += score[0]; goals[1] += score[1];
            }
            TestContext.WriteLine("backwards-rink.json: goals red " + goals[0] + ", blue " + goals[1]);
            Assert.Greater(goals[0] + goals[1], 10, "goals: orange " + goals[0] + " blue " + goals[1]);
            Assert.Greater(goals[0], 0); Assert.Greater(goals[1], 0);
        }

        /// <summary>The upright U Rink is the same either side of its middle too, bend, nets, spawns, route and all.</summary>
        [Test]
        public void MirroredMatchesStayMirroredOnTheURink() { Mirrored(LoadMap("u-rink.json")); }

        /// <summary>A bot with the puck and an open teammate ahead will pass rather than always shoot.</summary>
        [Test]
        public void BotsPassToOpenTeammates()
        {
            var sim = new Simulation(LoadRink());
            var s = sim.NewGame(new[] { 0, 0, 1, 1 }, 99u);
            PlayNow(s);
            // orange carrier on the left, teammate further right and clear; blue out of the way
            s.Players[0].Pos = new FixVec2(Fix.FromInt(-8), Fix.Zero);
            s.Players[0].Facing = FixVec2.Right;
            s.Players[0].Vel = FixVec2.Zero;
            s.Players[1].Pos = new FixVec2(Fix.FromInt(6), Fix.FromInt(3));
            s.Players[1].Vel = FixVec2.Zero;
            s.Players[2].Pos = new FixVec2(Fix.FromInt(10), Fix.FromInt(-8));
            s.Players[3].Pos = new FixVec2(Fix.FromInt(12), Fix.FromInt(8));
            s.Carrier = 0;
            s.PuckPos = s.Players[0].Pos + new FixVec2(Fix.One, Fix.Zero);
            var passed = false;
            for (var t = 0; t < 180 && !passed; t++)
            {
                var inputs = new PlayerInput[4];
                for (var i = 0; i < 4; i++) inputs[i] = Bot.Think(sim, s, i);
                var before = s.Carrier;
                sim.Step(s, inputs);
                // a pass: carrier was 0, now 1 (or the puck is loose heading toward 1)
                if (before == 0 && (s.Carrier == 1 || (s.Carrier < 0 && s.PassFrom == 0))) passed = true;
            }
            Assert.IsTrue(passed, "the bot passed to its teammate");
        }

        /// <summary>The S Rink is the same turned half way round: a match and the same match turned round stay in step.</summary>
        [Test]
        public void TurnedMatchesStayTurnedOnTheSRink() { Mirrored(LoadMap("s-rink.json"), true); }

        private static MapDef LoadMap(string file)
        {
            return MapDef.FromJson(File.ReadAllText(Path.Combine(Application.streamingAssetsPath, "Maps", file)));
        }

        /// <summary>The Hockey Rink: bots can score into the nets, and both teams about as often.</summary>
        [Test]
        public void BotsScoreOnTheHockeyRink()
        {
            var sim = new Simulation(LoadMap("hockey-rink.json"));
            int[] goals = new int[2];
            // the rink is 35% longer than the Test Rink, so goals come slower: longer matches
            for (var k = 0; k < 20; k++)
            {
                var score = BotMatch(sim, new[] { 0, 1, 0, 1 }, 0x51ED27u + (uint)k * 7919u, 240);
                goals[0] += score[0]; goals[1] += score[1];
            }
            TestContext.WriteLine("hockey-rink.json: goals red " + goals[0] + ", blue " + goals[1]);
            Assert.Greater(goals[0] + goals[1], 10, "goals: orange " + goals[0] + " blue " + goals[1]);
            Assert.Greater(goals[0], 0); Assert.Greater(goals[1], 0);
        }

        /// <summary>The bent rinks: bots find their way round the bends (along the map's route) and score, both teams.</summary>
        [TestCase("s-rink.json")]
        [TestCase("u-rink.json")]
        public void BotsScoreOnTheBentRinks(string file)
        {
            var map = LoadMap(file);
            Assert.Greater(map.Route.Count, 10, "the map has a route for the bots");
            foreach (var g in map.Goals) Assert.IsTrue(g.HasFacing, "the nets say which way they open");
            foreach (var sp in map.Spawns) Assert.IsTrue(map.Inside(sp.Pos), "spawn on the ice: " + sp.Pos);
            Assert.IsTrue(map.Inside(map.PuckSpot), "puck spot on the ice");
            var sim = new Simulation(map);
            int[] goals = new int[2];
            for (var k = 0; k < 6; k++)
            {
                var score = BotMatch(sim, new[] { 0, 1, 0, 1 }, 0x51ED27u + (uint)k * 7919u, 240);
                goals[0] += score[0]; goals[1] += score[1];
            }
            TestContext.WriteLine(file + ": goals red " + goals[0] + ", blue " + goals[1]);
            // (4 or more: since every check sends people flying, away from the puck, the U rink's bunched-up bends see fewer;
            // the U rink sits right at 4 to 5 over these six matches)
            Assert.GreaterOrEqual(goals[0] + goals[1], 4, "goals: red " + goals[0] + " blue " + goals[1]);
            Assert.Greater(goals[0], 0); Assert.Greater(goals[1], 0);
        }

        /// <summary>
        /// Every rink's nets are the same size: 30% bigger than the first ones, which were 2.44 across and 1.56 deep
        /// inside their walls. (The scoring box starts 0.2 inside the mouth, so it's that much shallower.)
        /// </summary>
        [TestCase("test-rink.json")]
        [TestCase("hockey-rink.json")]
        [TestCase("backwards-rink.json")]
        [TestCase("s-rink.json")]
        [TestCase("u-rink.json")]
        public void TheNetsAreThirtyPercentBiggerOnEveryRink(string file)
        {
            var map = LoadMap(file);
            Assert.AreEqual(2, map.Goals.Count);
            foreach (var g in map.Goals)
            {
                double w = (g.Max.X - g.Min.X).ToDouble(), h = (g.Max.Y - g.Min.Y).ToDouble();
                Assert.AreEqual(2.44 * 1.3 * 1.1, System.Math.Max(w, h), 0.002, "across the mouth"); // 30% bigger, then 10% wider
                // front at the opening (no 0.2 inset): mouth to back is a full net depth inside the walls
                Assert.AreEqual(1.56 * 1.3, System.Math.Min(w, h), 0.002, "mouth to back");
            }
        }

        /// <summary>
        /// The S Rink's nets stand on the ice (not set into the walls) and the U Rink is upright: open at the top,
        /// a net up each arm, both open downwards, the puck dropped at the bottom of the bend.
        /// </summary>
        [Test]
        public void TheBentRinksNetsStandOnTheIce()
        {
            foreach (var file in new[] { "s-rink.json", "u-rink.json" })
            {
                var map = LoadMap(file);
                foreach (var g in map.Goals)
                {
                    var mid = new FixVec2((g.Min.X + g.Max.X) / 2, (g.Min.Y + g.Max.Y) / 2);
                    foreach (var c in new[] { g.Min, g.Max, new FixVec2(g.Min.X, g.Max.Y), new FixVec2(g.Max.X, g.Min.Y) })
                        Assert.IsTrue(map.Inside(c), file + ": the net is inside the rink");
                    // ice all round it: out in front, well behind it, and to both sides
                    var across = new FixVec2(-g.Facing.Y, g.Facing.X);
                    Assert.IsTrue(map.Inside(mid + g.Facing * Fix.FromInt(5)), file + ": ice in front of the net");
                    Assert.IsTrue(map.Inside(mid - g.Facing * Fix.FromInt(5)), file + ": ice behind the net");
                    Assert.IsTrue(map.Inside(mid + across * Fix.FromInt(5)), file + ": ice beside the net");
                    Assert.IsTrue(map.Inside(mid - across * Fix.FromInt(5)), file + ": ice on its other side");
                    Assert.IsFalse(map.Blocked(mid, mid + g.Facing * Fix.FromInt(5)), file + ": the mouth is open");
                    Assert.IsTrue(map.Blocked(mid, mid - g.Facing * Fix.FromInt(5)), file + ": the back is closed");
                    Assert.IsTrue(map.Blocked(mid, mid + across * Fix.FromInt(5)), file + ": and so are the sides");
                    Assert.IsTrue(map.Blocked(mid, mid - across * Fix.FromInt(5)), file + ": both of them");
                }
            }

            var u = LoadMap("u-rink.json");
            FixVec2 lo = u.BoundsMin, hi = u.BoundsMax;
            var midX = (lo.X + hi.X) / 2;
            Assert.AreEqual(0.0, midX.ToDouble(), 1e-3, "the U is the same either side of the middle");
            Assert.IsFalse(u.Inside(new FixVec2(midX, hi.Y - Fix.One)), "open at the top: no ice between the arms up there");
            Assert.IsTrue(u.Inside(new FixVec2(midX, lo.Y + Fix.One)), "closed at the bottom: the bend's ice");
            Assert.Less(u.PuckSpot.Y.ToDouble(), ((lo.Y + hi.Y) / 2).ToDouble(), "the puck drops in the bend, at the bottom");
            foreach (var g in u.Goals)
            {
                Assert.AreEqual(-1.0, g.Facing.Y.ToDouble(), 1e-3, "the nets open downwards");
                Assert.AreEqual(0.0, g.Facing.X.ToDouble(), 1e-3);
                Assert.Greater(g.Min.Y.ToDouble(), u.PuckSpot.Y.ToDouble() + 20, "and stand up the arms");
                Assert.AreEqual(g.Team == 0, g.Max.X < midX, "team 0 defends the left arm");
            }
        }

        /// <summary>The nets are solid from behind: a puck fired at the back of a net bounces off without scoring.</summary>
        [Test]
        public void TheHockeyNetsBlockShotsFromBehind()
        {
            var sim = new Simulation(LoadMap("hockey-rink.json"));
            var s = sim.NewGame(new[] { 0 });
            PlayNow(s);
            s.Players[0].Pos = new FixVec2(Fix.Zero, Fix.FromInt(10));
            // the left net (team 0's): its back wall is just behind the goal area
            var goal = sim.Map.Goals[0].Team == 0 ? sim.Map.Goals[0] : sim.Map.Goals[1];
            var back = goal.Min.X.ToDouble() - 0.34; // the back wall's middle line
            s.PuckPos = new FixVec2(goal.Min.X - Fix.FromInt(3), Fix.Zero);
            s.PuckVel = new FixVec2(Fix.FromInt(40), Fix.Zero);
            for (var t = 0; t < 60; t++) sim.Step(s, null);
            Assert.AreEqual(0, s.Score[0] + s.Score[1], "no goal from behind");
            Assert.Less(s.PuckPos.X.ToDouble(), back, "it stayed behind the net");
            // and from the front it goes in
            s.PuckPos = new FixVec2(goal.Max.X + Fix.FromInt(6), Fix.Zero);
            s.PuckVel = new FixVec2(Fix.FromInt(-30), Fix.Zero);
            for (var t = 0; t < 60 && s.Phase == Phase.Play; t++) sim.Step(s, null);
            Assert.AreEqual(1, s.Score[1], "a shot into the mouth scores for the team attacking that net");
        }

        /// <summary>
        /// <paramref name="turned"/>: for a rink that's the same turned half way round (the S Rink) rather than
        /// mirrored left to right, so up and down swap as well.
        /// </summary>
        private static void Mirrored(MapDef map, bool turned = false)
        {
            var sim = new Simulation(map);
            var a = sim.NewGame(new[] { 0, 1, 0, 1 }, 4242u);
            var b = sim.NewGame(new[] { 1, 0, 1, 0 }, 4242u);
            // the same slots start on mirrored spawns, since each team's spawns mirror the other's
            var ia = new PlayerInput[4];
            var ib = new PlayerInput[4];
            var up = turned ? -1 : 1;
            for (var t = 0; t < 20 * sim.T.TicksPerSecond; t++)
            {
                for (var i = 0; i < 4; i++)
                {
                    ia[i] = Bot.Think(sim, a, i);
                    var m = ia[i];
                    // the mirrored player pushes the mirrored stick
                    ib[i] = new PlayerInput { MoveX = (sbyte)-m.MoveX, MoveY = (sbyte)(up * m.MoveY), AimX = (sbyte)-m.AimX, AimY = (sbyte)(up * m.AimY), Buttons = m.Buttons };
                }
                sim.Step(a, ia);
                sim.Step(b, ib);
                for (var i = 0; i < 4; i++)
                {
                    Assert.AreEqual(-a.Players[i].Pos.X.Raw, b.Players[i].Pos.X.Raw, "player " + i + " x at tick " + t);
                    Assert.AreEqual(up * a.Players[i].Pos.Y.Raw, b.Players[i].Pos.Y.Raw, "player " + i + " y at tick " + t);
                }
                Assert.AreEqual(-a.PuckPos.X.Raw, b.PuckPos.X.Raw, "puck x at tick " + t);
                Assert.AreEqual(a.Carrier, b.Carrier, "carrier at tick " + t);
                Assert.AreEqual(a.Score[0], b.Score[1], "score at tick " + t);
            }
        }

        /// <summary>
        /// Free play with one person (red, standing still on the left) and one blue bot on the right, the puck loose at
        /// the bottom, away from both, the bots doing <paramref name="mode"/>.
        /// </summary>
        private static GameState BotPractice(Simulation sim, BotMode mode)
        {
            var s = sim.NewGame(new[] { 0, 1 }, 4242u, new[] { false, true });
            s.BotMode = mode;
            sim.Step(s, new PlayerInput[2]); // (no countdown in free play)
            Assert.AreEqual(Phase.Play, s.Phase);
            s.Players[0].Pos = new FixVec2(Fix.FromInt(-8), Fix.FromInt(2)); s.Players[0].Vel = FixVec2.Zero;
            s.Players[1].Pos = new FixVec2(Fix.FromInt(8), Fix.FromInt(2)); s.Players[1].Vel = FixVec2.Zero;
            s.PuckPos = new FixVec2(Fix.Zero, Fix.FromInt(-5)); s.PuckVel = FixVec2.Zero; s.Carrier = -1;
            return s;
        }

        /// <summary>Normal bots play the game: with nobody else going for it, the bot goes and gets the loose puck.</summary>
        [Test]
        public void NormalBotsGoForThePuck()
        {
            var sim = new Simulation(LoadRink(), Tuning.ForFreePlay());
            var s = BotPractice(sim, BotMode.Normal);
            for (var t = 0; t < 5 * sim.T.TicksPerSecond && s.Carrier != 1; t++) sim.Step(s, sim.Route(s, new PlayerInput[2]));
            Assert.AreEqual(1, s.Carrier, "the bot picked the puck up");
        }

        /// <summary>Bump player: the bot leaves the puck alone, skates at the person and checks them.</summary>
        [Test]
        public void BumpBotsCheckThePerson()
        {
            var sim = new Simulation(LoadRink(), Tuning.ForFreePlay());
            var s = BotPractice(sim, BotMode.Bump);
            var start = (s.Players[1].Pos - s.Players[0].Pos).Length;
            for (var t = 0; t < 6 * sim.T.TicksPerSecond && s.Players[1].Bumps == 0; t++)
            {
                sim.Step(s, sim.Route(s, new PlayerInput[2]));
                Assert.AreNotEqual(1, s.Carrier, "it doesn't go for the puck");
            }
            Assert.Greater(s.Players[1].Bumps, 0, "the bot checked the person");
            Assert.Greater(s.Players[0].Hits, 0, "and the person was hit");
            Assert.Less((s.Players[1].Pos - s.Players[0].Pos).Length.ToDouble(), start.ToDouble(), "it skated over to them");
            // the same from the same start: it's part of the rules, so every PC sees the same bumps
            var again = BotPractice(sim, BotMode.Bump);
            for (var t = 0; t < 6 * sim.T.TicksPerSecond && again.Players[1].Bumps == 0; t++) sim.Step(again, sim.Route(again, new PlayerInput[2]));
            Assert.AreEqual(s.Checksum(), again.Checksum());
        }

        /// <summary>Sit still: the bot stays exactly where it is, even with the puck loose and a person to go after.</summary>
        [Test]
        public void SitStillBotsStayPut()
        {
            var sim = new Simulation(LoadRink(), Tuning.ForFreePlay());
            var s = BotPractice(sim, BotMode.SitStill);
            var spot = s.Players[1].Pos;
            for (var t = 0; t < 5 * sim.T.TicksPerSecond; t++) sim.Step(s, sim.Route(s, new PlayerInput[2]));
            Assert.AreEqual(spot, s.Players[1].Pos, "it hasn't moved");
            Assert.AreEqual(-1, s.Carrier);
            // the behaviour is part of the game: copied with it, and two games that differ only in it don't match
            Assert.AreEqual(BotMode.SitStill, s.Clone().BotMode);
            var other = s.Clone();
            other.BotMode = BotMode.Normal;
            Assert.AreNotEqual(s.Checksum(), other.Checksum());
        }

        /// <summary>Shoot at player: the bot gets the puck and fires it at the person, and keeps doing it.</summary>
        [Test]
        public void ShootAtBotsShootAtThePerson()
        {
            var sim = new Simulation(LoadRink(), Tuning.ForFreePlay());
            var s = BotPractice(sim, BotMode.ShootAt);
            var closest = 1000.0;
            var shots = 0;
            for (var t = 0; t < 12 * sim.T.TicksPerSecond && shots < 2; t++)
            {
                var before = s.Players[1].ShotsFired;
                sim.Step(s, sim.Route(s, new PlayerInput[2]));
                if (s.Players[1].ShotsFired > before)
                {
                    shots++;
                    var way = (s.Players[0].Pos - s.PuckPos).Normalized;
                    Assert.Greater(FixVec2.Dot(s.PuckVel.Normalized, way).ToDouble(), 0.9, "shot at the person");
                }
                if (shots > 0 && s.Carrier != 1) closest = System.Math.Min(closest, (s.PuckPos - s.Players[0].Pos).Length.ToDouble());
            }
            Assert.AreEqual(2, shots, "it got the puck back and shot again");
            Assert.Less(closest, 1.5, "the shot reached the person");
        }

        /// <summary>
        /// A bot with Wavedash (the card or the match rule) and open ice ahead taps the puck a little way ahead and
        /// dashes onto it, picking it up to get the dash back, again and again. Without it, it doesn't.
        /// </summary>
        [Test]
        public void BotsWavedashWithOpenIce()
        {
            foreach (var wave in new[] { true, false })
            {
                var t0 = Tuning.ForFreePlay();
                t0.WavedashForAll = wave;
                var sim = new Simulation(LoadRink(), t0);
                var s = BotPractice(sim, BotMode.Normal);
                // the bot (team 1, attacking the left net) at the right with the puck, the person out of the way
                s.Players[0].Pos = new FixVec2(Fix.FromInt(20), Fix.FromInt(10));
                s.Players[1].Pos = new FixVec2(Fix.FromInt(18), Fix.Zero);
                s.Players[1].Facing = new FixVec2(-Fix.One, Fix.Zero);
                s.PuckPos = new FixVec2(Fix.FromInt(17), Fix.Zero);
                for (var t = 0; t < sim.T.TicksPerSecond && s.Carrier != 1; t++) sim.Step(s, sim.Route(s, new PlayerInput[2]));
                Assert.AreEqual(1, s.Carrier);
                int waves = 0, tapAt = -1;
                var dashed = false;
                for (var t = 0; t < 3 * sim.T.TicksPerSecond && s.Players[1].Pos.X > Fix.FromInt(-6); t++)
                {
                    var had = s.Carrier == 1;
                    sim.Step(s, sim.Route(s, new PlayerInput[2]));
                    if (had && s.Carrier < 0 && s.PassFrom == 1 && s.PuckVel.Length < Fix.FromInt(15)) { tapAt = t; dashed = false; }
                    if (tapAt >= 0 && s.Players[1].DashTime > Fix.Zero) dashed = true;
                    if (tapAt >= 0 && s.Carrier == 1)
                    {
                        if (dashed && t - tapAt < sim.T.TicksPerSecond * 7 / 10) waves++;
                        tapAt = -1;
                    }
                }
                if (wave) Assert.GreaterOrEqual(waves, 2, "it wavedashed up the ice");
                else Assert.AreEqual(0, waves, "no Wavedash: no taps and dashes");
            }
        }

        /// <summary>
        /// (brain 5) Near its own net, under pressure, a bot doesn't pass back across the front of it to a teammate
        /// (the older brain did: an own goal waiting to happen).
        /// </summary>
        [Test]
        public void BotsDontPassBackNearTheirOwnNet()
        {
            foreach (var brain in new[] { 4, 5 })
            {
                var sim = new Simulation(LoadRink(), Tuning.ForFreePlay());
                sim.BotBrain[1] = brain;
                // a person on the other team pressing, the bot (team 1: its net on the right) with the puck near its net,
                // and a person on its team behind it, by the net
                var s = sim.NewGame(new[] { 0, 1, 1 }, 99u, new[] { false, true, false });
                // (the person on the bot's team keeps their own player: no swapping onto the bot with the puck)
                var raw = new PlayerInput[3];
                raw[2].Buttons = PlayerInput.NoAutoSwap;
                sim.Step(s, new PlayerInput[3]);
                s.Players[0].Pos = new FixVec2(Fix.FromInt(16), Fix.FromInt(6)); s.Players[0].Vel = FixVec2.Zero;
                s.Players[1].Pos = new FixVec2(Fix.FromInt(18), Fix.FromInt(3)); s.Players[1].Vel = FixVec2.Zero;
                s.Players[1].Facing = new FixVec2(Fix.One, Fix.Zero);
                s.Players[2].Pos = new FixVec2(Fix.FromInt(21), Fix.FromInt(-5)); s.Players[2].Vel = FixVec2.Zero;
                s.PuckPos = new FixVec2(Fix.FromInt(19), Fix.FromInt(3)); s.PuckVel = FixVec2.Zero; s.Carrier = -1;
                for (var t = 0; t < 30 && s.Carrier != 1; t++) sim.Step(s, sim.Route(s, raw));
                Assert.AreEqual(1, s.Carrier);
                var back = false;
                for (var t = 0; t < sim.T.TicksPerSecond && !back; t++)
                {
                    var before = s.Players[1].ShotsFired;
                    sim.Step(s, sim.Route(s, raw));
                    if (s.Players[1].ShotsFired > before
                        && FixVec2.Dot(s.PuckVel.Normalized, (s.Players[2].Pos - s.PuckPos).Normalized) > Fix.Ratio(8, 10)) back = true;
                }
                if (brain == 4) Assert.IsTrue(back, "(the older brain passes it back: the setup is right)");
                else Assert.IsFalse(back, "no pass back across its own net");
            }
        }

        /// <summary>
        /// (brain 5) A loose puck up in the other half and a teammate going for it: the last bot back stays between it
        /// and their own net (the older brain pushed up too, leaving the net empty).
        /// </summary>
        [Test]
        public void LastBotBackStaysBack()
        {
            foreach (var brain in new[] { 4, 5 })
            {
                var sim = new Simulation(LoadRink(), Tuning.ForFreePlay());
                sim.BotBrain[1] = brain;
                var s = sim.NewGame(new[] { 0, 1, 1 }, 5u, new[] { false, true, true });
                sim.Step(s, new PlayerInput[3]);
                // team 1 defends the right net: the puck loose on the left, one bot after it, the other in the middle
                s.Players[0].Pos = new FixVec2(Fix.FromInt(-20), Fix.FromInt(10));
                s.Players[1].Pos = new FixVec2(Fix.FromInt(-5), Fix.Zero);
                s.Players[2].Pos = new FixVec2(Fix.FromInt(4), Fix.FromInt(2));
                s.PuckPos = new FixVec2(Fix.FromInt(-12), Fix.Zero); s.PuckVel = FixVec2.Zero; s.Carrier = -1;
                var move = Bot.Think(sim, s, 2).MoveX;
                if (brain == 4) Assert.Less((int)move, 0, "(the older brain pushes up)");
                else Assert.Greater((int)move, 0, "the last one back drops back towards its own net");
            }
        }

        /// <summary>Bots play the same game on every PC from the same seed, and a different game from a different seed.</summary>
        [Test]
        public void BotsFollowTheMatchSeed()
        {
            var sim = new Simulation(LoadRink());
            var teams = new[] { 0, 1, 0, 1 };
            ulong Run(uint seed)
            {
                var s = sim.NewGame(teams, seed);
                var inputs = new PlayerInput[teams.Length];
                for (var t = 0; t < 20 * sim.T.TicksPerSecond; t++)
                {
                    for (var i = 0; i < teams.Length; i++) inputs[i] = Bot.Think(sim, s, i);
                    sim.Step(s, inputs);
                }
                return s.Checksum();
            }
            Assert.AreEqual(Run(12345u), Run(12345u));
            Assert.AreNotEqual(Run(12345u), Run(777u));
        }

        /// <summary>
        /// The rink is mirrored, so over many bot matches neither side should come out ahead, whichever order the
        /// players joined in. (One match proves nothing: bots and rules are deterministic, so the same seed always
        /// plays out the same game.)
        /// </summary>
        [Test, Timeout(600000)]
        public void BotMatchesAreFair()
        {
            var sim = new Simulation(LoadRink());
            var report = new System.Text.StringBuilder();
            var lineups = new[] { new[] { 0, 1 }, new[] { 0, 1, 0, 1 }, new[] { 1, 0, 1, 0 }, new[] { 0, 0, 1, 1 } };
            int[] goals = new int[2], wins = new int[2];
            foreach (var lineup in lineups)
            {
                int[] g = new int[2], w = new int[2];
                // 160 matches gave orange 422 goals, blue 420 (2026-11-16); 12 per lineup keeps the test quick
                for (var k = 0; k < 12; k++)
                {
                    var score = BotMatch(sim, lineup, 0x9E3779B9u + (uint)k * 7919u, 150);
                    g[0] += score[0]; g[1] += score[1];
                    if (score[0] != score[1]) w[score[0] > score[1] ? 0 : 1]++;
                }
                report.AppendLine("lineup " + string.Join(",", lineup) + ": wins orange " + w[0] + " blue " + w[1] + ", goals orange " + g[0] + " blue " + g[1]);
                for (var t = 0; t < 2; t++) { goals[t] += g[t]; wins[t] += w[t]; }
            }
            report.Append("total: wins orange " + wins[0] + " blue " + wins[1] + ", goals orange " + goals[0] + " blue " + goals[1]);
            TestContext.WriteLine(report.ToString());
            Debug.Log("Ultra Puck fairness\n" + report);
            var share = goals[0] / (double)(goals[0] + goals[1]);
            Assert.Greater(goals[0] + goals[1], 80, "the bots scored enough to judge\n" + report);
            Assert.That(share, Is.InRange(0.38, 0.62), "orange's share of the goals\n" + report);
        }

        /// <summary>
        /// Pressed against every piece of wall, facing every way, quick and charged shots: the carried puck never sits
        /// in the boards and a shot never leaves the rink.
        /// </summary>
        [Test]
        public void ShotsFromTheBoardsStayInTheRink()
        {
            var sim = new Simulation(LoadRink());
            var r = sim.T.PuckRadius.ToDouble();
            var cases = 0;
            foreach (var seg in sim.Map.Segments)
            {
                var mid = new FixVec2((seg.A.X + seg.B.X) / 2, (seg.A.Y + seg.B.Y) / 2);
                var inward = seg.Side;
                if (!sim.Map.Inside(mid + inward * Fix.Ratio(55, 100))) inward = -inward;
                var start = mid + inward * Fix.Ratio(52, 100);
                if (!sim.Map.Inside(start)) continue; // a very short piece in a corner
                for (var dir = 0; dir < 16; dir++)
                    for (var charged = 0; charged < 2; charged++)
                    {
                        var s = sim.NewGame(new[] { 0 });
                        PlayNow(s);
                        var a = dir * System.Math.PI * 2 / 16;
                        s.Players[0].Pos = start;
                        s.Players[0].Facing = new FixVec2(Fix.FromDecimal((decimal)System.Math.Cos(a)), Fix.FromDecimal((decimal)System.Math.Sin(a))).Normalized;
                        s.Carrier = 0;
                        // lean into the wall while carrying
                        var lean = new PlayerInput { MoveX = (sbyte)(-inward.X.ToDouble() * 120), MoveY = (sbyte)(-inward.Y.ToDouble() * 120) };
                        var hold = lean; hold.Buttons = PlayerInput.ChargeBrake;
                        for (var t = 0; t < 30; t++)
                        {
                            sim.Step(s, new[] { charged == 1 && t > 0 ? hold : lean });
                            if (s.Carrier != 0) break;
                            foreach (var w in sim.Map.Segments)
                            {
                                var ab = w.B - w.A;
                                var tt = Fix.Clamp01(FixVec2.Dot(s.PuckPos - w.A, ab) / ab.SqrLength);
                                var d = (s.PuckPos - (w.A + ab * tt)).Length.ToDouble();
                                Assert.GreaterOrEqual(d, r - 0.01, "carried puck in the wall");
                            }
                        }
                        // fire: a quick shot, or let go of a full charge
                        var fire = charged == 1 ? lean : new PlayerInput { MoveX = lean.MoveX, MoveY = lean.MoveY, Buttons = PlayerInput.ShootCheck };
                        for (var t = 0; t < 90; t++)
                        {
                            sim.Step(s, new[] { t == 0 ? fire : lean });
                            Assert.IsTrue(sim.Map.Inside(s.PuckPos), "puck outside the rink after a shot from " + start + " facing " + dir + (charged == 1 ? " (charged)" : "") + " at tick " + t);
                            if (s.Phase != Phase.Play) break; // scored
                        }
                        cases++;
                    }
            }
            Assert.Greater(cases, 1000);
        }

        [Test]
        public void InsideTheRink()
        {
            var map = LoadRink();
            Assert.IsTrue(map.Inside(FixVec2.Zero));
            Assert.IsTrue(map.Inside(new FixVec2(Fix.FromInt(25), Fix.Zero)), "in the net");
            Assert.IsFalse(map.Inside(new FixVec2(Fix.FromInt(30), Fix.Zero)));
            Assert.IsFalse(map.Inside(new FixVec2(Fix.Zero, Fix.FromInt(14))));
            Assert.IsFalse(map.Inside(new FixVec2(Fix.FromInt(23), Fix.FromInt(13))), "past a rounded corner");
        }
    

        /// <summary>
        /// Face-offs on every rink: each team's group fits on the ice (none of it falls back to the map's old spawns),
        /// tight together, and nearer its own net than the other.
        /// </summary>
        [TestCase("test-rink.json")]
        [TestCase("hockey-rink.json")]
        [TestCase("big-rink.json")]
        [TestCase("backwards-rink.json")]
        [TestCase("s-rink.json")]
        [TestCase("u-rink.json")]
        public void FaceOffGroupsFitInFrontOfTheNets(string file)
        {
            var map = LoadMap(file);
            var sim = new Simulation(map);
            for (var team = 0; team < 2; team++)
            {
                var own = Bot.GoalCentre(map, team);
                var other = Bot.GoalCentre(map, 1 - team);
                for (var slot = 0; slot < 8; slot++)
                {
                    var sp = sim.FaceOffSpot(team, slot);
                    Assert.IsTrue(map.Inside(sp.Pos), file + " team " + team + " slot " + slot + " on the ice");
                    Assert.AreNotEqual(map.SpawnFor(team, slot).Pos, sp.Pos, file + " team " + team + " slot " + slot + " fits (not the old spawn)");
                    Assert.Less((sp.Pos - own).Length.ToDouble(), (sp.Pos - other).Length.ToDouble(), "nearer its own net");
                    Assert.Less((sp.Pos - own).Length.ToDouble(), 9.0, file + " just in front of the net");
                    var nearest = 99.0;
                    for (var o = 0; o < 8; o++)
                        if (o != slot) nearest = System.Math.Min(nearest, (sim.FaceOffSpot(team, o).Pos - sp.Pos).Length.ToDouble());
                    Assert.Greater(nearest, 1.0, "players don't overlap");
                    Assert.Less(nearest, 1.3, "tight together");
                }
            }
        }
    

        /// <summary>A map variant (a look for a rink) has its base map's walls, nets and spawns, and its own name and theme.</summary>
        [Test]
        public void TheUnderwaterHockeyRinkIsTheHockeyRinkUnderwater()
        {
            var folder = Path.Combine(Application.streamingAssetsPath, "Maps");
            var text = File.ReadAllText(Path.Combine(folder, "hockey-rink-underwater.json"));
            Assert.AreEqual("hockey-rink.json", MapDef.BaseOf(text));
            Assert.IsNull(MapDef.BaseOf(File.ReadAllText(Path.Combine(folder, "hockey-rink.json"))), "an ordinary map has no base");
            var baseMap = LoadMap("hockey-rink.json");
            var wet = MapDef.FromVariant(text, File.ReadAllText(Path.Combine(folder, "hockey-rink.json")));
            Assert.AreEqual("underwater", wet.Theme);
            Assert.AreEqual("Underwater", wet.Variant);
            Assert.AreEqual(baseMap.Name, wet.Name);
            Assert.AreEqual(baseMap.Segments.Count, wet.Segments.Count, "the same walls");
            Assert.AreEqual(baseMap.Goals.Count, wet.Goals.Count);
            Assert.AreEqual(baseMap.BoundsMin, wet.BoundsMin);
            Assert.AreEqual(baseMap.BoundsMax, wet.BoundsMax);
            Assert.AreEqual("", baseMap.Theme, "the plain one has no theme");
        }
    }
}
