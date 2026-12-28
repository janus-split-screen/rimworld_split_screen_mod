using RimWorld;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace SplitScreen;

/// The on-screen keyboard for a controller. What it types goes to the text field that has the focus.
public sealed class Typing {
    private static readonly string[] small = { "1234567890", "qwertyuiop", "asdfghjkl'", "zxcvbnm,.-" }, big = { "!?@#%&*()=", "QWERTYUIOP", "ASDFGHJKL\"", "ZXCVBNM;:_" };
    private int x = 4, y = 2; private bool shift;
    private string[] Rows => shift ? big : small;

    /// False when done.
    public bool Drive(Player p, PadState s, Btn pressed) {
        var d = Pads.Step(p, s);
        if (d != Vector2.zero) { x = (x + (int) d.x + 10) % 10; y = (y + (int) d.y + 4) % 4; SoundDefOf.Mouseover_Standard.PlayOneShotOnCamera(); }
        if ((pressed & Btn.A) != 0) { Type(p, Rows[y][x]); shift = false; }
        if ((pressed & Btn.Y) != 0) Type(p, ' ');
        if ((pressed & Btn.X) != 0) p.Gui.Keys.Enqueue((KeyCode.Backspace, '\0'));
        if ((pressed & Btn.LB) != 0) shift = !shift;
        return (pressed & (Btn.B | Btn.Start)) == 0;
    }

    private static void Type(Player p, char c) { p.Gui.Keys.Enqueue((KeyCode.None, c)); SoundDefOf.Click.PlayOneShotOnCamera(); }

    public void Draw(Player p) {
        const float k = 34, gap = 4; float w = 10 * (k + gap) + 16, h = 4 * (k + gap) + 16;
        var focus = p.Pointer.Pos.y / Prefs.UIScale;
        var r = new Rect((UI.screenWidth - w) / 2, focus < UI.screenHeight * 0.5f ? UI.screenHeight - h - 45 : 10, w, h);
        GUI.color = new Color(0.08f, 0.09f, 0.11f, 0.97f); GUI.DrawTexture(r, BaseContent.WhiteTex);
        GUI.color = p.Color; Widgets.DrawBox(r);
        Text.Font = GameFont.Small; Text.Anchor = TextAnchor.MiddleCenter;
        for (int j = 0; j < 4; j++) for (int i = 0; i < 10; i++) {
            var c = new Rect(r.x + 10 + i * (k + gap), r.y + 10 + j * (k + gap), k, k);
            GUI.color = i == x && j == y ? p.Color : new Color(0.2f, 0.22f, 0.26f); GUI.DrawTexture(c, BaseContent.WhiteTex);
            GUI.color = i == x && j == y ? Color.black : Color.white; Widgets.Label(c, Rows[j][i].ToString());
        }
        Text.Font = GameFont.Small; Text.Anchor = TextAnchor.UpperLeft; GUI.color = Color.white;
    }
}
