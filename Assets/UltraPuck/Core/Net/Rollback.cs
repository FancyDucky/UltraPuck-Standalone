using System;

namespace UltraPuck.Core.Net
{
    /// <summary>
    /// Rollback netcode for one match. Every PC runs the whole game itself. Your own controls are used straight
    /// away (after a tiny input delay); other players' controls arrive over the network a little later, so until
    /// they do, the game guesses they're still doing what they last did. When the real controls arrive and differ
    /// from the guess, the game rewinds to that tick and replays to now with the right controls — in one frame,
    /// so you just see the other player's movement corrected. Because the rules are deterministic, every PC ends
    /// up with exactly the same game.
    ///
    /// Bots need no network at all: every PC works out their controls from the same game state.
    /// </summary>
    public sealed class Rollback
    {
        /// <summary>Ticks of history kept (about 2 s at 120 a second); more than the furthest we ever rewind.</summary>
        public const int Ring = 256;
        /// <summary>How far ahead of the slowest player's confirmed controls we may run before waiting (0.6 s).</summary>
        public const int MaxPrediction = 72;
        /// <summary>
        /// Rewind at most this often (ticks). With several players, late controls arrive nearly every tick; replaying
        /// for each one costs the game many times over (too much for a Steam Deck), so corrections are gathered and
        /// done together a few ticks later. It changes nothing about the game, only when this PC shows the fix.
        /// </summary>
        public const int RewindEvery = 4;
        private int _lastRewind = int.MinValue / 2;

        public readonly Simulation Sim;
        public readonly int Players;
        public readonly int InputDelay;
        private readonly bool[] _local, _bot;

        private GameState _state, _prev;
        private readonly GameState[] _saved = new GameState[Ring];
        // controls are kept twice as long as states: a player's controls for ticks ahead of this one (the input delay, a
        // PC running ahead) must never take the slot of a tick a rewind may still play again (it would be guessed)
        private const int InputRing = 2 * Ring;
        private readonly PlayerInput[,] _input = new PlayerInput[InputRing, 8];
        private readonly int[,] _inputTick = new int[InputRing, 8];   // which tick a slot of _input holds (-1 = none)
        private readonly PlayerInput[,] _used = new PlayerInput[Ring, 8];
        private readonly int[] _known;                           // every input up to here has arrived, per player
        private readonly PlayerInput[] _last;                    // the newest input we have, for guessing
        private int _tick;                                       // the next tick to simulate
        // a person who left mid-match: the bot plays them from _awayFrom until _awayUntil (when they're back), per player
        private readonly int[] _awayFrom, _awayUntil;
        // ...or a person lagging: from _awayFrom until _awayUntil nobody steers them (they coast), and nobody waits for them
        private readonly bool[] _coast;
        // earlier away time that has ended, per player (from, until, kind: PastCoast or PastBot): those ticks stay played
        // as they were (coasting, or the bot), so a new span never changes ticks already played (and checked)
        private readonly System.Collections.Generic.List<int>[] _past;
        private readonly int _startTick;
        private int _rewindTo = int.MaxValue;

        /// <summary>Rewinds done so far and the longest one (ticks), for the network stats.</summary>
        public int Rewinds, LongestRewind;

        /// <param name="local">Players controlled on this PC.</param>
        /// <param name="bots">Players run by the bot on every PC.</param>
        public Rollback(Simulation sim, GameState start, bool[] local, bool[] bots, int inputDelay) : this(sim, start, local, bots, inputDelay, 0) { }

        /// <param name="startTick">The tick <paramref name="start"/> is at (a player rejoining a match is handed the game part-way).</param>
        public Rollback(Simulation sim, GameState start, bool[] local, bool[] bots, int inputDelay, int startTick)
        {
            Sim = sim;
            Players = start.Players.Length;
            if (Players > 8) throw new ArgumentException("at most 8 players");
            _local = local; _bot = bots;
            InputDelay = inputDelay;
            _state = start;
            _prev = start.Clone();
            _known = new int[Players];
            _last = new PlayerInput[Players];
            _awayFrom = new int[Players];
            _awayUntil = new int[Players];
            _coast = new bool[Players];
            _past = new System.Collections.Generic.List<int>[Players];
            for (var p = 0; p < Players; p++) { _awayFrom[p] = int.MaxValue; _awayUntil[p] = int.MaxValue; _past[p] = new System.Collections.Generic.List<int>(); }
            _tick = startTick;
            _startTick = startTick;
            _lastRewind = startTick - RewindEvery;
            for (var k = 0; k < InputRing; k++) for (var p = 0; p < 8; p++) _inputTick[k, p] = -1;
            // the first few ticks (before anyone's delayed input lands) are "no input" for everyone
            for (var p = 0; p < Players; p++)
            {
                // joining part-way, the others' controls for these ticks come from the network (they already exist)
                if (startTick > 0 && !local[p]) { _known[p] = startTick - 1; continue; }
                for (var t = startTick; t < startTick + inputDelay; t++) Store(p, t, default(PlayerInput));
                _known[p] = startTick + inputDelay - 1;
            }
        }

