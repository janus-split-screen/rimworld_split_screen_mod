using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Threading;
using SplitScreen;
using UnityEngine;
using Verse;

namespace SplitScreenHarness;

/// Development only. Does nothing unless $RWSS_PORT is set. Takes one command per line on a localhost socket: the path of a
/// compiled snippet, whose static Run() is called in the game. Run may return a value, or an IEnumerator that runs as a coroutine.
[StaticConstructorOnStartup]
public static class Harness {
    private static readonly BlockingCollection<(string line, Action<string> reply)> queue = new();
    private static Action<string> replyTo;
    private const char LineBreak = (char) 1; // stands for a line break inside a reply

    static Harness() {
        if (!int.TryParse(Environment.GetEnvironmentVariable("RWSS_PORT"), out int port)) return;
        new HarmonyLib.Harmony("amonkeyboss.splitscreen.harness").PatchAll(typeof(Harness).Assembly);
        var go = new GameObject("SplitScreenHarness");
        UnityEngine.Object.DontDestroyOnLoad(go);
        go.AddComponent<Pump>();
        Application.runInBackground = true;
        var listener = new TcpListener(IPAddress.Loopback, port);
        listener.Start();
        new Thread(() => { while (true) { var c = listener.AcceptTcpClient(); new Thread(() => Serve(c)) { IsBackground = true }.Start(); } }) { IsBackground = true }.Start();
        Log.Message("[Harness] listening on " + port);
    }

    private static void Serve(TcpClient client) {
        using var stream = client.GetStream();
        using var reader = new StreamReader(stream);
        using var writer = new StreamWriter(stream) { AutoFlush = true };
        while (reader.ReadLine() is { } line) {
            using var done = new ManualResetEventSlim();
            string answer = null;
            queue.Add((line, r => { answer = r; done.Set(); }));
            done.Wait();
            writer.WriteLine((answer ?? "null").Replace("\r", "").Replace('\n', LineBreak));
        }
    }

    public static void Reply(object o) { var r = replyTo; replyTo = null; r?.Invoke(o?.ToString()); }

    public class Pump : MonoBehaviour {
        private void Update() {
            AudioListener.volume = 0f;
            if (replyTo != null || !queue.TryTake(out var item)) return;
            replyTo = item.reply;
            try {
                var asm = Assembly.Load(File.ReadAllBytes(item.line));
                MethodInfo run = null;
                foreach (var t in asm.GetTypes()) run ??= t.GetMethod("Run", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                var r = run.Invoke(null, null);
                if (r is IEnumerator e) StartCoroutine(Guard(e)); else Reply(r);
            } catch (Exception e) { Reply("EXCEPTION " + (e.InnerException ?? e)); }
        }
    }

    private static IEnumerator Guard(IEnumerator e) {
        while (true) {
            object cur;
            try { if (!e.MoveNext()) break; cur = e.Current; }
            catch (Exception x) { Reply("EXCEPTION " + x); yield break; }
            yield return cur;
        }
        Reply("done");
    }

    public static string Errors() {
        var l = new List<string>();
        foreach (var m in Log.Messages) {
            if (m.type == LogMessageType.Message || m.text.Contains("SteamAPI") || m.text.Contains("hidden ritual precept") || m.text.Contains("downloadUrl") || m.text.Contains("in About.xml!")) continue;
            var st = (m.StackTrace ?? "").Split('\n');
            l.Add(m.type + " x" + m.repeats + ": " + m.text + "\n" + string.Join("\n", st, 0, Math.Min(6, st.Length)));
        }
        Log.Clear();
        if (l.Count > 5) { int more = l.Count - 5; l.RemoveRange(5, more); l.Add("and " + more + " more"); }
        return l.Count == 0 ? "no errors or warnings" : string.Join("\n", l);
    }
}

/// A controller moved by a test.
public class TestPad : IPad {
    public PadState State;
    public string Name { get; set; } = "Test pad";
    public bool Connected { get; set; } = true;
    public PadState Read() => State;
}
