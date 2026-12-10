namespace UltraPuck.Core
{
    /// <summary>
    /// A computer player. It only reads the state and returns controls, using the same fixed-point maths as the
    /// rules, so a bot plays exactly the same on every PC (bots in online games, and rollback replays, stay in step).
    ///
    /// What it does: the player nearest the loose puck chases it and checks whoever has it; the next one hangs back
    /// between the puck and its own goal; with the puck it carries it towards the other goal, aiming with the aim
    /// stick, charges and lets go once lined up. Teammates of the carrier spread out. A little variety, seeded from
    /// the match, keeps every game from playing out the same.
    /// </summary>
    public static class Bot
    {
        public static PlayerInput Think(Simulation sim, GameState s, int i)
        {
            if (sim == null || s == null || i < 0 || i >= s.Players.Length) return default(PlayerInput);
            var me = s.Players[i];
            var brain = sim.BotBrain[me.Team & 1];
            var smart = brain >= 1; // (the newer brain: see Simulation.BotBrain)
            // a person catching up after joining part-way picks their own cards (while they're away, nobody picks for them)
            if (s.Phase != Phase.Picking && me.Offer.Length > 0 && !me.BotCatchUp) return default(PlayerInput);
            if (s.Phase == Phase.Picking || me.Offer.Length > 0) // the card screen, or a bot catching up after being added part-way
            {
                byte hover, pick;
                PickCard(sim, s, i, me, out hover, out pick);
                // New Hand: a poor hand (nothing better than C) gets re-rolled first, when it's theirs alone to re-roll
                if (pick > 0 && s.Phase == Phase.Picking && me.PickKind == 0 && !sim.T.TeamVote && !sim.T.SameDraw && sim.Cards != null
                    && me.Rerolls < sim.Cards.NewHands(me) && sim.Cards.Cards[me.Offer[pick - 1]].Tier > CardTier.B)
                    return new PlayerInput { Buttons = PlayerInput.Utility, Hover = hover };
                return new PlayerInput { Pick = pick, Hover = hover };
            }
            // free play's bot behaviour: a target that stays put, or one that comes after the people
            if (s.BotMode == BotMode.SitStill) return default(PlayerInput);
            if (s.BotMode == BotMode.Bump) return Bump(sim, s, i);
            if (s.BotMode == BotMode.ShootAt) return ShootAt(sim, s, i);
            var pos = me.Pos;
            var attack = GoalCentre(sim.Map, 1 - me.Team);
            var defend = GoalCentre(sim.Map, me.Team);
            var dir = attack.X > defend.X ? Fix.One : -Fix.One;

            // variety: a number that changes every quarter of a second, different for every player and match
            var roll = Hash((uint)s.Rng * 2654435761u ^ (uint)(i * 40503) ^ (uint)(s.Tick / 30) * 97u);
            var wobble = Fix.Ratio((int)(roll % 2001) - 1000, 1000); // -1..1

            FixVec2 target, aim = FixVec2.Zero;
            byte b = 0;
            var rockHeld = -1;
            for (var k = 0; k < s.Rocks.Length; k++) if (s.Rocks[k].Carrier == i) { rockHeld = k; break; }
            var mateHeld = -1;
            for (var j = 0; j < s.Players.Length; j++) if (s.Players[j].HeldBy == i) { mateHeld = j; break; }
            if (mateHeld >= 0)
            {
                // Friendly Fire: carrying a teammate: fire them straight at the puck (or whoever has it); if the one
                // being carried has the puck, at the net
                target = pos;
                aim = ((s.Carrier == mateHeld ? attack : s.PuckPos) - pos).Normalized;
                if (aim.SqrLength.Raw <= 0) aim = me.Facing;
                if (FixVec2.Dot(me.Facing, aim) > Fix.Ratio(9, 10) && (s.Tick & 1) == 0) b |= PlayerInput.ShootCheck;
            }
            else if (s.Carrier == i)
            {
                // aim somewhere in the goal mouth, not always dead centre (a net that says which way it opens: across its mouth)
                var net = AttackGoal(sim.Map, me.Team);
                var across0 = net != null && net.HasFacing ? Across(sim.Map, net, attack) : new FixVec2(Fix.Zero, Fix.One);
                var spot = attack + across0 * (wobble * Fix.Ratio(3, 2));
                // is the net covered? Try the spot, then either side of the mouth: the first with no opponent (or their
                // pylon) in the way is where we shoot. All blocked: the net is covered, look for a pass.
                var lane = sim.T.PlayerRadius + sim.T.PuckRadius;
                var covered = true;
                for (var k = 0; k < 3 && covered; k++)
                {
                    var tryAt = k == 0 ? spot : attack + across0 * (k == 1 ? Fix.Ratio(6, 5) : -Fix.Ratio(6, 5));
                    if (LaneClear(s, pos, tryAt, me.Team, lane)) { spot = tryAt; covered = false; }
                }
                target = spot;
                var toGoal = spot - pos;
                aim = toGoal.Normalized;
                var aimed = FixVec2.Dot(me.Facing, aim) > Fix.Ratio(97, 100);
                var range = Fix.FromInt(12) + wobble * Fix.Two;
                var shooting = true;
                // a wall between us and the goal, or a teammate who's open further ahead: pass instead of forcing a shot
                var pressured = OpponentNear(s, i, Fix.FromInt(4));
                var mate = PassTo(sim, s, i, attack, defend, covered, pressured);
                // the net covered: a bank shot off the boards, if one gets round them (a teammate open too: either)
                var bankAim = FixVec2.Zero;
                var bankLen = Fix.Zero;
                var banked = sim.BotBrain[me.Team & 1] >= 2 && covered && !(sim.Map.Route.Count > 1 && sim.Map.Blocked(pos, spot))
                             && BankShot(sim, s, i, attack + across0 * (wobble * Fix.Ratio(3, 4)), out bankAim, out bankLen)
                             && (mate < 0 || (roll % 2u) == 0u);
                if (banked)
                {
                    aim = bankAim; // (the aim stick lines it up; we keep skating at the net meanwhile)
                    aimed = FixVec2.Dot(me.Facing, aim) > Fix.Ratio(98, 100);
                    covered = false;
                    mate = -1;
                    toGoal = aim * bankLen; // (how far it has to go, for when to let go)
                }
                // a wall in the way: round a bend (bent rinks), or one out on the ice (random rinks) between us and the net
                var blocked = sim.Map.Route.Count > 1 ? sim.Map.Blocked(pos, spot) : !banked && WallInTheWay(sim, pos, spot, sim.T.PuckRadius);
                // (brain 3) a clear look at the net: on a breakaway (nobody of theirs nearer the net than us) no pass at
                // all, go and score; in range, no pass back or across under pressure either: shoot, or take the bump
                if (sim.BotBrain[me.Team & 1] >= 3 && mate >= 0 && !covered && !blocked)
                {
                    var ahead = attack - defend;
                    var forward = FixVec2.Dot(s.Players[mate].Pos - pos, ahead) > ahead.Length * Fix.Two;
                    if (!OpponentNearerThan(s, attack, me.Team, pos) || (!forward && toGoal.Length < range + Fix.FromInt(4))) mate = -1;
                }
                // a teammate with a much better look at the net than ours: give it to them
                var better = mate >= 0 && !covered && LaneClear(s, s.Players[mate].Pos, attack, me.Team, lane)
                             && (s.Players[mate].Pos - attack).SqrLength + Fix.FromInt(30) < toGoal.SqrLength;
                // pass when the net is covered, a wall's in the way, we're under pressure, a teammate's better placed,
                // or just to move it about (about half the time someone's open): team play, not everyone going alone
                if (mate >= 0 && (blocked || covered || pressured || better || (roll % 3u) != 0u))
                {
                    var to = s.Players[mate].Pos - pos;
                    aim = to.Normalized;
                    aimed = FixVec2.Dot(me.Facing, aim) > Fix.Ratio(92, 100);
                    // a quick pass (don't charge): lined up and not right on top of them
                    if (aimed && to.SqrLength > Fix.FromInt(4) && to.SqrLength < Fix.FromInt(484) && (s.Tick & 1) == 0)
                        b |= PlayerInput.ShootCheck;
                    shooting = false;
                    // skate a little towards them so the pass isn't from a standstill facing the wrong way
                    target = s.Players[mate].Pos;
                }
                // a net out on the ice: from beside or behind it, skate round to the front first (and don't shoot into its side)
                if (shooting && !banked && net != null && net.HasFacing)
                {
                    // the map says which way the net opens: go round to that side
                    var f = net.Facing;
                    var off = pos - attack;
                    if (FixVec2.Dot(off, f) < Fix.Two)
                    {
                        var across = Across(sim.Map, net, attack);
                        var side = FixVec2.Dot(off, across) >= Fix.Zero ? Fix.One : -Fix.One;
                        target = attack + f * Fix.FromInt(5) + across * (side * Fix.FromInt(4));
                        aim = FixVec2.Zero;
                        aimed = false;
                    }
                }
                else if (shooting && !banked && (dir > Fix.Zero ? pos.X > attack.X - Fix.FromInt(2) : pos.X < attack.X + Fix.FromInt(2)))
                {
                    target = new FixVec2(attack.X - dir * Fix.FromInt(5), pos.Y >= Fix.Zero ? Fix.FromInt(5) : Fix.FromInt(-5));
                    aim = FixVec2.Zero;
                    aimed = false;
                }
                // a wall between us and the goal: follow the ice round it (the way round is worked out below), don't shoot yet
                if (shooting && blocked)
                {
                    if (sim.Map.Route.Count > 1) target = AlongRoute(sim.Map, pos, target);
                    aim = FixVec2.Zero;
                    aimed = false;
                }
                // a quick shot instead of charging: close in on the net, an opponent closing on us, or a card that makes
                // quick shots the better ones (Power Shot, Invisible Shot) - only with a clear lane and lined up
                var dist = toGoal.Length;
                var quickCard = me.Stats.QuickShotFull > 0 || me.Stats.GhostShot > 0;
                var quick = shooting && !covered && !blocked && aimed
                            && (dist < Fix.FromInt(10) || (OpponentNear(s, i, Fix.FromInt(4)) && dist < range + Fix.FromInt(4)) || (quickCard && dist < range + Fix.FromInt(6)));
                if (quick && (s.Tick & 1) == 0) { b |= PlayerInput.ShootCheck; shooting = false; }
                if (shooting)
                {
                    // (a bank shot goes the long way round: well charged)
                    var ready = aimed && me.Charge > (banked ? Fix.Ratio(1, 2) : Fix.Ratio(3, 10)) && (toGoal.Length < range || me.Charge >= Fix.One);
                    // charging starts on a press, so if it hasn't started, let go for a tick and press again
                    if (!ready && (me.Charge > Fix.Zero || (s.Tick & 1) == 0)) b |= PlayerInput.ChargeBrake;
                }
            }
            else if (rockHeld >= 0)
            {
                // carrying a Swap rock: skate toward the attack goal and shoot it (don't hold it forever)
                target = attack;
                aim = (attack - pos).Normalized;
                if (FixVec2.Dot(me.Facing, aim) > Fix.Ratio(9, 10) && (s.Tick & 1) == 0) b |= PlayerInput.ShootCheck;
            }
            else if (s.Carrier >= 0 && s.Players[s.Carrier].Team == me.Team)
            {
                // a teammate has it: get open for a pass, up by the net they're attacking (one each side of it), on
                // whichever side has fewer opponents near and a clear lane from the carrier (on a bent rink: further along the ice)
                target = OpenSpot(sim, s, i, attack, dir, wobble);
                if (sim.Map.Route.Count > 1) target = RoutePart(sim.Map, s.Players[s.Carrier].Pos, me.Team == 0 ? sim.Map.Route.Count - 1 : 0, Fix.Ratio(3, 5) + wobble * Fix.Ratio(1, 10));
                // (brain 5) three or more a side and nobody else back: stay back, so a lost puck isn't a free run at our net
                if (brain >= 5 && sim.Map.Route.Count <= 1 && TeamSize(s, me.Team) >= 3 && LastBack(sim, s, i, defend))
                    target = Defend(sim, s, i, defend, attack, wobble);
            }
            else if (Chases(sim, s, i))
            {
                target = s.PuckPos;
                // where the puck will be: a loose one, the first spot on its path we can get to in time; someone
                // carrying it, where they're skating to
                if (smart)
                {
                    Fix eta;
                    if (s.Carrier < 0) target = Intercept(sim, s, me, out eta);
                    else
                    {
                        var c = s.Players[s.Carrier];
                        eta = Fix.Min(TimeTo(sim, me, c.Pos), Fix.Ratio(2, 5));
                        target = c.Pos + c.Vel * eta;
                    }
                }
                var gap = (s.PuckPos - pos).SqrLength;
                var close = gap < Fix.FromInt(9);
                if (s.Carrier >= 0 && close && me.DashCharge >= Fix.One) b |= PlayerInput.ShootCheck;
                // a long way to go: hold dash to chain dashes there, along the way we're skating. Going after a carrier,
                // only from further out, so there's a check ready (or nearly) when we arrive
                var far = s.Carrier >= 0 ? Fix.FromInt(64) : Fix.FromInt(25);
                if (gap > far && me.DashCharge >= Fix.One) b |= (byte)(PlayerInput.ShootCheck | PlayerInput.DashMove);
            }
            else if (s.Carrier < 0 && SupportRank(sim, s, i) == 0 && sim.Map.Route.Count <= 1
                     && FixVec2.Dot(s.PuckPos - (attack + defend) * Fix.Half, attack - defend) > Fix.Zero
                     && !(brain >= 5 && LastBack(sim, s, i, defend)))
            {
                // a loose puck up in their half and a teammate going for it: push up ready for the pass, not back
                target = OpenSpot(sim, s, i, attack, dir, wobble);
            }
            else if (sim.BotBrain[me.Team & 1] >= 4 && sim.Map.Route.Count <= 1)
            {
                target = Defend(sim, s, i, defend, attack, wobble);
                if (s.Carrier >= 0 && s.Players[s.Carrier].Team != me.Team
                    && (s.Players[s.Carrier].Pos - pos).SqrLength < Fix.FromInt(4) && me.DashCharge >= Fix.One)
                    b |= PlayerInput.ShootCheck;
            }
            else
            {
                // hang back between the puck and our goal (on a bent rink: along the ice, not through the walls)
                target = defend + (s.PuckPos - defend) * (Fix.Ratio(1, 2) + wobble * Fix.Ratio(1, 10));
                if (sim.Map.Route.Count > 1) target = RoutePart(sim.Map, s.PuckPos, me.Team == 0 ? 0 : sim.Map.Route.Count - 1, Fix.Ratio(3, 5) + wobble * Fix.Ratio(1, 10));
                if (s.Carrier >= 0 && s.Players[s.Carrier].Team != me.Team
                    && (s.Players[s.Carrier].Pos - pos).SqrLength < Fix.FromInt(4) && me.DashCharge >= Fix.One)
                    b |= PlayerInput.ShootCheck;
            }

            // (brain 5) Wavedash: open ice ahead and a long way to go with the puck: a tiny charged shot just ahead, then
            // dash onto it. Picking it up gives the dashes back, so they never run out.
            if (brain >= 5 && CanWavedash(sim, me) && mateHeld < 0 && rockHeld < 0)
            {
                if (s.Carrier == i && me.Charge < Fix.Ratio(1, 10) && me.DashCharge >= Fix.One && me.Stun <= Fix.Zero)
                {
                    var way = target - pos;
                    var lead = me.Facing * Fix.FromInt(6);
                    if (way.SqrLength > Fix.FromInt(36) && FixVec2.Dot(me.Facing, way.Normalized) > Fix.Ratio(9, 10)
                        && (attack - pos).SqrLength > Fix.FromInt(324) && !OpponentNear(s, i, Fix.FromInt(6))
                        && !sim.Map.Blocked(pos, pos + lead) && LaneClear(s, pos, pos + lead, me.Team, Fix.FromInt(2)))
                    {
                        // a tap: charge for a tick, let go the next (the slowest charged shot there is)
                        b = me.Charge > Fix.Zero ? (byte)0 : PlayerInput.ChargeBrake;
                        aim = way.Normalized;
                    }
                }
                else if (s.Carrier < 0 && s.PassFrom == i && s.PuckVel.SqrLength < Fix.FromInt(225)
                         && (s.PuckPos - pos).SqrLength < Fix.FromInt(25) && me.Stun <= Fix.Zero)
                {
                    // our own tap, just ahead: dash onto it once it can be picked up again (by the time the dash gets there)
                    target = s.PuckPos + s.PuckVel * Fix.Ratio(1, 10);
                    aim = FixVec2.Zero;
                    b = me.DashCharge >= Fix.One && me.NoPickup <= Fix.Ratio(1, 20) ? (byte)(PlayerInput.ShootCheck | PlayerInput.DashMove) : (byte)0;
                }
            }

            // utility cards: shockwave when foes are close; go invisible with the puck; Puck Gun aims at a carrier and fires
            if (me.Stats.Shockwave > 0)
            {
                // hold it until it's just big enough to reach the nearest foe (one that's close), then let go
                var nearest = Fix.FromInt(1000);
                foreach (var q in s.Players)
                    if (q.Team != me.Team) nearest = Fix.Min(nearest, (q.Pos - pos).Length);
                var want = nearest + sim.T.PlayerRadius;
                if (me.ShockHold > Fix.Zero)
                {
                    if (want <= sim.T.ShockMax && sim.ShockRadius(me.ShockHold) < want) b |= PlayerInput.Utility;
                }
                else if (nearest < Fix.FromInt(4) && (s.Tick & 1) == 0) b |= PlayerInput.Utility;
            }
            if (s.Carrier == i && me.Stats.Invisibility > 0 && me.InvisCooldown <= Fix.Zero && (s.Tick & 1) == 0) b |= PlayerInput.Utility;
            // Counter: just before something from the other team lands (a check coming in, a hard shot on its way, a
            // shockwave about to go off within reach)
            // (not every time, and not always in time: about 45 % of threats, sometimes pressed too early so it's over first)
            if (me.Stats.Counter > 0 && me.CounterCooldown <= Fix.Zero && me.CounterTime <= Fix.Zero)
            {
                var block = s.Tick / 30;
                if (Roll(block, i + 7) % 100 < 45 && Incoming(sim, s, i, Fix.Ratio(8 + (int)(Roll(block, i + 99) % 40), 100))) b |= PlayerInput.Utility;
            }
            // Smash: flying at the boards from a check, a bot tries to tech about 40 % of the time, pressing brake
            // 0.06-0.3 s before it hits (so the later presses run out before it gets there)
            if (me.SmashFlight > Fix.Zero && me.Vel.SqrLength > Fix.FromInt(64) && Roll(me.SmashHits, i + 3) % 100 < 40)
            {
                var lead = Fix.Ratio(6 + (int)(Roll(me.SmashHits, i + 51) % 25), 100);
                if (sim.Map.Blocked(me.Pos, me.Pos + me.Vel * lead)) b |= PlayerInput.ChargeBrake;
            }
            // Swap: bots wait SwapBotCooldown between uses. Throw when a foe is ahead; teleport when the rock is usefully far.
            if (me.Stats.Swap > 0 && me.SwapCooldown <= Fix.Zero && rockHeld < 0)
            {
                var hasRock = false;
                Rock rock = default(Rock);
                foreach (var rk in s.Rocks) if (rk.Owner == i) { hasRock = true; rock = rk; break; }
                if (!hasRock)
                {
                    var foeAhead = false;
                    foreach (var q in s.Players)
                    {
                        if (q.Team == me.Team) continue;
                        var to = q.Pos - pos;
                        if (to.SqrLength < Fix.FromInt(100) && FixVec2.Dot(to.Normalized, me.Facing) > Fix.Half) { foeAhead = true; break; }
                    }
                    if (foeAhead && (s.Tick & 7) == 0) b |= PlayerInput.Utility;
                }
                else
                {
                    var d2 = (rock.Pos - pos).SqrLength;
                    // swap when the rock is clearly away and closer to the attack goal than we are (or very far)
                    if (d2 > Fix.FromInt(25) && (s.Tick & 7) == 0
                        && ((rock.Pos - attack).SqrLength < (pos - attack).SqrLength || d2 > Fix.FromInt(64)))
                        b |= PlayerInput.Utility;
                }
            }
            // Slot Machine: give it a spin now and then (about every 2 s) when it's free
            if (me.Stats.SlotMachine > 0 && me.SlotSpin <= Fix.Zero && me.SlotPrizeTime <= Fix.Zero && me.SlotWait <= Fix.Zero
                && (s.Tick + i * 29) % 240 == 0)
                b |= PlayerInput.Utility;
            // Portal Gun: now and then (about every 3 s), a portal wherever we're facing, until both are up
            if (me.Stats.PortalGun > 0 && me.PortalCooldown <= Fix.Zero && s.Carrier != i && (s.Tick + i * 37) % 360 == 0)
            {
                var mine = 0;
                foreach (var po in s.Portals) if (po.Owner == i) mine++;
                if (mine < 2) b |= PlayerInput.Utility;
            }
            if (me.Stats.PuckGun > 0 && me.GunCooldown <= Fix.Zero && s.Carrier >= 0 && s.Players[s.Carrier].Team != me.Team)
            {
                var to = s.Players[s.Carrier].Pos - pos;
                if (to.SqrLength < Fix.FromInt(144))
                {
                    aim = to.Normalized;
                    if (FixVec2.Dot(me.Facing, aim) > Fix.Ratio(95, 100) && (s.Tick & 1) == 0) b |= PlayerInput.Utility; // the utility button fires the Puck Gun
                }
            }

            // never aim for a spot inside a net (a defender hanging back with the puck behind their net): in front of it
            target = OutOfNets(sim, target);
            // on a bent rink, anywhere we can't see straight to: go by the ice
            if (s.Carrier != i && sim.Map.Route.Count > 1 && sim.Map.Blocked(pos, target)) target = AlongRoute(sim.Map, pos, target);
            // walls out on the ice, or a net, in the way: the way round them
            if (sim.Map.Route.Count <= 1) target = Steer(sim, pos, target); // (bent rinks: the route)

            var m = Unstick(sim, s, me, target - pos);
            return new PlayerInput { MoveX = Axis(m.X), MoveY = Axis(m.Y), AimX = Axis(aim.X), AimY = Axis(aim.Y), Buttons = b };
        }

        /// <summary>
        /// Free play's Bump behaviour: skate at the nearest person (one on the other team first) and check them when
        /// close, so they can practise taking hits and countering. Nobody to go after: stay put.
        /// </summary>
        private static PlayerInput Bump(Simulation sim, GameState s, int i)
        {
            var me = s.Players[i];
            var pos = me.Pos;
            var who = Person(s, i);
            if (who < 0) return default(PlayerInput);
            var them = s.Players[who];
            var best = (them.Pos - pos).SqrLength;
            // where they'll be in a moment (not where they were), like a chaser going after a carrier
            var eta = Fix.Min(TimeTo(sim, me, them.Pos), Fix.Ratio(2, 5));
            var target = them.Pos + them.Vel * eta;
            var aim = (them.Pos - pos).Normalized;
            if (aim.SqrLength.Raw <= 0) aim = me.Facing;
            byte b = 0;
            // close enough with a check ready: check them; a long way off: chain dashes to get there
            if (best < Fix.FromInt(9) && me.DashCharge >= Fix.One) b |= PlayerInput.ShootCheck;
            else if (best > Fix.FromInt(64) && me.DashCharge >= Fix.One) b |= (byte)(PlayerInput.ShootCheck | PlayerInput.DashMove);
            target = OutOfNets(sim, target);
            if (sim.Map.Route.Count > 1 && sim.Map.Blocked(pos, target)) target = AlongRoute(sim.Map, pos, target);
            if (sim.Map.Route.Count <= 1) target = Steer(sim, pos, target);
            var m = Unstick(sim, s, me, target - pos);
            return new PlayerInput { MoveX = Axis(m.X), MoveY = Axis(m.Y), AimX = Axis(aim.X), AimY = Axis(aim.Y), Buttons = b };
        }

        /// <summary>
        /// The person a free play bot practises with: the nearest one on the other team (else on its own), not knocked
        /// out; -1 if there's nobody. A dead heat is a coin toss, so no slot is favoured.
        /// </summary>
        private static int Person(GameState s, int i)
        {
            var me = s.Players[i];
            var who = -1;
            var best = Fix.Zero;
            var bestFoe = false;
            for (var j = 0; j < s.Players.Length; j++)
            {
                var q = s.Players[j];
                if (j == i || q.Bot || q.OutTime > Fix.Zero) continue;
                var foe = q.Team != me.Team;
                var d = (q.Pos - me.Pos).SqrLength;
                if (who < 0 || (foe && !bestFoe) || (foe == bestFoe && (d < best || (d == best && (s.NextRandom() & 1u) == 0u))))
                {
                    who = j; best = d; bestFoe = foe;
                }
            }
            return who;
        }

        /// <summary>
        /// Free play's Shoot at player behaviour: get the puck and fire it at the person, over and over, so they can
        /// practise catching, blocking and Countering shots. The bot nearest the loose puck goes for it (the rest wait
        /// round the person, ready for their turn); if the person keeps it, the bot comes and takes it back.
        /// </summary>
        private static PlayerInput ShootAt(Simulation sim, GameState s, int i)
        {
            var me = s.Players[i];
            var pos = me.Pos;
            var who = Person(s, i);
            if (who < 0) return default(PlayerInput);
            var them = s.Players[who];
            var to = them.Pos - pos;
            var dist = to.Length;
            var aim = to.Normalized;
            if (aim.SqrLength.Raw <= 0) aim = me.Facing;
            var target = pos;
            byte b = 0;
            if (s.Carrier == i)
            {
                // from 8 to 16 away: closer in, further out, or stand and fire
                if (dist > Fix.FromInt(16)) target = them.Pos;
                else if (dist < Fix.FromInt(8)) target = pos - aim * Fix.FromInt(4);
                var lined = FixVec2.Dot(me.Facing, aim) > Fix.Ratio(97, 100);
                var ready = lined && dist <= Fix.FromInt(18) && me.Charge > Fix.Ratio(2, 5);
                // charging starts on a press: let go for a tick and press again if it hasn't
                if (!ready && (me.Charge > Fix.Zero || (s.Tick & 1) == 0)) b |= PlayerInput.ChargeBrake;
            }
            else if (s.Carrier >= 0 && !s.Players[s.Carrier].Bot)
            {
                // the person (or another) is keeping it: go and take it back
                var c = s.Players[s.Carrier];
                var eta = Fix.Min(TimeTo(sim, me, c.Pos), Fix.Ratio(2, 5));
                target = c.Pos + c.Vel * eta;
                aim = (c.Pos - pos).Normalized;
                if ((c.Pos - pos).SqrLength < Fix.FromInt(9) && me.DashCharge >= Fix.One) b |= PlayerInput.ShootCheck;
            }
            else if (s.Carrier < 0 && NearestBot(s, i))
            {
                Fix eta;
                target = Intercept(sim, s, me, out eta);
                aim = FixVec2.Zero;
                if ((s.PuckPos - pos).SqrLength > Fix.FromInt(25) && me.DashCharge >= Fix.One) b |= (byte)(PlayerInput.ShootCheck | PlayerInput.DashMove);
            }
            else
            {
                // waiting a turn: a spot 12 away from the person, spread round them by slot
                var k = (int)(Roll(i, 5) % 8u);
                var side = new FixVec2(Fix.FromInt(k == 0 || k == 1 || k == 7 ? 1 : k == 3 || k == 4 || k == 5 ? -1 : 0),
                                       Fix.FromInt(k >= 1 && k <= 3 ? 1 : k >= 5 ? -1 : 0)).Normalized;
                target = them.Pos + side * Fix.FromInt(12);
                if (!sim.Map.Inside(target)) target = them.Pos - aim * Fix.FromInt(12);
            }
            target = OutOfNets(sim, target);
            if (sim.Map.Route.Count > 1 && sim.Map.Blocked(pos, target)) target = AlongRoute(sim.Map, pos, target);
            if (sim.Map.Route.Count <= 1) target = Steer(sim, pos, target);
            var m = Unstick(sim, s, me, target - pos);
            return new PlayerInput { MoveX = Axis(m.X), MoveY = Axis(m.Y), AimX = Axis(aim.X), AimY = Axis(aim.Y), Buttons = b };
        }

        /// <summary>Is <paramref name="i"/> the bot nearest the puck? (Ties go to the lower slot.)</summary>
        private static bool NearestBot(GameState s, int i)
        {
            var mine = (s.Players[i].Pos - s.PuckPos).SqrLength;
            for (var j = 0; j < s.Players.Length; j++)
            {
                if (j == i || !s.Players[j].Bot || s.Players[j].OutTime > Fix.Zero) continue;
                var d = (s.Players[j].Pos - s.PuckPos).SqrLength;
                if (d < mine || (d == mine && j < i)) return false;
            }
            return true;
        }

        /// <summary>Does picking up the puck give <paramref name="me"/> their dashes back (the Wavedash card, or the match rule)?</summary>
        private static bool CanWavedash(Simulation sim, PlayerState me) { return me.Stats.Wavedash > 0 || sim.T.WavedashForAll; }

        /// <summary>How many players are on <paramref name="team"/> (knocked out or not).</summary>
        private static int TeamSize(GameState s, int team)
        {
            var n = 0;
            foreach (var q in s.Players) if (q.Team == team) n++;
            return n;
        }

        /// <summary>
        /// (brain 5) Is <paramref name="i"/> the one who should stay back? Nobody else on the team (a person counts) is
        /// between the puck and our net, apart from whoever has it or is going for it, who's nearer our net than us.
        /// </summary>
        private static bool LastBack(Simulation sim, GameState s, int i, FixVec2 defend)
        {
            var me = s.Players[i];
            var puck = (s.PuckPos - defend).SqrLength;
            var mine = (me.Pos - defend).SqrLength;
            for (var j = 0; j < s.Players.Length; j++)
            {
                var q = s.Players[j];
                if (j == i || q.Team != me.Team || q.OutTime > Fix.Zero || q.HeldBy >= 0 || j == s.Carrier) continue;
                if (Simulation.DriverOf(s, j) < 0 && Chases(sim, s, j)) continue;
                var d = (q.Pos - defend).SqrLength;
                if (d < puck && (d < mine || (d == mine && j < i))) return false;
            }
            return true;
        }

        /// <summary>
        /// Team Vote: hover follows whatever most humans on the team are on (a locked pick, else their hover). Pick
        /// only locks once a human has locked — otherwise the bot's cursor would freeze on the first card looked at
        /// (online spectators watch those cursors). If no human is on this team, or Team Vote is off: take the
        /// strongest card by tier (first on a tie).
        /// </summary>
        private static void PickCard(Simulation sim, GameState s, int i, PlayerState me, out byte hover, out byte pick)
        {
            hover = 0;
            pick = 0;
            if (me.Offer.Length == 0 || me.Picked >= 0 || sim.Cards == null) return;
            if (me.PickHeld) return; // new cards: let go of the last pick first (see PlayerState.PickHeld)
            if (sim.T.TeamVote && me.PickKind == 0)
            {
                var humans = false;
                var anyLocked = false;
                var votes = new int[me.Offer.Length];
                var anyLook = false;
                foreach (var p in s.Players)
                {
                    if (p.Team != me.Team || p.Offer.Length == 0 || p.Bot) continue;
                    // someone who took a card that was only in their hand (one a team) isn't in the vote
                    if (p.Picked >= 0 && System.Array.IndexOf(me.Offer, p.Picked) < 0) continue;
                    humans = true;
                    var idx = -1;
                    if (p.Picked >= 0) { idx = System.Array.IndexOf(me.Offer, p.Picked); anyLocked = true; }
                    else if (p.Hover >= 1 && p.Hover <= me.Offer.Length) idx = p.Hover - 1;
                    if (idx < 0) continue;
                    votes[idx]++;
                    anyLook = true;
                }
                if (humans)
                {
                    if (!anyLook) return; // wait for a human teammate to look / lock
                    var best = 0;
                    for (var k = 1; k < votes.Length; k++) if (votes[k] > votes[best]) best = k;
                    hover = (byte)(best + 1);
                    if (anyLocked) pick = hover; // lock with them; stay on hover-only until then
                    return;
                }
                // no human on this team: pick by tier like a normal bot pick
            }
            // the best card by tier, but not always: a tier is worth 10, each bot leans its own way on each card (up to
            // 14, so a card a tier lower sometimes wins), and every copy already held counts 6 against more of the same
            // (the same on every PC: from the hand, the player and how many cards they have)
            var seed = me.Cards.Length * 131 + me.Rerolls * 977;
            foreach (var id in me.Offer) seed = seed * 31 + id;
            var tier = 0;
            var bestScore = 0;
            for (var k = 0; k < me.Offer.Length; k++)
            {
                var id = me.Offer[k];
                var held = 0;
                foreach (var c in me.Cards) if (c == id) held++;
                var score = -10 * (int)sim.Cards.Cards[id].Tier + (int)(Roll(seed + id * 7, i + 1) % 15u) - 6 * held;
                if (k == 0 || score > bestScore) { tier = k; bestScore = score; }
            }
            // a moment to look them over first (the highlight steps along the cards, then settles on the one it'll take);
            // again after a New Hand re-roll
            // (catching up after joining part-way, nobody's watching: straight away)
            var since = sim.T.PickTime - s.PhaseTime;
            var wait = sim.T.BotPickDelay * Fix.FromInt(1 + System.Math.Max(0, me.Rerolls));
            if (s.Phase == Phase.Picking && since < wait)
            {
                var settle = wait - Fix.Ratio(1, 2);
                var step = (since * Fix.FromInt(10) / Fix.FromInt(3)).FloorToInt(); // a card every 0.3 s
                hover = since >= settle ? (byte)(tier + 1) : (byte)(System.Math.Max(0, step) % me.Offer.Length + 1);
                return;
            }
            hover = pick = (byte)(tier + 1);
        }

        /// <summary>How far out from a net's goal box its walls (and a player against them) reach.</summary>
        private static Fix NetClear(Simulation sim) { return sim.T.WallThickness + sim.T.PlayerRadius + Fix.Ratio(7, 10); }

        /// <summary>A spot inside (or right up against) a net that opens one way: moved out in front of its mouth instead.</summary>
        private static FixVec2 OutOfNets(Simulation sim, FixVec2 at)
        {
            foreach (var g in sim.Map.Goals)
            {
                if (!g.HasFacing || !g.Touches(at, sim.T.WallThickness + sim.T.PlayerRadius)) continue;
                var centre = new FixVec2((g.Min.X + g.Max.X) / 2, (g.Min.Y + g.Max.Y) / 2);
                var half = FixVec2.Dot(g.Max - centre, new FixVec2(Fix.Abs(g.Facing.X), Fix.Abs(g.Facing.Y)));
                return centre + g.Facing * (half + NetClear(sim));
            }
            return at;
        }

        /// <summary>
        /// A net (out on the ice) in the way to <paramref name="target"/>: head for whichever corner round it gets there
        /// soonest, that we can skate to in a straight line. Only nets count (a bend in the boards is the route's job), and
        /// a tie goes to the corner on our side of the net, so both teams choose alike on a mirrored rink.
        /// </summary>
        private static FixVec2 RoundNets(Simulation sim, FixVec2 pos, FixVec2 target)
        {
            var best = target;
            var bestCost = Fix.FromInt(100000);
            var clear = NetClear(sim);
            foreach (var g in sim.Map.Goals)
            {
                if (!g.HasFacing || !CrossesBox(pos, target, g.Min - new FixVec2(sim.T.WallThickness, sim.T.WallThickness), g.Max + new FixVec2(sim.T.WallThickness, sim.T.WallThickness))) continue;
                var centre = (g.Min + g.Max) * Fix.Half;
                for (var k = 0; k < 4; k++)
                {
                    var c = new FixVec2((k & 1) == 0 ? g.Min.X - clear : g.Max.X + clear, (k & 2) == 0 ? g.Min.Y - clear : g.Max.Y + clear);
                    if (!sim.Map.Inside(c) || sim.Map.Blocked(pos, c)) continue;
                    var cost = (c - pos).Length + (target - c).Length + (sim.Map.Blocked(c, target) ? Fix.FromInt(20) : Fix.Zero)
                               - FixVec2.Dot(pos - centre, c - centre) / Fix.FromInt(1000); // (the tie-break)
                    if (cost < bestCost) { bestCost = cost; best = c; }
                }
            }
            // already at that corner: carry on to the target (the next corner takes over once it's blocked again)
            return (best - pos).SqrLength < Fix.Ratio(1, 4) ? target : best;
        }

        /// <summary>
        /// Where to skate for, to get to <paramref name="target"/> (an open rink, no route): straight there if nothing's
        /// in the way; round any walls out on the ice by the shortest way (<see cref="BotPaths"/>); else round a net.
        /// </summary>
        private static FixVec2 Steer(Simulation sim, FixVec2 pos, FixVec2 target)
        {
            var paths = BotPaths.For(sim.Map, sim.T);
            if (paths.Active)
            {
                target = paths.OutOfIslands(target);
                FixVec2 way;
                var found = paths.Way(pos, target, out way);
                if (found == 0) return target;
                if (found > 0)
                {
                    // (a waypoint right beside us: still at full speed, not easing off as if we'd arrived)
                    var to = way - pos;
                    if (to.SqrLength < Fix.One && to.SqrLength.Raw > 0) way = pos + to.Normalized;
                    return way;
                }
            }
            return sim.Map.Blocked(pos, target) ? RoundNets(sim, pos, target) : target;
        }

        /// <summary>
        /// Would a puck (this <paramref name="lane"/> wide) from <paramref name="a"/> to <paramref name="b"/> hit a wall
        /// on the way? Any wall crossed; on a rink with walls out on the ice, clipping one counts too.
        /// </summary>
        private static bool WallInTheWay(Simulation sim, FixVec2 a, FixVec2 b, Fix lane)
        {
            if (sim.Map.Blocked(a, b)) return true;
            if (sim.Map.Route.Count > 1) return false;
            var paths = BotPaths.For(sim.Map, sim.T);
            return paths.Active && paths.ShotBlocked(a, b, lane);
        }

        /// <summary>
        /// The move stick, from the way to where we're going: at most full. Stuck (pushing into a wall and hardly
        /// moving, nobody knocking us about): slide along the wall instead, the way that's nearer where we're going,
        /// and a little off it. Only looks at the moment, so nothing extra is kept between ticks.
        /// </summary>
        private static FixVec2 Unstick(Simulation sim, GameState s, PlayerState me, FixVec2 m)
        {
            var far = m.SqrLength > Fix.One;
            var to = me.Pos + m;
            if (far) m = m.Normalized;
            if (!far || s.Phase != Phase.Play || me.Vel.SqrLength > Fix.Ratio(9, 4) || me.Stun > Fix.Zero || me.HeldBy >= 0) return m;
            if (!sim.Map.Blocked(me.Pos, to)) return m; // (where we're going is on our side of the wall: pushing on is fine)
            var touch = sim.T.WallThickness * Fix.Half + sim.RadiusOf(me) + Fix.Ratio(1, 5);
            var best = touch * touch;
            var wall = me.Pos;
            var hit = false;
            foreach (var w in sim.Map.Segments)
            {
                if (w.FarFrom(me.Pos, touch)) continue;
                var q = BotPaths.Closest(me.Pos, w.A, w.B);
                var d = (me.Pos - q).SqrLength;
                if (d < best) { best = d; wall = q; hit = true; }
            }
            if (!hit) return m;
            var off = (me.Pos - wall).Normalized;
            if (off.SqrLength.Raw <= 0 || FixVec2.Dot(m, off) > -Fix.Ratio(3, 10)) return m; // (not pushing into it)
            var along = new FixVec2(-off.Y, off.X);
            var lean = FixVec2.Dot(along, m);
            // (dead straight at it: the upper way, the same for both teams on a mirrored rink)
            if (lean < Fix.Zero || (lean == Fix.Zero && along.Y < Fix.Zero)) along = -along;
            return (along * Fix.Ratio(9, 10) + off * Fix.Ratio(2, 5)).Normalized;
        }

        /// <summary>Does the straight line from <paramref name="a"/> to <paramref name="b"/> pass through the box?</summary>
        private static bool CrossesBox(FixVec2 a, FixVec2 b, FixVec2 lo, FixVec2 hi)
        {
            Fix t0 = Fix.Zero, t1 = Fix.One;
            var d = b - a;
            for (var axis = 0; axis < 2; axis++)
            {
                var p = axis == 0 ? a.X : a.Y;
                var v = axis == 0 ? d.X : d.Y;
                var mn = axis == 0 ? lo.X : lo.Y;
                var mx = axis == 0 ? hi.X : hi.Y;
                if (v.Raw == 0) { if (p < mn || p > mx) return false; continue; }
                var ta = (mn - p) / v;
                var tb = (mx - p) / v;
                if (ta > tb) { var x = ta; ta = tb; tb = x; }
                t0 = Fix.Max(t0, ta);
                t1 = Fix.Min(t1, tb);
                if (t0 > t1) return false;
            }
            return true;
        }

        /// <summary>The goal a player on <paramref name="team"/> shoots at.</summary>
        private static GoalDef AttackGoal(MapDef map, int team)
        {
            foreach (var g in map.Goals) if (g.Team == 1 - team) return g;
            return null;
        }

        /// <summary>
        /// Along the mouth of a net that says which way it opens (its middle at <paramref name="centre"/>): the way
        /// that leans towards the puck's spot, so on a rink that's a mirror image of itself the two nets' "across"
        /// mirror each other and neither team is favoured.
        /// </summary>
        private static FixVec2 Across(MapDef map, GoalDef net, FixVec2 centre)
        {
            var across = new FixVec2(-net.Facing.Y, net.Facing.X);
            return FixVec2.Dot(across, map.PuckSpot - centre) < Fix.Zero ? -across : across;
        }

        /// <summary>
        /// A teammate further towards the goal than us, with a clear line and no opponent sitting on them: pass to
        /// them. -1 if nobody's open.
        /// </summary>
        /// <summary>
        /// An open teammate to pass to, or -1: a clear lane to them, nobody marking them, within a pass's reach.
        /// Normally only someone further up the ice; with the net <paramref name="covered"/>, anyone who has a clear
        /// shot of their own (that's the point of the pass). A teammate with a clear shot is preferred.
        /// </summary>
        private static int PassTo(Simulation sim, GameState s, int i, FixVec2 attack, FixVec2 defend, bool covered = false, bool pressured = false)
        {
            var me = s.Players[i];
            var myProg = FixVec2.Dot(me.Pos - defend, attack - defend);
            var lane = sim.T.PlayerRadius + sim.T.PuckRadius - Fix.Ratio(15, 100); // a pass can squeeze past a little closer than a shot
            var best = -1;
            var bestScore = Fix.Zero;
            // (brain 5) near our own net: only passes that go up the ice, and none across the front of our net (a
            // teammate, a person most of all, who misses it there gives the other team a goal, or scores one for them)
            var ahead = attack - defend;
            var deep = sim.BotBrain[me.Team & 1] >= 5 && sim.Map.Route.Count <= 1 // (a bent rink: "up the ice" isn't a straight line)
                       && ((me.Pos - defend).SqrLength < Fix.FromInt(196) || myProg * Fix.FromInt(10) < ahead.SqrLength * Fix.FromInt(3));
            for (var j = 0; j < s.Players.Length; j++)
            {
                if (j == i || s.Players[j].Team != me.Team) continue;
                var them = s.Players[j];
                if (deep)
                {
                    if (FixVec2.Dot(them.Pos - me.Pos, ahead) < ahead.Length * Fix.FromInt(3)) continue;
                    var lineTo = them.Pos - me.Pos;
                    if (Near(me.Pos, lineTo, lineTo.SqrLength, defend, Fix.FromInt(5))) continue;
                }
                if (them.HeldBy >= 0 || them.TossTime > Fix.Zero || them.OutTime > Fix.Zero) continue;
                var prog = FixVec2.Dot(them.Pos - defend, attack - defend);
                var shot = LaneClear(s, them.Pos, attack, me.Team, lane);
                // not ahead of us (level, or a little back, is fine to keep it moving) / with the net covered, no shot either
                // (under pressure, any open teammate will do: a pass back to get out of trouble)
                if (!pressured && (covered ? !shot || prog <= myProg - Fix.FromInt(4) : prog <= myProg - Fix.FromInt(3))) continue;
                // not straight back to whoever just passed it to us, unless we're under pressure (no ping-pong)
                if (j == s.Touch2 && !pressured && !covered) continue;
                if (WallInTheWay(sim, me.Pos, them.Pos, sim.T.PuckRadius)) continue; // a wall in the way
                if ((them.Pos - me.Pos).SqrLength < Fix.FromInt(4)) continue; // too close
                if ((them.Pos - me.Pos).SqrLength > Fix.FromInt(484)) continue; // too far for a pass (22)
                if (!LaneClear(s, me.Pos, them.Pos, me.Team, lane)) continue; // it would be picked off
                // an opponent right on them: not open
                if (OpponentWithin(s, them.Pos, me.Team, Fix.Ratio(8, 5))) continue;
                var score = prog + (shot ? Fix.FromInt(20) : Fix.Zero) - (them.Pos - attack).Length / 2;
                if (best < 0 || score > bestScore) { best = j; bestScore = score; }
            }
            return best;
        }

        /// <summary>
        /// No opponent (or opponent's pylon) within <paramref name="width"/> of the straight line from
        /// <paramref name="from"/> to <paramref name="to"/> — a shot or pass along it would get through.
        /// </summary>
        /// <summary>
        /// A bank shot for carrier <paramref name="i"/> at <paramref name="spot"/> (in the net): off a straight stretch of
        /// wall, both legs clear of walls and of the other team. The puck bounces off a wall face (half its thickness out)
        /// at its radius, keeping its speed along the wall and losing some across it (PuckWallBounce), so it's aimed at
        /// the spot mirrored across that line, as far behind it as the spot is in front divided by the bounce. The
        /// shortest that works: the way to aim and how far the puck goes.
        /// </summary>
        private static bool BankShot(Simulation sim, GameState s, int i, FixVec2 spot, out FixVec2 aim, out Fix length)
        {
            aim = FixVec2.Zero;
            length = Fix.Zero;
            var me = s.Players[i];
            var pos = me.Pos;
            var T = sim.T;
            var off = T.WallThickness * Fix.Half + T.PuckRadius;
            var bounce = Fix.Max(Fix.Ratio(1, 5), T.PuckWallBounce);
            var lane = T.PlayerRadius + T.PuckRadius;
            var found = false;
            foreach (var seg in sim.Map.Segments)
            {
                var d = seg.B - seg.A;
                var len = d.Length;
                if (len < Fix.FromInt(3)) continue; // (short bits: corners and curves)
                var tdir = d / len;
                var n = new FixVec2(-tdir.Y, tdir.X);
                // the normal that points at us; we and the spot both in front of the wall
                var hp = FixVec2.Dot(pos - seg.A, n);
                if (hp < Fix.Zero) { n = -n; hp = -hp; }
                var hs = FixVec2.Dot(spot - seg.A, n);
                if (hp <= off + Fix.Ratio(1, 2) || hs <= off) continue;
                // the line the puck's middle bounces off, and the spot's image behind it
                var a0 = seg.A + n * off;
                var image = spot - n * (hs - off) - n * ((hs - off) / bounce);
                // where the line from us to the image meets the bounce line
                var dirv = image - pos;
                var den = FixVec2.Dot(dirv, n);
                if (den >= Fix.Zero) continue;
                var u = FixVec2.Dot(a0 - pos, n) / den;
                if (u <= Fix.Zero || u >= Fix.One) continue;
                var hit = pos + dirv * u;
                var along = FixVec2.Dot(hit - a0, tdir);
                if (along < Fix.Ratio(1, 2) || along > len - Fix.Ratio(1, 2)) continue; // (on the straight, not its ends)
                // both legs: no wall (or net) in the way, nobody from the other team on them
                var way1 = (hit - pos).Normalized;
                var back = hit - way1 * Fix.Ratio(3, 10);
                if (sim.Map.Blocked(pos, back) || !LaneClear(s, pos, hit, me.Team, lane)) continue;
                var out1 = hit + n * Fix.Ratio(3, 10);
                if (sim.Map.Blocked(out1, spot) || !LaneClear(s, hit, spot, me.Team, lane)) continue;
                var total = (hit - pos).Length + (spot - hit).Length;
                if (total > Fix.FromInt(40)) continue; // (too long a way round)
                if (!found || total < length) { found = true; length = total; aim = way1; }
            }
            return found;
        }

        private static bool LaneClear(GameState s, FixVec2 from, FixVec2 to, int team, Fix width)
        {
            var d = to - from;
            var len2 = d.SqrLength;
            if (len2.Raw <= 0) return true;
            for (var j = 0; j < s.Players.Length; j++)
            {
                var q = s.Players[j];
                if (q.Team == team) continue;
                if (Near(from, d, len2, q.Pos, width)) return false;
            }
            foreach (var py in s.Pylons)
                if (py.Team != team && Near(from, d, len2, py.Pos, width + py.Radius)) return false;
            return true;
        }

        private static bool Near(FixVec2 from, FixVec2 d, Fix len2, FixVec2 at, Fix width)
        {
            var t = FixVec2.Dot(at - from, d) / len2;
            if (t <= Fix.Zero || t >= Fix.One) return false;
            return (at - (from + d * t)).SqrLength < width * width;
        }

        /// <summary>
        /// Where to get open for a pass: beside the net we're attacking (high or low), on the side with the most room
        /// and a clear lane from the puck. A second teammate takes the other side, so they spread out.
        /// </summary>
        private static FixVec2 OpenSpot(Simulation sim, GameState s, int i, FixVec2 attack, Fix dir, Fix wobble)
        {
            var me = s.Players[i];
            var from = s.Carrier >= 0 ? s.Players[s.Carrier].Pos : s.PuckPos;
            var lane = sim.T.PlayerRadius + sim.T.PuckRadius;
            var spots = new FixVec2[2];
            var room = new Fix[2];
            for (var k = 0; k < 2; k++)
            {
                var side = k == 0 ? Fix.One : -Fix.One;
                spots[k] = new FixVec2(attack.X - dir * (Fix.FromInt(5) + wobble), attack.Y + side * Fix.FromInt(4));
                if (!sim.Map.Inside(spots[k])) spots[k] = new FixVec2(attack.X - dir * Fix.FromInt(6), attack.Y + side * Fix.FromInt(2));
                // room: distance to the nearest opponent (squared, capped), less if the lane from the puck is blocked
                var near = Fix.FromInt(100);
                foreach (var q in s.Players) if (q.Team != me.Team) near = Fix.Min(near, (q.Pos - spots[k]).SqrLength);
                room[k] = near - (LaneClear(s, from, spots[k], me.Team, lane) ? Fix.Zero : Fix.FromInt(50));
            }
            var pick = room[0] >= room[1] ? 0 : 1;
            // the other supporting teammate takes the other side
            if (OffPuckRank(s, i) % 2 == 1) pick = 1 - pick;
            return spots[pick];
        }

        /// <summary>
        /// Where a defender (brain 4) stands when they aren't the one going for the puck. The first one covers the
        /// shooting lane: halfway along the line from our net to where the puck is going. Any others, while the puck
        /// isn't deep in the other half, mark the opponent nearest our net who doesn't have it, between them and the net.
        /// (Tried and dropped, by BotBench: stepping up to check a close carrier, and sitting deeper in the lane.)
        /// </summary>
        private static FixVec2 Defend(Simulation sim, GameState s, int i, FixVec2 defend, FixVec2 attack, Fix wobble)
        {
            var me = s.Players[i];
            var threat = s.PuckPos;
            if (s.Carrier >= 0) threat = s.Players[s.Carrier].Pos + s.Players[s.Carrier].Vel * Fix.Ratio(3, 10);
            else threat = threat + s.PuckVel * Fix.Ratio(1, 5);
            // how far up the rink the threat is: 0 at our net, 1 at theirs
            var length = (attack - defend).Length;
            var up = length.Raw > 0 ? Fix.Clamp01(FixVec2.Dot(threat - defend, (attack - defend).Normalized) / length) : Fix.Half;
            if (SupportRank(sim, s, i) > 0)
            {
                // mark: the opponent nearest our net, not carrying it
                var mark = -1;
                var best = Fix.Zero;
                for (var j = 0; j < s.Players.Length; j++)
                {
                    var q = s.Players[j];
                    if (q.Team == me.Team || j == s.Carrier || q.OutTime > Fix.Zero) continue;
                    var d = (q.Pos - defend).SqrLength;
                    if (mark < 0 || d < best) { mark = j; best = d; }
                }
                if (mark >= 0 && up < Fix.Ratio(3, 5))
                    return s.Players[mark].Pos + (defend - s.Players[mark].Pos) * (Fix.Ratio(3, 10) + wobble * Fix.Ratio(1, 20));
            }
            // the lane
            return defend + (threat - defend) * (Fix.Ratio(1, 2) + wobble * Fix.Ratio(1, 10));
        }

        /// <summary>0 for the first teammate of <paramref name="i"/> who isn't the one going for the puck, 1 for the next, …</summary>
        private static int SupportRank(Simulation sim, GameState s, int i)
        {
            var r = 0;
            for (var j = 0; j < i; j++) if (s.Players[j].Team == s.Players[i].Team && !Chases(sim, s, j)) r++;
            return r;
        }

        /// <summary>0 for the first teammate of <paramref name="i"/> who doesn't have the puck, 1 for the next, …</summary>
        private static int OffPuckRank(GameState s, int i)
        {
            var r = 0;
            for (var j = 0; j < i; j++) if (s.Players[j].Team == s.Players[i].Team && j != s.Carrier) r++;
            return r;
        }

        /// <summary>Is any opponent of <paramref name="i"/> within <paramref name="reach"/> of them?</summary>
        private static bool OpponentNear(GameState s, int i, Fix reach)
        {
            var me = s.Players[i];
            var r2 = reach * reach;
            for (var j = 0; j < s.Players.Length; j++)
            {
                if (s.Players[j].Team == me.Team) continue;
                if ((s.Players[j].Pos - me.Pos).SqrLength < r2) return true;
            }
            return false;
        }

        /// <summary>Is an opponent of <paramref name="team"/> within <paramref name="reach"/> of <paramref name="at"/>?</summary>
        private static bool OpponentWithin(GameState s, FixVec2 at, int team, Fix reach)
        {
            foreach (var q in s.Players) if (q.Team != team && (q.Pos - at).SqrLength < reach * reach) return true;
            return false;
        }

        /// <summary>Is an opponent of <paramref name="team"/> closer to <paramref name="at"/> than <paramref name="from"/> is?</summary>
        private static bool OpponentNearerThan(GameState s, FixVec2 at, int team, FixVec2 from)
        {
            var mine = (from - at).SqrLength;
            for (var j = 0; j < s.Players.Length; j++)
            {
                if (s.Players[j].Team == team) continue;
                if ((s.Players[j].Pos - at).SqrLength < mine) return true;
            }
            return false;
        }

        /// <summary>The next stop on the route from <paramref name="pos"/> towards <paramref name="target"/>: a few points along.</summary>
        private static FixVec2 AlongRoute(MapDef map, FixVec2 pos, FixVec2 target)
        {
            var from = map.NearestOnRoute(pos);
            var to = map.NearestOnRoute(target);
            if (from == to) return target;
            var step = to > from ? 1 : -1;
            var next = from;
            for (var k = 0; k < 3 && next != to; k++) next += step;
            // off the route (in a corner): get back onto it first
            return map.Blocked(pos, map.Route[next]) ? map.Route[from] : map.Route[next];
        }

        /// <summary>The route point <paramref name="share"/> of the way from the one nearest <paramref name="from"/> to route index <paramref name="end"/>.</summary>
        private static FixVec2 RoutePart(MapDef map, FixVec2 from, int end, Fix share)
        {
            var a = map.NearestOnRoute(from);
            var k = a + (share * (end - a)).FloorToInt();
            if (k < 0) k = 0;
            if (k >= map.Route.Count) k = map.Route.Count - 1;
            return map.Route[k];
        }

        /// <summary>The middle of the goal that <paramref name="team"/> defends.</summary>
        public static FixVec2 GoalCentre(MapDef map, int team)
        {
            foreach (var g in map.Goals)
                if (g.Team == team) return new FixVec2((g.Min.X + g.Max.X) / 2, (g.Min.Y + g.Max.Y) / 2);
            return map.PuckSpot;
        }

        /// <summary>Is <paramref name="i"/> the closest of their team to the puck? (Ties go to the lower slot.)</summary>
        /// <summary>
        /// Counter (bots): something from the other team about to reach <paramref name="i"/>: a check closing in (under
        /// about 0.2 s away), a hard shot or pass of theirs heading this way, or a charged shockwave already big enough.
        /// </summary>
        /// <summary>A number from <paramref name="a"/> and <paramref name="b"/> that looks random but is the same on every PC (for bots' slips).</summary>
        private static uint Roll(int a, int b)
        {
            unchecked
            {
                var h = (uint)a * 2654435761u ^ (uint)b * 2246822519u;
                h ^= h >> 15; h *= 2654435761u; h ^= h >> 13;
                return h;
            }
        }

        private static bool Incoming(Simulation sim, GameState s, int i, Fix soon)
        {
            var me = s.Players[i];
            for (var j = 0; j < s.Players.Length; j++)
            {
                var q = s.Players[j];
                if (q.Team == me.Team) continue;
                var d = me.Pos - q.Pos;
                var dist = d.Length - sim.RadiusOf(q) - sim.RadiusOf(me);
                if (q.DashTime > Fix.Zero && dist.Raw > 0)
                {
                    var closing = FixVec2.Dot(q.Vel - me.Vel, d.Normalized);
                    if (closing > Fix.Zero && dist < closing * soon) return true;
                }
                if (dist < Fix.Zero) dist = Fix.Zero;
                if (q.ShockHold > Fix.Zero && sim.ShockRadius(q.ShockHold) > dist + sim.RadiusOf(me) && q.ShockHold > Fix.Ratio(1, 2)) return true;
            }
            if (s.Carrier < 0 && s.PassFrom >= 0 && s.PassFrom < s.Players.Length && s.Players[s.PassFrom].Team != me.Team
                && s.PuckVel.SqrLength >= sim.T.ShotSpeed * sim.T.ShotSpeed / 4)
            {
                var d = me.Pos - s.PuckPos;
                var closing = FixVec2.Dot(s.PuckVel, d.Normalized);
                var gap = d.Length - sim.RadiusOf(me) - sim.T.PuckRadius;
                if (closing > Fix.Zero && gap < closing * soon) return true;
            }
            return false;
        }

        /// <summary>The chaser, by the brain in use (the newer one: the team's role, else simply the nearest).</summary>
        private static bool Chases(Simulation sim, GameState s, int j)
        {
            var team = s.Players[j].Team & 1;
            if (sim.BotBrain[team] < 1) return NearestToPuck(s, j);
            // no roles handed out for this team (bots thinking without Simulation.Route, e.g. some tests): the nearest
            foreach (var q in s.Players) if ((q.Team & 1) == team && q.BotChase) return s.Players[j].BotChase;
            return NearestToPuck(s, j);
        }

        /// <summary>
        /// Roles, once a tick for both teams (the newer brain): each team sends one player after the puck, the one who
        /// can get to it first (going where it will be). Whoever's already chasing keeps it unless someone else would get
        /// there clearly sooner (a quarter), so two don't keep swapping. A person on the team counts only when they'd
        /// clearly get there first (their teammates' bots leave it to them); nobody chases while their team has it.
        /// </summary>
        public static void AssignRoles(Simulation sim, GameState s)
        {
            for (var team = 0; team < 2; team++)
            {
                var best = -1;
                var bestT = Fix.Zero;
                var person = -1;
                var personT = Fix.Zero;
                var keepChaser = s.Carrier < 0 || s.Players[s.Carrier].Team != team;
                for (var i = 0; i < s.Players.Length; i++)
                {
                    var p = s.Players[i];
                    if ((p.Team & 1) != team) continue;
                    if (!keepChaser || p.OutTime > Fix.Zero || p.HeldBy >= 0) continue;
                    Fix t;
                    if (s.Carrier < 0) Intercept(sim, s, p, out t);
                    else t = TimeTo(sim, p, s.Players[s.Carrier].Pos);
                    if (p.BotChase) t = t * Fix.Ratio(3, 4); // (already on it)
                    if (Simulation.DriverOf(s, i) >= 0)
                    {
                        if (person < 0 || t < personT) { person = i; personT = t; }
                        continue;
                    }
                    if (best < 0 || t < bestT || (t == bestT && (s.NextRandom() & 1) == 0)) { best = i; bestT = t; }
                }
                // a person who'd clearly get there first has it
                if (person >= 0 && (best < 0 || personT * Fix.Ratio(10, 7) < bestT)) best = person;
                for (var i = 0; i < s.Players.Length; i++)
                    if ((s.Players[i].Team & 1) == team) s.Players[i].BotChase = i == best && keepChaser;
            }
        }

        /// <summary>About how long <paramref name="p"/> takes to get to <paramref name="at"/> (top speed, a moment to turn and get going).</summary>
        private static Fix TimeTo(Simulation sim, PlayerState p, FixVec2 at)
        {
            var top = sim.T.MoveForce * Fix.Max(Fix.Ratio(1, 10), p.Stats.MoveSpeed) / sim.T.Drag;
            var d = Fix.Max(Fix.Zero, (at - p.Pos).Length - sim.RadiusOf(p) - sim.T.PuckRadius);
            // already going that way: less to get going
            var way = at - p.Pos;
            var along = way.SqrLength.Raw > 0 ? FixVec2.Dot(p.Vel, way.Normalized) : Fix.Zero;
            var start = Fix.Ratio(1, 4) * (Fix.One - Fix.Clamp01(along / top));
            return d / top + start;
        }

        /// <summary>
        /// A loose puck: the first spot along its path (slowing as it does) we can get to by the time it's there, about
        /// 1.5 s ahead at most; how long that is in <paramref name="eta"/>. Stops at the boards (it bounces off them).
        /// </summary>
        private static FixVec2 Intercept(Simulation sim, GameState s, PlayerState me, out Fix eta)
        {
            var T = sim.T;
            var pos = s.PuckPos;
            var vel = s.PuckVel;
            var step = T.Dt * 6;
            var t = Fix.Zero;
            // right by it: straight there
            var close = sim.RadiusOf(me) + T.PuckRadius + Fix.FromInt(2);
            if ((pos - me.Pos).SqrLength < close * close) { eta = TimeTo(sim, me, pos); return pos; }
            for (var k = 0; k < 30; k++)
            {
                var need = TimeTo(sim, me, pos);
                if (need <= t) { eta = t; return pos; }
                if (vel.SqrLength < Fix.Ratio(1, 4)) break; // (stopped: it stays there)
                var next = pos + vel * step;
                if (!sim.Map.Inside(next) || sim.Map.Blocked(pos, next)) break; // (the boards or a net: it bounces off)
                pos = next;
                vel -= vel * Fix.Min(Fix.One, T.PuckDrag * step);
                t += step;
            }
            eta = Fix.Max(t, TimeTo(sim, me, pos));
            return pos;
        }

        private static bool NearestToPuck(GameState s, int i)
        {
            var mine = (s.Players[i].Pos - s.PuckPos).SqrLength;
            for (var j = 0; j < s.Players.Length; j++)
            {
                if (j == i || s.Players[j].Team != s.Players[i].Team) continue;
                var d = (s.Players[j].Pos - s.PuckPos).SqrLength;
                if (d < mine || (d == mine && j < i)) return false;
            }
            return true;
        }

        /// <summary>0 for the first player on their team, 1 for the second, and so on.</summary>
        private static int TeamRank(GameState s, int i)
        {
            var r = 0;
            for (var j = 0; j < i; j++) if (s.Players[j].Team == s.Players[i].Team) r++;
            return r;
        }

        /// <summary>A stick value as a byte, rounded the same way either side of zero.</summary>
        private static sbyte Axis(Fix v)
        {
            var neg = v.Raw < 0;
            var a = neg ? -v.Raw : v.Raw;
            var r = (a * 127 + Fix.OneRaw / 2) >> Fix.Shift;
            if (r > 127) r = 127;
            return (sbyte)(neg ? -r : r);
        }

        private static uint Hash(uint x)
        {
            x ^= x >> 16; x *= 0x7feb352du; x ^= x >> 15; x *= 0x846ca68bu; x ^= x >> 16;
            return x;
        }
    }
}
