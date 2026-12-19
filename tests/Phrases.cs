using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;

// Synthetic pen paths for tests only. These never ship in ZhiMo.exe.
internal static class Phrases
{
    private static readonly Dictionary<char,string> chars = new Dictionary<char,string> {
        {'中',"23 27/23 83 87/27 87/51 59"},
        {'国',"12 19/12 92 99/34 74/55 57/35 75/27 87/65 76/19 99"},
        {'文',"41 52/13 93/73 66 48 19/34 56 79 99"},
        {'人',"51 44 36 18/54 66 88"},
        {'大',"14 94/51 55 46 38 19/54 66 79 99"},
        {'天',"22 82/14 94/52 55 46 38 19/54 66 79 99"},
        {'下',"12 92/52 59/54 76"},
        {'日',"32 38/32 72 78/35 75/38 78"},
        {'月',"32 36 28 19/32 82 89 79/34 84/36 86"},
        {'三',"22 82/35 75/18 98"},
        {'二',"33 73/18 98"},
        {'一',"25 85"},
        {'山',"51 58/23 28 88/84 89"},
        {'水',"51 59 48/15 45 27 18/83 65/54 67 98"},
        {'明',"13 18/13 43 48/15 45/17 47/62 66 58 49/62 92 99 89/64 94/66 96"},
        {'小',"51 59 48/34 26 17/74 96"},
        {'王',"22 82/35 75/52 58/18 98"},
        {'十',"25 85/52 58"},
        {'木',"24 84/51 59/54 37 18/54 77 98"},
        {'你',"31 24 15/24 29/51 43 34/53 93 84/64 69 58/55 37/75 97"},
        {'好',"31 26 48/14 54/44 36 19/52 92 74/74 79 68/55 95"}
    };
    internal static Point[][] Draw(string text, double aspect, int columns = 3, int seed = 0)
    {
        var random = new Random(seed);
        double step = 1.0 / Math.Max(text.Length, columns);
        double unit = Math.Min(step * .081, .09 / aspect);
        var result = new List<Point[]>();
        double jitter() => seed == 0 ? 0 : random.NextDouble() - .5;
        for (int i = 0; i < text.Length; i++)
        {
            double center = (i + .5 + jitter()*.075)*step;
            double baseline = .5 + jitter()*.042;
            double xScale = unit * (1 + jitter()*.13);
            double yScale = unit * aspect * (1.06 + jitter()*.11);
            foreach (var stroke in PadReplay.Shape(chars[text[i]]))
            {
                var points = stroke.Select(p => new Point(
                    center + (p.X-.5)/.055 * xScale + jitter()*.0018,
                    baseline + (p.Y-.5)/.094 * yScale + jitter()*.002)).ToArray();
                result.Add(points);
            }
        }
        return result.ToArray();
    }

    internal static void WritePhrase(this PadReplay replay, string text, Action<byte[]> onRaw, int columns = 3, int seed = 0)
    {
        foreach (var line in Draw(text,replay.Pad.Aspect,columns,seed))
        {
            foreach (var p in line) onRaw(replay.Pack(replay.Frame(p.X,p.Y)));
            onRaw(replay.Pack(replay.Frame(line.Last().X,line.Last().Y,false)));
        }
    }
}
