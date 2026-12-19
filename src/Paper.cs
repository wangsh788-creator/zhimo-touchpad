using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;

namespace ZhiMo
{
    internal sealed class Paper : FrameworkElement
    {
        private static SolidColorBrush ColorOf(string hex)
        {
            var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); b.Freeze(); return b;
        }
        private static Pen PenOf(string color, double width, bool dotted = false)
        {
            var pen = new Pen(ColorOf(color), width)
            {
                StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round
            };
            if (dotted) pen.DashStyle = new DashStyle(new double[] { 4, 5 }, 0);
            pen.Freeze();
            return pen;
        }
        private static readonly Brush Sheet = ColorOf("#FFFDF8"), Dot = ColorOf("#162F2D"),
            Tip = ColorOf("#BB4934");
        private static readonly Pen Edge = PenOf("#D9D9CE", 1), Grid = PenOf("#EAD6C9", 1, true),
            Accent = PenOf("#D49A82", 1.3), Ink = PenOf("#162F2D", 4.7), PhraseInk = PenOf("#162F2D", 3.65);
        internal InkPage Page { get; set; }
        internal double Aspect { get; set; } = 12.0 / 7;
        internal bool ShowGrid { get; set; } = true;
        internal bool WholeLine { get; set; } = true;

        private Rect Area
        {
            get
            {
                var w = Math.Max(1, ActualWidth - 18); var h = Math.Max(1, ActualHeight - 18);
                if (w > h * Aspect) w = h * Aspect;
                else h = w / Aspect;
                return new Rect((ActualWidth - w)/2, (ActualHeight - h)/2, w, h);
            }
        }

        internal Contact MouseSample(Point p)
        {
            var r = Area;
            return new Contact(ContactPhase.Down, -1, (p.X-r.Left)/r.Width, (p.Y-r.Top)/r.Height);
        }

        protected override void OnRender(DrawingContext dc)
        {
            if (ActualWidth < 5 || ActualHeight < 5) return;
            dc.DrawRoundedRectangle(Sheet, Edge, new Rect(.5, .5, ActualWidth-1, ActualHeight-1), 12, 12);
            var area = Area;
            if (ShowGrid && WholeLine)
            {
                // Three visual guides only. The paper is one continuous input surface.
                double step = area.Width / 3.0;
                double half = Math.Min(area.Height * .39, step * .443);
                var y = ActualHeight / 2;
                for (int i = 0; i < 3; i++)
                {
                    double x = area.Left + (i + .5) * step;
                    dc.DrawRectangle(null, Grid, new Rect(x - half, y - half, half * 2, half * 2));
                    dc.DrawLine(Grid, new Point(x, y-half), new Point(x, y+half));
                    dc.DrawLine(Grid, new Point(x-half, y), new Point(x+half, y));
                    dc.DrawLine(Accent, new Point(x-half,y-half), new Point(x-half+8,y-half));
                    dc.DrawLine(Accent, new Point(x-half,y-half), new Point(x-half,y-half+8));
                    dc.DrawLine(Accent, new Point(x+half,y+half), new Point(x+half-8,y+half));
                    dc.DrawLine(Accent, new Point(x+half,y+half), new Point(x+half,y+half-8));
                }
            }
            else if (ShowGrid)
            {
                var cx = ActualWidth/2; var cy = ActualHeight/2;
                var s = Math.Min(area.Width, area.Height) * .4375;
                dc.DrawRectangle(null, Grid, new Rect(cx - s, cy - s, 2*s, 2*s));
                dc.DrawLine(Grid, new Point(cx - s, cy - s), new Point(cx + s, cy + s));
                dc.DrawLine(Grid, new Point(cx + s, cy - s), new Point(cx - s, cy + s));
                dc.DrawLine(Grid, new Point(cx, cy - s), new Point(cx, cy + s));
                dc.DrawLine(Grid, new Point(cx - s, cy), new Point(cx + s, cy));
                for (int x = -1; x <= 1; x += 2)
                for (int y = -1; y <= 1; y += 2)
                {
                    var p = new Point(cx+x*s, cy+y*s);
                    dc.DrawLine(Accent, p, new Point(p.X-x*9, p.Y));
                    dc.DrawLine(Accent, p, new Point(p.X, p.Y-y*9));
                }
            }
            if (Page == null || Page.Count == 0) return;
            Point map(Point p) => new Point(area.Left + area.Width*p.X, area.Top + area.Height*p.Y);
            foreach (var line in Page.Lines)
            {
                var start = map(line[0]);
                if (line.Count == 1)
                {
                    dc.DrawEllipse(Dot, null, start, 2.8, 2.8);
                    continue;
                }
                var geometry = new StreamGeometry();
                using (var ctx = geometry.Open())
                {
                    ctx.BeginFigure(start, false, false);
                    for (int i = 1; i < line.Count - 1; i++)
                    {
                        var p = map(line[i]); var q = map(line[i+1]);
                        ctx.QuadraticBezierTo(p, new Point((p.X+q.X)/2, (p.Y+q.Y)/2), true, true);
                    }
                    ctx.LineTo(map(line[line.Count - 1]), true, true);
                }
                geometry.Freeze();
                dc.DrawGeometry(null, WholeLine ? PhraseInk : Ink, geometry);
            }
            if (Page.Drawing)
            {
                var last = Page.Lines[Page.Count-1];
                dc.DrawEllipse(Tip, null, map(last[last.Count-1]), 4.2, 4.2);
            }
        }
    }
}
