using DesignOps.Windows.Services;

namespace DesignOps.Core.Tests;

public sealed class PushToTalkTests
{
    [Fact]
    public void DisabledDoesNotSuppressOrRequest()
    {
        var state = new PushToTalkKeyState();
        Assert.Equal(default, state.Process(0x14, true));
        Assert.Equal(default, state.Process(0x14, false));
    }

    [Fact]
    public void CapsHoldHasOneStartAndOneStopWithSuppressedRepeat()
    {
        var state = Enabled();
        Assert.Equal(new(true, true), state.Process(0x14, true));
        Assert.Equal(new(true), state.Process(0x14, true));
        Assert.Equal(new(true, false), state.Process(0x14, false));
    }

    [Theory]
    [InlineData(0xA2, 0x5B)]
    [InlineData(0x5B, 0xA2)]
    [InlineData(0xA3, 0x5C)]
    [InlineData(0x5C, 0xA3)]
    public void EitherWinControlOrderPassesModifiersAndStopsOnEitherRelease(uint first, uint second)
    {
        var state = Enabled();
        Assert.Equal(default, state.Process(first, true));
        Assert.Equal(new(false, true), state.Process(second, true));
        Assert.Equal(new(false, false), state.Process(first, false));
        Assert.Equal(default, state.Process(second, false));
    }

    [Fact]
    public void ControlCapsDesignModePassesThrough()
    {
        var state = Enabled();
        state.Process(0xA2, true);
        Assert.Equal(default, state.Process(0x14, true));
        Assert.Equal(default, state.Process(0x14, false));
    }

    [Fact]
    public void TwoCombosRemainOneRecordingUntilBothReleased()
    {
        var state = Enabled();
        Assert.True(state.Process(0x14, true).Requested);
        state.Process(0xA2, true);
        Assert.Null(state.Process(0x5B, true).Requested);
        Assert.Null(state.Process(0x14, false).Requested);
        Assert.False(state.Process(0x5B, false).Requested);
    }

    [Fact]
    public void DisableReleasesRecordingButConsumesMatchingCapsUp()
    {
        var state = Enabled();
        state.Process(0x14, true);
        Assert.False(state.SetEnabled(false));
        Assert.Equal(new(true), state.Process(0x14, false));
        Assert.Equal(default, state.Process(0x14, true));
    }

    [Fact]
    public void InjectedAndOrdinaryKeysAreIgnored()
    {
        var state = Enabled();
        Assert.Equal(default, state.Process(0x14, true, injected: true));
        Assert.Equal(default, state.Process(0x41, true));
        Assert.Equal(default, state.Process(0x41, false));
    }

    [Fact]
    public void EnablingDoesNotStartAlreadyHeldKeys()
    {
        var state = new PushToTalkKeyState();
        state.SeedHeld(0x14);
        Assert.Null(state.SetEnabled(true));
        Assert.Equal(default, state.Process(0x14, true));
        Assert.Equal(default, state.Process(0x14, false));
        Assert.True(state.Process(0x14, true).Requested);
    }

    [Fact]
    public void AltCapsIsNotClaimed()
    {
        var state = Enabled();
        state.Process(0xA4, true);
        Assert.Equal(default, state.Process(0x14, true));
    }

    [Fact]
    public void DisableThenEnableRequiresHeldKeysToBeReleased()
    {
        var state = Enabled();
        state.Process(0x14, true);
        state.SetEnabled(false);
        state.SetEnabled(true);
        Assert.Null(state.Process(0xA2, true).Requested);
        Assert.Null(state.Process(0x14, false).Requested);
        Assert.Null(state.Process(0xA2, false).Requested);
        Assert.True(state.Process(0x14, true).Requested);
    }

    private static PushToTalkKeyState Enabled() { var state = new PushToTalkKeyState(); state.SetEnabled(true); return state; }
}
