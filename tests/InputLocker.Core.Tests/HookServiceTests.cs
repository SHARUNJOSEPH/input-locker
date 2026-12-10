using InputLocker.Core.Hooks;

public class HookServiceTests
{
    [Fact]
    public void Install_StartsThread_And_Uninstall_Stops_It()
    {
        using var svc = new HookService();
        svc.Install();
        Assert.True(svc.IsInstalled);
        svc.Uninstall();
        Assert.False(svc.IsInstalled);
    }

    [Fact]
    public void Install_Is_Idempotent()
    {
        using var svc = new HookService();
        svc.Install();
        svc.Install(); // must not throw or install twice
        Assert.True(svc.IsInstalled);
    }
}
