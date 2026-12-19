using System;
using System.Linq;
using System.Threading;
using System.Windows.Threading;
using Microsoft.Ink;
using Rect = System.Drawing.Rectangle;
using Packet = System.Drawing.Point;
using Point = System.Windows.Point;

namespace ZhiMo
{
    // The Windows recognizer returns the candidate text and ordering. No local dictionary,
    // prediction, re-ranking, remote service or saved stroke history is involved.
    internal sealed class WindowsInk : IDisposable
    {
        private readonly Recognizers engines;
        private readonly RecognizerContext context;
        private readonly RecognizerGuide guide;
        internal string Name { get; }

        internal WindowsInk()
        {
            engines = new Recognizers();
            var engine = engines.Cast<Recognizer>().FirstOrDefault(r => r.Languages != null &&
                r.Languages.Contains((short)2052));
            if (engine == null)
                throw new InvalidOperationException("请在 Windows 的中文语言选项中安装手写功能。");
            Name = engine.Name;
            context = engine.CreateRecognizerContext();
            guide = new RecognizerGuide
            {
                WritingBox = new Rect(0, 0, 3000, 3000),
                DrawnBox = new Rect(150, 150, 2700, 2700),
                Rows = 1, Columns = 1
            };
            context.Guide = guide;
            context.RecognitionFlags = RecognitionModes.DisablePersonalization;
        }

        internal string[] Read(Point[][] lines, double aspect)
        {
            if (lines == null || lines.Length == 0) return Array.Empty<string>();
            // Uniform scaling keeps the character shape. Windows Ink expects 0.01 mm units.
            double x0 = 1, y0 = 1, x1 = 0, y1 = 0;
            foreach (var line in lines)
            foreach (var p in line)
            {
                x0 = Math.Min(x0, p.X); y0 = Math.Min(y0, p.Y);
                x1 = Math.Max(x1, p.X); y1 = Math.Max(y1, p.Y);
            }
            double size = Math.Max(0.24, Math.Max((x1 - x0) * aspect, y1 - y0));
            double scale = 2280 / size;
            double cx = (x0 + x1) / 2, cy = (y0 + y1) / 2;
            using (var ink = new Ink())
            {
                foreach (var line in lines)
                {
                    if (line.Length == 0) continue;
                    var packets = line.Select(p => new Packet(
                        (int)Math.Round(1500 + (p.X - cx) * aspect * scale),
                        (int)Math.Round(1500 + (p.Y - cy) * scale))).ToArray();
                    // The tablet API requires at least two packets for a single tap.
                    if (packets.Length == 1)
                        packets = new[] { packets[0], new Packet(packets[0].X + 22, packets[0].Y + 22) };
                    ink.CreateStroke(packets);
                }
                try
                {
                    context.Strokes = ink.Strokes;
                    context.EndInkInput();
                    var result = context.Recognize(out RecognitionStatus status);
                    if (result == null || status != RecognitionStatus.NoError) return Array.Empty<string>();
                    var choices = result.GetAlternatesFromSelection(0, -1, 24)
                        .Cast<RecognitionAlternate>().Select(a => a.ToString())
                        .Where(s => !string.IsNullOrWhiteSpace(s) && !s.Any(char.IsControl)).ToArray();
                    return choices;
                }
                finally { context.Strokes = null; }
            }
        }

        public void Dispose()
        {
            context.Dispose();
            (engines as IDisposable)?.Dispose();
        }
    }

    // One STA worker owns every COM object. Only the newest pending snapshot is useful.
    internal sealed class RecognitionWorker : IDisposable
    {
        private readonly AutoResetEvent wake = new AutoResetEvent(false);
        private readonly object gate = new object();
        private readonly Dispatcher ui;
        private readonly Action<string> ready;
        private readonly Action<int, string[], string> result;
        private bool stop;
        private Point[][] pending;
        private int version;
        private double ratio;

        internal RecognitionWorker(Dispatcher dispatcher, Action<string> onReady,
            Action<int, string[], string> onResult)
        {
            ui = dispatcher; ready = onReady; result = onResult;
            var thread = new Thread(Loop) { IsBackground = true, Name = "Windows 中文手写识别" };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
        }

        internal void Request(int revision, Point[][] lines, double aspect)
        {
            lock (gate)
            {
                if (stop) return;
                version = revision; pending = lines; ratio = aspect;
                wake.Set();
            }
        }

        private void Post(Action action)
        {
            if (!ui.HasShutdownStarted) ui.BeginInvoke(action);
        }

        private void Loop()
        {
            try
            {
                using (var ink = new WindowsInk())
                {
                    string name = ink.Name;
                    Post(() => ready(name));
                    for (;;)
                    {
                        wake.WaitOne();
                        int revision;
                        Point[][] lines;
                        double aspect;
                        lock (gate)
                        {
                            if (stop) break;
                            revision = version; lines = pending; aspect = ratio; pending = null;
                        }
                        if (lines == null) continue;
                        try
                        {
                            var words = ink.Read(lines, aspect);
                            Post(() => result(revision, words, null));
                        }
                        catch (Exception)
                        {
                            Post(() => result(revision, Array.Empty<string>(), "识别失败，请重写这个字。"));
                        }
                    }
                }
            }
            catch (Exception)
            {
                Post(() => ready(null));
            }
            finally
            {
                lock (gate) { stop = true; pending = null; wake.Dispose(); }
            }
        }

        public void Dispose()
        {
            lock (gate)
            {
                if (stop) return;
                stop = true; pending = null; wake.Set();
            }
        }
    }
}
