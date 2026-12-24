// SPDX-License-Identifier: MIT
using Xunit;
namespace Kiln;

public sealed class StorageOfferWindowTests
{
    private static readonly TimeSpan Joined = TimeSpan.FromHours(1);

    [Fact]
    public void Offer_before_deadline_decides_once_and_hosted_uses_it_immediately()
    {
        var window = new StorageOfferWindow(Joined);
        Assert.False(window.Poll(Joined + TimeSpan.FromSeconds(1), false));
        Assert.True(window.Offer());
        Assert.True(window.Decided);
        Assert.False(window.Offer());
        Assert.False(window.Poll(Joined + TimeSpan.FromMinutes(1), false));
    }

    [Fact]
    public void Timeout_decides_server_only_and_late_offer_cannot_swap_live_storage()
    {
        var window = new StorageOfferWindow(Joined);
        for (var second = 1; second <= 14; second++) Assert.False(window.Poll(Joined + TimeSpan.FromSeconds(second), false));
        Assert.False(window.Poll(Joined + TimeSpan.FromSeconds(14.9), false));
        Assert.True(window.Poll(Joined + TimeSpan.FromSeconds(15), false));
        Assert.True(window.TimedOut);
        Assert.False(window.Offer());
    }

    // A server that stood still for a minute has not read the offer yet: that check counts two seconds, not sixty.
    [Fact]
    public void A_frozen_server_does_not_eat_the_window()
    {
        var window = new StorageOfferWindow(Joined);
        var thawed = Joined + TimeSpan.FromSeconds(60);
        Assert.False(window.Poll(thawed, false));
        for (var second = 1; second <= 12; second++) Assert.False(window.Poll(thawed + TimeSpan.FromSeconds(second), false));
        Assert.True(window.Poll(thawed + TimeSpan.FromSeconds(13), false));
        Assert.True(window.TimedOut);
    }

    // kiln#436: the window was a count of steps at 25 a second, so a server that steps 60 times closed it after 6.25 s.
    [Theory]
    [InlineData(25)]
    [InlineData(60)]
    public void The_window_is_fifteen_seconds_however_often_the_server_steps(int stepsPerSecond)
    {
        var window = new StorageOfferWindow(Joined);
        var open = TimeSpan.Zero;
        var now = TimeSpan.Zero;
        for (var step = 1; !window.Decided && step <= 20 * stepsPerSecond; step++)
        {
            open = now;
            now = TimeSpan.FromSeconds((double)step / stepsPerSecond);
            window.Poll(Joined + now, false);
        }
        Assert.True(open >= TimeSpan.FromSeconds(14.9), $"error the window was already closed at {open}");
        Assert.Equal(TimeSpan.FromSeconds(15), now);
        Assert.True(window.TimedOut);
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(60L * 24 * 60 * 60 * 1000)] // past what a 32-bit millisecond counter holds
    public void The_clock_may_start_anywhere(long startMilliseconds)
    {
        var joined = TimeSpan.FromMilliseconds(startMilliseconds);
        var window = new StorageOfferWindow(joined);
        for (var second = 0; second <= 14; second++) Assert.False(window.Poll(joined + TimeSpan.FromSeconds(second), false));
        Assert.True(window.Poll(joined + TimeSpan.FromSeconds(15), false));
    }

    [Fact]
    public void Vanilla_decides_without_waiting()
    {
        var window = new StorageOfferWindow(Joined);
        Assert.True(window.Poll(Joined, true));
        Assert.False(window.TimedOut);
    }
}
