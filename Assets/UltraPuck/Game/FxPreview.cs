using UnityEngine;

namespace UltraPuck.Game
{
    /// <summary>
    /// Editor-only helper for choosing effects (Ultra Puck > FX preview): plays a row of particle effects side by side,
    /// over and over, seen from above as in a match, each next to a player-sized disc and named underneath. Never used
    /// by the game itself.
    /// </summary>
    public sealed class FxPreview : MonoBehaviour
    {
        public GameObject[] Prefabs = new GameObject[0];
        public string[] Names = new string[0];
        /// <summary>Per effect: lay it flat towards the camera (for effects made to lie on a 3D floor).</summary>
        public bool[] Flat = new bool[0];
        public float Spacing = 4f, Every = 1.6f, Size = 1f;

        private float _next;

        private float X(int i) { return (i - (Prefabs.Length - 1) * 0.5f) * Spacing; }

        private void Update()
        {
            if (Time.time < _next) return;
            _next = Time.time + Every;
            for (var i = 0; i < Prefabs.Length; i++)
            {
                if (Prefabs[i] == null) continue;
                var go = Instantiate(Prefabs[i], new Vector3(X(i), 0f, 0f), Prefabs[i].transform.rotation);
                if (i < Flat.Length && Flat[i]) go.transform.rotation = Quaternion.identity;
                go.transform.localScale = Vector3.one * Size;
                foreach (var l in go.GetComponentsInChildren<Light>(true)) l.enabled = false; // (as in the game, which is unlit)
                Destroy(go, Every * 2f);
            }
        }

        private void OnGUI()
        {
            var cam = Camera.main;
            if (cam == null) return;
            var style = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.UpperCenter, fontSize = 18, wordWrap = true };
            for (var i = 0; i < Prefabs.Length; i++)
            {
                var p = cam.WorldToScreenPoint(new Vector3(X(i), -2.2f, 0f));
                GUI.Label(new Rect(p.x - 140f, Screen.height - p.y, 280f, 60f), i < Names.Length ? Names[i] : "", style);
            }
        }
    }
}
