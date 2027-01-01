using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using UnityEngine;
using Verse;

namespace SplitScreen;

/// Interface state that the game and the engine keep in static fields, of which every player needs their own.
public static class StaticSwap {
    /// Save gets what it gave for this player the last time, to use again: this runs many times a frame, and what it made anew
    /// each time was enough to have the memory cleaned up every fraction of a second.
    private abstract class Slot { public abstract object Save(object kept); public abstract void Load(object o); public virtual void Fresh() { } }

    private sealed class Field<T>(FieldInfo f) : Slot {
        private readonly HarmonyLib.AccessTools.FieldRef<T> value = HarmonyLib.AccessTools.StaticFieldRefAccess<T>(f);
        public override object Save(object kept) { var box = kept as StrongBox<T> ?? new StrongBox<T>(); box.Value = value(); return box; }
        public override void Load(object o) => value() = o is StrongBox<T> box ? box.Value : default;
        // Otherwise the new player would go on with the very list or table of the one before.
        public override void Fresh() { if (value() is ICollection and not Array and var c && c.GetType().GetConstructor(Type.EmptyTypes) != null) value() = (T) Activator.CreateInstance(c.GetType()); }
    }

    private static Slot Of(FieldInfo f) => (Slot) Activator.CreateInstance(typeof(Field<>).MakeGenericType(f.FieldType), f);

    /// For readonly collections: the contents move, the object stays.
    private sealed class ListSlot(IList list) : Slot {
        public override object Save(object kept) { if (list.Count == 0) return null; var a = new object[list.Count]; list.CopyTo(a, 0); return a; }
        public override void Load(object o) { list.Clear(); if (o is object[] a) foreach (var x in a) list.Add(x); }
    }

    private sealed class DictSlot(IDictionary dict, bool startsEmpty) : Slot {
        public override object Save(object kept) { if (dict.Count == 0) return null; var l = new List<DictionaryEntry>(dict.Count); foreach (DictionaryEntry e in dict) l.Add(e); return l; }
        public override void Load(object o) { dict.Clear(); if (o is List<DictionaryEntry> l) foreach (var e in l) dict[e.Key] = e.Value; }
        public override void Fresh() { if (startsEmpty) dict.Clear(); }
    }

    private sealed class SetSlot(HashSet<int> set) : Slot {
        public override object Save(object kept) => set.Count == 0 ? null : new List<int>(set);
        public override void Load(object o) { set.Clear(); if (o is List<int> l) set.UnionWith(l); }
    }

    private static readonly List<Slot> slots = new();

    public static void Setup() {
        // The counter for the ids of named controls is everybody's, and each player has names of their own. Otherwise two players'
        // text fields get the same id, share one cursor in the engine, and typing goes to the start of the text.
        All(typeof(GUI), "Material", "skin", "nextNamedControlId");
        One(typeof(UnityStubs.Internal.TextFocus), "ReadOnlyId");
        All(typeof(GUIUtility), "nextControlId", "stateObjects");
        All(typeof(TooltipHandler));
        All(typeof(Verse.Sound.MouseoverSounds)); // else every frame sounds like a new hover
        All(typeof(UnityGUIBugsFixer));
        All(typeof(DragSliderManager));
        All(typeof(ReorderableWidget));
        All(typeof(DragAndDropWidget));
        // What is being pressed, dragged or painted over. Otherwise another player who has the same thing on their screen
        // ends the press, as their own button is up, and it never counts.
        foreach (var f in new[] { "buttonInvisibleDraggable_activeControl", "buttonInvisibleDraggable_dragged", "buttonInvisibleDraggable_mouseStart",
                     "checkboxPainting", "checkboxPaintingState", "sliderDraggingID", "draggingId", "curDragEnd",
                     "dropdownPainting", "dropdownPainting_Payload", "dropdownPainting_Type", "dropdownPainting_Text", "dropdownPainting_Icon" }) One(typeof(Widgets), f);
        One(typeof(RimWorld.MedicalCareUtility), "medicalCarePainting");
        One(typeof(RimWorld.AreaAllowedGUI), "dragging");
        foreach (var t in new[] { typeof(RimWorld.ActivityGizmo), typeof(RimWorld.GeneGizmo_ResourceHemogen), typeof(RimWorld.Gizmo_SetFuelLevel),
                     typeof(RimWorld.MechCarrierGizmo), typeof(RimWorld.PsychicEntropyGizmo) }) One(t, "draggingBar");
        One(typeof(RimWorld.TimeAssignmentSelector), "selectedAssignment"); // the schedule's brush
        All(typeof(RimWorld.TargetHighlighter)); // the arrows to what a message, letter or alert is about
        One(typeof(Messages), "mouseoverMessageIndex");
        All(typeof(RimWorld.OverlayDrawHandler)); // the power grid and the zones, for who has a tool for them
        Research_Fluffy.PerPlayer(f => slots.Add(Of(f)));
        Log.Message("[SplitScreen] " + slots.Count + " static fields are kept per player");
    }

    private static void One(Type t, string name) => slots.Add(Of(HarmonyLib.AccessTools.Field(t, name) ?? throw new MissingFieldException(t.Name, name)));

    private static void All(Type t, params string[] except) {
        foreach (var f in t.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)) {
            if (f.IsLiteral || Array.Exists(except, e => f.Name.IndexOf(e, StringComparison.OrdinalIgnoreCase) >= 0)) continue;
            if (!f.IsInitOnly) { slots.Add(Of(f)); continue; }
            switch (f.GetValue(null)) {
                case HashSet<int> s: slots.Add(new SetSlot(s)); break;
                case IDictionary d: slots.Add(new DictSlot(d, f.Name is "_nameToId" or "_idToName" or "_repeatedNameToId")); break;
                case IList l when !l.IsFixedSize: slots.Add(new ListSlot(l)); break;
            }
        }
    }

    public static void Save(Player p) {
        p.Statics ??= new object[slots.Count];
        for (int i = 0; i < slots.Count; i++) p.Statics[i] = slots[i].Save(p.Statics[i]);
    }

    /// A player without saved state starts with a copy of what is there.
    public static void Load(Player p) {
        if (p.Statics == null) { foreach (var s in slots) s.Fresh(); return; }
        for (int i = 0; i < slots.Count; i++) slots[i].Load(p.Statics[i]);
    }
}
