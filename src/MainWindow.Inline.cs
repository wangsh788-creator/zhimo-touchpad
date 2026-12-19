using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;

namespace ZhiMo
{
    internal partial class MainWindow
    {
        private bool preferInline = true, inlineSession;
        private string lastWritten = "";
        private bool Inline => inlineSession && target != null;

        private static int ChoiceIndex(Key key)
        {
            if (key == Key.Space) return 0;
            if (key >= Key.D1 && key <= Key.D6) return key - Key.D1;
            if (key >= Key.NumPad1 && key <= Key.NumPad6) return key - Key.NumPad1;
            return -1;
        }

        private void ShowOutputMode()
        {
            OutputMode.Visibility = Visibility.Visible;
            OutputMode.Content = target == null ? "点选输入框" : Inline ? "直接上屏  F4" : "草稿模式  F4";
            OutputMode.ToolTip = target == null ? "选择要写入的输入框" : "F4 切换直接上屏和草稿模式";
            LiveStatus.Visibility = Inline ? Visibility.Visible : Visibility.Collapsed;
            DraftBox.Visibility = Inline ? Visibility.Collapsed : Visibility.Visible;
            LiveLabel.Text = lastWritten.Length != 0 ? "刚写入" :
                DelayIndex == 0 ? "选字后立即写入输入框" : "停笔后自动写入输入框";
            LastWord.Text = lastWritten;
            Dismiss.Content = target != null ? "收起  Esc" : "取消  Esc";
            bool needsTarget = target == null && !wasPractice;
            bool ready = options.Length != 0 || (buffer.Length != 0 && page.Count == 0) || pending;
            Send.IsEnabled = !sending && (needsTarget || ready);
            Send.Content = needsTarget ? "选输入框" : target == null ? "复制  ↵" : "写入  ↵";
            Send.ToolTip = needsTarget ? "连接到一个输入框" : target == null ? "复制草稿和当前页首选" :
                Inline ? "写入当前首选，接着写下一组。按 Esc 收起手写板。" :
                "把草稿和当前页首选一起写回输入框，然后继续写";
        }

        private void ChangeOutput(object sender, RoutedEventArgs e)
        {
            if (sending || !writing || Choosing || page.Drawing) return;
            if (target == null) { BeginTargetPick(null, null); return; }
            if (buffer.Length != 0)
            {
                Notice("请先按回车写入草稿，或删除草稿后再切换。");
                return;
            }
            StopCountdown();
            previousInk = null;
            queued = -1;
            choiceOnRelease = Key.None;
            preferInline = inlineSession = !Inline;
            lastWritten = "";
            Notice(page.Count == 0 ? null : "已保留笔迹，请选字或继续写。");
        }

        // Send only after the original process, window and focused child have been
        // rechecked. A successful SendInput must never be replayed on a focus failure.
        private async void SendText(string text)
        {
            if (sending || !writing || cleaned || Choosing || !IsActive || target == null ||
                string.IsNullOrEmpty(text) || Desktop.GetForegroundWindow() != hwnd) return;
            var destination = target;
            bool restorePad = direct, resume = false;
            sending = true;
            StopInput();
            try
            {
                Topmost = true;
                for (int i = 0; i < 12 && Desktop.ModifiersDown(); i++) await Task.Delay(15);
                if (cleaned) return;
                bool sent = false, attempted = false;
                if (IsActive && Desktop.GetForegroundWindow() == hwnd && !Desktop.ModifiersDown() &&
                    destination.Exists())
                {
                    Desktop.SetForegroundWindow(destination.Window);
                    for (int i = 0; i < 18; i++)
                    {
                        if (cleaned || destination.IsCurrent()) break;
                        var current = Desktop.GetForegroundWindow();
                        if (current != IntPtr.Zero && current != hwnd && current != destination.Window) break;
                        await Task.Delay(12);
                    }
                    if (cleaned) return;
                    if (destination.IsCurrent())
                    {
                        attempted = true;
                        sent = destination.TryWrite(text);
                    }
                }
                if (!sent)
                {
                    Connect(null, false);
                    previousInk = null;
                    buffer = text;
                    page.Clear();
                    if (Desktop.GetForegroundWindow() == destination.Window) BringForward();
                    Notice(attempted ? "写入受限，请核对原输入框。已保留草稿，可重新点选。" :
                        "原输入焦点已变化，未写入。请重新点选输入框。");
                    return;
                }
                lastWritten = Inline ? text : "";
                buffer = "";
                previousInk = null;
                page.Clear();
                // Let the receiving thread consume Unicode input before reactivating
                // the paper. Never reclaim focus from a third application.
                await Task.Delay(45);
                if (cleaned) return;
                if (destination.IsCurrent())
                {
                    BringForward();
                    for (int i = 0; i < 12 && !IsActive; i++)
                    {
                        if (cleaned || !destination.IsCurrent()) break;
                        await Task.Delay(10);
                    }
                }
                if (cleaned) return;
                if (IsActive && Desktop.GetForegroundWindow() == hwnd && destination.Exists())
                    resume = true;
                else
                {
                    Connect(null, false);
                    Notice("文字已送出。请在输入框里按快捷键继续。");
                }
            }
            finally
            {
                sending = false;
                if (!cleaned)
                {
                    Topmost = false;
                    if (resume) SetDirect(restorePad, true);
                    else StopInput();
                    if (writing) RenderWriter();
                }
            }
        }
    }
}
