using System;
using System.Collections.Generic;

namespace UltraPuck.Core.Net
{
    /// <summary>
    /// An online game: the lobby, starting matches, and swapping controls with the other PCs while
    /// <see cref="Rollback"/> keeps everyone's game identical.
    ///
    /// One PC hosts; the others join it, and everything goes through the host (it passes each PC's controls on to
    /// the others). Every PC can have several people on it (couch + online). Controls are re-sent until the other
    /// side confirms them, so lost packets don't matter. Every second the PCs compare a fingerprint of the game, so
    /// a desync (a bug) is caught at once instead of turning into two different matches.
    ///
    /// Plain C# with no Unity: the game drives it with <see cref="Update"/> and <see cref="Step"/>, and tests can run
    /// several of these over a pretend network.
    /// </summary>
    public sealed class NetSession : IDisposable
    {
        /// <summary>Everyone's names in these seats (for naming a new bot something nobody else is called).</summary>
        private static List<string> SeatNames(List<Seat> seats)
        {
            var names = new List<string>();
            foreach (var s in seats) if (!string.IsNullOrEmpty(s.Name)) names.Add(s.Name);
            return names;
        }

        public const int Version = 164;// 2: knock-loose checks, bigger puck, Puck Gun on brake. 3: carried puck physics, card hover. 4: thick walls, faster shots. 5: bots go round nets. 6: hit lag, timed matches, team colours and symbols. 7: no daze on checks, pushable pylons, smaller nets. 8: 8 players, goals on touch, charge from the pickup, hit strength by weight. 9: Shockwave slows 45%. 10: Ice Trail. 11: ice melts from 1 s, slower. 12: ice melts slower still. 13: replay skip votes, ready up, bots with their own team and symbol. 14: S and U rinks, bots follow routes, smaller Test Rink nets. 15: faster wall checks, rewinds gathered, 0.4 s prediction. 16: ice lasts 3 s and melts at half pace, pass boost, wedge pickups. 17: 3 s countdown, deeper nets, carrying into your own net. 18: hold to keep dashing, wider S and U rinks. 19: quicker acceleration. 20: the host pauses everyone. 21: shots counted (for sounds). 22: every card as likely as any other, nets 30% bigger, S Rink nets on the ice, upright U Rink, pylons by the way a net faces, bots pass. 23: no check after a quick shot until Shoot is let go, carried puck may sit in the carrier at a wall. 24: Over Charge shot speed scales past a full charge (1.5×/2×/…); puck speed cap raised so it can. 25: Shockwave is a utility (Triangle / Y), not on check. 26: Shockwave 3 s / range 15 radii / 6 s cooldown. 27: Shockwave 50% / 2 s / range 5 / 6 s cooldown. 28: Shockwave pushes everyone (no slow), thin expanding ring. 29: Shockwave push 2×. 30: one utility at a time (replace), MultiUtility setting, Swap rock card. 31: Swap clap (teleport). 32: clap only on teleport (not throw); rock lighter and glidey. 33: bot Swap CD 3 s, swap keeps momentum, rocks pickable/shootable. 34: rock↔puck collide (gun-style knock when carried). 35: team vote counts humans only (bots follow). 36: bot-only team still picks by tier. 37: goal blast shove + LastGoalPlayer; Shockwave shoves puck and rocks; replay after 3 s. 38: no Swap utility while holding puck; dash CD +10% + longer coast. 39: goal box front at the net opening. 40: team-vote bots hover-follow without locking until a human locks. 41: Friendly Fire picks up and throws teammates, Shockwave knocks the puck loose, one Pylon Goalie that grows a size a card and stays out of the nets; teammates picked up on the wedge; pre-charge without the puck; dash where you move (input bit 32); Team Play refreshes the team, Team Play II gone. 42: Pylon Goalie grows 55% a card. 43: swapping onto bots is part of the game (input bits 64/128, Pilot), mid-match bots (Pick 201/202), match stats, Puck Gun knockback (no stun, 1 s), 30% slower while charging, puck drag 7/11, bot pass/positioning, Team Vote people draw first, lobby/start messages ordered. 44: countdown waits 1.5 s after picks, leave/rejoin mid-match (Away / Rejoin messages, state hand-over), host kick-off and score commands (Pick 203-207). 45: bot-run players wait between Swap uses, bots throw a carried teammate at the puck. 46: Power Shot = full charge quick shot (QuickShotFull), Invisible Quick Shot (PuckHidden), Cannon Ball (CannonTeam). 47: Cannon Ball shoves the catcher along the shot (Shoved), no hit lag. 48: Swap rock gone once stopped / no swap to a held rock, Ice Trail on every shot (teammates +, 3x longer), Team Play = pass speed boost (Fast), Cannon Ball shove into your own net scores (ShovedBy), Stone Wall (Stones). 49: Same Draw picking (rules bit 16), Stone Wall up to 30 long / 3 s. 50: Swap rock glides 35% less (RockDrag 0.277), Ice Trail 15 s, teammates +60% (IceBoost), RockDrag 0.326, swapping gives you the rock's momentum and the rock keeps its own. 51: Friendly Fire grabs only while holding charge/brake, throws like a shot (MateTossDrag, TossEndSpeed), +15% speed 4 s after. 52: Invisible Shot 0.5 s. 53: host takes a bot out mid-match (Pick 208 + player). 54: Stone Wall stands 6 s. 55: no charging slow-down while carrying a teammate. 56: Shockwave held to grow (ShockHold, 1.5-6 units over 6 s, no cooldown), Stone Wall goes on after bounces and stands 5.5 s, Heavyweight size x1.16. 57: Shockwave grows from 0. 58: Swap rock lasts 10 s (Rock.Life), passes only end when an opponent takes the puck. 59: side colours in the lobby message, Recolour message. 60: bots pass more / quick shots / go round nets; Hockey and Big Rink nets say which way they open. 61: cards go with the person on a swap. 62: Puck Gun on the utility button, 0.85 s cooldown, +3 s for bots. 63: kick-off spot rotates, tight face-off groups in front of the nets, Portal Gun, Team Play +50%. 64: portals only on the back of nets, one Portal Gun a team (maxTeam), going through a portal a bit at a time (PortalVia), Invisible Shot gone. 65: one-a-team cards to one picker in shared hands (Swap too), portals replace the other team's, free play puck drills (Pick 220-223), Slot Machine. 66: Shockwave charges faster (3.6 s), pushes up to 3.5x harder at a full charge. 67: Swap trades momentum again (you take the rock's, it takes yours). 68: own goal only if nobody on the scoring team touched it (TeamTouch0/1), at most two portals a team, slot reels only prize symbols. 69: Choose (pick from the deck), New Hand (re-roll a pick), Double Card (two random cards). 70: a dash counts as a check for 0.4 s (DashHitTime, was 0.25). 71: the Portal Gun keeps its colour until a portal sticks. 72: Double Card shows its two cards before the countdown (Gifts, GiftRevealTime). 73: bots look over their cards for 1.8 s before taking one (BotPickDelay). 74: after new cards (Choose deck, re-roll) a pick waits until the old one is let go (PickHeld). 75: Carry-through (CarryOn / CarryPercent, Pick 224-246, rules byte after the card list), the host's rules in the lobby message, joining a match in progress, changing team and watching mid-match (the match is re-seated: Layout in Inputs / Away / Checksum, inputs in the hand-over, look bit 128 = watching). 76: Knock-away (KnockPercent, Pick 100-120, rules byte after Carry-through). 77: catching up on cards after joining part-way (PlayerState.CatchingUp / PickRounds, GameState.TeamRounds). 78: Double Agents take turns round the other side's face-off spots (kick-off too), face the puck, and start disguised (PlayerState.Disguised / DisguiseAs / DisguiseTime); Head Start skips agents; Backwards Rink (net "faceoff" side); a carried puck shoved dead in line goes straight out (no random side). 79: Stone Wall stands 11 s, up to 45 long / 4.5 s of laying. 80: RAGE (Stats.Rage, PlayerState.RageMeter / RageTime / RageCooldown). 81: raging: 3x dash, no taking the puck, smashes Stone Walls. 82: knock-outs (a raging check near the boards, or leaving the rink) and respawns (PlayerState.OutTime / OutAt / OutDir / RespawnTime / Launches / Respawns). 83: knock-outs need a hard raging hit and a 1-in-5 roll, from anywhere (OutFrom). 84: only Featherweights get launched, 5 s respawn. 85: no 1-in-5 roll for a launch. 86: Profile looks (Styles / StyleTable messages). 87: Steam accounts with the looks (profile pictures on banners). 88: PlayerInput.Look (the Black Hole goal explosion pulls everyone in: PlayerState.GoalPull); stealing with the whole wedge as drawn (was a point at the body's front); no cap on how fast a check sends someone (the tick is cut into more steps instead). 89: RAGE fills by the checker's weight over yours, to a random 3-5 (PlayerState.RageFill / RageNeed, was 7 checks). 90: Momentum and Loyal cards. 91: custom arenas (the host's arena in the lobby message, ArenaAsk / ArenaPart). 92: a one-a-team card (Swap) left in only one Choose deck a team, never one where Double Card just gave it to a teammate. 93: chaos cards, Giant Nets (Stats.WideNets: every net twice as wide while anyone holds it, Simulation.WideMap). 94: More Pucks (Stats.ExtraPucks: extra pucks are Rocks with Puck set, placed at every kick-off, scoring in nets; Rock.Touch). 95: chaos cards never in a normal draw; one pick in Tuning.ChaosOdds (6) adds one at the end of the offer (CardLibrary.ChaosRoll), kept through a New Hand. 96: a chaos card anyone in the match holds is never offered again. 97: Head Start hands the extra pucks to that team too. 98: picks are taken the moment they are made (not Team Vote), one-a-team cards replaced in teammates' hands, New Hand re-rolls the hand it was taken from (PickKind 2), card "odds" (Choose 70, 60 from 138), Momentum max 3, chaos stacking rule (Tuning.ChaosStack, rules byte after Knock-away), the face-off after a pick keeps the turn, PickOutroTime 2.5 s. 99: coming out of a portal turned a person's controls with them (tried, unreleased). 100: that taken out again (portals as in 98). 101: Choose's deck A to Z by name. 102: bots go where the puck will be (Bot.Intercept) and each team sends one chaser (Bot.AssignRoles, PlayerState.BotChase). 103: bots take bank shots off the boards when the net is covered (Bot.BankShot). 104: Laser Sights card (Stats.LaserSight); bots no longer pass back on a breakaway (Bot.PassTo). 105: Movement Tech card (Stats.MovementTech, Simulation.PickedUp). 106: Movement Tech renamed Wavedash (Stats.Wavedash), Wavedash for everyone rule (Tuning.WavedashForAll, bit 2 of the rules byte after Knock-away), Double Dip chaos card (Stats.DoubleDip: both teams pick after a goal). 107: Giant Nets and More Pucks stack (CardDef.Stacks; two Giant Nets: 3x wide), the chaos rules bit is now Multiple chaos cards (Tuning.MultiChaos: off, only one kind in play). 108: Team Play between two holders: +100% (Simulation.Passed). 109: Counter card (Stats.Counter, PlayerState.CounterTime / CounterCooldown / Counters / CounterHits): checks, shots, Puck Gun shots and shockwaves turned back. 110: no stealing the puck off a countering carrier (Simulation.Steal). 111: Counter also turns back a check into the carried puck and a Puck Gun shot at it. 112: Auto aim match rule (bit 4 of the rules byte after Knock-away: off), GameState.LastGoalSpeed (the replay banner's km/h). 113: Dash Up card (DashPower and KnockbackGiven x1.5, up to 3); Double Card never gives the same card twice. 114: Smash chaos card (Stats.Smash, PlayerState.Damage / SmashFlight / TechWindow / TechLock / SmashHits / Techs). 115: Smash: knockback 1 + damage/40, flights 0.5 s + 2.5 s per 100 % with light drag, bigger hit pause by damage, knock-outs from 140 % on the first boards near the check. 116: colours with the looks (two numbers a player: the look, then the colours). 117: Smash knockback 1 + damage/20, flights 3x as long (1.5 s + 7.5 s per 100 %); bots tech and Counter with slips. 118: Smash flights keep steering, end once slowed (not on a timer), bouncier boards by damage, knock-outs from 130 %. 119: Smash hits look heavier with damage (HitPower). 120: Purification chaos card (Stats Purify: clears the chaos cards, the pick goes on; GameState.Purifications). 121: card colours changed. 122: New Map chaos card (Stats NewMap; Simulation.MapPool, GameState.MapNow/MapMoved/MapChanges; Purification goes back). 123: random rinks (RinkGen): the host's rink seed, three bytes after the rules' bits byte (Settings.RinkSeed, RulesView.SeedOf). 124: a new random rink every goal (Tuning.RinkEveryGoal, bit 4 of the rules byte after Knock-away; GameState.MapNow below 0 = minus a RinkGen seed); auto-aim gone. 125: chaos cards picked are shown to everyone before the countdown (PlayerState.ChaosTook / ChaosTakes, Tuning.ChaosRevealTime). 126: Wedge-only pick-ups (Tuning.WedgeOnly, bit 8 of the rules byte after Knock-away). 127: restart from the kick-off with new settings (the score and cards carried in the rules), the host moving other PCs' players (Msg.Move). 128: chaos cards are free (the pick goes on from the rest of the hand); RAGE reworked (the usual dash, next to no knockback taken, x1.5 harder checks that send people flying: PlayerState.RageFlung / RageFlungTeam, no puck for them, they bounce off the raging team; no knocking teammates about; 25% easier to fill, Tuning.RageEase; 2x speed; a raging check always knocks a Featherweight out, no roll or speed needed). 129: RAGE dash cooldown -90% (Tuning.RageDashCooldown). 130: no speed cap on how hard a check lands; every knockback from the other team sends people flying (PlayerState.Flung / FlungTeam, was RAGE's only); Smash +18 % a hit, damage kept through goals (a knock-out clears it); 10 s respawn; both match settings, Uncapped hits (Tuning.NoSpeedCap) and Knocked flying (Tuning.KnockedFlying): bits 16 and 32 of the rules byte after Knock-away. 131: lag: the host stops waiting for a player whose controls are 0.3 s late (they coast, PlayerState.Lagging; Away flag 2), 0.6 s prediction. 132: Shockwave goes off by itself at a full charge and reaches 25% less (ShockMax 4.5, ShockHold below 0 = let go first); extra pucks (More Pucks) are knocked by Puck Gun shots and bounce off pylon goalies; a Black Hole goal keeps swallowed players out until the face-off and pulls harder (Tuning.HoleBlast / HolePull). 133: a Shockwave that moves the puck counts as its owner's shot (PassFrom, PuckTeam, touches): their goal, or a Team Play pass. Chaos cards 35% more often (Tuning.ChaosPerMille 225, was ChaosOdds 1 in 6). 134: Giant Nets not offered once two are held (Simulation.MaxWide), free play may hold two (CardDef.FreeMax), Purification in Choose's deck with chaos in play, chaos reveal 4.5 s (Tuning.ChaosRevealTime). 135: RAGE lasts 9.33 s (Tuning.RageTime, was 7). 136: lag the host coasted no longer looks like a desync (the host's away list goes with its checksums, stamped with its tick; a client checks a tick only after the host has), a desync is put right by handing that PC the host's game (Msg.Resync, at most 4 a minute), so is a PC too far behind to catch up, and a PC behind the host runs up to 2x until caught up (Behind); a lag that has ended stays as it was (past lag spans, sent with the away list). 137: rejoining takes back only your own seat (matched by account, name only when neither has one; the looks resent every second); past spans say whether they were lag or a bot (three numbers each); the controls ring is twice the game ring (late controls overwrote ones a deep rewind still needed); a Steam match goes on when the host leaves (the lowest-numbered PC still playing hosts, the rest join it). 138: starting chaos cards (Tuning.StartChaos, rules block 0xC5 after the seed; GameState.Always: in play all match, never drawn, not purified); replays skip from 4 s, celebrate 14 s, the final goal 5 s more (Tuning.FinalGoalExtra, Simulation.Celebration); RAGE cooldown 6.8 s (was 20); bots have names (BotNames) and defend better (brain 4: the lane and a mark, Bot.Defend); More Pucks stacks to two (three pucks, Simulation.MaxExtraPucks, free play and starting chaos may hold two), two pucks at a kick-off sit either side of the spot; Choose rarer ("odds" 60, was 70). 139: picking up with the wedge reaches 0.13 of a radius past it (Tuning.WedgeReach); your own shot can be picked up again after 0.18 s (Tuning.ShotPickupDelay, was 0.2). 140: your own shot can be picked up again after 0.19 s (Tuning.ShotPickupDelay); Ice Trail twice as wide (Tuning.IceRadius 0.9); Smash: any knock-out is 7 s (Tuning.SmashRespawn) and everyone's damage goes back to 0 at each face-off; the other team's Shockwave adds Smash damage (and pushes harder by it, like a check) and counts as a check taken for RAGE. 141: Counter stuns whoever it turned back for 1 s (Tuning.CounterStun); the other team's Puck Gun fills RAGE a quarter as much as a check (Tuning.RageGunPart); Loyal: teammates you check, Shockwave or Puck Gun keep the puck (Simulation.LoyalTo); RAGE cooldown 10 s (was 6.8). 142: a full charge fired with Shoot counts as a full charge for Stone Wall and Cannon Ball (was only letting go); RAGE knockback 7x (Tuning.RageKnock 7, RageHitHarder 1; was 10 x 1.5). 143: More Pucks' extra pucks are full pucks (GameState.ExtraPucks, PuckSlot: carrier, passes, Cannon Ball, Stone Wall, Ice Trail, Invisible, touches, portals each; Simulation.In/Out trade one into the puck fields so every rule runs for it), not rocks (Rock.Puck gone); pucks bounce off each other (BouncePucks); one puck a player. 144: Crit Glasses (Stats.Crit: the other team hit for 5x/6x/7x knockback, 1 in 4 / 2 in 4 / always; PlayerState.CritHits) and Ukulele (Stats.Ukulele: a check sends lightning on to up to 3 nearby opponents at 80%, Simulation.Strum; GameState.Zaps, PlayerState.ZapHits). 145: Crit Glasses crit +33% a card (Tuning.CritOdds 3; 3 cards always) for 5x knockback and Smash damage (CritKnock); Ukulele reach +40% (UkuleleRange); Counter stuns a raging player 2.5x as long (CounterRageStun) and sends a shot back twice as fast (CounterPuckSpeed). 146: (145's Crit Glasses as released; 146 tried a crit freeze, taken out again). 147: free play bot behaviour (GameState.BotMode: Normal, Bump the people, Sit still; Bot.Bump). 148: Puck Gun shots fly until something stops them (Tuning.GunLife 30 s, was 1 s); Ukulele reach 3x (UkuleleRange). 149: bot brain 5 (wavedashing with the Wavedash card or rule, the last one back stays back, no passes back or across near their own net), bot card picks vary (Bot.PickCard), free play bot behaviour Shoot at player (BotMode.ShootAt). 150: Quick Recharge dashes recharge 40% faster a card (was 60%). 151: Crit Glasses and Ukulele out of the card list (every card after them numbered differently); Ice Trail slows opponents 30% (IceSlow, was 10%) and lasts 12 s (IceLife, was 15). 152: a plain bump between the two teams at 7 or more (Tuning.BumpStripSpeed) knocks a carrier's puck loose (Simulation.BumpLoose); slower bumps and teammates' bumps are no hit at all (no sparks, sound, squash or pause). 153: a person steering a bot teammate has no bot wait on Swap or Puck Gun (Simulation.UseSwap / FireGun go by DriverOf alone). 154: no portals on round pillars (a pillar or island takes one only on a straight side it fits, Simulation.IsIsland); random rinks' deflectors are a portal long (RinkGen.DeflectorLength 3.9) and a portal on a short open wall sits in its middle. 155: bots find their way round walls out on the ice (BotPaths: waypoints off corners and wall ends, shortest way round), don't shoot or pass into them, and slide along a wall they're stuck on. 156: people wait 0.1 s between Swap uses (Tuning.SwapCooldown). 157: starting cards (Tuning.StartCards, rules block 0xC6 after the starting chaos block): everyone starts holding them, as the card rules allow (Simulation.GiveStartingCards). 158: switched-off cards never stand in when nothing switched on is left: that player gets no pick, and when nobody has one there's no card pick at all. 159: your own shot can be picked up again after 0.18 s again (Tuning.ShotPickupDelay, was 0.19). 160: Thruster card (Stats.Thruster, PlayerState.ThrustTime / ThrustPower / ThrustDir / Thrusts; Simulation.Thrust): a holder's bump straps a thruster on whoever they ran into (Tuning.ThrustForce / ThrustTime / ThrustBumpSpeed / ThrustStack / ThrustAim / ThrustWho). 161: Thruster base strength 44 (was 11; one card now pushes like three did in the lab). 162: Thruster max 1 copy, strength 88 (what three copies gave at 44). 163: random rinks can be a Pinwheel or Two bowls (RinkGen.KindOf: one seed in six each, its own roll; usual-kind seeds unchanged). 164: spinning walls (MapDef.Spinners, turned by the tick alone; blades swat what they hit); a Pinwheel's blades spin round centre ice; portal shots fly through spinning walls; portals on the boards: centred on a short straight stretch, kept off a long one's corners, and never bent more than 30 degrees round a curve; Two bowls' neck 4-10 long.
        public const int MaxPlayers = 8;
        /// <summary>Your own controls take effect this many ticks later (25 ms at 120 a second), which hides a little lag for free.</summary>
        public const int InputDelay = 3;
        private const double HelloEvery = 0.5, LobbyEvery = 0.5, PingEvery = 0.5, Timeout = 8, ConnectTimeout = 10;
        private const int ChecksumEvery = 120, MaxSendTicks = 60;
        /// <summary>
        /// Controls go out this many times a second, whatever the frame rate (they only change 120 times a second).
        /// Sending every frame swamped the connections at high frame rates with many players.
        /// </summary>
        public const int SendRate = 120;
        /// <summary>
        /// Each message carries a player's newest controls back this many ticks, in case some messages get lost.
        /// Older ones still not confirmed (a long gap) are sent again now and then (<see cref="RepairEvery"/>).
        /// </summary>
        public const int ResendTicks = 16;
        private const double RepairEvery = 0.2;
        /// <summary>Seconds without a PC's controls for this match before it stops counting as playing it (for
        /// <see cref="Advantage"/>, and the host sends it controls only now and then).</summary>
        private const double Quiet = 1.0;

