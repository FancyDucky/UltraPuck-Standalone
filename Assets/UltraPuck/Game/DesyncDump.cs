using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using UltraPuck.Core;
using UltraPuck.Core.Net;
using UnityEngine;

namespace UltraPuck.Game
{
    /// <summary>
    /// A desync online: this PC's whole game at that tick, written as text (one "path = value" a line) to
    /// Desyncs/desync-tick-N-host|guest.txt next to the replays. The other PC writes its own: comparing the two files
    /// line by line shows exactly which part of the game differs, which is what's needed to fix the cause.
    /// </summary>
    public static class DesyncDump
    {
        public static string Folder { get { return Path.Combine(Application.persistentDataPath, "Desyncs"); } }

        public static void Write(NetSession session, int tick, GameState state, ulong mine, ulong theirs)
        {
            var who = session.IsHost ? "host" : "guest";
            Debug.Log("Ultra Puck net: desync at tick " + tick + " (" + who + "), fingerprint " + mine.ToString("x16") + " here, " + theirs.ToString("x16") + " there");
            try
            {
                Directory.CreateDirectory(Folder);
                // keep the newest 20 (a bad match could make many)
                var old = new List<string>(Directory.GetFiles(Folder, "desync-*.txt"));
                old.Sort((a, b) => File.GetLastWriteTimeUtc(a).CompareTo(File.GetLastWriteTimeUtc(b)));
                for (var k = 0; k < old.Count - 19; k++) File.Delete(old[k]);
                var path = Path.Combine(Folder, "desync-" + System.DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-tick-" + tick + "-" + who + ".txt");
                var sb = new StringBuilder();
                sb.Append("Ultra Puck ").Append(Updater.Current).Append(", protocol ").Append(NetSession.Version).Append('\n');
                sb.Append(who).Append(", tick ").Append(tick).Append(", fingerprint here ").Append(mine.ToString("x16")).Append(", there ").Append(theirs.ToString("x16")).Append('\n');
                sb.Append("state tick ").Append(state.Tick).Append(", players ").Append(state.Players.Length).Append('\n');
                Walk(sb, "state", typeof(GameState), state, 0);
                File.WriteAllText(path, sb.ToString());
                Debug.Log("Ultra Puck net: wrote " + path);
            }
            catch (System.Exception ex) { Debug.LogWarning("Ultra Puck: couldn't write the desync file: " + ex.Message); }
        }

        private static void Walk(StringBuilder sb, string path, System.Type t, object v, int depth)
        {
            if (depth > 8) return;
            if (v == null) { sb.Append(path).Append(" = null\n"); return; }
            if (t.IsPrimitive || t.IsEnum || t == typeof(string)) { sb.Append(path).Append(" = ").Append(v).Append('\n'); return; }
            if (t == typeof(Fix)) { var f = (Fix)v; sb.Append(path).Append(" = ").Append(f.ToDouble().ToString("R")).Append(" (").Append(f.Raw).Append(")\n"); return; }
            if (t.IsArray)
            {
                var a = (System.Array)v;
                sb.Append(path).Append(".Length = ").Append(a.Length).Append('\n');
                for (var i = 0; i < a.Length; i++) Walk(sb, path + "[" + i + "]", t.GetElementType(), a.GetValue(i), depth + 1);
                return;
            }
            foreach (var f in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                if (!f.IsNotSerialized) Walk(sb, path + "." + f.Name, f.FieldType, f.GetValue(v), depth + 1);
        }
    }
}
