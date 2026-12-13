using System;

namespace UltraPuck.Core
{
    /// <summary>
    /// The game rules. <see cref="Step"/> moves a <see cref="GameState"/> forward one tick from everyone's inputs,
    /// using only fixed-point maths, so the same state and inputs give exactly the same result on every PC.
    /// Nothing here touches Unity: the Unity side only draws the state and collects inputs.
    /// </summary>
    public sealed class Simulation
    {
        /// <summary>
        /// The map as it plays in the state last handed to this simulation (every public call that takes a state
        /// switches to it first): <see cref="BaseMap"/>, or its wide-net copy while anyone holds Giant Nets.
        /// </summary>
        public MapDef Map { get { return WideMapOf(_base, _wide); } }
        /// <summary>The map as loaded (the one every match starts on).</summary>
        public readonly MapDef BaseMap;
        /// <summary>
        /// New Map (a chaos card): the rinks it can move a match to, the same list in the same order on every PC (the
        /// game's own rinks; custom ones aren't on everyone's PC). Null or no other rink: New Map isn't offered.
        /// </summary>
        public MapDef[] MapPool;
        private readonly System.Collections.Generic.Dictionary<int, MapDef[]> _wideMaps = new System.Collections.Generic.Dictionary<int, MapDef[]>();
        private int _wide, _base;
        /// <summary>The rink <paramref name="s"/> is played on, before any Giant Nets (<see cref="GameState.MapNow"/>).</summary>
        public MapDef RinkOf(GameState s) { return BaseOf(s != null ? s.MapNow : 0); }
        private MapDef BaseOf(int now)
        {
            if (now < 0) return Generated(-now);
            return now > 0 && MapPool != null && now <= MapPool.Length && MapPool[now - 1] != null ? MapPool[now - 1] : BaseMap;
        }

        /// <summary>Random rinks played on in this match (by seed), each made once (RinkGen: the same on every PC).</summary>
        private readonly System.Collections.Generic.Dictionary<int, MapDef> _generated = new System.Collections.Generic.Dictionary<int, MapDef>();
        private MapDef Generated(int seed)
        {
            MapDef m;
            if (!_generated.TryGetValue(seed, out m)) _generated[seed] = m = RinkGen.Make(seed);
            return m;
        }

        /// <summary>
        /// A new random rink every goal (<see cref="Tuning.RinkEveryGoal"/>): after the goal, before the face-off, the
        /// match moves to a fresh random rink (its seed rolled from the match's own random numbers, so every PC rolls
        /// the same one; <see cref="GameState.MapNow"/> is minus the seed).
        /// </summary>
        private void NextRandomRink(GameState s)
        {
            var seed = 1 + (int)(s.NextRandom() % (uint)RinkGen.MaxSeed);
            if (-seed == s.MapNow) seed = seed % RinkGen.MaxSeed + 1;
            MoveRink(s, -seed);
        }
        /// <summary>Giant Nets copies that still make a difference: 1 = twice as wide, 2 = three times.</summary>
        public const int MaxWide = 2;
        /// <summary>The map with every net twice as wide (made the first time it's needed; the same on every PC).</summary>
        public MapDef WideMap { get { return WideMapOf(_base, 1); } }
        private MapDef WideMapOf(int now, int copies)
        {
            var map = BaseOf(now);
            if (copies <= 0) return map;
            copies = Math.Min(MaxWide, copies);
            var key = map == BaseMap ? 0 : now;
            MapDef[] wide;
            if (!_wideMaps.TryGetValue(key, out wide)) _wideMaps[key] = wide = new MapDef[MaxWide + 1];
            return wide[copies] ?? (wide[copies] = map.WithWideNets(1 + copies));
        }
        /// <summary>Does anyone in <paramref name="s"/> hold Giant Nets (the nets are wider)?</summary>
        public static bool WideNets(GameState s) { return WideCopies(s) > 0; }
        /// <summary>Giant Nets copies held by everyone in <paramref name="s"/> (they stack: one twice as wide, two three times).</summary>
        public static int WideCopies(GameState s)
        {
            var n = 0;
            if (s != null && s.Players != null)
                foreach (var p in s.Players) if (p != null && p.Stats != null) n += Math.Max(0, p.Stats.WideNets);
            return Math.Min(MaxWide, n);
        }
        /// <summary>Does anyone in <paramref name="s"/> hold Smash (checks deal damage %, knock-outs off the boards)?</summary>
        public static bool SmashOn(GameState s)
        {
            if (s == null || s.Players == null) return false;
            foreach (var p in s.Players) if (p != null && p.Stats != null && p.Stats.Smash > 0) return true;
            return false;
        }

        /// <summary>The map as it plays in <paramref name="s"/> (what to draw for it).</summary>
        public MapDef MapFor(GameState s) { return WideMapOf(s != null ? s.MapNow : 0, WideCopies(s)); }
        private void Use(GameState s) { _wide = WideCopies(s); _base = s != null ? s.MapNow : 0; _tick = s != null ? s.Tick : 0; }

        // ------------------------------------------------------------------ New Map

        /// <summary>The rinks New Map could move <paramref name="s"/> to (indexes into <see cref="MapPool"/>): every one but the rink it's on.</summary>
        private System.Collections.Generic.List<int> OtherRinks(GameState s)
        {
            var list = new System.Collections.Generic.List<int>();
            if (MapPool == null) return list;
            var on = RinkOf(s);
            for (var k = 0; k < MapPool.Length; k++) if (MapPool[k] != null && MapPool[k] != on) list.Add(k);
            return list;
        }

        /// <summary>
        /// New Map: the match moves to another rink, at random (the face-off after the pick puts everyone on it).
        /// Everything left on the old rink goes: Stone Walls, portals, ice, shots, Swap rocks, a Black Hole.
        /// </summary>
        public void NewMap(GameState s)
        {
            var other = OtherRinks(s);
            if (other.Count == 0) return;
            MoveRink(s, 1 + other[(int)(s.NextRandom() % (uint)other.Count)]);
        }

        private void MoveRink(GameState s, int now)
        {
            if (now == s.MapNow) return;
            s.MapNow = now;
            s.MapMoved = true;
            s.MapChanges++;
            s.Stones = new Stone[0]; s.StoneLaying = Fix.Zero; s.StoneLeft = Fix.Zero;
            s.Portals = new Portal[0]; s.PortalShots = new Shot[0]; s.PuckPortal = 0;
            s.Ice = new IcePoint[0]; s.IceLaying = Fix.Zero; s.IceLayTrail = 0;
            s.Shots = new Shot[0];
            s.HoleTime = Fix.Zero;
            s.Rocks = new Rock[0];
            for (var k = 0; k < s.ExtraPucks.Length; k++)
            {
                s.ExtraPucks[k].Portal = 0; s.ExtraPucks[k].StoneLaying = Fix.Zero; s.ExtraPucks[k].StoneLeft = Fix.Zero;
                s.ExtraPucks[k].IceLaying = Fix.Zero; s.ExtraPucks[k].IceTrail = 0;
            }
            Use(s);
        }

        // ------------------------------------------------------------------ More Pucks (extra pucks are rocks with Puck set)

        /// <summary>How many extra pucks More Pucks puts on the ice: one per copy anyone holds, at most <see cref="MaxExtraPucks"/>.</summary>
        public static int ExtraPucks(GameState s)
        {
            var n = 0;
            if (s != null && s.Players != null) foreach (var p in s.Players) if (p != null && p.Stats != null) n += Math.Max(0, p.Stats.ExtraPucks);
            return Math.Min(MaxExtraPucks, n);
        }

        /// <summary>More Pucks stacks to this many extra pucks (three on the ice); past it, it isn't offered.</summary>
        public const int MaxExtraPucks = 2;

        // Every puck the same: the puck being worked on is always the one in GameState's puck fields. The rules written for
        // the puck run for each extra puck by trading it in (In) and back out again (Out), so every card works on all of them.

        /// <summary>How many extra pucks are traded into the puck fields right now (0: the puck itself is there).</summary>
        private int _extraIn;
        /// <summary>A goal went in with an extra puck traded in: once it's traded back out, it becomes the puck (it's the one in the net).</summary>
        private bool _extraScored;

        /// <summary>Trade extra puck <paramref name="k"/> into the puck fields (k below 0: nothing to do).</summary>
        private void In(GameState s, int k)
        {
            if (k < 0) return;
            s.SwapPuck(k);
            _extraIn++;
        }

        /// <summary>Trade extra puck <paramref name="k"/> back out (after <see cref="In"/>).</summary>
        private void Out(GameState s, int k)
        {
            if (k < 0) return;
            s.SwapPuck(k);
            _extraIn--;
            if (_extraIn == 0 && _extraScored) { _extraScored = false; s.SwapPuck(k); } // the one that went in is the puck now
        }

        /// <summary>The extra puck to trade in so player <paramref name="i"/>'s puck is in the puck fields (-1: it's there already, or they have none).</summary>
        private static int PuckOf(GameState s, int i)
        {
            return i < 0 || s.Carrier == i ? -1 : s.ExtraCarriedBy(i);
        }

        /// <summary>Player <paramref name="i"/> lets go of whatever puck they hold, where it is (and any pass of theirs ends).</summary>
        private static void DropPucks(GameState s, int i, bool passesToo, FixVec2 vel, bool setVel)
        {
            if (s.Carrier == i) { s.Carrier = -1; s.PassFrom = -1; if (setVel) s.PuckVel = vel; }
            if (passesToo && s.PassFrom == i) s.PassFrom = -1;
            for (var k = 0; k < s.ExtraPucks.Length; k++)
            {
                if (s.ExtraPucks[k].Carrier == i) { s.ExtraPucks[k].Carrier = -1; s.ExtraPucks[k].PassFrom = -1; if (setVel) s.ExtraPucks[k].Vel = vel; }
                if (passesToo && s.ExtraPucks[k].PassFrom == i) s.ExtraPucks[k].PassFrom = -1;
            }
        }

        private Fix RockR(Rock rk) { return T.RockRadius; }
        private Fix RockW(Rock rk) { return T.RockWeight; }
        private Fix RockDragOf(Rock rk) { return T.RockDrag; }

        /// <summary>
        /// The extra pucks: <paramref name="reset"/> (a kick-off) takes them all away and puts the right number back,
        /// still, beside the kick-off spot (across the ice from it, alternating sides); otherwise only adds missing ones
        /// and takes away any too many (cards changed in free play).
        /// </summary>
        private void SyncExtraPucks(GameState s, bool reset)
        {
            var want = ExtraPucks(s);
            var list = new System.Collections.Generic.List<PuckSlot>();
            if (!reset) for (var k = 0; k < s.ExtraPucks.Length && k < want; k++) list.Add(s.ExtraPucks[k]);
            var have = list.Count;
            // across the ice: square to the line from one net to the other
            FixVec2 g0 = FixVec2.Zero, g1 = FixVec2.Right;
            foreach (var g in Map.Goals) { var c = (g.Min + g.Max) / Fix.Two; if (g.Team == 0) g0 = c; else g1 = c; }
            var along = (g1 - g0).Normalized;
            if (along.SqrLength.Raw == 0) along = FixVec2.Right;
            var across = new FixVec2(-along.Y, along.X);
            // a kick-off with two pucks: both either side of the spot, a little apart (with three: one on the spot,
            // one either side of it, below)
            if (reset && want == 1 && s.Carrier < 0 && s.PuckPos == Map.PuckSpot)
            {
                var half = Fix.Ratio(3, 2);
                var up = Map.PuckSpot + across * half;
                var down = Map.PuckSpot - across * half;
                if (Map.Inside(up) && Map.Inside(down) && RockFits(Map.PuckSpot, up, T.PuckRadius) && RockFits(Map.PuckSpot, down, T.PuckRadius))
                {
                    s.PuckPos = up;
                    s.ExtraPucks = new[] { PuckSlot.At(down) };
                    return;
                }
            }
            for (var k = have; k < want; k++)
            {
                var side = (k & 1) == 0 ? Fix.One : -Fix.One;
                var at = Map.PuckSpot;
                foreach (var far in new[] { Fix.FromInt(3 + 2 * (k / 2)), Fix.FromInt(2), Fix.Ratio(6, 5) })
                {
                    var tryAt = Map.PuckSpot + across * (far * side);
                    if (Map.Inside(tryAt) && RockFits(Map.PuckSpot, tryAt, T.PuckRadius)) { at = tryAt; break; }
                }
                list.Add(PuckSlot.At(at));
            }
            if (reset || list.Count != s.ExtraPucks.Length) s.ExtraPucks = list.ToArray();
        }
        public readonly Tuning T;
        /// <summary>
        /// Which bot brain each team's bots use, newest highest: 5 wavedashing, someone always staying back, no passes back or across near their own net, 4 defenders who cover the shooting lane and mark, 3 no pass back with a clear look at the net, 2 bank shots off the boards, 1 going where the puck
        /// will be and one chaser a team, 0 the first. Always the newest in the game (<see cref="NewestBrain"/>); the
        /// bot-vs-bot scoreboard (BotBench) sets one team to an older one to compare.
        /// </summary>
        public readonly int[] BotBrain = { NewestBrain, NewestBrain };
        public const int NewestBrain = 5;
        /// <summary>The cards in play, or null for no cards (then no picks happen after goals).</summary>
        public readonly CardLibrary Cards;

        public Simulation(MapDef map, Tuning tuning = null, CardLibrary cards = null)
        {
            if (map == null) throw new ArgumentNullException("map");
            BaseMap = map;
            T = tuning ?? new Tuning();
            Cards = cards;
            // Wavedash for everyone: nobody needs the card, so it's never offered
            var wave = T.WavedashForAll && cards != null ? cards.ById(WavedashId) : null;
            if (wave != null && Array.IndexOf(T.CardsOff ?? new int[0], wave.Index) < 0)
            {
                var off = new System.Collections.Generic.List<int>(T.CardsOff ?? new int[0]) { wave.Index };
                T.CardsOff = off.ToArray();
            }
            // every card switched off: no card picks after goals at all
            if (cards != null && T.CardsOff != null && cards.Cards.Count > 0)
            {
                var off = new System.Collections.Generic.HashSet<int>(T.CardsOff);
                var allOff = true;
                foreach (var c in cards.Cards) allOff &= off.Contains(c.Index);
                if (allOff) T.CardsAfterGoals = false;
            }
        }

        /// <summary>
        /// The match's starting chaos cards (<see cref="Tuning.StartChaos"/>): only chaos cards that last (not New Map or
        /// Purification, which do their thing once when taken), each at most as many times as a person may hold it.
        /// </summary>
        public int[] StartingChaos()
        {
            var list = new System.Collections.Generic.List<int>();
            if (Cards == null || T.StartChaos == null) return list.ToArray();
            foreach (var c in T.StartChaos)
            {
                if (!Cards.IsChaosIndex(c) || Cards.IsPurify(c) || Cards.IsNewMap(c)) continue;
                var d = Cards.Cards[c];
                var max = d.FreeMax > 0 ? d.FreeMax : d.MaxPerPlayer > 0 ? d.MaxPerPlayer : 9;
                var have = 0;
                foreach (var x in list) if (x == c) have++;
                if (have < max) list.Add(c);
            }
            list.Sort();
            return list.ToArray();
        }

        /// <summary>
        /// Can a match start with this card held (<see cref="Tuning.StartCards"/>)? Not chaos cards (they have their own
        /// starting list), nor cards that hand out other cards when taken (Choose, Double Card), nor Wavedash when
        /// everyone has it anyway.
        /// </summary>
        public static bool CanStartWith(CardLibrary lib, int card, bool wavedashForAll)
        {
            if (lib == null || card < 0 || card >= lib.Cards.Count) return false;
            var d = lib.Cards[card];
            if (d.Chaos || lib.IsChoose(card) || lib.IsDouble(card)) return false;
            return !(wavedashForAll && d.Id == WavedashId);
        }

        /// <summary>
        /// The starting cards (<see cref="Tuning.StartCards"/>): each player gets each one, as far as the usual card
        /// rules allow, the same on every PC. One-a-team cards (Swap, Portal Gun: "maxTeam") go first, to the first
        /// players on each team who may have them; cards that need a teammate's card ("requires") go last. Bots skip
        /// "noBots" cards, small teams skip "minTeam" ones, and without Multiple utilities nobody gets a second utility
        /// (the next teammate gets it instead). True if anyone was given a card.
        /// </summary>
        public bool GiveStartingCards(GameState s)
        {
            if (Cards == null || T.StartCards == null || T.StartCards.Length == 0) return false;
            var list = new System.Collections.Generic.List<int>();
            foreach (var c in T.StartCards)
                if (!list.Contains(c) && CanStartWith(Cards, c, T.WavedashForAll)) list.Add(c);
            Func<int, int> stage = c => Cards.Cards[c].MaxPerTeam > 0 ? 0 : Cards.Cards[c].Requires != null ? 2 : 1;
            list.Sort((a, b) => stage(a) != stage(b) ? stage(a).CompareTo(stage(b)) : a.CompareTo(b));
            var gave = false;
            foreach (var c in list)
            {
                var d = Cards.Cards[c];
                foreach (var p in s.Players)
                {
                    if (d.NoBots && p.Bot) continue;
                    if (d.MinTeam > 0)
                    {
                        var size = 0;
                        foreach (var q in s.Players) if (q.Team == p.Team) size++;
                        if (size < d.MinTeam) continue;
                    }
                    if (d.Requires != null && !Cards.TeamHas(s, p.Team, d.Requires)) continue;
                    if (Array.IndexOf(p.Cards, c) >= 0 || Cards.TeamFull(s, p, c)) continue;
                    if (!T.MultiUtility && Cards.IsUtilityIndex(c) && Cards.UtilityHeld(p) != null) continue;
                    var cards = new int[p.Cards.Length + 1];
                    Array.Copy(p.Cards, cards, p.Cards.Length);
                    cards[cards.Length - 1] = c;
                    p.Cards = cards;
                    gave = true;
                }
            }
            return gave;
        }

        /// <summary>The Wavedash card (the match rule <see cref="Tuning.WavedashForAll"/> keeps it out of every offer).</summary>
        public const string WavedashId = "ultrapuck.wavedash";

        /// <summary>Stored checks a player can hold.</summary>
        public static Fix MaxDashes(PlayerState p) { return Fix.FromInt(1 + Math.Max(0, Math.Min(9, p.Stats.ExtraDashes))); }

        /// <summary>Seconds to recharge one check.</summary>
        public Fix DashRecharge(PlayerState p)
        {
            var cd = T.DashCooldown * Fix.Clamp(p.Stats.DashCooldown, Fix.Ratio(1, 10), Fix.FromInt(5));
            return p.RageTime > Fix.Zero ? cd * T.RageDashCooldown : cd; // RAGE: dashes come back 90% sooner
        }

        // ------------------------------------------------------------------ cards

        /// <summary>
        /// Start a card pick for <paramref name="pickers"/> (player indexes): each is offered a few cards and play
        /// waits until they've all chosen (or the time runs out, which picks for them). Does nothing without cards.
        /// </summary>
        public void StartPicking(GameState s, System.Collections.Generic.IList<int> pickers)
        {
            Use(s);
            if (Cards == null || Cards.Cards.Count == 0) return;
            var any = false;
            foreach (var q in s.Players) { q.Gifts = new int[0]; q.ChaosTook = new int[0]; } // last pick's Double Card and chaos cards are old news
            var teamOffer = new int[2][];
            // people draw first, so a Team Vote offer can hold cards bots aren't offered
            var order = new System.Collections.Generic.List<int>();
            foreach (var i in pickers) if (i >= 0 && i < s.Players.Length && !s.Players[i].Bot) order.Add(i);
            foreach (var i in pickers) if (i >= 0 && i < s.Players.Length && s.Players[i].Bot) order.Add(i);
            foreach (var i in order)
            {
                if (i < 0 || i >= s.Players.Length) continue;
                var p = s.Players[i];
                // Team Vote and Same Draw: the first picker on a team draws the offer, and the rest of the team sees the same cards
                var shared = T.TeamVote || T.SameDraw;
                if (shared && teamOffer[p.Team & 1] != null) p.Offer = (int[])teamOffer[p.Team & 1].Clone();
                else p.Offer = Cards.DrawOffer(s, i, Math.Max(1, Math.Min(5, T.CardsOffered)), T.CardsOff);
                // every switched-on card is one they can't have (all off, or only Speed Up on and its one copy taken, or
                // only the Portal Gun on and a teammate has it): no pick for them (switched-off cards never stand in);
                // if that's everyone, there's no card pick at all
                // now and then a chaos card on top of the hand (last in the offer; a shared hand's is the whole team's)
                if (p.Offer.Length > 0 && !(shared && teamOffer[p.Team & 1] != null))
                {
                    var chaosOff = T.CardsOff;
                    var noRinks = OtherRinks(s).Count == 0;
                    if (T.TeamVote || noRinks)
                    {
                        var list = new System.Collections.Generic.List<int>();
                        if (T.CardsOff != null) list.AddRange(T.CardsOff);
                        foreach (var c in Cards.Cards)
                            if ((T.TeamVote && Cards.IsPurify(c.Index)) || (noRinks && Cards.IsNewMap(c.Index))) list.Add(c.Index);
                        chaosOff = list.ToArray();
                    }
                    var chaos = Cards.ChaosRoll(s, i, T.ChaosPerMille, chaosOff, T.MultiChaos);
                    if (chaos >= 0)
                    {
                        var with = new int[p.Offer.Length + 1];
                        Array.Copy(p.Offer, with, p.Offer.Length);
                        with[with.Length - 1] = chaos;
                        p.Offer = with;
                    }
                }
                if (shared && teamOffer[p.Team & 1] == null) teamOffer[p.Team & 1] = p.Offer;
                p.Picked = -1;
                p.Hover = 0;
                p.PickKind = 0;
                p.Rerolls = 0;
                p.PickHeld = false;
            }
            if (T.TeamVote || T.SameDraw) for (var team = 0; team < 2; team++) OnePickerGets(s, team, order);
            foreach (var i in order) any |= s.Players[i].Offer.Length > 0;
            if (!any) return;
            // a card round for each team offered cards (someone joining part-way catches up to this)
            if (!T.FreePlay)
                for (var team = 0; team < 2; team++)
                {
                    var had = false;
                    foreach (var i in order) had |= (s.Players[i].Team & 1) == team && s.Players[i].Offer.Length > 0;
                    if (had) s.TeamRounds[team]++;
                }
            s.Carrier = -1;
            for (var k = 0; k < s.ExtraPucks.Length; k++) s.ExtraPucks[k].Carrier = -1;
            s.Phase = Phase.Picking;
            s.PhaseTime = T.PickTime;
        }

        /// <summary>
        /// Team Vote / Same Draw: a card only one player a team may have (Portal Gun, Swap: "maxTeam") isn't in the team's
        /// shared hand. It goes into just one picker's hand (a person if there is one, at random), in place of the card in
        /// that spot; everyone else gets a fresh card there instead.
        /// </summary>
        private void OnePickerGets(GameState s, int team, System.Collections.Generic.List<int> order)
        {
            var pickers = new System.Collections.Generic.List<int>();
            foreach (var i in order) if ((s.Players[i].Team & 1) == team && s.Players[i].Offer.Length > 0) pickers.Add(i);
            if (pickers.Count == 0) return;
            // worked out from one fixed copy of the shared hand, one spot at a time (so it can never go round in circles)
            var shared = (int[])s.Players[pickers[0]].Offer.Clone();
            var lucky = new int[shared.Length];
            var fresh = new int[shared.Length];
            var used = new System.Collections.Generic.List<int>(shared);
            if (T.CardsOff != null) used.AddRange(T.CardsOff);
            var any = false;
            for (var k = 0; k < shared.Length; k++)
            {
                lucky[k] = -1; fresh[k] = -1;
                var card = shared[k];
                if (card < 0 || card >= Cards.Cards.Count || Cards.Cards[card].MaxPerTeam <= 0) continue;
                any = true;
                // a fresh card for that spot (not one already in the hand, nor another one-a-team card): may be none
                foreach (var c in Cards.DrawOffer(s, pickers[0], Cards.Cards.Count, used.ToArray()))
                    if (Cards.Cards[c].MaxPerTeam <= 0) { fresh[k] = c; used.Add(c); break; }
                // (nothing switched on is left for that spot: the others just have one card fewer there; switched-off
                // cards never stand in)
                // the one who gets it: a person if any can, else a bot
                var people = new System.Collections.Generic.List<int>();
                var anyone = new System.Collections.Generic.List<int>();
                foreach (var i in pickers)
                {
                    if (Cards.TeamFull(s, s.Players[i], card) || Array.IndexOf(s.Players[i].Cards, card) >= 0) continue;
                    anyone.Add(i);
                    if (!s.Players[i].Bot) people.Add(i);
                }
                var from = people.Count > 0 ? people : anyone;
                if (from.Count > 0) lucky[k] = from[(int)(s.NextRandom() % (uint)from.Count)];
            }
            if (!any) return;
            // each picker's hand: the shared one, with the one-a-team card only for its one player, a fresh card (or
            // nothing) there for the rest
            foreach (var i in pickers)
            {
                var hand = new System.Collections.Generic.List<int>(shared.Length);
                for (var k = 0; k < shared.Length; k++)
                {
                    var card = shared[k];
                    var special = card >= 0 && card < Cards.Cards.Count && Cards.Cards[card].MaxPerTeam > 0;
                    if (!special) hand.Add(card);
                    else if (lucky[k] == i) hand.Add(card);
                    else if (fresh[k] >= 0) hand.Add(fresh[k]);
                }
                s.Players[i].Offer = hand.ToArray();
            }
        }

        /// <summary>
        /// Cards a stand-in card (handed out when nothing switched on is left) must not be: another utility for someone
        /// who has one (it would replace theirs without them choosing to).
        /// </summary>
        private int[] StandInOff(PlayerState p)
        {
            if (T.MultiUtility || Cards.UtilityHeld(p) == null) return null;
            var off = new System.Collections.Generic.List<int>();
            foreach (var c in Cards.Cards) if (Cards.IsUtilityIndex(c.Index)) off.Add(c.Index);
            return off.ToArray();
        }

        /// <summary>
        /// New Hand: a fresh offer for player <paramref name="i"/> (none of the cards just shown, unless too few are left).
        /// Team Vote / Same Draw: the whole team's shared hand is re-rolled, and everyone on it chooses again.
        /// </summary>
        private void Reroll(GameState s, int i)
        {
            var p = s.Players[i];
            p.Rerolls++;
            var count = Math.Max(1, Math.Min(5, T.CardsOffered));
            var off = new System.Collections.Generic.List<int>(p.Offer);
            if (T.CardsOff != null) off.AddRange(T.CardsOff);
            var hand = new System.Collections.Generic.List<int>(Cards.DrawOffer(s, i, count, off.ToArray()));
            if (hand.Count < count)
            {
                // not enough new cards left: top up with ones seen before
                var off2 = new System.Collections.Generic.List<int>(hand);
                if (T.CardsOff != null) off2.AddRange(T.CardsOff);
                hand.AddRange(Cards.DrawOffer(s, i, count - hand.Count, off2.ToArray()));
            }
            if (hand.Count == 0) return;
            // a chaos card that flew in stays (it's not part of the hand)
            foreach (var c in p.Offer) if (Cards.IsChaosIndex(c)) hand.Add(c);
            if (!(T.TeamVote || T.SameDraw)) { p.Offer = hand.ToArray(); p.Hover = 0; p.PickHeld = true; return; }
            var order = new System.Collections.Generic.List<int>();
            for (var pass = 0; pass < 2; pass++)
                for (var j = 0; j < s.Players.Length; j++)
                {
                    var q = s.Players[j];
                    if (q.Team != p.Team || q.Offer.Length == 0 || q.PickKind != 0 || q.Bot != (pass == 1)) continue;
                    q.Offer = hand.ToArray(); q.Picked = -1; q.Hover = 0; q.PickHeld = true;
                    order.Add(j);
                }
            OnePickerGets(s, p.Team & 1, order);
        }

        /// <summary>Double Card: one random card for player <paramref name="i"/>, with the usual limits (never a card giver, never another utility for someone who has one).</summary>
        private int GiveRandom(GameState s, int i, int not = -1)
        {
            var p = s.Players[i];
            var off = new System.Collections.Generic.List<int>(Cards.CardGivers());
            if (not >= 0) off.Add(not); // (Double Card's second card isn't its first again)
            if (T.CardsOff != null) off.AddRange(T.CardsOff);
            var utilities = StandInOff(p);
            if (utilities != null) off.AddRange(utilities);
            var got = Cards.DrawOffer(s, i, 1, off.ToArray());
            if (got.Length == 0) return -1;
            GiveCard(s, p, got[0]);
            return got[0];
        }

        /// <summary>The team that just conceded picks (after every goal, as in ROUNDS); both teams while anyone holds Double Dip.</summary>
        private void PickAfterGoal(GameState s)
        {
            var both = false;
            foreach (var q in s.Players) if (q.Stats != null && q.Stats.DoubleDip > 0) both = true;
            var pickers = new System.Collections.Generic.List<int>();
            for (var i = 0; i < s.Players.Length; i++) if (both || s.Players[i].Team != s.LastScorer) pickers.Add(i);
            StartPicking(s, pickers);
        }

        private void StepPicking(GameState s, PlayerInput[] inputs, Fix dt, bool end = false)
        {
            var waiting = false;
            var picked = new System.Collections.Generic.List<int>();
            var redrawn = new bool[s.Players.Length];
            // New Hand: the card screen sends a re-roll (once a pick per copy held) while still choosing
            // (a request, not the utility button's press: a button already held when the pick started, or a press
            // between two ticks, was missed)
            for (var i = 0; i < s.Players.Length && !end; i++)
            {
                var p = s.Players[i];
                var input = InputOf(inputs, i);
                if (input.Pick != PlayerInput.Reroll || p.PickHeld || p.Offer.Length == 0 || p.Picked >= 0 || p.PickKind != 0 || p.Rerolls >= Cards.NewHands(p)) continue;
                Reroll(s, i);
                for (var j = 0; j < s.Players.Length; j++)
                    if (j == i || ((T.TeamVote || T.SameDraw) && s.Players[j].Team == p.Team)) redrawn[j] = true;
            }
            for (var i = 0; i < s.Players.Length; i++)
            {
                var p = s.Players[i];
                var input = InputOf(inputs, i);
                p.PrevButtons = input.Buttons;
                if (p.Offer.Length == 0 || p.Picked >= 0 || end) continue;
                // the tick a hand was re-rolled: a pick this tick was for the old hand, so it waits for the new one
                if (redrawn[i]) { waiting = true; continue; }
                // new cards: the pick still being sent is for the old ones, so wait until it's let go
                if (p.PickHeld) { if (input.Pick == 0) p.PickHeld = false; waiting = true; continue; }
                p.Hover = input.Hover <= p.Offer.Length ? input.Hover : (byte)0;
                if (input.Pick >= 1 && input.Pick <= p.Offer.Length) { p.Picked = p.Offer[input.Pick - 1]; picked.Add(i); }
                else waiting = true;
            }
            s.PhaseTime -= dt;

            // Team Vote: each team's most-voted card (a tie, or nobody voting, is settled at random) goes to everyone on it
            // (not when choosing from the deck after a Choose: everyone picks their own there)
            var deckRound = false;
            foreach (var p in s.Players) if (p.Offer.Length > 0 && p.PickKind == 1) deckRound = true;
            var vote = T.TeamVote && !deckRound;
            if (!vote && !end)
            {
                // every other way of picking: a pick is taken the moment it's made (Choose's deck, New Hand's fresh hand and
                // Double Card's cards straight away; a one-a-team card gone from teammates' hands). The ones made on the
                // same tick go in a random order, so neither player slot is favoured.
                for (var k = picked.Count - 1; k > 0; k--)
                {
                    var j = (int)(s.NextRandom() % (uint)(k + 1));
                    var x = picked[k]; picked[k] = picked[j]; picked[j] = x;
                }
                var any = false;
                foreach (var i in picked)
                {
                    var p = s.Players[i];
                    if (p.Offer.Length == 0 || p.Picked < 0) continue;
                    var had = p.Cards.Length;
                    var more = TakePicked(s, p);
                    any = true;
                    // every card that came with it (Double Card's two as well, not just the last)
                    for (var c = had; c < p.Cards.Length; c++) OneATeamTaken(s, p, p.Cards[c]);
                    if (more) { OneATeamInDecks(s); s.PhaseTime = Fix.Max(s.PhaseTime, T.PickTime); } // a fresh clock for their next pick
                }
                if (any) Cards.Recompute(s);
                waiting = false;
                foreach (var p in s.Players) waiting |= p.Offer.Length > 0;
            }
            if (waiting && !end && (T.PickTime <= Fix.Zero || s.PhaseTime > Fix.Zero)) return; // a pick time of 0: no limit
            if (vote) for (var team = 0; team < 2; team++) TeamVoteResult(s, team);

            // everyone chose (or time's up: a random card for anyone who didn't)
            var again = false;
            foreach (var p in s.Players)
            {
                if (p.Offer.Length == 0) continue;
                if (p.Picked < 0) p.Picked = p.Offer[(int)(s.NextRandom() % (uint)p.Offer.Length)];
                again |= TakePicked(s, p);
            }
            // the host ended the pick: Choose's deck too gets a random card, straight away
            if (again && end)
            {
                foreach (var p in s.Players)
                {
                    if (p.Offer.Length == 0) continue;
                    p.Picked = p.Offer[(int)(s.NextRandom() % (uint)p.Offer.Length)];
                    TakePicked(s, p);
                }
                again = false;
            }
            Cards.Recompute(s);
            if (again)
            {
                OneATeamInDecks(s);
                s.PhaseTime = T.PickTime; // a fresh clock for the deck pick
                return;
            }
            PlacePylons(s);
            PruneRocks(s);
            SyncExtraPucks(s, false); // More Pucks picked (or let go) in free play, which carries on without a face-off
            var moved = s.MapMoved;
            s.MapMoved = false;
            if (T.FreePlay && !moved) s.Phase = Phase.Play; // free play: carry on where everyone stands (unless the rink changed)
            else
            {
                FaceOff(s, true); // (the spots everyone went to before the pick)
                s.PhaseTime += T.PickOutroTime; // the countdown waits for the cards to leave the screen
                // ...and for Double Card's two cards to be shown
                var gifted = false;
                foreach (var q in s.Players) gifted |= q.Gifts.Length > 0;
                if (gifted) s.PhaseTime += T.GiftRevealTime;
                // ...and for the chaos cards picked to be shown to everyone
                var chaos = false;
                foreach (var q in s.Players) chaos |= q.ChaosTook.Length > 0;
                if (chaos) s.PhaseTime += T.ChaosRevealTime;
            }
        }