        public enum Stage { Connecting, Lobby, Playing, Closed }

        public sealed class Seat
        {
            public int Peer;     // which PC (0 = host)
            public int Local;    // which player on that PC
            public int Team;
            /// <summary>The team colour this player picked (0..7, the game's colour list) and their symbol (0..7).</summary>
            public int Colour, Symbol;
            public bool Bot;
            /// <summary>Left mid-match: the bot plays them until they come back (their seat and cards wait for them).</summary>
            public bool Away;
            /// <summary>Host: their controls are too late, so the match goes on without them (they coast) until they catch up.</summary>
            public bool Lagging;
            /// <summary>Host: since when their controls have been back on time (while lagging), -1 = not yet.</summary>
            public double OnTimeSince = -1;
            /// <summary>The player has readied up in the lobby (bots always have).</summary>
            public bool Ready;
            public string Name = "";
            /// <summary>Host: the Steam account of the person who left this seat (0: none or unknown), so only they get it back.</summary>
            public ulong Account;
        }

        /// <summary>
        /// A player's look, as sent around: colour in the low 3 bits, symbol in the next 3. Players who picked the same
        /// colour are a team; the first colour (in seat order) is team 0, the next team 1.
        /// </summary>
        public static int Look(int colour, int symbol, bool ready = false, bool watching = false) { return (colour & 7) | ((symbol & 7) << 3) | (ready ? 64 : 0) | (watching ? 128 : 0); }

        /// <summary>A player's look says they only want to watch the match that's on (they keep no seat in it).</summary>
        public static bool Watching(int look) { return (look & 128) != 0; }

        /// <summary>Everyone (not counting bots) has readied up.</summary>
        public bool AllReady { get { foreach (var s in Seats) if (!s.Bot && !s.Ready) return false; return Seats.Count > 0; } }

        /// <summary>More than two colours picked: there can only be two teams.</summary>
        public bool TooManyTeams { get; private set; }

        public bool IsHost { get; private set; }
        public Stage Current { get; private set; }
        /// <summary>Why the session closed (or a warning, like a desync), for the screen.</summary>
        public string Problem { get; private set; }
        /// <summary>Short news for a pop-up ("Sam left the game."), set as it happens; the game takes it and clears it.</summary>
        public string Notice;
        public int MyPeer { get; private set; }

        /// <summary>
        /// The colours of the two sides (indexes into the game's colour list), from the seats. <see cref="Recolours"/>
        /// goes up whenever a side is given a new colour: each PC then puts its own players in their side's colour.
        /// </summary>
        public readonly int[] TeamColours = { 0, 1 };
        public int Recolours { get; private set; }
        /// <summary>Host: every recolour so far (from, to), so a PC that sends its players before it's heard of one is put right.</summary>
        private readonly List<KeyValuePair<int, int>> _remaps = new List<KeyValuePair<int, int>>();

        /// <summary>
        /// Give the side that's <paramref name="from"/> the colour <paramref name="to"/>: everyone on it, people (on any
        /// PC) and bots. Anyone may ask; the host does it and tells everyone.
        /// </summary>
        public void RequestRecolour(int from, int to)
        {
            if (Current != Stage.Lobby) return;
            if (IsHost) RecolourSide(from, to);
            else Send(0, new Writer(Msg.Recolour).U8(from).U8(to).ToArray());
        }

        private void RecolourSide(int from, int to)
        {
            from &= 7; to &= 7;
            if (from == to || (TeamColours[0] != from && TeamColours[1] != from)) return;
            var other = TeamColours[0] == from ? TeamColours[1] : TeamColours[0];
            if (to == other) return; // that's the other side's colour
            for (var k = 0; k < _localPlayers.Count; k++)
                if ((_localPlayers[k].Value & 7) == from) _localPlayers[k] = new KeyValuePair<string, int>(_localPlayers[k].Key, (_localPlayers[k].Value & ~7) | to);
            foreach (var l in _links.Values)
                for (var k = 0; k < l.Players.Count; k++)
                    if ((l.Players[k].Value & 7) == from) l.Players[k] = new KeyValuePair<string, int>(l.Players[k].Key, (l.Players[k].Value & ~7) | to);
            for (var b = 0; b < _bots.Count; b++) if ((_bots[b] & 7) == from) _bots[b] = (_bots[b] & ~7) | to;
            _remaps.Add(new KeyValuePair<int, int>(from, to));
            Recolours++;
            RebuildSeats();
        }
        /// <summary>Who's in the game, in player order. Kept by the host; clients get copies.</summary>
        public readonly List<Seat> Seats = new List<Seat>();
        public Rollback Match { get; private set; }
        public int MatchId { get; private set; }
        public uint Seed { get; private set; }
        /// <summary>The tick of the first desync found, or -1.</summary>
        public int DesyncTick { get; private set; }

        private ITransport _t;
        private readonly Func<Simulation> _makeSim;
        private readonly uint _fingerprint;
        private double _now, _lastHello, _lastLobby, _started, _lastStartToAll, _nextSend;

        /// <summary>Everything this PC has sent: messages and bytes (for the network line in the log).</summary>
        public long MessagesSent { get; private set; }
        public long BytesSent { get; private set; }

        /// <summary>
        /// Card pick counts, swapped in the lobby every few seconds: the game gives this PC's table to send, and takes in
        /// what arrives. Clients send to the host; the host sends its (merged) table to everyone.
        /// </summary>
        public Func<byte[]> CardStatsOut;
        public Action<byte[]> CardStatsIn;
        private double _lastStats = -10.0;
        private const double StatsEvery = 3.0;

        private void SendCardStats()
        {
            var payload = CardStatsOut != null ? CardStatsOut() : null;
            if (payload == null || payload.Length == 0) return;
            var bytes = new Writer(Msg.CardStats).BigBytes(payload).ToArray();
            if (IsHost) { foreach (var l in _links.Values) if (l.Peer > 0) Send(l.Conn, bytes); }
            else Send(0, bytes);
        }

