using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;

namespace UltraPuck.Editor
{
    /// <summary>
    /// Makes the TextMeshPro font assets the cards draw with (Inter Regular and Bold, from the .ttf files in
    /// Resources/Fonts) next to them. Only needed again if the font files change:
    /// Unity.exe -batchmode -quit -projectPath . -executeMethod UltraPuck.Editor.FontAssets.Make
    /// </summary>
    public static class FontAssets
    {
        [MenuItem("Ultra Puck/Make card fonts")]
        public static void Make()
        {
            var bold = One("Inter-Bold");
            var regular = One("Inter-Regular");
            // <b> in regular text uses the real bold, not a thickened regular
            regular.fontWeightTable[7].regularTypeface = bold; // (the array itself: its pairs are structs)
            EditorUtility.SetDirty(regular);
            AssetDatabase.SaveAssets();
            KeepUnderlay();
            Debug.Log("Ultra Puck: card fonts made");
        }

        /// <summary>
        /// A saved material with the underlay on, so builds keep that version of the text shader (the cards' outline
        /// and soft shadow turn it on at run time; with no material using it, the build leaves it out).
        /// </summary>
        [MenuItem("Ultra Puck/Keep card text underlay")]
        public static void KeepUnderlay()
        {
            var regular = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>("Assets/Resources/Fonts/Inter-Regular SDF.asset");
            var path = "Assets/Resources/Fonts/Inter-Regular SDF Underlay.mat";
            AssetDatabase.DeleteAsset(path);
            var m = new Material(regular.material);
            m.EnableKeyword("UNDERLAY_ON");
            AssetDatabase.CreateAsset(m, path);
            AssetDatabase.SaveAssets();
        }

        private static TMP_FontAsset One(string name)
        {
            var font = AssetDatabase.LoadAssetAtPath<Font>("Assets/Resources/Fonts/" + name + ".ttf");
            if (font == null) throw new System.Exception("Missing Assets/Resources/Fonts/" + name + ".ttf");
            var path = "Assets/Resources/Fonts/" + name + " SDF.asset";
            AssetDatabase.DeleteAsset(path);
            var fa = TMP_FontAsset.CreateFontAsset(font, 90, 9, GlyphRenderMode.SDFAA, 1024, 1024, AtlasPopulationMode.Dynamic, true);
            fa.name = name + " SDF";
            fa.isMultiAtlasTexturesEnabled = true; // (letters are added to the atlas as they are first shown)
            // the full shader (outline and underlay for the cards' outline / soft shadow), not the mobile one
            fa.material.shader = Shader.Find("TextMeshPro/Distance Field");
            fa.material.name = name + " SDF Material";
            AssetDatabase.CreateAsset(fa, path);
            for (var i = 0; i < fa.atlasTextures.Length; i++)
            {
                fa.atlasTextures[i].name = name + " SDF Atlas " + i;
                AssetDatabase.AddObjectToAsset(fa.atlasTextures[i], fa);
            }
            AssetDatabase.AddObjectToAsset(fa.material, fa);
            EditorUtility.SetDirty(fa);
            AssetDatabase.SaveAssets();
            return fa;
        }
    }
}
