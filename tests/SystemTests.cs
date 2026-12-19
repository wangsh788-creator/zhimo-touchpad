using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Text;
using System.Runtime.InteropServices;
using Forms = System.Windows.Forms;
using System.Linq;
using ZhiMo;
using static CoreTests;

internal static class SystemTests
{
    private static string output;
    private static int code;
    private static MainWindow main;
    private static PadReplay replay;
    private static IntPtr hwnd;
    [DllImport("user32.dll")] private static extern uint GetClipboardSequenceNumber();

    private static void Screenshot(string name)
    {
        main.UpdateLayout();
        var root = main.Root;
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth*2), (int)Math.Ceiling(root.ActualHeight*2),
            192, 192, PixelFormats.Pbgra32);
        bitmap.Render(root);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var stream = File.Create(Path.Combine(output, name + ".png"))) encoder.Save(stream);
        Console.WriteLine("Window {0} {1:F1} x {2:F1} DIP", name, root.ActualWidth, root.ActualHeight);
    }

    private static void Press(Key key)
    {
        var source = PresentationSource.FromVisual(main);
        if (!main.IsActive || source == null) throw new Exception("Test window lost focus: " + key);
        foreach (var ev in new[] {Keyboard.PreviewKeyDownEvent, Keyboard.PreviewKeyUpEvent})
            main.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, key)
                { RoutedEvent = ev, Source = main });
    }

    private static async Task Until(Func<bool> ok, string reason, int ms = 3500)
    {
        var sw = Stopwatch.StartNew();
        while (!ok())
        {
            if (sw.ElapsedMilliseconds > ms) throw new Exception("Timed out: " + reason);
            await Task.Delay(16);
        }
    }

    private static void OutputTestForm(string path)
    {
        using (var form = new Forms.Form { Width = 310, Height = 96, Text = "指墨 · 临时回填测试",
            ShowInTaskbar = false, Opacity = .04, StartPosition = Forms.FormStartPosition.CenterScreen })
        {
            var edit = new Forms.TextBox { Dock = Forms.DockStyle.Top, Multiline = true };
            form.Controls.Add(edit);
            edit.TextChanged += (s,e) => File.WriteAllText(path,edit.Text,Encoding.UTF8);
            edit.KeyDown += (s,e) => { if (e.KeyCode == Forms.Keys.Enter)
                File.WriteAllText(path+".enter", "Unexpected newline event"); };
            form.Shown += (s,e) => {
                form.Activate(); edit.Focus();
                File.WriteAllText(path+".hwnd", form.Handle.ToInt64().ToString());
            };
            var close = new Forms.Timer { Interval = 14000, Enabled = true };
            close.Tick += (s,e) => form.Close();
            Forms.Application.Run(form);
            close.Dispose();
        }
    }

    private static async Task ExternalWrite()
    {
        var path = Path.Combine(output, Guid.NewGuid().ToString("N") + ".txt");
        var info = new ProcessStartInfo { FileName = typeof(SystemTests).Assembly.Location,
            Arguments = "--target \"" + path + "\"", UseShellExecute = false, CreateNoWindow = true };
        using (var child = Process.Start(info))
        {
            try
            {
                await Until(() => File.Exists(path+".hwnd") && new FileInfo(path+".hwnd").Length != 0, "test input window");
                var editor = new IntPtr(long.Parse(File.ReadAllText(path+".hwnd")));
                Desktop.SetForegroundWindow(editor);
                await Until(() => Desktop.GetForegroundWindow() == editor &&
                    Target.Capture(hwnd)?.ProcessId == child.Id, "our own test input must be focused");
                var target = Target.Capture(hwnd);
                Check(target.ProcessId == child.Id && target.Focus != editor && target.IsCurrent(),
                    "captured external test text box");
                var clipboardBefore = GetClipboardSequenceNumber();
                // Exercise the hotkey handler without broadcasting key presses on the user's desktop.
                Desktop.PostMessage(hwnd, 0x0312, new IntPtr(Desktop.HotkeyId), IntPtr.Zero);
                await Until(() => main.IsActive && main.Writer.IsVisible, "panel activation");
                Check(main.TitleText.Text.Contains("ZhiMo.Tests"), "hotkey routed to the captured test process");
                Check(!target.IsCurrent(), "target rejected while panel is foreground");
                Check(main.Mode.Content.ToString().StartsWith("触控板"), "direct mode enabled");
                replay.Write(PadReplay.Zhong, main.ProcessPacket);
                Press(Key.Space);
                await Until(() => main.BufferText.Text == "中", "space selects top candidate pending recognition");
                replay.Write(PadReplay.Ri, main.ProcessPacket);
                await Until(() => main.CandidateStrip.IsVisible, "second character");
                Screenshot("compose");
                Press(Key.Enter);
                await Until(() => {
                    try { return File.Exists(path) && File.ReadAllText(path) == "中日"; }
                    catch (IOException) { return false; }
                }, "Unicode text delivery");
                Check(!main.IsVisible && !File.Exists(path+".enter"), "two characters entered, no Enter forwarded");
                Check(clipboardBefore == GetClipboardSequenceNumber(), "automatic typing leaves clipboard alone");
                main.StartSession(target, false);
                await Until(() => main.IsActive, "reactivate panel");
                replay.Write(PadReplay.Zhong, main.ProcessPacket);
                Press(Key.D1);
                await Until(() => main.BufferText.Text == "中", "queued choice");
                Desktop.PostMessage(editor, 0x10, IntPtr.Zero, IntPtr.Zero);
                await Until(() => child.HasExited, "close own test editor");
                Check(!target.Exists(), "expired target is invalid");
                Press(Key.Enter);
                await Until(() => main.Footer.Text.Contains("未写入"), "closed input is refused");
                Check(main.BufferText.Text == "中" && main.Send.Content.ToString().Contains("复制"),
                    "copy remains available if original target closed");
                Press(Key.Escape);
            }
            finally
            {
                if (!child.HasExited && File.Exists(path+".hwnd"))
                {
                    var testForm = new IntPtr(long.Parse(File.ReadAllText(path+".hwnd")));
                    Desktop.GetWindowThreadProcessId(testForm, out uint owner);
                    if (owner == child.Id) Desktop.PostMessage(testForm, 0x10, IntPtr.Zero, IntPtr.Zero);
                }
                if (File.Exists(path+".hwnd")) File.Delete(path+".hwnd");
                if (File.Exists(path)) File.Delete(path);
                if (File.Exists(path+".enter")) File.Delete(path+".enter");
            }
        }
    }

    private static async Task RunWindows()
    {
        output = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "screens"));
        Directory.CreateDirectory(output);
        replay = new PadReplay(PadDevice.Discover().First());
        var before = Desktop.GetForegroundWindow();
        Desktop.GetCursorPos(out var pointer);
        Desktop.GetClipCursor(out var bounds);
        try
        {
            main = new MainWindow(true) { ShowInTaskbar = false, Opacity = 0.01 };
            main.Show();
            hwnd = new WindowInteropHelper(main).Handle;
            main.Activate();
            await Until(() => main.IsActive && Desktop.GetForegroundWindow()==hwnd, "test surface foreground");
            await Until(() => main.HomeStatus.Text.Contains("本机运行"), "Chinese recognizer ready");
            Check(main.HomeStatus.Text.Contains("触控板已连接"), "home detects actual device and engine");
            Screenshot("home");
            var key = Desktop.Bind(hwnd);
            Check(key != null, "available system hotkey: " + key);
            Desktop.UnregisterHotKey(hwnd, Desktop.HotkeyId);
            main.StartSession(null, true);
            await Until(() => main.IsActive && main.Writer.IsVisible, "active handwriting window");
            await Task.Delay(190);
            Check(main.Mode.Content.ToString().StartsWith("触控板"), "registered foreground raw input");
            Screenshot("empty");
            var press = replay.Pack(replay.Frame(.5,.5));
            main.ProcessPacket(press);
            Desktop.GetClipCursor(out var penBounds);
            Check(!penBounds.Equals(bounds), "cursor stays inside paper during contact");
            Press(Key.Tab);
            Desktop.GetClipCursor(out var released);
            Check(released.Equals(bounds) && main.Mode.Content.ToString().StartsWith("鼠标"), "Tab releases cursor");
            Press(Key.Delete);
            Press(Key.Tab);
            replay.Write(PadReplay.Zhong, main.ProcessPacket);
            await Until(() => main.CandidateStrip.IsVisible, "UI recognition");
            Check(main.StrokeCount.Text == "4 笔", "four separate strokes shown");
            Screenshot("recognized");
            await Task.Delay(220);
            Desktop.GetClipCursor(out released);
            Check(released.Equals(bounds), "cursor release on lift");
            var first = ((Button)main.Candidates.Children[0]).ToolTip.ToString();
            Press(Key.Right);
            Check(((Button)main.Candidates.Children[0]).ToolTip.ToString() != first, "next candidate page");
            Press(Key.Left);
            Check(((Button)main.Candidates.Children[0]).ToolTip.ToString() == first, "previous candidate page");
            Press(Key.D2);
            Check(main.BufferText.Text == "申", "choose non-first Windows candidate");
            Press(Key.Back);
            Check(main.BufferText.Text == "", "delete chosen letter");
            replay.Write(PadReplay.Ri, main.ProcessPacket);
            Press(Key.Back);
            Check(main.StrokeCount.Text == "3 笔", "undo stroke");
            Press(Key.Delete);
            await Task.Delay(175);
            Check(!main.CandidateStrip.IsVisible && main.StrokeCount.Text == "", "late result cannot refill cleared ink");
            main.ProcessPacket(press);
            Check(main.Board.Page.Drawing, "new contact after cleared ink");
            await Until(() => !main.Board.Page.Drawing, "recover without lift", 1200);
            Desktop.GetClipCursor(out released);
            Check(released.Equals(bounds) && !main.Board.Page.Drawing, "missing lift recovery");
            main.ProcessPacket(press);
            Press(Key.Escape);
            Desktop.GetClipCursor(out released);
            Check(main.Home.IsVisible && released.Equals(bounds), "Esc leaves practice, restores cursor and shows home");
            Press(Key.Escape);
            Check(!main.IsVisible, "Esc on home hides to tray");
            await ExternalWrite();
        }
        finally
        {
            main?.Close();
            if (Desktop.IsWindow(before) && Desktop.GetForegroundWindow() != before) Desktop.SetForegroundWindow(before);
            Desktop.SetCursorPos(pointer.X, pointer.Y);
        }
    }

    [STAThread]
    private static int Main(string[] args)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        try
        {
            if (args.Length > 1 && args[0] == "--target") { OutputTestForm(args[1]); return 0; }
            if (!args.Contains("--ui")) CoreTests.Run();
            if (!args.Contains("--core"))
            {
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                app.Startup += async (_, __) =>
                {
                    try { await RunWindows(); }
                    catch (Exception e) { Console.Error.WriteLine(e); code = 1; }
                    finally { app.Shutdown(); }
                };
                app.Run();
            }
            Console.WriteLine(Count + " checks passed");
            return code;
        }
        catch(Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
}
