using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace ZhiMo
{
    internal partial class MainWindow
    {
        // Only active while the user is explicitly choosing an input field.
        private readonly DispatcherTimer pickTimer = new DispatcherTimer {
            Interval = TimeSpan.FromMilliseconds(65)
        };
        private readonly Stopwatch pickClock = new Stopwatch();
        private IntPtr pendingWindow;
        private bool Choosing => pickTimer.IsEnabled;

        private void BeginTargetPick(object sender, RoutedEventArgs e)
        {
            if (cleaned || sending || Choosing) return;
            StopInput();
            target = null;
            queued = -1;
            confirmOnRelease = false;
            lastWritten = "";
            pendingWindow = IntPtr.Zero;
            pickClock.Restart();
            pickTimer.Start();
            Home.Visibility = Writer.Visibility = HomeButton.Visibility = OutputMode.Visibility = Visibility.Collapsed;
            TargetPrompt.Visibility = Visibility.Visible;
            TitleText.Text = "选择输入框";
            TitleText.ToolTip = null;
            PickHint.Text = "选中后会打开手写板，已有内容不会自动写入。";
            var area = Forms.Screen.FromHandle(hwnd).WorkingArea;
            Topmost = true;
            UpdateLayout();
            double scale = VisualScale();
            Desktop.SetWindowPos(hwnd, IntPtr.Zero, Math.Max(area.Left, area.Right - (int)(ActualWidth*scale)),
                area.Top, 0, 0, 0x15);
        }

        private void WatchPick(object sender, EventArgs e)
        {
            if (cleaned || !Choosing) return;
            if (pickClock.Elapsed.TotalSeconds >= 20) { EndPick(); return; }
            var foreground = Desktop.GetForegroundWindow();
            if (foreground == hwnd || foreground == IntPtr.Zero || Desktop.PointerDown)
            {
                pendingWindow = IntPtr.Zero;
                return;
            }
            // Let the click settle before saving the actual child control.
            if (pendingWindow != foreground) { pendingWindow = foreground; return; }
            var next = Target.Capture(hwnd);
            if (next == null || next.Window != foreground)
            {
                PickHint.Text = "这里无法写入，请点一下可编辑的普通文本框。";
                return;
            }
            EndPick();
            OpenFor(next, true);
        }

        private void CancelTargetPick(object sender, RoutedEventArgs e)
        {
            EndPick();
            BringForward();
            CenterOn(hwnd);
        }

        private void EndPick()
        {
            pickTimer.Stop();
            pickClock.Reset();
            Topmost = false;
            TargetPrompt.Visibility = Visibility.Collapsed;
            if (writing)
            {
                Writer.Visibility = HomeButton.Visibility = Visibility.Visible;
                Notice("未连接输入框。点右上角「点选输入框」后继续。");
            }
            else
            {
                Home.Visibility = Visibility.Visible;
                TitleText.Text = "触控板手写";
                RenderHome();
            }
        }

        private void OpenFor(Target destination, bool fromClick)
        {
            if (writing && (page.Count != 0 || buffer.Length != 0))
            {
                // Keep drafts private until the user explicitly picks or confirms.
                Connect(destination, false);
                BringForward();
                CenterOn(destination?.Window ?? IntPtr.Zero, destination?.Anchor);
                SetDirect(true);
                Notice(target == null ? "请点选输入框，再继续手写。" :
                    buffer.Length != 0 ? "草稿已保留。按回车写入，或继续编辑。" : "已保留原笔迹，请选字或继续写。");
            }
            else StartSession(destination, false);
            if (fromClick) WaitForLift();
        }

        private void Connect(Target destination, bool practice)
        {
            StopCountdown();
            target = destination;
            wasPractice = practice;
            inlineSession = preferInline && target != null && buffer.Length == 0;
            lastWritten = "";
        }

        private double VisualScale()
        {
            uint dpi = Desktop.GetDpiForWindow(hwnd);
            return dpi == 0 ? 1 : dpi / 96.0;
        }

        // Try either side of the insertion point first. On small displays, leave
        // the larger side for the paper and clamp it to the monitor's work area.
        internal static Desktop.Position Beside(System.Drawing.Rectangle area, int width, int height,
            Desktop.Position caret, int margin)
        {
            int right = area.Right - caret.X, left = caret.X - area.Left;
            int top = caret.Y - area.Top, bottom = area.Bottom - caret.Y;
            int x = caret.X - width/2, y = caret.Y - height/2;
            if (right >= width + margin) x = caret.X + margin;
            else if (left >= width + margin) x = caret.X - margin - width;
            else if (bottom >= height + margin) y = caret.Y + margin;
            else if (top >= height + margin) y = caret.Y - margin - height;
            else
            {
                x = right >= left ? area.Right - width : area.Left;
                y = bottom >= top ? area.Bottom - height : area.Top;
            }
            return new Desktop.Position {
                X = Math.Max(area.Left, Math.Min(x, area.Right - width)),
                Y = Math.Max(area.Top, Math.Min(y, area.Bottom - height))
            };
        }
    }
}