        private void Send(int conn, byte[] data)
        {
            MessagesSent++;
            BytesSent += data.Length;
            _t.Send(conn, data);
        }
        /// <summary>Client: the newest lobby message seen (older ones arriving late are ignored).</summary>
        private int _theirLobby = int.MinValue;
        private int _nextPeer = 1, _lobbyVersion, _seenLobbyVersion = -1;
        /// <summary>Host: someone has come back this match (keep telling everyone when they're back from).</summary>
        private bool _anyBack;
        /// <summary>Host: the bots' looks (colour and symbol, see <see cref="Look"/>), in order.</summary>
        private readonly List<int> _bots = new List<int>();

        private sealed class Link
        {
            public int Conn, Peer = -1;
            public double LastHeard, LastPing;
            public float Rtt = 0.1f;
            public int RemoteTick;
            /// <summary>When this PC's controls for this match (and seating) last arrived. A PC that isn't sending
            /// them (still in the lobby, not handed the match yet) doesn't count for <see cref="Advantage"/>.</summary>
            public double InputsAt = double.NegativeInfinity;
            /// <summary>Host: when controls last went to this PC while it wasn't sending any (see <see cref="Quiet"/>).</summary>
            public double QuietSent = double.NegativeInfinity;
            public bool StartAcked;
            /// <summary>Host: this PC joined while a match was on (it gets the game handed over, not a Start).</summary>
            public bool MidMatch;
            /// <summary>Host: the seats this PC took back mid-match, and when the last hand-over was sent.</summary>
            public readonly List<int> Rejoined = new List<int>();
            public double RejoinSent = -10;
            /// <summary>Host: the newest seating of this match this PC has said it plays (-1: none yet).</summary>
            public int LayoutAcked = -1;
            public readonly int[] Acked = new int[8];
            public double LastRepair;
            /// <summary>Host: this PC's fingerprints of the game (by tick), and when it was last handed the game to put
            /// it right (a desync, or too far behind to catch up); fingerprints from before that tick are ignored.</summary>
            public readonly Dictionary<int, ulong> Checks = new Dictionary<int, ulong>();
            public readonly List<double> Resyncs = new List<double>();
            public int ResyncAt = int.MinValue;
            public readonly List<KeyValuePair<string, int>> Players = new List<KeyValuePair<string, int>>();
            public Link() { for (var k = 0; k < Acked.Length; k++) Acked[k] = -1; }
        }

        private readonly Dictionary<int, Link> _links = new Dictionary<int, Link>();
        private readonly List<KeyValuePair<string, int>> _localPlayers = new List<KeyValuePair<string, int>>();
        private readonly Dictionary<int, ulong> _myChecks = new Dictionary<int, ulong>(), _theirChecks = new Dictionary<int, ulong>();
        /// <summary>Client: the host tick of the newest away list taken (an older one arriving late is ignored).</summary>
        private int _awayStamp = int.MinValue;
        /// <summary>Client: the newest tick the host has sent its fingerprint for.</summary>
        private int _theirNewest = int.MinValue;
        private int _lastChecked;

        /// <param name="makeSim">Makes the rules for a match (map, tuning, cards). Every PC must make the same.</param>
        /// <param name="fingerprint">A hash of the map and card files: PCs with different files can't play together.</param>
        private NetSession(bool host, ITransport transport, Func<Simulation> makeSim, uint fingerprint)
        {
            IsHost = host;
            _t = transport;
            _makeSim = makeSim;
            _fingerprint = fingerprint;
            DesyncTick = -1;
            if (host) { MyPeer = 0; Current = Stage.Lobby; }
            else { MyPeer = -1; Current = Stage.Connecting; _links[0] = new Link { Conn = 0, Peer = 0 }; }
        }

        public static NetSession Host(ITransport t, Func<Simulation> makeSim, uint fingerprint) { return new NetSession(true, t, makeSim, fingerprint); }
        public static NetSession Join(ITransport t, Func<Simulation> makeSim, uint fingerprint) { return new NetSession(false, t, makeSim, fingerprint); }

        public string Describe() { return _t.Describe(); }

        /// <summary>Round-trip time to the host (clients) or the slowest client (host), in seconds.</summary>
        public float Ping
        {
            get { var r = 0f; foreach (var l in _links.Values) if (l.Peer >= 0) r = Math.Max(r, l.Rtt); return r; }
        }

        /// <summary>How many other PCs are connected.</summary>
        public int Connected { get { var n = 0; foreach (var l in _links.Values) if (l.Peer >= 0 && (IsHost || MyPeer >= 0)) n++; return n; } }

        // ------------------------------------------------------------------ lobby

        /// <summary>The people playing on this PC right now (name and team each). Call whenever it changes, or every frame.</summary>
        public void SetLocalPlayers(IList<KeyValuePair<string, int>> players)
        {
            var same = players.Count == _localPlayers.Count;
            for (var k = 0; same && k < players.Count; k++) same = players[k].Key == _localPlayers[k].Key && players[k].Value == _localPlayers[k].Value;
            if (same) return;
            _localPlayers.Clear();
            _localPlayers.AddRange(players);
            if (IsHost && Current == Stage.Playing) _seatsDirty = true; // the seats are the match's: re-seat it if need be
            else if (IsHost) RebuildSeats();
            else SendPlayers();
        }

        /// <summary>Host: how many bots to add to the game.</summary>
        /// <summary>Which rink (an index into everyone's map list, which the fingerprint check keeps the same). The host picks it.</summary>
        public int Map
        {
            get { return _map; }
            set { if (!IsHost || value == _map) return; _map = Math.Max(0, Math.Min(255, value)); _lobbyVersion++; }
        }
        private int _map;

        // ------------------------------------------------------------------ custom arena

        /// <summary>
        /// The host's custom arena (a zip of pictures, only a look), or none: its name, a hash of its bytes and its size.
        /// The host sets it (<see cref="SetArena"/>); everyone else gets these in the lobby message and, when they want it
        /// (<see cref="WantArena"/>), downloads it a piece at a time.
        /// </summary>
        public string ArenaName { get; private set; }
        public ulong ArenaHash { get; private set; }
        public int ArenaSize { get; private set; }
        private byte[] _arenaBytes;

        /// <summary>Host: the arena everyone should see (null: none).</summary>
        public void SetArena(string name, byte[] bytes)
        {
            if (!IsHost) return;
            var hash = bytes != null && bytes.Length > 0 ? HashBytes(bytes) : 0UL;
            if (hash == ArenaHash && (name ?? "") == (ArenaName ?? "")) return;
            ArenaName = hash != 0 ? name ?? "" : "";
            ArenaHash = hash;
            ArenaSize = hash != 0 ? bytes.Length : 0;
            _arenaBytes = hash != 0 ? bytes : null;
            _lobbyVersion++;
        }

        /// <summary>Client: download the host's arena (set by the game when it doesn't have it and the setting allows).</summary>
        public bool WantArena;
        /// <summary>Client: the host's arena, once all of it has arrived (the game takes it and sets this back to null).</summary>
        public byte[] ArenaDone;
        /// <summary>Client: how much of the host's arena has arrived (0..1).</summary>
        public float ArenaProgress { get { return _dlHash != 0 && _dlGot != null && _dlGot.Length > 0 ? _dlCount / (float)_dlGot.Length : 0f; } }

        /// <summary>The biggest arena sent, and the piece size (small enough for any network path, Steam's included).</summary>
        public const int ArenaMax = 64 * 1024 * 1024, ArenaPiece = 1024;
        private ulong _dlHash;
        private byte[] _dlBytes;
        private bool[] _dlGot;
        private int _dlCount;
        private double _dlAsked = -10;
        private readonly HashSet<int> _dlPending = new HashSet<int>();

        /// <summary>FNV-1a, 64 bits: tells two arenas apart (and a download from a damaged one).</summary>
        public static ulong HashBytes(byte[] b)
        {
            var h = 14695981039346656037UL;
            for (var k = 0; k < b.Length; k++) { h ^= b[k]; h *= 1099511628211UL; }
            return h == 0 ? 1UL : h;
        }

        /// <summary>Client: ask for the pieces still missing (a few at a time; fewer during a match, to leave room for the game).</summary>
        private void ArenaDownload()
        {
            if (IsHost || !WantArena || ArenaHash == 0 || ArenaSize <= 0 || ArenaSize > ArenaMax || ArenaDone != null) return;
            if (_dlHash != ArenaHash)
            {
                _dlHash = ArenaHash;
                _dlBytes = new byte[ArenaSize];
                _dlGot = new bool[(ArenaSize + ArenaPiece - 1) / ArenaPiece];
                _dlCount = 0;
                _dlAsked = -10;
            }
            if (_dlCount >= _dlGot.Length || _now - _dlAsked < 0.12) return;
            _dlAsked = _now;
            var window = Current == Stage.Playing ? 12 : 255;
            var w = new Writer(Msg.ArenaAsk).U64(_dlHash);
            var n = 0;
            var asked = new List<int>();
            for (var k = 0; k < _dlGot.Length && n < window; k++) if (!_dlGot[k]) { asked.Add(k); n++; }
            w.U8(asked.Count);
            foreach (var k in asked) w.I32(k);
            _dlPending.Clear();
            foreach (var k in asked) _dlPending.Add(k);
            Send(0, w.ToArray());
        }

        private void ArenaAsked(Link l, Reader r)
        {
            var hash = r.U64();
            var count = r.U8();
            if (!IsHost || hash != ArenaHash || _arenaBytes == null) return;
            var pieces = (_arenaBytes.Length + ArenaPiece - 1) / ArenaPiece;
            for (var k = 0; k < count; k++)
            {
                var i = r.I32();
                if (i < 0 || i >= pieces) continue;
                var len = Math.Min(ArenaPiece, _arenaBytes.Length - i * ArenaPiece);
                var chunk = new byte[len];
                Array.Copy(_arenaBytes, i * ArenaPiece, chunk, 0, len);
                Send(l.Conn, new Writer(Msg.ArenaPart).U64(hash).I32(i).BigBytes(chunk).ToArray());
            }
        }

        private void ArenaPartArrived(Reader r)
        {
            var hash = r.U64();
            var i = r.I32();
            var chunk = r.BigBytes();
            if (IsHost || hash != _dlHash || _dlGot == null || i < 0 || i >= _dlGot.Length || _dlGot[i]) return;
            if (i * ArenaPiece + chunk.Length > _dlBytes.Length) return;
            Array.Copy(chunk, 0, _dlBytes, i * ArenaPiece, chunk.Length);
            _dlGot[i] = true;
            _dlCount++;
            // the whole lot asked for is in: ask for the next straight away
            if (_dlCount < _dlGot.Length) { if (_dlPending.Remove(i) && _dlPending.Count == 0) _dlAsked = -10; return; }
            if (HashBytes(_dlBytes) == _dlHash) ArenaDone = _dlBytes;
            else { _dlHash = 0; } // damaged on the way: start again
        }

        /// <summary>The host's match rules (rounds, picking, which cards...), packed by the game; sent with every match start.</summary>
        public byte[] Rules = new byte[0];

        /// <summary>
        /// The host's match settings as they are now (the host's game sets them; everyone else gets them in the lobby
        /// message), so every player can see them. Not the rules of the match being played (that's <see cref="Rules"/>).
        /// </summary>
        public byte[] LobbyRules = new byte[0];

        /// <summary>Client: the host has a match on (from the lobby message; ready up in the lobby to join it).</summary>
        public bool HostPlaying { get; private set; }

        /// <summary>
        /// How many times the match being played has been re-seated (someone joined, changed team or went to watch).
        /// Controls, checks and away lists say which seating they're for, so none from an older one is used by mistake.
        /// </summary>
        public int Layout { get { return _layout; } }
        private int _layout;
        /// <summary>Host: the seats need comparing with what everyone's players want (a team, or to watch).</summary>
        private bool _seatsDirty;

        public int Bots
        {
            get { return _bots.Count; }
            set
            {
                if (!IsHost) return;
                value = Math.Max(0, Math.Min(MaxPlayers, value));
                while (_bots.Count > value) _bots.RemoveAt(_bots.Count - 1);
                while (_bots.Count < value) _bots.Add(NewBotLook());
                RebuildSeats();
            }
        }

        /// <summary>Host: a bot's look (index among the bots).</summary>
        public int BotLook(int i) { return i >= 0 && i < _bots.Count ? _bots[i] : 0; }

        /// <summary>Host: change a bot's colour (so its team) and symbol.</summary>
        public void SetBot(int i, int colour, int symbol)
        {
            if (!IsHost || i < 0 || i >= _bots.Count) return;
            _bots[i] = Look(colour, symbol);
            RebuildSeats();
        }

        /// <summary>
        /// Host: a bot joined the match on <paramref name="team"/> (the game adds it from the host's controls); it
        /// stays for the next match. The seats aren't rebuilt until then (they're fixed while a match is on).
        /// </summary>
        public void BotJoinedMatch(int team)
        {
            if (!IsHost) return;
            var colour = team & 1;
            foreach (var s in Seats) if (s.Team == (team & 1)) { colour = s.Colour; break; }
            _bots.Add(Look(colour, (NewBotLook() >> 3) & 7));
        }

        /// <summary>
        /// Host: the bot at match player <paramref name="player"/> was taken out mid-match. Its lobby bot goes too (the
        /// people come first, then the bots in order), and its seat if it had one, so the seats still line up.
        /// </summary>
        public void BotLeftMatch(int player)
        {
            if (!IsHost) return;
            // the lobby's bots are in the match's order: count the bots before them (players past the seats are bots
            // added during the match)
            var b = 0;
            for (var i = 0; i < player; i++) if (i >= Seats.Count || Seats[i].Bot) b++;
            if (b >= 0 && b < _bots.Count) _bots.RemoveAt(b);
            if (player >= 0 && player < Seats.Count && Seats[player].Bot) Seats.RemoveAt(player);
            if (Match != null) _botLeftTick = Match.Tick + InputDelay; // (no re-seating until it's gone on that tick)
        }

        /// <summary>Host: take a bot out.</summary>
        public void RemoveBot(int i)
        {
            if (!IsHost || i < 0 || i >= _bots.Count) return;
            _bots.RemoveAt(i);
            RebuildSeats();
        }

