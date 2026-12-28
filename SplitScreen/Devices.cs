using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using UnityEngine;
using Verse;

namespace SplitScreen;

/// The controllers that are plugged in. The engine can't read any, so this does.
public static class Devices {
    public static readonly List<IPad> Pads = new();
    // Tests use a directory with made up devices.
    private static readonly string fake = Environment.GetEnvironmentVariable("RWSS_FAKE_INPUT");
    public static string DevRoot = fake != null ? fake + "/dev" : "/dev/input", SysRoot = fake != null ? fake + "/sys" : "/sys/class/input";
    private static float nextScan;

    public static void Poll() {
        if (Time.unscaledTime < nextScan) return;
        nextScan = Time.unscaledTime + 1.5f;
        try { if (Application.platform == RuntimePlatform.WindowsPlayer || Path.DirectorySeparatorChar == '\\') ScanWindows(); else ScanLinux(); }
        catch (Exception e) { Log.ErrorOnce("[SplitScreen] looking for controllers: " + e, 7432000); }
    }

    public static void Rescan() { nextScan = 0; Poll(); }

    // ---------------------------------------------------------------- Linux

    private static void ScanLinux() {
        for (int i = Pads.Count - 1; i >= 0; i--) if (Pads[i] is EvdevPad p && (!p.Connected || !File.Exists(p.Path))) { p.Close(); Pads.RemoveAt(i); }
        if (!Directory.Exists(SysRoot)) return;
        var found = new List<(int n, string dir)>();
        foreach (var d in Directory.GetFileSystemEntries(SysRoot, "event*")) if (int.TryParse(System.IO.Path.GetFileName(d).AsSpan(5), out int n)) found.Add((n, d));
        found.Sort((a, b) => a.n.CompareTo(b.n));
        HashSet<string> keyboards = null;
        foreach (var (n, dir) in found) {
            string path = DevRoot + "/event" + n;
            if (Pads.Exists(p => p is EvdevPad e && e.Path == path)) continue;
            var keys = Bits(dir + "/device/capabilities/key"); var abs = Bits(dir + "/device/capabilities/abs");
            bool modern = Has(keys, 0x130), old = !modern && Has(keys, 0x120) && Has(keys, 0x129); // BTN_SOUTH; BTN_TRIGGER up to at least ten buttons
            if (!modern && !old || !Has(abs, 0) || !Has(abs, 1)) continue;
            // Some keyboards also claim to be a joystick. They share the plug with a real keyboard.
            if (keyboards == null) {
                keyboards = new();
                foreach (var (_, o) in found) if (Has(Bits(o + "/device/capabilities/key"), 30) && Plug(o) is { Length: > 0 } k) keyboards.Add(k);
            }
            if (old && keyboards.Contains(Plug(dir))) continue;
            int vendor = Hex(dir + "/device/id/vendor"), product = Hex(dir + "/device/id/product");
            if (Hidden(vendor, product) || !File.Exists(path)) continue;
            var pad = new EvdevPad(path, Text(dir + "/device/name"), vendor, product, Text(dir + "/device/uniq") is { Length: > 0 } u ? u : Text(dir + "/device/phys"), keys, abs, modern);
            if (!pad.Open()) continue;
            Pads.Add(pad);
            Log.Message($"[SplitScreen] controller: {pad.Name} ({vendor:x4}:{product:x4}) at {path}");
        }
    }