        public GameState State { get { return _state; } }
        /// <summary>The state one tick before <see cref="State"/> (for smooth drawing between ticks).</summary>
        public GameState Previous { get { return _prev; } }
        /// <summary>The next tick to be simulated.</summary>
        public int Tick { get { return _tick; } }
        /// <summary>Every player's controls are known up to and including this tick.</summary>
        public int Confirmed
        {
            get
            {
                var c = int.MaxValue;
                for (var p = 0; p < Players; p++)
                {
                    if (_bot[p]) continue;
                    var k = _known[p];
                    // away (the bot plays them) or lagging: nothing to wait for until they're back
                    for (var guard = 0; guard < 16 && k != int.MaxValue; guard++)
                    {
                        var next = k;
                        if (k + 1 >= _awayFrom[p] && k + 1 < _awayUntil[p]) next = _awayUntil[p] == int.MaxValue ? int.MaxValue : _awayUntil[p] - 1;
                        var past = _past[p];
                        for (var w = 0; w + 2 < past.Count; w += 3) if (k + 1 >= past[w] && k + 1 < past[w + 1]) next = Math.Max(next, past[w + 1] - 1);
                        if (next == k) break;
                        k = next;
                    }
                    c = Math.Min(c, k);
                }
                return c == int.MaxValue ? _tick - 1 : c;
            }
        }

        public bool IsLocal(int p) { return _local[p]; }

        /// <summary>
        /// Player <paramref name="p"/> is away from tick <paramref name="from"/> until <paramref name="until"/>
        /// (int.MaxValue: not back yet): the bot plays them meanwhile. Every PC must be told the same ticks; if this
        /// changes ticks already played, they're played again.
        /// </summary>
        /// <param name="coast">Lagging, not gone: nobody steers them meanwhile (they coast), instead of the bot.</param>
        public void SetAway(int p, int from, int until, bool coast = false)
        {
            if (p < 0 || p >= Players || _bot[p]) return;
            if (from == _awayFrom[p] && until == _awayUntil[p] && coast == _coast[p]) return;
            int changed;
            if (_awayFrom[p] != int.MaxValue && _awayUntil[p] != int.MaxValue && from >= _awayUntil[p])
            {
                // a new span after one that has ended (lag, or away until they came back): that one is kept, its ticks
                // as they were played (it used to be dropped, playing them again with the person steering: a split)
                AddPast(p, _awayFrom[p], _awayUntil[p], _coast[p] ? PastCoast : PastBot);
                changed = from;
            }
            else
            {
                changed = Math.Min(from == _awayFrom[p] ? int.MaxValue : Math.Min(from, _awayFrom[p]), until == _awayUntil[p] ? int.MaxValue : Math.Min(until, _awayUntil[p]));
                if (coast != _coast[p]) changed = Math.Min(changed, Math.Min(from, _awayFrom[p]));
            }
            _coast[p] = coast;
            _awayFrom[p] = from;
            _awayUntil[p] = until;
            // back at `until`: their controls before then aren't needed
            if (until != int.MaxValue && _known[p] < until - 1)
            {
                _known[p] = until - 1;
                while (_inputTick[(_known[p] + 1) & (InputRing - 1), p] == _known[p] + 1) _known[p]++;
            }
            if (changed < _tick) _rewindTo = Math.Min(_rewindTo, changed);
        }

        /// <summary>Kinds of away time that has ended (<see cref="PastLag"/>): they coasted, or the bot played them.</summary>
        public const int PastCoast = 1, PastBot = 2;
        /// <summary>The most spans of ended away time kept a player.</summary>
        public const int MaxPast = 8;

        private void AddPast(int p, int from, int until, int kind)
        {
            var past = _past[p];
            for (var w = 0; w + 2 < past.Count; w += 3) if (past[w] == from && past[w + 1] == until) return;
            past.Add(from); past.Add(until); past.Add(kind);
            // (only what's still within reach of a rewind matters; keep the newest few)
            while (past.Count > 3 * MaxPast || (past.Count >= 3 && past[1] < _tick - 2 * Ring)) past.RemoveRange(0, 3);
        }