        /// <summary>A new bot goes on the smaller team, with a symbol nobody has yet.</summary>
        private int NewBotLook()
        {
            int red = 0, blue = 0;
            var used = new List<int>();
            foreach (var s in Seats) { if (s.Bot) continue; if (s.Colour == 1) blue++; else red++; used.Add(s.Symbol); }
            foreach (var b in _bots) { if ((b & 7) == 1) blue++; else red++; used.Add((b >> 3) & 7); }
            var symbol = 0;
            while (symbol < 7 && used.Contains(symbol)) symbol++;
            return Look(red <= blue ? 0 : 1, symbol);
        }

        private void RebuildSeats()
        {
            Seats.Clear();
            for (var k = 0; k < _localPlayers.Count; k++) Seats.Add(new Seat { Peer = 0, Local = k, Name = _localPlayers[k].Key, Colour = _localPlayers[k].Value & 7, Symbol = (_localPlayers[k].Value >> 3) & 7, Ready = (_localPlayers[k].Value & 64) != 0 });
            var peers = new List<Link>();
            foreach (var l in _links.Values) if (l.Peer > 0) peers.Add(l);
            peers.Sort((a, b) => a.Peer.CompareTo(b.Peer));
            foreach (var l in peers)
                for (var k = 0; k < l.Players.Count; k++) Seats.Add(new Seat { Peer = l.Peer, Local = k, Name = l.Players[k].Key, Colour = l.Players[k].Value & 7, Symbol = (l.Players[k].Value >> 3) & 7, Ready = (l.Players[k].Value & 64) != 0 });
            if (Seats.Count > MaxPlayers) Seats.RemoveRange(MaxPlayers, Seats.Count - MaxPlayers);
            // the bots, each with the colour (team) and symbol the host gave it
            for (var b = 0; b < _bots.Count && Seats.Count < MaxPlayers; b++)
                Seats.Add(new Seat { Peer = 0, Local = -1, Bot = true, Ready = true, Colour = _bots[b] & 7, Symbol = (_bots[b] >> 3) & 7, Name = BotNames.Pick(b, SeatNames(Seats)) });
            // teams from colours: the first colour picked is team 0, the second team 1 (a third can't play)
            var colours = new List<int>();
            foreach (var s in Seats) if (!colours.Contains(s.Colour)) colours.Add(s.Colour);
            TooManyTeams = colours.Count > 2;
            if (colours.Count == 0) colours.Add(0);
            if (colours.Count == 1) colours.Add(colours[0] == 1 ? 0 : 1); // nobody on the other side yet: red, or blue
            foreach (var s in Seats) { var i = colours.IndexOf(s.Colour); s.Team = i < 0 ? 0 : i & 1; }
            TeamColours[0] = colours[0]; TeamColours[1] = colours[1];
            _lobbyVersion++;
            _lastLobby = -1;
        }

        /// <summary>
        /// Host: called in <see cref="StartMatch"/> once the seats are settled, just before the match is sent out (the
        /// game can still change <see cref="Rules"/> for these seats: a restart from the kick-off carries cards over).
        /// </summary>
        public Action BeforeStart;

        /// <summary>Everyone: a new match's game, just made from the seed, before the first tick (the game puts carried cards in).</summary>
        public Action<Simulation, GameState> Prepare;

        /// <summary>
        /// A desync: this PC's game at the tick (or its newest, if that one is gone), and the fingerprints (this PC's,
        /// the other's). For the game to write the whole state to a file, so two PCs' files show what differs.
        /// </summary>
        public Action<int, GameState, ulong, ulong> Desynced;
        /// <summary>How many times this match the game was put right from the host's (a desync, or falling too far behind).</summary>
        public int Resynced { get; private set; }
        /// <summary>Fingerprints compared with another PC's this match (for the net log: 0 would mean nobody is checking).</summary>
        public int ChecksCompared { get; private set; }
        /// <summary>Host: at most this many hand-overs to one PC a minute; past that the desync stays on screen.</summary>
        private const int MaxResyncsAMinute = 4;

        /// <summary>Client: the host asked for this PC's player (local number) to go to a team (-1: watch). The game takes them.</summary>
        public readonly Queue<KeyValuePair<int, int>> MovesAsked = new Queue<KeyValuePair<int, int>>();

        /// <summary>Host: ask PC <paramref name="peer"/> to put its player <paramref name="local"/> on <paramref name="team"/> (-1: watching).</summary>
        public void Move(int peer, int local, int team)
        {
            if (!IsHost || peer <= 0) return;
            foreach (var l in _links.Values)
                if (l.Peer == peer) { var m = new Writer(Msg.Move).U8(local).U8(team < 0 ? 255 : team & 1).ToArray(); for (var k = 0; k < 2; k++) Send(l.Conn, m); }
        }

        /// <summary>Host: start (or restart) a match with everyone in the lobby.</summary>
        public void StartMatch(uint seed)
        {
            if (!IsHost || Seats.Count == 0) return;
            foreach (var l in _links.Values) { l.MidMatch = false; l.Rejoined.Clear(); }
            _anyBack = false;
            RebuildSeats(); // (bots added during the last match get their seats; anyone away is dropped)
            MatchId++;
            Seed = seed == 0 ? 1u : seed;
            foreach (var l in _links.Values) { l.StartAcked = false; l.LayoutAcked = -1; l.InputsAt = double.NegativeInfinity; for (var k = 0; k < l.Acked.Length; k++) l.Acked[k] = -1; }
            // (the last match's fingerprints: this one's ticks start from 0 again, so they'd be taken for this one's)
            foreach (var l in _links.Values) { l.Checks.Clear(); l.ResyncAt = int.MinValue; l.Resyncs.Clear(); }
            _seatsDirty = false;
            if (BeforeStart != null) BeforeStart();
            Begin();
            _lobbyVersion++;
            SendStartToAll();
        }

        /// <summary>Host: everyone back to the lobby.</summary>
        public void BackToLobby()
        {
            if (!IsHost) return;
            Match = null;
            Current = Stage.Lobby;
            foreach (var l in _links.Values) { l.MidMatch = false; l.Rejoined.Clear(); }
            _anyBack = false;
            RebuildSeats();
            _lobbyVersion++;
            _lastLobby = -1;
        }

        private void Begin()
        {
            var sim = _makeSim();
            var teams = new int[Seats.Count];
            var local = new bool[Seats.Count];
            var bots = new bool[Seats.Count];
            for (var k = 0; k < Seats.Count; k++) { teams[k] = Seats[k].Team; bots[k] = Seats[k].Bot; local[k] = !Seats[k].Bot && Seats[k].Peer == MyPeer; }
            var game = sim.NewGame(teams, Seed, bots);
            if (Prepare != null) Prepare(sim, game);
            Match = new Rollback(sim, game, local, bots, InputDelay);
            _layout = 0;
            _myChecks.Clear(); _theirChecks.Clear(); _theirNewest = int.MinValue; _lastChecked = 0;
            _awayStamp = int.MinValue;
            DesyncTick = -1;
            Current = Stage.Playing;
            _started = _now;
        }

        /// <summary>The match player index of this PC's <paramref name="local"/>-th player, or -1.</summary>
        public int PlayerOf(int local)
        {
            for (var k = 0; k < Seats.Count; k++) if (!Seats[k].Bot && Seats[k].Peer == MyPeer && Seats[k].Local == local) return k;
            return -1;
        }

        // ------------------------------------------------------------------ the match

        /// <summary>
        /// Simulate one tick with this PC's controls (<paramref name="localInputs"/>[k] for its k-th player). Returns
        /// false (and does nothing) when we're too far ahead of the others' confirmed controls and must wait.
        /// </summary>
        public bool Step(IList<PlayerInput> localInputs)
        {
            if (Current != Stage.Playing || Match == null || !Match.CanAdvance) return false;
            var at = Match.LocalInputTick;
            for (var k = 0; k < Seats.Count; k++)
            {
                var s = Seats[k];
                if (s.Bot || s.Peer != MyPeer) continue;
                Match.SetInput(k, at, s.Local < localInputs.Count ? localInputs[s.Local] : default(PlayerInput));
            }
            Match.Advance();
            return true;
        }

        /// <summary>
        /// Ticks we're ahead of the PC furthest behind (allowing for the lag between us). The game slows down a
        /// touch while this is above 1, so nobody runs ahead and makes the others rewind more.
        /// </summary>
        public float Advantage
        {
            get
            {
                if (Match == null) return 0f;
                var worst = 0f;
                foreach (var l in _links.Values)
                {
                    // (only PCs sending this match's controls: one that has stopped, or never started, would
                    // otherwise look further behind every tick and keep the whole game in slow motion)
                    if (l.Peer < 0 || _now - l.InputsAt > Quiet || AllLagging(l.Peer)) continue;
                    var theirs = l.RemoteTick + l.Rtt / 2f * Match.Sim.T.TicksPerSecond;
                    worst = Math.Max(worst, Match.Tick - theirs);
                }
                return worst;
            }
        }

        /// <summary>
        /// Ticks this PC is behind the host (allowing for the lag between us), or 0. After a hitch the game runs a little
        /// faster while this is above a couple of ticks, so it catches up instead of staying behind for good.
        /// </summary>
        public float Behind
        {
            get
            {
                if (Match == null || IsHost) return 0f;
                var worst = 0f;
                foreach (var l in _links.Values)
                {
                    if (l.Peer != 0 || _now - l.InputsAt > Quiet) continue;
                    var theirs = l.RemoteTick + l.Rtt / 2f * Match.Sim.T.TicksPerSecond;
                    worst = Math.Max(worst, theirs - Match.Tick);
                }
                return worst;
            }
        }

        // ------------------------------------------------------------------ network

        /// <summary>Send and receive. Call every frame with the time in seconds.</summary>
        public void Update(double now)
        {
            _now = now;
            if (Current == Stage.Closed) return;
            int conn; byte[] data;
            while (_t.Poll(out conn, out data))
            {
                try { Receive(conn, data); }
                catch (FormatException) { } // a damaged or foreign packet: ignore it
                catch (IndexOutOfRangeException) { }
            }
            if (Current == Stage.Closed) return;

            if (!IsHost && Current == Stage.Connecting)
            {
                if (_now - _lastHello >= HelloEvery)
                {
                    _lastHello = _now;
                    Send(0, new Writer(Msg.Hello).I32(Version).U32(_fingerprint).ToArray());
                }
                if (_started == 0) _started = _now;
                if (_now - _started > ConnectTimeout) Close("No answer from the host. Check the address, and that the host's firewall lets the game through.");
                return;
            }

            if (!IsHost && Migrating)
            {
                if (MyPeer < 0 && _now - _lastHello >= HelloEvery) { _lastHello = _now; Send(0, new Writer(Msg.Hello).I32(Version).U32(_fingerprint).ToArray()); }
                if (_now - _migrateStarted > ConnectTimeout) { Close("The host left, and the match couldn't carry on with a new host."); return; }
            }

            // timeouts and pings
            var gone = new List<Link>();
            foreach (var l in _links.Values)
            {
                if (l.Peer < 0) continue;
                if (l.LastHeard == 0) l.LastHeard = _now;
                if (_now - l.LastHeard > Timeout) { gone.Add(l); continue; }
                if (_now - l.LastPing >= PingEvery) { l.LastPing = _now; Send(l.Conn, new Writer(Msg.Ping).F32((float)_now).ToArray()); }
            }
            foreach (var l in gone) Lost(l, "lost connection");

            if (IsHost && Current != Stage.Closed)
            {
                if (_now - _lastLobby >= LobbyEvery || _seenLobbyVersion != _lobbyVersion) { _lastLobby = _now; _seenLobbyVersion = _lobbyVersion; SendLobby(); }
                if (Current == Stage.Playing && Match != null) Reseat();
                if (Current == Stage.Playing && Match != null) CheckLag();
                if (Current == Stage.Playing && _now - _lastHello >= 0.25)
                {
                    _lastHello = _now;
                    if (_layout == 0) SendStartToAll(_now - _lastStartToAll >= 1.0); // (once re-seated, the hand-over does it)
                    if (AnyAway() || _anyBack || _now < _lagSendUntil) SendAway();
                    foreach (var l in _links.Values) if (NeedsHandOver(l) && _now - l.RejoinSent >= 0.5) SendRejoin(l);
                    // a PC so far behind that the controls it needs are older than anyone keeps (a long hitch): it can
                    // never catch up by itself, so it's handed the game as it is now
                    foreach (var l in _links.Values)
                        if (l.Peer > 0 && !NeedsHandOver(l) && _now - l.InputsAt < Quiet && Match.Tick - l.RemoteTick > Rollback.Ring - 48 && _now - l.RejoinSent >= 2.0)
                            Resync(l, "too far behind (" + (Match.Tick - l.RemoteTick) + " ticks)");
                }
            }
            // (mid-match too: someone changing team, or going to watch, keeps asking until the host has it)
            if (!IsHost && (Current == Stage.Lobby || Current == Stage.Playing) && _now - _lastHello >= 1.0) { _lastHello = _now; SendPlayers(); SendStyles(); }
            if (Current == Stage.Lobby && CardStatsOut != null && _now - _lastStats >= StatsEvery) { _lastStats = _now; SendCardStats(); }
            if (Current == Stage.Lobby || Current == Stage.Playing) ArenaDownload();

            if (Current == Stage.Playing && Match != null)
            {
                // a fixed rate, not every frame (catching up after a slow frame, but never more than one at once)
                if (_now >= _nextSend - 0.25 / SendRate)
                {
                    _nextSend = Math.Max(_nextSend + 1.0 / SendRate, _now - 1.0 / SendRate);
                    foreach (var l in _links.Values)
                    {
                        if (l.Peer < 0 || (IsHost && NeedsHandOver(l))) continue;
                        // host: a PC that isn't sending this match's controls (in the lobby, say) gets ours only once
                        // a second, not 120 times (it can't use them; once it starts sending, it gets them all again)
                        if (IsHost && _now - l.InputsAt > Quiet && _now - _started > Quiet)
                        {
                            if (_now - l.QuietSent < 1.0) continue;
                            l.QuietSent = _now;
                        }
                        SendInputs(l);
                    }
                }
                Checksums();
            }
        }