        /// <summary>
        /// Choose's deck, once everyone has taken this round's card: a one-a-team card (Swap, Portal Gun: "maxTeam") is only
        /// left where a teammate may still take it. Each deck was made as its player took Choose, so a teammate taking
        /// Choose (both decks would have it) or Double Card (it may have handed it out) in the same pick isn't in it yet:
        /// gone from the deck of anyone whose team now has enough, and with more decks than places left, kept in just
        /// that many (people before bots, at random).
        /// </summary>
        private void OneATeamInDecks(GameState s)
        {
            foreach (var c in Cards.Cards)
            {
                if (c.MaxPerTeam <= 0) continue;
                for (var team = 0; team < 2; team++)
                {
                    var people = new System.Collections.Generic.List<int>();
                    var bots = new System.Collections.Generic.List<int>();
                    for (var i = 0; i < s.Players.Length; i++)
                    {
                        var p = s.Players[i];
                        if ((p.Team & 1) != team || p.PickKind != 1 || Array.IndexOf(p.Offer, c.Index) < 0) continue;
                        if (Cards.TeamFull(s, p, c.Index)) { DropFromDeck(p, c.Index); continue; }
                        (p.Bot ? bots : people).Add(i);
                    }
                    var holders = 0;
                    foreach (var q in s.Players) if ((q.Team & 1) == team && Array.IndexOf(q.Cards, c.Index) >= 0) holders++;
                    var places = Math.Max(0, c.MaxPerTeam - holders);
                    var keep = new System.Collections.Generic.List<int>();
                    foreach (var from in new[] { people, bots })
                        while (keep.Count < places && from.Count > 0)
                        {
                            var k = (int)(s.NextRandom() % (uint)from.Count);
                            keep.Add(from[k]);
                            from.RemoveAt(k);
                        }
                    foreach (var from in new[] { people, bots })
                        foreach (var i in from) DropFromDeck(s.Players[i], c.Index);
                }
            }
        }

        /// <summary>
        /// <paramref name="p"/> just took <paramref name="card"/>: if it's one only so many a team may have (Swap, Portal Gun)
        /// and their team now has enough, it's gone from their teammates' cards: in a hand, a fresh card takes its place
        /// (none left: it just goes); in Choose's deck it just goes. A teammate who picked it on this same tick chooses again.
        /// </summary>
        private void OneATeamTaken(GameState s, PlayerState p, int card)
        {
            if (card < 0 || card >= Cards.Cards.Count || Cards.Cards[card].MaxPerTeam <= 0) return;
            for (var qi = 0; qi < s.Players.Length; qi++)
            {
                var q = s.Players[qi];
                if (q == p || q.Team != p.Team || q.Offer.Length == 0 || Array.IndexOf(q.Offer, card) < 0 || !Cards.TeamFull(s, q, card)) continue;
                if (q.Picked == card) q.Picked = -1;
                q.Hover = 0;
                q.PickHeld = true; // (a pick on its way for the old cards waits until it's let go)
                if (q.PickKind == 1) { DropFromDeck(q, card); continue; }
                var off = new System.Collections.Generic.List<int>(q.Offer);
                if (T.CardsOff != null) off.AddRange(T.CardsOff);
                var fresh = Cards.DrawOffer(s, qi, 1, off.ToArray());
                var hand = new System.Collections.Generic.List<int>(q.Offer);
                var at = hand.IndexOf(card);
                // nothing switched on left: that card just goes (switched-off cards never stand in)
                var stand = fresh.Length > 0 ? fresh[0] : -1;
                if (stand >= 0) hand[at] = stand;
                else if (hand.Count > 1) hand.RemoveAt(at);
                q.Offer = hand.ToArray();
            }
        }

        /// <summary>Take <paramref name="card"/> out of <paramref name="p"/>'s deck (never its last card).</summary>
        private static void DropFromDeck(PlayerState p, int card)
        {
            if (p.Offer.Length <= 1) return;
            var list = new System.Collections.Generic.List<int>(p.Offer);
            list.Remove(card);
            p.Offer = list.ToArray();
            p.Hover = 0;
        }

        /// <summary>
        /// <paramref name="p"/> takes the card they picked (<see cref="PlayerState.Picked"/>): it's theirs, their offer is
        /// cleared, and its effect on picking happens (Choose: the deck is offered next, Double Card: two random cards).
        /// True when another pick follows (Choose's deck).
        /// </summary>
        private bool TakePicked(GameState s, PlayerState p)
        {
            // one a teammate has just taken (only so many a team, like the Portal Gun): the next card offered instead
            if (p.Picked >= 0 && Cards.TeamFull(s, p, p.Picked))
            {
                var other = -1;
                var at = Array.IndexOf(p.Offer, p.Picked);
                for (var k = 1; k < p.Offer.Length && other < 0; k++)
                {
                    var c = p.Offer[(at + k) % p.Offer.Length];
                    if (!Cards.TeamFull(s, p, c)) other = c;
                }
                p.Picked = other; // (none left they may have: nothing; switched-off cards never stand in)
            }
            var took = p.Picked;
            var kind = p.PickKind;
            var wasDeck = kind == 1;
            var oldOffer = p.Offer;
            // a chaos card picked in a card round (not catching up mid-match): everyone is shown it before the countdown
            if (took >= 0 && s.Phase == Phase.Picking && Cards.IsChaosIndex(took))
            {
                // (Purification takes the others' chaos cards away, so those aren't news any more)
                if (Cards.IsPurify(took))
                    foreach (var q in s.Players)
                    {
                        var left = new System.Collections.Generic.List<int>();
                        foreach (var c in q.ChaosTook) if (Cards.IsPurify(c)) left.Add(c);
                        if (left.Count != q.ChaosTook.Length) q.ChaosTook = left.ToArray();
                    }
                var with = new int[p.ChaosTook.Length + 1];
                Array.Copy(p.ChaosTook, with, p.ChaosTook.Length);
                with[with.Length - 1] = took;
                p.ChaosTook = with;
                p.ChaosTakes++;
            }
            // a chaos card is free: it's theirs (Purification: every chaos card gone, its own too), and the pick goes on
            // from the rest of the same hand
            if (took >= 0 && Cards.IsChaosIndex(took))
            {
                if (Cards.IsPurify(took)) Purify(s);
                else
                {
                    GiveCard(s, p, took);
                    if (Cards.IsNewMap(took)) NewMap(s);
                }
                var rest = new System.Collections.Generic.List<int>(oldOffer);
                rest.Remove(took);
                p.Picked = -1;
                p.Hover = 0;
                p.PickHeld = true;
                if (rest.Count > 0) { p.Offer = rest.ToArray(); return true; }
                if (kind == 0) p.PickRounds++;
                p.Offer = new int[0];
                p.PickKind = 0;
                return false;
            }
            if (kind == 0) p.PickRounds++; // (Choose's deck and New Hand's fresh hand are part of the same card round)
            if (took >= 0) GiveCard(s, p, took);
            if (took >= 0 && Cards.IsNewMap(took)) NewMap(s);
            p.Offer = new int[0];
            p.Picked = -1;
            p.Hover = 0;
            p.PickKind = 0;
            p.PickHeld = false;
            if (took < 0 || wasDeck) return false;
            var me = Array.IndexOf(s.Players, p);
            // Choose: straight on to picking any card from the deck (everyone else waits)
            if (Cards.IsChoose(took))
            {
                var deck = Cards.DeckOffer(s, me, T.CardsOff);
                if (deck.Length > 0) { p.Offer = deck; p.PickKind = 1; p.PickHeld = true; return true; }
            }
            // Double Card: two random cards, by the same rules as Choose's deck
            else if (Cards.IsDouble(took))
            {
                var gifts = new System.Collections.Generic.List<int>();
                for (var n = 0; n < 2; n++) { var g = GiveRandom(s, me, gifts.Count > 0 ? gifts[0] : -1); if (g >= 0) gifts.Add(g); }
                if (gifts.Count > 0) { p.Gifts = gifts.ToArray(); p.Gifted++; }
            }
            // New Hand: a fresh hand to pick from straight away (none of the cards just shown, and not New Hand again),
            // and the card stays for re-rolls in later picks (not in a Team Vote, where the team's hand is shared)
            else if (Cards.IsNewHand(took) && !T.TeamVote)
            {
                var off = new System.Collections.Generic.List<int>(oldOffer);
                if (T.CardsOff != null) off.AddRange(T.CardsOff);
                foreach (var c in Cards.Cards) if (Cards.IsNewHand(c.Index)) off.Add(c.Index);
                var hand = Cards.DrawOffer(s, me, Math.Max(1, Math.Min(5, T.CardsOffered)), off.ToArray());
                if (hand.Length > 0) { p.Offer = hand; p.PickKind = 2; p.PickHeld = true; p.Rerolls = Cards.NewHands(p); return true; }
            }
            return false;
        }

        /// <summary>
        /// Purification: every chaos card in the match is taken out of everyone's hands, and what they left behind goes
        /// too: the extra pucks, Smash damage and flights (Giant Nets and Double Dip go with the cards themselves).
        /// </summary>
        public void Purify(GameState s)
        {
            if (Cards == null) return;
            foreach (var q in s.Players)
            {
                var keep = new System.Collections.Generic.List<int>();
                foreach (var c in q.Cards) if (!Cards.IsChaosIndex(c)) keep.Add(c);
                q.Cards = keep.ToArray();
                q.Damage = Fix.Zero; q.SmashFlight = Fix.Zero; q.TechWindow = Fix.Zero; q.TechLock = Fix.Zero; q.SmashFirst = false;
            }
            s.ExtraPucks = new PuckSlot[0]; // (More Pucks gone)
            s.Purifications++;
            if (s.MapNow != 0) MoveRink(s, 0); // (New Map undone: back to the match's own rink)
            Cards.Recompute(s);
        }

        /// <summary>Is player <paramref name="i"/> on their catch-up card screen (joined part-way, see <see cref="PlayerState.CatchingUp"/>)?</summary>
        public static bool CatchingUp(GameState s, int i)
        {
            if (s == null || i < 0 || i >= s.Players.Length || s.Phase == Phase.Picking) return false;
            var p = s.Players[i];
            return p.CatchingUp || p.Offer.Length > 0;
        }

        /// <summary>
        /// Catching up on cards (someone who joined part-way): while the match goes on, each of them picks one card for
        /// every card round their team has had that they missed, on their own card screen (individual picking; no time
        /// limit). Team Vote / Same Draw: they're given a teammate's cards straight away instead. Until they're done
        /// they stand still and can't touch the puck. Returns the controls to play this tick with (theirs emptied).
        /// </summary>
        private PlayerInput[] CatchUp(GameState s, PlayerInput[] inputs)
        {
            PlayerInput[] own = null;
            var changed = false;
            for (var i = 0; i < s.Players.Length; i++)
            {
                var p = s.Players[i];
                if (!p.CatchingUp && p.Offer.Length == 0) continue;
                if (own == null)
                {
                    own = new PlayerInput[s.Players.Length];
                    for (var j = 0; j < own.Length; j++) own[j] = InputOf(inputs, j);
                }
                var input = own[i];
                own[i] = new PlayerInput { Buttons = (byte)(input.Buttons & (PlayerInput.DashMove | PlayerInput.NoAutoSwap)) };
                if (p.Offer.Length > 0)
                {
                    // the pick still being sent is for the cards before: wait until it's let go
                    if (p.PickHeld) { if (input.Pick == 0) p.PickHeld = false; }
                    else
                    {
                        p.Hover = input.Hover <= p.Offer.Length ? input.Hover : (byte)0;
                        if (input.Pick >= 1 && input.Pick <= p.Offer.Length)
                        {
                            p.Picked = p.Offer[input.Pick - 1];
                            TakePicked(s, p);
                            if (p.Offer.Length > 0) p.PickHeld = true;
                            changed = true;
                        }
                    }
                }
                if (p.Offer.Length == 0 && p.CatchingUp) changed |= NextCatchUp(s, i);
                if (p.CatchingUp || p.Offer.Length > 0)
                {
                    // waiting on their cards: still, and hands off the puck
                    p.Vel = FixVec2.Zero;
                    p.Charge = Fix.Zero;
                    p.NoPickup = Fix.Max(p.NoPickup, T.CheckerPickupDelay);
                    DropPucks(s, i, false, FixVec2.Zero, false);
                }
            }
            if (changed && Cards != null) Cards.Recompute(s);
            return own ?? inputs;
        }

        /// <summary>Player <paramref name="i"/>'s next catch-up card round: an offer, the team's cards, or done. True when their cards changed.</summary>
        private bool NextCatchUp(GameState s, int i)
        {
            var p = s.Players[i];
            if (Cards == null || Cards.Cards.Count == 0 || T.FreePlay || s.Phase == Phase.GameOver || s.TeamRounds[p.Team & 1] <= p.PickRounds)
            {
                p.CatchingUp = false;
                return false;
            }
            if (T.TeamVote || T.SameDraw)
            {
                // a shared hand: the team's cards, from the teammate who has had the most card rounds
                PlayerState from = null;
                for (var j = 0; j < s.Players.Length; j++)
                {
                    var q = s.Players[j];
                    if (j == i || q.Team != p.Team || q.CatchingUp) continue;
                    if (from == null || q.PickRounds > from.PickRounds) from = q;
                }
                if (from != null)
                {
                    foreach (var c in from.Cards) if (!Cards.TeamFull(s, p, c)) GiveCard(s, p, c);
                    p.PickRounds = s.TeamRounds[p.Team & 1];
                    p.CatchingUp = false;
                    return true;
                }
                // no teammate to take them from: they pick their own, like everyone else
            }
            var count = Math.Max(1, Math.Min(5, T.CardsOffered));
            var offer = Cards.DrawOffer(s, i, count, T.CardsOff);
            if (offer.Length == 0)
            {
                p.PickRounds++; // nothing they can have: that round is skipped
                return false;
            }
            p.Offer = offer;
            p.Picked = -1;
            p.Hover = 0;
            p.PickKind = 0;
            p.Rerolls = 0;
            p.PickHeld = true;
            return false;
        }

        private void TeamVoteResult(GameState s, int team)
        {
            // the team's shared hand (one player may have a one-a-team card in place of one of these: see OnePickerGets)
            int[] offer = null;
            foreach (var p in s.Players)
            {
                if (p.Team != team || p.Offer.Length == 0) continue;
                var special = false;
                foreach (var c in p.Offer) if (c >= 0 && c < Cards.Cards.Count && Cards.Cards[c].MaxPerTeam > 0) special = true;
                if (offer == null || !special) offer = p.Offer;
                if (!special) break;
            }
            if (offer == null) return;
            var votes = new int[offer.Length];
            var humans = false;
            // humans decide the vote (locked picks); bots only fill in when the team has no one human
            foreach (var p in s.Players)
                if (p.Team == team && !p.Bot && p.Offer.Length > 0 && p.Picked >= 0)
                { var k = Array.IndexOf(offer, p.Picked); if (k >= 0) { votes[k]++; humans = true; } }
            if (!humans)
            {
                // time ran out with nobody locked: use where humans were looking, else bot picks
                foreach (var p in s.Players)
                    if (p.Team == team && !p.Bot && p.Offer.Length > 0 && p.Hover >= 1 && p.Hover <= p.Offer.Length)
                    { var k = Array.IndexOf(offer, p.Offer[p.Hover - 1]); if (k >= 0) { votes[k]++; humans = true; } }
                if (!humans)
                    foreach (var p in s.Players)
                        if (p.Team == team && p.Bot && p.Offer.Length > 0 && p.Picked >= 0)
                        { var k = Array.IndexOf(offer, p.Picked); if (k >= 0) votes[k]++; }
            }
            var most = 0;
            foreach (var v in votes) most = Math.Max(most, v);
            var tied = new System.Collections.Generic.List<int>();
            for (var k = 0; k < offer.Length; k++) if (votes[k] == most) tied.Add(k);
            var won = offer[tied[(int)(s.NextRandom() % (uint)tied.Count)]];
            // everyone gets the winner, except whoever took their own one-a-team card (it's theirs alone)
            foreach (var p in s.Players)
                if (p.Team == team && p.Offer.Length > 0 && !(p.Picked >= 0 && Array.IndexOf(offer, p.Picked) < 0)) p.Picked = won;
        }

        /// <summary>
        /// A new match with one player per entry of <paramref name="teams"/> (0 or 1), waiting for the first face-off.
        /// <paramref name="seed"/> drives everything random in the match (bots' variety for now); online, every PC
        /// must use the same one. 0 keeps the default.
        /// </summary>
        public GameState NewGame(int[] teams, uint seed = 0, bool[] bots = null)
        {
            var s = new GameState { Players = new PlayerState[teams.Length], CarryOn = T.CarryThrough, CarryPercent = Math.Max(0, Math.Min(100, T.CarryPercent)), KnockPercent = Math.Max(0, Math.Min(500, T.KnockAwayPercent)) };
            if (seed != 0) s.Rng = seed;
            for (var i = 0; i < teams.Length; i++) s.Players[i] = new PlayerState { Team = teams[i] & 1, Bot = bots != null && i < bots.Length && bots[i] };
            s.Clock = T.TimeLimit;
            s.Always = StartingChaos();
            var gave = GiveStartingCards(s);
            if (Cards != null && (s.Always.Length > 0 || gave)) Cards.Recompute(s);
            FaceOff(s);
            return s;
        }

        /// <summary>
        /// Everyone back to their spawn, the puck to its spot, and the countdown starts. Cards come in here too:
        /// Double Agents start on the other team's side, pylon goalies go up in front of the nets, and the team with
        /// the most Head Start cards starts with the puck.
        /// </summary>
        public void FaceOff(GameState s) { FaceOff(s, false); }

        /// <summary>
        /// <see cref="FaceOff(GameState)"/>; <paramref name="again"/>: the face-off after a card pick (everyone already went
        /// to their spots before it): the same turn round the spots, so nobody swaps places just before the countdown
        /// (only cards just taken, a Double Agent or Head Start, change anything).
        /// </summary>
        public void FaceOff(GameState s, bool again)
        {
            Use(s);
            // Each side's group: its own players (not Double Agents) and the other team's Double Agents. Every face-off
            // the agents move one spot further round the group (the kick-off spot too), and the own players take turns
            // at the front of the spots that are left.
            var own = new int[2];
            var agents = new int[2];
            foreach (var p in s.Players)
                if (p.Stats.DoubleAgent > 0) agents[1 - (p.Team & 1)]++;
                else own[p.Team & 1]++;
            var turn = again && s.KickOffTurn > 0 ? s.KickOffTurn - 1 : s.KickOffTurn;
            if (!again || s.KickOffTurn == 0) s.KickOffTurn++;
            var taken = new bool[2][];
            for (var side = 0; side < 2; side++)
            {
                taken[side] = new bool[own[side] + agents[side]];
                for (var j = 0; j < agents[side]; j++) taken[side][(turn + j) % taken[side].Length] = true;
            }
            var count = new int[2];
            var agentCount = new int[2];
            var borrowed = new System.Collections.Generic.List<int>();
            foreach (var p in s.Players)
            {
                var agent = p.Stats.DoubleAgent > 0;
                var side = agent ? 1 - (p.Team & 1) : p.Team & 1;
                int slot;
                if (agent) slot = (turn + agentCount[side]++) % taken[side].Length;
                else
                {
                    // the (k + turn)-th of the spots the agents left free
                    var want = (count[side]++ + turn) % own[side];
                    slot = -1;
                    for (var q = 0; q < taken[side].Length; q++)
                        if (!taken[side][q] && want-- == 0) { slot = q; break; }
                }
                var sp = FaceOffSpot(side, slot);
                p.Pos = sp.Pos;
                p.Facing = sp.Facing; // facing the puck, like the group they stand with
                // Double Agent's disguise: the other team's colour and one of their names (one nobody else has
                // borrowed this face-off, if there's one left), until it fades a moment after the puck drops
                p.Disguised = agent;
                p.DisguiseTime = Fix.Zero;
                p.DisguiseAs = agent ? Borrow(s, p.Team, borrowed) : -1;
                p.Vel = FixVec2.Zero;
                p.DashCharge = MaxDashes(p);
                p.DashTime = Fix.Zero;
                p.DashCoast = Fix.Zero;
                p.Charge = Fix.Zero;
                p.NoPickup = Fix.Zero;
                p.Stun = Fix.Zero;
                p.GunCooldown = Fix.Zero; p.InvisCooldown = Fix.Zero; p.InvisibleTime = Fix.Zero; p.ShockCooldown = Fix.Zero; p.ShockHold = Fix.Zero;
                p.SlowTime = Fix.Zero; p.HeldBy = -1; p.HeldTime = Fix.Zero; p.TossTime = Fix.Zero;
                p.FastTime = Fix.Zero; p.Shoved = Fix.Zero; p.ShovedBy = -1; p.ThrustTime = Fix.Zero;
                p.OutTime = Fix.Zero; p.RespawnTime = Fix.Zero; p.Swallowed = false; // knocked out: back for the face-off
                p.SmashFlight = Fix.Zero; p.TechWindow = Fix.Zero; p.TechLock = Fix.Zero; p.Damage = Fix.Zero; // Smash: everyone back at 0 % for the face-off
                p.Flung = Fix.Zero; p.FlungTeam = -1;
            }
            s.PuckPos = Map.PuckSpot;
            s.PuckVel = FixVec2.Zero;
            s.Carrier = -1;
            s.PuckTeam = -1;
            s.PassFrom = -1;
            s.TeamTouch0 = -1; s.TeamTouch1 = -1;
            s.PuckHidden = Fix.Zero; s.PuckHiddenTeam = -1; s.CannonTeam = -1;
            s.HoleTime = Fix.Zero;
            s.Shots = new Shot[0];
            s.Ice = new IcePoint[0];
            s.IceLaying = Fix.Zero; s.IceLayTrail = 0;
            s.Stones = new Stone[0];
            s.StoneLaying = Fix.Zero;
            s.Phase = Phase.Countdown;
            s.PhaseTime = T.CountdownTime;
            PlacePylons(s);
            s.Rocks = new Rock[0];
            SyncExtraPucks(s, true); // More Pucks
            s.Portals = new Portal[0];
            s.PortalShots = new Shot[0];
            s.PuckPortal = 0;
            var prizes = false;
            foreach (var p in s.Players)
            {
                p.PortalNext = 0; p.PortalCooldown = Fix.Zero; p.PortalVia = 0;
                if (p.SlotPrizeTime > Fix.Zero && (p.SlotPrize == CardLibrary.SlotGiant || p.SlotPrize == CardLibrary.SlotStrong)) prizes = true;
                p.SlotSpin = Fix.Zero; p.SlotWin = 0; p.SlotPrize = 0; p.SlotPrizeTime = Fix.Zero; p.SlotWait = Fix.Zero;
            }
            if (prizes && Cards != null) Cards.Recompute(s);
            HeadStart(s);
        }

        /// <summary>
        /// A name for a Double Agent on <paramref name="team"/> to go under: a random player of the other team that no
        /// agent has borrowed this face-off (any of them once all are taken), or -1 if the other team has nobody.
        /// </summary>
        private static int Borrow(GameState s, int team, System.Collections.Generic.List<int> borrowed)
        {
            var free = new System.Collections.Generic.List<int>();
            var all = new System.Collections.Generic.List<int>();
            for (var i = 0; i < s.Players.Length; i++)
            {
                if (s.Players[i].Team == team) continue;
                all.Add(i);
                if (!borrowed.Contains(i)) free.Add(i);
            }
            var from = free.Count > 0 ? free : all;
            if (from.Count == 0) return -1;
            var pick = from[(int)(s.NextRandom() % (uint)from.Count)];
            borrowed.Add(pick);
            return pick;
        }

        /// <summary>Double Agent's disguise wears off: the clock runs from the puck drop; past hold + fade it's gone.</summary>
        private void Disguises(GameState s, Fix dt)
        {
            foreach (var p in s.Players)
            {
                if (!p.Disguised) continue;
                p.DisguiseTime += dt;
                if (p.DisguiseTime >= T.DisguiseHold + T.DisguiseFade) { p.Disguised = false; p.DisguiseAs = -1; }
            }
        }

        // the face-off group, front to back: (rows out from the back, places across the row). Slot 0 is the kick-off.
        private static readonly int[,] FaceOffShape =
        {
            { 3, 0 }, { 2, 1 }, { 2, -1 }, { 1, 0 }, { 1, 2 }, { 1, -2 }, { 0, 1 }, { 0, -1 },
        };

        /// <summary>
        /// Where the <paramref name="slot"/>-th player of <paramref name="team"/> stands at a face-off: in a tight group just
        /// in front of their own net, the kick-off (slot 0) at the front, nearest the puck. A slot that doesn't fit on the
        /// map (off the floor, or in the boards) falls back to the map's own spawn for it.
        /// </summary>
        public SpawnDef FaceOffSpot(int team, int slot)
        {
            team &= 1;
            // blue's group is red's reflected (or turned) the way the rink is, so neither side ever stands differently:
            // the nets either side of the middle line (x or y) are a mirror image; opposite through the middle, turned
            if (team == 1)
            {
                var c0 = Bot.GoalCentre(Map, 0);
                var c1 = Bot.GoalCentre(Map, 1);
                var red = FaceOffSpot(0, slot);
                if (c1.X == -c0.X && c1.Y == c0.Y)
                    return new SpawnDef { Team = 1, Pos = new FixVec2(-red.Pos.X, red.Pos.Y), Facing = new FixVec2(-red.Facing.X, red.Facing.Y) };
                if (c1.Y == -c0.Y && c1.X == c0.X)
                    return new SpawnDef { Team = 1, Pos = new FixVec2(red.Pos.X, -red.Pos.Y), Facing = new FixVec2(red.Facing.X, -red.Facing.Y) };
                if (c1.X == -c0.X && c1.Y == -c0.Y)
                    return new SpawnDef { Team = 1, Pos = -red.Pos, Facing = -red.Facing };
            }
            GoalDef net = null;
            foreach (var g in Map.Goals) if (g.Team == team) { net = g; break; }
            if (net == null || slot < 0 || slot >= FaceOffShape.GetLength(0)) return Map.SpawnFor(team, slot);
            var centre = new FixVec2((net.Min.X + net.Max.X) / 2, (net.Min.Y + net.Max.Y) / 2);
            FixVec2 front;
            if (net.HasFaceOff) front = net.FaceOff;        // a net turned round: the group stands on its middle side
            else if (net.HasFacing) front = net.Facing;
            else
            {
                var to = Map.PuckSpot - centre;
                // a net with no facing opens along the axis that points most at the puck
                front = Fix.Abs(to.X) >= Fix.Abs(to.Y) ? new FixVec2(to.X >= Fix.Zero ? Fix.One : -Fix.One, Fix.Zero)
                                                      : new FixVec2(Fix.Zero, to.Y >= Fix.Zero ? Fix.One : -Fix.One);
            }
            var half = Fix.Abs(front.X) * (net.Max.X - net.Min.X) / 2 + Fix.Abs(front.Y) * (net.Max.Y - net.Min.Y) / 2;
            var mouth = centre + front * half;
            var across = new FixVec2(-front.Y, front.X);
            var pos = mouth + front * (T.FaceOffBack + T.FaceOffRow * FaceOffShape[slot, 0])
                            + across * (T.FaceOffSpacing * FaceOffShape[slot, 1] / 2);
            if (!Map.Inside(pos) || !PlayerFits(pos)) return Map.SpawnFor(team, slot);
            return new SpawnDef { Team = team, Pos = pos, Facing = front };
        }

        /// <summary>Clamp into lo..hi; a range that's (just) the wrong way round, as on a net's back wall, means its middle.</summary>
        private static Fix ClampAlong(Fix u, Fix lo, Fix hi) { return lo > hi ? (lo + hi) / 2 : Fix.Clamp(u, lo, hi); }

        /// <summary>The net whose box <paramref name="p"/> (a point on a wall's middle line) is right next to, or null.</summary>
        private GoalDef NetNear(FixVec2 p)
        {
            foreach (var g in Map.Goals) if (g.Touches(p, WallHalf + Fix.Ratio(3, 10))) return g;
            return null;
        }

        /// <summary>Which way a net opens: its facing, or (a map that doesn't say) along the axis towards the puck's spot.</summary>
        private FixVec2 NetFront(GoalDef net)
        {
            if (net.HasFacing) return net.Facing;
            var centre = new FixVec2((net.Min.X + net.Max.X) / 2, (net.Min.Y + net.Max.Y) / 2);
            var to = Map.PuckSpot - centre;
            return Fix.Abs(to.X) >= Fix.Abs(to.Y) ? new FixVec2(to.X >= Fix.Zero ? Fix.One : -Fix.One, Fix.Zero)
                                                  : new FixVec2(Fix.Zero, to.Y >= Fix.Zero ? Fix.One : -Fix.One);
        }

        /// <summary>A plain-sized player at <paramref name="at"/> touches no wall.</summary>
        private bool PlayerFits(FixVec2 at)
        {
            var r = T.PlayerRadius + WallHalf;
            var r2 = r * r;
            return !TouchesWall(at, r);
        }

        /// <summary>
        /// Add a card to a player. Unless MultiUtility is on, a new utility replaces any other utility they hold
        /// (same utility again just stacks another copy).
        /// </summary>
        public void GiveCard(GameState s, PlayerState p, int card)
        {
            Use(s);
            if (Cards == null || card < 0 || card >= Cards.Cards.Count) return;
            if (!T.MultiUtility && Cards.IsUtilityIndex(card))
                p.Cards = CardLibrary.WithoutOtherUtilities(Cards, p.Cards, card);
            var cards = new int[p.Cards.Length + 1];
            Array.Copy(p.Cards, cards, p.Cards.Length);
            cards[cards.Length - 1] = card;
            p.Cards = cards;
        }

        /// <summary>
        /// After a swap: a Swap rock whose body no longer has the card goes to the teammate body that has it now (one with
        /// no rock of its own), so it's still yours to swap to.
        /// </summary>
        private static void RockOwners(GameState s)
        {
            for (var k = 0; k < s.Rocks.Length; k++)
            {
                var o = s.Rocks[k].Owner;
                if (o < 0 || o >= s.Players.Length || s.Players[o].Stats.Swap > 0) continue;
                for (var j = 0; j < s.Players.Length; j++)
                {
                    if (j == o || s.Players[j].Team != s.Players[o].Team || s.Players[j].Stats.Swap <= 0) continue;
                    var has = false;
                    foreach (var rk in s.Rocks) if (rk.Owner == j) has = true;
                    if (has) continue;
                    s.Rocks[k].Owner = j;
                    break;
                }
            }
        }

        /// <summary>Drop rocks whose owner no longer has Swap.</summary>
        private void PruneRocks(GameState s)
        {
            if (s.Rocks.Length == 0) return;
            var keep = new System.Collections.Generic.List<Rock>();
            foreach (var rk in s.Rocks)
                if (rk.Owner >= 0 && rk.Owner < s.Players.Length && s.Players[rk.Owner].Stats.Swap > 0) keep.Add(rk);
            if (keep.Count != s.Rocks.Length) s.Rocks = keep.ToArray();
        }

        /// <summary>How big a team's pylon goalie is with <paramref name="cards"/> Pylon Goalie cards: 55% bigger per card after the first (up to 4).</summary>
        public Fix PylonSize(int cards)
        {
            var r = T.PylonRadius;
            for (var k = 1; k < Math.Min(4, cards); k++) r = r * Fix.Ratio(155, 100);
            return r;
        }

        /// <summary>
        /// One pylon goalie in front of each net's mouth whose team has the Pylon Goalie card: 55% bigger for every
        /// copy after the first. It never stands in a goal box (see <see cref="KeepPylonOut"/>).
        /// </summary>
        public void PlacePylons(GameState s)
        {
            Use(s);
            var list = new System.Collections.Generic.List<Pylon>();
            for (var team = 0; team < 2; team++)
            {
                var cards = 0;
                foreach (var p in s.Players) if (p.Team == team) cards += p.Stats.Pylons;
                if (cards <= 0) continue;
                var radius = PylonSize(cards);
                var goal = Bot.GoalCentre(Map, team);
                // in front of the net is the way its mouth faces, if the map says; otherwise towards the puck's spot.
                // A bigger one stands further out, so its edge is no closer to the net than a small one's.
                GoalDef net = null;
                foreach (var g in Map.Goals) if (g.Team == team && g.HasFacing) { net = g; break; }
                var front = net != null ? net.Facing : new FixVec2(Map.PuckSpot.X > goal.X ? Fix.One : -Fix.One, Fix.Zero);
                var py = new Pylon { Pos = goal + front * (T.PylonOut + radius - T.PylonRadius), Team = team, Radius = radius };
                KeepPylonOut(ref py);
                list.Add(py);
            }
            s.Pylons = list.ToArray();
        }

        /// <summary>
        /// Pylon goalies may not go into a goal box (so nobody can plug a net with one): push one back out of any box
        /// it reaches into, through the box's open side when the map says which way that is, and stop it going in.
        /// </summary>
        private void KeepPylonOut(ref Pylon py)
        {
            var r = py.Radius;
            foreach (var g in Map.Goals)
            {
                if (!g.Touches(py.Pos, r)) continue;
                FixVec2 n;
                if (!g.Contains(py.Pos))
                {
                    // its edge is over the box: back out to just touching it
                    var near = new FixVec2(Fix.Clamp(py.Pos.X, g.Min.X, g.Max.X), Fix.Clamp(py.Pos.Y, g.Min.Y, g.Max.Y));
                    var d = py.Pos - near;
                    var dist = d.Length;
                    n = dist.Raw > 0 ? d / dist : (g.HasFacing ? g.Facing : FixVec2.Right);
                    py.Pos = near + n * r;
                }
                else
                {
                    // its middle is inside: out through the mouth (or the nearest side, on a map that doesn't say)
                    Fix l = py.Pos.X - g.Min.X, rt = g.Max.X - py.Pos.X, lo = py.Pos.Y - g.Min.Y, hi = g.Max.Y - py.Pos.Y;
                    if (g.HasFacing) n = g.Facing;
                    else
                    {
                        var least = Fix.Min(Fix.Min(l, rt), Fix.Min(lo, hi));
                        n = least == l ? -FixVec2.Right : least == rt ? FixVec2.Right
                            : least == lo ? new FixVec2(Fix.Zero, -Fix.One) : new FixVec2(Fix.Zero, Fix.One);
                    }
                    // nets face straight along an axis: the distance to that side of the box, then the radius past it
                    var edge = n.X > Fix.Half ? rt : n.X < -Fix.Half ? l : n.Y > Fix.Zero ? hi : lo;
                    py.Pos += n * (edge + r);
                }
                var vn = FixVec2.Dot(py.Vel, n);
                if (vn < Fix.Zero) py.Vel -= n * vn;
            }
        }

