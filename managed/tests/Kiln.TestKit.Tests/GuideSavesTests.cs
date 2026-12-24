// SPDX-License-Identifier: MIT
// What a player found in a mod's journal guides is in the world's saved data: it outlives a run without the mod, and a
// renamed page does not inherit it. The game's journal and knowledge are not faked, so this is Kiln's record alone.
using TkProgress;
using Xunit;

namespace Kiln.TestKit.Tests;

public sealed class GuideSavesTests
{
    private const ulong AdaSteam = 76561198000000902;

    private static string Said(CommandResult r) => string.Join("\n", r.Error is null ? r.Output : r.Output.Append(r.Error));

    [Fact]
    public void WhatAPlayerFoundOutlivesARunWithoutTheModAndARenamedPageGetsNothing()
    {
        var folder = Path.Combine(Path.GetTempPath(), $"kiln-testkit-guides-{Guid.NewGuid():N}");
        try
        {
            Guid world;
            using (var kiln = new KilnHarness(new KilnHarnessOptions { ServerDirectory = folder }))
            {
                kiln.Load<TkProgressMod>();
                world = kiln.World.Id;
                var ada = kiln.Players.Join("Ada", AdaSteam);
                kiln.Step(2);
                Assert.Equal("defined", Said(kiln.RunCommand(ada, "tkg-define two")));
                Assert.Equal("guide False; one False, two False", Said(kiln.RunCommand(ada, "tkg-state")));
                Assert.Equal("unlock: True", Said(kiln.RunCommand(ada, "tkg-unlock")));
                Assert.Equal("unlock: True", Said(kiln.RunCommand(ada, "tkg-unlock-page two")));
                kiln.World.Save();
            }
            // the mod is gone: the world loads, a player joins and it saves, without a complaint
            using (var kiln = new KilnHarness(new KilnHarnessOptions { ServerDirectory = folder, WorldId = world }))
            {
                kiln.Players.Join("Ada", AdaSteam);
                kiln.Step(30);
                kiln.World.Save();
                Assert.DoesNotContain(kiln.Logs, l => l.Level == LogLevel.Error);
            }
            using (var kiln = new KilnHarness(new KilnHarnessOptions { ServerDirectory = folder, WorldId = world }))
            {
                kiln.Load<TkProgressMod>();
                var ada = kiln.Players.Join("Ada", AdaSteam);
                kiln.Step(2);
                kiln.RunCommand(ada, "tkg-define two");
                Assert.Equal("guide True; one True, two True", Said(kiln.RunCommand(ada, "tkg-state")));
                kiln.RunCommand(ada, "tkg-define three");  // the page under a new name
                Assert.Equal("guide True; one True, three False", Said(kiln.RunCommand(ada, "tkg-state")));
                kiln.RunCommand(ada, "tkg-define two");
                Assert.Equal("guide True; one True, two True", Said(kiln.RunCommand(ada, "tkg-state")));
            }
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }
}
