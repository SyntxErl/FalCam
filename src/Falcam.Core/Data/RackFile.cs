using System.Globalization;

namespace Falcam.Core.Data;

/// <summary>A rack and what it carries. Classes are in lower case.</summary>
public sealed record Rack(string Name, int ModelCt, int Stations, IReadOnlySet<int> Weapons,
                          IReadOnlySet<int> SimWeapons, IReadOnlySet<string> Classes, bool Any,
                          IReadOnlyList<IReadOnlyList<int>> LoadOrders);

/// <summary>A pylon and the racks that fit it, in the order BMS tries them.</summary>
public sealed record Pylon(int ModelCt, IReadOnlyList<string> Racks);

/// <summary>
/// <c>BmsRack.dat</c>: which pylon and rack hold which weapon. Names ignore case, as the aircraft files
/// spell them differently. A line that makes no sense is skipped, so one mistake costs one rack.
/// </summary>
public sealed class RackFile
{
    private readonly Dictionary<string, Rack> _racks = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, IReadOnlyList<Pylon>> _groups = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>A rack by name, or null.</summary>
    public Rack? Rack(string name) => _racks.GetValueOrDefault(name);

    /// <summary>The pylons of a rack group, or null when there is no such group.</summary>
    public IReadOnlyList<Pylon>? Group(string name) => _groups.GetValueOrDefault(name);

    /// <summary>Reads the file's text.</summary>
    public static RackFile Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var file = new RackFile();
        RackDraft? rack = null;
        string? group = null;
        List<(int Ct, List<string> Racks)> pylons = [];

        void Finish()
        {
            if (rack is not null) file._racks.TryAdd(rack.Name, rack.Build());
            if (group is not null) file._groups.TryAdd(group, pylons.Select(p => new Pylon(p.Ct, p.Racks)).ToList());
            (rack, group, pylons) = (null, null, []);
        }

        foreach (string raw in text.Split('\n'))
        {
            int comment = raw.IndexOf('#');
            string[] words = (comment < 0 ? raw : raw[..comment])
                .Split([' ', '\t', '\r', ','], StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0) continue;
            string[] values = words[1..];
            string? first = values.FirstOrDefault();

            switch (words[0].ToLowerInvariant())
            {
                case "definerack": Finish(); if (first is not null) rack = new RackDraft(first); break;
                case "definegroup": Finish(); group = first; break;
                case "addpylon" when group is not null: pylons.Add((0, [])); break;
                case "pylonct" when pylons.Count > 0: pylons[^1] = (Number(first, 0), pylons[^1].Racks); break;
                case "addrack" when pylons.Count > 0 && first is not null: pylons[^1].Racks.Add(first); break;
                case "rackct" when rack is not null: rack.ModelCt = Number(first, 0); break;
                case "rackstations" when rack is not null: rack.Stations = Math.Max(1, Number(first, 1)); break;
                case "addwid" when rack is not null: rack.Weapons.UnionWith(Numbers(values)); break;
                case "addswd" when rack is not null: rack.SimWeapons.UnionWith(Numbers(values)); break;
                case "addwclass" when rack is not null: rack.Classes.UnionWith(values.Select(v => v.ToLowerInvariant())); break;
                case "addany" when rack is not null: rack.Any = true; break;
                case "addloadorder" when rack is not null: rack.LoadOrders.Add(Numbers(values).ToList()); break;
            }
        }
        Finish();
        return file;
    }

    private static int Number(string? text, int missing) =>
        int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? n : missing;

    private static IEnumerable<int> Numbers(IEnumerable<string> texts) =>
        texts.Select(t => Number(t, -1)).Where(n => n >= 0);

    private sealed class RackDraft(string name)
    {
        internal string Name { get; } = name;
        internal int ModelCt, Stations = 1;
        internal bool Any;
        internal HashSet<int> Weapons { get; } = [];
        internal HashSet<int> SimWeapons { get; } = [];
        internal HashSet<string> Classes { get; } = new(StringComparer.Ordinal);
        internal List<IReadOnlyList<int>> LoadOrders { get; } = [];

        internal Rack Build() => new(Name, ModelCt, Stations, Weapons, SimWeapons, Classes, Any, LoadOrders);
    }
}
