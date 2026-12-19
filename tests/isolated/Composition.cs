using System;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace ZhiMo
{
    // Exercise the product event handlers with a simulated foreground window.
    // Never show a real window. The production build does not include this partial.
    internal partial class MainWindow
    {
        private new bool IsActive => IsVisible && Desktop.GetForegroundWindow() == hwnd;
        private new bool IsVisible { get; set; }
        private new bool Topmost { get; set; }
        private new void Show() { IsVisible = true; }
        private new void Hide() { IsVisible = false; }
        private new bool Activate() => Desktop.SetForegroundWindow(hwnd);
        private new bool Focus() => IsActive;
        private int checks;

        // Route WPF events only within the hidden test window.
        private static class Keyboard
        {
            internal static ModifierKeys Modifiers => ModifierKeys.None;
        }

        private void Tap(Key key)
        {
            var device = System.Windows.Input.Keyboard.PrimaryDevice;
            var down = new KeyEventArgs(device, source, Environment.TickCount, key)
                { RoutedEvent = System.Windows.Input.Keyboard.PreviewKeyDownEvent, Source = this };
            var up = new KeyEventArgs(device, source, Environment.TickCount, key)
                { RoutedEvent = System.Windows.Input.Keyboard.PreviewKeyUpEvent, Source = this };
            RaiseEvent(down);
            RaiseEvent(up);
            if (!down.Handled) throw new Exception("Unhandled shortcut " + key);
        }

        private void Check(bool result, string label)
        {
            if (!result) throw new InvalidOperationException("FAIL " + label);
            Console.WriteLine("PASS " + label);
            checks++;
        }

        private async Task WaitFor(Func<bool> done, string label)
        {
            var watch = Stopwatch.StartNew();
            while (!done())
            {
                if (watch.ElapsedMilliseconds > 4000) throw new TimeoutException(label + " / " + Footer.Text);
                await Task.Delay(16);
            }
        }

        private async Task Exercise()
        {
            StartInTray();
            var editor = Desktop.Editor;
            var pad = new PadReplay(pads.First());
            await WaitFor(() => checkedInk, "engine");
            Check(engine != null && !base.IsVisible, "hidden test surface and real recognition engine");
            Desktop.SetForegroundWindow(editor.Window);
            ToggleWriting();
            Check(Inline && direct && IsActive && inlineDelay == 1, "default direct input with timer");
            Func<string, Task> verify = async expected =>
            {
                await WaitFor(() => !sending && editor.Box.Text == expected, "expected " + expected);
                Check(IsActive && writing && Writer.Visibility == Visibility.Visible && page.Count == 0 &&
                    buffer.Length == 0 && !base.IsVisible, "ready for another word after " + expected);
            };
            pad.Write(PadReplay.Zhong, ProcessPacket);
            Tap(Key.Enter);
            await verify("中");
            Tap(Key.Enter);
            Check(editor.Deliveries == 1 && IsActive && writing, "empty Enter never hides or duplicates");
            pad.Write(PadReplay.Ri, ProcessPacket);
            await WaitFor(() => options.Length > 0, "day");
            Send.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await verify("中日");
            pad.WritePhrase("你好", ProcessPacket);
            await WaitFor(() => advance.IsEnabled, "start automatic timer");
            await verify("中日你好");
            pad.WritePhrase("中国人", ProcessPacket);
            Tap(Key.Space);
            await verify("中日你好中国人");
            pad.Write(PadReplay.Zhong, ProcessPacket);
            await WaitFor(() => options.Length > 1, "next choice");
            Tap(Key.D2);
            await verify("中日你好中国人申");
            Check(editor.Deliveries == 5, "only one delivery per choice");
            CycleDelay(null, null); CycleDelay(null, null);
            pad.Write(PadReplay.Ri, ProcessPacket);
            await WaitFor(() => options.Length > 0, "manual choices");
            Check(!advance.IsEnabled && inlineDelay == 0, "manual selection never starts timer");
            page.Clear();
            CycleDelay(null, null);
            pad.WritePhrase("中国", ProcessPacket);
            await WaitFor(() => advance.IsEnabled, "timer before change of focus");
            Desktop.SetForegroundWindow(editor.Window);
            PauseOnBlur();
            await Task.Delay(1350);
            Check(!advance.IsEnabled && editor.Deliveries == 5 && page.Count != 0, "focus loss cancels timer");
            ToggleWriting();
            Check(Inline && !advance.IsEnabled && page.Count != 0, "reconnect does not submit stale handwriting");
            Tap(Key.Enter);
            await verify("中日你好中国人申中国");
            Tap(Key.F4);
            pad.Write(PadReplay.Zhong, ProcessPacket);
            Pick(0);
            await WaitFor(() => buffer == "中", "draft after F4");
            Check(!Inline && editor.Deliveries == 6, "draft stays private");
            Tap(Key.Enter);
            await verify("中日你好中国人申中国中");
            Tap(Key.F4);
            Tap(Key.Tab);
            foreach (var line in PadReplay.Shape(PadReplay.Ri))
            {
                foreach (var p in line) page.Feed(new Contact(ContactPhase.Down, 1, p.X, p.Y));
                page.Feed(new Contact(ContactPhase.Up));
            }
            Tap(Key.Enter);
            await verify("中日你好中国人申中国中日");
            Check(!direct, "mouse mode survives a commit");
            Tap(Key.Escape);
            Check(!writing && !IsVisible && editor.IsCurrent(), "only explicit cancellation ends writing");
            Restore();
            PickTarget.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(Choosing && TargetPrompt.Visibility == Visibility.Visible, "choose target prompt");
            Desktop.SetForegroundWindow(editor.Window);
            await WaitFor(() => !Choosing && writing && !blockTouch, "choose an editor");
            Check(IsActive && Inline && editor.Deliveries == 8, "target chooser opens without submitting");
            string all = editor.Box.Text;
            var keys = new[] { Key.Enter, Key.D1, Key.Space, Key.NumPad1 };
            for (int i = 0; i < 24; i++)
            {
                pad.Write(i % 2 == 0 ? PadReplay.Zhong : PadReplay.Ri, ProcessPacket);
                all += i % 2 == 0 ? "中" : "日";
                if (i % 3 == 2) await WaitFor(() => options.Length > 0, "choice before key");
                Tap(keys[i % keys.Length]);
                if (i % 4 == 0) Tap(Key.Enter);
                await WaitFor(() => !sending && editor.Box.Text == all, "consecutive submission " + i);
                if (!IsActive || !direct || !writing || !Inline || editor.Deliveries != 9+i)
                    throw new Exception("Lost session or duplicate after " + i);
            }
            await Task.Delay(1350);
            Check(editor.Box.Text == all && editor.Deliveries == 32 && writing && direct,
                "24 consecutive selections, no duplicates, delayed repeats or panel close");
            editor.AcceptsText = false;
            pad.Write(PadReplay.Zhong, ProcessPacket);
            Tap(Key.Enter);
            await WaitFor(() => !sending && buffer == "中", "rejected target");
            Check(target == null && !advance.IsEnabled && editor.Deliveries == 32, "failure keeps draft, never retries");
            Check(!base.IsVisible, "no desktop window was shown");
            Console.WriteLine(checks + " isolated checks passed");
        }

        [STAThread]
        private static int Main()
        {
            Console.OutputEncoding = new UTF8Encoding(false);
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            int code = 0;
            app.Startup += async (_, __) =>
            {
                MainWindow window = null;
                try { window = new MainWindow(true); await window.Exercise(); }
                catch (Exception ex) { Console.Error.WriteLine(ex); code = 1; }
                finally { window?.Cleanup(); app.Shutdown(); }
            };
            app.Run();
            return code;
        }
    }
}
