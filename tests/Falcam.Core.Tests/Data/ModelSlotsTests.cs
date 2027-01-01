using Falcam.Core.Data;
using Falcam.Core.Install;
using Xunit;

namespace Falcam.Core.Tests.Data;

public class ModelSlotsTests
{
    [BmsFact]
    public void WingtipsOfTheF16StandOppositeEachOther()
    {
        BmsInstall install = BmsInstall.Open(BmsFactAttribute.Root!);
        var slots = ModelSlots.Read(install, install.BaseTheater, 1052);
        Assert.Equal(-15.7, slots[0][3], 1);
        Assert.Equal(15.7, slots[8][3], 1);
        Assert.Equal(slots[0][11], slots[8][11], 1);
    }

    [Fact]
    public void AMissingOrDamagedModelHasNoSlots() => SyntheticInstall.With(root =>
    {
        SyntheticInstall.PutBaseTdf(root);
        SyntheticInstall.Put(root, @"Data\Terrdata\objects\Models\5\Parent.dat", "TextureSets = 1\r\nAddLOD = Model_0.bml 50\r\n");
        SyntheticInstall.Put(root, @"Data\Terrdata\objects\Models\5\Model_0.bml", "not a model");
        BmsInstall install = BmsInstall.Open(root);
        Assert.Empty(ModelSlots.Read(install, install.BaseTheater, 4));
        Assert.Empty(ModelSlots.Read(install, install.BaseTheater, 5));
    });
}
