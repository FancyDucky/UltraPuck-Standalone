using System;
using System.IO;
using UnityEngine;
using UnityEngine.Networking;

namespace UltraPuck.Game
{
    /// <summary>
    /// Where the game's own files (cards, card art, maps, button pictures, crosshairs) are read from. On Windows and
    /// Linux that is StreamingAssets next to the game. On Android StreamingAssets is packed inside the APK, where
    /// <c>File.ReadAllBytes</c> and <c>Directory.GetFiles</c> can't reach, so <see cref="Unpack"/> copies it out to the
    /// app's own storage once per build (a few seconds the first time) and everything reads the copy.
    /// </summary>
    internal static class GamePaths
    {
        /// <summary>
        /// The list of files the Android build packs (written by <c>BuildScript.BuildAndroid</c>, not kept in the
        /// project): its first line is a stamp for that build, the rest are paths under StreamingAssets.
        /// </summary>
        public const string ListFile = "files.txt";

        public static bool Android { get { return Application.platform == RuntimePlatform.Android; } }

        private static string _streaming;

        /// <summary>Use this instead of <c>Application.streamingAssetsPath</c> for anything read with System.IO.</summary>
        public static string Streaming
        {
            get
            {
                if (_streaming == null)
                    _streaming = Android ? Path.Combine(Application.persistentDataPath, "StreamingAssets") : Application.streamingAssetsPath;
                return _streaming;
            }
        }

        /// <summary>
        /// The folder next to the game for the player's own rinks and arenas (Custom_Rinks, Custom_Arenas). On Android
        /// the game is an APK that can't be written beside, so it's the app's own storage.
        /// </summary>
        public static string Beside
        {
            get { return Android ? Application.persistentDataPath : Path.GetDirectoryName(Application.dataPath); }
        }

        /// <summary>
        /// Android: copy StreamingAssets out of the APK into <see cref="Streaming"/> if this build's files aren't
        /// there yet. Does nothing on other platforms. Runs before the game starts (it needs the files at once).
        /// </summary>
        public static void Unpack()
        {
            if (!Android) return;
            var started = Time.realtimeSinceStartup;
            var to = Streaming;
            var stampFile = Path.Combine(to, ".unpacked");
            string list;
            try { list = ReadPacked(ListFile).Replace("\r", ""); }
            catch (Exception ex) { Debug.LogError("Ultra Puck: couldn't read the packed file list: " + ex.Message); return; }
            var lines = list.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
            if (lines.Length == 0) return;
            var stamp = lines[0];
            if (File.Exists(stampFile) && File.ReadAllText(stampFile) == stamp) return; // already unpacked for this build

            // a fresh copy (this folder only holds the game's own files: nothing the player made lives here)
            try { if (Directory.Exists(to)) Directory.Delete(to, true); } catch (Exception ex) { Debug.LogWarning("Ultra Puck: " + ex.Message); }
            Directory.CreateDirectory(to);
            var failed = 0;
            for (var i = 1; i < lines.Length; i++)
            {
                var rel = lines[i].Trim();
                if (rel.Length == 0) continue;
                try
                {
                    var bytes = ReadPackedBytes(rel);
                    var path = Path.Combine(to, rel.Replace('/', Path.DirectorySeparatorChar));
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    File.WriteAllBytes(path, bytes);
                }
                catch (Exception ex) { failed++; Debug.LogWarning("Ultra Puck: couldn't unpack " + rel + ": " + ex.Message); }
            }
            File.WriteAllText(stampFile, stamp);
            Debug.Log("Ultra Puck: unpacked " + (lines.Length - 1 - failed) + " game files in " + (Time.realtimeSinceStartup - started).ToString("0.0") + " s"
                + (failed > 0 ? " (" + failed + " failed)" : ""));
        }

        private static string ReadPacked(string rel) { return System.Text.Encoding.UTF8.GetString(ReadPackedBytes(rel)); }

        /// <summary>One file from inside the APK (UnityWebRequest is the way in; waited for here, it's local and quick).</summary>
        private static byte[] ReadPackedBytes(string rel)
        {
            var url = Application.streamingAssetsPath + "/" + rel.Replace('\\', '/');
            using (var req = UnityWebRequest.Get(url))
            {
                var op = req.SendWebRequest();
                while (!op.isDone) System.Threading.Thread.Sleep(1);
                if (req.result != UnityWebRequest.Result.Success) throw new IOException(req.error);
                return req.downloadHandler.data;
            }
        }
    }
}