        private void Receive(int conn, byte[] data)
        {
            var r = new Reader(data);
            Link l;
            _links.TryGetValue(conn, out l);

            if (IsHost && r.Type == Msg.Hello)
            {
                var version = r.I32();
                var fp = r.U32();
                if (l == null)
                {
                    string why = null;
                    if (version != Version) why = "The host is running a different version of the game.";
                    else if (fp != _fingerprint) why = "The host has different maps or cards. Make sure you both have the same game files and mods.";
                    else if (Seats.Count >= MaxPlayers && !AnyAway()) why = "That game is full.";
                    if (why != null) { Send(conn, new Writer(Msg.Refuse).Str(why).ToArray()); _t.Drop(conn); return; }
                    l = new Link { Conn = conn, Peer = _nextPeer++, LastHeard = _now, MidMatch = Current == Stage.Playing };
                    _links[conn] = l;
                    if (!l.MidMatch) RebuildSeats(); // (mid-match the seats stay put: they take back an empty one)
                }
                Send(conn, new Writer(Msg.Welcome).U8(l.Peer).ToArray());
                return;
            }
            if (l == null) return;
            l.LastHeard = _now;

            switch (r.Type)
            {
                case Msg.Welcome:
                    if (IsHost) return;
                    if (MyPeer < 0) { MyPeer = r.U8(); if (Current != Stage.Playing) Current = Stage.Lobby; SendPlayers(); SendStyles(); }
                    break;
                case Msg.Refuse:
                    if (!IsHost) Close(r.Str());
                    break;
                case Msg.Players:
                    if (!IsHost) return;
                    var n = r.U8();
                    l.Players.Clear();
                    for (var k = 0; k < n && k < MaxPlayers; k++) { var name = r.Str(); l.Players.Add(new KeyValuePair<string, int>(name, r.U8())); }
                    // sent before it heard of the latest recolours: put its players right
                    for (var v = Math.Max(0, r.I32()); v < _remaps.Count; v++)
                        for (var k = 0; k < l.Players.Count; k++)
                            if ((l.Players[k].Value & 7) == _remaps[v].Key) l.Players[k] = new KeyValuePair<string, int>(l.Players[k].Key, (l.Players[k].Value & ~7) | _remaps[v].Value);
                    SendStyleTable(); // (someone new has everyone's looks straight away)
                    if (Current == Stage.Playing && l.MidMatch) TakeBackSeats(l);
                    if (Current == Stage.Playing) _seatsDirty = true;
                    else RebuildSeats();
                    break;
                case Msg.Lobby:
                    if (IsHost) return;
                    ReadLobby(r);
                    break;
                case Msg.Styles:
                    if (!IsHost || l == null || l.Peer <= 0) return;
                    var looks = ReadStyles(r);
                    var accounts = ReadAccounts(r);
                    int[] wasLooks; ulong[] wasAccounts;
                    var unchanged = _styles.TryGetValue(l.Peer, out wasLooks) && _accounts.TryGetValue(l.Peer, out wasAccounts) && Same(wasLooks, looks) && Same(wasAccounts, accounts);
                    _styles[l.Peer] = looks;
                    _accounts[l.Peer] = accounts;
                    if (unchanged) return; // (sent again every second, so a lost one is made up for)
                    foreach (var a in _accounts[l.Peer])
                        if (a != 0 && _kickedAccounts.Contains(a)) { Kick(l.Peer); return; } // the host removed them earlier
                    SendStyleTable();
                    // back mid-match, and who they are has only now arrived (after their players): their seats, if any wait
                    if (Current == Stage.Playing && l.MidMatch && l.Players.Count > 0) TakeBackSeats(l);
                    break;
                case Msg.StyleTable:
                    if (IsHost) return;
                    _styles.Clear();
                    _accounts.Clear();
                    for (int k = 0, n2 = r.U8(); k < n2; k++) { var peer = r.U8(); _styles[peer] = ReadStyles(r); _accounts[peer] = ReadAccounts(r); }
                    break;
                case Msg.CardStats:
                    if (l.Peer < 0 && IsHost) return;
                    var stats = r.BigBytes();
                    if (CardStatsIn != null) CardStatsIn(stats);
                    break;
                case Msg.Recolour:
                    if (!IsHost || l == null || l.Peer < 0 || Current != Stage.Lobby) return;
                    var from = r.U8();
                    RecolourSide(from, r.U8());
                    break;
                case Msg.Start:
                    if (IsHost) return;
                    var id = r.I32();
                    var seed = r.U32();
                    ReadSeats(r);
                    _map = r.U8();
                    var rules = r.Bytes();
                    if (id != MatchId || Match == null) Rules = rules;
                    if (id != MatchId || Match == null) { MatchId = id; Seed = seed; for (var k = 0; k < l.Acked.Length; k++) l.Acked[k] = -1; Begin(); }
                    break;
                case Msg.Inputs:
                    ReadInputs(l, r);
                    break;
                case Msg.Away:
                    if (IsHost) return;
                    ReadAway(r);
                    break;
                case Msg.Rejoin:
                    if (IsHost) return;
                    ReadRejoin(r, false);
                    break;
                case Msg.Resync:
                    if (IsHost) return;
                    ReadRejoin(r, true);
                    break;
                case Msg.Checksum:
                    if (r.I32() != MatchId || r.I32() != _layout) return;
                    var tick = r.I32();
                    var hash = r.U64();
                    if (!IsHost)
                    {
                        ReadAwayList(r); // (from the host's: who it had away or coasting)
                        _theirChecks[tick] = hash;
                        _theirNewest = Math.Max(_theirNewest, tick);
                        Compare(tick);
                    }
                    else if (tick >= l.ResyncAt)
                    {
                        l.Checks[tick] = hash;
                        CompareWith(l, tick);
                    }
                    break;
                case Msg.Ping:
                    Send(conn, new Writer(Msg.Pong).F32(r.F32()).ToArray());
                    break;
                case Msg.Pong:
                    var sent = r.F32();
                    var rtt = (float)(_now - sent);
                    if (rtt >= 0f && rtt < 5f) l.Rtt = l.Rtt * 0.8f + rtt * 0.2f;
                    break;
                case Msg.Leave:
                    Lost(l, "left the game");
                    break;
                case Msg.ArenaAsk:
                    ArenaAsked(l, r);
                    break;
                case Msg.ArenaPart:
                    ArenaPartArrived(r);
                    break;
                case Msg.Move:
                    if (IsHost) return;
                    var who = r.U8();
                    var to = r.U8();
                    MovesAsked.Enqueue(new KeyValuePair<int, int>(who, to == 255 ? -1 : to)); // (sent twice: doing it again changes nothing)
                    break;
            }
        }

        private void Lost(Link l, string why)
        {
            _links.Remove(l.Conn);
            _t.Drop(l.Conn);
            if (!IsHost) { if (!TryMigrate(why)) Close("The host " + why + "."); return; }
            var name = "A player";
            foreach (var s in Seats) if (s.Peer == l.Peer && !s.Bot && !s.Away) { name = s.Name; break; }
            if (Current == Stage.Playing && Match != null)
            {
                // the match goes on: a bot plays them from the first tick we don't have their controls for, and their
                // seat (and cards) wait in case they come back
                var any = false;
                for (var p = 0; p < Seats.Count && p < Match.Players; p++)
                {
                    var s = Seats[p];
                    if (s.Bot || s.Away || s.Peer != l.Peer) continue;
                    s.Account = AccountOfPeer(l.Peer, s.Local);
                    s.Away = true;
                    BotPlays(p);
                    s.Lagging = false;
                    any = true;
                }
                if (any) { Notice = name + " " + why + ". A bot plays for them until they're back."; SendAway(); }
            }
            else
            {
                RebuildSeats();
                Notice = name + " " + why + ".";
            }
        }

        /// <summary>
        /// Someone has gone: the bot plays seat <paramref name="p"/> from the first tick we don't have their controls for.
        /// If they were lagging already (coasting since their controls stopped), that's kept as it was played and the
        /// bot takes over from now: turning the whole lag into the bot's would change ticks long played (a split).
        /// </summary>
        private void BotPlays(int p)
        {
            if (Match.CoastOf(p) && Match.AwayUntil(p) == int.MaxValue)
            {
                var now = Math.Max(Match.Tick, Match.AwayFrom(p) + 1);
                Match.SetAway(p, Match.AwayFrom(p), now, true);
                Match.SetAway(p, now, int.MaxValue);
            }
            else Match.SetAway(p, Match.KnownUpTo(p) + 1, int.MaxValue);
        }

        // ------------------------------------------------------------------ the host leaving mid-match

        /// <summary>
        /// Steam games: if the host leaves mid-match, the PCs left carry on with one of them hosting. Given the new host's
        /// account and whether that's this PC: a transport hosting, or joining that account (and the Steam lobby handed
        /// to them). Null (a game over an address: nobody else's address is known): the match ends for everyone.
        /// </summary>
        public Func<ulong, bool, ITransport> Migrate;

        /// <summary>The host left and this PC is waiting to be handed the game by the new one.</summary>
        public bool Migrating { get; private set; }
        private double _migrateStarted;

        private bool TryMigrate(string why)
        {
            if (Migrate == null || Current != Stage.Playing || Match == null || Migrating) return false;
            // the new host: the PC with the lowest number with someone playing (every PC works out the same one; the
            // host was 0)
            var peer = int.MaxValue;
            foreach (var s in Seats) if (!s.Bot && !s.Away && s.Peer > 0) peer = Math.Min(peer, s.Peer);
            if (peer == int.MaxValue) return false;
            string name = null;
            ulong account = 0;
            foreach (var s in Seats)
                if (!s.Bot && !s.Away && s.Peer == peer)
                {
                    if (name == null) name = s.Name;
                    if (account == 0) account = AccountOfPeer(peer, s.Local);
                }
            if (account == 0) return false; // (no Steam account to reach them on)
            var me = peer == MyPeer;
            ITransport t;
            try { t = Migrate(account, me); }
            catch (Exception) { return false; }
            if (t == null) return false;
            try { _t.Dispose(); } catch (Exception) { }
            _t = t;
            if (me) BecomeHost(why);
            else
            {
                // join the new host as someone coming back: it hands this PC the game (and its seats) as it is
                _links.Clear();
                _links[0] = new Link { Conn = 0, Peer = 0, LastHeard = _now };
                MyPeer = -1;
                _layout = -1; // (its hand-over is taken, whatever seating it has)
                _awayStamp = int.MinValue;
                _myChecks.Clear(); _theirChecks.Clear(); _theirNewest = int.MinValue;
                Migrating = true;
                _migrateStarted = _now;
                _lastHello = 0;
                Notice = "The host " + why + ". " + name + " is hosting now.";
            }
            if (Log != null) Log("the host " + why + ": " + (me ? "hosting now" : name + " (peer " + peer + ") hosts now"));
            return true;
        }

        /// <summary>This PC hosts the match from here: everyone else's seats wait for them (the bot plays) until they're back.</summary>
        private void BecomeHost(string why)
        {
            var mine = MyPeer;
            _links.Clear();
            var top = 0;
            foreach (var s in Seats) top = Math.Max(top, s.Peer);
            foreach (var k in _accounts.Keys) top = Math.Max(top, k);
            _nextPeer = top + 1; // (nobody new gets an old number)
            for (var p = 0; p < Seats.Count && p < Match.Players; p++)
            {
                var s = Seats[p];
                if (s.Bot) continue;
                if (s.Peer == mine) { s.Peer = 0; continue; }
                if (s.Away) continue;
                s.Account = AccountOfPeer(s.Peer, s.Local);
                s.Away = true;
                s.Lagging = false;
                BotPlays(p);
            }
            foreach (var s in Seats) if (s.Away && s.Peer == mine) s.Peer = 0;
            IsHost = true;
            MyPeer = 0;
            _styles[0] = _myStyles;
            _accounts[0] = _myAccounts;
            _bots.Clear();
            foreach (var s in Seats) if (s.Bot) _bots.Add(Look(s.Colour, s.Symbol, true));
            _myChecks.Clear(); _theirChecks.Clear(); _theirNewest = int.MinValue;
            DesyncTick = -1;
            HostPlaying = true;
            _started = _now;
            _lastHello = 0; _lastLobby = 0;
            _lobbyVersion++;
            _anyBack = true;
            Notice = "The host " + why + ". You're hosting now.";
        }

        private void Close(string why)
        {
            if (Current == Stage.Closed) return;
            Problem = why;
            Current = Stage.Closed;
            Match = null;
        }

        // ------------------------------------------------------------------ looks (Profile)

        // the looks of the players on this PC, and (from the host) every other PC's, by peer: looks only, never the game
        private int[] _myStyles = new int[0];
        private ulong[] _myAccounts = new ulong[0];
        private readonly Dictionary<int, int[]> _styles = new Dictionary<int, int[]>();
        // each player's Steam account (0: none), for their profile picture
        private readonly Dictionary<int, ulong[]> _accounts = new Dictionary<int, ulong[]>();

        /// <summary>The looks (see the game's Cosmetics) of the people on this PC, in the order of <see cref="SetLocalPlayers"/>.</summary>
        public void SetLocalStyles(IList<int> styles) { SetLocalStyles(styles, new ulong[styles.Count]); }

        /// <summary>The looks, and each person's Steam account (0: none), of the people on this PC.</summary>
        public void SetLocalStyles(IList<int> styles, IList<ulong> accounts)
        {
            var same = styles.Count == _myStyles.Length && accounts.Count == _myAccounts.Length;
            for (var k = 0; same && k < styles.Count; k++) same = styles[k] == _myStyles[k];
            for (var k = 0; same && k < accounts.Count; k++) same = accounts[k] == _myAccounts[k];
            if (same) return;
            _myStyles = new int[styles.Count];
            styles.CopyTo(_myStyles, 0);
            _myAccounts = new ulong[accounts.Count];
            accounts.CopyTo(_myAccounts, 0);
            if (IsHost) { _styles[0] = _myStyles; _accounts[0] = _myAccounts; SendStyleTable(); }
            else SendStyles();
        }

