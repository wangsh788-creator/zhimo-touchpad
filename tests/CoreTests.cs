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
        }
    }
#if CORE
    [STAThread] private static int Main()
    {
        try { Run(); return 0; } catch(Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
#endif
}
