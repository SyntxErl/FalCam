using Falcam.Core.Files;
using Falcam.Core.Setup;
using Xunit;
using static Falcam.Core.Setup.StateControl;

namespace Falcam.Core.Tests.Setup;

public class StateControlsTests
{
    private const double Degree = Math.PI / 180;

    private const string Angles = "airframe {\ngear {\nrange_deg: 110\n}\ngear {\nrange_deg: 90\n}\n}\nauxaero {\ncanopy {\ncanopy_max_angle_deg: 30\n}\nwing_fold {\nanim_wing_fold_angle_deg: 0\n}\nswing_wing {\nanim_swing_wing_stages {\nanim_swing_wing_stage {\nangle: 22\n}\nanim_swing_wing_stage {\nangle: 68\n}\n}\n}\nbomb_bays {\nmax_bay_angle_deg {\nvalues: [30, 100, 90, 90, 90]\n}\n}\n}\n";

    internal static StateControls Of(int[] parts, (int, int)[] switches) => StateControls.Of(
        new ModelParts(parts.ToHashSet(), switches.ToHashSet()), AircraftNumbers.Parse(System.Text.Encoding.Latin1.GetBytes(Angles)));

    private static readonly StateControls Fighter = Of([19, 20, 30, 89], [(1, 0), (5, 0), (60, 0), (60, 1), (24, 0)]);

    [Fact] public void OnlySupportedControlsAreOffered() => Assert.Equal([Gear, Canopy, Chocks, DragChute], Fighter.Supported);

    [Fact] public void APartThatTheFileNeverMovesIsNotOffered() => Assert.Empty(Of([6], []).Supported);

    [Fact]
    public void HalfOpenIsHalfTheFilesAngle() =>
        Assert.Equal(15 * Degree, Fighter.LookOf(Fighter.With(AircraftStates.InFlight, Canopy, 0.5)).Dofs[30], 9);

    [Fact]
    public void BaysTakeTheirOwnAngles()
    {
        StateControls bomber = Of([78, 79], []);
        var dofs = bomber.LookOf(bomber.With(AircraftStates.InFlight, Bays, 1)).Dofs;
        Assert.Equal((30 * Degree, 100 * Degree), (dofs[78], dofs[79]));
    }

    [Fact]
    public void ChocksLowerTheGear()
    {
        AircraftStates s = Fighter.With(AircraftStates.InFlight, Chocks, 1);
        Assert.Equal((1, 1), (s[Chocks], s[Gear]));
        var look = Fighter.LookOf(s);
        Assert.Equal((110 * Degree, true, true, true), (look.Dofs[19], look.Switches[(60, 0)], look.Switches[(60, 1)], look.Switches[(1, 0)]));
    }

    /// <summary>As <c>AircraftClass::RunGear</c> does it in the game.</summary>
    [Fact]
    public void ALegAndItsDoorTurnByTheAngleOfTheFile()
    {
        StateControls jet = Of([19, 20, 21, 22, 23], [(1, 0), (14, 0), (17, 0), (20, 0)]);
        var look = jet.LookOf(jet.With(AircraftStates.InFlight, Gear, 1));
        // The file has two legs, so the third stays up. Switch 14 is for a door that broke off.
        Assert.Equal([19, 20, 22, 23], look.Dofs.Keys.Where(k => k < 80).Order());
        Assert.Equal((110 * Degree, 110 * Degree, 90 * Degree), (look.Dofs[19], look.Dofs[22], look.Dofs[23]));
        Assert.Equal([(1, 0), (17, 0), (20, 0)], look.Switches.Where(s => s.Value).Select(s => s.Key).Order());
    }

    /// <summary>BMS hides a broken leg only, also while the gear is up.</summary>
    [Fact]
    public void AWholeLegIsShownInFlightToo()
    {
        var look = Of([19], [(1, 0), (17, 0), (20, 0)]).LookOf(AircraftStates.InFlight);
        Assert.Equal([(20, 0)], look.Switches.Where(s => s.Value).Select(s => s.Key));
    }

    [Fact] public void RaisingTheGearTakesTheChocksAway() => Assert.Equal(0, Fighter.With(Fighter.Parked, Gear, 0)[Chocks]);

    [Fact]
    public void ParkedUsesOnlyWhatThereIs() => Assert.Equal([Gear, Canopy, Chocks], Fighter.Parked.Values.Keys.Order());

    [Fact]
    public void ThePilotKeepsLookingAhead()
    {
        Assert.Equal(-15 * Degree, Fighter.LookOf(AircraftStates.InFlight).Dofs[89], 9);
        Assert.Equal(-15 * Degree, Fighter.LookOf(Fighter.Parked).Dofs[89], 9);
    }

    [Fact]
    public void InFlightShowsTheCanopyAndNothingLoose()
    {
        var look = Fighter.LookOf(AircraftStates.InFlight);
        Assert.Equal((true, false, false), (look.Switches[(5, 0)], look.Switches[(60, 0)], look.Switches[(24, 0)]));
        Assert.False(look.Dofs.ContainsKey(19));
    }

    /// <summary>The numbers call part 82 a weapon bay. On the F-18s, the only ones that have it, it is the launch bar.</summary>
    [Fact] public void TheLaunchBarIsNotAWeaponBay() => Assert.Empty(Of([82], []).Supported);

    [Fact]
    public void AnUnsupportedControlChangesNothing() => Assert.Equal(AircraftStates.InFlight, Fighter.With(AircraftStates.InFlight, Hook, 1));

    [Fact]
    public void StatesAreEqualByWhatTheyHold()
    {
        Assert.Equal(Fighter.Parked, Fighter.With(Fighter.With(AircraftStates.InFlight, Canopy, 1), Chocks, 1));
        Assert.Equal(AircraftStates.InFlight, Fighter.With(Fighter.With(AircraftStates.InFlight, Canopy, 1), Canopy, 0));
    }
}