        /// <summary>
        /// Head Start: the team with the most copies starts holding the puck (a tie: it starts in the middle), and the
        /// extra pucks (More Pucks) too.
        /// </summary>
        private void HeadStart(GameState s)
        {
            int a = 0, b = 0;
            foreach (var p in s.Players) if (p.Team == 0) a += p.Stats.HeadStart; else b += p.Stats.HeadStart;
            if (a == b) return;
            var team = a > b ? 0 : 1;
            // whoever on that team is nearest the puck spot takes it (the first of them on a tie); a Double Agent only
            // if the team has nobody else (one at the other side's kick-off spot would start it on the wrong side)
            var best = -1;
            var bestD = Fix.Zero;
            for (var agents = 0; agents < 2 && best < 0; agents++)
                for (var i = 0; i < s.Players.Length; i++)
                {
                    if (s.Players[i].Team != team || (s.Players[i].Stats.DoubleAgent > 0) != (agents == 1) || s.Players[i].RageTime > Fix.Zero) continue;
                    var d = (s.Players[i].Pos - Map.PuckSpot).SqrLength;
                    if (best < 0 || d < bestD) { best = i; bestD = d; }
                }
            if (best < 0) return;
            s.Carrier = best;
            s.PuckTeam = team;
            s.PuckPos = CarrySpot(s.Players[best]);

            // More Pucks: the extra pucks go to that team too, one each to the next nearest (same order: Double Agents
            // last, nobody raging). Nobody left to hold one: it waits loose, still, just beside the one with the puck.
            var taken = new System.Collections.Generic.List<int> { best };
            for (var k = 0; k < s.ExtraPucks.Length; k++)
            {
                var x = s.ExtraPucks[k];
                var next = -1;
                var nextD = Fix.Zero;
                for (var agents = 0; agents < 2 && next < 0; agents++)
                    for (var i = 0; i < s.Players.Length; i++)
                    {
                        if (taken.Contains(i) || s.Players[i].Team != team || (s.Players[i].Stats.DoubleAgent > 0) != (agents == 1) || s.Players[i].RageTime > Fix.Zero) continue;
                        var d = (s.Players[i].Pos - Map.PuckSpot).SqrLength;
                        if (next < 0 || d < nextD) { next = i; nextD = d; }
                    }
                x.Vel = FixVec2.Zero;
                if (next >= 0)
                {
                    taken.Add(next);
                    x.Carrier = next;
                    x.PuckTeam = team;
                    x.Pos = CarrySpot(s.Players[next]);
                }
                else
                {
                    var c = s.Players[best];
                    var side = new FixVec2(-c.Facing.Y, c.Facing.X);
                    var gap = RadiusOf(c) + T.PuckRadius + Fix.Ratio(3, 10);
                    foreach (var at in new[] { c.Pos + side * gap, c.Pos - side * gap })
                        if (Map.Inside(at) && RockFits(c.Pos, at, T.PuckRadius)) { x.Pos = at; break; }
                }
                s.ExtraPucks[k] = x;
            }
        }

        /// <summary>
        /// Free play's puck drills (d-pad): <see cref="PlayerInput.PuckToMe"/> puts it on your stick;
        /// <see cref="PlayerInput.PuckAtMe"/> sends it at you from a few strides away; <see cref="PlayerInput.PuckAtTheirNet"/> /
        /// <see cref="PlayerInput.PuckAtOurNet"/> shoot it, from where it is, at the other team's net or your own.
        /// </summary>
        private void PuckDrill(GameState s, int i, byte drill)
        {
            var p = s.Players[i];
            for (var k = 0; k < s.ExtraPucks.Length; k++) if (s.ExtraPucks[k].Carrier == i) s.ExtraPucks[k].Carrier = -1; // (an extra puck they hold is let go: one puck at a time)
            var had = s.Carrier;
            s.PassFrom = -1;
            s.CannonTeam = -1;
            s.PuckHidden = Fix.Zero;
            s.PuckPortal = 0;
            StopLaying(s, false);
            s.StoneLaying = Fix.Zero;
            if (drill == PlayerInput.PuckToMe)
            {
                s.Carrier = i;
                s.PuckTeam = p.Team;
                s.PuckPos = CarrySpot(p);
                s.PuckVel = p.Vel;
                return;
            }
            s.Carrier = -1;
            s.PuckTeam = -1;
            if (had >= 0 && had < s.Players.Length) s.Players[had].NoPickup = Fix.Max(s.Players[had].NoPickup, Fix.Ratio(3, 10));
            if (drill == PlayerInput.PuckAtMe)
            {
                // from a spot a few strides away with a clear line to you (a random way round), straight at you
                var start = (int)(s.NextRandom() % 16u);
                var from = Map.PuckSpot;
                for (var k = 0; k < 16; k++)
                {
                    var angle = (start + k * 7) % 16;
                    var dir = Rotated(FixVec2.Right, angle);
                    var at = p.Pos + dir * Fix.FromInt(9);
                    if (Map.Inside(at) && PuckFits(p.Pos, at)) { from = at; break; }
                }
                s.PuckPos = from;
                var to = p.Pos - from;
                s.PuckVel = to.SqrLength.Raw > 0 ? to.Normalized * Fix.FromInt(16) : FixVec2.Zero;
                return;
            }
            // shot from where it is, at a net (the other team's, or your own to practise saves)
            var team = drill == PlayerInput.PuckAtTheirNet ? 1 - p.Team : p.Team;
            var net = Bot.GoalCentre(Map, team);
            var way = net - s.PuckPos;
            s.PuckVel = way.SqrLength.Raw > 0 ? way.Normalized * (T.ShotSpeed * Fix.Ratio(8, 5)) : FixVec2.Zero;
        }

        /// <summary><paramref name="v"/> turned by <paramref name="sixteenths"/> sixteenths of a full turn (exact, no trig).</summary>
        private static FixVec2 Rotated(FixVec2 v, int sixteenths)
        {
            // cos / sin of k × 22.5°, written out so every PC gets exactly the same numbers
            Fix[] c = { Fix.One, Fix.Ratio(9239, 10000), Fix.Ratio(7071, 10000), Fix.Ratio(3827, 10000), Fix.Zero };
            var k = ((sixteenths % 16) + 16) % 16;
            var quarter = k / 4;
            var r = k % 4;
            var cs = c[r]; var sn = c[4 - r];
            var x = v.X * cs - v.Y * sn;
            var y = v.X * sn + v.Y * cs;
            for (var q = 0; q < quarter; q++) { var t = x; x = -y; y = t; }
            return new FixVec2(x, y);
        }

        /// <summary>The puck back to its spot, loose and still; nobody else moves.</summary>
        public void ResetPuck(GameState s)
        {
            Use(s);
            s.PuckPos = Map.PuckSpot;
            s.PuckVel = FixVec2.Zero;
            s.Carrier = -1;
            s.PuckTeam = -1;
            s.PassFrom = -1;
            SyncExtraPucks(s, true);
            StopLaying(s, false);
            s.HoleTime = Fix.Zero;
            foreach (var p in s.Players) { p.Charge = Fix.Zero; p.NoPickup = Fix.Zero; }
        }

        /// <summary>Someone joins mid-game (free play): a new player at their team's next spawn. Returns their index.</summary>
        /// <summary>
        /// Goal replays: once the replay is on, a press of shoot is a vote to skip it (bots vote straight away). When
        /// every player has voted, the celebration ends this tick. It's part of the game, so it's the same online.
        /// </summary>
        private void SkipVotes(GameState s, PlayerInput[] inputs, Fix dt)
        {
            if (Celebration(s) - s.PhaseTime < T.ReplaySkipFrom + (FinalGoal(s) && T.Replays ? T.FinalGoalExtra : Fix.Zero)) return;
            var all = true;
            for (var i = 0; i < s.Players.Length; i++)
            {
                var p = s.Players[i];
                if (p.Bot) p.SkipVote = true;
                else if ((InputOf(inputs, i).Buttons & ~p.PrevButtons & PlayerInput.ShootCheck) != 0) p.SkipVote = true;
                if (!p.SkipVote) all = false;
            }
            if (all) s.PhaseTime = Fix.Min(s.PhaseTime, dt);
        }

        public int AddPlayer(GameState s, int team, bool bot = false)
        {
            Use(s);
            team &= 1;
            var n = 0;
            foreach (var q in s.Players) if (q.Team == team) n++;
            var sp = FaceOffSpot(team, n);
            var players = new PlayerState[s.Players.Length + 1];
            Array.Copy(s.Players, players, s.Players.Length);
            // joined part-way: they catch up on the card rounds their team has had (see CatchUp)
            players[players.Length - 1] = new PlayerState { Team = team, Pos = sp.Pos, Facing = sp.Facing, Bot = bot, CatchingUp = !T.FreePlay, BotCatchUp = bot };
            s.Players = players;
            return players.Length - 1;
        }

        /// <summary>
        /// Restart from the kick-off with new match settings: a new game (<paramref name="s"/>, just made by
        /// <see cref="NewGame"/>) takes the old match's score and each player's cards (<paramref name="cards"/>, by
        /// player; null or missing: none). Cards these rules switch off (<see cref="Tuning.CardsOff"/>) are left out.
        /// </summary>
        public void CarryOver(GameState s, int[][] cards, int redScore, int blueScore)
        {
            Use(s);
            s.Score[0] = Math.Max(0, redScore);
            s.Score[1] = Math.Max(0, blueScore);
            var off = new System.Collections.Generic.HashSet<int>(T.CardsOff ?? new int[0]);
            for (var i = 0; i < s.Players.Length; i++)
            {
                var had = cards != null && i < cards.Length && cards[i] != null ? cards[i] : new int[0];
                var keep = new System.Collections.Generic.List<int>();
                foreach (var c in had) if (!off.Contains(c) && (Cards == null || (c >= 0 && c < Cards.Cards.Count))) keep.Add(c);
                s.Players[i].Cards = keep.ToArray();
            }
            if (Cards != null) Cards.Recompute(s);
        }

        /// <summary>
        /// Someone changes team mid-match: they let go of the puck (and anyone they carry), stop steering a bot, and
        /// skate on from a spot on their new side. Cards stay with them.
        /// </summary>
        public void ChangeTeam(GameState s, int index, int team)
        {
            Use(s);
            if (index < 0 || index >= s.Players.Length) return;
            team &= 1;
            var p = s.Players[index];
            if (p.Team == team) return;
            DropPucks(s, index, true, p.Vel, true);
            foreach (var q in s.Players)
            {
                if (q.HeldBy == index) { q.HeldBy = -1; q.HeldTime = Fix.Zero; }
                if (q.Pilot == index) q.Pilot = -1;
            }
            p.HeldBy = -1; p.HeldTime = Fix.Zero;
            p.Pilot = -1;
            for (var k = 0; k < s.Rocks.Length; k++) if (s.Rocks[k].Carrier == index) s.Rocks[k].Carrier = -1;
            var n = 0;
            foreach (var q in s.Players) if (q.Team == team) n++;
            p.Team = team;
            p.Disguised = false; p.DisguiseAs = -1; // a new team: no disguise to keep
            foreach (var q in s.Players) if (q.DisguiseAs == index) q.DisguiseAs = -1; // nor one borrowing their name
            var sp = FaceOffSpot(team, n);
            p.Pos = sp.Pos;
            p.Facing = sp.Facing;
            p.Vel = FixVec2.Zero;
        }

        /// <summary>Someone leaves mid-game (free play). Everyone after them moves down one place.</summary>
        public void RemovePlayer(GameState s, int index)
        {
            Use(s);
            if (index < 0 || index >= s.Players.Length) return;
            var players = new PlayerState[s.Players.Length - 1];
            for (int i = 0, j = 0; i < s.Players.Length; i++) if (i != index) players[j++] = s.Players[i];
            s.Players = players;
            s.Zaps = new Zap[0]; // (bolts point at players: just let them go)
            // everything that points at a player: theirs is forgotten, everyone after them moves down one
            s.Carrier = Shift(s.Carrier, index);
            s.PassFrom = Shift(s.PassFrom, index);
            s.Touch1 = Shift(s.Touch1, index);
            s.Touch2 = Shift(s.Touch2, index);
            s.TeamTouch0 = Shift(s.TeamTouch0, index);
            s.TeamTouch1 = Shift(s.TeamTouch1, index);
            s.AutoCarrier = Shift(s.AutoCarrier, index);
            s.LastGoalPlayer = Shift(s.LastGoalPlayer, index);
            s.LastGoalBy = Shift(s.LastGoalBy, index);
            s.LastAssist = Shift(s.LastAssist, index);
            s.CannonFrom = Shift(s.CannonFrom, index);
            for (var k = 0; k < s.ExtraPucks.Length; k++)
            {
                var x = s.ExtraPucks[k];
                x.Carrier = Shift(x.Carrier, index); x.PassFrom = Shift(x.PassFrom, index);
                x.Held1 = Shift(x.Held1, index); x.Held2 = Shift(x.Held2, index);
                x.TeamTouch0 = Shift(x.TeamTouch0, index); x.TeamTouch1 = Shift(x.TeamTouch1, index);
                x.CannonFrom = Shift(x.CannonFrom, index);
                s.ExtraPucks[k] = x;
            }
            foreach (var p in players)
            {
                // Friendly Fire: whoever they carried is let go
                if (p.HeldBy == index) p.HeldTime = Fix.Zero;
                p.HeldBy = Shift(p.HeldBy, index);
                p.Pilot = Shift(p.Pilot, index);
                p.ShovedBy = Shift(p.ShovedBy, index);
                p.DisguiseAs = Shift(p.DisguiseAs, index);
            }
            // their Swap rock goes with them; a rock they were carrying drops
            var rocks = new System.Collections.Generic.List<Rock>();
            foreach (var rk in s.Rocks)
            {
                if (rk.Owner == index) continue;
                var r = rk;
                r.Owner = Shift(r.Owner, index);
                r.Carrier = Shift(r.Carrier, index);
                rocks.Add(r);
            }
            s.Rocks = rocks.ToArray();
            var shots = new System.Collections.Generic.List<Shot>();
            foreach (var sh in s.Shots)
            {
                if (sh.Owner == index) continue;
                var x = sh;
                x.Owner = Shift(x.Owner, index);
                shots.Add(x);
            }
            s.Shots = shots.ToArray();
            // their portals and portal shots go with them
            var portals = new System.Collections.Generic.List<Portal>();
            foreach (var po in s.Portals)
            {
                if (po.Owner == index) continue;
                var x = po;
                x.Owner = Shift(x.Owner, index);
                portals.Add(x);
            }
            s.Portals = portals.ToArray();
            var pshots = new System.Collections.Generic.List<Shot>();
            foreach (var sh in s.PortalShots)
            {
                if (sh.Owner == index) continue;
                var x = sh;
                x.Owner = Shift(x.Owner, index);
                pshots.Add(x);
            }
            s.PortalShots = pshots.ToArray();
        }

        /// <summary>A player number after player <paramref name="gone"/> left: -1 if it was them, one less if after them.</summary>
        private static int Shift(int i, int gone) { return i == gone ? -1 : i > gone ? i - 1 : i; }

        public Fix RadiusOf(PlayerState p) { return T.PlayerRadius * Fix.Clamp(p.Stats.Size, Fix.Ratio(1, 4), Fix.FromInt(4)); }
        private static Fix WeightOf(PlayerState p) { return Fix.Clamp(p.Stats.Weight, Fix.Ratio(1, 10), Fix.FromInt(10)); }

        // ------------------------------------------------------------------ one tick

        public void Step(GameState s, PlayerInput[] inputs)
        {
            Use(s);
            var dt = T.Dt;
            s.Tick++;
            _tick = s.Tick; // (spinning walls stand where they are at the new tick)
            for (var i = 0; i < s.Players.Length; i++) s.Players[i].GoalPull = (InputOf(inputs, i).Look & PlayerInput.LookPull) != 0;

            // the host's match-settings commands, sent as a Pick outside the card screen (even paused): add a bot,
            // back to the kick-off, fix the score
            for (int i = 0, n = s.Players.Length; i < n; i++)
            {
                if (s.Phase == Phase.Picking) break;
                var cmd = InputOf(inputs, i).Pick;
                var before = s.Players.Length;
                HostCommand(s, cmd);
                // a bot taken out: its controls go too, so everyone after it plays their own this tick
                if (s.Players.Length < before && cmd >= PlayerInput.RemoveBot && cmd < PlayerInput.RemoveBot + 8 && inputs != null)
                {
                    var gone = cmd - PlayerInput.RemoveBot;
                    if (gone < inputs.Length)
                    {
                        var kept = new PlayerInput[inputs.Length - 1];
                        for (int k = 0, j = 0; k < inputs.Length; k++) if (k != gone) kept[j++] = inputs[k];
                        inputs = kept;
                    }
                    n = s.Players.Length;
                    if (gone <= i) i--;
                }
            }

            // the host's pause: everything stands still (presses made meanwhile don't count afterwards)
            s.Paused = false;
            for (var i = 0; i < s.Players.Length; i++) if (InputOf(inputs, i).Has(PlayerInput.Pause)) s.Paused = true;
            if (s.Paused)
            {
                for (var i = 0; i < s.Players.Length; i++) s.Players[i].PrevButtons = InputOf(inputs, i).Buttons;
                return;
            }

            if (s.Phase == Phase.Picking)
            {
                var end = false;
                for (var i = 0; i < s.Players.Length; i++) end |= InputOf(inputs, i).Pick == PlayerInput.EndPick;
                StepPicking(s, inputs, dt, end);
                return;
            }
            if (s.Phase != Phase.GameOver) inputs = CatchUp(s, inputs);
            if (s.Phase == Phase.Countdown || s.Phase == Phase.GameOver)
            {
                for (var i = 0; i < s.Players.Length; i++) s.Players[i].PrevButtons = InputOf(inputs, i).Buttons;
                if (s.Phase == Phase.Countdown)
                {
                    s.PhaseTime -= dt;
                    if (s.PhaseTime <= Fix.Zero) s.Phase = Phase.Play;
                }
                return;
            }

            if (s.Phase == Phase.Scored && T.Replays) SkipVotes(s, inputs, dt);
            Disguises(s, dt);
            _extraIn = 0; _extraScored = false;
            for (var i = 0; i < s.Players.Length; i++)
            {
                // with their own puck in the puck fields (an extra one, More Pucks), so carrying and shooting work the same
                var input = InputOf(inputs, i);
                var mine = T.FreePlay && ((input.Buttons & PlayerInput.ResetPuck) != 0 || input.Pick >= PlayerInput.PuckToMe) ? -1 : PuckOf(s, i);
                In(s, mine);
                Control(s, i, input, dt);
                Out(s, mine);
            }

            // the match clock (timed matches): runs while the puck is in play; level at zero: next goal wins
            if (T.TimeLimit > Fix.Zero && s.Phase == Phase.Play && !s.Overtime)
            {
                s.Clock = Fix.Max(Fix.Zero, s.Clock - dt);
                if (s.Clock <= Fix.Zero)
                {
                    if (s.Score[0] != s.Score[1]) { s.Phase = Phase.GameOver; s.LastScorer = s.Score[0] > s.Score[1] ? 0 : 1; return; }
                    s.Overtime = true;
                }
            }

            // anyone knocked faster than a step can safely carry them (they'd go through the boards): this tick is
            // cut into more, smaller steps instead of capping how fast checks can send people
            var steps = T.Substeps;
            var fastest = Fix.Zero;
            foreach (var p in s.Players) if (p.HitLag <= Fix.Zero && p.OutTime <= Fix.Zero && p.HeldBy < 0) fastest = Fix.Max(fastest, p.Vel.SqrLength);
            while (steps < T.Substeps * 16)
            {
                var safe = T.KnockMaxSpeed * Fix.FromInt(steps) / Fix.FromInt(T.Substeps);
                if (fastest <= safe * safe) break;
                steps *= 2;
            }
            var sub = dt / steps;
            for (var k = 0; k < steps; k++)
            {
                var pi = -1;
                foreach (var p in s.Players)
                {
                    pi++;
                    if (p.HitLag > Fix.Zero) continue; // frozen by a hit
                    var wasAt = p.Pos;
                    var wasIn = p.PortalVia != 0;
                    p.Pos += p.Vel * sub;
                    var inPortal = -1;
                    bool jumpedP;
                    FixVec2 nIn, nOut;
                    if (p.HeldBy < 0)
                    {
                        inPortal = PortalPass(s, ref p.Pos, ref p.Vel, RadiusOf(p), ref p.PortalVia, out jumpedP, out nIn, out nOut);
                        // out the other side facing the way you went in (turned with the portals)
                        if (jumpedP) { p.Facing = PortalTurn(p.Facing, nIn, nOut).Normalized; p.DashDir = PortalTurn(p.DashDir, nIn, nOut); }
                    }
                    else p.PortalVia = 0;
                    var velIn = p.Vel; // (Smash: a hit on the boards, below)
                    // Smash: flying from a check, the boards bounce them back harder the more damage they have (a pinball)
                    CollideWalls(ref p.Pos, ref p.Vel, RadiusOf(p), p.SmashFlight > Fix.Zero ? SmashBounce(p) : T.WallBounce, s, inPortal);
                    // (also the step it leaves the portal: part way into the boards, the wall's push mustn't send it out the far side)
                    if ((inPortal >= 0 || wasIn) && Escaped(wasAt, p.Pos)) { p.Pos = wasAt; p.Vel = FixVec2.Zero; p.PortalVia = 0; }
                    if (s.Stones.Length > 0)
                    {
                        if (p.RageTime > Fix.Zero) SmashStones(s, p.Pos, RadiusOf(p)); // RAGE: straight through
                        else CollideStones(s, ref p.Pos, ref p.Vel, RadiusOf(p), T.WallBounce);
                    }
                    if (p.SmashFlight > Fix.Zero && p.OutTime <= Fix.Zero && p.HeldBy < 0)
                    {
                        SmashWall(s, pi, velIn, p.Vel);
                        if (p.OutTime > Fix.Zero) continue; // knocked out
                    }
                    PushPylons(s, p);
                    PushRocks(s, p);
                }
                CarryMates(s);
                GrabTouching(s);
                MovePylons(s, sub);
                MoveRocks(s, sub);
                Bumps(s);
                for (var pk = -1; pk < s.ExtraPucks.Length; pk++)
                {
                    In(s, pk);
                    MovePuck(s, sub);
                    BouncePuckAndRocks(s); // rock ↔ puck (after both have moved)
                    Out(s, pk);
                }
                if (s.ExtraPucks.Length > 0) BouncePucks(s);
                MoveShots(s, sub);
                if (s.PortalShots.Length > 0) MovePortalShots(s, sub);
                for (var pk = -1; pk < s.ExtraPucks.Length; pk++)
                {
                    In(s, pk);
                    TeamTouches(s);
                    if (s.Phase == Phase.Play) CheckGoal(s);
                    NoteTouch(s);
                    Out(s, pk);
                }
            }

            // shots run out
            if (s.Shots.Length > 0)
            {
                var alive = new System.Collections.Generic.List<Shot>();
                foreach (var sh in s.Shots) { var x = sh; x.Life -= dt; if (x.Life > Fix.Zero) alive.Add(x); }
                if (alive.Count != s.Shots.Length) s.Shots = alive.ToArray();
                else for (var k = 0; k < alive.Count; k++) s.Shots[k] = alive[k];
            }

            for (var pk = -1; pk < s.ExtraPucks.Length; pk++)
            {
                In(s, pk);
                if (s.IceLaying > Fix.Zero) LayIce(s, dt);
                if (s.StoneLaying > Fix.Zero) LayStones(s, dt);

                // Invisible Shot runs out (or ends once someone has the puck); a Cannon Ball ends once it's slowed down
                if (s.PuckHidden > Fix.Zero) { s.PuckHidden -= dt; if (s.PuckHidden <= Fix.Zero || s.Carrier >= 0) { s.PuckHidden = Fix.Zero; s.PuckHiddenTeam = -1; } }
                if (s.CannonTeam >= 0 && (s.Carrier >= 0 || s.PuckVel.SqrLength < T.ShotSpeed * T.ShotSpeed)) s.CannonTeam = -1;

                // the puck slows down on its own
                s.PuckVel -= s.PuckVel * Fix.Min(Fix.One, T.PuckDrag * dt);
                Momentum(s);
                s.PuckVel = s.PuckVel.ClampLength(T.PuckMaxSpeed);
                Out(s, pk);
            }
            if (s.Ice.Length > 0) Ice(s, dt);
            if (s.Stones.Length > 0) Stones(s, dt);
            if (s.Zaps.Length > 0) FadeZaps(s, dt);

            if (s.HoleTime > Fix.Zero) Swallow(s, dt);

            if (s.Phase == Phase.Scored)
            {
                s.PhaseTime -= dt;
                if (s.PhaseTime <= Fix.Zero)
                {
                    if (FinalGoal(s))
                    {
                        s.Phase = Phase.GameOver;
                        s.LastScorer = s.Score[0] > s.Score[1] ? 0 : 1;
                    }
                    else if (T.FreePlay) { ResetPuck(s); s.Phase = Phase.Play; }
                    else
                    {
                        if (T.RinkEveryGoal) NextRandomRink(s); // (a fresh random rink for the next point)
                        FaceOff(s);
                        if (T.CardsAfterGoals) PickAfterGoal(s); // after the face-off set-up, so play resumes from the spawns
                    }
                }
            }
        }

        /// <summary>
        /// Carry-through: a pass or shot that reaches <paramref name="p"/> takes them along the puck's way at the match's
        /// share of its speed (lighter players and Knockback Taken further), like a gentle Cannon Ball for every shot:
        /// the speed along the shot is replaced by the push if that's faster, sideways speed is kept, no loss of control.
        /// </summary>
        private void CarryThrough(GameState s, PlayerState p)
        {
            var speed = s.PuckVel.Length;
            if (speed.Raw <= 0) return;
            var light = Fix.One / WeightOf(p) * Fix.Clamp(p.Stats.KnockbackTaken, Fix.Ratio(1, 20), Fix.FromInt(10));
            var dir = s.PuckVel / speed;
            var along = FixVec2.Dot(p.Vel, dir);
            var push = speed * Fix.Ratio(s.CarryPercent, 100) * light;
            if (push > along) p.Vel = p.Vel + dir * (push - along);
        }

        /// <summary>A match-settings command from the host (see <see cref="PlayerInput.AddBotRed"/> and the rest); anything else is ignored.</summary>
        public void HostCommand(GameState s, byte cmd)
        {
            Use(s);
            if (cmd == PlayerInput.CarryOff) { s.CarryOn = false; return; }
            if (cmd == PlayerInput.CarryOn) { s.CarryOn = true; return; }
            if (cmd >= PlayerInput.CarryStrength && cmd <= PlayerInput.CarryStrength + 20) { s.CarryPercent = (cmd - PlayerInput.CarryStrength) * 5; return; }
            if (cmd >= PlayerInput.KnockAway && cmd <= PlayerInput.KnockAway + 20) { s.KnockPercent = (cmd - PlayerInput.KnockAway) * 25; return; }
            switch (cmd)
            {
                case PlayerInput.AddBotRed:
                case PlayerInput.AddBotBlue:
                    if (s.Players.Length >= 8) return;
                    AddPlayer(s, cmd == PlayerInput.AddBotBlue ? 1 : 0, true);
                    if (Cards != null) Cards.Recompute(s);
                    return;
                case PlayerInput.EndPick:
                    if (s.Phase == Phase.Picking) StepPicking(s, new PlayerInput[s.Players.Length], Fix.Zero, true);
                    break;
                case PlayerInput.KickOff:
                    if (s.Phase == Phase.GameOver || s.Phase == Phase.Picking) return;
                    FaceOff(s);
                    return;
                case PlayerInput.RedUp: s.Score[0]++; return;
                case PlayerInput.RedDown: s.Score[0] = Math.Max(0, s.Score[0] - 1); return;
                case PlayerInput.BlueUp: s.Score[1]++; return;
                case PlayerInput.BlueDown: s.Score[1] = Math.Max(0, s.Score[1] - 1); return;
            }
            // taking a bot out (only ever a bot)
            if (cmd >= PlayerInput.RemoveBot && cmd < PlayerInput.RemoveBot + 8)
            {
                var idx = cmd - PlayerInput.RemoveBot;
                if (idx >= s.Players.Length || !s.Players[idx].Bot || s.Phase == Phase.Picking) return;
                RemovePlayer(s, idx);
                if (Cards != null) Cards.Recompute(s);
            }
        }

        // ------------------------------------------------------------------ who steers whom

        /// <summary>
        /// The controls each player gets this tick, from each person's own controls (<paramref name="raw"/>, by
        /// player; bots' entries are ignored). People can swap onto bot teammates (<see cref="PlayerInput.Swap"/>)
        /// and are handed to a bot teammate that picks up the puck (unless they turned that off); whoever nobody
        /// steers is played by the bot. On the card screen everyone is back on their own player. Changes who steers
        /// whom in <paramref name="s"/>, so call it once per tick, just before <see cref="Step"/>.
        /// </summary>
        public PlayerInput[] Route(GameState s, PlayerInput[] raw)
        {
            Use(s);
            var n = s.Players.Length;
            var pilots = 0L; // who steered whom before (to notice a swap)
            for (var h = 0; h < n; h++) pilots = pilots * 9 + (s.Players[h].Pilot + 1);
            if (s.Phase == Phase.Picking || s.Phase == Phase.GameOver)
                foreach (var p in s.Players) p.Pilot = -1;
            else
            {
                for (var h = 0; h < n; h++)
                {
                    var p = s.Players[h];
                    if (p.Bot) continue;
                    var held = (InputOf(raw, h).Buttons & PlayerInput.Swap) != 0;
                    // on their catch-up card screen: on their own player, and nobody else can steer them
                    if (CatchingUp(s, h)) { p.Pilot = -1; p.SwapHeld = held; continue; }
                    if (p.Pilot >= 0 && CatchingUp(s, p.Pilot)) p.Pilot = -1;
                    if (held && !p.SwapHeld) SwapToNext(s, h);
                    p.SwapHeld = held;
                }
                // a bot-run player just got the puck: hand them to a person on that team (one at random)
                var c = s.Carrier;
                if (c >= 0 && c < n && c != s.AutoCarrier && DriverOf(s, c) < 0)
                {
                    var people = new System.Collections.Generic.List<int>();
                    for (var h = 0; h < n; h++)
                        if (!s.Players[h].Bot && s.Players[h].Team == s.Players[c].Team && (InputOf(raw, h).Buttons & PlayerInput.NoAutoSwap) == 0 && !CatchingUp(s, h)) people.Add(h);
                    if (people.Count > 0)
                    {
                        var who = people.Count == 1 ? people[0] : people[(int)(s.NextRandom() % (uint)people.Count)];
                        s.Players[who].Pilot = who == c ? -1 : c;
                    }
                }
            }
            s.AutoCarrier = s.Carrier;
            // a swap: the cards go with the people (stats again), and a Swap rock with its card
            var now = 0L;
            for (var h = 0; h < n; h++) now = now * 9 + (s.Players[h].Pilot + 1);
            if (now != pilots && Cards != null) { Cards.Recompute(s); RockOwners(s); }
            Bot.AssignRoles(this, s); // who chases for each team, once a tick before any bot thinks
            var inputs = new PlayerInput[n];
            for (var i = 0; i < n; i++)
            {
                var d = DriverOf(s, i);
                if (d < 0)
                {
                    // (with their own extra puck in the puck fields, so they play it like the puck)
                    var mine = PuckOf(s, i);
                    if (mine >= 0) s.SwapPuck(mine);
                    inputs[i] = Bot.Think(this, s, i);
                    if (mine >= 0) s.SwapPuck(mine);
                    continue;
                }
                var x = InputOf(raw, d);
                x.Buttons &= unchecked((byte)~(PlayerInput.Swap | PlayerInput.NoAutoSwap));
                inputs[i] = x;
            }
            // a person's look stays with their own player, whoever's steering it (their goals are credited to them)
            for (var h = 0; h < n; h++)
            {
                if (s.Players[h].Bot) { inputs[h].Look = 0; continue; }
                inputs[h].Look = InputOf(raw, h).Look;
            }
            return inputs;
        }

        /// <summary>The person steering player <paramref name="i"/> (themself, or someone swapped onto them), or -1 when the bot plays them.</summary>
        public static int DriverOf(GameState s, int i)
        {
            if (s == null) return -1;
            for (var h = 0; h < s.Players.Length; h++)
            {
                var p = s.Players[h];
                if (!p.Bot && (p.Pilot >= 0 ? p.Pilot : h) == i) return h;
            }
            return -1;
        }

        /// <summary>The player person <paramref name="h"/> is steering (their own, or a bot teammate), or -1 for a bot.</summary>
        public static int Steers(GameState s, int h)
        {
            if (s == null || h < 0 || h >= s.Players.Length || s.Players[h].Bot) return -1;
            var p = s.Players[h].Pilot;
            return p >= 0 && p < s.Players.Length ? p : h;
        }

        /// <summary>Person <paramref name="h"/> takes over the next bot-run teammate (by player number, wrapping round; their own player counts).</summary>
        private static void SwapToNext(GameState s, int h)
        {
            var me = s.Players[h];
            var cur = Steers(s, h);
            int first = -1, next = -1;
            for (var i = 0; i < s.Players.Length; i++)
            {
                if (i == cur || s.Players[i].Team != me.Team || DriverOf(s, i) >= 0) continue;
                if (first < 0) first = i;
                if (next < 0 && i > cur) next = i;
            }
            var pick = next >= 0 ? next : first;
            if (pick < 0) return;
            me.Pilot = pick == h ? -1 : pick;
        }

        private static PlayerInput InputOf(PlayerInput[] inputs, int i)
        {
            return inputs != null && i < inputs.Length ? inputs[i] : default(PlayerInput);
        }