        /// <summary>The Steam account of the player in seat <paramref name="seat"/> (0: none, or a bot).</summary>
        public ulong AccountOf(int seat)
        {
            if (seat < 0 || seat >= Seats.Count) return 0;
            var s = Seats[seat];
            if (s.Bot || s.Local < 0) return 0;
            ulong[] a;
            if (s.Peer == MyPeer) a = _myAccounts;
            else if (!_accounts.TryGetValue(s.Peer, out a)) return 0;
            return s.Local < a.Length ? a[s.Local] : 0;
        }

        /// <summary>The Steam account of PC <paramref name="peer"/>'s <paramref name="local"/>-th person (0: none, or not known yet).</summary>
        private ulong AccountOfPeer(int peer, int local)
        {
            ulong[] a;
            if (peer == MyPeer) a = _myAccounts;
            else if (!_accounts.TryGetValue(peer, out a)) return 0;
            return local >= 0 && local < a.Length ? a[local] : 0;
        }

        /// <summary>
        /// Host, mid-match: PC <paramref name="peer"/>'s <paramref name="local"/>-th person has a seat waiting for them
        /// (they left and came back), or might have (their PC hasn't said who they are yet while seats with accounts
        /// wait): they take that back (<see cref="TakeBackSeats"/>) rather than being given a new one.
        /// </summary>
        private bool HasSeatWaiting(List<Seat> seats, int peer, int local, string name)
        {
            if (peer <= 0) return false;
            ulong[] a;
            var known = _accounts.TryGetValue(peer, out a);
            var account = known && local < a.Length ? a[local] : 0UL;
            foreach (var s in seats)
            {
                if (!s.Away) continue;
                if (!known && s.Account != 0) return true;
                if (account != 0 ? s.Account == account : s.Account == 0 && s.Name == name) return true;
            }
            return false;
        }

        /// <summary>
        /// The look of the player in seat <paramref name="seat"/> (0, the plain look, for bots and anyone unknown). The
        /// looks lists hold two numbers a player: the look, then its colours (<see cref="ColoursOf"/>).
        /// </summary>
        public int StyleOf(int seat) { return StyleNumber(seat, 0); }

        /// <summary>The colours (body on each team, symbol, banner) of the player in seat <paramref name="seat"/> (0: the plain ones).</summary>
        public int ColoursOf(int seat) { return StyleNumber(seat, 1); }

        private int StyleNumber(int seat, int which)
        {
            if (seat < 0 || seat >= Seats.Count) return 0;
            var s = Seats[seat];
            if (s.Bot || s.Local < 0) return 0;
            int[] a;
            if (s.Peer == MyPeer) a = _myStyles;
            else if (!_styles.TryGetValue(s.Peer, out a)) return 0;
            var k = s.Local * 2 + which;
            return k < a.Length ? a[k] : 0;
        }

        private static bool Same<T>(T[] a, T[] b)
        {
            if (a.Length != b.Length) return false;
            for (var k = 0; k < a.Length; k++) if (!a[k].Equals(b[k])) return false;
            return true;
        }

        private static int[] ReadStyles(Reader r)
        {
            var n = Math.Min(r.U8(), MaxPlayers * 2);
            var a = new int[n];
            for (var k = 0; k < n; k++) a[k] = r.I32();
            return a;
        }

        private static ulong[] ReadAccounts(Reader r)
        {
            var n = Math.Min(r.U8(), MaxPlayers);
            var a = new ulong[n];
            for (var k = 0; k < n; k++) a[k] = r.U64();
            return a;
        }

        private static void WriteAccounts(Writer w, ulong[] a)
        {
            w.U8(a.Length);
            foreach (var v in a) w.U64(v);
        }

        private void SendStyles()
        {
            if (IsHost || MyPeer < 0) return;
            var w = new Writer(Msg.Styles).U8(_myStyles.Length);
            foreach (var v in _myStyles) w.I32(v);
            WriteAccounts(w, _myAccounts);
            Send(0, w.ToArray());
        }

        private void SendStyleTable()
        {
            if (!IsHost) return;
            _styles[0] = _myStyles;
            _accounts[0] = _myAccounts;
            var w = new Writer(Msg.StyleTable).U8(_styles.Count);
            foreach (var kv in _styles)
            {
                w.U8(kv.Key).U8(kv.Value.Length);
                foreach (var v in kv.Value) w.I32(v);
                ulong[] acc;
                WriteAccounts(w, _accounts.TryGetValue(kv.Key, out acc) ? acc : new ulong[0]);
            }
            var bytes = w.ToArray();
            foreach (var l in _links.Values) if (l.Peer > 0) Send(l.Conn, bytes);
        }

        // ------------------------------------------------------------------ messages

        private void SendPlayers()
        {
            if (MyPeer < 0) return;
            var w = new Writer(Msg.Players).U8(_localPlayers.Count);
            foreach (var p in _localPlayers) w.Str(p.Key).U8(p.Value);
            w.I32(Recolours); // the recolours this PC has heard of
            Send(0, w.ToArray());
        }

        private void WriteSeats(Writer w)
        {
            w.U8(Seats.Count);
            foreach (var s in Seats) w.U8(s.Peer).S8((sbyte)s.Local).U8(s.Team).U8(Look(s.Colour, s.Symbol, s.Ready)).U8(s.Bot ? 1 : 0).Str(s.Name);
            w.U8(TooManyTeams ? 1 : 0);
        }

        private void ReadSeats(Reader r)
        {
            var n = r.U8();
            Seats.Clear();
            for (var k = 0; k < n && k < MaxPlayers; k++)
            {
                var seat = new Seat { Peer = r.U8(), Local = r.S8(), Team = r.U8() & 1 };
                var look = r.U8();
                seat.Colour = look & 7; seat.Symbol = (look >> 3) & 7; seat.Ready = (look & 64) != 0;
                seat.Bot = r.U8() != 0;
                seat.Name = r.Str();
                Seats.Add(seat);
            }
            TooManyTeams = r.U8() != 0;
        }

        private void SendLobby()
        {
            var w = new Writer(Msg.Lobby).I32(_lobbyVersion).U8(Current == Stage.Playing ? 1 : 0).I32(MatchId);
            w.Bytes(LobbyRules);
            w.Str(ArenaName ?? "").U64(ArenaHash).I32(ArenaSize);
            WriteSeats(w);
            w.U8(_map);
            w.U8(TeamColours[0]).U8(TeamColours[1]).I32(Recolours);
            var bytes = w.ToArray();
            foreach (var l in _links.Values) if (l.Peer > 0) Send(l.Conn, bytes);
        }

        private void ReadLobby(Reader r)
        {
            var version = r.I32();
            var playing = r.U8() != 0;
            var match = r.I32();
            var rules = r.Bytes();
            var arenaName = r.Str();
            var arenaHash = r.U64();
            var arenaSize = r.I32();
            // messages can arrive late and out of order: an old one mustn't undo a newer one (an old "in the lobby"
            // landing after the start used to drop this PC out of the match while everyone else waited for it)
            if (version < _theirLobby) return;
            _theirLobby = version;
            LobbyRules = rules;
            ArenaName = arenaName; ArenaHash = arenaHash; ArenaSize = arenaSize;
            HostPlaying = playing;
            if (Current == Stage.Playing && !playing && match >= MatchId) { Match = null; Current = Stage.Lobby; } // the host went back to the lobby
            if (Current == Stage.Playing) return; // the seats are fixed for the match
            ReadSeats(r);
            _map = r.U8();
            TeamColours[0] = r.U8() & 7; TeamColours[1] = r.U8() & 7;
            var recolours = r.I32();
            if (recolours > Recolours)
            {
                // a side got a new colour: our players go in their side's colour (and tell the host)
                Recolours = recolours;
                for (var k = 0; k < _localPlayers.Count; k++)
                    foreach (var seat in Seats)
                        if (!seat.Bot && seat.Peer == MyPeer && seat.Local == k)
                        {
                            _localPlayers[k] = new KeyValuePair<string, int>(_localPlayers[k].Key, (_localPlayers[k].Value & ~7) | TeamColours[seat.Team & 1]);
                            break;
                        }
                SendPlayers();
            }
        }

        /// <param name="everyone">Also to PCs that already said they started (once a second): one that missed the
        /// start, or was knocked back to the lobby by a late message, gets back in instead of everyone waiting on it.</param>
        private void SendStartToAll(bool everyone = false)
        {
            if (everyone) _lastStartToAll = _now;
            var w = new Writer(Msg.Start).I32(MatchId).U32(Seed);
            WriteSeats(w);
            w.U8(_map);
            w.Bytes(Rules);
            var bytes = w.ToArray();
            foreach (var l in _links.Values) if (l.Peer > 0 && !l.MidMatch && (everyone || !l.StartAcked)) Send(l.Conn, bytes);
        }

        /// <summary>Which players' controls <paramref name="l"/> needs from us.</summary>
        private bool SendsTo(Link l, int p)
        {
            if (p >= Seats.Count) return false;
            var s = Seats[p];
            if (s.Bot) return false;
            return IsHost ? s.Peer != l.Peer : s.Peer == MyPeer;
        }

        private void SendInputs(Link l)
        {
            var w = new Writer(Msg.Inputs).I32(MatchId).I32(_layout).I32(Match.Tick);
            var blocks = 0;
            var players = Match.Players;
            var body = new List<int>();
            var repair = _now - l.LastRepair >= RepairEvery;
            var repaired = false;
            for (var p = 0; p < players; p++)
            {
                if (!SendsTo(l, p)) continue;
                var oldest = Math.Max(l.Acked[p] + 1, Match.Tick - Rollback.Ring / 2);
                var to = Match.KnownUpTo(p);
                if (to < oldest) continue;
                // the newest few: every message (so a lost message or two costs nothing)
                var from = Math.Max(oldest, to - ResendTicks + 1);
                body.Add(p); body.Add(from); body.Add(to);
                blocks++;
                // older ones they haven't confirmed: now and then (usually the confirmation is just still on its way)
                if (from > oldest && repair)
                {
                    body.Add(p); body.Add(oldest); body.Add(Math.Min(from - 1, oldest + MaxSendTicks - 1));
                    blocks++;
                    repaired = true;
                }
            }
            if (repaired) l.LastRepair = _now;
            w.U8(blocks);
            for (var b = 0; b < blocks; b++)
            {
                int p = body[b * 3], from = body[b * 3 + 1], to = body[b * 3 + 2];
                w.U8(p).I32(from).U8(to - from + 1);
                for (var t = from; t <= to; t++) { PlayerInput i; Match.TryGetInput(p, t, out i); w.Input(i); }
            }
            // acks: how far we have each player's controls
            w.U8(players);
            for (var p = 0; p < players; p++) w.I32(Match.KnownUpTo(p));
            Send(l.Conn, w.ToArray());
        }

        private void ReadInputs(Link l, Reader r)
        {
            if (r.I32() != MatchId || Match == null) return;
            if (r.I32() != _layout) return; // for another seating of the match (player numbers may differ)
            if (IsHost) l.LayoutAcked = _layout;
            l.RemoteTick = r.I32();
            l.InputsAt = _now;
            var blocks = r.U8();
            for (var b = 0; b < blocks; b++)
            {
                var p = r.U8();
                var from = r.I32();
                var n = r.U8();
                for (var k = 0; k < n; k++)
                {
                    var input = r.Input();
                    // only accept a player's controls from the PC that owns them (or the host passing them on)
                    if (p < Match.Players && p < Seats.Count && !Seats[p].Bot && Seats[p].Peer != MyPeer && (IsHost ? Seats[p].Peer == l.Peer : true))
                        Match.SetInput(p, from + k, input);
                }
            }
            var acks = r.U8();
            var first = IsHost && l.MidMatch && !l.StartAcked;
            for (var p = 0; p < acks && p < l.Acked.Length; p++) { var a = r.I32(); l.Acked[p] = first ? a : Math.Max(l.Acked[p], a); }
            if (IsHost) l.StartAcked = true;
        }

        // ------------------------------------------------------------------ leaving and coming back mid-match

        // ------------------------------------------------------------------ lag

        /// <summary>Ticks behind (0.3 s) before the match stops waiting for someone's controls.</summary>
        public const int LagStart = 36;
        /// <summary>Back in control once their controls are this close (0.15 s) for <see cref="LagSettle"/> seconds.</summary>
        public const int LagEnd = 18;
        public const double LagSettle = 0.4;
        private double _lagSendUntil;

        /// <summary>Every seat of <paramref name="peer"/> (not counting ones that left) is lagging.</summary>
        private bool AllLagging(int peer)
        {
            var any = false;
            foreach (var s in Seats)
            {
                if (s.Bot || s.Away || s.Peer != peer) continue;
                if (!s.Lagging) return false;
                any = true;
            }
            return any;
        }

        /// <summary>
        /// Host: someone's controls falling too far behind would make every PC stop and wait for them. Instead, past
        /// <see cref="LagStart"/> ticks, nobody steers them from their last known tick (they coast, drawn dimmed) and
        /// everyone else plays on; once their controls are close to on time again, they're steered again from the
        /// newest tick of theirs we have. Every PC is told the same ticks (the Away message), so all play it the same.
        /// The host can't lag behind itself: if the host is the slow one, everyone still waits.
        /// </summary>
        private void CheckLag()
        {
            var changed = false;
            for (var p = 0; p < Seats.Count && p < Match.Players; p++)
            {
                var s = Seats[p];
                if (s.Bot || s.Away || s.Peer == MyPeer) { s.Lagging = false; continue; }
                var known = Match.KnownUpTo(p);
                var behind = Match.Tick - 1 - known;
                if (!s.Lagging)
                {
                    // (someone coming back or new, whom the bot plays until their controls arrive: not lag)
                    if (Match.AwayAt(p, Match.Tick) || behind <= LagStart) continue;
                    // from the first tick we have no controls for: nothing played and checked before it changes (an
                    // earlier lag that has ended is kept as it was, see Rollback.PastLag)
                    var from = known + 1;
                    s.Lagging = true;
                    s.OnTimeSince = -1;
                    Match.SetAway(p, from, int.MaxValue, true);
                    changed = true;
                }
                else
                {
                    if (behind > LagEnd) { s.OnTimeSince = -1; continue; }
                    if (s.OnTimeSince < 0) { s.OnTimeSince = _now; continue; }
                    if (_now - s.OnTimeSince < LagSettle) continue;
                    s.Lagging = false;
                    // steered again from the next tick to play (not before: the ticks already played stay coasted)
                    Match.SetAway(p, Match.AwayFrom(p), Math.Max(known + 1, Match.Tick), true);
                    changed = true;
                }
            }
            if (!changed) return;
            _lagSendUntil = _now + 3.0; // (sent a few times: a lost message would leave a PC waiting)
            SendAway();
        }

