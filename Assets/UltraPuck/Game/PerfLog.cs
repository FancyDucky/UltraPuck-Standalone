using System.Collections.Generic;
using UnityEngine;

namespace UltraPuck.Game
{
    /// <summary>
    /// ULTRAPUCK_PERF=seconds: measures where each frame's time goes and writes it to the log every few seconds, then
    /// quits after that many seconds (0: never). V-Sync and the frame cap are turned off for the run (not saved), so the
    /// numbers show what the PC could do. Use it with ULTRAPUCK_DEMO=8 for a full bot match.
    ///   update: every script's Update (the game, the simulation, the views)
    ///   late:   LateUpdate to the end of the frame: drawing the rink and players, and every OnGUI (menus, HUD, cards)
    ///   alloc:  managed memory taken per frame (it all has to be collected later: the hitches)
    /// </summary>
    [DefaultExecutionOrder(-10000)]
    internal class PerfLog : MonoBehaviour
    {
        public static readonly string Env = System.Environment.GetEnvironmentVariable("ULTRAPUCK_PERF");

        private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
        private double _frameStart, _updateEnd;
        private readonly List<float> _frames = new List<float>(), _updates = new List<float>(), _lates = new List<float>();
        private long _allocs, _lastMono;
        private int _gcs, _quitAfter;
        private float _reportAt, _started;

        public static void Attach(GameObject go)
        {
            if (string.IsNullOrEmpty(Env)) return;
            go.AddComponent<PerfLog>();
            new GameObject("PerfLog end").AddComponent<PerfLogEnd>();
        }

        private void Start()
        {
            int.TryParse(Env, out _quitAfter);
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            _started = Time.realtimeSinceStartup;
            _reportAt = _started + 5f;
            _gcs = System.GC.CollectionCount(0);
            _lastMono = UnityEngine.Profiling.Profiler.GetMonoUsedSizeLong();
            StartCoroutine(EndOfFrames());
            Debug.Log("Ultra Puck perf: on (" + Screen.width + "x" + Screen.height + ", " + SystemInfo.graphicsDeviceName + ", " + SystemInfo.processorType + ")");
        }

        private double Ms { get { return _clock.Elapsed.TotalMilliseconds; } }

        private void Update()
        {
            var now = Ms;
            if (_frameStart > 0) _frames.Add((float)(now - _frameStart));
            _frameStart = now;
        }

        /// <summary>(Called by <see cref="PerfLogEnd"/>, after every other script's Update.)</summary>
        public void UpdatesDone() { _updateEnd = Ms; _updates.Add((float)(_updateEnd - _frameStart)); }

        private System.Collections.IEnumerator EndOfFrames()
        {
            var end = new WaitForEndOfFrame();
            while (true)
            {
                yield return end;
                if (_updateEnd > 0) _lates.Add((float)(Ms - _updateEnd));
                var mono = UnityEngine.Profiling.Profiler.GetMonoUsedSizeLong();
                if (mono > _lastMono) _allocs += mono - _lastMono;
                _lastMono = mono;
                if (Time.realtimeSinceStartup >= _reportAt) Report();
            }
        }

        private static float Avg(List<float> v) { if (v.Count == 0) return 0f; var s = 0f; foreach (var x in v) s += x; return s / v.Count; }
        private static float Pct(List<float> v, float p) { if (v.Count == 0) return 0f; var c = new List<float>(v); c.Sort(); return c[Mathf.Min(c.Count - 1, (int)(c.Count * p))]; }

        private void Report()
        {
            var n = Mathf.Max(1, _frames.Count);
            var gcs = System.GC.CollectionCount(0) - _gcs;
            Debug.Log(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "Ultra Puck perf: {0:F0} fps | frame avg {1:F2} ms, 99% {2:F2}, worst {3:F2} | update avg {4:F2} ms (99% {5:F2}) | draw+GUI avg {6:F2} ms (99% {7:F2}) | alloc {8:F1} KB/frame | {9} GCs | {10} renderers",
                n / Mathf.Max(0.001f, Avg(_frames) * n / 1000f), Avg(_frames), Pct(_frames, 0.99f), Pct(_frames, 1f),
                Avg(_updates), Pct(_updates, 0.99f), Avg(_lates), Pct(_lates, 0.99f), _allocs / 1024f / n, gcs,
                FindObjectsByType<Renderer>(FindObjectsSortMode.None).Length));
            _frames.Clear(); _updates.Clear(); _lates.Clear();
            _allocs = 0;
            _gcs = System.GC.CollectionCount(0);
            _reportAt = Time.realtimeSinceStartup + 5f;
            if (_quitAfter > 0 && Time.realtimeSinceStartup - _started >= _quitAfter) Application.Quit();
        }
    }

    /// <summary>Runs after every other script's Update, to mark where the updates end.</summary>
    [DefaultExecutionOrder(10000)]
    internal class PerfLogEnd : MonoBehaviour
    {
        private PerfLog _log;
        private void Update()
        {
            if (_log == null) _log = FindAnyObjectByType<PerfLog>();
            if (_log != null) _log.UpdatesDone();
        }
    }
}