        /// <summary>Player <paramref name="p"/>'s earlier away time that has ended, as (from, until, kind) triples: for sending on.</summary>
        public int[] PastLag(int p) { return p >= 0 && p < Players ? _past[p].ToArray() : new int[0]; }

        /// <summary>
        /// The host's list of <paramref name="p"/>'s earlier lag (as <see cref="PastLag"/> gives it). Any ticks that
        /// change are played again.
        /// </summary>
        public void SetPastLag(int p, int[] spans)
        {
            if (p < 0 || p >= Players || _bot[p] || spans == null || spans.Length % 3 != 0) return;
            var past = _past[p];
            var same = past.Count == spans.Length;
            for (var k = 0; same && k < spans.Length; k++) same = past[k] == spans[k];
            if (same) return;
            // the ticks of any span that's new, gone or different are played again
            var changed = int.MaxValue;
            for (var w = 0; w + 2 < past.Count; w += 3) if (!HasSpan(spans, past[w], past[w + 1], past[w + 2])) changed = Math.Min(changed, past[w]);
            for (var w = 0; w + 2 < spans.Length; w += 3) if (!HasSpan(past.ToArray(), spans[w], spans[w + 1], spans[w + 2])) changed = Math.Min(changed, spans[w]);
            past.Clear();
            past.AddRange(spans);
            if (changed < _tick) _rewindTo = Math.Min(_rewindTo, changed);
        }

        private static bool HasSpan(int[] list, int from, int until, int kind)
        {
            for (var w = 0; w + 2 < list.Length; w += 3) if (list[w] == from && list[w + 1] == until && list[w + 2] == kind) return true;
            return false;
        }

        /// <summary>Away time that has ended covering tick <paramref name="t"/> for <paramref name="p"/>: its kind, or 0.</summary>
        private int PastAt(int p, int t)
        {
            var past = _past[p];
            for (var w = 0; w + 2 < past.Count; w += 3) if (t >= past[w] && t < past[w + 1]) return past[w + 2];
            return 0;
        }

        /// <summary>What player <paramref name="p"/>'s controls were taken to be when tick <paramref name="t"/> was last played (for tests and the net log).</summary>
        public bool UsedAt(int p, int t, out PlayerInput input)
        {
            input = default(PlayerInput);
            if (p < 0 || p >= Players || t >= _tick || t <= _tick - Ring) return false;
            input = _used[t & (Ring - 1), p];
            return true;
        }

        /// <summary>Lag that has ended covers tick <paramref name="t"/> for <paramref name="p"/> (for tests and the net log).</summary>
        public bool LaggedAt(int p, int t) { return p >= 0 && p < Players && PastAt(p, t) != 0; }

        public int AwayFrom(int p) { return p >= 0 && p < Players ? _awayFrom[p] : int.MaxValue; }
        public int AwayUntil(int p) { return p >= 0 && p < Players ? _awayUntil[p] : int.MaxValue; }
        /// <summary>Player <paramref name="p"/>'s away time is lag (they coast), not having left (the bot plays them).</summary>
        public bool CoastOf(int p) { return p >= 0 && p < Players && _coast[p]; }

        /// <summary>The bot is playing person <paramref name="p"/> at tick <paramref name="t"/> (they left).</summary>
        public bool AwayAt(int p, int t) { return p >= 0 && p < Players && t >= _awayFrom[p] && t < _awayUntil[p]; }
        public bool IsBot(int p) { return _bot[p]; }
        public int KnownUpTo(int p) { return _known[p]; }

        /// <summary>We may simulate another tick without guessing too far ahead.</summary>
        public bool CanAdvance { get { return _tick - Confirmed <= MaxPrediction; } }

        /// <summary>The tick a local input given now applies to.</summary>
        public int LocalInputTick { get { return _tick + InputDelay; } }

        /// <summary>An input for a player at a tick, from this PC or the network. Re-sent duplicates are ignored.</summary>
        public void SetInput(int p, int tick, PlayerInput input)
        {
            if (p < 0 || p >= Players || _bot[p]) return;
            if (tick <= _tick - Ring + 1 || tick >= _tick + Ring - 1) return; // far outside the window: stale or nonsense
            var k = tick & (InputRing - 1);
            if (_inputTick[k, p] == tick) return; // already have it
            Store(p, tick, input);
            // advance the "known up to" mark over any run we now have
            while (_inputTick[(_known[p] + 1) & (InputRing - 1), p] == _known[p] + 1) _known[p]++;
            // if we already simulated that tick with a guess that was wrong, rewind to it
            if (tick < _tick && !_used[tick & (Ring - 1), p].Equals(input)) _rewindTo = Math.Min(_rewindTo, tick);
        }

