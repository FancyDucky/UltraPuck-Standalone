using UltraPuck.Core;
using UnityEngine;
using UnityEngine.InputSystem;

namespace UltraPuck.Game
{
    /// <summary>
    /// Text on screen: the lobby (main menu), the score and match messages. Everything scales with the window and
    /// the UI size setting (in Settings, or [ and ] on the keyboard).
    /// </summary>
    internal sealed class Hud : MonoBehaviour
    {
        private bool _lobby, _free, _covered;
        /// <summary>A line under the score (online: waiting, or a desync warning), or null.</summary>
        public string Banner;
        /// <summary>Online: "Ping N ms", drawn small in the top-left under the FPS and speed (null: none).</summary>
        public string Ping;
        private LocalPlayers _local;
        private GameState _state;
        private Simulation _sim;
        private string _error;

        /// <summary>A name floating over a player (filled in by GameRunner each frame).</summary>
        /// <summary>A name over a player; <see cref="Mine"/>: someone playing on this PC (rings close in on them at the kick-off).</summary>
        public struct Tag { public Vector3 World; public string Name; public int Team; public int Owner; public bool Mine; }
        public readonly System.Collections.Generic.List<Tag> Tags = new System.Collections.Generic.List<Tag>();
        /// <summary>
        /// What a name tag shouldn't hide: each player (x, y, radius, player number) and the puck (player number -1),
        /// in the world. A tag over any of them (but its own player) fades out.
        /// </summary>
        public readonly System.Collections.Generic.List<Vector4> Under = new System.Collections.Generic.List<Vector4>();

        /// <summary>RAGE: a meter under a player (only the card holder's own, on their own screen).</summary>
        public struct RageBar { public Vector3 World; public float Raging, Cooling; }

        /// <summary>A knock-out: the blast bursting in from the edge of the screen the way they flew out (lasts about a second).</summary>
        public sealed class Blast { public Vector2 World, Dir; public Color Colour; public float At; public int Seed; }
        public readonly System.Collections.Generic.List<Blast> Blasts = new System.Collections.Generic.List<Blast>();
        /// <summary>Crit Glasses: "CRIT!" popping up where a crit landed (<see cref="At"/>: Clock.Now when it did).</summary>
        public sealed class CritPop { public Vector2 World; public float At; }
        public readonly System.Collections.Generic.List<CritPop> Crits = new System.Collections.Generic.List<CritPop>();

        /// <summary>A respawn: a pillar of light in the team's colour round the player (<see cref="Pillar.T"/> 0 .. 1 through it).</summary>
        public struct Pillar { public Vector3 World; public float Radius, T; public Color Colour; }
        public readonly System.Collections.Generic.List<Pillar> Pillars = new System.Collections.Generic.List<Pillar>();

        /// <summary>Seconds until a player on this PC who was knocked out comes back (0: nobody's out).</summary>
        public float OutCountdown;
        public readonly System.Collections.Generic.List<RageBar> Rages = new System.Collections.Generic.List<RageBar>();
        private readonly System.Collections.Generic.Dictionary<int, float> _tagAlpha = new System.Collections.Generic.Dictionary<int, float>();
        private float _tagsAt;
        private const float TagFaded = 0.22f, TagFull = 0.85f, TagFadeSpeed = 8f;
        public Camera Cam;
        /// <summary>The local lobby: the rink being played on (null when there's only one).</summary>
        public string MapName;
        /// <summary>A goal replay is on screen (and whether A skips it, and whether it's in slow motion right now).</summary>
        public bool Replay, ReplaySkippable, ReplaySlow;
        /// <summary>
        /// The end of a match that ran out of time: its last goal shown again after the confetti (<see cref="Replay"/>
        /// while it plays, skipped with a press on this PC), and the match's stats held back until it's over.
        /// </summary>
        public bool FinalReplay, HoldStats;
        /// <summary>Where the replay on screen has the puck and the players (world units): the scorer's banner fades while any is under it.</summary>
        public readonly System.Collections.Generic.List<Vector2> ReplayWorld = new System.Collections.Generic.List<Vector2>();
        private float _bannerFade = 1f;

        /// <summary>The scorer's banner: see-through while the puck or a player in the replay is underneath it.</summary>
        private float BannerAlpha(Rect banner)
        {
            var covered = false;
            if (Cam != null && Event.current != null && Event.current.type == EventType.Repaint)
            {
                var k = Screen.height / Ui.H;
                var near = new Rect(banner.x - 40f, banner.y - 40f, banner.width + 80f, banner.height + 80f);
                foreach (var wp in ReplayWorld)
                {
                    var sp = Cam.WorldToScreenPoint(new Vector3(wp.x, wp.y, 0f));
                    if (sp.z < 0f) continue;
                    if (near.Contains(new Vector2(sp.x / k, (Screen.height - sp.y) / k))) { covered = true; break; }
                }
                _bannerFade = Mathf.MoveTowards(_bannerFade, covered ? 0.18f : 1f, Time.unscaledDeltaTime * (covered ? 6f : 3f));
            }
            return _bannerFade;
        }
        /// <summary>Full-screen wipe into / out of a goal replay (drawn on top of the match).</summary>
        public ReplayTransition Wipe;
        /// <summary>A player's name (for the corner card list).</summary>
        public System.Func<int, string> PlayerName;
        /// <summary>The name of a player's own seat (the person, even while they steer a bot): for goals and stats.</summary>
        public System.Func<int, string> SeatName;
        /// <summary>A player's Profile look (for their replay banner) and symbol.</summary>
        public System.Func<int, int> StyleOf, SymbolOf, ColoursOf;
        /// <summary>A player's Steam profile picture (null: none), shown on their banner instead of their symbol.</summary>
        public System.Func<int, Texture> PictureOf;
        /// <summary>A card's picture by its art id (the card screen's, already loaded), for the corner card list.</summary>
        public System.Func<string, Texture> CardArt;
        /// <summary>A card's foreground layer ("&lt;art&gt;.fg.png", drawn over its picture), or null.</summary>
        public System.Func<string, Texture> CardFg;
        /// <summary>After the match: 0 no replay to save, 1 one to save, 2 saved.</summary>
        public int ReplaySave;
        /// <summary>The match is someone else's online game: at the end only they can play again, and Back leaves it.</summary>
        public bool GameOverGuest;
        /// <summary>Draw a mouse reticle (keyboard players aiming with the mouse).</summary>
        public bool Reticle;
        /// <summary>When play last began after a countdown (for the START banner).</summary>
        public float StartAt = -10f;
        /// <summary>When the goal on show was scored (for its banner's animation), and which score it was.</summary>
        private float _goalAt = -10f;
        private int _goalKey = -1;

        /// <summary>The countdown's "START!" gold: the goal banner is the same.</summary>
        private static readonly Color Gold = new Color(1f, 0.85f, 0.25f);
        /// <summary>View / Tab is held in a match: the scoreboard (everyone's cards and stats) is up.</summary>
        public bool Board;
        /// <summary>View / Tab is held while picking a card: the corner card lists over the card screen.</summary>
        public bool PickBoard;

        private float _fpsTimer;
        private int _fpsFrames, _fpsShown;
        /// <summary>The player whose speed Show speed shows (this PC's first player; -1: none), and the number shown.</summary>
        public int SpeedPlayer = -1;
        /// <summary>Screenshot runs: FPS and speed shown without touching the player's settings.</summary>
        public static bool ShotOverlay;
        private int _speedShown = -1;
        private float _speedTimer;
        private GUIStyle _fpsStyle;

        /// <param name="covered">A menu or the card screen is up: keep the score and messages out of the way.</param>
        public void Show(bool lobby, bool free, LocalPlayers local, GameState state, Simulation sim, string error, bool covered)
        {
            _lobby = lobby; _free = free; _local = local; _state = state; _sim = sim; _error = error; _covered = covered;
            var kb = Keyboard.current;
            if (kb != null && !Menus.Typing && !LocalPlayers.Blocked && (kb.leftBracketKey.wasPressedThisFrame || kb.rightBracketKey.wasPressedThisFrame))
                Settings.UiScale += kb.rightBracketKey.wasPressedThisFrame ? 0.1f : -0.1f;
            // count once per Update (OnGUI runs more than once a frame)
            if (Settings.ShowFps || ShotOverlay)
            {
                _fpsFrames++;
                _fpsTimer += Clock.Dt;
                if (_fpsTimer >= 0.4f)
                {
                    _fpsShown = Mathf.RoundToInt(_fpsFrames / _fpsTimer);
                    _fpsFrames = 0;
                    _fpsTimer = 0f;
                }
            }
            // Show speed: a few times a second, so the number can be read (a unit is a metre: km/h is 3.6 times units a second)
            _speedTimer += Clock.Dt;
            if (!(Settings.ShowSpeed || ShotOverlay) || state == null || SpeedPlayer < 0 || SpeedPlayer >= state.Players.Length || state.Players[SpeedPlayer].OutTime.Raw > 0) _speedShown = -1;
            else if (_speedTimer >= 0.1f || _speedShown < 0)
            {
                _speedTimer = 0f;
                _speedShown = Mathf.RoundToInt((float)state.Players[SpeedPlayer].Vel.Length.ToDouble() * 3.6f);
            }
        }

