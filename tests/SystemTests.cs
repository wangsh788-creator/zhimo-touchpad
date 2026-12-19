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
            // Batch notifications so observing the result cannot block an intermediate
            // keystroke while the editor is still handling the input stream.
            var flush = new Forms.Timer { Interval = 65 };
            flush.Tick += (s,e) =>
            {
                try { File.WriteAllText(path,edit.Text,Encoding.UTF8); flush.Stop(); }
                catch (IOException) { /* the parent process has a short-lived read handle */ }
            };
            edit.TextChanged += (s,e) => { flush.Stop(); flush.Start(); };
            edit.KeyDown += (s,e) => { if (e.KeyCode == Forms.Keys.Enter)
                File.WriteAllText(path+".enter", "Unexpected newline event"); };
            form.Shown += (s,e) => {
                form.Activate(); edit.Focus();
                File.WriteAllText(path+".hwnd", form.Handle.ToInt64().ToString());
            };
            var close = new Forms.Timer { Interval = 24000, Enabled = true };
            close.Tick += (s,e) => form.Close();
            Forms.Application.Run(form);
            flush.Dispose();
            close.Dispose();
        }
    }

    private static async Task ExternalWrite(bool live)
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
                if (live)
                {
                    await ContinuousInput(path, editor, target, clipboardBefore);
                    return;
                }
                Press(Key.F4);
                Check(main.DraftBox.IsVisible && main.AutoButton.Content.ToString().Contains("关"),
                    "F4 opts back into draft with independent delay");
                replay.Write(PadReplay.Zhong, main.ProcessPacket);
                Press(Key.Space);
                await Until(() => main.BufferText.Text == "中", "space selects top candidate pending recognition");
                main.CloseToTray.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(!main.IsVisible && Desktop.IsWindow(hwnd) && main.BufferText.Text == "中" && !File.Exists(path),
                    "close writer keeps draft private and hotkey window alive");
                Desktop.SetForegroundWindow(editor);
                await Until(() => target.IsCurrent(), "return focus to own editor");
                Desktop.PostMessage(hwnd, 0x0312, new IntPtr(Desktop.HotkeyId), IntPtr.Zero);
                await Until(() => main.IsActive && main.Writer.IsVisible, "hotkey after closing writer");
                Check(main.TitleText.Text.Contains("ZhiMo.Tests") && main.BufferText.Text == "中",
                    "hotkey recaptures editor and resumes the draft");
                replay.Write(PadReplay.Ri, main.ProcessPacket);
                await Until(() => main.CandidateStrip.IsVisible, "second character");
                Screenshot("compose");
                Press(Key.Enter);
                await Until(() => {
                    try { return File.Exists(path) && File.ReadAllText(path) == "中日"; }
                    catch (IOException) { return false; }
                }, "Unicode text delivery");
                await Until(() => main.IsActive && main.Mode.Content.ToString().StartsWith("触控板"), "resume draft pad");
                Check(main.Writer.IsVisible && main.BufferText.Text == "" && !File.Exists(path+".enter"),
                    "two characters entered, no Enter forwarded, draft ready for more");
                Check(clipboardBefore == GetClipboardSequenceNumber(), "automatic typing leaves clipboard alone");
                replay.WritePhrase("你好",main.ProcessPacket);
                await Until(() => main.CandidateStrip.IsVisible, "two characters together");
                Check(main.Candidates.Columns == 4 && Candidate(0).Contains("你好"), "two-character layout");
                Press(Key.F3);
                await Until(() => main.BufferText.Text == "你好", "auto stage a phrase", 4000);
                Check(File.ReadAllText(path) == "中日" && main.IsVisible, "timeout writes only to the draft");
                replay.WritePhrase("中国人",main.ProcessPacket);
                Press(Key.Enter);
                await Until(() => {
                    try { return File.Exists(path) && File.ReadAllText(path) == "中日你好中国人"; }
                    catch (IOException) { return false; }
                }, "write two phrases on one explicit Enter");
                await Until(() => main.IsActive && main.Mode.Content.ToString().StartsWith("触控板"), "resume again");
                Check(main.Writer.IsVisible && !File.Exists(path + ".enter") && clipboardBefore == GetClipboardSequenceNumber(),
                    "five more characters, no duplicate text, no Enter, no clipboard writes");
                replay.Write(PadReplay.Zhong, main.ProcessPacket);
                Press(Key.D1);
                await Until(() => main.BufferText.Text == "中", "queued choice");
                Desktop.PostMessage(editor, 0x10, IntPtr.Zero, IntPtr.Zero);
                await Until(() => child.HasExited, "close own test editor");
                Check(!target.Exists(), "expired target is invalid");
                Press(Key.Enter);
                await Until(() => main.Footer.Text.Contains("未写入"), "closed input is refused");
                Check(main.BufferText.Text == "中" && main.Send.Content.ToString().Contains("选输入框"),
                    "draft can reconnect when original target closed");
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

    private static async Task ContinuousInput(string path, IntPtr editor, Target target, uint clipboardBefore)
    {
        Func<string> read = () => {
            try { return File.Exists(path) ? File.ReadAllText(path) : ""; }
            catch (IOException) { return ""; }
        };
        Func<string,Task> verify = async expected => {
            await Until(() => read() == expected, "text should appear automatically: " + expected);
            await Until(() => main.IsActive && main.LiveStatus.IsVisible && main.Mode.Content.ToString().StartsWith("触控板"),
                "ready to keep writing after " + expected + " / " + main.Footer.Text);
            Check(main.Board.Page.Count == 0 && main.BufferText.Text == "" && main.Writer.IsVisible,
                "same panel stays open after " + expected);
        };
        Check(main.LiveStatus.IsVisible && main.AutoButton.Content.ToString().Contains("1.2"),
            "direct input and 1.2s delay by default");
        replay.WritePhrase("你好", main.ProcessPacket);
        await Until(() => main.Countdown.IsVisible, "automatic commit starts");
        Check(read() == "" && Candidate(0).Contains("你好"), "no early delivery");
        await verify("你好");
        Check(main.LastWord.Text == "你好", "last submitted word shown");
        replay.WritePhrase("中国人", main.ProcessPacket);
        Press(Key.Space);
        await verify("你好中国人");
        replay.Write(PadReplay.Zhong, main.ProcessPacket);
        await Until(() => main.CandidateStrip.IsVisible, "choose non-first direct candidate");
        Screenshot("inline");
        Press(Key.D2);
        await verify("你好中国人申");
        Press(Key.F3);
        Press(Key.F3);
        Check(main.AutoButton.Content.ToString().Contains("关"), "manual direct mode");
        replay.Write(PadReplay.Ri, main.ProcessPacket);
        await Until(() => main.CandidateStrip.IsVisible, "manual direct candidate");
        Check(!main.Countdown.IsVisible, "no timer after disabling");
        ((Button)main.Candidates.Children[0]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await verify("你好中国人申日");
        Press(Key.F3);
        replay.WritePhrase("中国", main.ProcessPacket);
        await Until(() => main.Countdown.IsVisible, "countdown before focus change");
        Desktop.SetForegroundWindow(editor);
        await Until(() => !main.IsActive && target.IsCurrent(), "leave panel early");
        await Task.Delay(1440);
        Check(!main.Countdown.IsVisible && read() == "你好中国人申日" && !main.LiveStatus.IsVisible,
            "changing focus cancels pending auto commit");
        Desktop.PostMessage(hwnd, 0x0312, new IntPtr(Desktop.HotkeyId), IntPtr.Zero);
        await Until(() => main.IsActive && main.LiveStatus.IsVisible, "reconnect to test editor");
        Check(!main.Countdown.IsVisible && main.Board.Page.Count > 0, "reconnect never auto-sends old ink");
        Press(Key.Enter);
        await verify("你好中国人申日中国");
        replay.Write(PadReplay.Zhong, main.ProcessPacket);
        Press(Key.Enter);
        await verify("你好中国人申日中国中");
        Press(Key.Enter);
        Check(main.Writer.IsVisible && main.IsActive, "empty Enter never closes the panel");
        replay.Write(PadReplay.Ri, main.ProcessPacket);
        Press(Key.Enter);
        await verify("你好中国人申日中国中日");
        Press(Key.Escape);
        await Until(() => !main.IsVisible && target.IsCurrent(), "explicit Esc finishes and restores input focus");
        Check(!File.Exists(path+".enter") && GetClipboardSequenceNumber() == clipboardBefore,
            "direct entry never sends Enter or modifies clipboard");
    }

    private static string Candidate(int i) => ((Button)main.Candidates.Children[i]).ToolTip.ToString();

    private static async Task ExercisePhrases()
    {
        Check(main.Board.WholeLine && main.AutoButton.Content.ToString().Contains("关"), "line input is default, timer off");
        replay.WritePhrase("中国人", main.ProcessPacket);
        await Until(() => main.CandidateStrip.IsVisible, "three character choices");
        Check(Candidate(0).Contains("中国人") && main.Candidates.Columns == 3, "three-character layout and first result");
        Screenshot("phrase");
        var first = Candidate(0);
        Press(Key.Right);
        Check(Candidate(0) != first, "phrase paging");
        Press(Key.Left);
        Check(Candidate(0) == first, "restore phrase page");
        Press(Key.D5);
        Check(main.BufferText.Text == "" && main.CandidateStrip.IsVisible, "hidden numbers do not select off-page items");
        var second = Candidate(1);
        Press(Key.D2);
        Check(main.BufferText.Text.Length >= 2 && second.Contains(main.BufferText.Text), "select a whole non-first phrase");
        int length = main.BufferText.Text.Length;
        for (int i = 0; i < length && main.BufferText.Text.Length != 0; i++) Press(Key.Back);
        Check(main.BufferText.Text == "", "erase a selected phrase one character at a time");
        replay.WritePhrase("你好",main.ProcessPacket);
        await Until(() => main.CandidateStrip.IsVisible, "phrase to change layout");
        var count = main.Board.Page.Count;
        Press(Key.F2);
        Check(!main.Board.WholeLine && main.Board.Page.Count == count, "switch to single character without losing strokes");
        Press(Key.F2);
        await Until(() => main.CandidateStrip.IsVisible && Candidate(0).Contains("你好"), "re-recognize whole line");
        Check(main.Board.WholeLine && main.Board.Page.Count==count, "switch back, no stale candidate");
        Press(Key.F3);
        await Until(() => main.Countdown.IsVisible, "start countdown");
        Check(main.AutoButton.Content.ToString().Contains("1.2"), "first automatic delay");
        await Until(() => main.BufferText.Text=="你好", "first automatic draft");
        Check(main.Board.Page.Count==0 && !main.Countdown.IsVisible, "paper ready for more writing");
        Press(Key.Back);
        await Until(() => main.CandidateStrip.IsVisible, "restore automatic choice");
        Check(main.Board.Page.Count == count && !main.Countdown.IsVisible && main.BufferText.Text == "" &&
            Candidate(0).Contains("你好"), "undo auto restores strokes and suspends the timer");
        Press(Key.Delete);
        replay.WritePhrase("王小明",main.ProcessPacket);
        await Until(() => main.Countdown.IsVisible, "countdown on new writing");
        Press(Key.Right);
        Check(!main.Countdown.IsVisible && main.BufferText.Text=="", "paging cancels auto choice");
        Press(Key.Delete);
        Press(Key.F3);
        Check(main.AutoButton.Content.ToString().Contains("1.8"), "second automatic delay");
        replay.WritePhrase("中国你好",main.ProcessPacket);
        await Until(() => main.CandidateStrip.IsVisible && main.Countdown.IsVisible, "four character result");
        Check(Candidate(0).Contains("中国你好"), "line guides do not limit length to three");
        Screenshot("four");
        Press(Key.F3);
        Check(!main.Countdown.IsVisible && main.AutoButton.Content.ToString().Contains("关"), "disable auto");
        Press(Key.Delete);
        Press(Key.F2);
        Press(Key.F3);
        replay.Write(PadReplay.Zhong,main.ProcessPacket);
        await Until(() => main.Countdown.IsVisible, "timed single character");
        await Task.Delay(260);
        main.ProcessPacket(replay.Pack(replay.Frame(.41,.51)));
        Check(!main.Countdown.IsVisible && main.Board.Page.Drawing && main.BufferText.Text == "",
            "new stroke interrupts pending auto-pick");
        main.ProcessPacket(replay.Pack(replay.Frame(.41,.51,false)));
        Press(Key.Delete);
        Press(Key.F3); Press(Key.F3); Press(Key.F2);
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
            main = new MainWindow(true) { Title = "指墨 · 窗口集成测试" };
            main.StartInTray();
            hwnd = new WindowInteropHelper(main).Handle;
            Check(hwnd != IntPtr.Zero && Desktop.IsWindow(hwnd) && !Desktop.IsWindowVisible(hwnd) && !main.IsVisible,
                "tray launch creates a hidden window before first show");
            main.TitleText.Text = "点击窗口开始测试";
            main.Practice.IsHitTestVisible = false;
            main.Show();
            main.Activate();
            await Until(() => main.IsActive && Desktop.GetForegroundWindow()==hwnd, "test surface foreground", 60000);
            main.TitleText.Text = "触控板手写";
            main.Practice.IsHitTestVisible = true;
            main.Opacity = .01;
            await Until(() => main.HomeStatus.Text.Contains("本机运行"), "Chinese recognizer ready");
            Check(main.HomeStatus.Text.Contains("触控板已连接"), "home detects actual device and engine");
            Screenshot("home");
            var key = Desktop.Bind(hwnd);
            Check(key != null, "available system hotkey: " + key);
            main.CloseToTray.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(!main.IsVisible && Desktop.IsWindow(hwnd) && !Desktop.IsWindowVisible(hwnd),
                "title bar close keeps the same hotkey window alive");
            Check(Desktop.UnregisterHotKey(hwnd, Desktop.HotkeyId), "hotkey remains registered while hidden");
            Desktop.PostMessage(hwnd, Desktop.ShowHome, IntPtr.Zero, IntPtr.Zero);
            await Until(() => main.IsActive && main.Home.IsVisible, "restore hidden home on second launch");
            Check(hwnd == new WindowInteropHelper(main).Handle, "restoring keeps the hotkey handle");
            main.StartSession(null, true);
            await Until(() => main.IsActive && main.Writer.IsVisible, "active handwriting window");
            await Task.Delay(190);
            Check(main.Mode.Content.ToString().StartsWith("触控板"), "registered foreground raw input");
            Screenshot("empty");
            await ExercisePhrases();
            var press = replay.Pack(replay.Frame(.5,.5));
            main.ProcessPacket(press);
            Desktop.GetClipCursor(out var penBounds);
            Check(!penBounds.Equals(bounds), "cursor stays inside paper during contact");
            Press(Key.Tab);
            Desktop.GetClipCursor(out var released);
            Check(released.Equals(bounds) && main.Mode.Content.ToString().StartsWith("鼠标"), "Tab releases cursor");
            Press(Key.Delete);
            Press(Key.Tab);
            Press(Key.F2);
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
            Press(Key.F2);
            main.ProcessPacket(press);
            Press(Key.Escape);
            Desktop.GetClipCursor(out released);
            Check(main.Home.IsVisible && released.Equals(bounds), "Esc leaves practice, restores cursor and shows home");
            Press(Key.Escape);
            Check(!main.IsVisible, "Esc on home hides to tray");
            await ExternalWrite(true);
            await ExternalWrite(false);
            main.Quit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(!Desktop.IsWindow(hwnd), "explicit quit releases the hotkey window");
            main = null;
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