        /// <summary>Stick, buttons, cooldowns and shooting for one player.</summary>
        private void Control(GameState s, int i, PlayerInput input, Fix dt)
        {
            var p = s.Players[i];
            // knocked out of the rink: waiting to come back
            if (p.OutTime > Fix.Zero)
            {
                p.PrevButtons = input.Buttons;
                p.Vel = FixVec2.Zero;
                if (p.Swallowed && !T.FreePlay) return; // swallowed by a Black Hole: gone until the face-off brings them back
                p.OutTime -= dt;
                if (p.OutTime > Fix.Zero) return;
                Respawn(s, i);
            }
            p.RespawnTime = Fix.Max(Fix.Zero, p.RespawnTime - dt);
            p.SmashFlight = Fix.Max(Fix.Zero, p.SmashFlight - dt);
            p.TechWindow = Fix.Max(Fix.Zero, p.TechWindow - dt);
            p.TechLock = Fix.Max(Fix.Zero, p.TechLock - dt);
            // gone through the boards some other way (very fast): out as well (not half way through a portal)
            if (p.PortalVia == 0 && !Map.Inside(p.Pos))
            {
                var away = p.Pos - Map.PuckSpot;
                KnockOut(s, i, p.Pos, away.SqrLength.Raw > 0 ? away.Normalized : p.Facing);
                return;
            }
            if (p.HitLag > Fix.Zero)
            {
                // frozen by a hit: no control until it's over (presses made now don't count later either)
                p.HitLag = Fix.Max(Fix.Zero, p.HitLag - dt);
                p.PrevButtons = input.Buttons;
                return;
            }
            var pressed = (byte)(input.Buttons & ~p.PrevButtons);
            p.PrevButtons = input.Buttons;
            // Smash: brake pressed as you hit the boards is a tech (one press, then a moment before another counts)
            if ((pressed & PlayerInput.ChargeBrake) != 0 && p.TechLock <= Fix.Zero && SmashOn(s)) { p.TechWindow = T.TechWindow; p.TechLock = T.TechLockout; }
            if (T.FreePlay && (pressed & PlayerInput.ResetPuck) != 0) ResetPuck(s);
            if (T.FreePlay && s.Phase == Phase.Play && input.Pick >= PlayerInput.PuckToMe && input.Pick <= PlayerInput.PuckAtOurNet) PuckDrill(s, i, input.Pick);

            var carrying = s.Carrier == i;

            // facing: the aim stick wins when it's pushed (twin-stick); otherwise you face where you move
            var move = input.Move;
            var aim = input.Aim;
            var deadzone = Fix.Ratio(1, 5);
            if (aim.SqrLength > deadzone * deadzone) TurnTowards(p, aim.Normalized, T.AimTurnRate * dt);
            else if (move.SqrLength > deadzone * deadzone) TurnTowards(p, move.Normalized, T.TurnRate * dt);

            p.Stun = Fix.Max(Fix.Zero, p.Stun - dt);
            p.GunCooldown = Fix.Max(Fix.Zero, p.GunCooldown - dt);
            p.InvisCooldown = Fix.Max(Fix.Zero, p.InvisCooldown - dt);
            p.CounterTime = Fix.Max(Fix.Zero, p.CounterTime - dt);
            p.CounterCooldown = Fix.Max(Fix.Zero, p.CounterCooldown - dt);
            p.InvisibleTime = Fix.Max(Fix.Zero, p.InvisibleTime - dt);
            p.ShockCooldown = Fix.Max(Fix.Zero, p.ShockCooldown - dt);
            p.SwapCooldown = Fix.Max(Fix.Zero, p.SwapCooldown - dt);
            p.PortalCooldown = Fix.Max(Fix.Zero, p.PortalCooldown - dt);
            SlotTimers(s, p, dt);
            RageTimers(s, p, dt);
            FlungFlight(p, dt);
            p.SlowTime = Fix.Max(Fix.Zero, p.SlowTime - dt);
            p.FastTime = Fix.Max(Fix.Zero, p.FastTime - dt);
            p.TossTime = Fix.Max(Fix.Zero, p.TossTime - dt);
            // a thrown teammate lands once they've slowed to skating speed
            if (p.TossTime > Fix.Zero && p.HeldBy < 0 && p.Vel.SqrLength < T.TossEndSpeed * T.TossEndSpeed) { p.TossTime = Fix.Zero; p.DashTime = Fix.Zero; }
            var rockHeld = RockCarriedBy(s, i);
            var carryingRock = rockHeld >= 0;
            // Friendly Fire: the teammate this player is carrying (thrown anyway once held too long)
            var mate = MateHeldBy(s, i);
            if (mate >= 0)
            {
                var m = s.Players[mate];
                m.HeldTime += dt;
                if (m.HeldTime >= T.MateHoldMax) { ThrowMate(s, i, mate, false); mate = -1; }
            }
            var holdingMate = mate >= 0;
            var holding = carrying || carryingRock || holdingMate;
            // carried by a teammate: no skating (you can still shoot the puck). Thrown (Friendly Fire): a boost, like a
            // booster pad - the throw's speed and a long glide, and you steer, brake and play as usual
            var flying = p.HeldBy >= 0;
            p.Shoved = Fix.Max(Fix.Zero, p.Shoved - dt);
            if (p.Shoved <= Fix.Zero) p.ShovedBy = -1;
            var control = p.Stun > Fix.Zero || p.Shoved > Fix.Zero ? T.StunControl : Fix.One; // (Smash flights: still steering)
            // Smash: the flight lasts until they've slowed to skating speed (the time is only a cap)
            if (p.SmashFlight > Fix.Zero && p.HitLag <= Fix.Zero && p.Vel.SqrLength < T.SmashFlightEnd * T.SmashFlightEnd) p.SmashFlight = Fix.Zero;
            var speed = p.Stats.MoveSpeed * (holding ? p.Stats.MoveSpeedWithPuck : Fix.One);
            if (p.SlowTime > Fix.Zero) speed *= Fix.One - p.Slow;          // Shockwave, the other team's ice
            if (p.FastTime > Fix.Zero) speed *= Fix.One + p.Fast;          // Team Play pass, your team's ice
            if (p.SlotPrizeTime > Fix.Zero && p.SlotPrize == CardLibrary.SlotSpeed) speed *= Fix.One + T.SlotSpeed; // Slot Machine
            if ((carrying || carryingRock) && input.Has(PlayerInput.ChargeBrake)) speed *= T.ChargeMoveSpeed; // charging a shot: slower (not while carrying a teammate)
            var push = flying ? Fix.Zero : T.MoveForce * speed * control;
            p.Vel += move * (push * dt);
            // getting going: an extra push, the further below top speed (along the stick) the stronger
            var stick = move.Length;
            if (stick > Fix.Ratio(1, 20) && T.Acceleration > Fix.Zero && push > Fix.Zero)
            {
                var top = push * stick / T.Drag;
                var along = FixVec2.Dot(p.Vel, move) / stick;
                var short_ = Fix.Clamp01(Fix.One - along / top);
                p.Vel += move * (push * T.Acceleration * short_ * dt);
            }
            var braking = !holding && input.Has(PlayerInput.ChargeBrake);
            p.DashCoast = Fix.Max(Fix.Zero, p.DashCoast - dt);
            // after a dash, lighter drag for a bit so you keep more speed when you chain them
            var drag = p.SmashFlight > Fix.Zero && p.HitLag <= Fix.Zero ? T.SmashDrag // Smash: flying from a check (brake only techs, at the boards)
                : braking ? T.BrakeDrag : p.TossTime > Fix.Zero ? T.MateTossDrag : p.Shoved > Fix.Zero ? T.TossDrag
                : (p.DashCoast > Fix.Zero ? T.DashCoastDrag : T.Drag);
            p.Vel -= p.Vel * Fix.Min(Fix.One, drag * dt);
            // Thruster: a thruster strapped on them pushes them along until it burns out
            if (p.ThrustTime > Fix.Zero)
            {
                var thrustDir = ThrustWorld(p, T.ThrustTurns);
                p.Vel += thrustDir * (T.ThrustForce * p.ThrustPower * dt);
                p.ThrustTime = Fix.Max(Fix.Zero, p.ThrustTime - dt);
            }

            var maxDashes = MaxDashes(p);
            if (p.DashCharge < maxDashes) p.DashCharge = Fix.Min(maxDashes, p.DashCharge + dt / DashRecharge(p));
            else if (p.DashCharge > maxDashes) p.DashCharge = maxDashes;
            p.DashTime = Fix.Max(Fix.Zero, p.DashTime - dt);
            p.NoPickup = Fix.Max(Fix.Zero, p.NoPickup - dt);

            // utility (Y / Triangle): every utility card you have that's ready
            if ((pressed & PlayerInput.Utility) != 0)
            {
                if (p.Stats.Invisibility > 0 && p.InvisCooldown <= Fix.Zero) { p.InvisibleTime = T.InvisTime; p.InvisCooldown = T.InvisCooldown; }
                // Counter: a short window that turns the other team's checks, shots and shockwaves back on them
                if (p.Stats.Counter > 0 && p.CounterCooldown <= Fix.Zero && !flying)
                {
                    p.CounterTime = T.CounterTime;
                    p.CounterCooldown = DashRecharge(p);
                    p.Counters++;
                }
                // Puck Gun (when you don't have the puck, a rock or a teammate)
                if (p.Stats.PuckGun > 0 && p.GunCooldown <= Fix.Zero && !holding && !flying) FireGun(s, i);
                if (p.Stats.PortalGun > 0 && p.PortalCooldown <= Fix.Zero && !flying && !carrying) FirePortal(s, i); // not with the puck
                if (p.Stats.SlotMachine > 0 && p.SlotSpin <= Fix.Zero && p.SlotPrizeTime <= Fix.Zero && p.SlotWait <= Fix.Zero) SpinSlots(s, p);
                if (p.Stats.Swap > 0 && !carrying && !holdingMate && !flying) UseSwap(s, i); // no throw/teleport while holding the puck or a teammate
            }
            // Shockwave: hold the utility button to grow it, let go to fire it (no cooldown); at a full charge it goes off
            // by itself, and the button must be let go before the next one grows (ShockHold below 0 = waiting for that)
            if (p.Stats.Shockwave > 0 && !flying)
            {
                if (input.Has(PlayerInput.Utility))
                {
                    if (p.ShockHold >= Fix.Zero)
                    {
                        p.ShockHold = Fix.Min(T.ShockChargeTime, p.ShockHold + dt);
                        if (p.ShockHold >= T.ShockChargeTime) { FireShockwave(s, i); p.ShockHold = -Fix.One; }
                    }
                }
                else
                {
                    if (p.ShockHold > Fix.Zero) FireShockwave(s, i);
                    p.ShockHold = Fix.Zero;
                }
            }
            else p.ShockHold = Fix.Zero;

            var step = dt * Fix.Clamp(p.Stats.ChargeSpeed, Fix.Ratio(1, 10), Fix.FromInt(10)) / T.ChargeTime;
            var full = Fix.One + Fix.Clamp(p.Stats.OverCharge, Fix.Zero, Fix.FromInt(5));
            if (!holding)
            {
                // pre-charge: holding charge/brake without the puck charges a shot (and still brakes), so a pass can
                // be fired on straight away (a one-timer). Let go without the puck and the charge is gone.
                p.Charge = input.Has(PlayerInput.ChargeBrake) && !flying ? Fix.Min(full, p.Charge + step) : Fix.Zero;
                // after a quick shot: wait until Shoot/check is let go before a hold can check
                if (!input.Has(PlayerInput.ShootCheck)) p.SuppressDash = false;
                // check: a dash that knocks people back. Not while carrying the puck or a rock, and not while dazed.
                // Holding the button keeps dashing: the next one as soon as there's a dash ready and the last one has finished.
                var dashWanted = !p.SuppressDash
                    && ((pressed & PlayerInput.ShootCheck) != 0 || (input.Has(PlayerInput.ShootCheck) && p.DashTime <= Fix.Zero));
                if (dashWanted && p.DashCharge >= Fix.One && p.Stun <= Fix.Zero && !flying)
                {
                    // the way you're skating if you're pushing the stick and have "dash where you move" on; else the way you face
                    var dashDir = input.Has(PlayerInput.DashMove) && move.SqrLength > deadzone * deadzone ? move.Normalized : p.Facing;
                    p.Vel += dashDir * (T.DashSpeed * p.Stats.DashPower);
                    p.DashDir = dashDir;
                    p.DashCharge -= Fix.One;
                    p.DashTime = T.DashHitTime;
                    p.DashCoast = T.DashCoast;
                }
                return;
            }

            // with the puck or a rock: shoot/check fires now; charge/brake charges until let go
            if ((pressed & PlayerInput.ShootCheck) != 0)
            {
                if (carrying) Shoot(s, i, false); else if (carryingRock) ShootRock(s, i, rockHeld, false); else ThrowMate(s, i, mate, false);
                p.SuppressDash = true;
                return;
            }
            // holding charge/brake as you pick it up carries on charging (a pre-charge keeps what it has)
            if (input.Has(PlayerInput.ChargeBrake)) p.Charge = Fix.Min(full, p.Charge + step);
            else if (p.Charge > Fix.Zero)
            {
                if (carrying) Shoot(s, i, true); else if (carryingRock) ShootRock(s, i, rockHeld, true); else ThrowMate(s, i, mate, true);
            }
        }

        /// <summary>Index of the rock this player is carrying, or -1.</summary>
        private static int RockCarriedBy(GameState s, int player)
        {
            for (var k = 0; k < s.Rocks.Length; k++) if (s.Rocks[k].Carrier == player) return k;
            return -1;
        }

        private static void TurnTowards(PlayerState p, FixVec2 want, Fix share)
        {
            var turned = (p.Facing + (want - p.Facing) * Fix.Min(Fix.One, share)).Normalized;
            p.Facing = turned.SqrLength.Raw > 0 ? turned : want;
        }

        /// <summary>A quick shot's speed: Power Shot makes it a full charge's (Over Charge doesn't add).</summary>
        private Fix QuickShotSpeed(PlayerState p) { return p.Stats.QuickShotFull > 0 ? T.ChargedShotMax : T.ShotSpeed * p.Stats.QuickShotPower; }

        /// <summary>
        /// Laser Sights: where carrier <paramref name="i"/>'s shot would go if they let go of the charge now, as the
        /// points of a line in <paramref name="pts"/> (empty if they don't have the puck). A ghost puck from where the
        /// puck is, at the shot's speed and way (the skater's own speed included), bouncing off the boards, pylons and
        /// stone walls as the real one does and slowing as it does (the same steps as MovePuck): it ends where the puck would stop, in a net, after a
        /// few bounces or at <see cref="Tuning.LaserLength"/>. Changes nothing (drawing only).
        /// </summary>
        public void LaserPath(GameState s, int i, System.Collections.Generic.List<FixVec2> pts)
        {
            pts.Clear();
            if (s == null || i < 0 || i >= s.Players.Length) return;
            // the puck they hold: the puck, or one of More Pucks' extra ones (a rock that's a puck)
            FixVec2 from;
            if (s.Carrier == i) from = s.PuckPos;
            else
            {
                var k = s.ExtraCarriedBy(i);
                if (k < 0) return;
                from = s.ExtraPucks[k].Pos;
            }
            Use(s);
            var p = s.Players[i];
            var charged = p.Charge <= Fix.One
                ? T.ChargedShotMin + (T.ChargedShotMax - T.ChargedShotMin) * p.Charge
                : T.ChargedShotMax * p.Charge;
            var vel = p.Facing * (charged * p.Stats.ShotPower) + p.Vel * Fix.Half;
            var speed = vel.Length;
            if (speed < Fix.One) return;
            // Momentum: it doesn't slow below a share of its starting speed (so it goes the whole way)
            var least = p.Stats.Momentum > 0 ? speed * Fix.Min(Fix.One, Fix.Ratio(T.MomentumPercent * p.Stats.Momentum, 100)) : Fix.Zero;
            Trace(s, from, vel, least, pts, T.LaserLength);
        }

        /// <summary>Is player <paramref name="i"/> holding a puck: the puck, or one of More Pucks' extra ones?</summary>
        public static bool HoldsAPuck(GameState s, int i)
        {
            if (s == null || i < 0 || i >= s.Players.Length) return false;
            return s.Carrier == i || s.ExtraCarriedBy(i) >= 0;
        }

        /// <summary>
        /// A ghost puck from <paramref name="pos"/> at <paramref name="vel"/>, moved exactly as MovePuck moves the real
        /// one (bouncing off boards, pylons and stone walls, slowing): the corners of its line in <paramref name="pts"/>
        /// (if given). Returns the index of the net it ends in (in Map.Goals), or -1: it stopped, bounced 4 times, or
        /// went <paramref name="length"/>. Changes nothing.
        /// </summary>
        private int Trace(GameState s, FixVec2 pos, FixVec2 vel, Fix least, System.Collections.Generic.List<FixVec2> pts, Fix length)
        {
            var speed = vel.Length;
            if (speed.Raw <= 0) return -1;
            var dir = vel / speed;
            if (pts != null) pts.Add(pos);
            // tick by tick, step by step, exactly as MovePuck and the drag at the end of a tick move the real one (the
            // size of each step matters on curved boards: many short walls, each push-out a little different)
            var dt = T.Dt;
            var sub = dt / T.Substeps;
            var most = T.PuckRadius * Fix.Half;
            var gone = Fix.Zero;
            var bounces = 0;
            for (var tick = 0; tick < T.TicksPerSecond * 6; tick++)
            {
                for (var k = 0; k < T.Substeps; k++)
                {
                    var steps = 1;
                    var travel = (vel * sub).Length;
                    if (travel > most) steps = Math.Min(8, (travel / most).FloorToInt() + 1);
                    var part = sub / steps;
                    var before = pos;
                    for (var m = 0; m < steps; m++)
                    {
                        var from = pos;
                        pos += vel * part;
                        var hit = FirstWallHit(from, pos);
                        if (hit < Fix.One) pos = from;
                        CollideWalls(ref pos, ref vel, T.PuckRadius, T.PuckWallBounce);
                        if (hit < Fix.One && FixVec2.Dot(vel, pos - from) >= Fix.Zero) vel = -vel * T.PuckWallBounce;
                        CollidePylons(s, ref pos, ref vel, T.PuckRadius, T.PuckWallBounce);
                        if (s.Stones.Length > 0) CollideStones(s, ref pos, ref vel, T.PuckRadius, T.PuckWallBounce);
                        gone += (pos - from).Length;
                    }
                    if (!Map.Inside(pos)) { pos = Map.Inside(before) ? before : pos; vel = -vel * T.PuckWallBounce; }
                    var now = vel.Length;
                    if (now.Raw <= 0) { if (pts != null) pts.Add(pos); return -1; }
                    var nd = vel / now;
                    // a turn: a corner of the line (a sharp one counts as a bounce)
                    var turn = FixVec2.Dot(nd, dir);
                    if (turn < Fix.Ratio(9995, 10000) && pts != null) pts.Add(pos);
                    if (turn < Fix.Ratio(9, 10)) bounces++;
                    dir = nd;
                    for (var gi = 0; gi < Map.Goals.Count; gi++)
                        if (Map.Goals[gi].Touches(pos, T.PuckRadius)) { if (pts != null) pts.Add(pos); return gi; }
                    if (gone >= length || bounces >= 4) { if (pts != null) pts.Add(pos); return -1; }
                }
                vel -= vel * Fix.Min(Fix.One, T.PuckDrag * dt);
                var sp = vel.Length;
                if (least > Fix.Zero && sp > Fix.Zero && sp < least) vel = vel * (least / sp);
                vel = vel.ClampLength(T.PuckMaxSpeed);
                if (vel.Length < Fix.Half && least <= Fix.Zero) break; // (as good as stopped)
            }
            if (pts != null) pts.Add(pos);
            return -1;
        }

        private void Shoot(GameState s, int i, bool released)
        {
            var p = s.Players[i];
            // letting go of charge: the charge decides. Shoot/check: a quick shot, or the charge so far if that's harder.
            // 0..1: tap → full (Min → Max). Above 1 (Over Charge): scales a full shot — 1.5 → 1.5× Max, 2 → 2×, …
            var charged = p.Charge <= Fix.One
                ? T.ChargedShotMin + (T.ChargedShotMax - T.ChargedShotMin) * p.Charge
                : T.ChargedShotMax * p.Charge;
            var quick = QuickShotSpeed(p);
            var speed = (released ? charged : Fix.Max(quick, p.Charge > Fix.Zero ? charged : Fix.Zero)) * p.Stats.ShotPower;
            s.Carrier = -1;
            // from where the puck is (it may have been pushed aside), unless it isn't actually at the wedge yet
            var reach = RadiusOf(p) + T.PuckRadius + T.CarrySlack;
            if ((s.PuckPos - p.Pos).SqrLength > reach * reach || !PuckFits(p.Pos, s.PuckPos)) s.PuckPos = CarrySpot(p);
            s.PuckVel = p.Facing * speed + p.Vel * Fix.Half;
            s.PuckTeam = p.Team;
            s.PassFrom = i; // a pass, if a teammate gets it before an opponent touches it
            s.ShotSpeed = s.PuckVel.Length; // (Momentum: the least it slows down to is a share of this)
            // noted for the sound side: a shot, and how hard next to a fully charged one
            p.ShotsFired++;
            p.ShotStrength = Fix.Clamp01(speed / T.ChargedShotMax);
            // Ice Trail: every shot lays ice behind the puck
            if (p.Stats.IceTrail > 0) StartIce(s, p);
            // Stone Wall: a full charge raises a wall along the puck's path (let go, or fired with Shoot: the same shot)
            if (p.Charge >= Fix.One && p.Stats.StoneWall > 0) StartStone(s);
            // Invisible Shot: a quick shot hides the puck from the other team for a moment
            s.PuckHidden = Fix.Zero; s.PuckHiddenTeam = -1;
            if (!released && p.Stats.GhostShot > 0) { s.PuckHidden = T.GhostShotTime; s.PuckHiddenTeam = p.Team; }
            // Cannon Ball: a full charge knocks back whoever on the other team catches it
            s.CannonTeam = p.Charge >= Fix.One && p.Stats.CannonBall > 0 ? p.Team : -1;
            s.CannonFrom = s.CannonTeam >= 0 ? i : -1;
            p.Charge = Fix.Zero;
            p.NoPickup = T.ShotPickupDelay;
        }

        // ------------------------------------------------------------------ Ice Trail

        // ------------------------------------------------------------------ Stone Wall

        /// <summary>Start raising a wall behind the puck that was just shot.</summary>
        private void StartStone(GameState s)
        {
            var speed = s.PuckVel.Length;
            if (speed < Fix.One) return;
            s.StoneDir = s.PuckVel / speed;
            s.StoneTip = s.PuckPos + s.StoneDir * Fix.Ratio(3, 10); // clear of the shooter's wedge
            s.StoneLaying = T.StoneLayTime;
            s.StoneLeft = T.StoneLength;
            s.StoneWalls++;
        }

        /// <summary>Stone Wall: the wall being raised behind this puck (the one in the puck fields).</summary>
        private void LayStones(GameState s, Fix dt)
        {
            // raising: a piece at a time, a little behind the puck, until it's long enough, the time's up, someone
            // has the puck, or it turned (off the boards, a body): a wall must never trap its own puck
            if (s.StoneLaying > Fix.Zero)
            {
                s.StoneLaying -= dt;
                var speed = s.PuckVel.Length;
                if (s.Carrier >= 0 || s.StoneLaying <= Fix.Zero || s.StoneLeft <= Fix.Zero || speed < Fix.One)
                    s.StoneLaying = Fix.Zero;
                else if (FixVec2.Dot(s.PuckVel, s.StoneDir) < speed * Fix.Ratio(7, 10))
                {
                    // it turned (off the boards, a body): carry on along the new way, a fresh piece starting behind it
                    s.StoneDir = s.PuckVel / speed;
                    s.StoneTip = s.PuckPos - s.StoneDir * T.StoneGap;
                }
                else
                {
                    var end = s.PuckPos - s.PuckVel / speed * T.StoneGap;
                    var d = end - s.StoneTip;
                    var len = d.Length;
                    if (len >= T.StoneSpacing && FixVec2.Dot(d, s.StoneDir) > Fix.Zero)
                    {
                        if (len > s.StoneLeft) { end = s.StoneTip + d / len * s.StoneLeft; len = s.StoneLeft; }
                        if (FirstWallHit(s.StoneTip, end) < Fix.One || !Map.Inside(s.StoneTip)) s.StoneTip = end; // never through the boards: start again past them
                        else
                        {
                            var a = new Stone[s.Stones.Length + 1];
                            Array.Copy(s.Stones, a, s.Stones.Length);
                            a[s.Stones.Length] = new Stone { A = s.StoneTip, B = end, Life = T.StoneLife, Wall = s.StoneWalls };
                            s.Stones = a;
                            s.StoneTip = end;
                            s.StoneLeft -= len;
                        }
                    }
                }
            }
        }

        /// <summary>Stone Wall: the pieces crumble as their time runs out.</summary>
        private void Stones(GameState s, Fix dt)
        {
            // crumbling
            var gone = 0;
            for (var k = 0; k < s.Stones.Length; k++)
            {
                s.Stones[k].Life -= dt;
                if (s.Stones[k].Life <= Fix.Zero) gone++;
            }
            if (gone > 0)
            {
                var keep = new Stone[s.Stones.Length - gone];
                var j = 0;
                foreach (var st in s.Stones) if (st.Life > Fix.Zero) keep[j++] = st;
                s.Stones = keep;
            }
        }

        /// <summary>RAGE: every piece of Stone Wall a raging player touches crumbles at once.</summary>
        private void SmashStones(GameState s, FixVec2 pos, Fix r)
        {
            r += WallHalf;
            var hit = 0;
            for (var k = 0; k < s.Stones.Length; k++)
            {
                var st = s.Stones[k];
                var half = (st.B - st.A) * Fix.Half;
                var mid = st.A + half;
                var len2 = half.SqrLength;
                var c = len2.Raw == 0 ? mid : mid + half * Fix.Clamp(FixVec2.Dot(pos - mid, half) / len2, -Fix.One, Fix.One);
                if ((pos - c).SqrLength < r * r) { s.Stones[k].Life = Fix.Zero; hit++; }
            }
            if (hit == 0) return;
            var keep = new Stone[s.Stones.Length - hit];
            var j = 0;
            foreach (var st in s.Stones) if (st.Life > Fix.Zero) keep[j++] = st;
            s.Stones = keep;
        }

        /// <summary>Keep a circle out of the Stone Walls (bouncing off them like the boards).</summary>
        private void CollideStones(GameState s, ref FixVec2 pos, ref FixVec2 vel, Fix r, Fix bounce)
        {
            r += WallHalf;
            foreach (var st in s.Stones)
            {
                var half = (st.B - st.A) * Fix.Half;
                var mid = st.A + half;
                var len2 = half.SqrLength;
                var c = len2.Raw == 0 ? mid : mid + half * Fix.Clamp(FixVec2.Dot(pos - mid, half) / len2, -Fix.One, Fix.One);
                var d = pos - c;
                if (d.SqrLength >= r * r) continue;
                var dist = d.Length;
                var n = dist.Raw > 0 ? d / dist : new FixVec2(-half.Y, half.X).Normalized;
                pos = c + n * r;
                var vn = FixVec2.Dot(vel, n);
                if (vn < Fix.Zero) vel -= n * (vn * (Fix.One + bounce));
            }
        }

        private void StartIce(GameState s, PlayerState shooter)
        {
            StopLaying(s, false); // a new trail: the last one carries on melting as it was
            s.IceTrails++;
            s.IceLayTrail = s.IceTrails;
            s.IceLaying = T.IceTime;
            s.IceAge = Fix.Zero;
            AddIce(s, new IcePoint { Pos = s.PuckPos, Trail = s.IceTrails, Team = shooter.Team, Slow = T.IceSlow * Math.Min(3, shooter.Stats.IceTrail), Laying = true, Melt = T.IceLife });
        }

        private static void AddIce(GameState s, IcePoint p)
        {
            if (s.Ice.Length >= 1200) return; // plenty: a trail is a few hundred points at most
            var a = new IcePoint[s.Ice.Length + 1];
            System.Array.Copy(s.Ice, a, s.Ice.Length);
            a[s.Ice.Length] = p;
            s.Ice = a;
        }

        /// <summary>The trail being laid is finished (time's up, or someone took the puck). What's there melts as it would.</summary>
        private void StopLaying(GameState s, bool pickedUp)
        {
            s.IceLaying = Fix.Zero;
            for (var i = 0; i < s.Ice.Length; i++) if (s.Ice[i].Trail == s.IceLayTrail) s.Ice[i].Laying = false;
            s.IceLayTrail = 0;
        }

        /// <summary>Ice Trail: the trail being laid behind this puck (the one in the puck fields).</summary>
        private void LayIce(GameState s, Fix dt)
        {
            // laying: a point every so often behind the loose puck, until the time's up or someone picks it up.
            // The first point lasts IceLife; the melting then creeps along the trail IceMeltPace times slower than it was laid.
            if (s.IceLaying > Fix.Zero)
            {
                s.IceLaying -= dt;
                s.IceAge += dt;
                if (s.Carrier >= 0) StopLaying(s, true);
                else if (s.IceLaying <= Fix.Zero) StopLaying(s, false);
                else
                {
                    var last = s.Ice.Length - 1;
                    while (last >= 0 && !(s.Ice[last].Laying && s.Ice[last].Trail == s.IceLayTrail)) last--;
                    if (last < 0) StopLaying(s, false);
                    else if ((s.PuckPos - s.Ice[last].Pos).SqrLength >= T.IceSpacing * T.IceSpacing)
                    {
                        var p = s.Ice[last];
                        p.Pos = s.PuckPos;
                        p.Melt = T.IceLife + s.IceAge * (T.IceMeltPace - Fix.One);
                        AddIce(s, p);
                    }
                }
            }
        }

        private void Ice(GameState s, Fix dt)
        {
            // melting
            var melted = 0;
            for (var i = 0; i < s.Ice.Length; i++)
            {
                s.Ice[i].Melt -= dt;
                if (s.Ice[i].Melt <= Fix.Zero) melted++;
            }
            if (melted > 0)
            {
                var keep = new IcePoint[s.Ice.Length - melted];
                var j = 0;
                foreach (var p in s.Ice) if (p.Melt > Fix.Zero) keep[j++] = p;
                s.Ice = keep;
            }
            // on the ice: the other team is slowed, the team whose ice it is sped up (IceBoost), while they're on it
            foreach (var q in s.Players)
            {
                var reach = T.IceRadius + RadiusOf(q) * Fix.Half;
                Fix slow = Fix.Zero, fast = Fix.Zero;
                foreach (var p in s.Ice)
                {
                    if ((q.Pos - p.Pos).SqrLength > reach * reach) continue;
                    if (p.Team != q.Team) slow = Fix.Max(slow, p.Slow);
                    else fast = T.IceBoost;
                }
                if (slow > Fix.Zero) SlowDown(q, slow, Fix.Ratio(1, 5));
                if (fast > Fix.Zero) SpeedUp(q, fast, Fix.Ratio(1, 5));
            }
        }

        // ------------------------------------------------------------------ the puck

        /// <summary>
        /// Where a carried puck sits: just in front of the player, or as far out as it can go without touching a wall
        /// (at any angle), so it never sits in the boards and a shot from there can't start outside the rink.
        /// Pressed right up against a wall, it may sit inside the player's body (the drawing side puts an outline on it).
        /// </summary>
        private FixVec2 CarrySpot(PlayerState p)
        {
            var reach = RadiusOf(p) + T.PuckRadius + Fix.Ratio(1, 50);
            if (PuckFits(p.Pos, p.Pos + p.Facing * reach)) return p.Pos + p.Facing * reach;
            // the furthest spot that fits, found by halving (deterministic, a dozen steps is plenty)
            Fix lo = Fix.Zero, hi = reach;
            for (var k = 0; k < 12; k++)
            {
                var mid = (lo + hi) / 2;
                if (PuckFits(p.Pos, p.Pos + p.Facing * mid)) lo = mid; else hi = mid;
            }
            return p.Pos + p.Facing * lo;
        }

        /// <summary>True when the carried puck overlaps the carrier's body (for the outline on screen).</summary>
        public bool PuckClippedInCarrier(GameState s)
        {
            if (s == null || s.Carrier < 0 || s.Carrier >= s.Players.Length) return false;
            Use(s);
            var c = s.Players[s.Carrier];
            var min = RadiusOf(c); // centre of puck inside the player disc → under the body
            return (s.PuckPos - c.Pos).SqrLength < min * min;
        }

        /// <summary>A puck at <paramref name="at"/> touches no wall, and no wall lies between it and <paramref name="from"/>.</summary>
        private bool PuckFits(FixVec2 from, FixVec2 at)
        {
            if (FirstWallHit(from, at) < Fix.One) return false;
            var r = T.PuckRadius + WallHalf;
            var r2 = r * r;
            return !TouchesWall(at, r);
        }