        /// <summary>Someone here lost their controller: who, and how to take them back (press any button on a controller).</summary>
        private void ControllerLost(float w)
        {
            if (_local == null) return;
            var i = _local.FirstWaiting();
            if (_local.Guessing)
            {
                // it can't always tell whose controller came back: how to put it right
                var g = new Rect(w / 2f - 330f, i < 0 ? 100f : 172f, 660f, 36f);
                Ui.Box(g, new Color(0.04f, 0.06f, 0.1f, 0.88f), 10f);
                Ui.Label(g, "Moving the wrong player? Press View / Select on your controller to switch", Ui.Font(16, true, TextAnchor.MiddleCenter), Color.white);
            }
            if (i < 0) return;
            var s = _local.Slots[i];
            var name = string.IsNullOrEmpty(s.Name) ? "P" + (i + 1) : s.Name;
            var pulse = 0.85f + 0.15f * Mathf.Sin(Time.unscaledTime * 4f);
            var r = new Rect(w / 2f - 330f, 100f, 660f, 66f); // (under the score and the clock)
            Ui.Box(r, new Color(0.12f, 0.03f, 0.03f, 0.88f), 12f);
            Ui.Box(new Rect(r.x, r.y, 6f, r.height), new Color(1f, 0.35f, 0.3f, pulse), 3f);
            Ui.Label(new Rect(r.x, r.y + 6f, r.width, 28f), name + "'s controller disconnected", Ui.Font(20, true, TextAnchor.MiddleCenter), new Color(1f, 0.85f, 0.82f, 1f));
            Ui.Label(new Rect(r.x, r.y + 34f, r.width, 24f), "Press any button on a controller to take " + name + " back", Ui.Font(16, false, TextAnchor.MiddleCenter), new Color(1f, 1f, 1f, 0.8f * pulse));
        }

        private void OnGUI()
        {
            if (CardScreen.GridUp) return; // (a menu's card grid has the screen)
            // over the card screen (depth 5) while it shows the card lists (the hand stays bright: its cards show
            // how many of each you have meanwhile, see CardScreen.ShowCounts)
            var pickBoard = PickBoard && _state != null && _sim != null && !_lobby && string.IsNullOrEmpty(_error);
            GUI.depth = pickBoard ? 2 : 10;
            Ui.Begin();
            float w = Ui.W, h = Ui.H;
            if (pickBoard)
            {
                // everyone's cards down the sides (as in a match)
                CornerCards(h, true);
                return;
            }
            DrawFps();
            ControllerLost(w);
            if (!string.IsNullOrEmpty(_error)) { Ui.Label(new Rect(0, h / 2 - 40, w, 80), _error, Ui.Font(24, true, TextAnchor.MiddleCenter), Color.white); return; }
            if (_lobby) { if (!_covered) Lobby(w, h); return; }
            if (Reticle) DrawReticle();
            if (_state == null || _covered) return;
            Pillars_();
            NameTags();
            RageMeters();
            Blasts_();
            CritPops();
            SmashPops();
            OutCountdown_(w, h);
            // holding the scoreboard button brings up the corner card list too (whatever the setting); let go and it goes
            if (Board && _state.Phase != Phase.GameOver) { Scoreboard(w, h); CornerCards(h, true); return; }
            CornerCards(h);
            SmashMeters(w, h);

            // score: team name, symbol and colour, so it reads without relying on colour
            var score = Palette.TeamName(0) + "    " + _state.Score[0] + "   :   " + _state.Score[1] + "    " + Palette.TeamName(1);
            Ui.Box(new Rect(w / 2 - 230, 12, 460, 50), new Color(0f, 0f, 0f, 0.55f), 14f);
            Ui.Swatch(new Rect(w / 2 - 216, 24, 26, 26), 0);
            Ui.Swatch(new Rect(w / 2 + 190, 24, 26, 26), 1);
            Ui.Label(new Rect(w / 2 - 190, 12, 380, 50), score, Ui.Font(23, true, TextAnchor.MiddleCenter), Color.white);
            // a timed match: the clock under the score (overtime: next goal wins)
            if (_sim != null && _sim.T.TimeLimit > Fix.Zero && !_free)
            {
                var left = Mathf.CeilToInt(_state.Clock.ToFloat());
                var clock = _state.Overtime ? "OVERTIME  ·  next goal wins" : (left / 60) + ":" + (left % 60).ToString("00");
                var hurry = !_state.Overtime && left <= 10;
                Ui.Box(new Rect(w / 2 - 110, 64, 220, 30), new Color(0f, 0f, 0f, 0.55f), 10f);
                Ui.Label(new Rect(w / 2 - 110, 64, 220, 30), clock, Ui.Font(18, true, TextAnchor.MiddleCenter), hurry || _state.Overtime ? new Color(1f, 0.55f, 0.45f) : Color.white);
            }

            if (!string.IsNullOrEmpty(Banner))
            {
                var warn = Banner.StartsWith("Desync") || Banner.StartsWith("Waiting");
                Ui.Label(new Rect(0, 64, w, 26), Banner, Ui.Font(15, warn, TextAnchor.MiddleCenter), warn ? new Color(1f, 0.6f, 0.5f) : new Color(1f, 1f, 1f, 0.5f));
            }

            if (_free)
            {
                Ui.Label(new Rect(0, 64, w, 26), "FREE PLAY", Ui.Font(15, true, TextAnchor.MiddleCenter), new Color(1f, 1f, 1f, 0.55f));
            }

            var big = Ui.Font(46, true, TextAnchor.MiddleCenter);
            if (_state.Paused)
            {
                // online: the host has paused (they see their own menu; everyone else sees this)
                Ui.Box(new Rect(0, 0, w, h), new Color(0f, 0f, 0f, 0.35f), 0f);
                Ui.Label(new Rect(0, h * 0.4f - 40f, w, 70), "Paused", big, Color.white);
                Ui.Label(new Rect(0, h * 0.4f + 26f, w, 30), "The host paused the game", Ui.Font(20, false, TextAnchor.MiddleCenter), new Color(1f, 1f, 1f, 0.7f));
            }
            switch (_state.Phase)
            {
                case Phase.Countdown:
                    // after a card pick the countdown waits while the cards leave: nothing shown until it starts
                    if (!_free && (_sim == null || _state.PhaseTime <= _sim.T.CountdownTime))
                    {
                        // 3, 2, 1: each number pops in big and shrinks back as its second runs out
                        var left = _state.PhaseTime.ToFloat();
                        var n = Mathf.Max(1, Mathf.CeilToInt(left - 0.001f));
                        var part = Mathf.Clamp01(n - left); // 0 as the number appears, 1 as it ends
                        var size = Mathf.RoundToInt(Mathf.Lerp(120f, 84f, Ui.EaseOut(part / 0.35f)));
                        var a = 1f - Mathf.Clamp01((part - 0.8f) / 0.2f) * 0.6f;
                        Ui.Label(new Rect(0, h * 0.28f - 40f, w, 140), n.ToString(), Ui.Font(size, true, TextAnchor.MiddleCenter), new Color(1f, 1f, 1f, a));
                        Ui.Label(new Rect(0, h * 0.28f + 96f, w, 40), _state.Score[0] + _state.Score[1] == 0 ? "Get ready" : "Face-off", Ui.Font(24, true, TextAnchor.MiddleCenter), new Color(1f, 1f, 1f, 0.75f));
                    }
                    break;
                case Phase.Play:
                    if (!_free && Clock.Now - StartAt < 0.9f)
                    {
                        // START: pops in big and fades out
                        var age = Clock.Now - StartAt;
                        var size = Mathf.RoundToInt(Mathf.Lerp(130f, 96f, Ui.EaseOut(age / 0.3f)));
                        var a = 1f - Mathf.Clamp01((age - 0.55f) / 0.35f);
                        Ui.Label(new Rect(0, h * 0.28f - 40f, w, 140), "START!", Ui.Font(size, true, TextAnchor.MiddleCenter), new Color(Gold.r, Gold.g, Gold.b, a));
                    }
                    break;
                case Phase.Scored:
                    if (Replay) ReplayOverlay(w, h);
                    else
                    {
                        GoalBanner(w, h);
                    }
                    break;
                case Phase.GameOver:
                    if (Replay) ReplayOverlay(w, h);
                    else if (!HoldStats) MatchStats(w, h, big);
                    break;
            }
            if (Wipe != null && Wipe.Active) Wipe.Draw();
        }

        /// <summary>A goal shown again: the REPLAY badge, who scored, and how to skip it.</summary>
        private void ReplayOverlay(float w, float h)
        {
                    {
                        // a "REPLAY" badge that pulses, and a bar top and bottom like a broadcast
                        Ui.Box(new Rect(0, 0, w, 10), new Color(0f, 0f, 0f, 0.6f), 0f);
                        Ui.Box(new Rect(0, h - 10, w, 10), new Color(0f, 0f, 0f, 0.6f), 0f);
                        var pulse = 0.7f + 0.3f * Mathf.Sin(Clock.Now * 6f);
                        Ui.Box(new Rect(24, 80, 150, 40), new Color(0.85f, 0.15f, 0.15f, 0.9f * pulse), 8f);
                        Ui.Label(new Rect(24, 80, 150, 40), "REPLAY", Ui.Font(22, true, TextAnchor.MiddleCenter), Color.white);
                        if (ReplaySlow) Ui.Label(new Rect(184, 80, 300, 40), "slow motion", Ui.Font(17, false), new Color(1f, 1f, 1f, 0.7f));
                        // who scored (on their banner), and who set it up
                        if (!ScorerCard(w, h, 1f))
                        {
                            var line = GoalLine();
                            if (line != null)
                            {
                                // a backdrop just big enough for the names
                                var style = Ui.Font(16, true);
                                var tw = style.CalcSize(new GUIContent(line)).x;
                                Ui.Box(new Rect(24, 128, tw + 30f, 30), new Color(0f, 0f, 0f, 0.55f), 7f);
                                Ui.Box(new Rect(24, 128, 5, 30), Palette.Team(_state.LastScorer), 2.5f);
                                Ui.Label(new Rect(38, 128, tw + 10f, 30), line, style, Color.white);
                            }
                        }
                        if (ReplaySkippable && FinalReplay) Glyphs.Hint(new Rect(24, h - 50, 500, 28), "{shoot} Skip", 16, new Color(1f, 1f, 1f, 0.75f), TextAnchor.MiddleLeft);
                        else if (ReplaySkippable)
                        {
                            // everyone has to want to skip it (bots always do)
                            int votes = 0, people = 0;
                            foreach (var p in _state.Players) { if (p.Bot) continue; people++; if (p.SkipVote) votes++; }
                            Glyphs.Hint(new Rect(24, h - 50, 500, 28), "{shoot} Skip" + (people > 1 ? "   " + votes + " / " + people : votes > 0 ? "   skipping" : ""), 16, new Color(1f, 1f, 1f, 0.75f), TextAnchor.MiddleLeft);
                        }
                    }
        }

