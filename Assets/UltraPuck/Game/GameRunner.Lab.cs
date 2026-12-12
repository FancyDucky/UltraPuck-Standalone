using UltraPuck.Core;
using UnityEngine;

namespace UltraPuck.Game
{
    /// <summary>Hooks for editor test scenes (the Thruster lab): start free play with bots, hand out cards, reach the rules.</summary>
    internal sealed partial class GameRunner
    {
        /// <summary>The running game (null until it has started).</summary>
        internal static GameRunner Current { get; private set; }

        /// <summary>The rules of what's being played (null before a match).</summary>
        internal Tuning LabRules { get { return _sim != null ? _sim.T : null; } }

        /// <summary>The match being played (null before one).</summary>
        internal GameState LabState { get { return _state; } }

        /// <summary>Free play on the keyboard and mouse, with <paramref name="red"/> bots on your team and <paramref name="blue"/> against you, doing <paramref name="mode"/>.</summary>
        internal void LabStart(int red, int blue, BotMode mode)
        {
            StartFreePlayFrom(UnityEngine.InputSystem.Keyboard.current);
            for (var k = 0; k < red; k++) AddBotNow(0);
            for (var k = 0; k < blue; k++) AddBotNow(1);
            LabBots(mode);
        }

        /// <summary>What the bots do.</summary>
        internal void LabBots(BotMode mode)
        {
            _botMode = mode;
            if (_state != null) _state.BotMode = mode;
        }

        /// <summary>The player you're skating as (yourself, or the bot teammate you swapped onto).</summary>
        internal int LabMe
        {
            get
            {
                if (_state == null || _state.Players.Length == 0) return -1;
                var pilot = _state.Players[0].Pilot;
                return pilot >= 0 && pilot < _state.Players.Length ? pilot : 0;
            }
        }

        /// <summary>Player <paramref name="player"/> holds exactly <paramref name="copies"/> of card <paramref name="id"/> (adds or takes away).</summary>
        internal void LabSet(int player, string id, int copies)
        {
            if (_state == null || _cards == null || player < 0 || player >= _state.Players.Length) return;
            var card = _cards.ById(id);
            if (card == null) return;
            var p = _state.Players[player];
            var held = 0;
            foreach (var c in p.Cards) if (c == card.Index) held++;
            if (held == copies) return;
            var kept = new System.Collections.Generic.List<int>();
            foreach (var c in p.Cards) if (c != card.Index) kept.Add(c);
            p.Cards = kept.ToArray();
            for (var k = 0; k < copies; k++) _sim.GiveCard(_state, p, card.Index);
            _cards.Recompute(_state);
            _prev = _state.Clone();
        }

        /// <summary>
        /// A bot on the other team (or any bot) holding <paramref name="copies"/> of <paramref name="card"/> checks you:
        /// dashes into you from <paramref name="from"/> units away at <paramref name="speed"/>, from the side you face
        /// (so you see it coming). Returns which player it was (-1: no bot).
        /// </summary>
        internal int LabRam(string card, int copies, float from, float speed)
        {
            var mine = LabMe;
            if (mine < 0 || _state.Players.Length < 2) return -1;
            var me = _state.Players[mine];
            var bot = -1;
            for (var i = 1; i < _state.Players.Length; i++)
                if (i != mine && _state.Players[i].Bot && (bot < 0 || (_state.Players[i].Team != me.Team && _state.Players[bot].Team == me.Team))) bot = i;
            if (bot < 0) return -1;
            if (card != null) LabSet(bot, card, copies);
            var b = _state.Players[bot];
            var dir = me.Facing;
            b.Pos = me.Pos + dir * Fix.FromDecimal((decimal)from);
            b.Vel = -dir * Fix.FromDecimal((decimal)speed);
            b.Facing = -dir;
            b.DashDir = -dir;
            b.DashTime = _sim.T.DashHitTime; // (mid-dash: it lands as a check)
            _prev = _state.Clone();
            return bot;
        }

        private void LabAwake() { Current = this; }

        private void OnDestroy() { if (Current == this) Current = null; }
    }
}
