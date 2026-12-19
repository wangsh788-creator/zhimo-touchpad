using System;
using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace ZhiMo
{
    internal partial class MainWindow
    {
        // Draft and direct input have independent pause settings. Practice never sends.
        private static readonly int[] Delays = { 0, 1200, 1800 };
        private readonly DispatcherTimer advance = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(30)
        };
        private readonly Stopwatch pauseClock = new Stopwatch();
        private int inlineDelay = 1, draftDelay, timerRevision;
        private int DelayIndex
        {
            get => Inline ? inlineDelay : draftDelay;
            set { if (Inline) inlineDelay = value; else draftDelay = value; }
        }
        private static string DelayLabel(int i) => i == 0 ? "关" : i == 1 ? "1.2 秒" : "1.8 秒";
        private bool allowAdvance;
        private Point[][] previousInk;
        private int previousLength;
        private bool previousLayout;
        private int pageSize = MaxChoices;

        private void ShowWritingMode()
        {
            PhraseButton.Background = Board.WholeLine ? Brushes.White : Brushes.Transparent;
            SingleButton.Background = Board.WholeLine ? Brushes.Transparent : Brushes.White;
            PhraseButton.FontWeight = Board.WholeLine ? FontWeights.SemiBold : FontWeights.Normal;
            SingleButton.FontWeight = Board.WholeLine ? FontWeights.Normal : FontWeights.SemiBold;
            AutoButton.Content = (Inline ? "停笔上屏  " : "停笔暂存  ") + DelayLabel(DelayIndex) + "    F3";
            AutoButton.ToolTip = "F3 切换关闭、1.2 秒和 1.8 秒。" + (Inline ?
                "停笔自动把首选写入原输入框，可接着写。" : "停笔后把首选暂存在上方，按退格可恢复笔迹。");
            AutoButton.Background = DelayIndex == 0 ? Brushes.Transparent : (Brush)FindResource("Soft");
        }

        private void UsePhrases(object sender, RoutedEventArgs e) => SetLayout(true);
        private void UseSingle(object sender, RoutedEventArgs e) => SetLayout(false);

        private void SetLayout(bool wholeLine)
        {
            if (!writing || sending || page.Drawing || Board.WholeLine == wholeLine) return;
            StopCountdown();
            Board.WholeLine = wholeLine;
            // Invalidate in-flight results, but leave the strokes on paper.
            page.RefreshRecognition();
        }

        private void CycleDelay(object sender, RoutedEventArgs e)
        {
            if (sending || !writing) return;
            StopCountdown();
            DelayIndex = (DelayIndex + 1) % Delays.Length;
            allowAdvance = DelayIndex > 0;
            Notice(null);
            StartCountdown();
        }

        private void StartCountdown()
        {
            if (DelayIndex == 0 || !allowAdvance || page.Drawing || options.Length == 0 ||
                offset != 0 || !IsActive || !writing || sending || cleaned) return;
            timerRevision = page.Revision;
            Countdown.Visibility = Visibility.Visible;
            CountdownBar.Width = Math.Max(0, Countdown.ActualWidth);
            pauseClock.Restart();
            advance.Start();
        }

        private void StopCountdown()
        {
            allowAdvance = false;
            advance.Stop();
            pauseClock.Reset();
            Countdown.Visibility = Visibility.Hidden;
        }

        private void AdvanceTick(object sender, EventArgs e)
        {
            if (DelayIndex == 0 || !allowAdvance || !IsActive || Desktop.GetForegroundWindow() != hwnd ||
                page.Drawing || timerRevision != page.Revision || pending || options.Length == 0 ||
                offset != 0 || sending || !writing || cleaned)
            {
                StopCountdown();
                return;
            }
            double remaining = 1 - pauseClock.Elapsed.TotalMilliseconds / Delays[DelayIndex];
            if (remaining > 0)
            {
                CountdownBar.Width = remaining * Countdown.ActualWidth;
                return;
            }
            StopCountdown();
            if (Inline)
            {
                if (Desktop.ModifiersDown() || Desktop.PointerDown)
                {
                    Notice("自动写入已暂停，请按数字或空格选字。");
                    return;
                }
                Pick(0);
                return;
            }
            previousInk = page.Snapshot();
            previousLength = buffer.Length;
            previousLayout = Board.WholeLine;
            buffer += options[0];
            page.Clear();
            RenderWriter();
        }

        private void RestoreAutoPick()
        {
            if (previousInk == null || page.Count != 0 || sending) return;
            StopCountdown();
            buffer = buffer.Substring(0, previousLength);
            Board.WholeLine = previousLayout;
            var saved = previousInk;
            previousInk = null;
            page.Restore(saved);
            // Restoring cannot immediately trigger the same timeout again.
            allowAdvance = false;
        }

        private static int VisibleChoices(string[] words)
        {
            if (words.Length == 0) return MaxChoices;
            int length = new StringInfo(words[0]).LengthInTextElements;
            if (length <= 1) return MaxChoices;
            if (length == 2) return 4;
            return length <= 4 ? 3 : 2;
        }
    }
}
