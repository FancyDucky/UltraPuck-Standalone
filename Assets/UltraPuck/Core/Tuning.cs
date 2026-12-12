namespace UltraPuck.Core
{
    /// <summary>
    /// The game's numbers. Distances are in map units (a player is 1 unit across), times in seconds. Everyone in a
    /// match must use the same tuning (it will be part of the match settings online), and mods may change it.
    /// </summary>
    public sealed class Tuning
    {
        /// <summary>120: half the input delay of 60, and the game is cheap enough to run (and replay for rollback) twice as often.</summary>
        public int TicksPerSecond = 120;
        /// <summary>
        /// Movement and collisions are split into this many steps per tick, so a fast puck can't skip through a wall.
        /// 2 at 120 ticks = 240 collision steps a second, the same as 4 at 60.
        /// </summary>
        public int Substeps = 2;

        public Fix PlayerRadius = Fix.Ratio(1, 2);
        public Fix PuckRadius = Fix.Ratio(27, 80); // 0.3375: 35% bigger than the first 0.25
        /// <summary>
        /// How thick the walls are. A map's wall line is the middle of the wall: things stop half this far from it,
        /// at the wall's drawn edge (and a fast puck has a whole wall's width to be caught in).
        /// </summary>
        public Fix WallThickness = Fix.Ratio(17, 25); // 0.68

        // moving: the stick pushes with MoveForce; Drag slows you, so top speed = MoveForce / Drag
        public Fix MoveForce = Fix.FromInt(24);
        public Fix Drag = Fix.FromInt(3);
        public Fix BrakeDrag = Fix.FromInt(9);
        /// <summary>Move speed while charging a shot with the puck (or a rock / teammate): 30% slower.</summary>
        public Fix ChargeMoveSpeed = Fix.Ratio(7, 10);
        /// <summary>
        /// Extra push when getting going: this share of <see cref="MoveForce"/> on top, full from a standstill and
        /// fading to nothing at top speed (along the stick). Quicker off the mark, same top speed, same glide.
        /// </summary>
        public Fix Acceleration = Fix.One;
        /// <summary>How fast you turn to face the move stick (share of the way per second, roughly).</summary>
        public Fix TurnRate = Fix.FromInt(14);
        /// <summary>How fast you turn to face the aim stick, when it's pushed (snappier, like a twin-stick shooter).</summary>
        public Fix AimTurnRate = Fix.FromInt(40);

        // checking (the dash you do with shoot/check when you don't have the puck)
        public Fix DashSpeed = Fix.FromInt(10);
        /// <summary>Seconds to refill one stored check (10% longer than the old 1.5 s).</summary>
        public Fix DashCooldown = Fix.Ratio(33, 20); // 1.65
        /// <summary>How long a dash counts as a check (was 0.25 s: people still gliding fast after it didn't check).</summary>
        public Fix DashHitTime = Fix.Ratio(2, 5); // 0.4 s
        /// <summary>After a dash: this long of lighter drag so you keep more speed when chaining checks.</summary>
        public Fix DashCoast = Fix.Ratio(11, 20); // 0.55 s
        /// <summary>Drag while <see cref="DashCoast"/> is active (normal skating drag is <see cref="Drag"/> = 3).</summary>
        public Fix DashCoastDrag = Fix.Ratio(19, 10); // 1.9
        public Fix DashKnockback = Fix.FromInt(17);
        /// <summary>How long a checked player is dazed, and how much of their stick force they keep meanwhile.</summary>
        public Fix HitStun = Fix.Ratio(7, 20);
        /// <summary>
        /// Hit lag: after a hit both players freeze for a moment (like a fighting game), longer for a harder hit. A full
        /// check freezes them this long; a bump, a share of it. They keep their speed and fly off when it ends.
        /// </summary>
        public Fix HitLagMax = Fix.Ratio(3, 20);
        public Fix StunControl = Fix.Ratio(1, 4);

        // bumping
        public Fix PlayerBounce = Fix.Ratio(4, 5);
        /// <summary>Closing speed at which a plain bump counts as a hit (for the animation), and the speed that counts as the hardest.</summary>
        public Fix BumpHitSpeed = Fix.FromInt(3);
        /// <summary>
        /// Closing speed at which a plain bump (no dash) between the two teams knocks a carrier's puck loose and is shown
        /// as a hit (sparks, sound, squash); slower bumps show nothing. About skating flat out into someone standing.
        /// </summary>
        public Fix BumpStripSpeed = Fix.FromInt(7);

        /// <summary>Thruster card (a check straps one on): how hard the thruster pushes (speed added a second), and how long it burns.</summary>
        public Fix ThrustForce = Fix.FromInt(88), ThrustTime = Fix.Ratio(6, 5);
        /// <summary>Thruster: each card past the first pushes this much harder.</summary>
        public Fix ThrustStack = Fix.Half;
        /// <summary>
        /// Thruster: which way it pushes when it goes on. 0 away from whoever checked them, 1 the way they faced, 2 the
        /// way the checker was skating, 3 a random way.
        /// </summary>
        public int ThrustAim;
        /// <summary>Thruster: stuck to their body, turning as they turn (the same spot relative to their wedge); off, it keeps pushing one way.</summary>
        public bool ThrustTurns = true;
        /// <summary>Thruster: who gets one. 0 anyone bumped, 1 only the other team, 2 only teammates.</summary>
        public int ThrustWho;
        public Fix BumpHitMax = Fix.FromInt(14);
        public Fix WallBounce = Fix.Ratio(1, 2);

        // the puck
        /// <summary>The puck's drag: 0.7 / 1.1, so it glides 10% further.</summary>
        public Fix PuckDrag = Fix.Ratio(7, 11);
        public Fix PuckWallBounce = Fix.Ratio(4, 5);
        /// <summary>
        /// Hard cap on puck speed. Sized so Over Charge can land: a full charge is <see cref="ChargedShotMax"/> (~52),
        /// and four Over Charge copies push the meter to 3× that (~156).
        /// </summary>
        public Fix PuckMaxSpeed = Fix.FromInt(165);
        /// <summary>A quick shot (shoot/check with the puck).</summary>
        public Fix ShotSpeed = Fix.Ratio(69, 4); // 17.25 (15, +15%)
        /// <summary>
        /// A charged shot's speed goes up in a straight line with how long you held charge: from
        /// <see cref="ChargedShotMin"/> for a tap to <see cref="ChargedShotMax"/> at <see cref="ChargeTime"/> seconds.
        /// Held half the time = half way. Holding longer than ChargeTime keeps it at full.
        /// </summary>
        public Fix ChargedShotMin = Fix.FromInt(5);
        public Fix ChargedShotMax = Fix.Ratio(207, 4); // 51.75 (45, +15%)
        public Fix ChargeTime = Fix.Ratio(9, 10);
        /// <summary>Invisible Shot: how long the puck stays hidden.</summary>
        public Fix GhostShotTime = Fix.Half;
        /// <summary>Cannon Ball: the catcher is sent off along the shot at this share of the puck's speed, gliding (little control) this long.</summary>
        public Fix CannonCarry = Fix.Ratio(8, 10), CannonTime = Fix.Half;
        /// <summary>
        /// Carry-through (match setting, starting values): every pass or shot that reaches another player takes them
        /// along like a small Cannon Ball, at this percentage of the puck's speed (by weight / Knockback Taken).
        /// </summary>
        public bool CarryThrough;
        public int CarryPercent = 40;
        /// <summary>
        /// Knock-away (match setting, its starting value): how hard a check knocks the puck away from its carrier, in % of
        /// <see cref="KnockLooseSpeed"/> (0..500).
        /// </summary>
        public int KnockAwayPercent = 100;
        /// <summary>
        /// Momentum: each card the shooter holds keeps this % of the shot's starting speed as the least the puck slows
        /// down to (up to all of it), until someone gets the puck or the other team touches it.
        /// </summary>
        public int MomentumPercent = 33;
        /// <summary>Laser Sights: the longest the laser goes (units of puck travel, bounces included).</summary>
        public Fix LaserLength = Fix.FromInt(45);
        /// <summary>Team Play: after a clean pass the passer and the teammate are this much faster (0.8 = 80%) for this long.</summary>
        public Fix PassSpeedBoost = Fix.Ratio(5, 10), PassSpeedTime = Fix.FromInt(3);
        /// <summary>
        /// Stone Wall: raised along the puck's path for up to <see cref="StoneLength"/> (or <see cref="StoneLayTime"/>, or
        /// until the puck turns or is caught), kept <see cref="StoneGap"/> behind it, in pieces <see cref="StoneSpacing"/>
        /// long; each piece stands <see cref="StoneLife"/> and then crumbles.
        /// </summary>
        public Fix StoneLife = Fix.FromInt(11), StoneLength = Fix.FromInt(45), StoneLayTime = Fix.Ratio(9, 2), StoneSpacing = Fix.Ratio(4, 5), StoneGap = Fix.Ratio(9, 10);
        public Fix ShotPickupDelay = Fix.Ratio(18, 100);
        /// <summary>Checking the carrier knocks the puck loose: how fast it pops out, and how long the checker must wait to grab it.</summary>
        public Fix KnockLooseSpeed = Fix.FromInt(4), CheckerPickupDelay = Fix.Ratio(1, 4);
        /// <summary>How hard a Puck Gun shot knocks the puck.</summary>
        public Fix GunPuckPush = Fix.FromInt(24);
        /// <summary>How hard a Puck Gun shot shoves the player it hits.</summary>
        public Fix GunKnockback = Fix.FromInt(8);

        /// <summary>
        /// Holding the puck. It sits at the front of your wedge, but it's a real object: other players' bodies, the
        /// boards and pylons push it about. Pushed round past <see cref="CarryHoldCos"/> (the cosine of the angle from
        /// straight ahead) or further than <see cref="CarrySlack"/> away from you, you lose it.
        /// </summary>
        public Fix CarryHoldCos = Fix.Ratio(3, 4), CarrySlack = Fix.Ratio(3, 10);
        /// <summary>How fast a pushed-aside puck drifts back to the front of your wedge (share per substep).</summary>
        public Fix CarryFollow = Fix.Ratio(1, 4);
        /// <summary>Losing control of the puck: how fast it rolls off, and how long before you can grab it again.</summary>
        public Fix LoseControlSpeed = Fix.FromInt(3), LoseControlDelay = Fix.Ratio(3, 10);
        /// <summary>Stealing: an opponent whose wedge gets this close to the carried puck's edge takes it.</summary>
        public Fix StealReach = Fix.Ratio(3, 20);
        public Fix StolenPickupDelay = Fix.Ratio(1, 2);

        // match flow
        /// <summary>0 = no limit (free play).</summary>
        public int GoalsToWin = 5;

        // card mechanics
        /// <summary>Puck Gun: shot speed, how long a shot flies, cooldown, stun, and the shot's size.</summary>
        public Fix GunSpeed = Fix.FromInt(38), GunLife = Fix.FromInt(30), // (30 s: a shot flies until a wall, pylon, puck or player stops it)
                    GunCooldown = Fix.Ratio(85, 100), GunBotExtra = Fix.FromInt(3), GunStun = Fix.Ratio(5, 4), ShotRadius = Fix.Ratio(6, 25);
        /// <summary>Invisibility: how long, and the cooldown.</summary>
        public Fix InvisTime = Fix.FromInt(5), InvisCooldown = Fix.FromInt(15);
        /// <summary>
        /// Counter: how long it counters (the flash, about 0.3 s, and a few frames after). Its cooldown is a check's
        /// (Simulation.DashRecharge); turning something back makes it ready again at once. A countered check knocks the
        /// checker back <see cref="CounterKnock"/> times as hard as it would have knocked you.
        /// </summary>
        public Fix CounterTime = Fix.Ratio(7, 20), CounterKnock = Fix.Two;
        /// <summary>Counter: whoever it turned something back on is stunned this long (a quarter of the control, no dash).</summary>
        public Fix CounterStun = Fix.One;
        /// <summary>Counter: a raging player (RAGE) it turned something back on is stunned this many times as long.</summary>
        public Fix CounterRageStun = Fix.Ratio(5, 2);
        /// <summary>Counter: a shot or hard pass it sends back goes this many times as fast as it came.</summary>
        public Fix CounterPuckSpeed = Fix.Two;
        /// <summary>
        /// Crit Glasses: a hit on the other team (check, Puck Gun, Shockwave, Ukulele lightning) crits n in
        /// <see cref="CritOdds"/> times with n cards (+33% a card, 3 cards: always), landing <see cref="CritKnock"/> times
        /// as hard: knockback and Smash damage.
        /// </summary>
        public int CritOdds = 3;
        public Fix CritKnock = Fix.FromInt(5);
        /// <summary>
        /// Ukulele: a check on the other team sends lightning on to up to <see cref="UkuleleJumps"/> more of them, each the
        /// nearest within <see cref="UkuleleRange"/> of the last one hit (3x the Shockwave's full reach +40%), each hit at
        /// <see cref="UkulelePower"/> of a check. A bolt is drawn for <see cref="ZapLife"/> seconds.
        /// </summary>
        public int UkuleleJumps = 3;
        public Fix UkuleleRange = Fix.Ratio(9, 2) * Fix.Ratio(7, 5) * Fix.FromInt(3);
        public Fix UkulelePower = Fix.Ratio(4, 5), ZapLife = Fix.Ratio(7, 20);
        /// <summary>
        /// Shockwave (utility): no cooldown. Hold the button to grow it and let go to fire: from <see cref="ShockMin"/>
        /// (a tap) to <see cref="ShockMax"/> units across its radius after <see cref="ShockChargeTime"/> seconds (4.5, was 6), when it
        /// goes off by itself. Push is a
        /// share of a check's knockback; it shoves every other player, the loose puck and loose Swap rocks away.
        /// (<see cref="ShockCooldown"/> / <see cref="ShockRange"/> are from before, kept for old tuning files.)
        /// </summary>
        public Fix ShockCooldown = Fix.FromInt(6), ShockRange = Fix.FromInt(5), ShockPush = Fix.Two;
        public Fix ShockMin = Fix.Zero, ShockMax = Fix.Ratio(9, 2), ShockChargeTime = Fix.Ratio(25, 7); // 3.6 s (6 s charged 40%, then 20%, faster)
        /// <summary>Shockwave: how much harder a full charge pushes than a tap (it grows evenly in between).</summary>
        public Fix ShockFullPush = Fix.Ratio(7, 2);
        /// <summary>Goal explosion: shove everyone (and loose rocks) away from the puck; reach in world units, push as a share of a check's knockback.</summary>
        public Fix GoalBlastRange = Fix.FromInt(12), GoalBlastPush = Fix.FromInt(3);
        /// <summary>A Black Hole goal swallows anyone within this of its middle (counted from their edge) for this long (as long as it's drawn).</summary>
        public Fix HoleReach = Fix.Ratio(6, 5), HoleTime = Fix.Ratio(17, 10);
        /// <summary>
        /// Black Hole goal: the pull at the goal (a share of the plain goal blast's shove, which pushes out), then a steady
        /// pull towards its middle (units a second, every second) for anyone within the blast's reach while it's open.
        /// </summary>
        public Fix HoleBlast = Fix.Ratio(6, 5), HolePull = Fix.FromInt(30);
        /// <summary>
        /// Ice Trail: the puck lays ice for up to <see cref="IceTime"/>. The start of the trail lasts
        /// <see cref="IceLife"/>, then the melting creeps along it <see cref="IceMeltPace"/> times slower than it was
        /// laid (so each later bit lasts a little longer). How much it slows per copy, how wide it is, and how far
        /// apart its points are.
        /// </summary>
        public Fix IceTime = Fix.FromInt(3), IceLife = Fix.FromInt(12), IceMeltPace = Fix.One, IceBoost = Fix.Ratio(6, 10), IceSlow = Fix.Ratio(3, 10), IceRadius = Fix.Ratio(9, 10), IceSpacing = Fix.Ratio(2, 5);
        /// <summary>A pass caught by a teammate carries them on: this share of the puck's speed, up to the most.</summary>
        public Fix PassBoost = Fix.Ratio(3, 20), PassBoostMax = Fix.FromInt(6);
        /// <summary>
        /// The wedge at the front of a player (as drawn): its tip this many radii ahead, its back edge this far ahead
        /// and this wide either side. A loose puck touching it is picked up, like touching the body.
        /// </summary>
        public Fix WedgeTip = Fix.Ratio(9, 5), WedgeBack = Fix.Ratio(3, 5), WedgeHalfWidth = Fix.Ratio(7, 10);
        /// <summary>
        /// Picking a loose puck (or rock) up with the wedge reaches this many radii past the wedge all round: as far as
        /// the wedge outline is drawn (Settings > Graphics > Visibility), so the tip can't pass through the puck.
        /// </summary>
        public Fix WedgeReach = Fix.Ratio(13, 100);
        public bool WedgePickup = true;
        /// <summary>
        /// Friendly Fire: a teammate touching your wedge while you hold charge/brake is picked up; they're thrown exactly
        /// like a shot (as fast as the puck would go). A thrown teammate glides with <see cref="MateTossDrag"/> (the puck's),
        /// a boost they can steer and brake out of, checking whoever they hit, until they're down to <see cref="TossEndSpeed"/> (or
        /// <see cref="TossTime"/> at most); then they're <see cref="MateBoost"/> faster for <see cref="MateBoostTime"/>.
        /// Held longer than <see cref="MateHoldMax"/>: they're thrown anyway. (<see cref="TossDrag"/> is Cannon Ball's glide.)
        /// </summary>
        public Fix TossTime = Fix.FromInt(3), TossDrag = Fix.One, MateHoldMax = Fix.FromInt(3);
        public Fix MateTossDrag = Fix.Ratio(7, 11), TossEndSpeed = Fix.FromInt(8), MateBoost = Fix.Ratio(15, 100), MateBoostTime = Fix.FromInt(4);
        /// <summary>Friendly Fire: how far past touching your wedge a teammate can be and still be picked up.</summary>
        public Fix MateGrabReach = Fix.Ratio(1, 10);
        /// <summary>Team Play: how close an opponent may get to a passed puck before the pass no longer counts.</summary>
        public Fix PassTouch = Fix.Ratio(3, 10);
        /// <summary>Pylon goalies: size, distance out from the goal line, and spacing.</summary>
        public Fix PylonRadius = Fix.Half, PylonOut = Fix.Ratio(12, 5), PylonSpread = Fix.Ratio(11, 10);
        /// <summary>
        /// Face-offs: each team stands in a tight group just in front of its own net. The back of the group is
        /// <see cref="FaceOffBack"/> out from the net's mouth (clear of a pylon goalie); the kick-off spot, at the front,
        /// is <see cref="FaceOffRow"/> × 3 further. Players stand <see cref="FaceOffSpacing"/> apart across a row.
        /// </summary>
        public Fix FaceOffBack = Fix.FromInt(3), FaceOffRow = Fix.One, FaceOffSpacing = Fix.Ratio(6, 5);
        /// <summary>
        /// Double Agent's disguise (looks only): the other team's colour and an opponent's name from the face-off, held
        /// this long after the puck drops, then the colour fades back over <see cref="DisguiseFade"/> and the name returns.
        /// </summary>
        public Fix DisguiseHold = Fix.One, DisguiseFade = Fix.Ratio(3, 2);
        /// <summary>
        /// RAGE: checks taken (by opponents) fill a meter by the checker's weight over yours (at least
        /// <see cref="RageFillMin"/>, at most <see cref="RageFillMax"/> a check); when it reaches a random
        /// <see cref="RageNeedMin"/>..<see cref="RageNeedMax"/> (3-5 even checks) times <see cref="RageEase"/> you rage for
        /// <see cref="RageTime"/>: <see cref="RageSize"/>× size, <see cref="RageWeight"/>× weight, <see cref="RageSpeed"/>×
        /// speed, <see cref="RageKnock"/>× knockback given, <see cref="RageTaken"/>× knockback taken (next to none). Then
        /// <see cref="RageCooldown"/> before checks count again.
        /// </summary>
        public int RageNeedMin = 3, RageNeedMax = 5;
        public Fix RageEase = Fix.Ratio(3, 4), RageTaken = Fix.Ratio(1, 20);
        public Fix RageFillMin = Fix.Ratio(1, 4), RageFillMax = Fix.FromInt(3);
        /// <summary>RAGE: a hit by the other team's Puck Gun fills this much of what a check would.</summary>
        public Fix RageGunPart = Fix.Ratio(1, 4);
        public Fix RageTime = Fix.Ratio(28, 3), RageCooldown = Fix.FromInt(10), RageSize = Fix.Ratio(5, 2), RageWeight = Fix.Ratio(5, 2),
            RageSpeed = Fix.FromInt(2), RageKnock = Fix.FromInt(7);
        /// <summary>
        /// Not a limit: the fastest a player can move with the usual <see cref="Substeps"/> without going through the
        /// boards. Anyone faster (a hard check) and that tick is cut into more steps (up to 16 times as many).
        /// </summary>
        public Fix KnockMaxSpeed = Fix.FromInt(80);
        /// <summary>
        /// Knocked flying: anyone knocked back by the other team (a check, Puck Gun, Shockwave, Counter) flies for up to
        /// <see cref="FlungTime"/> (until they slow to skating speed): no touching the puck, and they bounce off that
        /// team's players, who don't move. RAGE's checks: the usual dash, but <see cref="RageHitHarder"/> times as hard
        /// on top of the raging knockback. A raging
        /// player never knocks a teammate about (they bounce off each other). Raging, you can't take the puck, and you
        /// smash through Stone Walls.
        /// </summary>
        public Fix RageHitHarder = Fix.One, FlungTime = Fix.Ratio(3, 2);
        /// <summary>RAGE: the dash cooldown while raging, times this (90% shorter).</summary>
        public Fix RageDashCooldown = Fix.Ratio(1, 10);
        /// <summary>
        /// Knock-outs: a raging check on someone holding a Featherweight card always sends them flying out of the rink
        /// (everyone else just goes bouncing round the rink); anyone ending up outside the rink is out too. They come back at their spawn after
        /// <see cref="RespawnTime"/>, in a pillar of light lasting <see cref="RespawnShow"/>.
        /// </summary>
        public Fix RespawnTime = Fix.FromInt(10), RespawnShow = Fix.Ratio(6, 5);
        /// <summary>
        /// Smash (chaos card): a check adds up to <see cref="SmashHit"/> % damage (by how squarely it landed and the
        /// checker's Knockback Given), and knocks 1 + damage/100 times as hard. For <see cref="SmashFlightTime"/> after a
        /// check, hitting the boards at <see cref="SmashOutSpeed"/> or more with at least <see cref="SmashMinDamage"/> %
        /// knocks them out of the rink, back after <see cref="SmashRespawn"/> at 0 % (any knock-out while Smash is in play). Brake pressed up to
        /// <see cref="TechWindow"/> before hitting the boards is a tech (stopped dead, no knock-out); after a press, no
        /// other counts for <see cref="TechLockout"/>. Damage goes back to 0 for everyone at each face-off and on a knock-out; it tops out at <see cref="SmashMaxDamage"/>.
        /// </summary>
        /// <summary>
        /// Smash's flight: checks knock 1 + damage / <see cref="SmashKnockPer"/> times as hard; the flight lasts
        /// <see cref="SmashFlightTime"/> + <see cref="SmashFlightPer100"/> per 100 % (at most <see cref="SmashFlightMax"/>),
        /// gliding with <see cref="SmashDrag"/> and little control, so at 50 % you go about 3 times as far and at 100 %
        /// you bounce round for about 3 s (unless you tech). The hit pause grows by damage / <see cref="SmashLagPer"/>
        /// (up to <see cref="SmashLagMax"/> times). A knock-out needs <see cref="SmashMinDamage"/> % and the first boards
        /// hit within <see cref="SmashOutReach"/> of where the check landed.
        /// </summary>
        public Fix SmashKnockPer = Fix.FromInt(20), SmashFlightPer100 = Fix.Ratio(15, 2), SmashFlightMax = Fix.FromInt(12), SmashDrag = Fix.Ratio(4, 5),
            SmashLagPer = Fix.FromInt(200), SmashLagMax = Fix.Ratio(7, 4), SmashOutReach = Fix.FromInt(6);
        /// <summary>
        /// Smash flights end once slowed below <see cref="SmashFlightEnd"/> (the flight time is only a cap), and the boards
        /// bounce a flying player back from the usual <see cref="WallBounce"/> at 0 % up to <see cref="SmashBounceMax"/> at
        /// 100 %, like a pinball. Steering stays as usual.
        /// </summary>
        public Fix SmashFlightEnd = Fix.FromInt(10), SmashBounceMax = Fix.Ratio(9, 10);
        public Fix SmashHit = Fix.FromInt(18), SmashFlightTime = Fix.Ratio(3, 2), SmashOutSpeed = Fix.FromInt(20), SmashMinDamage = Fix.FromInt(130),
            SmashRespawn = Fix.FromInt(7), TechWindow = Fix.Ratio(1, 5), TechLockout = Fix.Ratio(3, 5), SmashMaxDamage = Fix.FromInt(999);
        /// <summary>
        /// Portal Gun (utility): a portal is as long as a net's back wall. The shot flies at <see cref="PortalShotSpeed"/>
        /// for up to <see cref="PortalShotLife"/> s; <see cref="PortalCooldown"/> between shots. Things come out at least
        /// <see cref="PortalExitSpeed"/> fast. (<see cref="PortalRepeat"/> is from 0.1.49, unused.)
        /// </summary>
        /// <summary>
        /// Slot Machine (utility): a spin lasts <see cref="SlotSpinTime"/>; each prize comes up 1 time in
        /// <see cref="SlotOdds"/>; after a losing spin, <see cref="SlotWait"/> before the next. Prizes: Speed Up
        /// (<see cref="SlotSpeed"/> faster for <see cref="SlotSpeedTime"/>), Giant (<see cref="SlotGiant"/>× size and
        /// weight for <see cref="SlotGiantTime"/>), Invisible (<see cref="SlotInvisibleTime"/>), Strong (as if holding
        /// <see cref="SlotStrongCards"/> Over Charge cards for <see cref="SlotStrongTime"/>). One prize at a time; no
        /// spinning while one lasts.
        /// </summary>
        public Fix SlotSpinTime = Fix.Ratio(6, 5), SlotWait = Fix.Zero, SlotSpeed = Fix.Ratio(6, 5), SlotSpeedTime = Fix.FromInt(10),
            SlotGiant = Fix.Two, SlotGiantTime = Fix.FromInt(10), SlotInvisibleTime = Fix.FromInt(12), SlotStrongTime = Fix.FromInt(10);
        public int SlotOdds = 30, SlotStrongCards = 4;

        public Fix PortalLength = Fix.Ratio(3172, 1000), PortalShotSpeed = Fix.FromInt(45), PortalShotLife = Fix.FromInt(3),
            PortalCooldown = Fix.Ratio(2, 5), PortalExitSpeed = Fix.Two, PortalRepeat = Fix.Ratio(15, 100), PortalShotRadius = Fix.Ratio(1, 5);
        /// <summary>Pylon goalies can be pushed: how heavy they are (a player is 1) and how fast they slow down.</summary>
        public Fix PylonWeight = Fix.Two, PylonDrag = Fix.FromInt(6);
        /// <summary>Swap rock: size, weight (lighter than a player), how fast it slows, throw speed (like a quick shot).</summary>
        // Swap rock: light and very glidey so anyone can knock it around; throw still uses quick-shot speed
        // (drag 0.326: glides 35% less far than the old 0.18, then 15% less again)
        public Fix RockRadius = Fix.Ratio(2, 5), RockWeight = Fix.Ratio(12, 100), RockDrag = Fix.Ratio(326, 1000), RockSpeed = Fix.Ratio(69, 4);
        /// <summary>Bots wait this long between Swap uses so they don't spam throw/teleport.</summary>
        public Fix SwapBotCooldown = Fix.FromInt(3);
        /// <summary>People wait this long between Swap uses (throw or teleport), so a turbo button or mashing can't flicker it.</summary>
        public Fix SwapCooldown = Fix.Ratio(1, 10);
        /// <summary>A Swap rock disappears this long after it's thrown (flashing for the last <see cref="RockFlash"/>), so it
        /// can't be left as a safe spot to swap back to. (<see cref="RockStopSpeed"/> is from before, unused.)</summary>
        public Fix RockLife = Fix.FromInt(10), RockFlash = Fix.FromInt(3), RockStopSpeed = Fix.Half;

        // cards
        /// <summary>After every goal, the team that conceded picks a card (needs a card library).</summary>
        public bool CardsAfterGoals = true;
        /// <summary>Team Vote: each team is offered one set of cards, everyone votes, and the whole team gets the winner (a tie is random).</summary>
        public bool TeamVote;
        /// <summary>Same Draw: everyone on a team is offered the same cards, and each takes their own.</summary>
        public bool SameDraw;
        /// <summary>Allow more than one utility card per player. Off: taking a new utility replaces the one you have.</summary>
        public bool MultiUtility;
        /// <summary>Cards that may not be offered (library indexes), from the settings' card list.</summary>
        public int[] CardsOff = new int[0];
        /// <summary>
        /// Starting chaos cards (match settings, Chaos tab): chaos cards in play all match, one entry a copy (library
        /// indexes). Nobody holds them, so Purification can't clear them, and they're never offered.
        /// </summary>
        public int[] StartChaos = new int[0];
        /// <summary>
        /// Starting cards (match settings, under Toggle cards): every player starts the match holding these (library
        /// indexes), as far as the card rules allow (<see cref="Simulation.GiveStartingCards"/>).
        /// </summary>
        public int[] StartCards = new int[0];
        public int CardsOffered = 3;
        /// <summary>Seconds to choose before a card is picked at random.</summary>
        public Fix PickTime = Fix.FromInt(30);
        /// <summary>Bots look over their cards this long before taking one (their highlight moves along them), so people can see what they took.</summary>
        public Fix BotPickDelay = Fix.Ratio(9, 5);
        /// <summary>How many card picks in 1000 also offer a chaos card, flying in from a corner (0 = never, 1000 = every pick). 225: 35% more often than the old 1 in 6.</summary>
        public int ChaosPerMille = 225;
        /// <summary>Multiple chaos cards: different kinds of chaos card can be in play at once. Off: once one kind is in play, no other kind is offered.</summary>
        public bool MultiChaos;
        /// <summary>Wavedash for everyone: every player has the Wavedash card's effect all match, and the card is never offered.</summary>
        public bool WavedashForAll;
        /// <summary>A new random rink every goal (RinkGen): after each goal the match moves to a fresh one. Bit 4 of the rules byte after Knock-away.</summary>
        public bool RinkEveryGoal;
        /// <summary>Wedge-only pick-ups: the puck (and More Pucks' extra pucks) can only be taken with the wedge in front, not by touching your body. Bit 8 of the rules byte after Knock-away.</summary>
        public bool WedgeOnly;
        /// <summary>
        /// Uncapped hits: how hard a check lands keeps growing with the checker's speed into the other player (twice as fast,
        /// twice as hard). Off: no harder past 1.5 dashes' speed (as before 0.1.98). Bit 16 of the rules byte after Knock-away.
        /// </summary>
        public bool NoSpeedCap; // (off by default)
        /// <summary>
        /// Knocked flying: any knockback from the other team (check, Puck Gun, Shockwave, Counter) sends you flying: no puck,
        /// and you bounce off that team, who don't move. Off: only RAGE's checks do. Bit 32 of the rules byte after Knock-away.
        /// </summary>
        public bool KnockedFlying; // (off by default)
        /// <summary>The count before a face-off: 3, 2, 1, go.</summary>
        public Fix CountdownTime = Fix.FromInt(3);
        /// <summary>After a card pick: this long before the countdown starts, so the cards finish flying off first.</summary>
        public Fix PickOutroTime = Fix.Ratio(5, 2); // (a second's look at everyone's picks, then the cards leave)
        /// <summary>After a pick where someone took Double Card: this much longer, so everyone sees the two cards it gave.</summary>
        public Fix GiftRevealTime = Fix.Ratio(5, 2);
        /// <summary>How much longer the countdown waits while the chaos cards just picked are shown to everyone.</summary>
        public Fix ChaosRevealTime = Fix.Ratio(9, 2);
        public Fix CelebrateTime = Fix.FromInt(2);
        /// <summary>A timed match: seconds on the clock (0 = play to <see cref="GoalsToWin"/> instead). Level at the end: next goal wins.</summary>
        public Fix TimeLimit = Fix.Zero;
        /// <summary>Goals are shown again (the celebration is long enough for the replay; the replay itself is just drawing).</summary>
        public bool Replays;
        /// <summary>How long after a goal the replay starts; from then on, everyone pressing shoot skips it.</summary>
        public Fix ReplaySkipFrom = Fix.FromInt(4);
        /// <summary>With replays on, the goal that wins the match celebrates this much longer before its replay (confetti and fireworks).</summary>
        public Fix FinalGoalExtra = Fix.FromInt(5);
        /// <summary>The celebration after a goal when goal replays are on: the explosion, the wait, then the replay.</summary>
        public static readonly Fix ReplayCelebrateTime = Fix.FromInt(14);

        /// <summary>
        /// Free play: practice with no winner. Goals still count, but only the puck goes back to its spot (players
        /// stay where they are), and anyone can call the puck back with <see cref="PlayerInput.ResetPuck"/>.
        /// </summary>
        public bool FreePlay;

        public Fix Dt { get { return Fix.Ratio(1, TicksPerSecond); } }

        /// <summary>The settings for free play: no goal limit, no countdown, a short celebration.</summary>
        /// <summary>
        /// Free play: the match settings changed from the pause menu, taken on straight away (the rules that need no restart;
        /// Carry-through and Knock-away go as commands).
        /// </summary>
        public void TakeRules(Tuning from)
        {
            TeamVote = from.TeamVote; SameDraw = from.SameDraw; MultiUtility = from.MultiUtility; CardsOff = from.CardsOff;
            CardsOffered = from.CardsOffered; PickTime = from.PickTime; MultiChaos = from.MultiChaos; WavedashForAll = from.WavedashForAll;
            WedgeOnly = from.WedgeOnly; NoSpeedCap = from.NoSpeedCap; KnockedFlying = from.KnockedFlying;
        }

        public static Tuning ForFreePlay()
        {
            return new Tuning { FreePlay = true, GoalsToWin = 0, CountdownTime = Fix.Zero, CelebrateTime = Fix.One, CardsAfterGoals = false };
        }
    }
}