        private void MovePuck(GameState s, Fix sub)
        {
            if (s.Phase == Phase.Scored && _extraIn == 0) { s.PuckVel = FixVec2.Zero; return; } // gone into the net: nothing moves it (the others play on)
            if (s.Carrier >= 0)
            {
                var c = s.Players[s.Carrier];
                if (!Carry(s, sub)) return; // lost control of it
                if (s.Phase == Phase.Play && Steal(s)) return;
                c = s.Players[s.Carrier];
                // an opponent checking straight into the carried puck knocks it loose
                for (var j = 0; j < s.Players.Length; j++)
                {
                    var q = s.Players[j];
                    if (j == s.Carrier || q.Team == c.Team || q.DashTime <= Fix.Zero || s.Phase != Phase.Play) continue;
                    var reach = RadiusOf(q) + T.PuckRadius;
                    if ((s.PuckPos - q.Pos).SqrLength >= reach * reach) continue;
                    if (Countering(s, c, j))
                    {
                        // Counter: a check into the puck is a check into you: turned back (you keep it)
                        var into = c.Pos - q.Pos;
                        Knock(s, j, s.Carrier, into.SqrLength.Raw > 0 ? into.Normalized : q.Facing);
                        return;
                    }
                    Hit(c, (q.Pos - c.Pos).Normalized, Fix.Half);
                    var checkedOne = s.Carrier;
                    var dir = q.Vel.SqrLength.Raw > 0 ? q.Vel.Normalized : q.Facing;
                    KnockLoose(s, s.Carrier, dir, j, true);
                    Enrage(s, checkedOne, j);
                    q.DashTime = Fix.Zero; // that was the check
                    return;
                }
                return;
            }

            var before = s.PuckPos;
            var steps = 1;
            var travel = (s.PuckVel * sub).Length;
            var most = T.PuckRadius * Fix.Half;
            if (travel > most) steps = Math.Min(8, (travel / most).FloorToInt() + 1);
            var part = sub / steps;
            for (var k = 0; k < steps; k++)
            {
                var from = s.PuckPos;
                s.PuckPos += s.PuckVel * part;
                bool jumped;
                var puckWasIn = s.PuckPortal != 0;
                var inPortal = PortalPass(s, ref s.PuckPos, ref s.PuckVel, T.PuckRadius, ref s.PuckPortal, out jumped);
                if (inPortal < 0 && puckWasIn && Escaped(from, s.PuckPos)) { s.PuckPos = from; s.PuckVel = -s.PuckVel * T.PuckWallBounce; }
                if (inPortal >= 0)
                {
                    // in a portal: the wall there lets it in (no wall check), anything else still stops it
                    if (jumped) { StopLaying(s, false); s.StoneLaying = Fix.Zero; } // an Ice Trail / Stone Wall being laid ends here
                    CollideWalls(ref s.PuckPos, ref s.PuckVel, T.PuckRadius, T.PuckWallBounce, s, inPortal);
                    if (Escaped(from, s.PuckPos)) { s.PuckPos = from; s.PuckVel = -s.PuckVel * T.PuckWallBounce; s.PuckPortal = 0; }
                    CollidePylons(s, ref s.PuckPos, ref s.PuckVel, T.PuckRadius, T.PuckWallBounce);
                    if (s.Stones.Length > 0) CollideStones(s, ref s.PuckPos, ref s.PuckVel, T.PuckRadius, T.PuckWallBounce);
                    before = s.PuckPos;
                    continue;
                }
                // never through a wall: if the step crossed one, stop just before it and bounce
                var hit = FirstWallHit(from, s.PuckPos);
                if (hit < Fix.One) s.PuckPos = from;
                var was = s.PuckVel;
                CollideWalls(ref s.PuckPos, ref s.PuckVel, T.PuckRadius, T.PuckWallBounce);
                if (hit < Fix.One && FixVec2.Dot(s.PuckVel, s.PuckPos - from) >= Fix.Zero) s.PuckVel = -s.PuckVel * T.PuckWallBounce;
                CollidePylons(s, ref s.PuckPos, ref s.PuckVel, T.PuckRadius, T.PuckWallBounce);
                if (s.Stones.Length > 0) CollideStones(s, ref s.PuckPos, ref s.PuckVel, T.PuckRadius, T.PuckWallBounce);
                // a real bounce (not just sliding along a wall): the puck's speed changed by more than 2 u/s (for its sound)
                if ((s.PuckVel - was).SqrLength > Fix.FromInt(4)) { s.PuckKnocks++; s.PuckKnockSpeed = was.Length; }
            }
            KeepPuckIn(s, before);

            // (a pass still counts if it brushes past an opponent or bounces off them: only an opponent taking the puck
            // ends it, at the pick-up below)

            // pick-up: of everyone touching the puck who may pick it up, the closest gets it. An exact tie (two players
            // reaching a still puck on the same tick, as at a face-off) is settled by the match's random numbers,
            // never by player order, so neither slot nor team has an edge.
            if (s.Phase == Phase.Play)
            {
                int best = -1, ties = 0;
                var bestD = Fix.Zero;
                for (var i = 0; i < s.Players.Length; i++)
                {
                    var p = s.Players[i];
                    var r = RadiusOf(p) + T.PuckRadius;
                    var d2 = (s.PuckPos - p.Pos).SqrLength;
                    // already holding a Swap rock or a teammate: can't pick the puck up until they shoot/drop it
                    if (RockCarriedBy(s, i) >= 0 || MateHeldBy(s, i) >= 0) continue;
                    if (s.ExtraCarriedBy(i) >= 0) continue; // (already has another puck: More Pucks)
                    if (p.RageTime > Fix.Zero || p.Flung > Fix.Zero) continue; // no hands for the puck: raging, or knocked flying
                    if (p.NoPickup > Fix.Zero) continue;
                    // (the Wedge-only rule: touching the body isn't enough, the puck has to reach the wedge)
                    if (T.WedgeOnly ? !OnWedge(p, s.PuckPos) : d2 >= r * r && !(T.WedgePickup && OnWedge(p, s.PuckPos))) continue;
                    if (best < 0 || d2 < bestD) { best = i; bestD = d2; ties = 1; }
                    else if (d2 == bestD && s.NextRandom() % (uint)(++ties) == 0) best = i; // fair among equals
                }
                // Counter: the other team's shot (or hard pass) coming in is sent straight back at whoever sent it, as
                // hard, and it's now the countering player's shot (a Cannon Ball stays one, for their team)
                if (best >= 0 && Countering(s, s.Players[best], s.PassFrom) && s.PuckVel.SqrLength >= T.ShotSpeed * T.ShotSpeed / 4)
                {
                    var q = s.Players[best];
                    var senderIndex = s.PassFrom;
                    var sender = s.Players[senderIndex];
                    var speed = s.PuckVel.Length;
                    var back = sender.Pos - s.PuckPos;
                    var dir = back.SqrLength.Raw > 0 ? back.Normalized : -s.PuckVel.Normalized;
                    s.PuckVel = dir * (speed * T.CounterPuckSpeed); // (twice as fast as it came)
                    s.PuckPos = q.Pos + dir * (RadiusOf(q) + T.PuckRadius);
                    var cannon = s.CannonTeam >= 0;
                    s.CannonTeam = cannon ? q.Team : -1;
                    s.CannonFrom = cannon ? best : -1;
                    s.PassFrom = best;
                    Touched(s, best);
                    q.NoPickup = Fix.Max(q.NoPickup, Fix.Ratio(1, 4));
                    q.HitLag = Fix.Max(q.HitLag, T.HitLagMax * Fix.Half);
                    Countered(s, q, senderIndex);
                    best = -1;
                }
                if (best >= 0)
                {
                    var p = s.Players[best];
                    var shotFrom = s.PassFrom; // a pass or shot on its way (anyone's), for Carry-through below
                    if (IsSave(s, best)) s.Players[Credit(s, best)].Saves++;
                    if (s.PassFrom >= 0 && s.PassFrom != best && s.PassFrom < s.Players.Length && s.Players[s.PassFrom].Team == p.Team)
                    {
                        Passed(s, s.PassFrom, best);
                        // a pass carries the teammate on: a push along the puck's way, more for a harder pass
                        var boost = s.PuckVel * T.PassBoost;
                        if (boost.SqrLength > T.PassBoostMax * T.PassBoostMax) boost = boost.Normalized * T.PassBoostMax;
                        p.Vel += boost;
                    }
                    s.PassFrom = -1;
                    s.Carrier = best;
                    s.PuckTeam = p.Team;
                    PickedUp(p);
                    // Cannon Ball: catching the other team's full charge: it keeps going, and takes you with it along
                    // the shot (whatever way you were skating), gliding with little control for a moment. No hit pause.
                    if (s.CannonTeam >= 0 && s.CannonTeam != p.Team && s.PuckVel.SqrLength > T.ShotSpeed * T.ShotSpeed)
                    {
                        var light = Fix.One / WeightOf(p) * Fix.Clamp(p.Stats.KnockbackTaken, Fix.Ratio(1, 20), Fix.FromInt(10));
                        var dir = s.PuckVel.Normalized;
                        var along = FixVec2.Dot(p.Vel, dir);
                        var push = s.PuckVel.Length * T.CannonCarry * light;
                        // keep any sideways speed, replace the speed along the shot with the push (if it's harder)
                        p.Vel = p.Vel - dir * along + dir * Fix.Max(push, along);
                        p.Shoved = T.CannonTime;
                        p.ShovedBy = s.CannonFrom;
                    }
                    else if (s.CarryOn && s.CarryPercent > 0 && shotFrom >= 0 && shotFrom != best) CarryThrough(s, p);
                    s.CannonTeam = -1;
                    s.PuckPos = CarrySpot(p); // (a pre-charge carries on: see Control)
                    s.PuckVel = p.Vel;
                    return;
                }
            }

            // players who can't pick it up push it out of their way. Several at once: the farthest first and the
            // nearest last (so the nearest decides where it ends up); an exact tie is a coin toss. Never by player order:
            // the last push wins, so a fixed order hands the puck to the same player again and again.
            var n0 = 0;
            for (var i = 0; i < s.Players.Length; i++)
            {
                if (s.Players[i].Flung > Fix.Zero) continue; // knocked flying: the puck goes straight through them
                var r = RadiusOf(s.Players[i]) + T.PuckRadius;
                var dd = (s.PuckPos - s.Players[i].Pos).SqrLength;
                if (dd >= r * r) continue;
                // insert by distance, farthest first
                var at = n0;
                while (at > 0 && (_pushD[at - 1] < dd || (_pushD[at - 1] == dd && (s.NextRandom() & 1) == 0))) { _pushOrder[at] = _pushOrder[at - 1]; _pushD[at] = _pushD[at - 1]; at--; }
                _pushOrder[at] = i; _pushD[at] = dd;
                n0++;
            }
            for (var k = 0; k < n0; k++)
            {
                var p = s.Players[_pushOrder[k]];
                var r = RadiusOf(p) + T.PuckRadius;
                var d = s.PuckPos - p.Pos;
                if (d.SqrLength >= r * r) continue;
                // can't pick it up right now: it bounces off
                var dist = d.Length;
                var n = dist.Raw > 0 ? d / dist : p.Facing;
                var pushedFrom = s.PuckPos;
                s.PuckPos = p.Pos + n * r;
                // only a soft nudge: a player who can't pick it up yet (just shot it, or just lost it) shouldn't send it flying
                var rel = s.PuckVel - p.Vel;
                var vn = FixVec2.Dot(rel, n);
                if (vn < Fix.Zero) s.PuckVel -= n * (vn * Fix.Ratio(11, 10));
                // a player against the boards mustn't push the puck through them
                if (FirstWallHit(pushedFrom, s.PuckPos) < Fix.One) s.PuckPos = pushedFrom;
                CollideWalls(ref s.PuckPos, ref s.PuckVel, T.PuckRadius, T.PuckWallBounce);
                KeepPuckIn(s, pushedFrom);
            }
        }

        /// <summary>
        /// Does a puck at <paramref name="puck"/> touch <paramref name="p"/>'s wedge (the arrowhead in front, as drawn)?
        /// Worked out across the player's facing with the side folded over (|y|), so both sides, and mirrored
        /// players, get exactly the same answer.
        /// </summary>
        private readonly int[] _pushOrder = new int[8];
        private readonly Fix[] _pushD = new Fix[8];

        /// <summary>Picking up: the puck touches the wedge, with <see cref="Tuning.WedgeReach"/> to spare.</summary>
        private bool OnWedge(PlayerState p, FixVec2 puck) { return OnWedge(p, puck, T.PuckRadius + RadiusOf(p) * T.WedgeReach); }

        /// <summary>Whether a circle of radius <paramref name="pr"/> at <paramref name="at"/> touches the player's wedge.</summary>
        private bool OnWedge(PlayerState p, FixVec2 at, Fix pr)
        {
            var R = RadiusOf(p);
            var d = at - p.Pos;
            var x = FixVec2.Dot(d, p.Facing);
            var tipX = R * T.WedgeTip;
            var backX = R * T.WedgeBack;
            if (x < backX - pr || x > tipX + pr) return false;
            var y = Fix.Abs(FixVec2.Cross(p.Facing, d));
            var halfW = R * T.WedgeHalfWidth;
            if (y > halfW + pr) return false;
            // inside the triangle: behind the slanted edge and in front of the back edge
            var span = tipX - backX;
            if (x >= backX && y * span <= halfW * (tipX - x)) return true;
            // near an edge: the slanted one (tip to back corner), or the back one
            var q = new FixVec2(x, y);
            var tip = new FixVec2(tipX, Fix.Zero);
            var corner = new FixVec2(backX, halfW);
            var e = corner - tip;
            var t = Fix.Clamp(FixVec2.Dot(q - tip, e) / e.SqrLength, Fix.Zero, Fix.One);
            if ((q - (tip + e * t)).SqrLength <= pr * pr) return true;
            var onBack = new FixVec2(backX, Fix.Min(y, halfW));
            return (q - onBack).SqrLength <= pr * pr;
        }

        /// <summary>
        /// Where the carried puck goes this substep. Out in the open it sits at the front of the wedge. Against a wall
        /// (or pylon) it pulls in along the facing — even into the carrier's body — so you keep it; another player's
        /// body can still shove it off the wedge and make you lose it.
        /// Returns false if the carrier lost control.
        /// </summary>
        private bool Carry(GameState s, Fix sub)
        {
            var ci = s.Carrier;
            var c = s.Players[ci];
            var reach = RadiusOf(c) + T.PuckRadius + Fix.Ratio(1, 50);
            var spot = c.Pos + c.Facing * reach;
            FixVec2 pos;
            var into = CarryPortal(s, c, spot);
            if (into >= 0)
            {
                // into a portal ahead of you: it slides in (drawn coming out of the other one), never far enough to
                // reach a net's box behind that wall; once you go through, it's in front of you again over there
                var P = s.Portals[into];
                var face = P.Pos + P.Normal * WallHalf;
                var depth = FixVec2.Dot(spot - face, P.Normal);
                var deepest = -(WallHalf * 2 - T.PuckRadius - Fix.Ratio(1, 20));
                s.PuckPos = depth < deepest ? spot + P.Normal * (deepest - depth) : spot;
                s.PuckVel = c.Vel;
                s.PuckPortal = P.Id;
                return true;
            }
            s.PuckPortal = 0;
            if (!CarryBlocked(s, ci, spot)) pos = spot;
            else
            {
                // boards / pylons: sit as far forward as fits (may clip into the carrier). Other bodies can still shove.
                pos = CarrySpot(c);
                var shoved = false;
                for (var j = 0; j < s.Players.Length; j++)
                {
                    if (j == ci) continue;
                    var q = s.Players[j];
                    var min = RadiusOf(q) + T.PuckRadius;
                    var d = pos - q.Pos;
                    if (d.SqrLength >= min * min) continue;
                    var dist = d.Length;
                    pos = q.Pos + (dist.Raw > 0 ? d / dist : c.Facing) * min;
                    shoved = true;
                }
                if (shoved)
                {
                    // after a shove: keep out of the boards, then slide round the wedge if squeezed into the carrier
                    var v = FixVec2.Zero;
                    CollideWalls(ref pos, ref v, T.PuckRadius, Fix.Zero);
                    CollidePylons(s, ref pos, ref v, T.PuckRadius, Fix.Zero);
                    CollideRocks(s, ref pos, ref v, T.PuckRadius, Fix.Zero);
                    var o = pos - c.Pos;
                    var od = o.Length;
                    if (od < reach - Fix.Ratio(1, 100))
                    {
                        var dir = od.Raw > 0 ? o / od : c.Facing;
                        var cross = FixVec2.Cross(c.Facing, dir);
                        // dead in line (a kick-off along the middle line): straight out, no side to pick, so a mirrored
                        // match stays mirrored (a random side is only fair to a rink turned round, not a mirrored one)
                        var side = cross > Fix.Zero ? Fix.One : cross < Fix.Zero ? -Fix.One : Fix.Zero;
                        var tangent = new FixVec2(-dir.Y, dir.X) * side;
                        var slid = dir * reach + tangent * (reach - od + Fix.Ratio(1, 50));
                        pos = c.Pos + slid.Normalized * reach;
                        v = FixVec2.Zero;
                        CollideWalls(ref pos, ref v, T.PuckRadius, Fix.Zero);
                        CollidePylons(s, ref pos, ref v, T.PuckRadius, Fix.Zero);
                        CollideRocks(s, ref pos, ref v, T.PuckRadius, Fix.Zero);
                    }
                }
            }

            if (FirstWallHit(c.Pos, pos) < Fix.One || !PuckFits(c.Pos, pos)) pos = CarrySpot(c);

            // still in control? Walls alone never take it (clipping into you is fine). Another body shoving it off the
            // wedge still does.
            var away = pos - c.Pos;
            var len = away.Length;
            var inCarrier = len <= RadiusOf(c);
            var lost = !inCarrier && (len > reach + T.CarrySlack || (len.Raw > 0 && FixVec2.Dot(away / len, c.Facing) < T.CarryHoldCos));
            s.PuckPos = pos;
            s.PuckVel = c.Vel;
            if (!lost) return true;
            s.Carrier = -1;
            s.PassFrom = -1;
            s.PuckVel = c.Vel * Fix.Half + (len.Raw > 0 ? away / len : c.Facing) * T.LoseControlSpeed;
            c.NoPickup = Fix.Max(c.NoPickup, T.LoseControlDelay);
            c.Charge = Fix.Zero;
            return false;
        }

        /// <summary>
        /// The portal (an index) a carried puck at <paramref name="spot"/> is going into ahead of its carrier, or -1: the
        /// carrier is on that portal's side facing into it, and the puck's at or past its face, within its length.
        /// </summary>
        private int CarryPortal(GameState s, PlayerState c, FixVec2 spot)
        {
            if (s.Portals.Length < 2) return -1;
            var half = T.PortalLength * Fix.Half;
            for (var k = 0; k < s.Portals.Length; k++)
            {
                var P = s.Portals[k];
                if (Partner(s, k) < 0) continue;
                var face = P.Pos + P.Normal * WallHalf;
                if (FixVec2.Dot(c.Facing, P.Normal) >= Fix.Zero) continue;                     // facing away from it
                if (FixVec2.Dot(c.Pos - face, P.Normal) < -Fix.Ratio(1, 20)) continue;          // the carrier's past it
                if (FixVec2.Dot(spot - face, P.Normal) >= T.PuckRadius) continue;              // not reached it yet
                if (Fix.Abs(FixVec2.Dot(spot - face, new FixVec2(-P.Normal.Y, P.Normal.X))) > half) continue;
                return k;
            }
            return -1;
        }

        /// <summary>Is the puck part way into a portal, past its face (so in the wall there, not in anything behind it)?</summary>
        private bool PuckInPortal(GameState s)
        {
            if (s.PuckPortal == 0) return false;
            foreach (var P in s.Portals)
                if (P.Id == s.PuckPortal) return FixVec2.Dot(s.PuckPos - (P.Pos + P.Normal * WallHalf), P.Normal) < T.PuckRadius;
            return false;
        }

        /// <summary>Would a carried puck at <paramref name="at"/> touch the boards, a pylon or another player (or be the other side of a wall)?</summary>
        private bool CarryBlocked(GameState s, int carrier, FixVec2 at)
        {
            if (!PuckFits(s.Players[carrier].Pos, at)) return true;
            foreach (var py in s.Pylons)
            {
                var r = py.Radius + T.PuckRadius;
                if ((at - py.Pos).SqrLength < r * r) return true;
            }
            for (var j = 0; j < s.Players.Length; j++)
            {
                if (j == carrier) continue;
                var r = RadiusOf(s.Players[j]) + T.PuckRadius;
                if ((at - s.Players[j].Pos).SqrLength < r * r) return true;
            }
            return false;
        }

        /// <summary>
        /// An opponent who gets their wedge (as drawn, a little reach to spare) onto the carried puck takes it (no bump
        /// needed). Of several, the one whose wedge is most squarely on it; an exact tie is a coin toss. Returns true if the puck changed hands.
        /// </summary>
        private bool Steal(GameState s)
        {
            var c = s.Players[s.Carrier];
            if (c.CounterTime > Fix.Zero) return false; // Counter: nobody takes it off you meanwhile
            int best = -1, ties = 0;
            var bestD = Fix.Zero;
            for (var j = 0; j < s.Players.Length; j++)
            {
                var q = s.Players[j];
                if (j == s.Carrier || q.Team == c.Team || q.NoPickup > Fix.Zero || q.Stun > Fix.Zero || MateHeldBy(s, j) >= 0 || q.HeldBy >= 0 || q.RageTime > Fix.Zero || q.Flung > Fix.Zero) continue;
                if (s.ExtraCarriedBy(j) >= 0) continue; // (they have a puck of their own: More Pucks)
                if (!OnWedge(q, s.PuckPos, T.PuckRadius + T.StealReach)) continue;
                var mid = q.Pos + q.Facing * (RadiusOf(q) * (T.WedgeTip + T.WedgeBack) / Fix.FromInt(2));
                var d2 = (s.PuckPos - mid).SqrLength;
                if (best < 0 || d2 < bestD) { best = j; bestD = d2; ties = 1; }
                else if (d2 == bestD && s.NextRandom() % (uint)(++ties) == 0) best = j;
            }
            if (best < 0) return false;
            TakePuck(s, best);
            return true;
        }

        /// <summary>
        /// MOMENTUM: while it's the loose shot of a player holding Momentum, the puck doesn't slow below 33% (per card,
        /// up to all) of the speed it was shot at. Ends once someone has the puck or the other team touches it.
        /// </summary>
        private void Momentum(GameState s)
        {
            if (s.Carrier >= 0 || s.PassFrom < 0 || s.PassFrom >= s.Players.Length) { s.ShotSpeed = Fix.Zero; return; }
            var cards = s.Players[s.PassFrom].Stats.Momentum;
            if (cards <= 0 || s.ShotSpeed <= Fix.Zero) return;
            var least = s.ShotSpeed * Fix.Min(Fix.One, Fix.Ratio(T.MomentumPercent * cards, 100));
            var now = s.PuckVel.Length;
            if (now > Fix.Zero && now < least) s.PuckVel = s.PuckVel * (least / now);
        }

        /// <summary>
        /// The safety net: if the puck ever ends up outside the rink (or its centre inside a wall), put it back where it
        /// was and send it back the way it came.
        /// </summary>
        private void KeepPuckIn(GameState s, FixVec2 lastGood)
        {
            if (Map.Inside(s.PuckPos)) return;
            s.PuckPos = Map.Inside(lastGood) ? lastGood : Map.PuckSpot;
            s.PuckVel = -s.PuckVel * T.PuckWallBounce;
        }

        private void CheckGoal(GameState s)
        {
            if (PuckInPortal(s)) return; // half way through a portal (on the back of a net): not in the net
            // Cannon Ball: a carrier the shot is still carrying off, shoved into their own net (puck or body in): a goal
            // for the shooter
            if (s.Carrier >= 0)
            {
                var c = s.Players[s.Carrier];
                var by = c.ShovedBy;
                if (c.Shoved > Fix.Zero && by >= 0 && by < s.Players.Length && s.Players[by].Team != c.Team)
                    foreach (var g in Map.Goals)
                        if (g.Team == c.Team && (g.Touches(s.PuckPos, T.PuckRadius) || g.Touches(c.Pos, RadiusOf(c))))
                        {
                            Goal(s, 1 - g.Team, by);
                            return;
                        }
            }
            foreach (var g in Map.Goals)
            {
                if (!g.Touches(s.PuckPos, T.PuckRadius)) continue; // the moment the puck touches the goal box
                // a defender may carry the puck into their own net (it's safe while they hold it); let it go in there
                // and it's a goal for the other team
                if (s.Carrier >= 0 && s.Players[s.Carrier].Team == g.Team) continue;
                // LOYAL: a loose shot of a player holding it can go into their own net without counting (until someone
                // else touches it). A Cannon Ball shoving them in still counts (that's the check above).
                if (s.Carrier < 0 && s.PassFrom >= 0 && s.PassFrom < s.Players.Length
                    && s.Players[s.PassFrom].Team == g.Team && s.Players[s.PassFrom].Stats.Loyal > 0) continue;
                Goal(s, 1 - g.Team, -1);
                return;
            }
        }

        /// <summary>A goal for <paramref name="scorer"/>: by <paramref name="by"/> if known (a Cannon Ball), else worked out.</summary>
        private void Goal(GameState s, int scorer, int by, bool extra = false)
        {
            {
                s.Score[scorer]++;
                s.LastScorer = scorer;
                // (an extra puck: nothing to work out from the puck's touches, so by or nobody)
                s.LastGoalPlayer = by >= 0 ? by : extra ? -1 : WhoScored(s, scorer);
                // stats: the goal is the shooter's (or carrier's) on the scoring team; an own goal is nobody's. The
                // assist is the teammate who had it just before them.
                NoteTouch(s);
                var credit = by >= 0 ? by : extra ? -1 : Shooter(s, scorer);
                // nobody on the scoring team shot or carried it in, but one of them touched it since the face-off:
                // theirs (the last to touch it). Only an own goal when none of them did.
                var touched = scorer == 0 ? s.TeamTouch0 : s.TeamTouch1;
                if (credit < 0 && !extra && touched >= 0 && touched < s.Players.Length && s.Players[touched].Team == scorer) credit = touched;
                s.LastAssist = -1;
                s.LastGoalBy = -1;
                if (credit >= 0)
                {
                    s.LastGoalBy = Credit(s, credit);
                    s.Players[s.LastGoalBy].Goals++;
                    if (by < 0 && s.Touch1 == credit && s.Touch2 >= 0 && s.Touch2 != credit && s.Touch2 < s.Players.Length && s.Players[s.Touch2].Team == scorer)
                    {
                        s.LastAssist = Credit(s, s.Touch2);
                        if (s.LastAssist != s.LastGoalBy) s.Players[s.LastAssist].Assists++;
                        else s.LastAssist = -1;
                    }
                }
                s.Touch1 = -1; s.Touch2 = -1;
                s.TeamTouch0 = -1; s.TeamTouch1 = -1;
                var blastAt = s.PuckPos;
                // how fast it went in (carried in: the carrier's speed); an extra puck's is set by its caller
                if (!extra) s.LastGoalSpeed = s.Carrier >= 0 && s.Carrier < s.Players.Length ? s.Players[s.Carrier].Vel.Length : s.PuckVel.Length;
                // the puck is gone (until the face-off): it stops where it went in, and anything it was doing ends
                if (s.Carrier >= 0) s.Carrier = -1;
                s.PuckVel = FixVec2.Zero;
                s.ShotSpeed = Fix.Zero;
                StopLaying(s, false);
                s.StoneLaying = Fix.Zero;
                s.PuckHidden = Fix.Zero; s.PuckHiddenTeam = -1; s.CannonTeam = -1;
                s.Phase = Phase.Scored;
                s.PhaseTime = Celebration(s);
                if (_extraIn > 0) _extraScored = true; // (an extra puck: it becomes the puck once traded back, see Out)
                foreach (var p in s.Players) p.SkipVote = false;
                // goal explosion: shove everyone and loose rocks away from the puck (puck stays in the net); a scorer
                // with the Black Hole look pulls them in instead (and keeps pulling: Swallow)
                var pull = s.LastGoalBy >= 0 && s.Players[s.LastGoalBy].GoalPull;
                BlastFrom(s, blastAt, T.GoalBlastRange, T.DashKnockback * T.GoalBlastPush * (pull ? T.HoleBlast : Fix.One), -1, true, false, true, false, pull);
                if (pull) { s.HoleAt = blastAt; s.HoleTime = T.HoleTime; }
            }
        }

        /// <summary>
        /// Does the goal just scored end the match (a golden goal in overtime, or the goal that reaches the winning
        /// score)? The match ends when its celebration does.
        /// </summary>
        public bool FinalGoal(GameState s)
        {
            return s.Overtime || (T.TimeLimit <= Fix.Zero && T.GoalsToWin > 0 && (s.Score[0] >= T.GoalsToWin || s.Score[1] >= T.GoalsToWin));
        }

        /// <summary>How long the celebration after a goal lasts: longer for the one that wins the match, when there's a replay to wait for.</summary>
        public Fix Celebration(GameState s)
        {
            return T.CelebrateTime + (T.Replays && FinalGoal(s) ? T.FinalGoalExtra : Fix.Zero);
        }

        /// <summary>The scoring team's player who put it in (the last shooter, else the carrier), or -1 (an own goal).</summary>
        private static int Shooter(GameState s, int team)
        {
            if (s.PassFrom >= 0 && s.PassFrom < s.Players.Length && s.Players[s.PassFrom].Team == team) return s.PassFrom;
            if (s.Carrier >= 0 && s.Carrier < s.Players.Length && s.Players[s.Carrier].Team == team) return s.Carrier;
            return -1;
        }

        /// <summary>Who a stat goes to: the person steering player <paramref name="i"/> (swapped onto a bot, it's theirs), else the player.</summary>
        private static int Credit(GameState s, int i)
        {
            var d = DriverOf(s, i);
            return d >= 0 ? d : i;
        }

        /// <summary>Who touched the puck (carrying it, or it against them): the last of each team, for own goals.</summary>
        private void TeamTouches(GameState s)
        {
            if (s.Carrier >= 0) { Touched(s, s.Carrier); return; }
            var near = T.PuckRadius + Fix.Ratio(1, 20);
            for (var i = 0; i < s.Players.Length; i++)
            {
                var p = s.Players[i];
                var r = RadiusOf(p) + near;
                if ((p.Pos - s.PuckPos).SqrLength <= r * r) Touched(s, i);
            }
        }

        private static void Touched(GameState s, int i)
        {
            if (i < 0 || i >= s.Players.Length) return;
            if (s.Players[i].Team == 0) s.TeamTouch0 = i;
            else if (s.Players[i].Team == 1) s.TeamTouch1 = i;
        }

        /// <summary>Keep the last two players to hold the puck (for assists).</summary>
        private static void NoteTouch(GameState s)
        {
            if (s.Carrier < 0 || s.Carrier == s.Touch1) return;
            s.Touch2 = s.Touch1;
            s.Touch1 = s.Carrier;
        }

        /// <summary>
        /// A save: a player picking up a shot from the other team that was on its way into their own net (heading
        /// at it, and due there within about a second and a half).
        /// </summary>
        private bool IsSave(GameState s, int picker)
        {
            if (s.PassFrom < 0 || s.PassFrom >= s.Players.Length) return false;
            var p = s.Players[picker];
            if (s.Players[s.PassFrom].Team == p.Team) return false;
            var speed = s.PuckVel.Length;
            if (speed < Fix.FromInt(6)) return false;
            var to = Bot.GoalCentre(Map, p.Team) - s.PuckPos;
            var dist = to.Length;
            if (dist.Raw <= 0) return true;
            if (FixVec2.Dot(s.PuckVel, to) < speed * dist * Fix.Ratio(85, 100)) return false;
            return dist < speed * Fix.Ratio(3, 2);
        }

        /// <summary>Player to celebrate: the last passer/shooter on the scoring team, else whoever on that team is nearest the puck.</summary>
        private static int WhoScored(GameState s, int team)
        {
            if (s.PassFrom >= 0 && s.PassFrom < s.Players.Length && s.Players[s.PassFrom].Team == team) return s.PassFrom;
            if (s.Carrier >= 0 && s.Carrier < s.Players.Length && s.Players[s.Carrier].Team == team) return s.Carrier;
            var best = -1;
            var bestD = Fix.Zero;
            for (var i = 0; i < s.Players.Length; i++)
            {
                if (s.Players[i].Team != team) continue;
                var d = (s.Players[i].Pos - s.PuckPos).SqrLength;
                if (best < 0 || d < bestD) { best = i; bestD = d; }
            }
            return best;
        }

        /// <summary>
        /// Shove players (except <paramref name="skipPlayer"/>), and optionally the loose puck and loose Swap rocks,
        /// away from <paramref name="at"/>. Used by the goal explosion and Shockwave.
        /// </summary>
        /// <summary>The player whose shockwave <see cref="BlastFrom"/> is blowing out (-1: a goal blast), for Counter.</summary>
        private int _blastFrom = -1;
        /// <summary>Smash: how much of a check's damage the shockwave being fired does up close (by how long it was charged).</summary>
        private Fix _blastSmash;

        private void BlastFrom(GameState s, FixVec2 at, Fix radius, Fix push, int skipPlayer, bool markHit, bool shovePuck, bool shoveRocks, bool knockLoose = false, bool inward = false)
        {
            var way = inward ? -Fix.One : Fix.One;
            if (radius.Raw <= 0 || push.Raw <= 0) return;
            for (var j = 0; j < s.Players.Length; j++)
            {
                if (j == skipPlayer) continue;
                var q = s.Players[j];
                var d = q.Pos - at;
                var dist = d.Length;
                if (dist > radius + RadiusOf(q)) continue;
                FixVec2 n;
                if (dist.Raw > 0) n = d / dist;
                else
                {
                    var bits = s.NextRandom();
                    n = new FixVec2((bits & 1) == 0 ? Fix.One : -Fix.One, (bits & 2) == 0 ? Fix.One : -Fix.One).Normalized;
                }
                var falloff = Fix.One - Fix.Half * Fix.Clamp01(dist / radius);
                n = n * way;
                if (Countering(s, q, _blastFrom))
                {
                    // Counter: the one who sent the shockwave gets the push this player would have had (away from
                    // them), and loses the puck
                    var src = s.Players[_blastFrom];
                    var away = src.Pos - q.Pos;
                    var dir = away.SqrLength.Raw > 0 ? away.Normalized : -n;
                    src.Vel += dir * (push * falloff);
                    Hit(src, -dir, Fix.Ratio(4, 5));
                    Fling(src, q.Team, src.HitLag);
                    var srcPuck = PuckOf(s, _blastFrom);
                    In(s, srcPuck);
                    if (s.Carrier == _blastFrom) KnockLoose(s, _blastFrom, dir, -1);
                    Out(s, srcPuck);
                    DropMate(s, _blastFrom);
                    Countered(s, q, _blastFrom);
                    continue;
                }
                // a Shockwave from the other team: Smash damage (and the push grows with it, as a check's does), and
                // it counts as a check taken for RAGE
                var foe = _blastFrom >= 0 && _blastFrom < s.Players.Length && s.Players[_blastFrom].Team != q.Team && q.OutTime <= Fix.Zero;
                var smashed = foe && SmashOn(s);
                var critS = foe ? Crit(s, _blastFrom, q) : Fix.One; // (Crit Glasses)
                if (smashed) Smashed(q, _blastSmash * falloff * critS);
                q.Vel += n * (push * falloff * (smashed ? SmashKnock(q) : Fix.One) * critS);
                if (markHit) Hit(q, -n, critS > Fix.One ? Fix.One : Fix.Half);
                if (_blastFrom >= 0 && _blastFrom < s.Players.Length) Fling(q, s.Players[_blastFrom].Team, q.HitLag); // (Shockwave)
                if (knockLoose)
                {
                    // Shockwave: a carrier it reaches loses the puck (it pops out the way they were blown), and
                    // anyone carrying a teammate (Friendly Fire) drops them
                    var held = PuckOf(s, j);
                    In(s, held);
                    if (s.Carrier == j && !LoyalTo(s, _blastFrom, j)) KnockLoose(s, j, n, -1); // (Loyal: a teammate keeps it)
                    Out(s, held);
                    DropMate(s, j);
                    q.HeldBy = -1; q.HeldTime = Fix.Zero;
                }
                if (foe) Enrage(s, j, _blastFrom); // (after the puck has been knocked away: a rage starting drops it)
            }
            // the loose pucks (each of them, More Pucks; a goal blast leaves the one in the net)
            for (var pk = shovePuck ? -1 : 0; pk < s.ExtraPucks.Length && (shovePuck || shoveRocks); pk++)
            {
            In(s, pk);
            if (s.Carrier < 0)
            {
                var d = s.PuckPos - at;
                var dist = d.Length;
                if (dist <= radius + T.PuckRadius)
                {
                    FixVec2 n;
                    if (dist.Raw > 0) n = d / dist;
                    else
                    {
                        var bits = s.NextRandom();
                        n = new FixVec2((bits & 1) == 0 ? Fix.One : -Fix.One, (bits & 2) == 0 ? Fix.One : -Fix.One).Normalized;
                    }
                    var falloff = Fix.One - Fix.Half * Fix.Clamp01(dist / radius);
                    s.PuckVel += n * (push * falloff);
                    // a Shockwave that moves the puck counts as its owner's shot: their goal if it goes in, a pass
                    // (Team Play) if a teammate takes it next, and a touch for assists
                    if (_blastFrom >= 0 && _blastFrom < s.Players.Length)
                    {
                        var o = _blastFrom;
                        s.PassFrom = o;
                        s.PuckTeam = s.Players[o].Team;
                        s.ShotSpeed = s.PuckVel.Length;
                        Touched(s, o);
                        if (s.Touch1 != o) { s.Touch2 = s.Touch1; s.Touch1 = o; }
                    }
                }
            }
            Out(s, pk);
            }
            if (!shoveRocks) return;
            for (var r = 0; r < s.Rocks.Length; r++)
            {
                var rk = s.Rocks[r];
                if (rk.Carrier >= 0) continue; // carried rocks ride with their player
                var d = rk.Pos - at;
                var dist = d.Length;
                if (dist > radius + RockR(rk)) continue;
                FixVec2 n;
                if (dist.Raw > 0) n = d / dist;
                else
                {
                    var bits = s.NextRandom();
                    n = new FixVec2((bits & 1) == 0 ? Fix.One : -Fix.One, (bits & 2) == 0 ? Fix.One : -Fix.One).Normalized;
                }
                var falloff = Fix.One - Fix.Half * Fix.Clamp01(dist / radius);
                rk.Vel += n * (push * falloff);
                s.Rocks[r] = rk;
            }
        }

        // ------------------------------------------------------------------ bumps between players

