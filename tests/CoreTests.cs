using System;
using System.Linq;
using System.Threading;
using System.Collections.Generic;
using System.Diagnostics;
using ZhiMo;

internal static class CoreTests
{
    internal static int Count;
    internal static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception("FAILED: " + message);
        Console.WriteLine("PASS " + message);
        Count++;
    }

    internal static void Run()
    {
        CheckLayoutAndText();
        var devices = PadDevice.Discover();
        Check(devices.Count > 0, "precision touchpad descriptor");
        var pad = devices[0];
        var replay = new PadReplay(pad);
        Console.WriteLine("Report={0} bytes, slots={1}, range={2} × {3}, aspect={4:F4}",
            pad.ReportSize, pad.Slots.Length, pad.RangeX, pad.RangeY, pad.Aspect);
        var received = new List<Contact>();
        Action<byte[]> receive = b => PadDevice.Dispatch(devices, b, received.Add);
        for (int i = 0; i < pad.Slots.Length; i++)
        {
            received.Clear();
            receive(replay.Pack(replay.Frame(0, 0, true, 2, i), replay.Frame(.75, .25, true, 2, i),
                replay.Frame(1, 1, true, 2, i), replay.Frame(.1, .1, false, 2, i)));
            Check(received.Count == 4 && received[0].X == 0 && received[0].Y == 0 &&
                received[1].Phase == ContactPhase.Down && received[1].Id == 2 &&
                Math.Abs(received[1].X - .75) < .002 && Math.Abs(received[1].Y - .25) < .002 &&
                received[2].X == 1 && received[2].Y == 1 && received[3].Phase == ContactPhase.Up,
                "HID slot " + (i + 1) + " down / coordinates / up, batched reports");
        }
        received.Clear();
        receive(replay.Pack(replay.Frame(.5, .5, confidence:false), replay.Frame(.5, .5, contacts:2)));
        Check(received.Count == 2 && received.All(c => c.Phase == ContactPhase.Ignore), "palm and multiple fingers");
        received.Clear();
        receive(null); receive(new byte[4]); receive(new byte[32]);
        var bad = replay.Pack(replay.Frame(.5, .5)); BitConverter.GetBytes(int.MaxValue).CopyTo(bad, 28);
        receive(bad);
        Check(received.Count == 0, "bounds checks");
        var page = new InkPage();
        Action<byte[]> write = b => PadDevice.Dispatch(devices, b, page.Feed);
        write(replay.Pack(replay.Frame(.1, .1), replay.Frame(.2, .2, contacts:2),
            replay.Frame(.3, .3), replay.Frame(.4, .4, false)));
        Check(page.Count == 0, "no dot or trailing ink from pinch");
        write(replay.Pack(replay.Frame(.1, .1), replay.Frame(.2, .2, id:2), replay.Frame(.2, .2, false, id:2)));
        Check(page.Count == 2 && !page.Drawing, "changed finger ID splits a stroke");
        page.Undo();
        Check(page.Count == 1, "undo one stroke");
        page.Clear();
        Check(page.Count == 0, "clear");
        using (var ink = new WindowsInk())
        {
            Console.WriteLine(ink.Name);
            var samples = new Dictionary<string,string> {
                { "中", PadReplay.Zhong }, { "日", PadReplay.Ri }, { "十", "25 85/52 58" },
                { "一", "25 85" }, { "二", "33 73/18 98" }, { "三", "22 82/35 75/18 98" },
                { "田", "22 28/22 82 88/25 85/52 58/28 88" }, { "木", "24 84/51 59/54 37 18/54 77 98" }
            };
            foreach (var kv in samples)
            {
                page.Clear(); replay.Write(kv.Value, write);
                var candidates = ink.Read(page.Snapshot(), pad.Aspect);
                Console.WriteLine("  {0} ↦ {1}", kv.Key, string.Join(" ", candidates.Take(6)));
                Check(candidates.Contains(kv.Key) && page.Count == kv.Value.Split('/').Length && !page.Drawing,
                    "HID to Windows candidate list: " + kv.Key);
            }
            page.Clear(); replay.Write("55", write);
            ink.Read(page.Snapshot(), pad.Aspect);
            Check(page.Count == 1, "single-point stroke does not crash");
            page.Clear(); replay.Write(PadReplay.Zhong, write);
            var sw = Stopwatch.StartNew();
            for (int i = 0; i < 50; i++)
                if (!ink.Read(page.Snapshot(), pad.Aspect).Contains("中")) throw new Exception("unstable engine");
            Check(true, "50 recognitions with one context, mean " + (sw.ElapsedMilliseconds/50.0).ToString("F1") + " ms");
            var phrases = new[] { "你好", "中国", "中文", "明天", "三天", "天下", "山水", "大人",
                "水木", "十月", "日月", "中日", "一二三", "中国人", "王小明", "中国你好" };
            int trials = 0, top = 0, included = 0;
            foreach (var phrase in phrases)
            {
                int hits = 0;
                for (int seed = 0; seed <= 4; seed++)
                {
                    page.Clear();
                    replay.WritePhrase(phrase, write, 3, seed);
                    var words = ink.Read(page.Snapshot(), pad.Aspect, true);
                    if (seed == 0) Console.WriteLine("  {0} ↦ {1}", phrase, string.Join(" ",words.Take(4)));
                    if (words.FirstOrDefault() == phrase) top++;
                    if (words.Contains(phrase)) { included++; hits++; }
                    trials++;
                }
                Check(hits > 0, "whole-line candidates: " + phrase + " (" + hits + "/5 synthetic cases)");
            }
            Console.WriteLine("Synthetic phrases: {0} inputs, {1} first choice, {2} present",trials,top,included);
            page.Clear();
            replay.WritePhrase("你好",write,2);
            Check(ink.Read(page.Snapshot(),pad.Aspect,true).Contains("你好"), "two full-width characters");
            var saved = page.Snapshot();
            page.Clear(); page.Restore(saved);
            Check(page.Snapshot().SelectMany(s => s).SequenceEqual(saved.SelectMany(s => s)),
                "restored stroke coordinates are exact");
            // Six mildly sloped mouse drags used in the real desktop test. Verify
            // recognition at several packet rates while retaining the raw slope.
            var strokes = new[] {
                new[]{80,291,157,289}, new[]{226,265,273,264}, new[]{207,314,294,312},
                new[]{351,256,415,254}, new[]{359,289,403,287}, new[]{339,325,425,323}
            };
            foreach (int steps in new[]{1, 5, 18, 45})
            {
                var lines = strokes.Select(s => Enumerable.Range(0,steps+1).Select(k => new System.Windows.Point(
                    .5 + (s[0] + (s[2]-s[0])*k/(double)steps - 250)/395,
                    .5 + (s[1] + (s[3]-s[1])*k/(double)steps - 289)/230)).ToArray()).ToArray();
                var words = ink.Read(lines,1.7165,true);
                Check(words.FirstOrDefault()=="一二三" && lines[0][0].Y!=lines[0][steps].Y,
                    "slightly inclined horizontal strokes, " + steps + " intervals, original geometry retained");
            }
            var bend = new[] { new System.Windows.Point(.1,.1), new System.Windows.Point(.5,.6), new System.Windows.Point(.9,.1) };
            var packets = WindowsInk.StrokePackets(bend,1500,.5,.5,1,2000);
            Check(packets.Max(p=>p.Y) - packets.Min(p=>p.Y) >= 900, "preserve a corner between aligned endpoints");
        }
    }
    private static void CheckLayoutAndText()
    {
        var work = new System.Drawing.Rectangle(-1920, 90, 1920, 1040);
        var left = MainWindow.Beside(work, 500, 580, new Desktop.Position { X = -1880, Y = 150 }, 24);
        var right = MainWindow.Beside(work, 500, 580, new Desktop.Position { X = -90, Y = 1090 }, 24);
        Check(left.X > -1880 && left.Y >= work.Top && left.X + 500 <= work.Right,
            "paper avoids a left-side caret on a secondary display");
        Check(right.X + 500 < -90 && right.Y + 580 <= work.Bottom,
            "paper avoids a bottom-right caret on a secondary display");
        var narrow = new System.Drawing.Rectangle(0, 0, 680, 1000);
        var above = MainWindow.Beside(narrow, 500, 580, new Desktop.Position { X = 340, Y = 920 }, 24);
        var below = MainWindow.Beside(narrow, 500, 580, new Desktop.Position { X = 340, Y = 120 }, 24);
        Check(above.Y + 580 < 920 && below.Y > 120, "portrait display puts paper above or below caret");
        var text = "中日你好𠀀";
        var events = Desktop.MakeKeys(text);
        Check(events.Length == text.Length * 2 && events.Select((e,i) => e.Type == 1 && e.Scan == text[i/2] &&
            e.Flags == (i%2 == 0 ? 4 : 6) && !char.IsControl((char)e.Scan)).All(ok => ok),
            "Unicode payload has only paired text events, including surrogate pairs");
    }
#if CORE
    [STAThread] private static int Main()
    {
        try { Run(); return 0; } catch(Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
#endif
}
