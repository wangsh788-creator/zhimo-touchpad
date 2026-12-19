using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Threading;

namespace ZhiMo
{
    internal static class Desktop
    {
        internal const int HotkeyId = 0x5A48;
        internal const string DefaultHotkey = "Ctrl + Alt + H";
        internal static readonly int ShowHome = RegisterWindowMessage("ZhiMo.Activate.v1.07D6E0F8");

        [StructLayout(LayoutKind.Sequential)]
        internal struct Position { public int X, Y; }

        [StructLayout(LayoutKind.Sequential)]
        internal struct Bounds { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        private struct GuiThread
        {
            public uint Size, Flags;
            public IntPtr Active, Focus, Capture, Menu, Move, Caret;
            public Bounds Rect;
        }

        // INPUT contains a 32-byte union on Win64. wVk remains zero for Unicode.
        [StructLayout(LayoutKind.Explicit, Size = 40)]
        internal struct KeyInput
        {
            [FieldOffset(0)] internal uint Type;
            [FieldOffset(10)] internal ushort Scan;
            [FieldOffset(12)] internal uint Flags;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int RegisterWindowMessage(string name);
        [DllImport("user32.dll")]
        internal static extern bool PostMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")]
        internal static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")]
        internal static extern bool SetForegroundWindow(IntPtr hwnd);
        [DllImport("user32.dll")]
        internal static extern bool GetCursorPos(out Position p);
        [DllImport("user32.dll")]
        private static extern bool ClientToScreen(IntPtr hwnd, ref Position p);
        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hwnd, out Bounds bounds);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr hwnd, StringBuilder name, int count);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
        private static extern int GetWindowLong(IntPtr hwnd, int index);
        [DllImport("user32.dll")]
        private static extern bool IsWindowEnabled(IntPtr hwnd);
        [DllImport("user32.dll")]
        internal static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")]
        internal static extern bool ClipCursor(ref Bounds bounds);
        [DllImport("user32.dll", EntryPoint = "ClipCursor")]
        internal static extern bool FreeCursor(IntPtr none);
        [DllImport("user32.dll")]
        internal static extern bool GetClipCursor(out Bounds bounds);
        [DllImport("user32.dll")]
        private static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint key);
        [DllImport("user32.dll")]
        internal static extern bool UnregisterHotKey(IntPtr hwnd, int id);
        [DllImport("user32.dll")]
        internal static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint process);
        [DllImport("user32.dll")]
        private static extern bool GetGUIThreadInfo(uint thread, ref GuiThread info);
        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll", SetLastError = true)]
        internal static extern uint SendInput(uint count, KeyInput[] inputs, int size);
        [DllImport("user32.dll")]
        internal static extern bool IsWindow(IntPtr hwnd);
        [DllImport("user32.dll")]
        internal static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")]
        internal static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32.dll")]
        internal static extern IntPtr GetShellWindow();
        [DllImport("user32.dll")]
        internal static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int left, int top, int cx, int cy, uint flags);
        [DllImport("user32.dll")]
        internal static extern uint GetDpiForWindow(IntPtr hwnd);

        internal static string Bind(IntPtr window)
        {
            const uint noRepeat = 0x4000;
            if (RegisterHotKey(window, HotkeyId, noRepeat | 3, 'H')) return DefaultHotkey;
            if (RegisterHotKey(window, HotkeyId, noRepeat | 3, 'J')) return "Ctrl + Alt + J";
            if (RegisterHotKey(window, HotkeyId, noRepeat | 6, 0x78)) return "Ctrl + Shift + F9";
            return null;
        }

        internal static IntPtr FocusOf(uint thread)
        {
            var info = new GuiThread { Size = (uint)Marshal.SizeOf(typeof(GuiThread)) };
            return thread != 0 && GetGUIThreadInfo(thread, ref info) ? info.Focus : IntPtr.Zero;
        }

        internal static bool Writable(IntPtr focus)
        {
            if (focus == IntPtr.Zero || !IsWindowEnabled(focus) || !IsWindowVisible(focus)) return false;
            var name = new StringBuilder(256);
            if (GetClassName(focus, name, name.Capacity) == 0) return false;
            string kind = name.ToString().ToUpperInvariant();
            if (kind == "PROGMAN" || kind == "WORKERW" || kind == "SHELL_TRAYWND" ||
                kind == "SHELL_SECONDARYTRAYWND" || kind == "#32768") return false;
            if (kind == "EDIT" || kind.StartsWith("RICHEDIT") || kind.StartsWith("WINDOWSFORMS10.EDIT.") ||
                kind.StartsWith("WINDOWSFORMS10.RICHEDIT"))
                return (GetWindowLong(focus, -16) & (0x20 | 0x800)) == 0; // ES_PASSWORD, ES_READONLY
            return true;
        }

        internal static Position? LocateInput(uint thread, IntPtr focus)
        {
            var info = new GuiThread { Size = (uint)Marshal.SizeOf(typeof(GuiThread)) };
            if (GetGUIThreadInfo(thread, ref info) && info.Caret != IntPtr.Zero)
            {
                var point = new Position { X = info.Rect.Left, Y = (info.Rect.Bottom + info.Rect.Top)/2 };
                if (ClientToScreen(info.Caret, ref point)) return point;
            }
            if (!GetWindowRect(focus, out var bounds)) return null;
            if (GetCursorPos(out var cursor) && cursor.X >= bounds.Left && cursor.X < bounds.Right &&
                cursor.Y >= bounds.Top && cursor.Y < bounds.Bottom) return cursor;
            return new Position { X = (bounds.Left + bounds.Right)/2, Y = (bounds.Top + bounds.Bottom)/2 };
        }

        internal static bool PointerDown => (GetAsyncKeyState(1) & 0x8000) != 0;

        internal static bool ModifiersDown()
        {
            foreach (int key in new[] { 0x10, 0x11, 0x12, 0x5B, 0x5C, 0x0D })
                if ((GetAsyncKeyState(key) & 0x8000) != 0) return true;
            return false;
        }

        internal static KeyInput[] MakeKeys(string text)
        {
            var keys = new KeyInput[text.Length * 2];
            for (int i = 0; i < text.Length; i++)
            {
                keys[i * 2] = new KeyInput { Type = 1, Scan = text[i], Flags = 4 };
                keys[i * 2 + 1] = new KeyInput { Type = 1, Scan = text[i], Flags = 6 };
            }
            return keys;
        }
    }

    // No clipboard fallback without the user's explicit request. Never search for another
    // edit control if the original window or the focused child has changed.
    internal sealed class Target
    {
        internal readonly IntPtr Window, Focus;
        internal readonly uint ProcessId, Thread;
        internal readonly string App;
        internal readonly Desktop.Position? Anchor;

        private Target(IntPtr window, IntPtr focus, uint pid, uint thread)
        {
            Window = window; Focus = focus; ProcessId = pid; Thread = thread;
            Anchor = Desktop.LocateInput(thread, focus);
            try { using (var process = Process.GetProcessById((int)pid)) App = process.ProcessName; }
            catch { App = "原窗口"; }
        }

        internal static Target Capture(IntPtr own)
        {
            var hwnd = Desktop.GetForegroundWindow();
            if (hwnd == IntPtr.Zero || hwnd == own || hwnd == Desktop.GetShellWindow()) return null;
            var thread = Desktop.GetWindowThreadProcessId(hwnd, out var pid);
            var focus = Desktop.FocusOf(thread);
            if (thread == 0 || pid == 0 || !Desktop.Writable(focus) || Desktop.GetForegroundWindow() != hwnd) return null;
            return new Target(hwnd, focus, pid, thread);
        }

        internal bool Exists()
        {
            return Desktop.IsWindow(Window) && Desktop.IsWindowVisible(Window) && !Desktop.IsIconic(Window)
                && Desktop.GetWindowThreadProcessId(Window, out var pid) == Thread && pid == ProcessId
                && Desktop.IsWindow(Focus) && Desktop.Writable(Focus);
        }

        internal bool IsCurrent()
        {
            return Exists() && Desktop.GetForegroundWindow() == Window && Desktop.FocusOf(Thread) == Focus;
        }

        internal bool TryWrite(string text)
        {
            if (string.IsNullOrEmpty(text) || text.Length > 4096 || Desktop.ModifiersDown()) return false;
            foreach (var c in text) if (char.IsControl(c)) return false;
            var keys = Desktop.MakeKeys(text);
            if (!IsCurrent()) return false;
            return Desktop.SendInput((uint)keys.Length, keys, Marshal.SizeOf(typeof(Desktop.KeyInput))) == keys.Length;
        }
    }

    // Hold the mouse inside the drawing area ONLY during contact and the brief tap tail.
    // Between strokes an external mouse remains usable. Tab immediately returns to mouse mode.
    internal sealed class StrokeCursor
    {
        private readonly DispatcherTimer timer;
        private readonly Action onStale;
        private bool held;
        private Desktop.Bounds mine;
        private bool waitingForUp;
        internal bool Held => held;
        internal StrokeCursor(Action timeout)
        {
            onStale = timeout;
            timer = new DispatcherTimer(DispatcherPriority.Input);
            timer.Tick += (s, e) =>
            {
                bool lost = waitingForUp;
                Release();
                if (lost) onStale();
            };
        }

        internal bool Guard(FrameworkElement canvas, Contact c)
        {
            if (!held && c.Phase == ContactPhase.Up) return true;
            if (!held)
            {
                // Keep taps clear of the grid toggle and every interactive control.
                var a = canvas.PointToScreen(new Point(40, 44));
                var b = canvas.PointToScreen(new Point(canvas.ActualWidth - 40, canvas.ActualHeight - 44));
                mine = new Desktop.Bounds { Left = (int)a.X, Top = (int)a.Y, Right = (int)b.X, Bottom = (int)b.Y };
                if (mine.Right <= mine.Left || mine.Bottom <= mine.Top || !Desktop.ClipCursor(ref mine)) return false;
                if (Desktop.GetClipCursor(out var applied)) mine = applied;
                held = true;
            }
            timer.Stop();
            waitingForUp = c.Phase != ContactPhase.Up;
            timer.Interval = TimeSpan.FromMilliseconds(waitingForUp ? 450 : 175);
            timer.Start();
            return true;
        }

        internal void Release()
        {
            timer.Stop();
            waitingForUp = false;
            if (!held) return;
            held = false;
            // Do not disturb a restriction set by another app after we lost activation.
            if (!Desktop.GetClipCursor(out var now) || now.Equals(mine)) Desktop.FreeCursor(IntPtr.Zero);
        }
    }
}
