using TMPro;
using UnityEngine;

namespace UltraPuck.Game
{
    /// <summary>
    /// A piece of card text: TextMeshPro in Inter (sharp at any size, real bold), set up with the same numbers the
    /// cards used for Unity's old TextMesh (font size × character size, an anchor, a line alignment) so the layout
    /// code didn't have to change. Sits next to the TextMeshPro on the same object.
    /// </summary>
    public sealed class CardText : MonoBehaviour
    {
        /// <summary>
        /// TextMeshPro size for one unit of TextMesh "font size × character size": Inter at this size is as wide as
        /// the old font was (so the notes wrap the same), and its lines are as tall.
        /// </summary>
        public const float Scale = 0.933f;

        private static TMP_FontAsset _regular, _bold;

        public static TMP_FontAsset Regular { get { if (_regular == null) _regular = Resources.Load<TMP_FontAsset>("Fonts/Inter-Regular SDF"); return _regular; } }
        public static TMP_FontAsset Bold { get { if (_bold == null) _bold = Resources.Load<TMP_FontAsset>("Fonts/Inter-Bold SDF"); return _bold; } }

        public TextMeshPro Tmp;
        private int _fontSize = 100;
        private float _charSize = 0.01f, _lineSpacing = 1f;
        private FontStyle _style;
        private TextAnchor _anchor = TextAnchor.MiddleCenter;
        private TextAlignment _alignment = TextAlignment.Center;

        /// <summary>Card text on a new object (its place is set after: the object becomes a RectTransform).</summary>
        public static CardText Make(GameObject go)
        {
            var tmp = go.AddComponent<TextMeshPro>();
            tmp.font = Regular;
            tmp.textWrappingMode = TextWrappingModes.NoWrap;
            tmp.overflowMode = TextOverflowModes.Overflow;
            tmp.richText = true;
            tmp.rectTransform.sizeDelta = Vector2.zero; // an anchor point, like TextMesh: the alignment says which way the text goes from it
            var ct = go.AddComponent<CardText>();
            ct.Tmp = tmp;
            ct.Restyle();
            return ct;
        }

        public string text { get { return Tmp.text; } set { Tmp.text = value; } }
        public Color color { get { return Tmp.color; } set { Tmp.color = value; } }
        public int fontSize { get { return _fontSize; } set { _fontSize = value; Resize(); } }
        public float characterSize { get { return _charSize; } set { _charSize = value; Resize(); } }
        public FontStyle fontStyle { get { return _style; } set { _style = value; Restyle(); } }
        public TextAnchor anchor { get { return _anchor; } set { _anchor = value; Restyle(); } }
        public TextAlignment alignment { get { return _alignment; } set { _alignment = value; Restyle(); } }

        /// <summary>TextMesh's line spacing (1 = the font's own), as TextMeshPro's extra spacing.</summary>
        public float lineSpacing { get { return _lineSpacing; } set { _lineSpacing = value; Tmp.lineSpacing = (value - 1f) * 121f; } }

        private void Resize() { Tmp.fontSize = _fontSize * _charSize * Scale; }

        private void Restyle()
        {
            var bold = _style == FontStyle.Bold || _style == FontStyle.BoldAndItalic;
            var font = bold ? Bold : Regular;
            if (Tmp.font != font) Tmp.font = font;
            Tmp.fontStyle = _style == FontStyle.Italic || _style == FontStyle.BoldAndItalic ? FontStyles.Italic : FontStyles.Normal;
            Tmp.horizontalAlignment = _alignment == TextAlignment.Left ? HorizontalAlignmentOptions.Left
                : _alignment == TextAlignment.Right ? HorizontalAlignmentOptions.Right : HorizontalAlignmentOptions.Center;
            var a = (int)_anchor; // Upper* 0-2, Middle* 3-5, Lower* 6-8
            Tmp.verticalAlignment = a < 3 ? VerticalAlignmentOptions.Top : a < 6 ? VerticalAlignmentOptions.Middle : VerticalAlignmentOptions.Bottom;
            var col = a % 3;
            Tmp.rectTransform.pivot = new Vector2(col * 0.5f, a < 3 ? 1f : a < 6 ? 0.5f : 0f);
            Resize();
        }

        /// <summary>
        /// A thin dark line round the letters: the material's underlay, grown a little and not moved, so it sits
        /// behind them (an outline proper eats into thin letters on small cards and greys them).
        /// </summary>
        public void Outline(float width, Color colour) { Shadow(colour, width, 0.05f, 0f, 0f); }

        /// <summary>A soft shadow under the letters (the material's underlay), dropped a little.</summary>
        public void Shadow(Color colour, float dilate, float softness, float dropX, float dropY)
        {
            var m = Tmp.fontMaterial;
            m.EnableKeyword(ShaderUtilities.Keyword_Underlay);
            m.SetColor(ShaderUtilities.ID_UnderlayColor, colour);
            m.SetFloat(ShaderUtilities.ID_UnderlayDilate, dilate);
            m.SetFloat(ShaderUtilities.ID_UnderlaySoftness, softness);
            m.SetFloat(ShaderUtilities.ID_UnderlayOffsetX, dropX);
            m.SetFloat(ShaderUtilities.ID_UnderlayOffsetY, dropY);
            Tmp.UpdateMeshPadding();
        }

        /// <summary>A soft halo in the letters' own colours (for the glow copies): the letters grown and blurred.</summary>
        public void Halo(float dilate, float softness)
        {
            var m = Tmp.fontMaterial;
            m.SetFloat(ShaderUtilities.ID_FaceDilate, dilate);
            m.SetFloat(ShaderUtilities.ID_OutlineSoftness, softness);
            Tmp.extraPadding = true;
            Tmp.UpdateMeshPadding();
        }
    }
}