        private void Bumps(GameState s)
        {
            var ps = s.Players;
            for (var i = 0; i < ps.Length; i++)
                for (var j = i + 1; j < ps.Length; j++)
                {
                    PlayerState a = ps[i], b = ps[j];
                    if (a.HeldBy == j || b.HeldBy == i) continue; // Friendly Fire: carrying them
                    var d = b.Pos - a.Pos;
                    var minD = RadiusOf(a) + RadiusOf(b);
                    if (d.SqrLength >= minD * minD) continue;
                    var dist = d.Length;
                    var n = dist.Raw > 0 ? d / dist : FixVec2.Right;
                    Fix wa = WeightOf(a), wb = WeightOf(b);
                    // RAGE: against the other team a raging player hardly gives (as if Tuning.RageTaken times as heavy)
                    if (a.RageTime > Fix.Zero && b.Team != a.Team) wa /= T.RageTaken;
                    if (b.RageTime > Fix.Zero && a.Team != b.Team) wb /= T.RageTaken;
                    var sum = wa + wb;

                    // RAGE: someone flying from a raging check bounces off the raging player's team, and a raging player
                    // off their own teammates; the one bounced off doesn't move at all
                    bool aSolid = Solid(a, b), bSolid = Solid(b, a);
                    if (aSolid != bSolid)
                    {
                        var mover = aSolid ? b : a;
                        var wall = aSolid ? a : b;
                        var away = aSolid ? n : -n; // from the solid one to the one bouncing
                        mover.Pos += away * (minD - dist);
                        var into = FixVec2.Dot(mover.Vel - wall.Vel, away);
                        if (into < Fix.Zero)
                        {
                            mover.Vel -= away * ((Fix.One + T.WallBounce) * into);
                            if (-into >= T.BumpHitSpeed) Hit(mover, -away, Fix.Min(Fix.Clamp01(-into / T.BumpHitMax), Fix.Ratio(7, 10)));
                        }
                        mover.DashTime = Fix.Zero;
                        continue;
                    }

                    // a check into someone knocks them back, dazes them and knocks the puck loose
                    var closing = FixVec2.Dot(a.Vel - b.Vel, n);
                    bool aChecks = a.DashTime > Fix.Zero && closing > Fix.Zero, bChecks = b.DashTime > Fix.Zero && closing > Fix.Zero;
                    if (aChecks && bChecks)
                    {
                        // head-on: whoever is moving into the other harder wins; a dead heat is a coin toss, not player order
                        Fix aIn = FixVec2.Dot(a.Vel, n), bIn = -FixVec2.Dot(b.Vel, n);
                        if (aIn == bIn) aChecks = (s.NextRandom() & 1) == 0; else aChecks = aIn > bIn;
                        bChecks = !aChecks;
                    }
                    if (aChecks) Knock(s, i, j, n);
                    else if (bChecks) Knock(s, j, i, -n);
                    else if (closing >= T.BumpStripSpeed && a.Team != b.Team)
                    {
                        // a plain bump at a proper speed (no dash) between the two teams: no knockback, but it knocks a
                        // carrier's puck loose and both feel it (never a lightning-sized hit: that's for checks). A softer
                        // bump shows nothing at all (no sparks, sound or squash), so nothing looks like a hit that should
                        // have knocked the puck loose and didn't.
                        var power = Fix.Clamp01(closing / T.BumpHitMax);
                        Hit(a, n, Fix.Min(power, Fix.Ratio(7, 10)));
                        Hit(b, -n, Fix.Min(power, Fix.Ratio(7, 10)));
                        if (power > Fix.Ratio(3, 10)) { var lag = T.HitLagMax * power * Fix.Half; a.HitLag = Fix.Max(a.HitLag, lag); b.HitLag = Fix.Max(b.HitLag, lag); }
                        BumpLoose(s, i, j, n);
                        BumpLoose(s, j, i, -n);
                    }

                    // push apart (the lighter one moves more) and bounce
                    var overlap = minD - dist;
                    a.Pos -= n * (overlap * wb / sum);
                    b.Pos += n * (overlap * wa / sum);
                    var rv = FixVec2.Dot(b.Vel - a.Vel, n);
                    if (rv < Fix.Zero)
                    {
                        var impulse = -(Fix.One + T.PlayerBounce) * rv * wa * wb / sum;
                        a.Vel -= n * (impulse / wa);
                        b.Vel += n * (impulse / wb);
                    }
                }
        }

        /// <summary>
        /// Thruster: <paramref name="from"/> (holding the card) checked <paramref name="to"/> along <paramref name="n"/> (from
        /// them to the one checked): a thruster goes on <paramref name="to"/>, unless one is already burning on them. With
        /// Tuning.ThrustTurns it's stuck to their body: <see cref="PlayerState.ThrustDir"/> is kept relative to the way
        /// they face (X along it, Y to its left), so it turns as they turn.
        /// </summary>
        private void Thrust(GameState s, int from, int to, FixVec2 n)
        {
            PlayerState a = s.Players[from], b = s.Players[to];
            if (a.Stats.Thruster <= 0 || b.ThrustTime > Fix.Zero || b.OutTime > Fix.Zero || a.OutTime > Fix.Zero) return;
            if (T.ThrustWho == 1 && a.Team == b.Team) return;
            if (T.ThrustWho == 2 && a.Team != b.Team) return;
            var dir = n;
            if (T.ThrustAim == 1) dir = b.Facing;
            else if (T.ThrustAim == 2 && a.Vel.SqrLength > Fix.Ratio(1, 100)) dir = a.Vel.Normalized;
            else if (T.ThrustAim == 3)
            {
                // a random way (from the game's own random numbers, so every PC agrees)
                var r = s.NextRandom();
                var x = Fix.FromInt((int)(r & 0xFFF)) / Fix.FromInt(2048) - Fix.One;
                var y = Fix.FromInt((int)((r >> 12) & 0xFFF)) / Fix.FromInt(2048) - Fix.One;
                var v = new FixVec2(x, y);
                if (v.SqrLength > Fix.Ratio(1, 100)) dir = v.Normalized;
            }
            // (stuck to the body: the way it pushes, as seen from the way they face)
            b.ThrustDir = T.ThrustTurns ? new FixVec2(FixVec2.Dot(dir, b.Facing), b.Facing.X * dir.Y - b.Facing.Y * dir.X) : dir;
            b.ThrustTime = T.ThrustTime;
            b.ThrustPower = Fix.One + T.ThrustStack * Fix.FromInt(a.Stats.Thruster - 1);
            b.Thrusts++;
        }

        /// <summary>Thruster: the way <paramref name="p"/>'s thruster pushes right now, in the rink (it turns with them).</summary>
        public static FixVec2 ThrustWorld(PlayerState p, bool turns)
        {
            if (!turns) return p.ThrustDir;
            var f = p.Facing;
            return f * p.ThrustDir.X + new FixVec2(-f.Y, f.X) * p.ThrustDir.Y;
        }

        /// <summary>
        /// Does <paramref name="p"/> stand like a wall when <paramref name="q"/> runs into them? Yes for a team against
        /// someone they knocked flying, and (RAGE) for a raging player's teammates against them.
        /// </summary>
        private static bool Solid(PlayerState p, PlayerState q)
        {
            if (q.Flung > Fix.Zero && q.FlungTeam >= 0 && p.Team == q.FlungTeam && p.Flung <= Fix.Zero) return true;
            return q.RageTime > Fix.Zero && p.Team == q.Team && p.RageTime <= Fix.Zero;
        }

        /// <summary>Is <paramref name="q"/> countering something from player <paramref name="by"/> (the other team's)?</summary>
        private static bool Countering(GameState s, PlayerState q, int by)
        {
            return q.CounterTime > Fix.Zero && by >= 0 && by < s.Players.Length && s.Players[by].Team != q.Team;
        }

        /// <summary>
        /// Counter turned something from player <paramref name="by"/> back: it's ready again straight away (and the
        /// drawing side bursts), and <paramref name="by"/> is stunned for Tuning.CounterStun.
        /// </summary>
        private void Countered(GameState s, PlayerState q, int by)
        {
            q.CounterHits++;
            q.CounterCooldown = Fix.Zero;
            if (by < 0 || by >= s.Players.Length) return;
            var b = s.Players[by];
            b.Stun = Fix.Max(b.Stun, T.CounterStun * (b.RageTime > Fix.Zero ? T.CounterRageStun : Fix.One)); // (RAGE: 2.5x as long)
        }

        /// <summary>Loyal: player <paramref name="by"/> holds Loyal and <paramref name="j"/> is a teammate (they never knock the puck off them).</summary>
        private static bool LoyalTo(GameState s, int by, int j)
        {
            return by >= 0 && by < s.Players.Length && j >= 0 && j < s.Players.Length && by != j
                && s.Players[by].Team == s.Players[j].Team && s.Players[by].Stats.Loyal > 0;
        }

        /// <summary>A hard bump (<see cref="Tuning.BumpStripSpeed"/>) from <paramref name="from"/> knocks <paramref name="to"/>'s puck loose along <paramref name="n"/> (not through Counter).</summary>
        private void BumpLoose(GameState s, int from, int to, FixVec2 n)
        {
            var k = PuckOf(s, to);
            In(s, k);
            if (s.Carrier == to && !Countering(s, s.Players[to], from)) KnockLoose(s, to, n, from, true);
            Out(s, k);
        }

        /// <summary>
        /// How squarely <paramref name="a"/> ran into <paramref name="b"/> along <paramref name="n"/>: 1 at 1.5 dashes' speed,
        /// and with Uncapped hits (Tuning.NoSpeedCap) it keeps going (twice as fast, twice as hard: the check's push, its
        /// Smash damage); off, never past 1. A slow bump still counts 0.4. (The bounce itself grows with speed either way.)
        /// </summary>
        private Fix HowHard(PlayerState a, PlayerState b, FixVec2 n)
        {
            var hard = Fix.Max(Fix.Ratio(2, 5), FixVec2.Dot(a.Vel - b.Vel, n) / (T.DashSpeed * Fix.Ratio(3, 2)));
            return T.NoSpeedCap ? hard : Fix.Min(Fix.One, hard);
        }

        private void Knock(GameState s, int from, int to, FixVec2 n)
        {
            PlayerState a = s.Players[from], b = s.Players[to];
            a.DashTime = Fix.Zero; // one hit per dash
            if (Countering(s, b, from))
            {
                // Counter: the countering player takes nothing and keeps the puck; the checker gets the check back,
                // CounterKnock times as hard as it would have hit (and loses the puck, if they had it)
                var hardC = HowHard(a, b, n);
                var heavierC = WeightOf(a) / WeightOf(b) * Fix.Clamp(a.Stats.KnockbackGiven * b.Stats.KnockbackTaken, Fix.Ratio(1, 20), Fix.FromInt(10));
                var backC = Fix.Clamp(a.Stats.KnockbackTaken, Fix.Ratio(1, 20), Fix.FromInt(10));
                var smashC = SmashOn(s);
                if (smashC) Smashed(a, hardC * Fix.Clamp(b.Stats.KnockbackGiven, Fix.Half, Fix.FromInt(3)));
                a.Vel = b.Vel - n * (T.DashKnockback * heavierC * backC * T.CounterKnock * Fix.Max(Fix.One, hardC) * (smashC ? SmashKnock(a) : Fix.One));
                var lagC = T.HitLagMax * Fix.Clamp(hardC * heavierC, Fix.Ratio(2, 5), Fix.One);
                a.HitLag = Fix.Max(a.HitLag, lagC);
                b.HitLag = Fix.Max(b.HitLag, lagC);
                Hit(a, n, Fix.One);
                Fling(a, b.Team, a.HitLag);
                var fromPuck = PuckOf(s, from);
                In(s, fromPuck);
                if (s.Carrier == from) KnockLoose(s, from, -n, -1, true); // (the countering player may take it straight away)
                Out(s, fromPuck);
                s.Players[Credit(s, to)].Bumps++;
                Countered(s, b, from);
                return;
            }
            // RAGE: a raging player never knocks a teammate about (see Bumps: they just bounce off)
            if (a.RageTime > Fix.Zero && a.Team == b.Team) return;
            // how hard it was: the checker's speed into the other player (see HowHard), times how much heavier the checker
            // is (weight, Knockback Given and Taken). An even check is a solid hit; a much heavier or faster checker's is a big one.
            var hard = HowHard(a, b, n);
            var heavier = WeightOf(a) / WeightOf(b) * Fix.Clamp(a.Stats.KnockbackGiven * b.Stats.KnockbackTaken, Fix.Ratio(1, 20), Fix.FromInt(10));
            var force = hard * heavier;
            var lag = T.HitLagMax * Fix.Clamp(force, Fix.Ratio(2, 5), Fix.One);
            a.HitLag = Fix.Max(a.HitLag, lag);
            b.HitLag = Fix.Max(b.HitLag, lag);
            // Smash: the other team's check adds damage, and the more damage, the further it sends you (weight still
            // counts: a heavier player takes the same damage but goes less far)
            var smash = a.Team != b.Team && SmashOn(s);
            // Crit Glasses: the other team's check lands harder (knockback and Smash damage)
            var crit = a.Team != b.Team ? Crit(s, from, b) : Fix.One;
            if (smash)
            {
                Smashed(b, hard * Fix.Clamp(a.Stats.KnockbackGiven, Fix.Half, Fix.FromInt(3)) * crit);
                // a bigger hit pause the more damage they have
                var longer = Fix.Min(T.SmashLagMax, Fix.One + b.Damage / T.SmashLagPer) * lag;
                a.HitLag = Fix.Max(a.HitLag, longer);
                b.HitLag = Fix.Max(b.HitLag, longer);
                b.SmashFlight = Fix.Max(b.SmashFlight, SmashFlightFor(b) + b.HitLag);
            }
            // RAGE: harder still. Any check from the other team sends them flying: no touching the puck, and the
            // checker's team are walls to them
            var raged = a.RageTime > Fix.Zero && a.Team != b.Team;
            // (a check faster than 1.5 dashes' speed pushes harder too, with Uncapped hits: the usual push at the usual speeds)
            b.Vel += n * (T.DashKnockback * heavier * Fix.Max(Fix.One, hard) * (smash ? SmashKnock(b) : Fix.One) * (raged ? T.RageHitHarder : Fix.One) * crit);
            if (a.Team != b.Team) Fling(b, a.Team, b.HitLag, raged);
            // what the screen shows: an even check at full speed is 0.6; lightning needs a clearly heavier checker
            var power = Fix.Clamp(force * Fix.Ratio(3, 5), Fix.Ratio(2, 5), Fix.One);
            // Smash: the more damage they have, the heavier the hit looks and sounds (sparks, then lightning and the big
            // thud from about 60 %; the full hit at 100 %)
            if (smash) power = Fix.Min(Fix.One, power + (Fix.One - power) * Fix.Clamp01(b.Damage / Fix.FromInt(100)));
            if (crit > Fix.One) power = Fix.One; // (a crit always looks and sounds like the biggest hit)
            if (a.Team == b.Team && (a.Stats.FriendlyFire > 0 || a.TossTime > Fix.Zero))
            {
                // Friendly Fire: checking a teammate with your wedge picks them up (puck and all) to throw; they're never dazed by
                // it and keep the puck. A thrown teammate landing on a teammate is just a bump, too.
                if (CanGrab(s, from, to) && GrabHeld(a) && OnWedge(a, b.Pos, RadiusOf(b) + T.MateGrabReach)) GrabMate(s, from, to);
                Hit(b, -n, Fix.Ratio(1, 2));
                Hit(a, n, Fix.Ratio(2, 5));
                return;
            }
            // Thruster: the checker's card straps a thruster on them
            Thrust(s, from, to, n);
            // a real check frees a carried teammate, and makes a carrier drop the one they hold
            s.Players[Credit(s, from)].Bumps++;
            b.HeldBy = -1; b.HeldTime = Fix.Zero;
            DropMate(s, to);
            // no daze from a check (only the Puck Gun stuns): the hit lag above is the pause
            Hit(b, -n, power);
            Hit(a, n, power * Fix.Half);
            var toPuck = PuckOf(s, to);
            In(s, toPuck);
            if (s.Carrier == to && !LoyalTo(s, from, to)) // (Loyal: a teammate keeps it)
            {
                // checking the carrier knocks the puck loose: it pops out the way the check was going, and nobody
                // owns it until someone picks it up (the checker has to wait a moment, so it doesn't just change hands)
                KnockLoose(s, to, n, from, true);
            }
            Out(s, toPuck);
            if (a.Team != b.Team) Enrage(s, to, from); // (after the puck has been knocked away: a rage starting drops it)
            if (a.RageTime > Fix.Zero && a.Team != b.Team) Launch(s, to, n);
            if (a.Team != b.Team && a.Stats.Ukulele > 0) Strum(s, from, to);
        }

        /// <summary>
        /// Crit Glasses: does player <paramref name="by"/>'s hit on <paramref name="q"/> (the other team's) crit? With n
        /// cards (up to 3) it's n in Tuning.CritOdds (+33% a card, 3 always). Gives how many times as hard it lands, for the
        /// knockback and the Smash damage both (Tuning.CritKnock; 1 when it doesn't crit). A crit counts in
        /// <see cref="PlayerState.CritHits"/> for the drawing side ("CRIT!" and its sound).
        /// </summary>
        private Fix Crit(GameState s, int by, PlayerState q)
        {
            if (by < 0 || by >= s.Players.Length || s.Players[by].Team == q.Team) return Fix.One;
            var n = Math.Min(3, s.Players[by].Stats.Crit);
            if (n <= 0) return Fix.One;
            if (n < T.CritOdds && s.NextRandom() % (uint)T.CritOdds >= (uint)n) return Fix.One;
            q.CritHits++;
            return T.CritKnock;
        }

        /// <summary>
        /// Ukulele: player <paramref name="by"/> just checked <paramref name="first"/>. Lightning jumps on from them to the
        /// nearest of the other team within Tuning.ShockMax not hit yet, then on from that one, up to Tuning.UkuleleJumps times.
        /// </summary>
        private void Strum(GameState s, int by, int first)
        {
            var a = s.Players[by];
            var hit = new bool[s.Players.Length];
            hit[by] = true; hit[first] = true;
            var last = first;
            for (var jump = 0; jump < T.UkuleleJumps; jump++)
            {
                var at = s.Players[last].Pos;
                int best = -1;
                var bestD = Fix.Zero;
                for (var j = 0; j < s.Players.Length; j++)
                {
                    var q = s.Players[j];
                    if (hit[j] || q.Team == a.Team || q.OutTime > Fix.Zero || q.HeldBy >= 0) continue;
                    var d2 = (q.Pos - at).SqrLength;
                    var reach = T.UkuleleRange + RadiusOf(q);
                    if (d2 > reach * reach) continue;
                    if (best < 0 || d2 < bestD) { best = j; bestD = d2; }
                }
                if (best < 0) return;
                hit[best] = true;
                Zapped(s, by, last, best);
                last = best;
            }
        }

        /// <summary>Ukulele: lightning from player <paramref name="src"/> hits <paramref name="j"/>, Tuning.UkulelePower of a check from <paramref name="by"/>.</summary>
        private void Zapped(GameState s, int by, int src, int j)
        {
            PlayerState a = s.Players[by], q = s.Players[j];
            var zaps = new Zap[s.Zaps.Length + 1];
            System.Array.Copy(s.Zaps, zaps, s.Zaps.Length);
            zaps[s.Zaps.Length] = new Zap { From = src, To = j, Life = T.ZapLife };
            s.Zaps = zaps;
            q.ZapHits++;
            // Counter: the lightning stops there (and the one who sent it is stunned, as with anything turned back)
            if (Countering(s, q, by)) { Countered(s, q, by); return; }
            var d = q.Pos - s.Players[src].Pos;
            var n = d.SqrLength.Raw > 0 ? d.Normalized : a.Facing;
            var heavier = WeightOf(a) / WeightOf(q) * Fix.Clamp(a.Stats.KnockbackGiven * q.Stats.KnockbackTaken, Fix.Ratio(1, 20), Fix.FromInt(10));
            var smash = SmashOn(s);
            var crit = Crit(s, by, q);
            if (smash) Smashed(q, T.UkulelePower * Fix.Clamp(a.Stats.KnockbackGiven, Fix.Half, Fix.FromInt(3)) * crit);
            q.HitLag = Fix.Max(q.HitLag, T.HitLagMax * Fix.Clamp(heavier * T.UkulelePower, Fix.Ratio(2, 5), Fix.One));
            q.Vel += n * (T.DashKnockback * heavier * T.UkulelePower * (smash ? SmashKnock(q) : Fix.One) * crit);
            if (smash) q.SmashFlight = Fix.Max(q.SmashFlight, SmashFlightFor(q) + q.HitLag);
            Fling(q, a.Team, q.HitLag);
            Hit(q, -n, crit > Fix.One ? Fix.One : Fix.Ratio(3, 5));
            q.HeldBy = -1; q.HeldTime = Fix.Zero;
            DropMate(s, j);
            var theirs = PuckOf(s, j);
            In(s, theirs);
            if (s.Carrier == j) KnockLoose(s, j, n, -1);
            Out(s, theirs);
            Enrage(s, j, by, T.UkulelePower);
        }

        /// <summary>Ukulele: bolts fade, and go once they have.</summary>
        private static void FadeZaps(GameState s, Fix dt)
        {
            var left = 0;
            for (var k = 0; k < s.Zaps.Length; k++) if (s.Zaps[k].Life - dt > Fix.Zero) left++;
            var zaps = new Zap[left];
            for (int k = 0, m = 0; k < s.Zaps.Length; k++)
            {
                var z = s.Zaps[k];
                z.Life -= dt;
                if (z.Life > Fix.Zero) zaps[m++] = z;
            }
            s.Zaps = zaps;
        }

        // ------------------------------------------------------------------ Friendly Fire: carrying teammates

        /// <summary>Index of the teammate this player is carrying, or -1.</summary>
        private static int MateHeldBy(GameState s, int holder)
        {
            for (var j = 0; j < s.Players.Length; j++) if (s.Players[j].HeldBy == holder) return j;
            return -1;
        }

        /// <summary>Friendly Fire only picks a teammate up while charge/brake is held (this tick's buttons), so it's never by accident.</summary>
        private static bool GrabHeld(PlayerState a) { return (a.PrevButtons & PlayerInput.ChargeBrake) != 0; }

        /// <summary>Whether <paramref name="from"/> may pick up their teammate <paramref name="to"/>: hands free, nobody already carried or flying.</summary>
        private bool CanGrab(GameState s, int from, int to)
        {
            PlayerState a = s.Players[from], b = s.Players[to];
            if (s.Phase != Phase.Play || a.Team != b.Team || a.Stats.FriendlyFire <= 0) return false;
            if (a.HeldBy >= 0 || b.HeldBy >= 0 || a.TossTime > Fix.Zero || b.TossTime > Fix.Zero) return false;
            if (s.Carrier == from || RockCarriedBy(s, from) >= 0 || RockCarriedBy(s, to) >= 0) return false;
            return MateHeldBy(s, from) < 0 && MateHeldBy(s, to) < 0;
        }

        /// <summary>
        /// Friendly Fire: a teammate who touches your wedge is picked up, the same way the puck is. Of every pair, the
        /// closest goes first; an exact tie (two with the card touching each other) is settled by the match's random numbers,
        /// never by player order.
        /// </summary>
        private void GrabTouching(GameState s)
        {
            if (s.Phase != Phase.Play) return;
            var any = false;
            foreach (var p in s.Players) if (p.Stats.FriendlyFire > 0) { any = true; break; }
            if (!any) return;
            while (true)
            {
                int bestFrom = -1, bestTo = -1, ties = 0;
                var bestD = Fix.Zero;
                for (var i = 0; i < s.Players.Length; i++)
                {
                    var a = s.Players[i];
                    if (a.Stats.FriendlyFire <= 0 || a.NoPickup > Fix.Zero || a.HitLag > Fix.Zero || !GrabHeld(a)) continue;
                    for (var j = 0; j < s.Players.Length; j++)
                    {
                        if (j == i || s.Players[j].Team != a.Team) continue;
                        var d2 = (s.Players[j].Pos - a.Pos).SqrLength;
                        if (!OnWedge(a, s.Players[j].Pos, RadiusOf(s.Players[j]) + T.MateGrabReach) || !CanGrab(s, i, j)) continue;
                        if (bestFrom < 0 || d2 < bestD) { bestFrom = i; bestTo = j; bestD = d2; ties = 1; }
                        else if (d2 == bestD && s.NextRandom() % (uint)(++ties) == 0) { bestFrom = i; bestTo = j; }
                    }
                }
                if (bestFrom < 0) return;
                GrabMate(s, bestFrom, bestTo);
            }
        }

        private void GrabMate(GameState s, int from, int to)
        {
            PlayerState a = s.Players[from], b = s.Players[to];
            b.HeldBy = from;
            b.HeldTime = Fix.Zero;
            b.DashTime = Fix.Zero;
            b.Pos = MateSpot(a, b);
            b.Vel = a.Vel;
        }

        /// <summary>Where a carried teammate rides: just in front of their carrier, touching.</summary>
        private FixVec2 MateSpot(PlayerState holder, PlayerState mate)
        {
            return holder.Pos + holder.Facing * (RadiusOf(holder) + RadiusOf(mate) + Fix.Ratio(1, 50));
        }

        /// <summary>Carried teammates go where their carrier's arms are, facing the same way (they stop at the boards).</summary>
        private void CarryMates(GameState s)
        {
            for (var j = 0; j < s.Players.Length; j++)
            {
                var m = s.Players[j];
                if (m.HeldBy < 0) continue;
                if (m.HeldBy >= s.Players.Length || m.HeldBy == j) { m.HeldBy = -1; continue; }
                var h = s.Players[m.HeldBy];
                m.Pos = MateSpot(h, m);
                m.Vel = h.Vel;
                m.Facing = h.Facing; // facing out, the way they'll be thrown (and with their puck clear of the carrier)
                CollideWalls(ref m.Pos, ref m.Vel, RadiusOf(m), T.WallBounce);
            }
        }

        /// <summary><paramref name="holder"/> lets go of the teammate they carry (if any): they slide off with the carrier's speed.</summary>
        private void DropMate(GameState s, int holder)
        {
            var mate = MateHeldBy(s, holder);
            if (mate < 0) return;
            var m = s.Players[mate];
            m.HeldBy = -1;
            m.HeldTime = Fix.Zero;
        }

        /// <summary>Throw a carried teammate the way the player faces, like a shot (quick or charged) but slower. They keep the puck if they have it.</summary>
        private void ThrowMate(GameState s, int i, int mate, bool released)
        {
            if (mate < 0 || mate >= s.Players.Length) return;
            var p = s.Players[i];
            var m = s.Players[mate];
            if (m.HeldBy != i) return;
            var charged = p.Charge <= Fix.One
                ? T.ChargedShotMin + (T.ChargedShotMax - T.ChargedShotMin) * p.Charge
                : T.ChargedShotMax * p.Charge;
            var quick = QuickShotSpeed(p);
            var speed = (released ? charged : Fix.Max(quick, p.Charge > Fix.Zero ? charged : Fix.Zero)) * p.Stats.ShotPower;
            m.HeldBy = -1;
            m.HeldTime = Fix.Zero;
            m.Pos = MateSpot(p, m);
            CollideWalls(ref m.Pos, ref m.Vel, RadiusOf(m), T.WallBounce);
            m.Vel = p.Facing * speed + p.Vel * Fix.Half;
            m.Facing = p.Facing;
            m.TossTime = T.TossTime;
            m.DashTime = T.TossTime; // a thrown teammate checks whoever they hit
            SpeedUp(m, T.MateBoost, T.MateBoostTime); // and skates faster for a while after
            p.ShotsFired++;
            p.ShotStrength = Fix.Clamp01(speed / T.ChargedShotMax);
            p.Charge = Fix.Zero;
            p.NoPickup = T.ShotPickupDelay;
        }

        /// <summary>
        /// The carrier <paramref name="carrier"/> loses the puck: it pops loose in direction <paramref name="dir"/>.
        /// <paramref name="by"/> (the checker, or -1) can't grab it for a moment. A <paramref name="check"/> pops it out as
        /// hard as the match's Knock-away setting says.
        /// </summary>
        private void KnockLoose(GameState s, int carrier, FixVec2 dir, int by, bool check = false)
        {
            var c = s.Players[carrier];
            s.Carrier = -1;
            s.PassFrom = -1;
            var pop = check ? T.KnockLooseSpeed * Fix.Ratio(s.KnockPercent, 100) : T.KnockLooseSpeed;
            s.PuckVel = c.Vel * Fix.Half + dir * pop;
            c.NoPickup = T.StolenPickupDelay;
            c.Charge = Fix.Zero;
            if (by >= 0) s.Players[by].NoPickup = Fix.Max(s.Players[by].NoPickup, T.CheckerPickupDelay);
        }

        /// <summary>Someone just got the puck (loose, stolen, or an extra puck). Wavedash (or the match rule): their dashes are all back.</summary>
        private void PickedUp(PlayerState p)
        {
            if (p.Stats.Wavedash > 0 || T.WavedashForAll) p.DashCharge = Fix.Max(p.DashCharge, MaxDashes(p));
        }

        /// <summary><paramref name="to"/> takes the puck off whoever has it.</summary>
        private void TakePuck(GameState s, int to)
        {
            PickedUp(s.Players[to]);
            if (s.Carrier >= 0)
            {
                var old = s.Players[s.Carrier];
                old.NoPickup = T.StolenPickupDelay;
                old.Charge = Fix.Zero;
            }
            var p = s.Players[to];
            s.Carrier = to;
            s.PuckTeam = p.Team;
            s.PassFrom = -1;
            s.PuckPos = CarrySpot(p);
            s.PuckVel = p.Vel;
        }

        // ------------------------------------------------------------------ card mechanics

        /// <summary>Puck Gun: fire a shot from in front of the player.</summary>
        private void FireGun(GameState s, int i)
        {
            var p = s.Players[i];
            // a bot (or a person's body the bot is running) waits longer between shots
            p.GunCooldown = T.GunCooldown + (DriverOf(s, i) < 0 ? T.GunBotExtra : Fix.Zero); // (a bot body a person steers is theirs)
            var start = p.Pos + p.Facing * (RadiusOf(p) + T.ShotRadius + Fix.Ratio(1, 20));
            if (!PuckFits(p.Pos, start)) start = p.Pos; // against a wall: it starts from the middle and hits the wall at once
            var shots = new Shot[s.Shots.Length + 1];
            Array.Copy(s.Shots, shots, s.Shots.Length);
            shots[shots.Length - 1] = new Shot { Pos = start, Vel = p.Facing * T.GunSpeed + p.Vel * Fix.Half, Owner = i, Life = T.GunLife };
            s.Shots = shots;
        }

        // ------------------------------------------------------------------ Slot Machine

        /// <summary>Slot Machine: pull. What it lands on is settled now (by the match's random numbers): each prize 1 in SlotOdds.</summary>
        private void SpinSlots(GameState s, PlayerState p)
        {
            var odds = Math.Max(4, T.SlotOdds);
            var roll = (int)(s.NextRandom() % (uint)odds);
            p.SlotWin = roll < 4 ? roll + 1 : 0;
            // the three symbols, all prizes (1-4): a win shows three of its prize; a loss never three alike
            int a, b, c;
            if (p.SlotWin > 0) a = b = c = p.SlotWin;
            else
            {
                a = 1 + (int)(s.NextRandom() % 4u);
                b = 1 + (int)(s.NextRandom() % 4u);
                c = 1 + (int)(s.NextRandom() % 4u);
                if (a == b && b == c) c = c % 4 + 1;
            }
            p.SlotReels = a | (b << 4) | (c << 8);
            p.SlotSpin = T.SlotSpinTime;
            p.SlotSpins++;
        }

        /// <summary>
        /// RAGE: player <paramref name="i"/> was checked by opponent <paramref name="by"/>. With the card (and not raging or
        /// cooling down) the meter fills by the checker's heft over theirs (one for an even check); once it reaches this
        /// rage's random need (3-5), they rage.
        /// </summary>
        /// <summary>RAGE: how heavy a player counts as (weight times Knockback Given, as Heavyweight's "Weight +80%").</summary>
        public static Fix Heft(PlayerState p) { return WeightOf(p) * Fix.Clamp(p.Stats.KnockbackGiven, Fix.Ratio(1, 20), Fix.FromInt(10)); }

        /// <summary>RAGE: how full the meter has to get this time (the rolled need, made easier by Tuning.RageEase).</summary>
        public Fix RageFull(PlayerState p) { return Fix.FromInt(p.RageNeed) * T.RageEase; }

        private void Enrage(GameState s, int i, int by, Fix part = default(Fix))
        {
            if (part.Raw == 0) part = Fix.One;
            if (i < 0 || i >= s.Players.Length) return;
            var p = s.Players[i];
            if (p.Stats.Rage <= 0 || p.RageTime > Fix.Zero || p.RageCooldown > Fix.Zero) return;
            if (p.RageNeed <= 0) p.RageNeed = T.RageNeedMin + (int)(s.NextRandom() % (uint)System.Math.Max(1, T.RageNeedMax - T.RageNeedMin + 1));
            var fill = by >= 0 && by < s.Players.Length ? Heft(s.Players[by]) / Heft(p) : Fix.One;
            p.RageFill += Fix.Clamp(fill, T.RageFillMin, T.RageFillMax) * part;
            if (p.RageFill < RageFull(p)) return;
            p.RageFill = Fix.Zero;
            p.RageNeed = 0;
            p.RageTime = T.RageTime;
            var mine = PuckOf(s, i);
            In(s, mine);
            if (s.Carrier == i) KnockLoose(s, i, p.Facing, -1); // no hands for the puck while raging
            Out(s, mine);
            if (Cards == null) return;
            Cards.RageSize = T.RageSize; Cards.RageWeight = T.RageWeight; Cards.RageSpeed = T.RageSpeed;
            Cards.RageKnock = T.RageKnock; Cards.RageTaken = T.RageTaken;
            Cards.Recompute(s);
        }

        /// <summary>
        /// A raging check that knocked player <paramref name="i"/> the way <paramref name="n"/>: with a Featherweight card
        /// they're knocked out, every time (no roll, however hard or heavy), flying out of the rink where that line
        /// crosses the boards. Everyone else just bounces round the rink.
        /// </summary>
        private void Launch(GameState s, int i, FixVec2 n)
        {
            var p = s.Players[i];
            if (p.OutTime > Fix.Zero || n.SqrLength.Raw <= 0) return;
            if (!Featherweight(p)) return; // only the light ones fly out; everyone else bounces round the rink
            n = n.Normalized;
            // where the flight leaves the rink: the first point outside it along the line
            var at = p.Pos;
            var step = n * Fix.Half;
            for (var k = 0; k < 600 && Map.Inside(at); k++) at += step;
            KnockOut(s, i, at, n);
        }

        /// <summary>Smash: a check of <paramref name="strength"/> (0..3; 1 = a square hit) adds damage, and its flight counts for a knock-out.</summary>
        private void Smashed(PlayerState p, Fix strength)
        {
            p.Damage = Fix.Min(T.SmashMaxDamage, p.Damage + T.SmashHit * strength);
            p.SmashFlight = SmashFlightFor(p) + T.HitLagMax * T.SmashLagMax;
            p.SmashFrom = p.Pos;
            p.SmashFirst = true;
            p.SmashHits++;
        }

