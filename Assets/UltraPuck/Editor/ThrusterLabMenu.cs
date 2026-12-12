using UltraPuck.Game;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace UltraPuck.Editor
{
    /// <summary>Ultra Puck > Thruster lab: a copy of the Rink scene with a <see cref="ThrusterLab"/> in it, saved and played.</summary>
    internal static class ThrusterLabMenu
    {
        public const string Scene = "Assets/Scenes/Thruster Lab.unity";

        [MenuItem("Ultra Puck/Thruster lab")]
        private static void Open()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            if (System.IO.File.Exists(Scene)) EditorSceneManager.OpenScene(Scene);
            else MakeScene();
            Selection.activeGameObject = Object.FindAnyObjectByType<ThrusterLab>()?.gameObject;
            EditorApplication.isPlaying = true;
        }

        /// <summary>Makes the lab scene from the Rink scene (also for batch mode: -executeMethod UltraPuck.Editor.ThrusterLabMenu.MakeScene).</summary>
        public static void MakeScene()
        {
            EditorSceneManager.OpenScene("Assets/Scenes/Rink.unity");
            new GameObject("Thruster lab").AddComponent<ThrusterLab>();
            EditorSceneManager.SaveScene(EditorSceneManager.GetActiveScene(), Scene);
        }
    }
}
