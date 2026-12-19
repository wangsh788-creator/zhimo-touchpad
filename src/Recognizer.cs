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
        private readonly RecognizerContext lineContext;
        private readonly RecognizerGuide guide;
        private readonly RecognizerGuide lineGuide;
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
            // One row without fixed columns lets Windows choose the character
            // boundaries, phrase candidates and their ordering.
            lineContext = engine.CreateRecognizerContext();
            lineGuide = new RecognizerGuide
            {
                WritingBox = new Rect(0, 0, 12000, 3000),
                DrawnBox = new Rect(150, 150, 11700, 2700),
                Rows = 1, Columns = 0
            };
            lineContext.Guide = lineGuide;
            lineContext.RecognitionFlags = RecognitionModes.DisablePersonalization | RecognitionModes.LineMode;
        }

        internal string[] Read(Point[][] lines, double aspect, bool wholeLine = false)
        {
            if (lines == null || lines.Length == 0) return Array.Empty<string>();
            var recognizer = wholeLine ? lineContext : context;
            // Uniform scaling keeps the character shape. Windows Ink expects 0.01 mm units.
            double x0 = 1, y0 = 1, x1 = 0, y1 = 0;
            foreach (var line in lines)
            foreach (var p in line)
            {
                x0 = Math.Min(x0, p.X); y0 = Math.Min(y0, p.Y);
                x1 = Math.Max(x1, p.X); y1 = Math.Max(y1, p.Y);
            }
            double width = (x1 - x0) * aspect;
            double size = Math.Max(0.24, Math.Max(wholeLine ? width / 4.8 : width, y1 - y0));
            int center = wholeLine ? 6000 : 1500;
            double scale = 2280 / size;
            double cx = (x0 + x1) / 2, cy = (y0 + y1) / 2;
            using (var ink = new Ink())
            {
                foreach (var line in lines)
                {
                    if (line.Length == 0) continue;
                    ink.CreateStroke(StrokePackets(line, center, cx, cy, aspect, scale));
                }
                try
                {
                    recognizer.Strokes = ink.Strokes;
                    recognizer.EndInkInput();
                    var result = recognizer.Recognize(out RecognitionStatus status);
                    if (result == null || status != RecognitionStatus.NoError) return Array.Empty<string>();
                    var choices = result.GetAlternatesFromSelection(0, -1, 24)
                        .Cast<RecognitionAlternate>().Select(a => a.ToString())
                        .Where(s => !string.IsNullOrWhiteSpace(s) && !s.Any(char.IsControl)).ToArray();
                    return choices;
                }
                finally { recognizer.Strokes = null; }
            }
        }

        // Mouse drags can arrive in just two packets or dozens, depending on
        // message coalescing. Sample the same polyline at uniform physical distances
        // so the recognizer sees the same geometry regardless of input speed.
        internal static Packet[] StrokePackets(Point[] line, int center, double cx, double cy, double aspect, double scale)
        {
            // Normalize very small cross-axis movement on long, straight strokes.
            // Check the complete path, so hooks, arcs and corners are never flattened
            // just because their endpoints happen to line up. Raw/display ink is unchanged.
            var start = line[0];
            var end = line[line.Length - 1];
            double run = Math.Abs(end.X - start.X) * aspect;
            double rise = Math.Abs(end.Y - start.Y);
            bool horizontal = run > .045 && rise < .065 * run &&
                line.Max(p => p.Y) - line.Min(p => p.Y) < .065 * run;
            bool vertical = rise > .045 && run < .065 * rise &&
                (line.Max(p => p.X) - line.Min(p => p.X)) * aspect < .065 * rise;
            if (horizontal || vertical)
            {
                double midX = (start.X + end.X) / 2, midY = (start.Y + end.Y) / 2;
                line = line.Select(p => new Point(vertical ? midX : p.X, horizontal ? midY : p.Y)).ToArray();
            }
            var lengths = new double[line.Length];
            for (int i = 1; i < line.Length; i++)
            {
                double dx = (line[i].X - line[i-1].X)*aspect, dy = line[i].Y - line[i-1].Y;
                lengths[i] = lengths[i-1] + Math.Sqrt(dx*dx + dy*dy) * scale;
            }
            Packet Map(Point p) => new Packet(
                (int)Math.Round(center + (p.X - cx) * aspect * scale),
                (int)Math.Round(1500 + (p.Y - cy) * scale));
            double distance = lengths[line.Length - 1];
            var first = Map(line[0]);
            // Microsoft.Ink requires at least two packets, including for a dot.
            if (distance < 1) return new[] { first, new Packet(first.X + 22, first.Y + 22) };
            int intervals = Math.Max(1, Math.Min(512, (int)Math.Ceiling(distance / 80.0)));
            var packets = new Packet[intervals + 1];
            packets[0] = first;
            int segment = 1;
            for (int i = 1; i < intervals; i++)
            {
                double at = distance * i / intervals;
                while (segment < lengths.Length - 1 && lengths[segment] < at) segment++;
                double span = lengths[segment] - lengths[segment - 1];
                double t = span <= 0 ? 1 : (at - lengths[segment - 1]) / span;
                var a = line[segment - 1];
                packets[i] = Map(a + (line[segment] - a)*t);
            }
            packets[intervals] = Map(line[line.Length - 1]);
            return packets;
        }

        public void Dispose()
        {
            context.Dispose();
            lineContext.Dispose();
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
        private bool readLine;

        internal RecognitionWorker(Dispatcher dispatcher, Action<string> onReady,
            Action<int, string[], string> onResult)
        {
            ui = dispatcher; ready = onReady; result = onResult;
            var thread = new Thread(Loop) { IsBackground = true, Name = "Windows 中文手写识别" };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
        }

        internal void Request(int revision, Point[][] lines, double aspect, bool wholeLine)
        {
            lock (gate)
            {
                if (stop) return;
                version = revision; pending = lines; ratio = aspect; readLine = wholeLine;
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
                        bool wholeLine;
                        lock (gate)
                        {
                            if (stop) break;
                            revision = version; lines = pending; aspect = ratio; wholeLine = readLine; pending = null;
                        }
                        if (lines == null) continue;
                        try
                        {
                            var words = ink.Read(lines, aspect, wholeLine);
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
