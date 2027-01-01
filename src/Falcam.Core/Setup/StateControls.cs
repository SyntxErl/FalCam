using Falcam.Core.Files;
using Falcam.Core.Models;

namespace Falcam.Core.Setup;

/// <summary>Something about an aircraft that can be opened, lowered or switched on.</summary>
public enum StateControl { Gear, Canopy, Chocks, Covers, AirBrakes, Flaps, Hook, DragChute, WingSweep, WingFold, Bays }

/// <summary>The states an aircraft is shown in. What is not named is as in flight.</summary>
/// <param name="Values">From 0, as in flight, to 1.</param>
[System.Text.Json.Serialization.JsonConverter(typeof(StatesJson))]
public sealed record AircraftStates(IReadOnlyDictionary<StateControl, double> Values)
{
    /// <summary>Gear up, everything closed and nothing on the ground.</summary>
    public static AircraftStates InFlight { get; } = new(new Dictionary<StateControl, double>());

    public double this[StateControl c] => Values.GetValueOrDefault(c);

    internal AircraftStates Set(StateControl c, double value)
    {
        var values = Values.ToDictionary();
        value = double.IsFinite(value) ? Math.Clamp(value, 0, 1) : 0;
        if (value == 0) values.Remove(c); else values[c] = value;
        return new AircraftStates(values);
    }

    public bool Equals(AircraftStates? other) => other is not null && Enum.GetValues<StateControl>().All(c => this[c] == other[c]);

    public override int GetHashCode() => Enum.GetValues<StateControl>().Aggregate(0, (h, c) => HashCode.Combine(h, this[c]));
}

/// <summary>The numbered parts and switches of a 3D model.</summary>
public sealed record ModelParts(IReadOnlySet<int> Dofs, IReadOnlySet<(int Number, int Branch)> Switches)
{
    public static ModelParts Of(BmsModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        return new ModelParts(model.Parts, model.Switches);
    }
}

/// <summary>What the renderer needs to pose a model.</summary>
/// <param name="Dofs">Moving parts that differ from rest, in radians or as BMS gives them.</param>
/// <param name="Switches">Switches set against the model's own default.</param>
public sealed record ModelLook(IReadOnlyDictionary<int, double> Dofs, IReadOnlyDictionary<(int Number, int Branch), bool> Switches);

/// <summary>
/// Which states an aircraft can be shown in, and what each means for its model. The part numbers are
/// fixed by the game program (<c>DOF.xml</c> and <c>switch.xml</c> of the BMS Blender plugin); how far a
/// part moves stands in the aircraft file.
/// </summary>
public sealed class StateControls
{
    /// <summary>Models leave the canopy off until BMS says otherwise.</summary>
    private const int CanopySwitch = 5;

    /// <summary>
    /// The pilot's nod. BMS turns the head of your own pilot the way you look in the cockpit, which is 15
    /// degrees down until you look elsewhere.
    /// </summary>
    private const int PilotNod = 89;
    private const double UsualNod = -15;

    /// <summary>The legs of the gear in the order of the aircraft file, and the door of each.</summary>
    private static readonly int[] Legs = [19, 20, 21, 68, 69, 70, 71, 72], Doors = [22, 23, 24, 73, 74, 75, 76, 77];

    /// <summary>
    /// What BMS shows of each leg while the gear is down: the leg, and what an open door uncovers. Switches 14 to 16
    /// and 37 to 41 are for doors that broke off.
    /// </summary>
    private static readonly int[] GearSwitches = [1, 2, 3, 32, 33, 34, 35, 36, 17, 18, 19, 42, 43, 44, 45, 46];

    /// <summary>The leg that is not broken, which BMS shows whether the gear is up or down.</summary>
    private static readonly int[] WholeLegs = [20, 21, 22, 48, 49, 50, 51, 52];

    private sealed record Rule(IReadOnlyDictionary<int, double> Dofs, IReadOnlyList<(int, int)> Switches);

    private readonly ModelParts _parts;
    private readonly SortedDictionary<StateControl, Rule> _rules = [];

    private StateControls(ModelParts parts) => _parts = parts;

    /// <summary>The controls that move something on this model.</summary>
    public IReadOnlyList<StateControl> Supported => [.. _rules.Keys];

    /// <summary>On the ground: gear down, canopy open, chocks and covers on, as far as the model has them.</summary>
    public AircraftStates Parked => new[] { StateControl.Gear, StateControl.Canopy, StateControl.Chocks, StateControl.Covers }
        .Aggregate(AircraftStates.InFlight, (s, c) => With(s, c, 1));

