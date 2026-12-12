using UltraPuck.Core;
using UnityEngine;

namespace UltraPuck.Game
{
    /// <summary>
    /// Editor test scene for the Thruster card (Ultra Puck > Thruster lab): starts free play with bots, hands out the
    /// card, and copies the settings below into the game every frame, so they can be changed in the Inspector while it
    /// plays. Changes made in Play mode are lost when it stops (Unity's rule): note the numbers you like.
    /// </summary>
    public sealed class ThrusterLab : MonoBehaviour
    {
        public enum Aim { AwayFromChecker = 0, WayTheyFace = 1, WayCheckerSkated = 2, Random = 3 }
        public enum Who { Anyone = 0, OnlyOpponents = 1, OnlyTeammates = 2 }
        public enum Bots { SitStill = 2, BumpYou = 1, PlayNormally = 0, ShootAtYou = 3 }

        [Header("The rules (the card)")]
        [Tooltip("How hard the thruster pushes: speed added each second. (Skating tops out near 8, a dash adds 10.)")]
        [Range(0f, 160f)] public float Strength = 88f;
        [Tooltip("How long the thruster burns, in seconds.")]
        [Range(0.1f, 5f)] public float Seconds = 1.2f;
        [Tooltip("How much harder each card past the first pushes (0.5 = +50% a card).")]
        [Range(0f, 2f)] public float PerExtraCard = 0.5f;
        [Tooltip("Which way it pushes when it goes on (a check straps it on).")]
        public Aim Direction = Aim.AwayFromChecker;
        [Tooltip("Stuck to their body: it stays in the same spot next to their wedge and turns as they turn. Off: it keeps pushing one way.")]
        public bool TurnsWithThem = true;
        public Who WhoGetsOne = Who.Anyone;
        [Tooltip("Thruster cards you hold (1-3).")]
        [Range(0, 1)] public int YourCards = 1;

        [Header("The look")]
        [Tooltip("The flame. Empty: the game's own (a copy of Cartoon FX Fire Breath). Drag any effect prefab here to try it.")]
        public GameObject Flame;
        [Range(0.05f, 3f)] public float FlameSize = 0.45f;
        [Tooltip("How far behind the player's edge the flame sits, in player radii.")]
        [Range(-1f, 4f)] public float FlameBehind = 0.9f;
        [Tooltip("How far the fire reaches out behind them (the flames only, not the smoke; 1 as made).")]
        [Range(0.1f, 4f)] public float FlameLength = 1f;
        [Tooltip("How long the smoke trail left behind is (how long its puffs last; 1 as made).")]
        [Range(0.1f, 4f)] public float SmokeLength = 1f;
        [Tooltip("How much smoke (1 as made, 0 none).")]
        [Range(0f, 5f)] public float SmokeAmount = 1f;
        [Tooltip("How fast the flame plays.")]
        [Range(0.1f, 4f)] public float FlameSpeed = 1.4f;
        [Tooltip("Recolour the flame with Flame Tint (off: as made).")]
        public bool TintTheFlame;
        public Color FlameTint = new Color(0.3f, 0.6f, 1f, 1f);
        [Range(0f, 1f)] public float WhooshVolume = 0.5f;

        [Header("The fire's light")]
        [Tooltip("How far the glow on the ice reaches (units; a player is 1 across).")]
        [Range(0f, 8f)] public float GlowSize = 2.23f;
        [Range(0f, 1f)] public float GlowBrightness = 0.535f;
        [Tooltip("How much the glow flickers (0 steady).")]
        [Range(0f, 1f)] public float GlowFlicker = 0.35f;
        [Tooltip("The glow's colour (Flame Tint's instead when Tint The Flame is on).")]
        public Color GlowColour = new Color(1f, 0.55f, 0.18f, 1f);
        [Tooltip("The shadow their body throws from the flame: how far it reaches past them (units).")]
        [Range(0f, 10f)] public float BodyShadowLength = 2.15f;
        [Range(0f, 1f)] public float BodyShadowDarkness = 0.077f;
        [Tooltip("How brightly the side of their body facing the flame is lit.")]
        [Range(0f, 1f)] public float LitSide = 0.504f;

