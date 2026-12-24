// SPDX-License-Identifier: MIT
// Markers.Compass (since 1.0, kiln#427): compass strip scale and strip-wide limit across all mods' compass markers,
// newest-wins holds, holder readback, HiddenCount, mod retirement, late calls, and older kiln.markers refusal.
using Kiln;
using Kiln.TestKit;
using Xunit;

namespace MarkersTests;

public sealed class CompassTests : MarkersFixture
{
    public CompassTests()
    {
        FakeMarkers.EnableCompass();
        MarkersNative.Forget();
    }

    [Fact]
    public void Scale_sets_reads_back_and_newest_wins_across_mods()
    {
        var a = Mod("alpha.mod", 71);
        var b = Mod("beta.mod", 72);
        Assert.True(Markers.Compass.Available);
        Assert.Equal("", Markers.Compass.UnavailableReason);
        Assert.Equal(1.0, Markers.Compass.Scale);
        Assert.Null(Markers.Compass.ScaleHolder);

        var ha1 = As(a, () => Markers.Compass.SetScale(1.4));
        Assert.Equal(1.4, Markers.Compass.Scale);
        Assert.Equal("alpha.mod", Markers.Compass.ScaleHolder);

        var hb = As(b, () => Markers.Compass.SetScale(0.75));
        Assert.Equal(0.75, Markers.Compass.Scale);
        Assert.Equal("beta.mod", Markers.Compass.ScaleHolder);

        // Replacing alpha's hold makes alpha newest again; disposing the old handle ha1 must NOT drop ha2
        var ha2 = As(a, () => Markers.Compass.SetScale(1.6));
        Assert.Equal(1.6, Markers.Compass.Scale);
        Assert.Equal("alpha.mod", Markers.Compass.ScaleHolder);
        ha1.Dispose();
        Assert.Equal(1.6, Markers.Compass.Scale);
        Assert.Equal("alpha.mod", Markers.Compass.ScaleHolder);

        // Disposing alpha's active hold restores beta's hold
        ha2.Dispose();
        Assert.Equal(0.75, Markers.Compass.Scale);
        Assert.Equal("beta.mod", Markers.Compass.ScaleHolder);

        // Disposing beta's hold returns to defaults
        hb.Dispose();
        Assert.Equal(1.0, Markers.Compass.Scale);
        Assert.Null(Markers.Compass.ScaleHolder);
    }

    [Fact]
    public void Limit_sets_reads_back_with_holder_and_hidden_count()
    {
        var a = Mod("alpha.mod", 81);
        var b = Mod("beta.mod", 82);
        Assert.Null(Markers.Compass.Limit);
        Assert.Null(Markers.Compass.LimitHolder);
        Assert.Equal(0, Markers.Compass.HiddenCount);

        var limA = new CompassStripLimit(MaxCount: 6, MaxDistance: 250f, KeepPriorityAtLeast: 2);
        using var ha = As(a, () => Markers.Compass.SetLimit(limA));
        FakeMarkers.CompassHiddenCount = 4;
        Assert.Equal(limA, Markers.Compass.Limit);
        Assert.Equal("alpha.mod", Markers.Compass.LimitHolder);
        Assert.Equal(4, Markers.Compass.HiddenCount);

        var limB = new CompassStripLimit(MaxCount: 3, MaxDistance: null, KeepPriorityAtLeast: null);
        var hb = As(b, () => Markers.Compass.SetLimit(limB));
        FakeMarkers.CompassHiddenCount = 7;
        Assert.Equal(limB, Markers.Compass.Limit);
        Assert.Equal("beta.mod", Markers.Compass.LimitHolder);
        Assert.Equal(7, Markers.Compass.HiddenCount);

        hb.Dispose();
        Assert.Equal(limA, Markers.Compass.Limit);
        Assert.Equal("alpha.mod", Markers.Compass.LimitHolder);
        ha.Dispose();
        Assert.Null(Markers.Compass.Limit);
        Assert.Null(Markers.Compass.LimitHolder);
        Assert.Equal(0, Markers.Compass.HiddenCount);
    }

