using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;

namespace ZhiMo
{
    // Coordinates are normalized to the physical pad, independent of the screen DPI.
    internal sealed class InkPage
    {
        private readonly List<List<Point>> lines = new List<List<Point>>();
        private int activeId;
        private bool waitForLift;
        internal bool Drawing { get; private set; }
        internal int Count => lines.Count;
        internal IReadOnlyList<List<Point>> Lines => lines;
        internal int Revision { get; private set; }
        internal const int MaxStrokes = 96;
        internal Point[][] Snapshot() => lines.Select(line => line.ToArray()).ToArray();
        internal event Action Changed;
        internal event Action Lifted;

        private void Notify()
        {
            Revision++;
            Changed?.Invoke();
        }

        internal void Feed(Contact c)
        {
            if (c.Phase == ContactPhase.Ignore)
            {
                waitForLift = true;
                // Never retain the first finger of a pinch as an accidental dot.
                if (Drawing && lines[Count - 1].Count <= 3) { Undo(); waitForLift = true; }
                else Finish();
                return;
            }
            if (c.Phase == ContactPhase.Up)
            {
                waitForLift = false;
                Finish();
                return;
            }
            if (waitForLift) return;
            var point = new Point(Math.Min(1, Math.Max(0, c.X)), Math.Min(1, Math.Max(0, c.Y)));
            if (Drawing && c.Id != activeId) Finish();
            if (!Drawing)
            {
                if (Count >= MaxStrokes) return;
                Drawing = true;
                activeId = c.Id;
                lines.Add(new List<Point> { point });
                Notify();
                return;
            }
            var line = lines[Count - 1];
            if (line.Count < 4096 && (point - line[line.Count - 1]).LengthSquared > 0.00000045)
            {
                line.Add(point);
                Notify();
            }
        }

        private void Finish()
        {
            if (!Drawing) return;
            Drawing = false;
            Lifted?.Invoke();
        }

        internal void Undo()
        {
            if (Count == 0) return;
            waitForLift = Drawing;
            Drawing = false;
            lines.RemoveAt(Count - 1);
            Notify();
            if (Count != 0) Lifted?.Invoke();
        }

        internal void Clear()
        {
            Drawing = waitForLift = false;
            lines.Clear();
            Notify();
        }

        internal void RefreshRecognition()
        {
            if (Drawing) return;
            Notify();
            if (Count != 0) Lifted?.Invoke();
        }

        internal void Restore(Point[][] snapshot)
        {
            if (Drawing) return;
            waitForLift = false;
            lines.Clear();
            foreach (var line in snapshot) lines.Add(new List<Point>(line));
            RefreshRecognition();
        }
    }
}
