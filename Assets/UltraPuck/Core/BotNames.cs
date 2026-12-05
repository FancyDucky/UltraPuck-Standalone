using System.Collections.Generic;

namespace UltraPuck.Core
{
    /// <summary>
    /// Names for the computer players, so they aren't all just "Bot". The same inputs always give the same name (online,
    /// every PC works out the same names for bots added mid-match).
    /// </summary>
    public static class BotNames
    {
        public static readonly string[] Pool =
        {
            "Sprocket", "Rivet", "Gizmo", "Torque", "Pixel", "Turbo", "Widget", "Dynamo",
            "Piston", "Volt", "Servo", "Gadget", "Cog", "Fuse", "Nitro", "Circuit",
            "Zippy", "Frosty", "Blizzard", "Sleet", "Biscuit", "Wobble", "Tinker", "Beeper",
            "Diode", "Gearbox", "Clunk", "Glitch", "Socket", "Bolt",
        };

        /// <summary>Is <paramref name="name"/> a bot's placeholder (empty or plain "Bot") that should get a real name?</summary>
        public static bool Unnamed(string name) { return string.IsNullOrEmpty(name) || name == "Bot"; }

        /// <summary>
        /// A name from the pool that isn't in <paramref name="taken"/>, starting the search at <paramref name="start"/>
        /// (a bot's number, say, or a random number for variety). Runs out only past 30 bots: then "Bot 31" and so on.
        /// </summary>
        public static string Pick(int start, ICollection<string> taken)
        {
            var n = Pool.Length;
            start = ((start % n) + n) % n;
            for (var k = 0; k < n; k++)
            {
                var name = Pool[(start + k * 7) % n]; // (7 and 30 share no factor: every name is visited)
                if (taken == null || !taken.Contains(name)) return name;
            }
            return "Bot " + (taken != null ? taken.Count + 1 : 1);
        }
    }
}
