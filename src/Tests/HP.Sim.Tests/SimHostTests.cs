using HP.Sim;
using HP.Sim.Engine;

namespace HP.Sim.Tests;

public class SimHostTests
{
    [Fact]
    public void KeyboardForwardMapsToTheOriginalAxisValue()
    {
        // Trace run_stop f3600: Up held → raw:aBaseY = 6000.00049 (300 * dt * 20/dt in float).
        var f = InputMapping.ToUE1(new DeviceInput { aForward = 1f }, SimHost.TickSeconds);
        Assert.Equal(6000.00049f, f.aBaseY);
        Assert.Equal(0.0166666675f, SimHost.TickSeconds);
        var b = InputMapping.ToUE1(new DeviceInput { aForward = -1f, Pressed = DeviceButtons.Jump }, SimHost.TickSeconds);
        Assert.True(b.aBaseY < 0f && Math.Abs(b.aBaseY) < 3001f);
        Assert.True(b.ExecJump);
    }

    [SkippableFact]
    public void PlayersJoinLeaveAndActorIdsSurviveSnapshots()
    {
        var host = new SimHost(Tut1.Load());
        Assert.True(host.AddPlayer(0));
        Assert.Equal("harry0", host.PawnOf(0).ObjectName.Text);
        Assert.True(host.AddPlayer(1));
        Assert.False(host.AddPlayer(1));
        var inputs = new[] { new DeviceInput { aForward = 1f }, new DeviceInput { aStrafe = 1f }, default };
        for (int t = 0; t < 30; t++) host.Step(host.Tick, inputs);
        var views = new List<ActorView>();
        host.ReadActors(views);
        var h = views.Single(v => v.PlayerSlot == 0);
        Assert.Equal("harry", h.ClassName, ignoreCase: true);
        Assert.Equal(EPhysics.PHYS_Walking, h.Physics);
        int p1 = views.Single(v => v.PlayerSlot == 1).Id;

        var snap = host.Snapshot();
        var host2 = new SimHost(Tut1.Load());
        host2.Restore(snap);
        var views2 = new List<ActorView>();
        host2.ReadActors(views2);
        Assert.Equal(views.Select(v => v.Id), views2.Select(v => v.Id));
        Assert.Equal(p1, views2.Single(v => v.PlayerSlot == 1).Id);

        host.RemovePlayer(1);
        Assert.False(host.HasPlayer(1));
        Assert.Throws<InvalidOperationException>(() => host.Step(host.Tick + 1, inputs));
    }
}
