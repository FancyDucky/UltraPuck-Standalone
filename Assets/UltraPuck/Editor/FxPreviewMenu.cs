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

        private static void Open((string path, string name, bool flat)[] list)
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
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
            for (var i = 0; i < list.Length; i++)
            {
                preview.Prefabs[i] = AssetDatabase.LoadAssetAtPath<GameObject>((list[i].path.StartsWith("Assets/") ? "" : Pack) + list[i].path + ".prefab");
                preview.Names[i] = list[i].name;
                preview.Flat[i] = list[i].flat;
                if (preview.Prefabs[i] == null) Debug.LogWarning("FX preview: no " + list[i].path);
                // a player-sized disc (1 across) beside each, for scale
                var disc = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                disc.name = "Player size";
                Object.DestroyImmediate(disc.GetComponent<Collider>());
                disc.transform.position = new Vector3((i - (list.Length - 1) * 0.5f) * preview.Spacing - 1.2f, 0f, 0.5f);
                disc.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
                disc.transform.localScale = new Vector3(1f, 0.05f, 1f);
            }
            EditorApplication.isPlaying = true;
        }
    }
}
