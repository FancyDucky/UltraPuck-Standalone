using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace UltraPuck.Editor
{
    /// <summary>
    /// Ultra Puck > Build Windows, or from the command line:
    /// Unity.exe -batchmode -quit -projectPath "..." -executeMethod UltraPuck.Editor.BuildScript.BuildWindows
    /// Puts the game in Builds/Windows/UltraPuck.exe.
    /// </summary>
    public static class BuildScript
    {
        private const string ScenePath = "Assets/Scenes/Rink.unity";
        private const string FlatPath = "Assets/Resources/Flat.mat";
        private const string DefaultOutput = "Builds/Windows/UltraPuck.exe";
        /// <summary>
        /// Builds/Windows/UltraPuck.exe, or env var ULTRAPUCK_BUILD_OUT (a folder) for a test build while the usual
        /// copy is open (the build can't replace a running exe).
        /// </summary>
        private static string Output
        {
            get
            {
                var dir = System.Environment.GetEnvironmentVariable("ULTRAPUCK_BUILD_OUT");
                return string.IsNullOrEmpty(dir) ? DefaultOutput : Path.Combine(dir, "UltraPuck.exe");
            }
        }

        [MenuItem("Ultra Puck/Build Windows")]
        public static void BuildWindows()
        {
            Prepare();
            // the version comes from version.txt (the release script bumps it; the updater compares it)
            if (File.Exists("version.txt")) PlayerSettings.bundleVersion = File.ReadAllText("version.txt").Trim();
            // straight into the game: no "Made with Unity" logo first (allowed on every Unity 6 plan)
            PlayerSettings.SplashScreen.show = false;
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = Output,
                target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.None,
            });
            var ok = report.summary.result == BuildResult.Succeeded;
            // Steam's test app id (480) next to the exe, until the game has its own; Steam won't start without it
            if (ok && File.Exists("steam_appid.txt")) File.Copy("steam_appid.txt", Path.Combine(Path.GetDirectoryName(Output), "steam_appid.txt"), true);
            if (ok) CopyClipMusic(Path.Combine(Path.GetDirectoryName(Output), "UltraPuck_Data"));
            Debug.Log("Ultra Puck build: " + report.summary.result + " (" + report.summary.totalErrors + " errors) -> " + Path.GetFullPath(Output));
            if (Application.isBatchMode) EditorApplication.Exit(ok ? 0 : 1);
        }

        /// <summary>
        /// The songs as plain files in the built game's StreamingAssets/ClipMusic: the game streams its own copies,
        /// which Unity can't hand over as samples, and replay clips mix the song that was playing into their sound.
        /// </summary>
        private static void CopyClipMusic(string data)
        {
            var to = Path.Combine(data, "StreamingAssets", "ClipMusic");
            Directory.CreateDirectory(to);
            foreach (var f in Directory.GetFiles("Assets/UltraPuck/Resources/UltraPuck/Music", "*.*", SearchOption.AllDirectories))
            {
                var ext = Path.GetExtension(f).ToLowerInvariant();
                if (ext != ".mp3" && ext != ".wav" && ext != ".m4a") continue;
                File.Copy(f, Path.Combine(to, Path.GetFileName(f)), true);
            }
        }

        private const string LinuxOutput = "Builds/Linux/UltraPuck.x86_64";

        /// <summary>
        /// Ultra Puck > Build Linux (for the Steam Deck), or -executeMethod UltraPuck.Editor.BuildScript.BuildLinux.
        /// Puts the game in Builds/Linux/UltraPuck.x86_64.
        /// </summary>
        [MenuItem("Ultra Puck/Build Linux")]
        public static void BuildLinux()
        {
            Prepare();
            if (File.Exists("version.txt")) PlayerSettings.bundleVersion = File.ReadAllText("version.txt").Trim();
            PlayerSettings.SplashScreen.show = false;
            // Mono like Windows (needs Unity's "Linux Build Support (Mono)" module)
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = LinuxOutput,
                target = BuildTarget.StandaloneLinux64,
                options = BuildOptions.None,
            });
            var ok = report.summary.result == BuildResult.Succeeded;
            if (ok && File.Exists("steam_appid.txt")) File.Copy("steam_appid.txt", Path.Combine(Path.GetDirectoryName(LinuxOutput), "steam_appid.txt"), true);
            Debug.Log("Ultra Puck Linux build: " + report.summary.result + " (" + report.summary.totalErrors + " errors) -> " + Path.GetFullPath(LinuxOutput));
            if (Application.isBatchMode) EditorApplication.Exit(ok ? 0 : 1);
        }

        private const string AndroidOutput = "Builds/Android/UltraPuck.apk";
        private const string AndroidListFile = "files.txt"; // GamePaths.ListFile (internal to the game)

        /// <summary>
        /// Ultra Puck > Build Android, or -executeMethod UltraPuck.Editor.BuildScript.BuildAndroid (Tools/build-android.ps1).
        /// Only on request: the release (Tools/release.ps1) doesn't build it. Puts an installable APK in
        /// Builds/Android/UltraPuck.apk (or env var ULTRAPUCK_ANDROID_OUT, a folder), signed with this PC's debug key
        /// (so updates install over each other only when built on the same PC). IL2CPP + ARM64 (Mono can't do 64-bit
        /// Android), landscape only. Needs Unity's Android Build Support module (with the SDK, NDK and OpenJDK).
        /// Leaves the editor switched back to Windows afterwards.
        /// </summary>
        [MenuItem("Ultra Puck/Build Android (APK)")]
        public static void BuildAndroid()
        {
            Prepare();
            var version = File.Exists("version.txt") ? File.ReadAllText("version.txt").Trim() : "0.0.0";
            PlayerSettings.bundleVersion = version;
            PlayerSettings.SplashScreen.show = false;
            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, "com.ultrapuck.game");
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
            PlayerSettings.SetManagedStrippingLevel(NamedBuildTarget.Android, ManagedStrippingLevel.Minimal);
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
            PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel26;
            PlayerSettings.Android.bundleVersionCode = VersionCode(version);
            PlayerSettings.Android.forceInternetPermission = true; // online by IP
            PlayerSettings.Android.useCustomKeystore = false;      // the debug key: an APK to sideload
            PlayerSettings.defaultInterfaceOrientation = UIOrientation.AutoRotation;
            PlayerSettings.allowedAutorotateToPortrait = false;
            PlayerSettings.allowedAutorotateToPortraitUpsideDown = false;
            PlayerSettings.allowedAutorotateToLandscapeLeft = true;
            PlayerSettings.allowedAutorotateToLandscapeRight = true;
            EditorUserBuildSettings.buildAppBundle = false;

            var output = AndroidOutput;
            var dir = System.Environment.GetEnvironmentVariable("ULTRAPUCK_ANDROID_OUT");
            if (!string.IsNullOrEmpty(dir)) output = Path.Combine(dir, "UltraPuck.apk");
            Directory.CreateDirectory(Path.GetDirectoryName(output));

            // the list of StreamingAssets files, packed with them: the game copies them out of the APK at first start
            // (GamePaths.Unpack), since Android can't list or read files inside the APK with System.IO
            var list = Path.Combine("Assets/StreamingAssets", AndroidListFile);
            WriteFileList(list, version);
            BuildReport report;
            try
            {
                report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
                {
                    scenes = new[] { ScenePath },
                    locationPathName = output,
                    target = BuildTarget.Android,
                    targetGroup = BuildTargetGroup.Android,
                    options = BuildOptions.None,
                });
            }
            finally
            {
                File.Delete(list);
                if (File.Exists(list + ".meta")) File.Delete(list + ".meta");
            }
            var ok = report.summary.result == BuildResult.Succeeded;
            Debug.Log("Ultra Puck Android build: " + report.summary.result + " (" + report.summary.totalErrors + " errors) -> " + Path.GetFullPath(output));
            // back to Windows, so the next ordinary build (and opening the editor) doesn't have to switch first
            EditorUserBuildSettings.SwitchActiveBuildTarget(BuildTargetGroup.Standalone, BuildTarget.StandaloneWindows64);
            if (Application.isBatchMode) EditorApplication.Exit(ok ? 0 : 1);
        }

        /// <summary>0.1.98 -> 10098: Android wants a whole number that goes up with every version.</summary>
        private static int VersionCode(string version)
        {
            var parts = version.Split('.');
            int a = 0, b = 0, c = 0;
            if (parts.Length > 0) int.TryParse(parts[0], out a);
            if (parts.Length > 1) int.TryParse(parts[1], out b);
            if (parts.Length > 2) int.TryParse(parts[2], out c);
            return System.Math.Max(1, a * 1000000 + b * 10000 + c);
        }

        private static void WriteFileList(string list, string version)
        {
            var root = "Assets/StreamingAssets";
            var sb = new System.Text.StringBuilder();
            sb.Append(version).Append(' ').Append(System.DateTime.UtcNow.Ticks).Append('\n'); // the stamp: a new build unpacks again
            var files = Directory.GetFiles(root, "*", SearchOption.AllDirectories);
            System.Array.Sort(files, System.StringComparer.Ordinal);
            foreach (var f in files)
            {
                if (f.EndsWith(".meta") || Path.GetFileName(f) == AndroidListFile) continue;
                sb.Append(f.Substring(root.Length + 1).Replace('\\', '/')).Append('\n');
            }
            File.WriteAllText(list, sb.ToString());
        }

        /// <summary>Makes sure the scene, the flat material and the player settings exist (safe to run any time).</summary>
        [MenuItem("Ultra Puck/Set Up Project")]
        public static void Prepare()
        {
            if (!File.Exists(ScenePath))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(ScenePath));
                // the game builds itself at runtime (GameRunner), so the scene only needs the default camera
                var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
                EditorSceneManager.SaveScene(scene, ScenePath);
            }
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };

            if (!File.Exists(FlatPath))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FlatPath));
                AssetDatabase.CreateAsset(new Material(Shader.Find("Sprites/Default")), FlatPath);
            }

            PlayerSettings.productName = "Ultra Puck";
            // Mono, not IL2CPP: mods can then be loaded as ordinary C# DLLs
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone, ScriptingImplementation.Mono2x);
            // borderless at the monitor's own size from the first frame (Settings.WindowMode's default; 1280x720 is for windowed)
            PlayerSettings.fullScreenMode = FullScreenMode.FullScreenWindow;
            PlayerSettings.defaultIsNativeResolution = true;
            PlayerSettings.defaultScreenWidth = 1280;
            PlayerSettings.defaultScreenHeight = 720;
            PlayerSettings.resizableWindow = true;
            PlayerSettings.runInBackground = true;
            AssetDatabase.SaveAssets();
        }
    }
}