    /// Steam names the controllers that it replaces with virtual ones. SDL games leave those alone, and so do we.
    private static bool Hidden(int vendor, int product) {
        string id = $"0x{vendor:x4}/0x{product:x4}";
        if (Environment.GetEnvironmentVariable("SDL_GAMECONTROLLER_IGNORE_DEVICES_EXCEPT") is { Length: > 0 } only) return only.IndexOf(id, StringComparison.OrdinalIgnoreCase) < 0;
        return Environment.GetEnvironmentVariable("SDL_GAMECONTROLLER_IGNORE_DEVICES") is { } not && not.IndexOf(id, StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static string Text(string path) { try { return File.ReadAllText(path).Trim(); } catch (Exception) { return ""; } }
    private static int Hex(string path) => int.TryParse(Text(path), NumberStyles.HexNumber, null, out int v) ? v : 0;
    private static string Plug(string dir) { var p = Text(dir + "/device/phys"); int i = p.IndexOf('/'); return i < 0 ? p : p[..i]; }
    internal static ulong[] Bits(string path) {
        var words = Text(path).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var r = new ulong[words.Length];
        for (int i = 0; i < words.Length; i++) ulong.TryParse(words[words.Length - 1 - i], NumberStyles.HexNumber, null, out r[i]);
        return r;
    }
    internal static bool Has(ulong[] bits, int n) => n / 64 < bits.Length && (bits[n / 64] >> (n % 64) & 1) != 0;

    // ---------------------------------------------------------------- Windows

    private static void ScanWindows() {
        for (int i = Pads.Count - 1; i >= 0; i--) if (!Pads[i].Connected) Pads.RemoveAt(i);
        for (int s = 0; s < 4; s++) {
            if (Pads.Exists(p => p is XInputPad x && x.Slot == s)) continue;
            var pad = new XInputPad(s);
            pad.Read();
            if (pad.Connected) { Pads.Add(pad); Log.Message("[SplitScreen] controller: " + pad.Name); }
        }
    }
}

/// A controller read from the Linux kernel.
public sealed class EvdevPad : IPad {
    public readonly string Path, Key;
    public string Name { get; }
    public bool Connected { get; private set; }
    private readonly ulong[] keys, abs;
    private readonly bool modern, byPosition, triggerKeys;
    private readonly int rightX, rightY, trigL, trigR;
    private readonly (int min, int max)[] range = new (int, int)[0x18];
    private readonly int[] axis = new int[0x18];
    private readonly bool[] down = new bool[0x300], tapped = new bool[0x300]; // tapped: pressed since the last frame, even if it is up again
    private readonly int[] flick = new int[2]; // the same for the d-pad
    private PadState last;
    private int readAt = -1;
    private readonly byte[] buffer = new byte[24 * 64];
    private int fd = -1;

    public EvdevPad(string path, string name, int vendor, int product, string unique, ulong[] keys, ulong[] abs, bool modern) {
        Path = path; Name = name; Key = vendor.ToString("x4") + product.ToString("x4") + unique;
        this.keys = keys; this.abs = abs; this.modern = modern;
        byPosition = vendor is 0x054c or 0x057e; // these name the buttons by where they are, the Xbox driver by their letter
        bool rx = Devices.Has(abs, 3) && Devices.Has(abs, 4);
        (rightX, rightY) = rx ? (3, 4) : (2, 5);
        (trigL, trigR) = rx && Devices.Has(abs, 2) && Devices.Has(abs, 5) ? (2, 5) : Devices.Has(abs, 9) && Devices.Has(abs, 10) ? (10, 9) : (-1, -1);
        triggerKeys = trigL < 0;
    }

    public bool Symbols => !modern || Key.StartsWith("054c"); // PlayStation style: cross, circle, square, triangle

    public bool Open() {
        fd = open(Path, 0x800 | 0x80000); // O_RDONLY | O_NONBLOCK | O_CLOEXEC
        if (fd < 0) return false; // not ours to read
        Connected = true;
        for (int a = 0; a < range.Length; a++) range[a] = a >= 0x10 ? (-1, 1) : a == trigL || a == trigR ? (0, 255) : (-32768, 32767);
        Now(true);
        return true;
    }

    /// Asks for the present state, at the start and after the kernel has dropped events.
    private void Now(bool ranges) {
        var info = new int[6];
        for (int a = 0; a < range.Length; a++) {
            if (!Devices.Has(abs, a)) continue;
            if (ioctl(fd, (nuint) (0x80184540u + (uint) a), info) < 0) { if (ranges) axis[a] = a == trigL || a == trigR ? range[a].min : (range[a].min + range[a].max + 1) / 2; continue; }
            axis[a] = info[0];
            if (ranges && info[2] > info[1]) range[a] = (info[1], info[2]);
        }
        var bits = new byte[96];
        if (ioctl(fd, 0x80604518u, bits) >= 0) for (int k = 0; k < down.Length; k++) down[k] = (bits[k / 8] >> (k % 8) & 1) != 0;
    }

    /// Once a frame: a tap that began and ended during a slow frame still counts for one.
    public PadState Read() {
        if (readAt == Time.frameCount) return last;
        readAt = Time.frameCount;
        Array.Clear(tapped, 0, tapped.Length); flick[0] = flick[1] = 0;
        return last = Now();
    }

    private PadState Now() {
        if (fd >= 0) {
            nint n;
            while ((n = read(fd, buffer, (nuint) buffer.Length)) > 0)
                for (int i = 0; i + 24 <= n; i += 24) {
                    int type = BitConverter.ToUInt16(buffer, i + 16), code = BitConverter.ToUInt16(buffer, i + 18), value = BitConverter.ToInt32(buffer, i + 20);
                    if (type == 1 && code < down.Length) { down[code] = value != 0; tapped[code] |= value != 0; }
                    else if (type == 3 && code < axis.Length) { axis[code] = value; if (code is 0x10 or 0x11 && value != 0) flick[code - 0x10] = value; }
                    else if (type == 0 && code == 3) Now(false);
                }
            if (n < 0 && Marshal.GetLastWin32Error() is not (11 or 4)) { Close(); } // EAGAIN, EINTR
        }
        if (!Connected) return default;
        var s = new PadState { Left = new(Stick(0), -Stick(1)), Right = new(Stick(rightX), -Stick(rightY)) };
        void B(Btn b, int key) { if (down[key] || tapped[key]) s.Buttons |= b; }
        if (modern) {
            B(Btn.A, 0x130); B(Btn.B, 0x131); B(Btn.X, byPosition ? 0x134 : 0x133); B(Btn.Y, byPosition ? 0x133 : 0x134);
            B(Btn.LB, 0x136); B(Btn.RB, 0x137); B(Btn.Select, 0x13a); B(Btn.Start, 0x13b); B(Btn.LS, 0x13d); B(Btn.RS, 0x13e);
            if (triggerKeys) { s.LT = down[0x138] ? 1 : 0; s.RT = down[0x139] ? 1 : 0; }
        } else { // the order of PlayStation 3 style USB controllers
            B(Btn.Y, 0x120); B(Btn.B, 0x121); B(Btn.A, 0x122); B(Btn.X, 0x123); B(Btn.LB, 0x124); B(Btn.RB, 0x125);
            s.LT = down[0x126] ? 1 : 0; s.RT = down[0x127] ? 1 : 0;
            B(Btn.Select, 0x128); B(Btn.Start, 0x129); B(Btn.LS, 0x12a); B(Btn.RS, 0x12b);
        }
        if (trigL >= 0) { s.LT = Mathf.InverseLerp(range[trigL].min, range[trigL].max, axis[trigL]); s.RT = Mathf.InverseLerp(range[trigR].min, range[trigR].max, axis[trigR]); }
        B(Btn.Up, 0x220); B(Btn.Down, 0x221); B(Btn.Left, 0x222); B(Btn.Right, 0x223);
        int hx = axis[0x10] != 0 ? axis[0x10] : flick[0], hy = axis[0x11] != 0 ? axis[0x11] : flick[1];
        if (hx != 0) s.Buttons |= hx < 0 ? Btn.Left : Btn.Right;
        if (hy != 0) s.Buttons |= hy < 0 ? Btn.Up : Btn.Down;
        s.Buttons = Buttons.Map(this, s.Buttons);
        return s;
    }

    private float Stick(int a) => Devices.Has(abs, a) ? Mathf.InverseLerp(range[a].min, range[a].max, axis[a]) * 2 - 1 : 0;

    public void Close() { if (fd >= 0) close(fd); fd = -1; Connected = false; }

    [DllImport("libc", SetLastError = true)] private static extern int open([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags);
    [DllImport("libc", SetLastError = true)] private static extern nint read(int fd, [Out] byte[] buf, nuint count);
    [DllImport("libc")] private static extern int close(int fd);
    [DllImport("libc", SetLastError = true)] private static extern int ioctl(int fd, nuint request, [Out] int[] data);
    [DllImport("libc", SetLastError = true)] private static extern int ioctl(int fd, nuint request, [Out] byte[] data);
}

/// A controller read with XInput.
public sealed class XInputPad(int slot) : IPad {
    public readonly int Slot = slot;
    public string Name => "Controller " + (Slot + 1);
    public bool Connected { get; private set; }

    [StructLayout(LayoutKind.Sequential)]
    private struct State { public uint Packet; public ushort Buttons; public byte LT, RT; public short LX, LY, RX, RY; }
    [DllImport("xinput1_4.dll")] private static extern uint XInputGetState(uint index, out State state);

    private static readonly (int bit, Btn b)[] map = { (1, Btn.Up), (2, Btn.Down), (4, Btn.Left), (8, Btn.Right), (0x10, Btn.Start), (0x20, Btn.Select), (0x40, Btn.LS), (0x80, Btn.RS), (0x100, Btn.LB), (0x200, Btn.RB), (0x1000, Btn.A), (0x2000, Btn.B), (0x4000, Btn.X), (0x8000, Btn.Y) };

    public PadState Read() {
        Connected = XInputGetState((uint) Slot, out var x) == 0;
        if (!Connected) return default;
        var s = new PadState { Left = new(x.LX / 32767f, x.LY / 32767f), Right = new(x.RX / 32767f, x.RY / 32767f), LT = x.LT / 255f, RT = x.RT / 255f };
        foreach (var (bit, b) in map) if ((x.Buttons & bit) != 0) s.Buttons |= b;
        s.Buttons = Buttons.Map(this, s.Buttons);
        return s;
    }
}