        private void Lobby(float w, float h)
        {
            Ui.Box(new Rect(w / 2 - 370, 30, 740, 214), Ui.Panel, 22f);
            Ui.Label(new Rect(0, 44, w, 60), "ULTRA PUCK", Ui.Font(50, true, TextAnchor.MiddleCenter), Color.white);
            var small = Ui.Font(18, false, TextAnchor.MiddleCenter);
            Glyphs.Hint(new Rect(0, 106, w, 28), "{join} Join   (up to " + LocalPlayers.MaxPlayers + " players)", 18, Ui.Text);
            Glyphs.Hint(new Rect(0, 134, w, 28), "{side} Pick a side      {leave} Leave your seat      Hold {leave} Main menu", 18, Ui.TextDim);
            if (_local.Slots.Count > 0) Glyphs.Hint(new Rect(0, 162, w, 28), "{start} Play a match  (first to " + (_sim != null && _sim.T.GoalsToWin > 0 ? _sim.T.GoalsToWin : 5) + ", cards after every goal)", 18, Ui.Text);
            else Ui.Label(new Rect(0, 162, w, 28), "Waiting for players...", small, Ui.Text);
            Glyphs.Hint(new Rect(0, 190, w, 28), "{freeplay} Free play      {settings} Settings" + (MapName != null ? "      {tabs} Rink: " + MapName : ""), 18, Ui.Text);
            LeavingBar(new Rect(w / 2 - 150, 252, 300, 26), _local.NobodyLeaving, "Back to the main menu");

            var y = h - 104 - _local.Slots.Count * 36;
            if (_local.Slots.Count > 0) Ui.Box(new Rect(w / 2 - 270, y - 12, 540, _local.Slots.Count * 36 + 22), new Color(0f, 0f, 0f, 0.55f), 14f);
            for (var i = 0; i < _local.Slots.Count; i++)
            {
                var s = _local.Slots[i];
                Ui.Swatch(new Rect(w / 2 - 252, y + i * 36 + 5, 24, 24), s.Team);
                Ui.Label(new Rect(w / 2 - 216, y + i * 36, 460, 34), "P" + (i + 1) + "   " + NameOf(i, s) + "   ·   " + Palette.TeamName(s.Team), Ui.Font(18), Color.white);
            }

            Glyphs.Hint(new Rect(0, h - 40, w, 28),
                "{move} Move    {aim} Aim    {shoot} Shoot / check    {charge} Charge / brake    {utility} Utility" + (InputMode.Pad ? "" : "      [ ] UI size"),
                16, new Color(1f, 1f, 1f, 0.7f));
        }

        /// <summary>The name shown for a local lobby seat: yours for the first person, then P2, P3... (not the controller's model).</summary>
        private string NameOf(int i, LocalPlayers.Slot s)
        {
            if (s.Demo) return string.IsNullOrEmpty(s.Name) ? "Bot" : s.Name;
            for (var k = 0; k < i; k++) if (!_local.Slots[k].Demo) return "Guest";
            return Settings.PlayerName;
        }

        /// <summary>"Goal: Sam  ·  Assist: Alex" for the last goal, or null (an own goal).</summary>
        /// <summary>
        /// "Name Scored!" (or "Red Team Scored!" for an own goal) in the START gold: slams in big with a bounce and a
        /// tilt, then keeps a gentle pulse and sway. The assist underneath.
        /// </summary>
        private void GoalBanner(float w, float h)
        {
            var key = _state.Score[0] * 1000 + _state.Score[1];
            if (key != _goalKey) { _goalKey = key; _goalAt = Clock.Now; }
            var age = Clock.Now - _goalAt;
            var by = _state.LastGoalBy;
            var who = by >= 0 && by < _state.Players.Length && SeatName != null ? SeatName(by) : Palette.TeamName(_state.LastScorer) + " Team";
            var text = who + " Scored!";
            // in: from huge and see-through down past its size and back (a slam); then a slow pulse
            var pop = Ui.EaseOutBack(age / 0.45f);
            var scale = Mathf.LerpUnclamped(2.2f, 1f, pop) * (1f + 0.04f * Mathf.Sin(age * 5f) * Mathf.Clamp01((age - 0.45f) * 3f));
            // (a long name: smaller, so it still fits across the screen once it's settled)
            var fit = Mathf.Min(1f, w * 0.9f / Mathf.Max(1f, Ui.Font(104, true, TextAnchor.MiddleCenter).CalcSize(new GUIContent(text)).x));
            var size = Mathf.Clamp(Mathf.RoundToInt(104f * fit * scale), 20, 300);
            var a = Mathf.Clamp01(age / 0.15f);
            var tilt = Mathf.Lerp(-12f, 0f, Ui.EaseOut(age / 0.5f)) + 2.5f * Mathf.Sin(age * 3.2f) * Mathf.Clamp01((age - 0.5f) * 2f);
            var centre = new Vector2(w / 2f, h * 0.3f);
            var keep = GUI.matrix;
            GUIUtility.RotateAroundPivot(tilt, centre);
            Ui.Label(new Rect(0, centre.y - 90f, w, 180f), text, Ui.Font(size, true, TextAnchor.MiddleCenter), new Color(Gold.r, Gold.g, Gold.b, a));
            GUI.matrix = keep;
            var assist = _state.LastAssist;
            if (assist >= 0 && assist < _state.Players.Length && SeatName != null)
            {
                var b = Mathf.Clamp01((age - 0.4f) / 0.3f);
                Ui.Label(new Rect(0, centre.y + 70f, w, 40), "Assist: " + SeatName(assist), Ui.Font(24, true, TextAnchor.MiddleCenter), new Color(1f, 1f, 1f, b));
            }
        }

        /// <summary>
        /// The scorer's replay banner (their Profile look) along the bottom left: their name, "GOAL", and the assist.
        /// False if there's no scorer to show (an own goal).
        /// </summary>
        private bool ScorerCard(float w, float h, float a)
        {
            if (_state == null || SeatName == null) return false;
            var by = _state.LastGoalBy;
            if (by < 0 || by >= _state.Players.Length) return false;
            if (a <= 0f) return true;
            var look = StyleOf != null ? StyleOf(by) : 0;
            var assist = _state.LastAssist;
            var below = assist >= 0 && assist < _state.Players.Length ? "Assist: " + SeatName(assist) : null;
            // centred along the bottom, above the skip hint
            var bw = Mathf.Min(330f, w - 48f);
            // (a unit is a metre: km/h is 3.6 times units a second)
            var kmh = Mathf.RoundToInt(_state.LastGoalSpeed.ToFloat() * 3.6f);
            var at = new Rect(w / 2f - bw / 2f, h - 118f, bw, 52f);
            if (Replay) a *= BannerAlpha(at);
            Banners.Draw(at, Cosmetics.Banner(look), Cosmetics.BannerTintFor(look, ColoursOf != null ? ColoursOf(by) : 0), _state.Players[by].Team, SeatName(by), Cosmetics.Title(look), below, a,
                SymbolOf != null ? SymbolOf(by) : -1, PictureOf != null ? PictureOf(by) : null, kmh);
            return true;
        }

        private string GoalLine()
        {
            if (_state == null || SeatName == null) return null;
            var by = _state.LastGoalBy;
            if (by < 0 || by >= _state.Players.Length) return null;
            var line = "Goal: " + SeatName(by);
            var a = _state.LastAssist;
            if (a >= 0 && a < _state.Players.Length) line += "   ·   Assist: " + SeatName(a);
            return line;
        }

        /// <summary>How much a player did, for MVP (and the least useful player): goals count most.</summary>
        private static int Rating(PlayerState p) { return p.Goals * 3 + p.Assists * 2 + p.Saves * 2 + p.Bumps; }