    /// <summary>Whether a control can stand anywhere between its ends.</summary>
    public static bool IsGradual(StateControl c) => c is StateControl.Canopy or StateControl.WingSweep;

    public static StateControls Of(ModelParts parts, AircraftNumbers numbers)
    {
        ArgumentNullException.ThrowIfNull(parts);
        ArgumentNullException.ThrowIfNull(numbers);
        var all = new StateControls(parts);
        double Angle(string path) => (numbers.Get("auxaero." + path) ?? 0) * Math.PI / 180;
        void Add(StateControl c, IEnumerable<(int Part, double Value)> dofs, params int[] switches)
        {
            Dictionary<int, double> moved = dofs.Where(d => d.Value != 0 && parts.Dofs.Contains(d.Part)).ToDictionary(d => d.Part, d => d.Value);
            List<(int, int)> set = parts.Switches.Where(s => switches.Contains(s.Number)).ToList();
            if (moved.Count > 0 || set.Count > 0) all._rules[c] = new Rule(moved, set);
        }

        // BMS turns a leg and its door by the same angle. Where the model lets them go less far, they stop there.
        IEnumerable<double> gear = numbers.All("airframe.gear.range_deg").Take(Legs.Length).Select(a => a * Math.PI / 180);
        Add(StateControl.Gear, gear.SelectMany((a, i) => new[] { (Legs[i], a), (Doors[i], a) }), GearSwitches);
        Add(StateControl.Canopy, [(30, Angle("canopy.canopy_max_angle_deg"))]);
        Add(StateControl.Chocks, [], 60);
        Add(StateControl.Covers, [], 73);
        double brake = Angle("air_brakes.airbrake_max_angle_deg");
        Add(StateControl.AirBrakes, [(15, brake), (16, brake), (17, brake), (18, brake)]);
        double back = Angle("tef.tef_max_angle"), front = Angle("lef.lef_max_angle");
        Add(StateControl.Flaps, [(28, back), (29, back), (9, front), (10, front)]);
        Add(StateControl.Hook, [(37, Angle("hook.anim_hook_angle_deg"))], 23);
        Add(StateControl.DragChute, [], 24);
        IReadOnlyList<double> stages = numbers.All("auxaero.swing_wing.anim_swing_wing_stages.anim_swing_wing_stage.angle");
        Add(StateControl.WingSweep, [(46, stages.Count == 0 ? 0 : stages.Max() * Math.PI / 180)]);
        Add(StateControl.WingFold, [(6, Angle("wing_fold.anim_wing_fold_angle_deg"))]);
        // The fifth, part 82, is the launch bar of the F-18s.
        Add(StateControl.Bays, numbers.All("auxaero.bomb_bays.max_bay_angle_deg.values").Take(4).Select((a, i) => (78 + i, a * Math.PI / 180)), 53, 54, 55, 56);
        return all;
    }

    /// <summary>Changes one state. Chocks need the gear down, so each brings the other along.</summary>
    public AircraftStates With(AircraftStates now, StateControl c, double value)
    {
        ArgumentNullException.ThrowIfNull(now);
        if (!_rules.ContainsKey(c)) return now;
        now = now.Set(c, IsGradual(c) ? value : value > 0 ? 1 : 0);
        if (c == StateControl.Chocks && value > 0 && _rules.ContainsKey(StateControl.Gear)) now = now.Set(StateControl.Gear, 1);
        if (c == StateControl.Gear && value <= 0) now = now.Set(StateControl.Chocks, 0);
        return now;
    }

    /// <summary>What a set of states means for the model.</summary>
    public ModelLook LookOf(AircraftStates s)
    {
        ArgumentNullException.ThrowIfNull(s);
        var dofs = new Dictionary<int, double> { [PilotNod] = UsualNod * Math.PI / 180 };
        var switches = _parts.Switches.Where(k => k.Number == CanopySwitch || WholeLegs.Contains(k.Number)).ToDictionary(k => k, _ => true);
        foreach ((StateControl c, Rule rule) in _rules)
        {
            double value = s[c];
            // The gear's own switches are left as the model has them while it is up.
            if (c != StateControl.Gear || value > 0) foreach ((int, int) k in rule.Switches) switches[k] = value > 0;
            if (value > 0) foreach ((int part, double full) in rule.Dofs) dofs[part] = full * value;
        }
        return new ModelLook(dofs, switches);
    }
}
