using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

// The real network, from files that hold game data and are not in Git.
public sealed class RailMap
{
    public readonly RailTrack[] Tracks;
    public readonly Junction[] Points;

    // The folder is next to the script, however deep the build output is.
    public static string Find(string name)
    {
        for (var at = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory); at != null; at = at.Parent)
        {
            string path = Path.Combine(at.FullName, "tests", "map", "out", name);
            if (File.Exists(path)) return path;
        }
        return null;
    }

    public RailMap(string path)
    {
        var rows = File.ReadAllLines(path).Select(row => row.Split('\t')).ToArray();
        var tracks = rows.Where(row => row[0] == "T").ToArray();
        var sets = rows.Where(row => row[0] == "J").ToArray();
        Tracks = tracks.Select(row => new RailTrack
        {
            name = row[1],
            turntable = row[2] == "1" ? new TurntableRailTrack() : null,
            span = Number(row[7]),
            points = row[8].Split(' ').Select(point =>
            {
                var at = point.Split(',');
                return new SetPoint { position = new Vector3d { x = Number(at[0]), y = Number(at[1]), z = Number(at[2]) } };
            }).ToArray()
        }).ToArray();
        Points = sets.Select(row => new Junction
        {
            inBranch = Branch(row[1]),
            outBranches = row[2].Split(' ').Select(Branch).ToList()
        }).ToArray();
        for (int i = 0; i < tracks.Length; i++)
        {
            var track = Tracks[i];
            if (tracks[i][3] != "-1") track.inJunction = Points[int.Parse(tracks[i][3])];
            if (tracks[i][4] != "-1") track.outJunction = Points[int.Parse(tracks[i][4])];
            if (Branch(tracks[i][5]) is Junction.Branch before) track.input.Add(before);
            if (Branch(tracks[i][6]) is Junction.Branch after) track.output.Add(after);
        }
    }

    public RailTrack this[string name] => Tracks.Single(track => track.name == name);

    private Junction.Branch Branch(string text) => text == "-" ? null
        : new Junction.Branch(Tracks[int.Parse(text.Substring(0, text.Length - 1))], text.EndsWith("s"));

    private static double Number(string text) => double.Parse(text, CultureInfo.InvariantCulture);
}