        /// <summary>After the match: who won, then everyone's goals, assists, saves and checks, the MVP and the least useful player.</summary>
        private void MatchStats(float w, float h, GUIStyle big)
        {
            var n = _state.Players.Length;
            const float rowH = 34f;
            var pw = Mathf.Min(880f, w - 40f);
            var ph = 212f + n * rowH;
            var x = w / 2f - pw / 2f;
            var y = Mathf.Max(70f, h / 2f - ph / 2f);
            Ui.Box(new Rect(x, y, pw, ph), Ui.Panel, 20f);
            Ui.Label(new Rect(x, y + 10f, pw, 64f), Palette.TeamName(_state.LastScorer) + " wins!", big, Palette.Team(_state.LastScorer));
            Ui.Label(new Rect(x, y + 66f, pw, 26f), _state.Score[0] + "  :  " + _state.Score[1], Ui.Font(20, true, TextAnchor.MiddleCenter), Ui.TextDim);

            // MVP: the best rating (more goals breaks a tie); the least useful: the lowest, if it isn't the MVP
            int mvp = -1, worst = -1;
            for (var i = 0; i < n; i++)
            {
                var p = _state.Players[i];
                if (mvp < 0 || Rating(p) > Rating(_state.Players[mvp]) || (Rating(p) == Rating(_state.Players[mvp]) && p.Goals > _state.Players[mvp].Goals)) mvp = i;
                if (worst < 0 || Rating(p) < Rating(_state.Players[worst])) worst = i;
            }
            if (worst == mvp || n < 2) worst = -1;

            // the table: the winners first, then the others
            string[] heads = { "Goals", "Assists", "Saves", "Bumps", "Points" };
            var colW = 76f;
            var cols = x + pw - 30f - colW * heads.Length;
            var ty = y + 104f;
            // own copies: Ui.Font hands out one shared style per size, and other labels change its alignment
            var head = new GUIStyle(Ui.Font(14, true, TextAnchor.MiddleCenter));
            for (var c = 0; c < heads.Length; c++) Ui.Label(new Rect(cols + c * colW, ty, colW, 24f), heads[c], head, c == heads.Length - 1 ? Ui.Text : Ui.TextDim);
            ty += 28f;
            var order = new System.Collections.Generic.List<int>();
            var win = _state.LastScorer < 0 ? 0 : _state.LastScorer;
            for (var pass = 0; pass < 2; pass++)
                for (var i = 0; i < n; i++) if ((_state.Players[i].Team == win) == (pass == 0)) order.Add(i);
            var cell = new GUIStyle(Ui.Font(18, true, TextAnchor.MiddleCenter));
            foreach (var i in order)
            {
                var p = _state.Players[i];
                var r = new Rect(x + 20f, ty, pw - 40f, rowH - 4f);
                Ui.Box(r, new Color(1f, 1f, 1f, 0.05f), 8f);
                Ui.Box(new Rect(r.x, r.y, 6f, r.height), Palette.Team(p.Team), 3f);
                var name = SeatName != null ? SeatName(i) : "P" + (i + 1);
                Ui.Label(new Rect(r.x + 18f, r.y, 220f, r.height), name, Ui.Font(18, true), Color.white);
                if (i == mvp) Badge(new Rect(r.x + 240f, r.y + 4f, 64f, r.height - 8f), "MVP", new Color(0.95f, 0.75f, 0.2f), new Color(0.15f, 0.1f, 0f));
                else if (i == worst) Badge(new Rect(r.x + 240f, r.y + 4f, 140f, r.height - 8f), "Tried their best", new Color(0.45f, 0.47f, 0.52f), Color.white);
                int[] v = { p.Goals, p.Assists, p.Saves, p.Bumps, Rating(p) };
                for (var c = 0; c < v.Length; c++) Ui.Label(new Rect(cols + c * colW, r.y, colW, r.height), v[c].ToString(), cell, v[c] > 0 ? Color.white : new Color(1f, 1f, 1f, 0.35f));
                ty += rowH;
            }
            Ui.Label(new Rect(x, ty + 2f, pw, 20f), "Points: goal 3, assist 2, save 2, bump 1", Ui.Font(12, false, TextAnchor.MiddleCenter), new Color(1f, 1f, 1f, 0.35f));
            var save = ReplaySave == 1 ? "      {savereplay} Save replay" : ReplaySave == 2 ? "      Replay saved" : "";
            Glyphs.Hint(new Rect(x, y + ph - 46f, pw, 34f), GameOverGuest ? "{back} Leave game" + save : "{start} Play again" + save + "      {back} Back to lobby", 18, Ui.TextDim);
        }

        private static void Badge(Rect r, string text, Color bg, Color fg)
        {
            Ui.Box(r, bg, r.height / 2f);
            Ui.Label(r, text, Ui.Font(13, true, TextAnchor.MiddleCenter), fg, false);
        }

        /// <summary>A bar that fills while B / Escape is held to leave: always in the top-left corner (only its size comes from <paramref name="r"/>).</summary>
        /// <summary>Screenshots only: show the leaving bar this full.</summary>
        public static float ShotLeaving;

        public static void LeavingBar(Rect r, float t, string what)
        {
            t = Mathf.Max(t, ShotLeaving);
            if (t <= 0.02f) return;
            r = new Rect(20f, 20f, r.width, r.height);
            Ui.Box(r, new Color(0f, 0f, 0f, 0.6f), r.height / 2f);
            Ui.Box(new Rect(r.x, r.y, r.width * Mathf.Clamp01(t), r.height), new Color(0.9f, 0.3f, 0.3f, 0.8f), r.height / 2f);
            Ui.Label(r, what + "...", Ui.Font(14, true, TextAnchor.MiddleCenter), Color.white);
        }

        /// <summary>While View / Tab is held: the score, and everyone's cards and stats so far, team by team.</summary>
        private void Scoreboard(float w, float h)
        {
            var n = _state.Players.Length;
            // near the top (the score bar is hidden meanwhile), so the corner cards below stay clear of it; rows a
            // little tighter with many players
            var rowH = n > 6 ? 34f : n > 4 ? 38f : 44f;
            var pw = Mathf.Min(900f, w - 40f);
            var ph = 120f + n * rowH + 8f;
            var x = w / 2f - pw / 2f;
            var y = 20f;
            Ui.Box(new Rect(x, y, pw, ph), new Color(0.07f, 0.075f, 0.09f, 0.94f), 18f);
            // the score, in the teams' colours
            var big = Ui.Font(34, true, TextAnchor.MiddleCenter);
            Ui.Label(new Rect(x, y + 12f, pw / 2f - 40f, 50f), Palette.TeamName(0) + "  " + _state.Score[0], new GUIStyle(big) { alignment = TextAnchor.MiddleRight }, Palette.Team(0));
            Ui.Label(new Rect(x + pw / 2f - 40f, y + 12f, 80f, 50f), ":", big, Color.white);
            Ui.Label(new Rect(x + pw / 2f + 40f, y + 12f, pw / 2f - 40f, 50f), _state.Score[1] + "  " + Palette.TeamName(1), new GUIStyle(big) { alignment = TextAnchor.MiddleLeft }, Palette.Team(1));

            string[] heads = { "Goals", "Assists", "Saves", "Bumps", "Points" };
            const float colW = 70f;
            var cols = x + pw - 26f - colW * heads.Length;
            var ty = y + 74f;
            var head = new GUIStyle(Ui.Font(13, true, TextAnchor.MiddleCenter));
            for (var c = 0; c < heads.Length; c++) Ui.Label(new Rect(cols + c * colW, ty, colW, 22f), heads[c], head, c == heads.Length - 1 ? Ui.Text : Ui.TextDim);
            ty += 26f;
            var cell = new GUIStyle(Ui.Font(18, true, TextAnchor.MiddleCenter));
            for (var team = 0; team < 2; team++)
                for (var i = 0; i < n; i++)
                {
                    var p = _state.Players[i];
                    if (p.Team != team) continue;
                    var r = new Rect(x + 18f, ty, pw - 36f, rowH - 6f);
                    Ui.Box(r, new Color(1f, 1f, 1f, 0.05f), 8f);
                    Ui.Box(new Rect(r.x, r.y, 5f, r.height), Palette.Team(p.Team), 2.5f);
                    var name = SeatName != null ? SeatName(i) : "P" + (i + 1);
                    // their title (Profile) under the name
                    var title = StyleOf != null ? Cosmetics.Title(StyleOf(i)) : 0;
                    if (title > 0)
                    {
                        Ui.Label(new Rect(r.x + 16f, r.y + 1f, cols - r.x - 24f, 22f), name, Ui.Font(17, true), Color.white);
                        Cosmetics.DrawTitle(new Rect(r.x + 16f, r.y + 21f, cols - r.x - 24f, 14f), title, 11, TextAnchor.MiddleLeft, 1f);
                    }
                    else Ui.Label(new Rect(r.x + 16f, r.y, cols - r.x - 24f, r.height), name, Ui.Font(17, true), Color.white);
                    int[] v = { p.Goals, p.Assists, p.Saves, p.Bumps, Rating(p) };
                    for (var c = 0; c < v.Length; c++) Ui.Label(new Rect(cols + c * colW, r.y, colW, r.height), v[c].ToString(), cell, v[c] > 0 ? Color.white : new Color(1f, 1f, 1f, 0.35f));
                    ty += rowH;
                }
        }

