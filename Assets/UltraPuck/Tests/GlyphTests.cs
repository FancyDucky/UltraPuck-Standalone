using NUnit.Framework;
using UltraPuck.Game;
using UnityEngine.InputSystem;

namespace UltraPuck.Tests
{
    /// <summary>Button pictures: any key or mouse button an action can be bound to has a picture (a card's "Press ... to use." was a blank square).</summary>
    public class GlyphTests
    {
        [Test]
        public void EveryUsualKeyAndMouseButtonHasAPicture()
        {
            var keys = new System.Collections.Generic.List<Key>();
            for (var k = Key.A; k <= Key.Z; k++) keys.Add(k);
            for (var k = Key.Digit1; k <= Key.Digit0; k++) keys.Add(k);
            for (var k = Key.F1; k <= Key.F12; k++) keys.Add(k);
            for (var k = Key.Numpad0; k <= Key.Numpad9; k++) keys.Add(k);
            keys.AddRange(new[]
            {
                Key.Space, Key.Enter, Key.Tab, Key.Escape, Key.LeftShift, Key.RightShift, Key.LeftCtrl, Key.RightCtrl,
                Key.LeftAlt, Key.RightAlt, Key.Backspace, Key.Delete, Key.Home, Key.End, Key.Insert, Key.PageUp, Key.PageDown,
                Key.CapsLock, Key.Minus, Key.Equals, Key.Comma, Key.Period, Key.Slash, Key.Backslash, Key.Semicolon,
                Key.Quote, Key.Backquote, Key.LeftBracket, Key.RightBracket, Key.UpArrow, Key.DownArrow, Key.LeftArrow,
                Key.RightArrow, Key.NumpadEnter, Key.NumpadPlus, Key.NumpadMinus, Key.NumpadMultiply, Key.NumpadDivide,
            });
            for (var m = Controls.MouseLeft; m <= Controls.MouseForward; m++) keys.Add((Key)m);
            foreach (var k in keys)
            {
                var label = Controls.KeyName(k);
                Assert.IsNotNull(InputIcons.ForKeyLabel(label), k + " (\"" + label + "\") has a picture");
            }
        }
    }
}
