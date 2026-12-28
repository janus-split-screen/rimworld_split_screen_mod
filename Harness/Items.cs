using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using SplitScreen;
using UnityEngine;
using Verse;

namespace SplitScreenHarness;

/// Outlines everything that the highlight can get to, to see on a picture what it misses.
[HarmonyPatch(typeof(Overlay), nameof(Overlay.Draw))]
public static class Kit_Items {
    public static bool Show;

    /// Walks from the highlight in all directions, as the d-pad would, and gives what it never gets to.
    public static List<Nav.Item> Unreachable(Player p, Window w) {
        var all = p.Nav.Items; bool Mine(int i) => all[i].Window == w && all[i].Visible;
        var seen = new HashSet<int>(); var queue = new Queue<int>();
        int start = p.Nav.Focus is { } f ? all.FindIndex(i => i.Window == w && (i.Rect.center - f.center).sqrMagnitude < 2) : -1;
        if (start < 0) return all.FindAll(i => i.Window == w && i.Visible);
        seen.Add(start); queue.Enqueue(start);
        while (queue.Count > 0) {
            var from = all[queue.Dequeue()];
            foreach (var d in new[] { Vector2.up, Vector2.down, Vector2.left, Vector2.right }) {
                if (from.Kind == Nav.Kind.Slider && (from.Upright ? d.y : d.x) != 0) continue;
                int n = p.Nav.Next(w, from.Rect, d, false);
                if (n >= 0 && seen.Add(n)) queue.Enqueue(n);
            }
        }
        var left = new List<Nav.Item>();
        for (int i = 0; i < all.Count; i++) if (Mine(i) && !seen.Contains(i) && !seen.Any(j => (all[j].Rect.center - all[i].Rect.center).sqrMagnitude < 4)) left.Add(all[i]);
        return left;
    }

    private static void Postfix(Player p) {
        if (!Show || p.Nav.Target() is not { } w) return;
        float s = Prefs.UIScale;
        foreach (var i in p.Nav.Items) {
            if (!i.Visible) continue;
            GUI.color = i.Window != w ? new Color(0.5f, 0.5f, 0.5f) : i.Kind switch { Nav.Kind.Button => Color.green, Nav.Kind.Slider => Color.cyan, Nav.Kind.Text => Color.magenta, Nav.Kind.Cell => Color.yellow, _ => Color.red };
            Widgets.DrawBox(new Rect(i.Rect.x / s, i.Rect.y / s, i.Rect.width / s, i.Rect.height / s));
        }
        GUI.color = Color.white;
    }
}