    [Fact]
    public void Bad_arguments_are_refused()
    {
        var mod = Mod("bad.mod", 85);
        foreach (var bad in new[] { 0.0, -1.0, double.NaN, double.PositiveInfinity, 1e40 })
            Assert.Throws<ArgumentException>(() => As(mod, () => Markers.Compass.SetScale(bad)));
        Assert.Throws<ArgumentNullException>(() => As(mod, () => Markers.Compass.SetLimit(null!)));
        Assert.Throws<ArgumentException>(() => As(mod, () => Markers.Compass.SetLimit(new CompassStripLimit(MaxCount: -1))));
        Assert.Throws<ArgumentException>(() => As(mod, () => Markers.Compass.SetLimit(new CompassStripLimit(MaxDistance: 0f))));
        Assert.Throws<ArgumentException>(() => As(mod, () => Markers.Compass.SetLimit(new CompassStripLimit(MaxDistance: -5f))));
        Assert.Throws<ArgumentException>(() => As(mod, () => Markers.Compass.SetLimit(new CompassStripLimit(MaxDistance: float.NaN))));
        Assert.Throws<ArgumentException>(() => As(mod, () => Markers.Compass.SetLimit(new CompassStripLimit(KeepPriorityAtLeast: 40000))));
        Assert.Throws<ArgumentException>(() => As(mod, () => Markers.Compass.SetLimit(new CompassStripLimit(KeepPriorityAtLeast: -40000))));
    }

    [Fact]
    public void Older_table_or_unavailable_capability_reads_defaults_and_throws_on_set()
    {
        FakeMarkers.Install();
        FakeMarkers.EnableCompass(announce: false);  // header.size stays 184
        MarkersNative.Forget();
        var mod = Mod("old.mod", 86);
        Assert.False(Markers.Compass.Available);
        Assert.Contains("older than 1.0", Markers.Compass.UnavailableReason);
        Assert.Equal(1.0, Markers.Compass.Scale);
        Assert.Null(Markers.Compass.ScaleHolder);
        Assert.Null(Markers.Compass.Limit);
        Assert.Null(Markers.Compass.LimitHolder);
        Assert.Equal(0, Markers.Compass.HiddenCount);
        Assert.Throws<KilnUnavailableException>(() => As(mod, () => Markers.Compass.SetScale(1.2)));
        Assert.Throws<KilnUnavailableException>(() => As(mod, () => Markers.Compass.SetLimit(new CompassStripLimit(MaxCount: 5))));

        FakeMarkers.EnableCompass(announce: true);
        MarkersNative.Forget();
        Capabilities.Report("markers.compass", CapabilityState.Unavailable, CapabilityReason.WrongSide, "client only");
        Assert.False(Markers.Compass.Available);
        Assert.Contains("client only", Markers.Compass.UnavailableReason);
        Assert.Throws<KilnUnavailableException>(() => As(mod, () => Markers.Compass.SetScale(1.2)));
    }

    [Fact]
    public void Late_calls_change_nothing_and_retiring_clears_tracked_handles()
    {
        var mod = Mod("late.compass", 88);
        using var _ = As(mod, () => Markers.Compass.SetScale(1.5));
        using var __ = As(mod, () => Markers.Compass.SetLimit(new CompassStripLimit(MaxCount: 4)));
        // Native retirement drops the holds; simulate native drop + ModContext.Retire()
        FakeMarkers.CompassScales.RemoveAll(x => x.Owner == 88);
        FakeMarkers.CompassLimits.RemoveAll(x => x.Owner == 88);
        FakeMarkers.RevokedOwners.Add(88);
        var beforeCalls = FakeMarkers.Calls.Count;
        LateCalls.LateCall(mod, () =>
        {
            using var h1 = Markers.Compass.SetScale(2.0);
            using var h2 = Markers.Compass.SetLimit(new CompassStripLimit(MaxCount: 1));
        }, () => $"calls={FakeMarkers.Calls.Count}",
            LateCallShapes.OnTick | LateCallShapes.DeadOnWorker,
            e => e is KilnUnavailableException && e.Message.Contains("is unloading", StringComparison.Ordinal));
        LateCalls.LateCall(mod, () =>
        {
            using var h1 = Markers.Compass.SetScale(2.0);
            using var h2 = Markers.Compass.SetLimit(new CompassStripLimit(MaxCount: 1));
        }, () => $"calls={FakeMarkers.Calls.Count}",
            LateCallShapes.NullUnderFlow, static _ => false);
        Assert.Equal(beforeCalls, FakeMarkers.Calls.Count);
        Assert.Equal(1.0, Markers.Compass.Scale);
        Assert.Null(Markers.Compass.Limit);
    }

    [Fact]
    public void Non_mod_owner_reports_kiln_as_holder()
    {
        using var hs = As(null, () => Markers.Compass.SetScale(1.3));
        using var hl = As(null, () => Markers.Compass.SetLimit(new CompassStripLimit(MaxCount: 8)));
        Assert.Equal("kiln", Markers.Compass.ScaleHolder);
        Assert.Equal("kiln", Markers.Compass.LimitHolder);
    }
}