        [Header("The bots")]
        [Range(0, 3)] public int Teammates = 1;
        [Range(0, 3)] public int Opponents = 2;
        public Bots BotsDo = Bots.SitStill;
        [Tooltip("Thruster cards each bot holds (0: none). The bot B sends holds at least one.")]
        [Range(0, 1)] public int BotCards;

        [Header("B: a bot checks you")]
        [Tooltip("How far away it starts (it comes at you from the way you face).")]
        [Range(1.2f, 8f)] public float RamFrom = 3f;
        [Tooltip("How fast it comes. A dash is about 10.")]
        [Range(1f, 20f)] public float RamSpeed = 8f;

        private const string Card = "ultrapuck.thruster";
        private int _rammer = -1;
        private bool _started;
        private float _startAt;
        private object _lastLook;

        private void Start() { _startAt = Time.unscaledTime + 1f; }

        private void Update()
        {
            var game = GameRunner.Current;
            if (game == null) return;
            if (!_started)
            {
                if (Time.unscaledTime < _startAt) return;
                _started = true;
                game.LabStart(Teammates, Opponents, (BotMode)BotsDo);
            }
            var rules = game.LabRules;
            var state = game.LabState;
            if (rules == null || state == null) return;
            rules.ThrustForce = Fix.FromDecimal((decimal)Strength);
            rules.ThrustTime = Fix.FromDecimal((decimal)Seconds);
            rules.ThrustStack = Fix.FromDecimal((decimal)PerExtraCard);
            rules.ThrustAim = (int)Direction;
            rules.ThrustWho = (int)WhoGetsOne;
            rules.ThrustTurns = TurnsWithThem;
            if (state.BotMode != (BotMode)BotsDo) game.LabBots((BotMode)BotsDo);
            // the card: you (player 0) hold YourCards of it, the bots one each if they hold it
            // exact counts, set on whose cards they are: yours (player 0) go with you onto any bot you steer, so you
            // always skate with YourCards (the old top-up counted your own body's stats, which hold the bot's cards
            // while you steer one, and piled copies onto you every frame); the bots BotCards each, the one B sent
            // at least one
            for (var i = 0; i < state.Players.Length; i++)
                game.LabSet(i, Card, i == 0 ? YourCards : i == _rammer ? Mathf.Max(1, BotCards) : BotCards);

            // B: a bot (holding the card) charges into you, to feel a thruster go on
            var kb = UnityEngine.InputSystem.Keyboard.current;
            if (kb != null && kb.bKey.wasPressedThisFrame) _rammer = game.LabRam(Card, Mathf.Max(1, BotCards), RamFrom, RamSpeed);

            ThrusterLook.Prefab = Flame;
            ThrusterLook.Scale = FlameSize;
            ThrusterLook.Behind = FlameBehind;
            ThrusterLook.Speed = FlameSpeed;
            ThrusterLook.SmokeLength = SmokeLength;
            ThrusterLook.Tint = FlameTint;
            ThrusterLook.Tinted = TintTheFlame;
            ThrusterLook.SmokeAmount = SmokeAmount;
            ThrusterLook.FlameLength = FlameLength;
            ThrusterLook.Volume = WhooshVolume;
            ThrusterLook.GlowSize = GlowSize;
            ThrusterLook.GlowBrightness = GlowBrightness;
            ThrusterLook.GlowFlicker = GlowFlicker;
            ThrusterLook.GlowColour = GlowColour;
            ThrusterLook.CastLength = BodyShadowLength;
            ThrusterLook.CastDarkness = BodyShadowDarkness;
            ThrusterLook.RimBrightness = LitSide;
            var look = (Flame, FlameSize, FlameBehind, FlameSpeed, FlameTint, SmokeLength, SmokeAmount, TintTheFlame, FlameLength);
            if (_lastLook == null || !_lastLook.Equals(look)) { _lastLook = look; ThrusterLook.Version++; }
        }

        private void OnGUI()
        {
            GUI.Label(new Rect(10f, Screen.height - 30f, 900f, 24f),
                "Thruster lab: B makes a bot check you. Change the settings on the \"Thruster lab\" object in the Inspector while it plays (they reset when Play stops).");
        }
    }
}
