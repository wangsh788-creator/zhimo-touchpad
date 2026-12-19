using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using ZhiMo;

internal sealed class PadReplay
{
    [DllImport("hid.dll")]
    private static extern int HidP_SetData(int type, [In, Out] PadDevice.Field[] fields, ref uint count,
        byte[] descriptor, [In, Out] byte[] report, uint length);
    internal readonly PadDevice Pad;
    internal PadReplay(PadDevice pad) { Pad = pad; }

    // Assemble a synthetic report with the attached device's own HID descriptor using
    // HidP_SetData. No report is submitted to the driver or injected into the system.
    internal byte[] Frame(double x, double y, bool down = true, int id = 1, int slot = 0,
        bool confidence = true, int contacts = 1)
    {
        var finger = Pad.Slots[slot];
        var fields = new List<PadDevice.Field>();
        Action<int, int> add = (index, value) => {
            if (index >= 0) fields.Add(new PadDevice.Field { Index = (ushort)index, Value = (uint)value });
        };
        if (down) add(finger.Tip, 1);
        if (confidence) add(finger.Confidence, 1);
        add(finger.Identifier, id);
        add(finger.X, (int)Math.Round(finger.X0 + (finger.X1 - finger.X0) * x));
        add(finger.Y, (int)Math.Round(finger.Y0 + (finger.Y1 - finger.Y0) * y));
        add(Pad.CountIndex, contacts);
        var report = new byte[Pad.ReportSize];
        report[0] = finger.ReportId;
        uint count = (uint)fields.Count;
        int rc = HidP_SetData(0, fields.OrderBy(f => f.Index).ToArray(), ref count, Pad.Descriptor, report, (uint)report.Length);
        if (rc != 0x00110000 || count != fields.Count)
            throw new Exception("HidP_SetData failed: " + rc.ToString("X8") + " items " + count);
        return report;
    }

    internal byte[] Pack(params byte[][] reports)
    {
        var raw = new byte[32 + reports.Sum(r => r.Length)];
        BitConverter.GetBytes(2).CopyTo(raw, 0);
        BitConverter.GetBytes(raw.Length).CopyTo(raw, 4);
        BitConverter.GetBytes(Pad.Handle.ToInt64()).CopyTo(raw, 8);
        BitConverter.GetBytes(Pad.ReportSize).CopyTo(raw, 24);
        BitConverter.GetBytes(reports.Length).CopyTo(raw, 28);
        for (int i = 0; i < reports.Length; i++) reports[i].CopyTo(raw, 32 + i * Pad.ReportSize);
        return raw;
    }

    internal static Point[][] Shape(string shape)
    {
        return shape.Split('/').Select(line =>
        {
            var vertices = line.Trim().Split(' ').Select(pair => new Point(
                .5 + (pair[0] - '5') * .055, .5 + (pair[1] - '5') * .094)).ToArray();
            var points = new List<Point> { vertices[0] };
            for (int i = 1; i < vertices.Length; i++)
                for (int t = 1; t <= 18; t++)
                    points.Add(vertices[i-1] + (vertices[i] - vertices[i-1]) * (t / 18.0));
            return points.ToArray();
        }).ToArray();
    }

    internal void Write(string shape, Action<byte[]> onRaw)
    {
        foreach (var line in Shape(shape))
        {
            foreach (var p in line) onRaw(Pack(Frame(p.X, p.Y)));
            var last = line.Last();
            onRaw(Pack(Frame(last.X, last.Y, false)));
        }
    }

    internal const string Zhong = "23 27/23 83 87/27 87/51 59";
    internal const string Ri = "32 38/32 72 78/35 75/38 78";
}
