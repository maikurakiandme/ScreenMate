using ScreenMate.Core.Takeover;

namespace ScreenMate.Core.Tests;

public class TakeoverStateMachineTests
{
    [Fact]
    public void UserToggle_FromNormal_EntersTakeover()
    {
        var sm = new TakeoverStateMachine();

        var moved = sm.TryFire(TakeoverEvent.UserToggle);

        Assert.True(moved);
        Assert.Equal(TakeoverState.TakeoverActive, sm.State);
    }

    [Fact]
    public void UserToggle_FromTakeover_ReturnsToNormal()
    {
        var sm = new TakeoverStateMachine();
        sm.TryFire(TakeoverEvent.UserToggle);

        var moved = sm.TryFire(TakeoverEvent.UserToggle);

        Assert.True(moved);
        Assert.Equal(TakeoverState.Normal, sm.State);
    }

    [Fact]
    public void DisplayLost_FromTakeover_EntersDegraded()
    {
        var sm = new TakeoverStateMachine();
        sm.TryFire(TakeoverEvent.UserToggle);

        var moved = sm.TryFire(TakeoverEvent.DisplayLost);

        Assert.True(moved);
        Assert.Equal(TakeoverState.TakeoverDegraded, sm.State);
    }

    [Fact]
    public void DisplayRestored_FromDegraded_ReactivatesTakeover()
    {
        var sm = new TakeoverStateMachine();
        sm.TryFire(TakeoverEvent.UserToggle);
        sm.TryFire(TakeoverEvent.DisplayLost);

        var moved = sm.TryFire(TakeoverEvent.DisplayRestored);

        Assert.True(moved);
        Assert.Equal(TakeoverState.TakeoverActive, sm.State);
    }

    [Fact]
    public void RecoveryFailed_FromDegraded_ReturnsToNormal()
    {
        var sm = new TakeoverStateMachine();
        sm.TryFire(TakeoverEvent.UserToggle);
        sm.TryFire(TakeoverEvent.DisplayLost);

        var moved = sm.TryFire(TakeoverEvent.RecoveryFailed);

        Assert.True(moved);
        Assert.Equal(TakeoverState.Normal, sm.State);
    }

    [Theory]
    [InlineData(TakeoverEvent.EmergencyReset)]
    public void EmergencyReset_FromAnyActiveState_ReturnsToNormal(TakeoverEvent _)
    {
        foreach (var setup in new Action<TakeoverStateMachine>[]
        {
            sm => sm.TryFire(TakeoverEvent.UserToggle),
            sm =>
            {
                sm.TryFire(TakeoverEvent.UserToggle);
                sm.TryFire(TakeoverEvent.DisplayLost);
            },
        })
        {
            var sm = new TakeoverStateMachine();
            setup(sm);

            var moved = sm.TryFire(TakeoverEvent.EmergencyReset);

            Assert.True(moved);
            Assert.Equal(TakeoverState.Normal, sm.State);
        }
    }

    [Fact]
    public void EmergencyReset_WhenAlreadyNormal_IsIgnored()
    {
        var sm = new TakeoverStateMachine();

        var moved = sm.TryFire(TakeoverEvent.EmergencyReset);

        Assert.False(moved);
        Assert.Equal(TakeoverState.Normal, sm.State);
    }

    [Fact]
    public void InvalidTransitions_AreIgnored()
    {
        var sm = new TakeoverStateMachine();

        Assert.False(sm.TryFire(TakeoverEvent.DisplayLost));
        Assert.False(sm.TryFire(TakeoverEvent.DisplayRestored));
        Assert.Equal(TakeoverState.Normal, sm.State);
    }
}
