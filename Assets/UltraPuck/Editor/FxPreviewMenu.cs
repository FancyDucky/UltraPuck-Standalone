using UltraPuck.Game;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace UltraPuck.Editor
{
    /// <summary>
    /// Ultra Puck > FX preview > ...: a new, unsaved scene that plays a shortlist of effects side by side from above, as
    /// in a match, so they can be compared before one goes in the game. Press Play (it starts playing by itself).
    /// </summary>
    internal static class FxPreviewMenu
    {
        private const string Pack = "Assets/JMO Assets/Cartoon FX Remaster/CFXR Prefabs/";

        [MenuItem("Ultra Puck/FX preview/Shockwave candidates")]
        private static void Shockwave()
        {
            Open(new[]
            {
                ("Impacts/CFXR2 Ground Hit", "Ground Hit (as made)", false),
                ("Impacts/CFXR2 Ground Hit", "Ground Hit (laid flat)", true),
                ("Impacts/CFXR Impact Glowing HDR (Blue)", "Impact Glowing (Blue)", false),
                ("Explosions/CFXR2 WW Explosion", "WW Explosion", false),
            });
        }

        [MenuItem("Ultra Puck/FX preview/In the game (Experimental)")]
        private static void InGame()
        {
            // the copies the game plays (Assets/Resources/Fx), with the changes made to them
            Open(new[]
            {
                ("Assets/Resources/Fx/HitA", "Body check: Hit A (Red)", false),
                ("Assets/Resources/Fx/ShockwaveBlue", "Shockwave: Impact Glowing (Blue), shorter flare", false),
            });
        }

        [MenuItem("Ultra Puck/FX preview/Body check (Hit A)")]
        private static void BodyCheck()
        {
            Open(new[] { ("Impacts/CFXR Hit A (Red)", "Hit A (Red)", false) });
        }

        /// <summary>Where the scene with every effect is saved.</summary>
        public const string EveryEffectScene = "Assets/Scenes/FX Preview.unity";

        /// <summary>
        /// Every effect we have (the whole Cartoon FX pack, then the game's own copies in Resources/Fx), in a grid, each
        /// turned for the game's top-down view (<see cref="FxPreview.Turn"/>; the game's own copies as the game plays
        /// them). Made again from the files and saved as Assets/Scenes/FX Preview.unity, then opened and played.
        /// </summary>
        [MenuItem("Ultra Puck/FX preview/Every effect (FX Preview scene)")]
        private static void EveryEffect()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            MakeEveryEffectScene();
            EditorApplication.isPlaying = true;
        }

        /// <summary>Makes and saves the FX Preview scene (also for batch mode: -executeMethod UltraPuck.Editor.FxPreviewMenu.MakeEveryEffectScene).</summary>
        public static void MakeEveryEffectScene()
        {
            var list = new System.Collections.Generic.List<(string path, string name, bool flat, bool turn)>();
            var root = Pack.TrimEnd('/');
            var paths = new System.Collections.Generic.List<string>();
            foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { root })) paths.Add(AssetDatabase.GUIDToAssetPath(guid));
            paths.Sort(System.StringComparer.Ordinal);
            foreach (var path in paths)
            {
                var rel = path.Substring(root.Length + 1, path.Length - root.Length - 1 - ".prefab".Length);
                var folder = rel.Contains("/") ? rel.Substring(0, rel.LastIndexOf('/')) : "";
                var name = System.IO.Path.GetFileName(rel);
                foreach (var tag in new[] { "CFXR4 ", "CFXR3 ", "CFXR2 ", "CFXR " }) if (name.StartsWith(tag)) { name = name.Substring(tag.Length); break; }
                // (the sword trails are drawn flat in their own X-Y plane, facing a camera that looks along +Z as ours
                // does, so they're already right for the rink: turning them would leave them edge-on and unseen)
                var turn = !folder.StartsWith("Sword Trails");
                list.Add((path.Substring(0, path.Length - ".prefab".Length), folder + ": " + name, false, turn));
            }
            foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { "Assets/Resources/Fx" }))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                list.Add((path.Substring(0, path.Length - ".prefab".Length), "In the game: " + System.IO.Path.GetFileNameWithoutExtension(path), false, false));
            }
            var cols = Mathf.CeilToInt(Mathf.Sqrt(list.Count * 16f / 9f));
            var preview = Build(list.ToArray(), cols, 5f);
            // (the whole grid in view to start with: zoom in with the wheel)
            var rows = Mathf.CeilToInt(list.Count / (float)cols);
            Camera.main.orthographicSize = Mathf.Max(rows * preview.Spacing * 0.5f + 1f, cols * preview.Spacing * 0.5f * 9f / 16f + 1f);
            System.IO.Directory.CreateDirectory("Assets/Scenes");
            EditorSceneManager.SaveScene(EditorSceneManager.GetActiveScene(), EveryEffectScene);
            Debug.Log("FX preview: " + list.Count + " effects saved in " + EveryEffectScene);
        }

        /// <summary>
        /// Batch mode check: makes the FX Preview scene, starts every effect, moves each on by a moment and saves a
        /// picture of each row of the grid (to the folder in ULTRAPUCK_FXSHOT).
        /// </summary>
        public static void ShotEveryEffect()
        {
            var folder = System.Environment.GetEnvironmentVariable("ULTRAPUCK_FXSHOT");
            if (string.IsNullOrEmpty(folder)) folder = "Temp/FxShots";
            System.IO.Directory.CreateDirectory(folder);
            MakeEveryEffectScene();
            var preview = Object.FindFirstObjectByType<FxPreview>();
            var cam = Camera.main;
            for (var i = 0; i < preview.Prefabs.Length; i++)
            {
                if (preview.Prefabs[i] == null) continue;
                var go = preview.Play(i);
                foreach (var ps in go.GetComponentsInChildren<ParticleSystem>(true))
                    if (ps.transform.parent == null || ps.transform.parent.GetComponentInParent<ParticleSystem>() == null)
                        ps.Simulate(0.35f, true, true);
            }
            var cols = preview.Columns;
            var rows = Mathf.CeilToInt(preview.Prefabs.Length / (float)cols);
            const int cell = 300;
            var rt = new RenderTexture(cols * cell, cell, 24);
            cam.targetTexture = rt;
            cam.orthographicSize = preview.Spacing * 0.5f;
            cam.aspect = cols;
            for (var r = 0; r < rows; r++)
            {
                cam.transform.position = new Vector3(0f, preview.Spot(r * cols).y, -10f);
                cam.Render();
                RenderTexture.active = rt;
                var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
                tex.Apply();
                System.IO.File.WriteAllBytes(System.IO.Path.Combine(folder, "fx-row" + r + ".png"), tex.EncodeToPNG());
                Object.DestroyImmediate(tex);
                var names = "";
                for (var k = r * cols; k < Mathf.Min(preview.Prefabs.Length, (r + 1) * cols); k++) names += (names.Length > 0 ? " | " : "") + preview.Names[k];
                Debug.Log("FX preview row " + r + ": " + names);
            }
            RenderTexture.active = null;
            cam.targetTexture = null;
        }

        private static void Open((string path, string name, bool flat)[] list)
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            var full = new (string path, string name, bool flat, bool turn)[list.Length];
            for (var i = 0; i < list.Length; i++) full[i] = (list[i].path, list[i].name, list[i].flat, false);
            Build(full, 0, 4f);
            EditorApplication.isPlaying = true;
        }

        private static FxPreview Build((string path, string name, bool flat, bool turn)[] list, int columns, float spacing)
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            // the camera as in a match: looking straight down at the rink, its dark floor behind
            var cam = new GameObject("Main Camera").AddComponent<Camera>();
            cam.tag = "MainCamera";
            cam.orthographic = true;
            cam.orthographicSize = 4f;
            cam.transform.position = new Vector3(0f, 0f, -10f);
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.13f, 0.13f, 0.13f);
            new GameObject("Light").AddComponent<Light>().type = LightType.Directional;

            var preview = new GameObject("FX preview").AddComponent<FxPreview>();
            preview.Prefabs = new GameObject[list.Length];
            preview.Names = new string[list.Length];
            preview.Flat = new bool[list.Length];
            preview.Turn = new bool[list.Length];
            preview.Columns = columns;
            preview.Spacing = spacing;
            for (var i = 0; i < list.Length; i++)
            {
                preview.Prefabs[i] = AssetDatabase.LoadAssetAtPath<GameObject>((list[i].path.StartsWith("Assets/") ? "" : Pack) + list[i].path + ".prefab");
                preview.Names[i] = list[i].name;
                preview.Flat[i] = list[i].flat;
                preview.Turn[i] = list[i].turn;
                if (preview.Prefabs[i] == null) Debug.LogWarning("FX preview: no " + list[i].path);
                // a player-sized disc (1 across) beside each, for scale
                var disc = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                disc.name = "Player size";
                Object.DestroyImmediate(disc.GetComponent<Collider>());
                var spot = preview.Spot(i);
                disc.transform.position = new Vector3(spot.x - 1.2f, spot.y, 4f); // (well behind, so it never hides an effect)
                disc.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
                disc.transform.localScale = new Vector3(1f, 0.05f, 1f);
            }
            return preview;
        }
    }
}