        /// <summary>
        /// Everyone's cards in the lower corners (Settings > Gameplay): your team's on the left, the other team's on the
        /// right (mirrored). A row a player: their name, then each card as a little card (its picture in its colour's
        /// frame; the same card more than once: a number on it). The mouse over one shows its name.
        /// </summary>
        private void CornerCards(float h, bool always = false)
        {
            if ((!Settings.CornerCards && !always) || _sim == null || _sim.Cards == null) return;
            // "your" team: the first person playing on this PC (team 0 with nobody)
            var mine = 0;
            if (_local != null) foreach (var s in _local.Slots) if (!s.Demo) { mine = s.Team & 1; break; }
            var left = new System.Collections.Generic.List<int>();
            var right = new System.Collections.Generic.List<int>();
            for (var i = 0; i < _state.Players.Length; i++)
            {
                var any = false;
                foreach (var c in _state.Players[i].Cards) any |= !_sim.Cards.IsChoose(c) && !_sim.Cards.IsDouble(c);
                if (any) ((_state.Players[i].Team & 1) == mine ? left : right).Add(i);
            }
            string hover = null;
            CornerSide(left, h, false, ref hover);
            CornerSide(right, h, true, ref hover);
            // the card under the mouse: its name just above it
            if (hover != null)
            {
                var mouse = Ui.Mouse;
                var hs = Ui.Font(14, true);
                var w = hs.CalcSize(new GUIContent(hover)).x + 20f;
                var r = new Rect(Mathf.Clamp(mouse.x - w / 2f, 8f, Ui.W - w - 8f), mouse.y - 44f, w, 26f);
                Ui.Box(r, new Color(0f, 0f, 0f, 0.8f), 6f);
                Ui.Label(r, hover, Ui.Font(14, true, TextAnchor.MiddleCenter), Color.white);
            }
        }

        // ------------------------------------------------------------------ Smash: everyone's damage %

        private Rise[] _smashSeen = new Rise[0];
        private float[] _smashAt = new float[0];

        /// <summary>
        /// Smash (chaos card): a box a player beside the score, the red team's on its left and the blue team's on its
        /// right (nearest the score first): their name over their damage %, white going yellow, orange and red as it
        /// climbs, shaking for a moment when they're hit; OUT while knocked out.
        /// </summary>
        private void SmashMeters(float w, float h)
        {
            if (!Simulation.SmashOn(_state) || (_state.Phase != Phase.Play && _state.Phase != Phase.Countdown)) return;
            var n = _state.Players.Length;
            if (_smashSeen.Length != n) { _smashSeen = new Rise[n]; _smashAt = new float[n]; for (var i = 0; i < n; i++) { _smashSeen[i] = new Rise(); _smashSeen[i].Up(_state.Players[i].SmashHits); _smashAt[i] = -10f; } }
            const float bw = 88f, bh = 50f, gap = 8f;
            // the score's box runs from w/2 - 230 to w/2 + 230, 12 down
            float left = w / 2f - 230f - gap - bw, right = w / 2f + 230f + gap;
            for (var i = 0; i < n; i++)
            {
                var p = _state.Players[i];
                var side = p.Team & 1;
                float x;
                if (side == 0) { x = left; left -= bw + gap; }
                else { x = right; right += bw + gap; }
                if (_smashSeen[i].Up(p.SmashHits) > 0) _smashAt[i] = Time.unscaledTime;
                var since = Time.unscaledTime - _smashAt[i];
                var shake = since < 0.3f ? (1f - since / 0.3f) * 4f : 0f;
                var r = new Rect(x + Mathf.Sin(since * 90f) * shake, 12f + Mathf.Cos(since * 70f) * shake * 0.5f, bw, bh);
                Ui.Box(r, new Color(0f, 0f, 0f, 0.55f), 10f);
                Ui.Box(new Rect(r.x, r.y, bw, 4f), Palette.Team(p.Team), 2f);
                var name = SeatName != null ? SeatName(i) : "P" + (i + 1);
                Ui.Label(new Rect(r.x + 4f, r.y + 4f, bw - 8f, 16f), name, Ui.Font(11, true, TextAnchor.MiddleCenter), new Color(1f, 1f, 1f, 0.85f));
                var dmg = Mathf.FloorToInt(p.Damage.ToFloat());
                var text = p.OutTime > Fix.Zero ? "OUT" : dmg + "%";
                var size = since < 0.2f ? Mathf.RoundToInt(Mathf.Lerp(30f, 24f, since / 0.2f)) : 24;
                Ui.Label(new Rect(r.x, r.y + 17f, bw, bh - 18f), text, Ui.Font(size, true, TextAnchor.MiddleCenter), p.OutTime > Fix.Zero ? new Color(1f, 1f, 1f, 0.5f) : DamageColour(dmg), new Vector2(2f, 2f));
            }
        }

        // Settings.SmashPopups: "+12%" rising off a player as they take Smash damage (like CRIT!)
        private sealed class SmashPop { public Vector2 World; public float At; public int Amount; public int Total; }
        private readonly System.Collections.Generic.List<SmashPop> _smashPops = new System.Collections.Generic.List<SmashPop>();
        private float[] _smashDamage = new float[0];
        // (a pop only for a new Smash hit: online, a corrected guess can nudge the damage without one)
        private Rise[] _popHits = new Rise[0];
        private int _smashFrame = -1;

        private void SmashPops()
        {
            if (_state == null || !Simulation.SmashOn(_state)) { _smashPops.Clear(); _smashDamage = new float[0]; return; }
            var n = _state.Players.Length;
            if (_smashDamage.Length != n) { _smashDamage = new float[n]; for (var i = 0; i < n; i++) _smashDamage[i] = _state.Players[i].Damage.ToFloat(); }
            if (_popHits.Length != n) { _popHits = new Rise[n]; for (var i = 0; i < n; i++) { _popHits[i] = new Rise(); _popHits[i].Up(_state.Players[i].SmashHits); } }
            if (_smashFrame != Time.frameCount)
            {
                _smashFrame = Time.frameCount;
                for (var i = 0; i < n; i++)
                {
                    var p = _state.Players[i];
                    var d = p.Damage.ToFloat();
                    var gained = Mathf.FloorToInt(d) - Mathf.FloorToInt(_smashDamage[i]);
                    _smashDamage[i] = d;
                    var newHit = _popHits[i].Up(p.SmashHits) > 0;
                    if (newHit && gained > 0 && Settings.SmashPopups && p.OutTime <= Fix.Zero)
                        _smashPops.Add(new SmashPop { World = new Vector2(p.Pos.X.ToFloat(), p.Pos.Y.ToFloat()), At = Clock.Now, Amount = gained, Total = Mathf.FloorToInt(d) });
                }
            }
            if (Cam == null || _smashPops.Count == 0 || Event.current.type != EventType.Repaint) return;
            const float life = 0.9f;
            for (var k = _smashPops.Count - 1; k >= 0; k--)
            {
                var pop = _smashPops[k];
                var t = Clock.Now - pop.At;
                if (t > life || t < -1f) { _smashPops.RemoveAt(k); continue; }
                if (t < 0f) continue;
                var c = ToCanvas(new Vector3(pop.World.x, pop.World.y, 0f));
                var grow = t < 0.08f ? Mathf.Lerp(0.6f, 1.3f, t / 0.08f) : Mathf.Lerp(1.3f, 1f, Mathf.Clamp01((t - 0.08f) / 0.15f));
                var a = 1f - Mathf.Clamp01((t - life * 0.55f) / (life * 0.45f));
                var col = DamageColour(pop.Total); col.a = a;
                // beside the player (to the right), drifting up
                var y = c.y - 20f - 30f * t;
                Ui.Label(new Rect(c.x + 18f, y - 30f, 200f, 60f), "<b>+" + pop.Amount + "%</b>", Ui.Font(Mathf.RoundToInt(26f * grow), true, TextAnchor.MiddleLeft), col, new Vector2(2f, 2.5f));
            }
        }

        /// <summary>A damage %'s colour: white at 0, yellow by 50, orange by 100, deep red by 150 and up.</summary>
        private static Color DamageColour(int dmg)
        {
            var white = Color.white;
            var yellow = new Color(1f, 0.9f, 0.3f);
            var orange = new Color(1f, 0.55f, 0.15f);
            var red = new Color(0.9f, 0.12f, 0.1f);
            if (dmg < 50) return Color.Lerp(white, yellow, dmg / 50f);
            if (dmg < 100) return Color.Lerp(yellow, orange, (dmg - 50) / 50f);
            return Color.Lerp(orange, red, Mathf.Clamp01((dmg - 100) / 50f));
        }

        private const float MiniW = 42f, MiniH = 58f, MiniGap = 6f;

        /// <summary>One corner's rows, from the bottom up; <paramref name="mirror"/>: the right-hand corner (name at the edge, cards inwards).</summary>
        private void CornerSide(System.Collections.Generic.List<int> lines, float h, bool mirror, ref string hover)
        {
            if (lines.Count == 0) return;
            const float rowH = MiniH + 8f, edge = 14f;
            var nameStyle = Ui.Font(14, true, mirror ? TextAnchor.MiddleRight : TextAnchor.MiddleLeft);
            // the names in one column, as wide as the longest
            var nameW = 0f;
            foreach (var i in lines) nameW = Mathf.Max(nameW, nameStyle.CalcSize(new GUIContent(Who(i))).x);
            var y = h - 34f - lines.Count * rowH;
            var mouse = Ui.Mouse;
            foreach (var i in lines)
            {
                var p = _state.Players[i];
                var swatch = mirror ? Ui.W - edge - 14f : edge;
                Ui.Swatch(new Rect(swatch, y + MiniH / 2f - 7f, 14f, 14f), p.Team);
                var nameX = mirror ? Ui.W - edge - 20f - nameW - 6f : edge + 20f;
                Ui.Label(new Rect(nameX, y, nameW + 6f, MiniH), Who(i), nameStyle, new Color(1f, 1f, 1f, 0.85f));
                var x = mirror ? nameX - 10f - MiniW : edge + 20f + nameW + 10f;
                var seen = new System.Collections.Generic.List<int>();
                foreach (var c in p.Cards)
                {
                    if (seen.Contains(c)) continue;
                    seen.Add(c);
                    if (_sim.Cards.IsChoose(c) || _sim.Cards.IsDouble(c)) continue; // (they only lead to the cards they gave)
                    var n = 0;
                    foreach (var d in p.Cards) if (d == c) n++;
                    var def = _sim.Cards.Cards[c];
                    var r = new Rect(x, y, MiniW, MiniH);
                    MiniCard(r, def, n);
                    if (r.Contains(mouse)) hover = def.Name + (n > 1 ? "  x" + n : "");
                    x += mirror ? -(MiniW + MiniGap) : MiniW + MiniGap;
                }
                y += rowH;
            }
        }