        private bool AnyAway()
        {
            foreach (var s in Seats) if (s.Away) return true;
            return false;
        }

        /// <summary>Host: someone joined mid-match: give them back seats left empty (their own name first) and hand them the game.</summary>
        private void TakeBackSeats(Link l)
        {
            if (Match == null || l.Rejoined.Count > 0) return;
            // back on the tick a moment from now, so their controls have time to reach everyone
            var back = Match.Tick + 60;
            // whose seat is whose goes by Steam account: wait until this PC has said who its people are (its looks
            // message; it repeats it), unless no seat waiting has an account to match
            ulong[] mine;
            var known = _accounts.TryGetValue(l.Peer, out mine);
            // someone back before their old connection timed out (their PC crashed, or the network dropped): that one's
            // done with, so their seats wait for them now
            if (known)
            {
                var stale = new List<Link>();
                foreach (var o in _links.Values)
                {
                    if (o == l || o.Peer <= 0) continue;
                    ulong[] theirs;
                    if (!_accounts.TryGetValue(o.Peer, out theirs)) continue;
                    foreach (var a in mine) if (a != 0 && Array.IndexOf(theirs, a) >= 0 && !stale.Contains(o)) stale.Add(o);
                }
                foreach (var o in stale) Lost(o, "reconnected");
            }
            // (people have accounts here, so theirs is on its way: until it comes, there's no telling whose seat is
            // whose, nor whether an old connection of theirs, not timed out yet, is to be let go)
            if (!known)
            {
                foreach (var s in Seats) if (s.Away && s.Account != 0) return;
                foreach (var kv in _accounts) if (kv.Key != l.Peer) foreach (var a in kv.Value) if (a != 0) return;
            }
            for (var k = 0; k < l.Players.Count; k++)
            {
                if (Watching(l.Players[k].Value) || SeatOf(Seats, l.Peer, k) >= 0) continue;
                var want = l.Players[k].Key;
                var account = known && k < mine.Length ? mine[k] : 0UL;
                var seat = -1;
                // the same person (their account; by name only for people without one, e.g. a game over IP without
                // Steam). Never someone else's seat: a newcomer gets a seat of their own once they ready up (Reseat).
                for (var p = 0; p < Seats.Count && p < Match.Players; p++)
                {
                    var s = Seats[p];
                    if (!s.Away) continue;
                    if (account != 0 ? s.Account == account : s.Account == 0 && s.Name == want) { seat = p; break; }
                }
                if (seat < 0) continue;
                var taken = Seats[seat];
                taken.Away = false; taken.Peer = l.Peer; taken.Local = k; taken.Name = want; taken.Account = 0;
                Match.SetAway(seat, Match.AwayFrom(seat), back);
                l.Rejoined.Add(seat);
            }
            // nobody's seat waiting: they're given a new one once they ready up (see Reseat)
            if (l.Rejoined.Count == 0) return;
            Notice = Seats[l.Rejoined[0]].Name + " is back.";
            _anyBack = true;
            SendAway();
            SendRejoin(l);
        }

        /// <summary>The seat of <paramref name="peer"/>'s <paramref name="local"/>-th person (not away), or -1.</summary>
        private static int SeatOf(List<Seat> seats, int peer, int local)
        {
            for (var p = 0; p < seats.Count; p++) if (!seats[p].Bot && !seats[p].Away && seats[p].Peer == peer && seats[p].Local == local) return p;
            return -1;
        }

        /// <summary>Host: this PC should be handed the match as it is (it's coming in part-way, or the match was re-seated).</summary>
        private bool NeedsHandOver(Link l)
        {
            if (!IsHost || l.Peer <= 0 || Current != Stage.Playing || Match == null || l.LayoutAcked == _layout) return false;
            if (!l.MidMatch) return _layout > 0;
            // joined part-way: once they have a seat (or have been watching)
            if (l.LayoutAcked >= 0) return true;
            foreach (var s in Seats) if (!s.Bot && !s.Away && s.Peer == l.Peer) return true;
            return false;
        }

        private List<KeyValuePair<string, int>> PlayersOf(int peer)
        {
            if (peer == 0) return _localPlayers;
            foreach (var l in _links.Values) if (l.Peer == peer) return l.Players;
            return null;
        }

        private Link LinkOf(int peer)
        {
            foreach (var l in _links.Values) if (l.Peer == peer) return l;
            return null;
        }

        /// <summary>The team a colour is (-1: neither side's).</summary>
        private int TeamOfColour(int colour)
        {
            colour &= 7;
            return TeamColours[0] == colour ? 0 : TeamColours[1] == colour ? 1 : -1;
        }

        /// <summary>Host: a bot was taken out on this tick or later; seats can't be moved about until then.</summary>
        private int _botLeftTick = -1;

        /// <summary>Host: PCs the host removed (their seats go at the next re-seat), and their Steam accounts (kept out).</summary>
        private readonly HashSet<int> _kickedPeers = new HashSet<int>();
        private readonly HashSet<ulong> _kickedAccounts = new HashSet<ulong>();

        /// <summary>Host: the other PCs in the game that can be removed (peer number, their players' names).</summary>
        public List<KeyValuePair<int, string>> Kickable()
        {
            var list = new List<KeyValuePair<int, string>>();
            if (!IsHost) return list;
            var peers = new List<Link>();
            foreach (var l in _links.Values) if (l.Peer > 0) peers.Add(l);
            peers.Sort((a, b) => a.Peer.CompareTo(b.Peer));
            foreach (var l in peers)
            {
                var names = new List<string>();
                foreach (var p in l.Players) names.Add(string.IsNullOrEmpty(p.Key) ? "Player" : p.Key);
                list.Add(new KeyValuePair<int, string>(l.Peer, names.Count > 0 ? string.Join(" & ", names.ToArray()) : "Someone joining"));
            }
            return list;
        }

        /// <summary>
        /// Host: remove the PC <paramref name="peer"/> from the game. They're told and dropped; in a match a bot plays
        /// their players until the next re-seat takes their seats out (handed to every PC, like someone going to watch).
        /// Their Steam accounts can't come back into this game.
        /// </summary>
        public void Kick(int peer)
        {
            if (!IsHost || peer <= 0) return;
            Link l = null;
            foreach (var x in _links.Values) if (x.Peer == peer) l = x;
            if (l == null) return;
            ulong[] acc;
            if (_accounts.TryGetValue(peer, out acc)) foreach (var a in acc) if (a != 0) _kickedAccounts.Add(a);
            var names = new List<string>();
            foreach (var p in l.Players) names.Add(p.Key);
            _kickedPeers.Add(peer);
            // (three times: there's no answer to wait for, and if the only copy were lost they'd find out only when
            // the connection times out)
            var refuse = new Writer(Msg.Refuse).Str("The host removed you from the game.").ToArray();
            for (var k = 0; k < 3; k++) Send(l.Conn, refuse);
            Lost(l, "was removed by the host");
            Notice = (names.Count > 0 ? string.Join(" & ", names.ToArray()) : "A player") + (names.Count > 1 ? " were" : " was") + " removed from the game.";
            if (Current == Stage.Playing && Match != null) _seatsDirty = true;
        }

        /// <summary>Host: bots to take out at the next re-seat, by team (one entry each).</summary>
        private readonly List<int> _botsLeaving = new List<int>();

        /// <summary>
        /// Host, mid-match: take a bot off <paramref name="team"/> at the next re-seat (the last one on that team). For a
        /// bot with a person after it (someone who joined part-way): taking it out moves their player number, so it's done
        /// the way a join is, on a settled tick handed to every PC.
        /// </summary>
        public void BotLeavesAtReseat(int team)
        {
            if (!IsHost || Match == null) return;
            _botsLeaving.Add(team & 1);
            _seatsDirty = true;
        }

        /// <summary>Host: how many bots on <paramref name="team"/> are waiting to be taken out at the next re-seat.</summary>
        public int BotsLeaving(int team)
        {
            var n = 0;
            foreach (var t in _botsLeaving) if (t == (team & 1)) n++;
            return n;
        }

        /// <summary>
        /// Host, mid-match: give the match the seats everyone's players want now. Someone in the lobby who has readied up
        /// gets a new seat (joining the match part-way); someone whose colour is now the other side's changes team;
        /// someone who chose to watch gives up their seat. It's done on a settled tick: the game there is changed, every
        /// PC is handed it (with everyone's controls from then on), and plays on from it to where it was.
        /// </summary>
        private void Reseat()
        {
            if (!_seatsDirty || !IsHost || Match == null) return;
            var at = Math.Min(Match.Confirmed + 1, Match.Tick - 1);
            if (at <= _botLeftTick) return;
            var saved = Match.SavedAt(at);
            if (saved == null) return; // not settled yet: next frame
            if (saved.Phase == Phase.Picking || Match.State.Phase == Phase.Picking) return; // after the card pick
            var st = saved.Clone();
            var sim = Match.Sim;
            var seats = new List<Seat>();
            foreach (var s0 in Seats)
                seats.Add(new Seat { Peer = s0.Peer, Local = s0.Local, Team = s0.Team, Colour = s0.Colour, Symbol = s0.Symbol, Bot = s0.Bot, Away = s0.Away, Ready = s0.Ready, Name = s0.Name, Account = s0.Account });
            // bots added during the match have no seats yet
            var bot = 0;
            foreach (var s0 in seats) if (s0.Bot) bot++;
            for (var i = seats.Count; i < st.Players.Length; i++)
            {
                var t = st.Players[i].Team & 1;
                seats.Add(new Seat { Peer = 0, Local = -1, Bot = true, Ready = true, Team = t, Colour = TeamColours[t], Symbol = (BotLook(bot) >> 3) & 7, Name = BotNames.Pick(bot, SeatNames(seats)) });
                bot++;
            }
            if (seats.Count != st.Players.Length) return; // (shouldn't happen: a bot's seat taken away before its tick)
            var map = new List<int>();
            for (var i = 0; i < seats.Count; i++) map.Add(i);
            var news = new List<string>();

            // bots the host took out (the last on their team each; bots added during the match have seats here too)
            foreach (var team in _botsLeaving)
                for (var i = seats.Count - 1; i >= 0; i--)
                {
                    if (!seats[i].Bot || !st.Players[i].Bot || (st.Players[i].Team & 1) != team) continue;
                    var b = 0;
                    for (var j = 0; j < i; j++) if (seats[j].Bot) b++;
                    if (b < _bots.Count) _bots.RemoveAt(b); // (the lobby's bots are in the match's order)
                    sim.RemovePlayer(st, i);
                    seats.RemoveAt(i);
                    map.RemoveAt(i);
                    news.Add("A bot left the match.");
                    break;
                }
            _botsLeaving.Clear();

            // changing team, or going to watch (and the seats of PCs the host removed)
            for (var i = seats.Count - 1; i >= 0; i--)
            {
                var seat = seats[i];
                if (!seat.Bot && _kickedPeers.Contains(seat.Peer))
                {
                    news.Add(seat.Name + " was removed.");
                    sim.RemovePlayer(st, i);
                    seats.RemoveAt(i);
                    map.RemoveAt(i);
                    continue;
                }
                if (seat.Bot || seat.Away) continue;
                var list = PlayersOf(seat.Peer);
                if (list == null) continue; // (their PC is gone: Lost marks them away)
                if (seat.Local < 0 || seat.Local >= list.Count || Watching(list[seat.Local].Value))
                {
                    news.Add(seat.Name + " is watching.");
                    sim.RemovePlayer(st, i);
                    seats.RemoveAt(i);
                    map.RemoveAt(i);
                    continue;
                }
                var team = TeamOfColour(list[seat.Local].Value);
                if (team >= 0 && team != seat.Team)
                {
                    sim.ChangeTeam(st, i, team);
                    seat.Team = team;
                    seat.Colour = TeamColours[team];
                    news.Add(seat.Name + " changed team.");
                }
            }

            // joining: people with no seat who want one
            var peers = new List<int> { 0 };
            foreach (var l in _links.Values) if (l.Peer > 0) peers.Add(l.Peer);
            peers.Sort();
            foreach (var peer in peers)
            {
                var list = PlayersOf(peer);
                var link = LinkOf(peer);
                var inMatch = peer == 0 || (link != null && link.LayoutAcked >= 0);
                for (var k = 0; list != null && k < list.Count; k++)
                {
                    var look = list[k].Value;
                    if (Watching(look) || SeatOf(seats, peer, k) >= 0) continue;
                    if (!inMatch && (look & 64) == 0) continue; // still in the lobby: in once they're ready
                    if (!inMatch && HasSeatWaiting(seats, peer, k, list[k].Key)) continue; // (coming back: their own seat)
                    if (seats.Count >= MaxPlayers) break;
                    var team = TeamOfColour(look);
                    if (team < 0)
                    {
                        var red = 0;
                        foreach (var s0 in seats) if (s0.Team == 0) red++;
                        team = red * 2 <= seats.Count ? 0 : 1;
                    }
                    sim.AddPlayer(st, team, false);
                    seats.Add(new Seat { Peer = peer, Local = k, Team = team, Colour = TeamColours[team], Symbol = (look >> 3) & 7, Name = list[k].Key });
                    map.Add(-1);
                    news.Add(list[k].Key + (inMatch ? " is playing." : " joined the match."));
                }
            }

            if (news.Count == 0) { _seatsDirty = false; return; }
            if (sim.Cards != null) sim.Cards.Recompute(st);

            var old = Match;
            var oldTick = old.Tick;
            Seats.Clear();
            Seats.AddRange(seats);
            _layout++;
            var local = new bool[st.Players.Length];
            var bots = new bool[st.Players.Length];
            for (var p = 0; p < st.Players.Length; p++) { bots[p] = Seats[p].Bot; local[p] = !Seats[p].Bot && Seats[p].Peer == MyPeer; }
            Match = new Rollback(sim, st, local, bots, InputDelay, at);
            for (var p = 0; p < Match.Players; p++)
            {
                var o = map[p];
                if (bots[p]) continue;
                if (o >= 0)
                {
                    PlayerInput i;
                    for (var t = at; t < at + Rollback.Ring - 2; t++) if (old.TryGetInput(o, t, out i)) Match.Load(p, t, i);
                    Match.SetAway(p, old.AwayFrom(o), old.AwayUntil(o), old.CoastOf(o));
                    Match.SetPastLag(p, old.PastLag(o));
                }
                else Match.SetAway(p, at, oldTick + 60); // new: the bot plays them until their controls have had time to arrive
            }
            while (Match.Tick < oldTick) Match.Advance();
            foreach (var l in _links.Values) { l.Checks.Clear(); for (var k = 0; k < l.Acked.Length; k++) l.Acked[k] = at - 1; }
            _myChecks.Clear(); _theirChecks.Clear(); _theirNewest = int.MinValue; _lastChecked = at - at % ChecksumEvery;
            Notice = string.Join(" ", news.ToArray());
            _lobbyVersion++;
            foreach (var l in _links.Values) if (NeedsHandOver(l)) SendRejoin(l);
            // (and again next frame, in case someone else wants a change too)
        }