        /// <summary>Smash: how long a check's flight lasts at <paramref name="p"/>'s damage (1.5 s at 0 %, 9 s at 100 %).</summary>
        private Fix SmashFlightFor(PlayerState p) { return Fix.Min(T.SmashFlightMax, T.SmashFlightTime + T.SmashFlightPer100 * p.Damage / Fix.FromInt(100)); }

        /// <summary>Smash: how bouncy the boards are for <paramref name="p"/> in flight (the usual bounce at 0 %, nearly all of it at 100 %).</summary>
        private Fix SmashBounce(PlayerState p) { return T.WallBounce + (T.SmashBounceMax - T.WallBounce) * Fix.Clamp01(p.Damage / Fix.FromInt(100)); }

        /// <summary>Smash: how many times as hard checks knock <paramref name="p"/> (1 at 0 %, 3.5 at 50 %, 6 at 100 %).</summary>
        private Fix SmashKnock(PlayerState p) { return Fix.One + p.Damage / T.SmashKnockPer; }

        /// <summary>
        /// Smash: player <paramref name="i"/>, flying from a check, just bounced off the boards (velocity
        /// <paramref name="before"/> into it, <paramref name="after"/> back out). Brake just pressed: a tech (stopped dead).
        /// Otherwise, with enough damage and hitting them hard enough: out of the rink. So both count: the more damage,
        /// the faster they fly; the nearer the boards, the less they've slowed down on the way.
        /// </summary>
        private void SmashWall(GameState s, int i, FixVec2 before, FixVec2 after)
        {
            var p = s.Players[i];
            var change = after - before;
            if (change.SqrLength.Raw <= 0) return;
            var away = change.Normalized; // from the boards back into the rink
            var into = -FixVec2.Dot(before, away);
            if (into < Fix.FromInt(3)) return; // (a graze)
            var first = p.SmashFirst;
            p.SmashFirst = false;
            if (p.TechWindow > Fix.Zero)
            {
                p.Vel = FixVec2.Zero;
                p.TechWindow = Fix.Zero;
                p.TechLock = Fix.Zero;
                p.SmashFlight = Fix.Zero;
                p.Techs++;
                return;
            }
            // out only from the first boards they hit, close to where the check landed, with enough damage
            if (p.Damage < T.SmashMinDamage || into < T.SmashOutSpeed || !first) return;
            if ((p.Pos - p.SmashFrom).SqrLength > T.SmashOutReach * T.SmashOutReach) return;
            KnockOut(s, i, p.Pos - away * (RadiusOf(p) + Fix.One), -away);
            p.Damage = Fix.Zero;
            p.SmashFlight = Fix.Zero;
        }

        /// <summary>Holds at least one Featherweight card (light enough to be launched out of the rink).</summary>
        private bool Featherweight(PlayerState p)
        {
            var light = Cards != null ? Cards.ById("ultrapuck.featherweight") : null;
            if (light == null) return false;
            foreach (var c in p.Cards) if (c == light.Index) return true;
            return false;
        }

        /// <summary>Player <paramref name="i"/> is out of the rink at <paramref name="at"/>, going <paramref name="dir"/>: off the ice until they respawn.</summary>
        public void KnockOut(GameState s, int i, FixVec2 at, FixVec2 dir)
        {
            Use(s);
            var p = s.Players[i];
            if (p.OutTime > Fix.Zero) return;
            var mine = PuckOf(s, i);
            In(s, mine);
            if (s.Carrier == i) KnockLoose(s, i, dir, -1);
            Out(s, mine);
            DropPucks(s, i, true, FixVec2.Zero, false);
            DropMate(s, i);
            p.HeldBy = -1; p.HeldTime = Fix.Zero;
            foreach (var q in s.Players) if (q.HeldBy == i) { q.HeldBy = -1; q.HeldTime = Fix.Zero; }
            for (var k = 0; k < s.Rocks.Length; k++) if (s.Rocks[k].Carrier == i) s.Rocks[k].Carrier = -1;
            p.OutTime = SmashOn(s) ? T.SmashRespawn : T.RespawnTime;
            p.Damage = Fix.Zero; // (Smash: back at 0 %)
            p.Flung = Fix.Zero; p.FlungTeam = -1;
            p.OutFrom = p.Pos;
            p.OutAt = at;
            p.OutDir = dir.SqrLength.Raw > 0 ? dir.Normalized : FixVec2.Right;
            p.Launches++;
            // parked far off the ice (nothing reaches them there)
            p.Pos = at + p.OutDir * Fix.FromInt(1000);
            p.Vel = FixVec2.Zero;
            p.DashTime = Fix.Zero; p.DashCoast = Fix.Zero; p.Charge = Fix.Zero; p.ShockHold = Fix.Zero;
            p.Shoved = Fix.Zero; p.ShovedBy = -1; p.TossTime = Fix.Zero; p.ThrustTime = Fix.Zero;
        }

        /// <summary>
        /// BLACK HOLE goal: anyone it has pulled in to its middle is gone (out until the face-off, or a respawn in free
        /// play), with no flight out of the rink.
        /// </summary>
        private void Swallow(GameState s, Fix dt)
        {
            s.HoleTime -= dt;
            if (s.HoleTime <= Fix.Zero) { s.HoleTime = Fix.Zero; return; }
            for (var i = 0; i < s.Players.Length; i++)
            {
                var p = s.Players[i];
                if (p.OutTime > Fix.Zero) continue;
                var reach = T.HoleReach + RadiusOf(p);
                if ((p.Pos - s.HoleAt).SqrLength > reach * reach)
                {
                    // still open: it keeps sucking everyone nearby in (harder the closer they are)
                    var d = s.HoleAt - p.Pos;
                    var dist = d.Length;
                    var range = T.GoalBlastRange + RadiusOf(p);
                    if (dist.Raw > 0 && dist < range) p.Vel += d / dist * (T.HolePull * dt * (Fix.One - Fix.Half * dist / range));
                    continue;
                }
                var toward = s.HoleAt - p.Pos;
                KnockOut(s, i, s.HoleAt, toward.SqrLength.Raw > 0 ? toward.Normalized : p.Facing);
                p.Launches--; // (not a launch: no blast at the boards)
                p.Swallowed = true;
                p.OutFrom = s.HoleAt;
                p.OutTime = Fix.Max(s.PhaseTime, Fix.Half); // (free play: back as play goes on; a match keeps them out until the face-off)
            }
        }

        /// <summary>Back from a knock-out: at their own spot of their team's face-off group, in a pillar of light.</summary>
        private void Respawn(GameState s, int i)
        {
            var p = s.Players[i];
            var slot = 0;
            for (var j = 0; j < i; j++) if (s.Players[j].Team == p.Team) slot++;
            var sp = FaceOffSpot(p.Team, slot);
            p.Pos = sp.Pos;
            p.Facing = sp.Facing;
            p.Vel = FixVec2.Zero;
            p.OutTime = Fix.Zero;
            p.Swallowed = false;
            p.RespawnTime = T.RespawnShow;
            p.Respawns++;
            p.DashCharge = MaxDashes(p);
            p.NoPickup = Fix.Zero;
        }

        /// <summary>
        /// Knocked flying by the other team (a check, a Puck Gun shot, a shockwave, a check turned back by Counter): for up
        /// to Tuning.FlungTime after <paramref name="lag"/>, until they slow to skating speed, they can't touch the puck and
        /// bounce off <paramref name="team"/>'s players, who don't move. Only with Knocked flying on (Tuning.KnockedFlying),
        /// or for a <paramref name="raging"/> check.
        /// </summary>
        private void Fling(PlayerState p, int team, Fix lag, bool raging = false)
        {
            if (team < 0 || team == p.Team || !(raging || T.KnockedFlying)) return;
            p.Flung = T.FlungTime + lag;
            p.FlungTeam = team;
        }

        /// <summary>A flight from the other team's knockback ends after Tuning.FlungTime, or once they've slowed to skating speed.</summary>
        private void FlungFlight(PlayerState p, Fix dt)
        {
            if (p.Flung <= Fix.Zero) return;
            p.Flung -= dt;
            if (p.HitLag <= Fix.Zero && p.Vel.SqrLength < T.TossEndSpeed * T.TossEndSpeed) p.Flung = Fix.Zero;
            if (p.Flung > Fix.Zero) return;
            p.Flung = Fix.Zero;
            p.FlungTeam = -1;
        }

        /// <summary>RAGE: the rage running out (then the cooldown starts), and the cooldown running out.</summary>
        private void RageTimers(GameState s, PlayerState p, Fix dt)
        {
            if (p.RageTime > Fix.Zero)
            {
                p.RageTime -= dt;
                if (p.RageTime > Fix.Zero) return;
                p.RageTime = Fix.Zero;
                p.RageCooldown = T.RageCooldown;
                if (Cards != null) Cards.Recompute(s);
                return;
            }
            p.RageCooldown = Fix.Max(Fix.Zero, p.RageCooldown - dt);
        }

        /// <summary>Slot Machine: the spin landing (a prize starts), a prize running out, the wait after a loss.</summary>
        private void SlotTimers(GameState s, PlayerState p, Fix dt)
        {
            p.SlotWait = Fix.Max(Fix.Zero, p.SlotWait - dt);
            if (p.SlotPrizeTime > Fix.Zero)
            {
                p.SlotPrizeTime -= dt;
                if (p.SlotPrizeTime <= Fix.Zero)
                {
                    p.SlotPrizeTime = Fix.Zero;
                    var body = p.SlotPrize == CardLibrary.SlotGiant || p.SlotPrize == CardLibrary.SlotStrong;
                    p.SlotPrize = 0;
                    if (body && Cards != null) Cards.Recompute(s);
                }
            }
            if (p.SlotSpin <= Fix.Zero) return;
            p.SlotSpin -= dt;
            if (p.SlotSpin > Fix.Zero) return;
            p.SlotSpin = Fix.Zero;
            if (p.SlotWin == 0) { p.SlotWait = T.SlotWait; return; }
            p.SlotPrize = p.SlotWin;
            switch (p.SlotWin)
            {
                case CardLibrary.SlotSpeed: p.SlotPrizeTime = T.SlotSpeedTime; break;
                case CardLibrary.SlotGiant: p.SlotPrizeTime = T.SlotGiantTime; break;
                case CardLibrary.SlotInvisible: p.SlotPrizeTime = T.SlotInvisibleTime; p.InvisibleTime = Fix.Max(p.InvisibleTime, T.SlotInvisibleTime); break;
                default: p.SlotPrizeTime = T.SlotStrongTime; break;
            }
            if ((p.SlotWin == CardLibrary.SlotGiant || p.SlotWin == CardLibrary.SlotStrong) && Cards != null)
            {
                Cards.GiantBy = T.SlotGiant;
                Cards.StrongCards = T.SlotStrongCards;
                Cards.Recompute(s);
            }
        }

        // ------------------------------------------------------------------ Portal Gun

        /// <summary>Portal Gun: a shot from the player's middle, the way they face, in the colour that's next (it only
        /// moves on to the other colour once this one sticks, see <see cref="PlacePortal"/>).</summary>
        private void FirePortal(GameState s, int i)
        {
            var p = s.Players[i];
            p.PortalCooldown = T.PortalCooldown;
            var shots = new Shot[s.PortalShots.Length + 1];
            Array.Copy(s.PortalShots, shots, s.PortalShots.Length);
            shots[shots.Length - 1] = new Shot { Pos = p.Pos, Vel = p.Facing * T.PortalShotSpeed, Owner = i, Life = T.PortalShotLife, Kind = p.PortalNext & 1 };
            s.PortalShots = shots;
        }

        /// <summary>
        /// Portal shots fly straight through players, the puck, spinning walls and everything else, until they reach a wall: a portal
        /// goes up there. One that flies into a net (or off the ice) fizzles.
        /// </summary>
        private void MovePortalShots(GameState s, Fix sub)
        {
            var keep = new System.Collections.Generic.List<Shot>(s.PortalShots.Length);
            foreach (var sh0 in s.PortalShots)
            {
                var sh = sh0;
                var from = sh.Pos;
                var to = sh.Pos + sh.Vel * sub;
                sh.Life -= sub;
                var gone = sh.Life <= Fix.Zero;
                if (!gone)
                {
                    // the wall first (the back of a net from outside is a wall like any other); a shot that's got into a
                    // net's box (through its mouth) fizzles
                    var hit = FirstWallHit(from, to, false); // (straight through spinning walls)
                    var at = hit < Fix.One ? from + (to - from) * hit : to;
                    foreach (var g in Map.Goals) if (g.Contains(from) || g.Contains(at)) gone = true;
                    if (!gone && hit < Fix.One) { PlacePortal(s, sh, at, from); gone = true; }
                    else if (!Map.Inside(to)) gone = true;
                }
                sh.Pos = to;
                if (!gone) keep.Add(sh);
            }
            s.PortalShots = keep.ToArray();
        }

        /// <summary>
        /// A portal shot reached the wall at <paramref name="hit"/> (coming from <paramref name="from"/>): the portal is centred
        /// there on the wall line, slid along so all of it is on the wall (a wall too short for one: no portal). It replaces
        /// the shooter's portal of the same colour.
        /// </summary>
        private void PlacePortal(GameState s, Shot sh, FixVec2 hit, FixVec2 from)
        {
            // the wall line it hit, and how far along it
            int bw = -1;
            var bu = Fix.Zero;
            var bd = Fix.Zero;
            var bdir = FixVec2.Right;
            var bc = hit;
            Fix bsegAt = Fix.Zero, bsegLen = Fix.Zero;
            for (var w = 0; w < Map.WallLines.Count; w++)
            {
                var pts = Map.WallLines[w];
                var n = Map.WallClosed[w] ? pts.Length : pts.Length - 1;
                var along = Fix.Zero;
                for (var k = 0; k < n; k++)
                {
                    var a = pts[k];
                    var e = pts[(k + 1) % pts.Length] - a;
                    var len = e.Length;
                    if (len.Raw == 0) continue;
                    var t = Fix.Clamp(FixVec2.Dot(hit - a, e) / (len * len), Fix.Zero, Fix.One);
                    var c = a + e * t;
                    var d = (hit - c).SqrLength;
                    if (bw < 0 || d < bd) { bw = w; bd = d; bu = along + len * t; bdir = e / len; bc = c; bsegAt = along; bsegLen = len; }
                    along += len;
                }
            }
            if (bw < 0) return;
            var total = Map.LineLength(bw);
            var half = T.PortalLength * Fix.Half;
            if (total < T.PortalLength) return; // too short for a portal
            var nearNet = NetNear(bc);
            if (nearNet != null)
            {
                // on a net: only the outside of its back wall, all of the portal on it (never its sides or posts)
                var front = NetFront(nearNet);
                var box = new FixVec2((nearNet.Min.X + nearNet.Max.X) / 2, (nearNet.Min.Y + nearNet.Max.Y) / 2);
                if (Fix.Abs(FixVec2.Dot(bdir, front)) > Fix.Ratio(3, 10)) return;          // a side, not the back
                if (FixVec2.Dot(bc - box, front) >= Fix.Zero) return;                      // (in front of the net)
                if (FixVec2.Dot(from - bc, front) >= Fix.Zero) return;                     // from inside the net
                // clear of the rounded posts at its ends (a hit near one shifts it along, so it never bends round a post)
                if (bsegLen < T.PortalLength + WallHalf * 2 - Fix.Ratio(1, 10)) return;
                bu = ClampAlong(bu, bsegAt + half + WallHalf, bsegAt + bsegLen - half - WallHalf);
            }
            else
            {
                if (!Map.WallClosed[bw])
                {
                    if (total < T.PortalLength + WallHalf * 2 - Fix.Ratio(1, 10)) return;
                    // a short wall (a deflector beside a net, a stub): right in its middle; a longer one: where it hit,
                    // clear of the rounded ends
                    if (total < T.PortalLength * 2) bu = total / 2;
                    else bu = ClampAlong(bu, half + WallHalf, total - half - WallHalf);
                }
                else if (IsIsland(bw))
                {
                    // a pillar or island standing on the ice: only on one straight side with room for all of it (never
                    // bent round its corners, so never on a small round post)
                    if (bsegLen < T.PortalLength + WallHalf * 2 - Fix.Ratio(1, 10)) return;
                    bu = ClampAlong(bu, bsegAt + half + WallHalf, bsegAt + bsegLen - half - WallHalf);
                }
                else if (bsegLen >= T.PortalLength)
                {
                    // the boards, a straight stretch with room for all of it: a short one (Two bowls' neck, a stretch
                    // between two bends) right in its middle; a long one where it hit, slid along so none of it bends
                    // round the corner at either end
                    if (bsegLen < T.PortalLength * 4) bu = bsegAt + bsegLen / 2;
                    else bu = ClampAlong(bu, bsegAt + half + WallHalf, bsegAt + bsegLen - half - WallHalf);
                }
                else if (!FlatEnough(bw, bu))
                {
                    // a curve (pieces shorter than a portal): only where it bends little across the portal's length.
                    // Too sharp here: slid along to the nearest place that isn't, or no portal
                    var found = false;
                    for (var k = 1; k <= 60 && !found; k++)
                    {
                        var d = Fix.Ratio(k, 10);
                        if (FlatEnough(bw, bu + d)) { bu += d; found = true; }
                        else if (FlatEnough(bw, bu - d)) { bu -= d; found = true; }
                    }
                    if (!found) return;
                }
                // never round a corner onto a net
                for (var k = 0; k <= 12; k++)
                {
                    FixVec2 along;
                    if (NetNear(Map.PointAlong(bw, bu - half + T.PortalLength * k / 12, out along)) != null) return;
                }
            }
            // which side of the line it came from: the portal faces that way (the same side all along the line)
            var side = FixVec2.Dot(from - bc, new FixVec2(-bdir.Y, bdir.X)) >= Fix.Zero ? Fix.One : -Fix.One;
            FixVec2 dir;
            var centre = Map.PointAlong(bw, bu, out dir);
            var normal = new FixVec2(-dir.Y, dir.X) * side;
            // on (or overlapping) the other team's portal: it's gone, and this one goes up in its place
            var team = sh.Owner >= 0 && sh.Owner < s.Players.Length ? s.Players[sh.Owner].Team : -1;
            for (var k = 0; k < s.Portals.Length; k++)
            {
                var po = s.Portals[k];
                var theirs = po.Owner >= 0 && po.Owner < s.Players.Length ? s.Players[po.Owner].Team : -2;
                if (theirs == team || (po.Pos - centre).SqrLength >= T.PortalLength * T.PortalLength || FixVec2.Dot(po.Normal, normal) <= Fix.Zero) continue;
                centre = po.Pos; normal = po.Normal; bw = po.Wall; bu = po.At;
                var left = new System.Collections.Generic.List<Portal>(s.Portals);
                left.RemoveAt(k);
                s.Portals = left.ToArray();
                break;
            }
            // not on top of the shooter's other portal
            foreach (var po in s.Portals)
                if (po.Owner == sh.Owner && po.Colour != sh.Kind && (po.Pos - centre).SqrLength < T.PortalLength * T.PortalLength
                    && FixVec2.Dot(po.Normal, normal) > Fix.Zero) return;
            // a team never has more than its two up: this one, and the shooter's other colour. Any teammate's go
            // (a Portal Gun that changed hands leaves no strays)
            var list = new System.Collections.Generic.List<Portal>(s.Portals.Length + 1);
            foreach (var po in s.Portals)
            {
                var mine = po.Owner == sh.Owner;
                var mate = !mine && po.Owner >= 0 && po.Owner < s.Players.Length && s.Players[po.Owner].Team == team;
                if (mate || (mine && po.Colour == sh.Kind)) continue;
                list.Add(po);
            }
            list.Add(new Portal { Pos = centre, Normal = normal, Owner = sh.Owner, Colour = sh.Kind, Wall = bw, At = bu, Id = ++s.PortalsMade });
            s.Portals = list.ToArray();
            // it stuck: the gun moves on to the other colour (a shot that doesn't stick leaves it on this one)
            if (sh.Owner >= 0 && sh.Owner < s.Players.Length) s.Players[sh.Owner].PortalNext = 1 - (sh.Kind & 1);
        }

        /// <summary>
        /// The most a portal may bend round a curved wall, end to end: about 30 degrees (the cosine). More and things
        /// going in and out of it at the ends could catch on the wall either side.
        /// </summary>
        private static readonly Fix PortalMaxBendCos = Fix.Ratio(866, 1000);

        /// <summary>Does wall line <paramref name="w"/> bend no more than <see cref="PortalMaxBendCos"/> across a portal centred <paramref name="u"/> along it?</summary>
        private bool FlatEnough(int w, Fix u)
        {
            const int n = 8;
            var dirs = new FixVec2[n + 1];
            var half = T.PortalLength * Fix.Half;
            for (var k = 0; k <= n; k++) Map.PointAlong(w, u - half + T.PortalLength * k / n, out dirs[k]);
            for (var a = 0; a <= n; a++)
                for (var b = a + 1; b <= n; b++)
                    if (FixVec2.Dot(dirs[a], dirs[b]) < PortalMaxBendCos) return false;
            return true;
        }

        /// <summary>Is wall line <paramref name="w"/> a pillar or island on the ice (a closed wall after the outline)?</summary>
        private bool IsIsland(int w)
        {
            if (!Map.WallClosed[w]) return false;
            for (var k = 0; k < w; k++) if (Map.WallClosed[k]) return true;
            return false;
        }

        /// <summary>
        /// The safety net for things in a portal (where some wall doesn't count): moving from <paramref name="from"/> to
        /// <paramref name="to"/> took it off the ice, or into a net it wasn't in.
        /// </summary>
        private bool Escaped(FixVec2 from, FixVec2 to)
        {
            if (!Map.Inside(to)) return true;
            foreach (var g in Map.Goals) if (g.Contains(to) && !g.Contains(from)) return true;
            return false;
        }

        /// <summary>The same player's other portal (the other colour), or -1 if it isn't up.</summary>
        private static int Partner(GameState s, int a)
        {
            for (var k = 0; k < s.Portals.Length; k++)
                if (k != a && s.Portals[k].Owner == s.Portals[a].Owner && s.Portals[k].Colour != s.Portals[a].Colour) return k;
            return -1;
        }

        /// <summary>
        /// Going through a portal, a bit at a time: something (a circle of radius <paramref name="r"/>) touching a portal's
        /// face while moving into it sinks into the wall there (the wall lets it in), and the part that's in comes out of the
        /// other portal (the drawing side shows both halves). Once its middle passes the face it's moved across: the same
        /// distance out of the other portal, the same speed at the same angle (turned the way the portals are turned), never
        /// slower than PortalExitSpeed. <paramref name="via"/> is the Id of the portal it's in (0 = none); it's kept
        /// until it's clear of the wall again. Returns the index of the portal it's in (walls there don't stop it), or -1.
        /// </summary>
        private int PortalPass(GameState s, ref FixVec2 pos, ref FixVec2 vel, Fix r, ref int via, out bool jumped)
        {
            FixVec2 nIn, nOut;
            return PortalPass(s, ref pos, ref vel, r, ref via, out jumped, out nIn, out nOut);
        }

        /// <summary>Turn <paramref name="v"/> the way going in at a portal facing <paramref name="nIn"/> and out of one facing <paramref name="nOut"/> turns things.</summary>
        private static FixVec2 PortalTurn(FixVec2 v, FixVec2 nIn, FixVec2 nOut)
        {
            var tIn = new FixVec2(-nIn.Y, nIn.X);
            var tOut = new FixVec2(-nOut.Y, nOut.X);
            return -nOut * FixVec2.Dot(v, nIn) - tOut * FixVec2.Dot(v, tIn);
        }

        private int PortalPass(GameState s, ref FixVec2 pos, ref FixVec2 vel, Fix r, ref int via, out bool jumped, out FixVec2 nIn, out FixVec2 nOut)
        {
            jumped = false;
            nIn = FixVec2.Zero; nOut = FixVec2.Zero;
            if (s.Portals.Length < 2) { via = 0; return -1; }
            var half = T.PortalLength * Fix.Half;
            var a = -1;
            if (via != 0) for (var k = 0; k < s.Portals.Length; k++) if (s.Portals[k].Id == via) { a = k; break; }
            if (a < 0 || Partner(s, a) < 0)
            {
                // not in one yet: touching a portal's face, within its length, and moving into it?
                via = 0; a = -1;
                // the bit of wall it's touching (measured from the wall itself, so the ends of a portal on a curve count)
                var reach = r + WallHalf + Fix.Ratio(1, 10);
                var touching = false;
                var best = Fix.Zero;
                var c = pos;
                foreach (var seg in Map.Segments)
                {
                    if (seg.FarFrom(pos, reach)) continue;
                    var q = Closest(seg, pos);
                    var dd = (pos - q).SqrLength;
                    if (dd >= reach * reach) continue;
                    if (!touching || dd < best) { touching = true; best = dd; c = q; }
                }
                if (!touching) return -1;
                for (var k = 0; k < s.Portals.Length && a < 0; k++)
                {
                    var P0 = s.Portals[k];
                    if (Partner(s, k) < 0) continue;
                    if ((c - P0.Pos).SqrLength > half * half) continue;                         // not this portal's stretch
                    if (FixVec2.Dot(pos - c, P0.Normal) <= Fix.Zero) continue;                  // the far side of that wall
                    if (FixVec2.Dot(vel, P0.Normal) >= Fix.Zero) continue;                      // not moving into it
                    a = k; via = P0.Id;
                }
                if (a < 0) return -1;
            }
            var b = Partner(s, a);
            var P = s.Portals[a];
            var Q = s.Portals[b];
            var fP = P.Pos + P.Normal * WallHalf;
            var fQ = Q.Pos + Q.Normal * WallHalf;
            var tP = new FixVec2(-P.Normal.Y, P.Normal.X);
            var tQ = new FixVec2(-Q.Normal.Y, Q.Normal.X);
            var depth = FixVec2.Dot(pos - fP, P.Normal);
            var across = FixVec2.Dot(pos - fP, tP);
            // clear of it (back out on its own side, or off past its end): an ordinary wall again
            if (depth > r + Fix.Ratio(3, 10) || Fix.Abs(across) > half + r) { via = 0; return -1; }
            if (depth >= Fix.Zero) return a;
            // its middle is through: over to the other portal, as far out of it as it was in, at the same place along
            // it (measured along that wall, so it follows a curve, and never past the portal's end)
            var vn = FixVec2.Dot(vel, P.Normal);
            var vt = FixVec2.Dot(vel, tP);
            across = Fix.Clamp(across, -half, half);
            FixVec2 dirQ;
            Map.PointAlong(Q.Wall, Q.At, out dirQ);
            var sgn = FixVec2.Dot(dirQ, tQ) >= Fix.Zero ? Fix.One : -Fix.One;
            FixVec2 dirAt;
            var onWall = Map.PointAlong(Q.Wall, Q.At - across * sgn, out dirAt);
            var nAt = new FixVec2(-dirAt.Y, dirAt.X);
            if (FixVec2.Dot(nAt, Q.Normal) < Fix.Zero) nAt = -nAt;
            pos = onWall + nAt * (WallHalf - depth);
            vel = Q.Normal * Fix.Max(-vn, T.PortalExitSpeed) - tQ * vt;
            via = Q.Id;
            P.Uses++; Q.Uses++;
            s.Portals[a] = P; s.Portals[b] = Q;
            jumped = true;
            nIn = P.Normal; nOut = Q.Normal;
            return b;
        }

        /// <summary>Shots fly straight; the first player they touch (not the shooter) is knocked back like a check (lighter players further) and drops the puck; walls and pylons stop them.</summary>
        private void MoveShots(GameState s, Fix sub)
        {
            if (s.Shots.Length == 0) return;
            var keep = new System.Collections.Generic.List<Shot>(s.Shots.Length);
            foreach (var sh0 in s.Shots)
            {
                var sh = sh0;
                var from = sh.Pos;
                sh.Pos += sh.Vel * sub;
                var gone = FirstWallHit(from, sh.Pos) < Fix.One || !Map.Inside(sh.Pos);
                var sr = T.ShotRadius + WallHalf;
                if (!gone && TouchesWall(sh.Pos, sr)) gone = true;
                foreach (var py in s.Pylons)
                {
                    var r = py.Radius + T.ShotRadius;
                    if (!gone && (sh.Pos - py.Pos).SqrLength < r * r) gone = true;
                }
                // the puck (each of them, More Pucks): a loose one gets knocked along; a carried one is knocked loose
                var pr = T.PuckRadius + T.ShotRadius;
                for (var pk = -1; pk < s.ExtraPucks.Length && !gone; pk++)
                {
                    In(s, pk);
                    var turned = false;
                    if (s.Carrier >= 0 && Countering(s, s.Players[s.Carrier], sh.Owner) && (sh.Pos - s.PuckPos).SqrLength < pr * pr)
                    {
                        // Counter: a Puck Gun shot at the puck you carry turns round too (you keep it)
                        var q = s.Players[s.Carrier];
                        var shooter = sh.Owner;
                        var back = s.Players[sh.Owner].Pos - q.Pos;
                        sh.Vel = (back.SqrLength.Raw > 0 ? back.Normalized : -sh.Vel.Normalized) * sh.Vel.Length;
                        sh.Owner = s.Carrier;
                        Countered(s, q, shooter);
                        turned = true;
                    }
                    else if (s.Carrier >= 0 && LoyalTo(s, sh.Owner, s.Carrier) && (sh.Pos - s.PuckPos).SqrLength < pr * pr)
                        gone = true; // Loyal: a teammate's puck stays put
                    else if ((s.Carrier < 0 || s.Carrier != sh.Owner) && (s.Phase != Phase.Scored || _extraIn > 0) && (sh.Pos - s.PuckPos).SqrLength < pr * pr)
                    {
                        var dir = sh.Vel.Normalized;
                        if (s.Carrier >= 0) KnockLoose(s, s.Carrier, dir, -1);
                        s.PuckVel += dir * T.GunPuckPush;
                        s.PassFrom = -1;
                        Touched(s, sh.Owner);
                        gone = true;
                    }
                    Out(s, pk);
                    if (turned) break;
                }
                if (!gone)
                    for (var j = 0; j < s.Players.Length; j++)
                    {
                        if (j == sh.Owner) continue;
                        var q = s.Players[j];
                        var r = RadiusOf(q) + T.ShotRadius;
                        if ((sh.Pos - q.Pos).SqrLength >= r * r) continue;
                        // Counter: the shot turns round, back at whoever fired it, and it's now theirs to dodge
                        if (Countering(s, q, sh.Owner))
                        {
                            var shooter = sh.Owner;
                            var back = s.Players[sh.Owner].Pos - q.Pos;
                            sh.Vel = (back.SqrLength.Raw > 0 ? back.Normalized : -sh.Vel.Normalized) * sh.Vel.Length;
                            sh.Owner = j;
                            Countered(s, q, shooter);
                            break;
                        }
                        // a shootable check: no daze, a knockback that scales with how heavy they are (and Knockback Taken)
                        if (sh.Owner >= 0 && sh.Owner < s.Players.Length && s.Players[sh.Owner].Team != q.Team) s.Players[Credit(s, sh.Owner)].Bumps++;
                        var light = Fix.One / WeightOf(q) * Fix.Clamp(q.Stats.KnockbackTaken, Fix.Ratio(1, 20), Fix.FromInt(10));
                        q.HitLag = Fix.Max(q.HitLag, T.HitLagMax * Fix.Ratio(3, 5));
                        var critG = Crit(s, sh.Owner, q); // (Crit Glasses)
                        q.Vel += sh.Vel.Normalized * (T.DashKnockback * light * critG);
                        Hit(q, (sh.Pos - q.Pos).Normalized, critG > Fix.One ? Fix.One : Fix.Ratio(3, 5));
                        if (sh.Owner >= 0 && sh.Owner < s.Players.Length) Fling(q, s.Players[sh.Owner].Team, q.HitLag);
                        q.HeldBy = -1; q.HeldTime = Fix.Zero;
                        DropMate(s, j);
                        var theirs = PuckOf(s, j);
                        In(s, theirs);
                        if (s.Carrier == j && !LoyalTo(s, sh.Owner, j)) // (Loyal: a teammate keeps it)
                        {
                            s.Carrier = -1;
                            s.PassFrom = -1;
                            s.PuckVel = q.Vel;
                            q.NoPickup = T.StolenPickupDelay;
                            q.Charge = Fix.Zero;
                        }
                        Out(s, theirs);
                        // RAGE: the other team's Puck Gun fills a little (Tuning.RageGunPart of a check)
                        if (sh.Owner >= 0 && sh.Owner < s.Players.Length && s.Players[sh.Owner].Team != q.Team && q.OutTime <= Fix.Zero) Enrage(s, j, sh.Owner, T.RageGunPart);
                        gone = true;
                        break;
                    }
                if (!gone) keep.Add(sh);
            }
            s.Shots = keep.ToArray();
        }

        /// <summary>Pylon goalies are solid: push a circle out of any it overlaps and bounce it off.</summary>
        /// <summary>Pylon goalies slide when pushed, slow down quickly, and stop at the boards.</summary>
        private void MovePylons(GameState s, Fix sub)
        {
            for (var k = 0; k < s.Pylons.Length; k++)
            {
                var py = s.Pylons[k];
                if (py.Vel.SqrLength.Raw == 0) continue;
                py.Pos += py.Vel * sub;
                py.Vel -= py.Vel * Fix.Min(Fix.One, T.PylonDrag * sub);
                if (py.Vel.SqrLength < Fix.Ratio(1, 400)) py.Vel = FixVec2.Zero;
                CollideWalls(ref py.Pos, ref py.Vel, py.Radius, T.WallBounce);
                KeepPylonOut(ref py);
                s.Pylons[k] = py;
            }
        }

        /// <summary>A player and a pylon goalie push each other apart: the pylon is heavier, but it moves.</summary>
        private void PushPylons(GameState s, PlayerState p)
        {
            var r = RadiusOf(p);
            for (var k = 0; k < s.Pylons.Length; k++)
            {
                var py = s.Pylons[k];
                var d = p.Pos - py.Pos;
                var min = r + py.Radius;
                if (d.SqrLength >= min * min) continue;
                var dist = d.Length;
                var n = dist.Raw > 0 ? d / dist : FixVec2.Right;
                // a bigger pylon is heavier too
                Fix wp = WeightOf(p), wy = T.PylonWeight * py.Radius / T.PylonRadius, sum = wp + wy;
                var overlap = min - dist;
                p.Pos += n * (overlap * wy / sum);
                py.Pos -= n * (overlap * wp / sum);
                var rv = FixVec2.Dot(p.Vel - py.Vel, n);
                if (rv < Fix.Zero)
                {
                    var impulse = -(Fix.One + T.WallBounce) * rv * wp * wy / sum;
                    p.Vel += n * (impulse / wp);
                    py.Vel -= n * (impulse / wy);
                }
                var v = py.Vel;
                CollideWalls(ref py.Pos, ref v, py.Radius, T.WallBounce);
                py.Vel = v;
                KeepPylonOut(ref py);
                s.Pylons[k] = py;
            }
        }

