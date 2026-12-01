using ASTER.Workstation.App;
using Xunit;

namespace ASTER.Workstation.Intelligence.Tests;

public sealed class AiProviderSettingsTests
{
    [Fact]
    public void NewSettings_EnableAutomaticModelUnloadForSafeModelSwitching()
    {
        var settings = new AiProviderSettings();

        Assert.True(settings.EnableAutomaticModelUnload);
    }

    [Fact]
    public void NewSettings_KeepAutomaticModelRoutingEnabled()
    {
        var settings = new AiProviderSettings();

        Assert.True(settings.EnableAutomaticModelRouting);
    }
}