        /// <summary>
        /// Host: the game as it is now (a settled tick) and everyone's controls from then on, to a PC coming in part-way
        /// or after the match was re-seated. Sent until their controls for this seating arrive.
        /// </summary>
        private void SendRejoin(Link l) { SendRejoin(l, false); }

        /// <summary>
        /// Host: the match as it is, to <paramref name="l"/>. <paramref name="resync"/>: to a PC already playing this
        /// seating whose game has gone wrong (or fallen too far behind): it starts again from this.
        /// </summary>
        private bool SendRejoin(Link l, bool resync)
        {
            if (Match == null) return false;
            var at = Math.Min(Match.Confirmed + 1, Match.Tick - 1);
            var state = Match.SavedAt(at);
            if (state == null) return false; // not settled yet: next time
            l.RejoinSent = _now;
            if (resync) { l.ResyncAt = at; l.Checks.Clear(); DesyncTick = -1; }
            var w = new Writer(resync ? Msg.Resync : Msg.Rejoin).I32(MatchId).U32(Seed).I32(_layout);
            WriteSeats(w);
            w.U8(_map);
            w.Bytes(Rules);
            w.I32(at);
            WriteAway(w);
            w.BigBytes(StateCodec.Write(state));
            w.U8(Match.Players);
            for (var p = 0; p < Match.Players; p++)
            {
                var to = Match.IsBot(p) ? at - 1 : Math.Min(Match.KnownUpTo(p), at + Rollback.Ring - 3);
                w.I32(Math.Max(0, to - at + 1));
                for (var t = at; t <= to; t++) { PlayerInput i; Match.TryGetInput(p, t, out i); w.Input(i); }
            }
            // their copy of everyone's controls starts from that tick
            for (var k = 0; k < l.Acked.Length; k++) l.Acked[k] = at - 1;
            if (Log != null) Log((resync ? "resync" : "hand-over") + " to peer " + l.Peer + " at tick " + at + " fingerprint " + state.Checksum().ToString("x16"));
            Send(l.Conn, w.ToArray());
            return true;
        }

        private void WriteAway(Writer w)
        {
            w.I32(Match.Tick); // (when the host wrote it: a client takes only the newest)
            w.U8(Match.Players);
            // (flags: 1 left, the bot plays them; 2 lag, they coast)
            for (var p = 0; p < Match.Players; p++) w.I32(Match.AwayFrom(p)).I32(Match.AwayUntil(p)).U8((p < Seats.Count && Seats[p].Away ? 1 : 0) | (Match.CoastOf(p) ? 2 : 0)); // (a bot just taken out: the seats are one short for a moment)
            // and each one's earlier away time that has ended (kept as it was played: coasting, or the bot)
            for (var p = 0; p < Match.Players; p++)
            {
                var past = Match.PastLag(p);
                w.U8(past.Length / 3);
                foreach (var t in past) w.I32(t);
            }
        }

        private void SendAway()
        {
            if (Match == null) return;
            var w = new Writer(Msg.Away).I32(MatchId).I32(_layout);
            WriteAway(w);
            var bytes = w.ToArray();
            foreach (var l in _links.Values) if (l.Peer > 0 && !NeedsHandOver(l)) Send(l.Conn, bytes);
        }

        private void ReadAway(Reader r)
        {
            if (r.I32() != MatchId || Match == null || r.I32() != _layout) return;
            ReadAwayList(r);
        }

        private void ReadAwayList(Reader r)
        {
            var stamp = r.I32();
            var n = r.U8();
            var newer = stamp >= _awayStamp;
            if (newer) _awayStamp = stamp;
            var spans = new int[n, 3];
            for (var p = 0; p < n; p++) { spans[p, 0] = r.I32(); spans[p, 1] = r.I32(); spans[p, 2] = r.U8(); }
            var pasts = ReadPastLag(r, n);
            if (!newer) return; // an older list that arrived late: the newer one stands
            for (var p = 0; p < n; p++)
            {
                if (Match != null) { Match.SetAway(p, spans[p, 0], spans[p, 1], (spans[p, 2] & 2) != 0); Match.SetPastLag(p, pasts[p]); }
                if (p < Seats.Count) Seats[p].Away = (spans[p, 2] & 1) != 0;
            }
        }

        private static int[][] ReadPastLag(Reader r, int n)
        {
            var pasts = new int[n][];
            for (var p = 0; p < n; p++)
            {
                var c = r.U8();
                if (c > Rollback.MaxPast) throw new FormatException("bad lag list");
                pasts[p] = new int[c * 3]; // (from, until, kind)
                for (var k = 0; k < c * 3; k++) pasts[p][k] = r.I32();
            }
            return pasts;
        }

        /// <summary>
        /// Client: handed the match as it is: coming back or joining part-way, or the host re-seated it (someone joined,
        /// changed team or went to watch). Start from that game with everyone's controls from then on (and, if this PC
        /// was already playing, its own controls it had made since), then catch up to where it was.
        /// </summary>
        private void ReadRejoin(Reader r, bool resync)
        {
            var id = r.I32();
            var seed = r.U32();
            var layout = r.I32();
            // already have this one (a resync is this one again, put right: only for the match and seating we play)
            if (resync ? id != MatchId || Match == null || layout != _layout : id == MatchId && Match != null && layout <= _layout) return;
            var oldSeats = new List<Seat>(Seats);
            ReadSeats(r);
            _map = r.U8();
            var rules = r.Bytes();
            var at = r.I32();
            // the away list needs the match first: read it into a buffer, then the state
            var awayStamp = r.I32();
            var n = r.U8();
            var spans = new int[n, 3];
            for (var p = 0; p < n; p++) { spans[p, 0] = r.I32(); spans[p, 1] = r.I32(); spans[p, 2] = r.U8(); }
            var pastLag = ReadPastLag(r, n);
            var state = StateCodec.Read(r.BigBytes());
            var np = r.U8();
            var inputs = new List<PlayerInput[]>();
            for (var p = 0; p < np; p++)
            {
                var count = r.I32();
                if (count < 0 || count > Rollback.Ring) throw new FormatException("bad input count");
                var arr = new PlayerInput[count];
                for (var k = 0; k < count; k++) arr[k] = r.Input();
                inputs.Add(arr);
            }
            var old = id == MatchId ? Match : null;
            MatchId = id; Seed = seed;
            _layout = layout;
            Rules = rules;
            var sim = old != null ? old.Sim : _makeSim();
            var players = state.Players.Length;
            var local = new bool[players];
            var bots = new bool[players];
            for (var k = 0; k < players; k++) { bots[k] = k >= Seats.Count || Seats[k].Bot; local[k] = !bots[k] && Seats[k].Peer == MyPeer; }
            Match = new Rollback(sim, state, local, bots, InputDelay, at);
            for (var p = 0; p < inputs.Count && p < players; p++)
                for (var k = 0; k < inputs[p].Length; k++) Match.Load(p, at + k, inputs[p][k]);
            // this PC's own controls the host hasn't had yet (it was already playing): kept
            if (old != null)
                for (var p = 0; p < players; p++)
                {
                    if (!local[p]) continue;
                    var o = SeatOf(oldSeats, MyPeer, Seats[p].Local);
                    if (o < 0 || o >= old.Players) continue;
                    var from = at + (p < inputs.Count ? inputs[p].Length : 0);
                    PlayerInput i;
                    for (var t = from; t < at + Rollback.Ring - 2; t++) if (old.TryGetInput(o, t, out i)) Match.Load(p, t, i);
                }
            for (var p = 0; p < n; p++) { Match.SetAway(p, spans[p, 0], spans[p, 1], (spans[p, 2] & 2) != 0); Match.SetPastLag(p, pastLag[p]); if (p < Seats.Count) Seats[p].Away = (spans[p, 2] & 1) != 0; }
            _awayStamp = awayStamp;
            if (resync) Resynced++;
            if (Log != null)
            {
                var away = "";
                for (var p = 0; p < n; p++) if (spans[p, 0] != int.MaxValue) away += " p" + p + " " + spans[p, 0] + ".." + (spans[p, 1] == int.MaxValue ? "" : spans[p, 1].ToString()) + "/" + spans[p, 2];
                Log((resync ? "resynced from" : "handed") + " the host's game at tick " + at + " (seating " + layout + ", playing up to " + (old != null ? old.Tick : at) + ", " + players + " players, away:" + (away == "" ? " none" : away) + ")");
            }
            foreach (var l in _links.Values) for (var k = 0; k < l.Acked.Length; k++) l.Acked[k] = -1;
            _myChecks.Clear(); _theirChecks.Clear(); _theirNewest = int.MinValue; _lastChecked = at - at % ChecksumEvery;
            DesyncTick = -1;
            Current = Stage.Playing;
            Migrating = false;
            _started = _now;
            if (old != null) while (Match.Tick < old.Tick) Match.Advance();
        }

        // ------------------------------------------------------------------ desync check

        private void Checksums()
        {
            var confirmed = Match.Confirmed;
            for (var t = _lastChecked + ChecksumEvery; t <= confirmed && t < Match.Tick; t += ChecksumEvery)
            {
                // a client: not until the host has settled this tick (its fingerprint for it has come); if a later one has
                // come instead, that one went missing on the way: skip this tick
                if (!IsHost && !_theirChecks.ContainsKey(t)) { if (_theirNewest > t) { _lastChecked = t; continue; } break; }
                var s = Match.SavedAt(t);
                if (s == null && t > Match.Tick - Rollback.Ring + 8) break; // not settled yet (a replay is pending): try again next time
                if (s == null) { _lastChecked = t; continue; }             // fell out of the history: skip it
                _lastChecked = t;
                var hash = s.Checksum();
                _myChecks[t] = hash;
                var w = new Writer(Msg.Checksum).I32(MatchId).I32(_layout).I32(t).U64(hash);
                // the host's says who's away or coasting as of now (final for this tick): a client checks this tick only
                // once it has played it that way, so lag the host coasted doesn't look like a desync
                if (IsHost) WriteAway(w);
                var bytes = w.ToArray();
                foreach (var l in _links.Values) if (l.Peer >= 0) Send(l.Conn, bytes);
                if (IsHost) { foreach (var l in _links.Values) if (l.Peer > 0) CompareWith(l, t); }
                else Compare(t);
            }
            // forget old ones
            if (_myChecks.Count > 64) { var old = new List<int>(); foreach (var k in _myChecks.Keys) if (k < _lastChecked - 64 * ChecksumEvery) old.Add(k); foreach (var k in old) { _myChecks.Remove(k); _theirChecks.Remove(k); } }
        }

        /// <summary>Client: this PC's fingerprint against the host's. A difference is reported (the host puts it right).</summary>
        private void Compare(int tick)
        {
            ulong mine, theirs;
            if (!_myChecks.TryGetValue(tick, out mine) || !_theirChecks.TryGetValue(tick, out theirs)) return;
            ChecksCompared++;
            if (mine != theirs) Mismatch(tick, mine, theirs);
        }

        /// <summary>Host: a PC's fingerprint against the host's. A difference: hand that PC the game as the host has it.</summary>
        private void CompareWith(Link l, int tick)
        {
            ulong mine, theirs;
            if (!_myChecks.TryGetValue(tick, out mine) || !l.Checks.TryGetValue(tick, out theirs)) return;
            ChecksCompared++;
            if (mine == theirs) return;
            Mismatch(tick, mine, theirs);
            Resync(l, "desync at tick " + tick);
        }

        private void Mismatch(int tick, ulong mine, ulong theirs)
        {
            if (DesyncTick >= 0) return; // (one report until it's put right)
            DesyncTick = tick;
            Problem = "Desync at tick " + tick + ": the PCs' games differ. " + (IsHost ? "Handing them the game..." : "Waiting for the host's game...");
            if (Desynced != null && Match != null)
            {
                var s = Match.SavedAt(tick);
                try { Desynced(s != null ? tick : Match.Tick, s ?? Match.State, mine, theirs); } catch (Exception) { } // (a file that can't be written mustn't stop the match)
            }
        }

        /// <summary>
        /// Host: hand PC <paramref name="l"/> the game as it is here (the same hand-over as joining part-way), at most a
        /// few times a minute. Returns false if it's had too many.
        /// </summary>
        private bool Resync(Link l, string why)
        {
            if (Match == null || Current != Stage.Playing || l.Peer <= 0) return false;
            l.Resyncs.RemoveAll(t => _now - t > 60);
            if (l.Resyncs.Count >= MaxResyncsAMinute) { Problem = "Desync: a PC keeps drifting from the host's game (" + why + "). This is a bug; please report it."; return false; }
            if (!SendRejoin(l, true)) return false;
            l.Resyncs.Add(_now);
            Resynced++;
            if (Log != null) Log("resync of peer " + l.Peer + ": " + why);
            return true;
        }

        /// <summary>For the net log: things worth knowing afterwards (resyncs).</summary>
        public Action<string> Log;

        public void Dispose()
        {
            foreach (var l in _links.Values) if (l.Peer >= 0) Send(l.Conn, new Writer(Msg.Leave).ToArray());
            _t.Dispose();
            Current = Stage.Closed;
        }
    }
}