        private void CollidePylons(GameState s, ref FixVec2 pos, ref FixVec2 vel, Fix r, Fix bounce)
        {
            foreach (var py in s.Pylons)
            {
                var d = pos - py.Pos;
                var min = r + py.Radius;
                if (d.SqrLength >= min * min) continue;
                var dist = d.Length;
                var n = dist.Raw > 0 ? d / dist : FixVec2.Right;
                pos = py.Pos + n * min;
                var vn = FixVec2.Dot(vel, n);
                if (vn < Fix.Zero) vel -= n * (vn * (Fix.One + bounce));
            }
        }

        /// <summary>
        /// Swap (utility): throw a rock ahead like a quick shot, or swap places with your rock and trade momentum with it.
        /// People wait <see cref="Tuning.SwapCooldown"/> between uses (no turbo / spam); bots wait <see cref="Tuning.SwapBotCooldown"/>.
        /// </summary>
        private void UseSwap(GameState s, int i)
        {
            var a = s.Players[i];
            if (a.Stats.Swap <= 0) return;
            if (s.Carrier == i) return; // holding the puck: no throw or teleport
            // the bot playing them (a bot, or a person's own player while they steer a bot teammate) waits between uses
            var botRun = DriverOf(s, i) < 0; // (a bot body a person steers is theirs: no wait)
            // a person taking over a bot-run body keeps at most their own short wait, not the bot's
            if (!botRun && a.SwapCooldown > T.SwapCooldown) a.SwapCooldown = T.SwapCooldown;
            if (a.SwapCooldown > Fix.Zero) return;
            for (var k = 0; k < s.Rocks.Length; k++)
            {
                if (s.Rocks[k].Owner != i) continue;
                // someone is holding it: no swapping to it
                if (s.Rocks[k].Carrier >= 0) return;
                // swap places and momentum with the rock
                var rk = s.Rocks[k];
                var from = a.Pos;
                var to = rk.Pos;
                // you and the rock trade momentum: you take its, it takes yours
                var rVel = rk.Vel;
                a.Pos = to;
                rk.Vel = a.Vel;
                a.Vel = rVel;
                rk.Pos = from;
                rk.Carrier = -1;
                CollideWalls(ref a.Pos, ref a.Vel, RadiusOf(a), T.WallBounce);
                CollideWalls(ref rk.Pos, ref rk.Vel, RockR(rk), T.WallBounce);
                s.Rocks[k] = rk;
                a.Swaps++; // clap + particle burst (throw does not count)
                a.SwapFrom = from;
                a.SwapTo = to;
                a.SwapCooldown = botRun ? T.SwapBotCooldown : T.SwapCooldown;
                return;
            }
            // no rock yet: throw one out of the wedge like a quick shot
            var start = a.Pos + a.Facing * (RadiusOf(a) + T.RockRadius + Fix.Ratio(1, 20));
            var vel = a.Facing * T.RockSpeed + a.Vel * Fix.Half;
            var rocks = new Rock[s.Rocks.Length + 1];
            Array.Copy(s.Rocks, rocks, s.Rocks.Length);
            rocks[rocks.Length - 1] = new Rock { Pos = start, Vel = vel, Owner = i, Carrier = -1, Life = T.RockLife };
            s.Rocks = rocks;
            a.NoPickup = Fix.Max(a.NoPickup, T.ShotPickupDelay); // don't scoop your own throw back up
            a.SwapCooldown = botRun ? T.SwapBotCooldown : T.SwapCooldown;
        }

        /// <summary>Shoot a carried Swap rock the same way as the puck (quick or charged).</summary>
        private void ShootRock(GameState s, int i, int rockIndex, bool released)
        {
            if (rockIndex < 0 || rockIndex >= s.Rocks.Length) return;
            var p = s.Players[i];
            var rk = s.Rocks[rockIndex];
            if (rk.Carrier != i) return;
            var charged = p.Charge <= Fix.One
                ? T.ChargedShotMin + (T.ChargedShotMax - T.ChargedShotMin) * p.Charge
                : T.ChargedShotMax * p.Charge;
            var quick = QuickShotSpeed(p);
            var speed = (released ? charged : Fix.Max(quick, p.Charge > Fix.Zero ? charged : Fix.Zero)) * p.Stats.ShotPower;
            var reach = RadiusOf(p) + RockR(rk) + T.CarrySlack;
            if ((rk.Pos - p.Pos).SqrLength > reach * reach) rk.Pos = RockCarrySpot(p, RockR(rk));
            rk.Vel = p.Facing * speed + p.Vel * Fix.Half;
            rk.Carrier = -1;
            s.Rocks[rockIndex] = rk;
            p.ShotsFired++;
            p.ShotStrength = Fix.Clamp01(speed / T.ChargedShotMax);
            p.Charge = Fix.Zero;
            p.NoPickup = T.ShotPickupDelay;
        }

        private FixVec2 RockCarrySpot(PlayerState p, Fix rr)
        {
            var reach = RadiusOf(p) + rr + Fix.Ratio(1, 50);
            if (RockFits(p.Pos, p.Pos + p.Facing * reach, rr)) return p.Pos + p.Facing * reach;
            Fix lo = Fix.Zero, hi = reach;
            for (var k = 0; k < 12; k++)
            {
                var mid = (lo + hi) / 2;
                if (RockFits(p.Pos, p.Pos + p.Facing * mid, rr)) lo = mid; else hi = mid;
            }
            return p.Pos + p.Facing * lo;
        }

        private bool RockFits(FixVec2 from, FixVec2 at, Fix rr)
        {
            if (FirstWallHit(from, at) < Fix.One) return false;
            var r = rr + WallHalf;
            var r2 = r * r;
            return !TouchesWall(at, r);
        }

        private void MoveRocks(GameState s, Fix sub)
        {
            for (var k = 0; k < s.Rocks.Length; k++)
            {
                var rk = s.Rocks[k];
                if (rk.Carrier >= 0)
                {
                    if (rk.Carrier >= s.Players.Length || s.Carrier == rk.Carrier || s.ExtraCarriedBy(rk.Carrier) >= 0)
                    {
                        // carrier gone, or they picked up the real puck: drop the rock
                        rk.Carrier = -1;
                        s.Rocks[k] = rk;
                    }
                    else
                    {
                        var c = s.Players[rk.Carrier];
                        rk.Pos = RockCarrySpot(c, RockR(rk));
                        rk.Vel = c.Vel;
                        s.Rocks[k] = rk;
                        continue;
                    }
                }
                if (rk.Vel.SqrLength.Raw == 0) { /* still may be picked up below */ }
                else
                {
                    rk.Pos += rk.Vel * sub;
                    rk.Vel -= rk.Vel * Fix.Min(Fix.One, RockDragOf(rk) * sub);
                    if (rk.Vel.SqrLength < Fix.Ratio(1, 400)) rk.Vel = FixVec2.Zero;
                    bool jumpedR;
                    var rockWas = rk.Pos - rk.Vel * sub;
                    var rockWasIn = rk.PortalVia != 0;
                    var inPortal = PortalPass(s, ref rk.Pos, ref rk.Vel, RockR(rk), ref rk.PortalVia, out jumpedR);
                    CollideWalls(ref rk.Pos, ref rk.Vel, RockR(rk), T.WallBounce, s, inPortal);
                    if ((inPortal >= 0 || rockWasIn) && !jumpedR && Escaped(rockWas, rk.Pos)) { rk.Pos = rockWas; rk.Vel = FixVec2.Zero; rk.PortalVia = 0; }
                    if (s.Stones.Length > 0) CollideStones(s, ref rk.Pos, ref rk.Vel, RockR(rk), T.WallBounce);
                    s.Rocks[k] = rk;
                }
            }

            // pick-up: anyone not carrying the puck (or another rock) may take a loose rock into their wedge
            for (var k = 0; k < s.Rocks.Length && s.Phase == Phase.Play; k++)
            {
                var rk = s.Rocks[k];
                if (rk.Carrier >= 0) continue;
                int best = -1, ties = 0;
                var bestD = Fix.Zero;
                for (var i = 0; i < s.Players.Length; i++)
                {
                    if (s.Carrier == i || s.ExtraCarriedBy(i) >= 0 || RockCarriedBy(s, i) >= 0 || MateHeldBy(s, i) >= 0) continue;
                    var p = s.Players[i];
                    var r = RadiusOf(p) + RockR(rk);
                    var d2 = (rk.Pos - p.Pos).SqrLength;
                    if (p.NoPickup > Fix.Zero || p.Flung > Fix.Zero) continue;
                    var reach = RockR(rk) + RadiusOf(p) * T.WedgeReach; // (a little past the wedge, like the puck)
                    if (d2 >= r * r && !(T.WedgePickup && OnWedgeRock(p, rk.Pos, reach))) continue;
                    if (best < 0 || d2 < bestD) { best = i; bestD = d2; ties = 1; }
                    else if (d2 == bestD && s.NextRandom() % (uint)(++ties) == 0) best = i;
                }
                if (best < 0) continue;
                rk.Carrier = best;
                rk.Pos = RockCarrySpot(s.Players[best], RockR(rk));
                rk.Vel = s.Players[best].Vel;
                s.Rocks[k] = rk;
            }

            // a rock runs out RockLife after it was thrown (held or not): then it's gone and a new one can be thrown
            var gone = 0;
            for (var k = 0; k < s.Rocks.Length; k++)
            {
                var rk = s.Rocks[k];
                rk.Life -= sub;
                s.Rocks[k] = rk;
                if (rk.Life <= Fix.Zero) gone++;
            }
            if (gone > 0)
            {
                var keep = new Rock[s.Rocks.Length - gone];
                var j = 0;
                foreach (var rk in s.Rocks) if (rk.Life > Fix.Zero) keep[j++] = rk;
                s.Rocks = keep;
            }
        }

        /// <summary>Same as <see cref="OnWedge"/> but sized for a Swap rock.</summary>
        private bool OnWedgeRock(PlayerState p, FixVec2 rock, Fix pr)
        {
            var R = RadiusOf(p);
            var d = rock - p.Pos;
            var x = FixVec2.Dot(d, p.Facing);
            var tipX = R * T.WedgeTip;
            var backX = R * T.WedgeBack;
            if (x < backX - pr || x > tipX + pr) return false;
            var y = Fix.Abs(FixVec2.Cross(p.Facing, d));
            var halfW = R * T.WedgeHalfWidth;
            if (y > halfW + pr) return false;
            var span = tipX - backX;
            if (x >= backX && y * span <= halfW * (tipX - x)) return true;
            var q = new FixVec2(x, y);
            var tip = new FixVec2(tipX, Fix.Zero);
            var corner = new FixVec2(backX, halfW);
            var e = corner - tip;
            var t = Fix.Clamp(FixVec2.Dot(q - tip, e) / e.SqrLength, Fix.Zero, Fix.One);
            if ((q - (tip + e * t)).SqrLength <= pr * pr) return true;
            var onBack = new FixVec2(backX, Fix.Min(y, halfW));
            return (q - onBack).SqrLength <= pr * pr;
        }

        /// <summary>Players knock loose Swap rocks around (lighter and glidier than pylons).</summary>
        private void PushRocks(GameState s, PlayerState p)
        {
            var r = RadiusOf(p);
            for (var k = 0; k < s.Rocks.Length; k++)
            {
                var rk = s.Rocks[k];
                if (rk.Carrier >= 0) continue; // carried rocks sit in the wedge
                var d = p.Pos - rk.Pos;
                var min = r + RockR(rk);
                if (d.SqrLength >= min * min) continue;
                var dist = d.Length;
                var n = dist.Raw > 0 ? d / dist : FixVec2.Right;
                Fix wp = WeightOf(p), wy = RockW(rk), sum = wp + wy;
                var overlap = min - dist;
                p.Pos += n * (overlap * wy / sum);
                rk.Pos -= n * (overlap * wp / sum);
                var rv = FixVec2.Dot(p.Vel - rk.Vel, n);
                if (rv < Fix.Zero)
                {
                    var impulse = -(Fix.One + T.WallBounce) * rv * wp * wy / sum;
                    p.Vel += n * (impulse / wp);
                    rk.Vel -= n * (impulse / wy);
                }
                var v = rk.Vel;
                CollideWalls(ref rk.Pos, ref v, RockR(rk), T.WallBounce);
                rk.Vel = v;
                s.Rocks[k] = rk;
            }
        }

        /// <summary>
        /// Loose rock ↔ puck. Both bounce by weight when the puck is free; a carried puck is knocked loose and
        /// shoved like a Puck Gun hit. Carried rocks are skipped (they sit in a wedge).
        /// </summary>
        private void BouncePuckAndRocks(GameState s)
        {
            if (s.Phase == Phase.Scored && _extraIn == 0) return; // the puck is gone
            for (var k = 0; k < s.Rocks.Length; k++)
            {
                var rk = s.Rocks[k];
                if (rk.Carrier >= 0) continue;
                var min = T.PuckRadius + RockR(rk);
                var d = s.PuckPos - rk.Pos;
                if (d.SqrLength >= min * min) continue;
                var dist = d.Length;
                var n = dist.Raw > 0 ? d / dist : FixVec2.Right;

                if (s.Carrier >= 0)
                {
                    // like Puck Gun: knock it loose and shove the puck along the rock's way
                    var dir = rk.Vel.SqrLength.Raw > 0 ? rk.Vel.Normalized : n;
                    KnockLoose(s, s.Carrier, dir, -1);
                    s.PuckVel += dir * T.GunPuckPush;
                    s.PassFrom = -1;
                    var into = FixVec2.Dot(rk.Vel, n);
                    if (into > Fix.Zero) rk.Vel -= n * (into * (Fix.One + T.PuckWallBounce));
                    rk.Pos = s.PuckPos - n * min;
                    var v = rk.Vel;
                    CollideWalls(ref rk.Pos, ref v, RockR(rk), T.WallBounce);
                    rk.Vel = v;
                }
                else
                {
                    // both loose: share the bounce (puck weighs 1, rock is lighter)
                    Fix wp = Fix.One, wy = RockW(rk), sum = wp + wy;
                    var overlap = min - dist;
                    s.PuckPos += n * (overlap * wy / sum);
                    rk.Pos -= n * (overlap * wp / sum);
                    var rv = FixVec2.Dot(s.PuckVel - rk.Vel, n);
                    if (rv < Fix.Zero)
                    {
                        var impulse = -(Fix.One + T.PuckWallBounce) * rv * wp * wy / sum;
                        s.PuckVel += n * (impulse / wp);
                        rk.Vel -= n * (impulse / wy);
                    }
                    CollideWalls(ref s.PuckPos, ref s.PuckVel, T.PuckRadius, T.PuckWallBounce);
                    var v = rk.Vel;
                    CollideWalls(ref rk.Pos, ref v, RockR(rk), T.WallBounce);
                    rk.Vel = v;
                }
                s.Rocks[k] = rk;
            }
        }

        /// <summary>
        /// More Pucks: pucks bounce off each other. Two loose ones share the bounce (they weigh the same); a loose one
        /// bounces off a carried one (that stays in its wedge). One in a portal, or the one in the net, is left alone.
        /// </summary>
        private void BouncePucks(GameState s)
        {
            var n = s.ExtraPucks.Length + 1;
            var all = new PuckSlot[n];
            all[0] = s.MainPuck();
            for (var k = 1; k < n; k++) all[k] = s.ExtraPucks[k - 1];
            var min = T.PuckRadius * 2;
            var any = false;
            for (var a = 0; a < n; a++)
                for (var b = a + 1; b < n; b++)
                {
                    PuckSlot pa = all[a], pb = all[b];
                    if (pa.Portal != 0 || pb.Portal != 0 || (pa.Carrier >= 0 && pb.Carrier >= 0)) continue;
                    if (s.Phase == Phase.Scored && a == 0) continue; // (in the net)
                    var d = pb.Pos - pa.Pos;
                    if (d.SqrLength >= min * min) continue;
                    var dist = d.Length;
                    var nn = dist.Raw > 0 ? d / dist : FixVec2.Right;
                    var overlap = min - dist;
                    var rv = FixVec2.Dot(pb.Vel - pa.Vel, nn);
                    if (pa.Carrier >= 0 || pb.Carrier >= 0)
                    {
                        // off the carried one, like off a body
                        var aHeld = pa.Carrier >= 0;
                        var held = aHeld ? pa : pb;
                        var loose = aHeld ? pb : pa;
                        var away = aHeld ? nn : -nn;
                        loose.Pos = held.Pos + away * min;
                        var into = FixVec2.Dot(loose.Vel - held.Vel, away);
                        if (into < Fix.Zero) loose.Vel -= away * ((Fix.One + T.PuckWallBounce) * into);
                        CollideWalls(ref loose.Pos, ref loose.Vel, T.PuckRadius, T.PuckWallBounce);
                        if (aHeld) pb = loose; else pa = loose;
                    }
                    else
                    {
                        pa.Pos -= nn * (overlap * Fix.Half);
                        pb.Pos += nn * (overlap * Fix.Half);
                        if (rv < Fix.Zero)
                        {
                            var j = -(Fix.One + T.PuckWallBounce) * rv * Fix.Half;
                            pa.Vel -= nn * j;
                            pb.Vel += nn * j;
                        }
                        CollideWalls(ref pa.Pos, ref pa.Vel, T.PuckRadius, T.PuckWallBounce);
                        CollideWalls(ref pb.Pos, ref pb.Vel, T.PuckRadius, T.PuckWallBounce);
                    }
                    all[a] = pa; all[b] = pb;
                    any = true;
                }
            if (!any) return;
            s.SetMainPuck(all[0]);
            for (var k = 1; k < n; k++) s.ExtraPucks[k - 1] = all[k];
        }

        /// <summary>Push a circle out of any loose rock it overlaps (used when placing a carried puck).</summary>
        private void CollideRocks(GameState s, ref FixVec2 pos, ref FixVec2 vel, Fix r, Fix bounce)
        {
            foreach (var rk in s.Rocks)
            {
                if (rk.Carrier >= 0) continue;
                var d = pos - rk.Pos;
                var min = r + RockR(rk);
                if (d.SqrLength >= min * min) continue;
                var dist = d.Length;
                var n = dist.Raw > 0 ? d / dist : FixVec2.Right;
                pos = rk.Pos + n * min;
                var vn = FixVec2.Dot(vel, n);
                if (vn < Fix.Zero) vel -= n * (vn * (Fix.One + bounce));
            }
        }

        /// <summary>
        /// Shockwave (utility): shove every other player, the loose puck, and loose Swap rocks away from you.
        /// Ready on Triangle / Y when the card is held.
        /// </summary>
        private void FireShockwave(GameState s, int i)
        {
            var a = s.Players[i];
            var copies = Math.Min(3, a.Stats.Shockwave);
            if (copies <= 0) return;
            var radius = ShockRadius(a.ShockHold);
            var push = T.DashKnockback * T.ShockPush * (Fix.One + Fix.Ratio(1, 10) * (copies - 1));
            // held longer: pushes harder, up to ShockFullPush times as hard at a full charge
            var charged = T.ShockChargeTime > Fix.Zero ? Fix.Clamp01(a.ShockHold / T.ShockChargeTime) : Fix.One;
            push *= Fix.One + (T.ShockFullPush - Fix.One) * charged;
            _blastFrom = i;
            _blastSmash = Fix.Half + Fix.Half * charged; // a full charge up close: a full check's damage
            BlastFrom(s, a.Pos, radius, push, i, true, true, true, true);
            _blastFrom = -1;
            a.Shocks++;
            a.ShockAt = a.Pos;
            a.ShockRadius = radius;
        }

        /// <summary>How big a shockwave is after holding the button this long (ShockMin to ShockMax, over ShockChargeTime).</summary>
        public Fix ShockRadius(Fix held)
        {
            var t = T.ShockChargeTime > Fix.Zero ? Fix.Clamp01(held / T.ShockChargeTime) : Fix.One;
            return T.ShockMin + (T.ShockMax - T.ShockMin) * t;
        }

        /// <summary>A stronger or longer slow replaces a weaker one.</summary>
        private static void SlowDown(PlayerState p, Fix slow, Fix time)
        {
            if (p.SlowTime > Fix.Zero && p.Slow >= slow && p.SlowTime >= time) return;
            p.Slow = Fix.Max(p.Slow * (p.SlowTime > Fix.Zero ? Fix.One : Fix.Zero), slow);
            p.SlowTime = Fix.Max(p.SlowTime, time);
        }

        /// <summary>Sped up by <paramref name="fast"/> (0.8 = 80%) for at least <paramref name="time"/> (the bigger boost wins).</summary>
        private static void SpeedUp(PlayerState p, Fix fast, Fix time)
        {
            if (p.FastTime > Fix.Zero && p.Fast >= fast && p.FastTime >= time) return;
            p.Fast = Fix.Max(p.FastTime > Fix.Zero ? p.Fast : Fix.Zero, fast);
            p.FastTime = Fix.Max(p.FastTime, time);
        }

        /// <summary>Team Play: a clean pass from <paramref name="passer"/> reached teammate <paramref name="to"/>.</summary>
        private void Passed(GameState s, int passer, int to)
        {
            var p = s.Players[passer];
            if (p.Stats.PassSpeed > 0)
            {
                // both of you skate faster for a bit; twice as much when the teammate has Team Play too (it stacks
                // to 100%, not more)
                var q = s.Players[to];
                var boost = q.Stats.PassSpeed > 0 ? T.PassSpeedBoost * 2 : T.PassSpeedBoost;
                SpeedUp(p, boost, T.PassSpeedTime); p.Refreshes++;
                SpeedUp(q, boost, T.PassSpeedTime); q.Refreshes++;
            }
            if (p.Stats.PassRefreshTeam > 0)
            {
                foreach (var q in s.Players) if (q.Team == p.Team) Refresh(q);
            }
            else if (p.Stats.PassRefresh > 0) Refresh(p);
        }

        /// <summary>Every cooldown back to ready: checks, Puck Gun, Invisibility, Shockwave.</summary>
        private static void Refresh(PlayerState p)
        {
            p.DashCharge = MaxDashes(p);
            p.GunCooldown = Fix.Zero;
            if (p.InvisibleTime <= Fix.Zero) p.InvisCooldown = Fix.Zero;
            p.ShockCooldown = Fix.Zero;
            p.CounterCooldown = Fix.Zero;
            p.Refreshes++;
        }

        /// <summary>Note a hit for the drawing side (it plays an animation when <see cref="PlayerState.Hits"/> goes up).</summary>
        private static void Hit(PlayerState p, FixVec2 towards, Fix power)
        {
            p.Hits++;
            p.HitPower = power;
            p.HitDir = towards;
        }

        // ------------------------------------------------------------------ spinning walls

        /// <summary>The tick of the state last handed to this simulation: where spinning walls stand.</summary>
        private int _tick;
        private MapDef _spinMap;
        private int _spinTick = int.MinValue;
        private WallSegment[] _spinSegs = new WallSegment[0];
        /// <summary>For each of <see cref="_spinSegs"/>: its spinner's centre, and how fast it turns (radians a second).</summary>
        private FixVec2[] _spinCentre = new FixVec2[0];
        private Fix[] _spinRate = new Fix[0];

        /// <summary>
        /// How far round spinner <paramref name="sp"/> has turned at tick <paramref name="tick"/>, in 65536ths of a turn
        /// (0..65535). Integer maths from the tick alone: the same on every PC.
        /// </summary>
        public static int SpinAngle(SpinnerDef sp, int tick, int ticksPerSecond)
        {
            var a = (long)tick * sp.Speed.Raw / (360L * Math.Max(1, ticksPerSecond)); // (Speed.Raw / 65536 degrees a second)
            return (int)(a & 0xFFFF);
        }

        /// <summary>The same, as an angle in radians for drawing (in between ticks: <paramref name="tick"/> can be part way).</summary>
        public static float SpinRadians(SpinnerDef sp, double tick, int ticksPerSecond)
        {
            var turns = tick * sp.Speed.ToDouble() / (360.0 * Math.Max(1, ticksPerSecond));
            return (float)((turns - Math.Floor(turns)) * 2.0 * Math.PI);
        }

        /// <summary>sin of a quarter turn in 4096 steps (4097 entries), worked out once with integer maths.</summary>
        private static readonly Fix[] QuarterSin = MakeQuarterSin();
        private static Fix[] MakeQuarterSin()
        {
            // Taylor series in 2^30ths: exact integer maths, so every PC builds the same table
            const long one = 1L << 30, halfPi = 1686629713L; // pi/2 * 2^30
            var t = new Fix[4097];
            for (var i = 0; i <= 4096; i++)
            {
                var x = halfPi * i / 4096;
                var x2 = x * x >> 30;
                long term = x, sum = x;
                for (var k = 1; k <= 8; k++)
                {
                    term = -(term * x2 >> 30) / ((2 * k) * (2 * k + 1));
                    sum += term;
                }
                if (sum > one) sum = one;
                t[i] = Fix.FromRaw((sum + (1L << 13)) >> 14);
            }
            return t;
        }

        /// <summary>sin of <paramref name="turn"/> 65536ths of a turn (sin(a + half turn) is exactly -sin(a)).</summary>
        public static Fix SinTurn(int turn)
        {
            turn &= 0xFFFF;
            var q = turn >> 14;
            var i = (turn & 0x3FFF) >> 2;
            var frac = turn & 3;
            Fix v;
            switch (q)
            {
                case 0: v = Lerp4(QuarterSin[i], QuarterSin[i + 1], frac); break;
                case 1: v = Lerp4(QuarterSin[4096 - i], QuarterSin[4095 - i < 0 ? 0 : 4095 - i], frac); break;
                case 2: v = -Lerp4(QuarterSin[i], QuarterSin[i + 1], frac); break;
                default: v = -Lerp4(QuarterSin[4096 - i], QuarterSin[4095 - i < 0 ? 0 : 4095 - i], frac); break;
            }
            return v;
        }
        public static Fix CosTurn(int turn) { return SinTurn(turn + 0x4000); }
        private static Fix Lerp4(Fix a, Fix b, int frac) { return Fix.FromRaw(a.Raw + (b.Raw - a.Raw) * frac / 4); }

        /// <summary>A point of a spinner turned <paramref name="turn"/> round its centre.</summary>
        public static FixVec2 SpinPoint(SpinnerDef sp, FixVec2 p, int turn)
        {
            var c = CosTurn(turn); var sn = SinTurn(turn);
            var d = p - sp.Centre;
            return sp.Centre + new FixVec2(d.X * c - d.Y * sn, d.X * sn + d.Y * c);
        }

        /// <summary>The spinning walls where they stand now (worked out once a tick).</summary>
        private WallSegment[] SpinSegs()
        {
            var map = Map;
            if (map.Spinners.Count == 0) return _noSegs;
            if (map == _spinMap && _tick == _spinTick) return _spinSegs;
            _spinMap = map; _spinTick = _tick;
            var n = 0;
            foreach (var sp in map.Spinners) foreach (var l in sp.Lines) n += l.Length - 1;
            if (_spinSegs.Length != n) { _spinSegs = new WallSegment[n]; _spinCentre = new FixVec2[n]; _spinRate = new Fix[n]; }
            var k = 0;
            var degToRad = Fix.FromRaw(1144); // pi / 180
            foreach (var sp in map.Spinners)
            {
                var turn = SpinAngle(sp, _tick, T.TicksPerSecond);
                foreach (var l in sp.Lines)
                    for (var j = 0; j + 1 < l.Length; j++)
                    {
                        _spinSegs[k] = new WallSegment(SpinPoint(sp, l[j], turn), SpinPoint(sp, l[j + 1], turn));
                        _spinCentre[k] = sp.Centre;
                        _spinRate[k] = sp.Speed * degToRad;
                        k++;
                    }
            }
            return _spinSegs;
        }
        private static readonly WallSegment[] _noSegs = new WallSegment[0];

        /// <summary>
        /// Push a circle out of the spinning walls. A blade moving into it carries it along: the bounce is off the
        /// blade's own speed at that point, so a still puck gets swatted.
        /// </summary>
        private void CollideSpinners(ref FixVec2 pos, ref FixVec2 vel, Fix rr, Fix bounce)
        {
            var segs = SpinSegs();
            for (var k = 0; k < segs.Length; k++)
            {
                if (segs[k].FarFrom(pos, rr)) continue;
                var c = Closest(segs[k], pos);
                var d = pos - c;
                if (d.SqrLength >= rr * rr) continue;
                var dist = d.Length;
                var n = dist.Raw > 0 ? d / dist : segs[k].Side;
                pos = c + n * rr;
                var arm = c - _spinCentre[k];
                var wallVel = new FixVec2(-arm.Y, arm.X) * _spinRate[k];
                var vn = FixVec2.Dot(vel - wallVel, n);
                if (vn < Fix.Zero) vel -= n * (vn * (Fix.One + bounce));
            }
        }

        /// <summary>Does a circle at <paramref name="at"/> (radius <paramref name="r"/>, wall half-thickness included) touch any wall, spinning ones too?</summary>
        private bool TouchesWall(FixVec2 at, Fix r)
        {
            var r2 = r * r;
            foreach (var seg in Map.Segments) if (!seg.FarFrom(at, r) && (at - Closest(seg, at)).SqrLength < r2) return true;
            foreach (var seg in SpinSegs()) if (!seg.FarFrom(at, r) && (at - Closest(seg, at)).SqrLength < r2) return true;
            return false;
        }

        // ------------------------------------------------------------------ walls

        /// <summary>
        /// As below, but going through portal <paramref name="portal"/> (an index in <paramref name="s"/>'s portals, -1 for
        /// none): the wall it covers doesn't count.
        /// </summary>
        private void CollideWalls(ref FixVec2 pos, ref FixVec2 vel, Fix r, Fix bounce, GameState s, int portal)
        {
            if (portal < 0 || s == null || portal >= s.Portals.Length) { CollideWalls(ref pos, ref vel, r, bounce); return; }
            var at = s.Portals[portal].Pos;
            var along = new FixVec2(-s.Portals[portal].Normal.Y, s.Portals[portal].Normal.X);
            var skip = T.PortalLength * Fix.Half;
            var rr = r + WallHalf;
            var segs = Map.Segments;
            for (var pass = 0; pass < 2; pass++)
            {
                CollideSpinners(ref pos, ref vel, rr, bounce);
                for (var k = 0; k < segs.Count; k++)
                {
                    if (segs[k].FarFrom(pos, rr)) continue;
                    var c = Closest(segs[k], pos);
                    var d = pos - c;
                    if (d.SqrLength >= rr * rr) continue;
                    // the portal's own stretch of wall: only within its length, and only wall running along it (never a
                    // net's side or a corner round the end of it)
                    var e = segs[k].B - segs[k].A;
                    var el = e.Length;
                    if ((c - at).SqrLength <= skip * skip && el.Raw > 0 && Fix.Abs(FixVec2.Dot(e / el, along)) > Fix.Ratio(7, 10)) continue;
                    var dist = d.Length;
                    var n = dist.Raw > 0 ? d / dist : segs[k].Side;
                    pos = c + n * rr;
                    var vn = FixVec2.Dot(vel, n);
                    if (vn < Fix.Zero) vel -= n * (vn * (Fix.One + bounce));
                }
            }
        }

        /// <summary>Push a circle out of any wall it overlaps and bounce its velocity off.</summary>
        private void CollideWalls(ref FixVec2 pos, ref FixVec2 vel, Fix r, Fix bounce)
        {
            r += WallHalf;
            var segs = Map.Segments;
            for (var pass = 0; pass < 2; pass++)
            {
                CollideSpinners(ref pos, ref vel, r, bounce);
                for (var k = 0; k < segs.Count; k++)
                {
                    if (segs[k].FarFrom(pos, r)) continue; // nowhere near: the exact check below would skip it too
                    var c = Closest(segs[k], pos);
                    var d = pos - c;
                    if (d.SqrLength >= r * r) continue;
                    var dist = d.Length;
                    FixVec2 n;
                    if (dist.Raw > 0) n = d / dist;
                    else n = segs[k].Side; // exactly on the line: push out the side the wall was drawn with
                    pos = c + n * r;
                    var vn = FixVec2.Dot(vel, n);
                    if (vn < Fix.Zero) vel -= n * (vn * (Fix.One + bounce));
                }
            }
        }

        /// <summary>
        /// The point on a wall nearest <paramref name="p"/>. Measured from the wall's middle, not an end, so a wall that
        /// is its own mirror image (one straight wall across both halves of the rink) gives exactly mirrored answers
        /// for mirrored points: the rules must never favour a side.
        /// </summary>
        /// <summary>Half the wall thickness: how far from a wall's middle line things stop.</summary>
        private Fix WallHalf { get { return T.WallThickness * Fix.Half; } }

        private static FixVec2 Closest(WallSegment s, FixVec2 p)
        {
            var half = (s.B - s.A) * Fix.Half;
            var mid = s.A + half;
            var len2 = half.SqrLength;
            if (len2.Raw == 0) return mid;
            var t = Fix.Clamp(FixVec2.Dot(p - mid, half) / len2, -Fix.One, Fix.One);
            return mid + half * t;
        }

        /// <summary>How far along from <paramref name="p"/> to <paramref name="q"/> the first wall is (0..1), or 1 if none.</summary>
        /// <param name="spinners">Count spinning walls too (portal shots fly through them: a portal only goes on a wall that stays put).</param>
        public Fix FirstWallHit(FixVec2 p, FixVec2 q, bool spinners = true)
        {
            var best = Fix.One;
            var r = q - p;
            var lo = new FixVec2(Fix.Min(p.X, q.X), Fix.Min(p.Y, q.Y));
            var hi = new FixVec2(Fix.Max(p.X, q.X), Fix.Max(p.Y, q.Y));
            foreach (var seg in Map.Segments)
            {
                if (seg.Max.X < lo.X || seg.Min.X > hi.X || seg.Max.Y < lo.Y || seg.Min.Y > hi.Y) continue; // boxes apart: can't cross
                var sv = seg.B - seg.A;
                var denom = FixVec2.Cross(r, sv);
                if (denom.Raw == 0) continue;
                var ap = seg.A - p;
                var t = FixVec2.Cross(ap, sv) / denom;
                var u = FixVec2.Cross(ap, r) / denom;
                if (t >= Fix.Zero && t < best && u >= Fix.Zero && u <= Fix.One) best = t;
            }
            if (spinners) foreach (var seg in SpinSegs())
            {
                if (seg.Max.X < lo.X || seg.Min.X > hi.X || seg.Max.Y < lo.Y || seg.Min.Y > hi.Y) continue;
                var sv = seg.B - seg.A;
                var denom = FixVec2.Cross(r, sv);
                if (denom.Raw == 0) continue;
                var ap = seg.A - p;
                var t = FixVec2.Cross(ap, sv) / denom;
                var u = FixVec2.Cross(ap, r) / denom;
                if (t >= Fix.Zero && t < best && u >= Fix.Zero && u <= Fix.One) best = t;
            }
            return best;
        }
    }
}
