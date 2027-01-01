using System.Text;
using Falcam.Core.Files;
using Xunit;

namespace Falcam.Core.Tests.Files;

public class AircraftNumbersTests
{
    private static readonly AircraftNumbers Sample = AircraftNumbers.Parse(Encoding.Latin1.GetBytes(
        "airframe {\r\n  mass: 1 \r\n}\r\nauxaero {  # everything else\r\n  canopy {\r\n    canopy_max_angle_deg: 30  # wide\r\n    name: \"a { b\"\r\n  } \r\n" +
        "  swing {\r\n    stage {\r\n      angle: 22\r\n    }\r\n    stage {\r\n      angle: 68.5\r\n    }\r\n  }\r\n  bays {\r\n    values: [30, 100, -9.5]\r\n    none: []\r\n  }\r\n}\r\n"));

    [Fact] public void ANumberIsFoundByItsPath() => Assert.Equal(30, Sample.Get("auxaero.canopy.canopy_max_angle_deg"));

    [Fact] public void RepeatedBlocksGiveAllTheirNumbers() => Assert.Equal([22, 68.5], Sample.All("auxaero.swing.stage.angle"));

    [Fact] public void AListGivesItsNumbers() => Assert.Equal([30, 100, -9.5], Sample.All("auxaero.bays.values"));

    [Fact]
    public void AMissingNumberIsNull()
    {
        Assert.Null(Sample.Get("auxaero.canopy.name"));
        Assert.Null(Sample.Get("canopy_max_angle_deg"));
        Assert.Empty(Sample.All("auxaero.bays.none"));
    }

    [Fact] public void AnythingElseIsReadAsNothing() => Assert.Null(AircraftNumbers.Parse(Encoding.Latin1.GetBytes("}\r\n}}{ x: 1\r\n")).Get("x"));

    [BmsFact]
    public void TheF16OpensItsCanopy30Degrees() => Assert.Equal(30, AircraftNumbers.Parse(
        File.ReadAllBytes(Path.Combine(BmsFactAttribute.Root!, @"Data\Sim\Acdata\F-16CM-50.txtpb"))).Get("auxaero.canopy.canopy_max_angle_deg"));
}