        /// <summary>
        /// A handed-over input (the host's copy, or this PC's own from before the match was re-seated): stored even if
        /// this PC already put something at that tick (its first ticks are "no input" until then).
        /// </summary>
        public void Load(int p, int tick, PlayerInput input)
        {
            if (p < 0 || p >= Players || _bot[p]) return;
            if (tick < _tick || tick >= _tick + Ring - 1) return;
            Store(p, tick, input);
            while (_inputTick[(_known[p] + 1) & (InputRing - 1), p] == _known[p] + 1) _known[p]++;
        }

        private void Store(int p, int tick, PlayerInput input)
        {
            var k = tick & (InputRing - 1);
            _input[k, p] = input;
            _inputTick[k, p] = tick;
        }

        /// <summary>An input we have for a player at a tick (for sending it on), if we have it.</summary>
        public bool TryGetInput(int p, int tick, out PlayerInput input)
        {
            var k = tick & (InputRing - 1);
            input = _input[k, p];
            return _inputTick[k, p] == tick;
        }

        /// <summary>Simulate one tick (first replaying anything a late input showed we got wrong).</summary>
        public void Advance()
        {
            // gather corrections: rewind now only if it's been a few ticks, or the mistake is getting old
            if (_rewindTo <= _startTick && _tick <= _startTick) _rewindTo = int.MaxValue; // nothing played yet to replay
            if (_rewindTo < _tick && (_tick - _lastRewind >= RewindEvery || _tick - _rewindTo >= Ring / 2))
            {
                _lastRewind = _tick;
                var from = Math.Max(Math.Max(_rewindTo, _tick - Ring + 1), _startTick); // (nothing before the tick we started from)
                Rewinds++;
                LongestRewind = Math.Max(LongestRewind, _tick - from);
                _state = _saved[from & (Ring - 1)].Clone();
                for (var t = from; t < _tick; t++) Simulate(t);
                _rewindTo = int.MaxValue;
            }
            _prev = _state.Clone();
            Simulate(_tick);
            _tick++;
        }

        private readonly PlayerInput[] _frame = new PlayerInput[8];

        private void Simulate(int t)
        {
            var k = t & (Ring - 1);
            _saved[k] = _state.Clone();
            var raw = new PlayerInput[Players];
            for (var p = 0; p < Players; p++)
            {
                PlayerInput i;
                // away: the bot plays them (part of the game, so the same on every PC that knows the same ticks);
                // lagging: nobody steers them, they coast (and are drawn dimmed)
                var now = AwayAt(p, t);
                var past = now || _bot[p] ? 0 : PastAt(p, t);
                if (!_bot[p] && p < _state.Players.Length)
                {
                    _state.Players[p].Bot = (now && !_coast[p]) || past == PastBot;
                    _state.Players[p].Lagging = (now && _coast[p]) || past == PastCoast;
                }
                if (_bot[p] || now || past != 0) i = default(PlayerInput); // the bots (and anyone a person isn't steering) are thought for in Route
                else if (_inputTick[t & (InputRing - 1), p] == t) i = _input[t & (InputRing - 1), p];
                else i = Guess(p, t);
                raw[p] = i;
                _used[k, p] = i;
            }
            Sim.Step(_state, Sim.Route(_state, raw));
        }

        /// <summary>No input yet: assume they're still holding what they last held (sticks and buttons, but not a fresh card pick).</summary>
        private PlayerInput Guess(int p, int t)
        {
            var newest = Math.Min(_known[p], t - 1);
            PlayerInput i;
            if (newest >= 0 && TryGetInput(p, newest, out i)) { i.Pick = 0; return i; }
            return default(PlayerInput);
        }

        /// <summary>The saved state at a tick that's still in the history (for checksums), or null.</summary>
        public GameState SavedAt(int tick)
        {
            if (tick < 0 || tick >= _tick || tick <= _tick - Ring) return null;
            // a late input has shown an earlier guess was wrong and the replay hasn't run yet (it runs on the next
            // Advance): states after that tick are still the old guess, so they aren't ready to compare
            if (tick > _rewindTo) return null;
            var s = _saved[tick & (Ring - 1)];
            return s != null && s.Tick == tick ? s : null;
        }
    }
}