        /// <summary>The first letter of each word: "Friendly Fire" FF, "Heavyweight" H.</summary>
        private static string Initials(string name)
        {
            if (string.IsNullOrEmpty(name)) return "";
            var sb = new System.Text.StringBuilder();
            foreach (var w in name.Split(new[] { ' ', '-', '_' }, System.StringSplitOptions.RemoveEmptyEntries))
                foreach (var ch in w) if (char.IsLetterOrDigit(ch)) { sb.Append(char.ToUpperInvariant(ch)); break; }
            return sb.Length > 3 ? sb.ToString(0, 3) : sb.ToString();
        }

        private string Who(int i) { return PlayerName != null ? PlayerName(i) : "P" + (i + 1); }

        /// <summary>One little card: a frame in the card's colour, its picture on top, a dark strip under it, and a count if more than one.</summary>
        private void MiniCard(Rect r, UltraPuck.Core.CardDef def, int count)
        {
            Color frame;
            if (string.IsNullOrEmpty(def.Color) || !ColorUtility.TryParseHtmlString(def.Color, out frame)) frame = new Color(0.8f, 0.8f, 0.85f);
            Ui.Box(new Rect(r.x + 1f, r.y + 2f, r.width, r.height), new Color(0f, 0f, 0f, 0.45f), 4f); // (a little shadow, to lift it off the ice)
            Ui.Box(r, frame, 4f);
            var inner = new Rect(r.x + 3f, r.y + 3f, r.width - 6f, r.height - 6f);
            Ui.Box(inner, def.PureBlack ? Color.black : new Color(0.12f, 0.12f, 0.13f), 3f);
            var art = CardArt != null ? CardArt(def.Art) : null;
            if (art != null && Event.current.type == EventType.Repaint)
            {
                var pic = new Rect(inner.x + 1f, inner.y + 1f, inner.width - 2f, inner.width - 2f);
                GUI.DrawTexture(pic, art, ScaleMode.ScaleAndCrop);
                // a card drawn in layers (Swap's hands): the foreground on top, cropped the same way
                var fg = CardFg != null ? CardFg(def.Art) : null;
                if (fg != null) GUI.DrawTexture(pic, fg, ScaleMode.ScaleAndCrop);
            }
            // the card's initials in the strip under the picture (Friendly Fire: FF), in its colour
            var strip = new Rect(inner.x, inner.y + inner.width - 1f, inner.width, inner.yMax - (inner.y + inner.width - 1f));
            Ui.Label(strip, Initials(def.Name), Ui.Font(12, true, TextAnchor.MiddleCenter), Color.Lerp(frame, Color.white, 0.35f), false);
            if (count > 1)
            {
                var b = new Rect(r.xMax - 13f, r.y - 4f, 17f, 17f); // (top corner: the initials are along the bottom)
                Ui.Box(b, Color.white, 5f);
                Ui.Label(b, count.ToString(), Ui.Font(12, true, TextAnchor.MiddleCenter), new Color(0.08f, 0.08f, 0.09f), false);
            }
        }

        /// <summary>A target under the mouse for keyboard aiming (system cursor is hidden).</summary>
        private void DrawReticle()
        {
            if (Event.current.type != EventType.Repaint) return;
            var m = Mouse.current;
            if (m == null) return;
            var sp = m.position.ReadValue();
            var k = Screen.height / 720f * Settings.UiScale;
            var p = new Vector2(sp.x / k, (Screen.height - sp.y) / k);
            var team = 0;
            if (_local != null)
                foreach (var s in _local.Slots) if (!s.Demo) { team = s.Team; break; }
            var c = Settings.ReticleTint(team); c.a = 0.95f;
            var scale = 1.1f * Settings.CrosshairSize / 100f; // 100%: the size the original crosshair had by default
            DrawCrosshair(Settings.Crosshair, p, 34f * scale, c);
        }

        /// <summary>
        /// Crosshair <paramref name="which"/> centred on <paramref name="at"/>, <paramref name="size"/> across, in
        /// <paramref name="colour"/> with a soft dark copy behind it so it reads on the light ice too.
        /// </summary>
        public static void DrawCrosshair(int which, Vector2 at, float size, Color colour)
        {
            if (Crosshairs.IsOriginal(which)) { OriginalCrosshair(at, size / 34f, colour); return; }
            var tex = Crosshairs.Get(which);
            if (tex == null) return;
            var r = new Rect(at.x - size / 2f, at.y - size / 2f, size, size);
            var keep = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, colour.a * 0.45f);
            GUI.DrawTexture(new Rect(r.x + 1f, r.y + 1f, r.width, r.height), tex);
            GUI.color = colour;
            GUI.DrawTexture(r, tex);
            GUI.color = keep;
        }

        /// <summary>The game's first crosshair: a soft dark ring, a faint disc of the colour, a cross with a gap, and a dot.</summary>
        private static void OriginalCrosshair(Vector2 p, float scale, Color c)
        {
            var r = 14f * scale;
            var gap = 5f * scale;
            var arm = 10f * scale;
            var thick = Mathf.Max(1.5f, 2f * scale);
            Ui.Box(new Rect(p.x - r - 1f, p.y - r - 1f, (r + 1f) * 2f, (r + 1f) * 2f), new Color(0f, 0f, 0f, 0.35f * c.a), r + 1f);
            Ui.Box(new Rect(p.x - r, p.y - r, r * 2f, r * 2f), new Color(c.r, c.g, c.b, 0.18f * c.a), r);
            Ui.Box(new Rect(p.x - arm - gap, p.y - thick * 0.5f, arm, thick), c, 1f);
            Ui.Box(new Rect(p.x + gap, p.y - thick * 0.5f, arm, thick), c, 1f);
            Ui.Box(new Rect(p.x - thick * 0.5f, p.y - arm - gap, thick, arm), c, 1f);
            Ui.Box(new Rect(p.x - thick * 0.5f, p.y + gap, thick, arm), c, 1f);
            var d = 1.5f * scale;
            Ui.Box(new Rect(p.x - d, p.y - d, d * 2f, d * 2f), c, d);
        }

        /// <summary>Tiny FPS in the top-left, like Steam's overlay (doesn't follow UI size), Show speed and the ping under it.</summary>
        private void DrawFps()
        {
            var fps = Settings.ShowFps || ShotOverlay;
            var speed = (Settings.ShowSpeed || ShotOverlay) && _speedShown >= 0;
            var ping = !string.IsNullOrEmpty(Ping) && !_lobby;
            if ((!fps && !speed && !ping) || Event.current.type != EventType.Repaint) return;
            if (_fpsStyle == null)
            {
                _fpsStyle = new GUIStyle(GUI.skin.label)
                {
                    font = Ui.Bold,
                    fontSize = 12,
                    alignment = TextAnchor.UpperLeft,
                    richText = false,
                };
                _fpsStyle.normal.textColor = new Color(1f, 1f, 1f, 0.55f);
            }
            var prev = GUI.matrix;
            GUI.matrix = Matrix4x4.identity;
            var y = 4f;
            if (fps) { GUI.Label(new Rect(6f, y, 64f, 18f), _fpsShown.ToString(), _fpsStyle); y += 15f; }
            if (speed) { GUI.Label(new Rect(6f, y, 120f, 18f), _speedShown + " km/h", _fpsStyle); y += 15f; }
            if (ping) GUI.Label(new Rect(6f, y, 120f, 18f), Ping, _fpsStyle);
            GUI.matrix = prev;
        }

        // soft-edged pictures for the light effects, made once
        private static Texture2D _streak, _glow, _beam, _spike;

