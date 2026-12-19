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
        // Off by default. A pause accepts the system's first candidate into the
        // private draft only. The Enter handler is the only path to another app.
        private static readonly int[] Delays = { 0, 1200, 1800 };
        private readonly DispatcherTimer advance = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(30)
        };
        private readonly Stopwatch pauseClock = new Stopwatch();
        private int delayIndex, timerRevision;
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
            AutoButton.Content = "停笔续写  " + (delayIndex == 0 ? "关" : delayIndex == 1 ? "1.2 秒" : "1.8 秒") + "    F3";
            AutoButton.Background = delayIndex == 0 ? Brushes.Transparent : (Brush)FindResource("Soft");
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
            delayIndex = (delayIndex + 1) % Delays.Length;
            allowAdvance = delayIndex > 0;
            Notice(null);
            StartCountdown();
        }

        private void StartCountdown()
        {
            if (delayIndex == 0 || !allowAdvance || page.Drawing || options.Length == 0 ||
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
            if (delayIndex == 0 || !allowAdvance || !IsActive || Desktop.GetForegroundWindow() != hwnd ||
                page.Drawing || timerRevision != page.Revision || pending || options.Length == 0 ||
                offset != 0 || sending || !writing || cleaned)
            {
                StopCountdown();
                return;
            }
            double remaining = 1 - pauseClock.Elapsed.TotalMilliseconds / Delays[delayIndex];
            if (remaining > 0)
            {
                CountdownBar.Width = remaining * Countdown.ActualWidth;
                return;
            }
            StopCountdown();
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
