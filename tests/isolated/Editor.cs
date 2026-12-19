// Only compiled into ZhiMo.Isolated.exe in place of the Win32 output layer.
// The editor is an in-memory text box. No keystrokes or pointer actions leave the test.
using System;
using System.Windows.Controls;

namespace ZhiMo
{
    internal sealed class Target
    {
        internal readonly TextBox Box = new TextBox();
        internal readonly IntPtr Window = new IntPtr(30);
        internal readonly string App = "临时文本框";
        internal Desktop.Position? Anchor => new Desktop.Position { X = 250, Y = 220 };
        internal bool Available = true;
        internal bool AcceptsText = true;
        internal int Deliveries;
        internal bool Exists() => Available;
        internal bool IsCurrent() => Exists() && Desktop.GetForegroundWindow() == Window;
        internal static Target Capture(IntPtr own) => Desktop.Editor.IsCurrent() ? Desktop.Editor : null;

        internal bool TryWrite(string text)
        {
            if (!IsCurrent() || !AcceptsText) return false;
            if (text.Contains("\r") || text.Contains("\n")) throw new Exception("Unexpected Enter");
            Box.AppendText(text);
            Deliveries++;
            return true;
        }
    }

    internal static class Desktop
    {
        internal const int HotkeyId = 1, ShowHome = 0xC098;
        internal const string DefaultHotkey = "Ctrl + Alt + H";
        internal static readonly Target Editor = new Target();
        internal struct Position { internal int X, Y; }
        private static IntPtr foreground;
        internal static IntPtr GetForegroundWindow() => foreground;
        internal static bool SetForegroundWindow(IntPtr w) { foreground = w; return true; }
        internal static uint GetDpiForWindow(IntPtr w) => 96;
        internal static void SetWindowPos(IntPtr w, IntPtr after, int x, int y, int a, int b, uint flags) { }
        internal static bool PointerDown => false;
        internal static bool ModifiersDown() => false;
        internal static string Bind(IntPtr w) => throw new InvalidOperationException();
        internal static void UnregisterHotKey(IntPtr w, int id) => throw new InvalidOperationException();
        internal static bool GetCursorPos(out Position p) => throw new InvalidOperationException();
        internal static bool SetCursorPos(int x, int y) => throw new InvalidOperationException();
    }

    internal sealed class StrokeCursor
    {
        internal StrokeCursor(Action onTimeout) { }
        internal bool Held => false;
        internal bool Guard(Paper board, Contact c) => true;
        internal void Release() { }
    }
}