        private static void MakeLightTextures()
        {
            if (_streak != null) return;
            const int n = 64;
            _streak = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            _glow = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            _beam = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            _spike = new Texture2D(n * 4, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            for (var y = 0; y < n; y++)
                for (var x = 0; x < n * 4; x++)
                {
                    // a spike: a hard-edged sliver, full width at its base (left), narrowing to a sharp point at its end
                    float u = (x + 0.5f) / (n * 4), v = Mathf.Abs((y + 0.5f) / n * 2f - 1f);
                    var halfWidth = 1f - u;
                    var a = Mathf.Clamp01((halfWidth - v) * n * 0.6f); // (a pixel or so of softening on the edge only)
                    _spike.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                }
            _spike.Apply();
            for (var y = 0; y < n; y++)
                for (var x = 0; x < n; x++)
                {
                    float u = (x + 0.5f) / n, v = (y + 0.5f) / n;
                    var across = 1f - Mathf.Abs(v * 2f - 1f);
                    // a streak: bright at its start (left), thinning and fading to its end; soft along its sides
                    _streak.SetPixel(x, y, new Color(1f, 1f, 1f, Mathf.Pow(across, 1.6f) * Mathf.Pow(1f - u, 1.3f)));
                    var d = Mathf.Clamp01(new Vector2(u * 2f - 1f, v * 2f - 1f).magnitude);
                    _glow.SetPixel(x, y, new Color(1f, 1f, 1f, Mathf.Pow(1f - d, 2.2f)));
                    // a beam of light: soft at its sides, strongest at the bottom (texture y 0) fading towards the top
                    var side = 1f - Mathf.Abs(u * 2f - 1f);
                    // (softly in at its very bottom too, so it melts into the glow instead of ending in a line)
                    _beam.SetPixel(x, y, new Color(1f, 1f, 1f, Mathf.Pow(side, 0.9f) * Mathf.Pow(1f - v, 1.4f) * Mathf.SmoothStep(0f, 1f, v / 0.12f)));
                }
            _streak.Apply(); _glow.Apply(); _beam.Apply();
        }

        private Vector2 ToCanvas(Vector3 world)
        {
            var k = Screen.height / 720f * Settings.UiScale;
            var sp = Cam.WorldToScreenPoint(world);
            return new Vector2(sp.x / k, (Screen.height - sp.y) / k);
        }

        private static void Tex(Rect r, Texture2D tex, Color c)
        {
            var keep = GUI.color;
            GUI.color = c;
            GUI.DrawTexture(r, tex);
            GUI.color = keep;
        }

        /// <summary>
        /// Knock-out blasts: where the flight leaves the screen, a burst of hard, spiky rays shoots back in (white and
        /// gold, the team's colour, and red rays with black cores), with a flash at the edge; quick in, then fading.
        /// </summary>
        private void Blasts_()
        {
            if (Cam == null || Blasts.Count == 0) return;
            if (Event.current.type != EventType.Repaint) return;
            MakeLightTextures();
            const float life = 1.0f;
            for (var b = Blasts.Count - 1; b >= 0; b--)
            {
                var bl = Blasts[b];
                var age = Clock.Now - bl.At;
                if (age < 0f) continue; // still flying there
                if (age > life) { Blasts.RemoveAt(b); continue; }
                var k = age / life;
                // where the flight crosses the edge of the screen (canvas units; y down)
                var from = ToCanvas(new Vector3(bl.World.x, bl.World.y, 0f));
                var dir = new Vector2(bl.Dir.x, -bl.Dir.y).normalized;
                if (dir.sqrMagnitude < 0.5f) dir = Vector2.right;
                float tx = dir.x > 0.001f ? (Ui.W - from.x) / dir.x : dir.x < -0.001f ? -from.x / dir.x : float.MaxValue;
                float ty = dir.y > 0.001f ? (Ui.H - from.y) / dir.y : dir.y < -0.001f ? -from.y / dir.y : float.MaxValue;
                var edge = from + dir * Mathf.Max(0f, Mathf.Min(tx, ty));
                edge = new Vector2(Mathf.Clamp(edge.x, 0f, Ui.W), Mathf.Clamp(edge.y, 0f, Ui.H));
                var back = Mathf.Atan2(-dir.y, -dir.x) * Mathf.Rad2Deg; // pointing back into the screen
                var grow = 1f - Mathf.Pow(1f - Mathf.Clamp01(k / 0.12f), 3f);
                var fade = 1f - Mathf.Clamp01((k - 0.3f) / 0.7f);
                // the flash where it went out
                var flash = Mathf.Lerp(150f, 70f, k);
                Tex(new Rect(edge.x - flash, edge.y - flash, flash * 2f, flash * 2f), _glow, new Color(1f, 1f, 1f, fade));
                var rng = new System.Random(bl.Seed);
                var keep = GUI.matrix;
                var red = new Color(0.95f, 0.08f, 0.06f);
                for (var s = 0; s < 14; s++)
                {
                    var kind = s % 4; // 0 white, 1 gold, 2 team colour, 3 red with a black core
                    var spread = (float)(rng.NextDouble() * 2.0 - 1.0) * (kind == 3 ? 26f : 20f);
                    var len = Mathf.Lerp(500f, 1150f, (float)rng.NextDouble()) * grow * (1f - Mathf.Abs(spread) / 70f);
                    var wide = Mathf.Lerp(22f, 54f, (float)rng.NextDouble()) * (1f - 0.5f * k);
                    Color col = kind == 0 ? Color.white : kind == 1 ? new Color(1f, 0.85f, 0.3f) : kind == 2 ? Color.Lerp(bl.Colour, Color.white, 0.15f) : red;
                    col.a = fade;
                    GUI.matrix = keep;
                    GUIUtility.RotateAroundPivot(back + spread, edge * GUI.matrix.m00);
                    Tex(new Rect(edge.x - 10f, edge.y - wide / 2f, len, wide), _spike, col);
                    if (kind == 3) Tex(new Rect(edge.x - 10f, edge.y - wide * 0.22f, len * 0.92f, wide * 0.44f), _spike, new Color(0f, 0f, 0f, fade));
                }
                // the core: one big white spike straight back in
                GUI.matrix = keep;
                GUIUtility.RotateAroundPivot(back, edge * GUI.matrix.m00);
                var core = 70f * (1f - 0.45f * k);
                Tex(new Rect(edge.x - 20f, edge.y - core / 2f, 950f * grow, core), _spike, new Color(1f, 1f, 1f, fade));
                GUI.matrix = keep;
            }
        }

        /// <summary>Knocked out (a player on this PC): "Knocked out!" and the seconds until they're back, big, in the middle.</summary>
        private void OutCountdown_(float w, float h)
        {
            if (OutCountdown <= 0f) return;
            var n = Mathf.CeilToInt(OutCountdown - 0.001f);
            var into = OutCountdown - Mathf.Floor(OutCountdown); // each number pops in as it changes
            var pop = 1f + 0.25f * Mathf.Clamp01((into - 0.8f) / 0.2f);
            Ui.Label(new Rect(0f, h * 0.30f, w, 40f), "Knocked out!", Ui.Font(28, true, TextAnchor.MiddleCenter), new Color(1f, 0.35f, 0.3f));
            var size = Mathf.RoundToInt(64f * pop);
            Ui.Label(new Rect(0f, h * 0.30f + 40f, w, 90f), n.ToString(), Ui.Font(size, true, TextAnchor.MiddleCenter), Color.white);
            Ui.Label(new Rect(0f, h * 0.30f + 128f, w, 30f), "Back in a moment", Ui.Font(18, false, TextAnchor.MiddleCenter), Ui.TextDim);
        }

        /// <summary>
        /// Respawns: a pillar of light in the team's colour rising round the player from a glowing ring on the ice,
        /// with motes drifting up through it; it rises fast, holds, and fades away.
        /// </summary>
        private void Pillars_()
        {
            if (Cam == null || Pillars.Count == 0 || Event.current.type != EventType.Repaint) return;
            MakeLightTextures();
            foreach (var pl in Pillars)
            {
                var c = ToCanvas(pl.World);
                // (the player's size on screen, made bigger: a pillar the size of the player is too small to see)
                var r = Mathf.Max(18f, Mathf.Abs(ToCanvas(pl.World + new Vector3(pl.Radius, 0f, 0f)).x - c.x) * 1.8f);
                var rise = 1f - Mathf.Pow(1f - Mathf.Clamp01(pl.T / 0.18f), 3f);
                var fade = 1f - Mathf.Clamp01((pl.T - 0.6f) / 0.4f);
                var col = pl.Colour;
                var light = Color.Lerp(col, Color.white, 0.45f);
                // a soft glow on the ice where the beam comes down
                var ringW = r * 3.2f;
                var ringH = r * 1.1f;
                Tex(new Rect(c.x - ringW, c.y - ringH + r * 0.55f, ringW * 2f, ringH * 2f), _glow, new Color(col.r, col.g, col.b, 0.8f * fade));
                // the beam: wide and coloured, a white core inside it
                var h = r * 10f * rise;
                var w = r * 2.6f;
                Tex(new Rect(c.x - w / 2f, c.y + r * 0.6f - h, w, h), _beam, new Color(light.r, light.g, light.b, 0.85f * fade));
                Tex(new Rect(c.x - w / 2f, c.y + r * 0.6f - h, w, h), _beam, new Color(col.r, col.g, col.b, 0.6f * fade));
                Tex(new Rect(c.x - w * 0.2f, c.y + r * 0.6f - h * 0.9f, w * 0.4f, h * 0.9f), _beam, new Color(1f, 1f, 1f, 0.7f * fade));
                // motes drifting up
                for (var m = 0; m < 8; m++)
                {
                    var phase = (pl.T * 2.2f + m * 0.137f) % 1f;
                    var x = c.x + Mathf.Sin(m * 2.3f) * w * 0.38f;
                    var y = c.y + r * 0.4f - phase * r * 8f * rise;
                    var s = r * 0.22f * (1f - phase);
                    Tex(new Rect(x - s, y - s, s * 2f, s * 2f), _glow, new Color(1f, 1f, 1f, 0.9f * fade * (1f - phase)));
                }
            }
        }

        /// <summary>
        /// RAGE bars: while raging a green bar running down; while cooling down a grey bar running down (no rage builds up
        /// until it's gone). How close the next rage is isn't shown (only the twitching hints at it).
        /// </summary>
        private void RageMeters()
        {
            if (Cam == null || Rages.Count == 0 || Event.current.type != EventType.Repaint) return;
            var k = Screen.height / 720f * Settings.UiScale;
            const float w = 44f, h = 6f;
            foreach (var r in Rages)
            {
                if (r.Raging <= 0f && r.Cooling <= 0f) continue;
                var sp = Cam.WorldToScreenPoint(r.World);
                var c = new Vector2(sp.x / k, (Screen.height - sp.y) / k);
                if (r.Raging > 0f)
                {
                    var box = new Rect(c.x - w / 2f, c.y, w, h);
                    Ui.Box(new Rect(box.x - 1.5f, box.y - 1.5f, box.width + 3f, box.height + 3f), new Color(0f, 0f, 0f, 0.6f), 4f);
                    Ui.Box(new Rect(box.x, box.y, box.width * r.Raging, box.height), new Color(0.35f, 0.9f, 0.3f), 3f);
                    continue;
                }
                // the cooldown: smaller (it's only a reminder)
                const float cw = 26f, ch = 3f;
                var cool = new Rect(c.x - cw / 2f, c.y + 1f, cw, ch);
                Ui.Box(new Rect(cool.x - 1f, cool.y - 1f, cool.width + 2f, cool.height + 2f), new Color(0f, 0f, 0f, 0.5f), 2.5f);
                Ui.Box(new Rect(cool.x, cool.y, cool.width * r.Cooling, cool.height), new Color(1f, 1f, 1f, 0.35f), 1.5f);
            }
        }

        /// <summary>Crit Glasses: "CRIT!" pops up big over the hit, shrinks a little and drifts up as it fades.</summary>
        private void CritPops()
        {
            if (Cam == null || Crits.Count == 0 || Event.current.type != EventType.Repaint) return;
            const float life = 0.8f;
            for (var k = Crits.Count - 1; k >= 0; k--)
            {
                var t = Clock.Now - Crits[k].At;
                if (t > life || t < -1f) { Crits.RemoveAt(k); continue; }
                if (t < 0f) continue;
                var c = ToCanvas(new Vector3(Crits[k].World.x, Crits[k].World.y, 0f));
                var pop = t < 0.08f ? Mathf.Lerp(0.6f, 1.35f, t / 0.08f) : Mathf.Lerp(1.35f, 1f, Mathf.Clamp01((t - 0.08f) / 0.15f));
                var size = Mathf.RoundToInt(30f * pop);
                var a = 1f - Mathf.Clamp01((t - life * 0.55f) / (life * 0.45f));
                var y = c.y - 34f - 30f * t;
                var red = new Color(1f, 0.22f, 0.18f, a);
                Ui.Label(new Rect(c.x - 100f, y - 30f, 200f, 60f), "<b>CRIT!</b>", Ui.Font(size, true, TextAnchor.MiddleCenter), red, new Vector2(2f, 2.5f));
            }
        }

        /// <summary>Names over the players, so it's easy to tell who is who.</summary>
        private void NameTags()
        {
            if (Cam == null || Event.current.type != EventType.Repaint) return;
            // Settings > Graphics: names for everyone, and for your own player a coloured tag or a head marker (those two
            // show even with Name tags off; the head marker takes the place of your name)
            var names = Settings.NameTags;
            var tagged = Settings.ColouredNameTag;
            var marker = Settings.HeadMarker;
            var k = Screen.height / 720f * Settings.UiScale;
            // the kick-off: rings close in on your own player and vanish, so you can see which one you are
            var into = _sim != null && _state.Phase == Phase.Countdown ? (_sim.T.CountdownTime - _state.PhaseTime).ToFloat() : -1f;
            KickOffRings(into, k);
            if (!names && !tagged && !marker) return;
            // small, plain text just above the check and cooldown bars (no box: it shouldn't cover anything)
            var style = Ui.Font(12, true, TextAnchor.LowerCenter);
            var dt = Mathf.Clamp(Clock.Now - _tagsAt, 0f, 0.1f);
            _tagsAt = Clock.Now;
            foreach (var t in Tags)
            {
                if (string.IsNullOrEmpty(t.Name)) continue;
                if (!names && !t.Mine) continue;
                var nameOn = names || (t.Mine && tagged);
                var sp = Cam.WorldToScreenPoint(t.World);
                var p = new Vector2(sp.x / k, (Screen.height - sp.y) / k);
                if (t.Mine && marker)
                {
                    // just over the bars (clear of the boost bar when it shows), a touch closer than a name would sit
                    HeadMarker(p.x, p.y - 2f, Palette.Team(t.Team));
                    continue;
                }
                if (!nameOn) continue;
                // fade while another player or the puck is under the text (so a crowd round the puck stays readable)
                var w = style.CalcSize(new GUIContent(t.Name)).x;
                var box = new Rect(p.x - w * 0.5f - 2f, p.y - 16f, w + 4f, 16f);
                var target = Covers(box, t.Owner, k) ? TagFaded : TagFull;
                float a;
                if (!_tagAlpha.TryGetValue(t.Owner, out a)) a = target;
                a = Mathf.MoveTowards(a, target, TagFadeSpeed * dt);
                _tagAlpha[t.Owner] = a;
                var own = t.Mine && tagged;
                if (own) TagBehind(p, style, t.Name, 1f, Palette.Team(t.Team), a / TagFull);
                Ui.Label(new Rect(p.x - 100f, p.y - 18f, 200f, 18f), t.Name, style, new Color(1f, 1f, 1f, own ? Mathf.Max(a, 0.5f) / TagFull : a));
            }
        }

        private const int KickRings = 3;
        private const float KickRingGap = 0.3f, KickRingLife = 0.8f;

        /// <summary>
        /// The kick-off: <see cref="KickRings"/> rings in your team's colour, one after another, each going out from just
        /// round your own player to wide round them (quick, then slowing) and fading out (<paramref name="into"/>: seconds
        /// into the countdown).
        /// </summary>
        private void KickOffRings(float into, float k)
        {
            if (into < 0f || into >= (KickRings - 1) * KickRingGap + KickRingLife) return;
            foreach (var t in Tags)
            {
                if (!t.Mine) continue;
                foreach (var u in Under)
                {
                    if ((int)u.w != t.Owner) continue;
                    var c = Cam.WorldToScreenPoint(new Vector3(u.x, u.y, 0f));
                    var edge = Cam.WorldToScreenPoint(new Vector3(u.x + u.z, u.y, 0f));
                    var centre = new Vector2(c.x / k, (Screen.height - c.y) / k);
                    var r = Mathf.Abs(edge.x - c.x) / k;
                    var col = Color.Lerp(Palette.Team(t.Team), Color.white, 0.3f);
                    for (var n = 0; n < KickRings; n++)
                    {
                        var f = (into - n * KickRingGap) / KickRingLife;
                        if (f < 0f || f >= 1f) continue;
                        var left = 1f - f;
                        col.a = 0.9f * Mathf.Clamp01(f / 0.2f) * Mathf.Clamp01(left / 0.25f);
                        Ui.Ring(centre, r * (1.25f + 5f * (1f - left * left)), col);
                    }
                    break;
                }
            }
        }

        /// <summary>Coloured name tag: a rounded tag in your team's colour behind your own name.</summary>
        private static void TagBehind(Vector2 p, GUIStyle style, string name, float scale, Color team, float alpha)
        {
            var w = style.CalcSize(new GUIContent(name)).x + 12f * scale;
            var h = 17f * scale;
            var c = Color.Lerp(team, Color.black, 0.15f);
            c.a = 0.92f * Mathf.Clamp01(alpha);
            Ui.Box(new Rect(p.x - w * 0.5f, p.y - h - 1f * scale, w, h), c, h * 0.5f);
        }

        /// <summary>Head marker: a small arrow pointing down at your own player, its tip at (x, y).</summary>
        private static void HeadMarker(float x, float y, Color team)
        {
            const float len = 10f, wide = 15f;
            var tip = new Vector2(x, y - 3f);
            var saved = GUI.matrix;
            // Ui.Arrow points right: turn it a quarter round about the tip so it points down (in UI units, under the
            // UI scale already in GUI.matrix; RotateAroundPivot works in screen pixels and would miss)
            var at = new Vector3(tip.x, tip.y, 0f);
            GUI.matrix = saved * Matrix4x4.Translate(at) * Matrix4x4.Rotate(Quaternion.Euler(0f, 0f, 90f)) * Matrix4x4.Translate(-at);
            Ui.Arrow(new Rect(tip.x - len - 1.5f, tip.y - wide * 0.5f - 2.5f, len + 3.5f, wide + 5f), 1, new Color(0f, 0f, 0f, 0.75f));
            Ui.Arrow(new Rect(tip.x - len, tip.y - wide * 0.5f, len, wide), 1, team);
            GUI.matrix = saved;
        }

        /// <summary>A name tag's box (UI units) is over a player other than <paramref name="owner"/>, or the puck.</summary>
        private bool Covers(Rect box, int owner, float k)
        {
            foreach (var u in Under)
            {
                if ((int)u.w == owner && owner >= 0) continue;
                var c = Cam.WorldToScreenPoint(new Vector3(u.x, u.y, 0f));
                var edge = Cam.WorldToScreenPoint(new Vector3(u.x + u.z, u.y, 0f));
                var centre = new Vector2(c.x / k, (Screen.height - c.y) / k);
                var r = Mathf.Abs(edge.x - c.x) / k;
                var near = new Vector2(Mathf.Clamp(centre.x, box.xMin, box.xMax), Mathf.Clamp(centre.y, box.yMin, box.yMax));
                if ((centre - near).sqrMagnitude <= r * r) return true;
            }
            return false;
        }
    }
}
