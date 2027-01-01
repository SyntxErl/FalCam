using Falcam.Core.Data;
using Xunit;

namespace Falcam.Core.Tests.Data;

public class RackFileTests
{
    internal const string Text = """
        definerack Ter-3          # a comment with addwid 99
        	racksmsname TER
        	rackct 312
        	rackstations 3
        	weapjettmodes EMERGENCY,SELECTIVE
        	addwclass rocket, bomb,GBU
        	addwid 20 21
        	addloadorder 0
        	addloadorder 2 1
        definerack single
        	rackct 0
        	rackstations 1
        	addwclass bomb
        	addswd 288
        definerack anything
        	rackct 0
        	rackstations 1
        	addany

        definegroup Wing-3
        	addpylon
        		pylonsmsname MAU
        		pylonct 310
        			addrack
        			addrack no-such-rack
        			addrack single
        			addrack ter-3 
        	addpylon
        		pylonct 0
        			addrack no-such-rack
        """;

    [Fact]
    public void ReadsARack()
    {
        Rack r = RackFile.Parse(Text).Rack("TER-3")!;
        Assert.Equal((312, 3, false), (r.ModelCt, r.Stations, r.Any));
        Assert.True(r.Classes.SetEquals(["rocket", "bomb", "gbu"]));
        Assert.True(r.Weapons.SetEquals([20, 21]));
        Assert.Equal([[0], [2, 1]], r.LoadOrders);
    }

    [Fact]
    public void ReadsTheOtherWaysToTakeAWeapon()
    {
        RackFile f = RackFile.Parse(Text);
        Assert.True(f.Rack("single")!.SimWeapons.SetEquals([288]));
        Assert.True(f.Rack("anything")!.Any);
    }

    [Fact]
    public void ReadsAGroupAndIgnoresAnEmptyAddrack()
    {
        IReadOnlyList<Pylon> g = RackFile.Parse(Text.ReplaceLineEndings("\r\n")).Group("wing-3")!;
        Assert.Equal([310, 0], g.Select(p => p.ModelCt));
        Assert.Equal(["no-such-rack", "single", "ter-3"], g[0].Racks);
    }

    [Fact]
    public void AnUnknownNameIsNull()
    {
        Assert.Null(RackFile.Parse(Text).Group("su27_2"));
        Assert.Null(RackFile.Parse(Text).Rack("su27_2"));
    }

    [Fact]
    public void DamagedLinesAreIgnored()
    {
        RackFile f = RackFile.Parse("rackct 5\naddpylon\ndefinerack\naddwid 1\ndefinerack a\nrackct x\nrackstations\naddwid 3 y 4\naddrack b\n");
        Rack a = f.Rack("a")!;
        Assert.Equal((0, 1), (a.ModelCt, a.Stations));
        Assert.True(a.Weapons.SetEquals([3, 4]));
    }
}
