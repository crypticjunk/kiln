// SPDX-License-Identifier: MIT
using Kiln.Host;
using Xunit;

namespace Kiln.Host.Tests;

public sealed class KnownModsTests
{
    private sealed class FakeHost : IHostServices
    {
        private ulong _next = 1;
        public ulong OwnerCreate(string id) => _next++;
        public void OwnerRevoke(ulong owner) { }
        public void Log(LogLevel level, string text) { }
    }

    [Fact]
    public void ParseJson_reads_all_fields_and_falls_back_display_name()
    {
        const string json = """
            [
              {"id":"skilltree-expanded","loader":"shroudforge","name":"SkillTree Expanded","version":"2.1.0","installed":true,"enabled":true,"aliases":["SkillTreeExpanded"]},
              {"id":"eml-tweaks","loader":"eml","name":"","version":"","installed":true,"enabled":false}
            ]
            """;
        var mods = ModLoaderNames.ParseJson(json);
        Assert.Equal(2, mods.Count);
        Assert.Equal("skilltree-expanded", mods[0].Id);
        Assert.Equal(ModLoader.ShroudForge, mods[0].Loader);
        Assert.Equal("shroudforge", mods[0].LoaderName);
        Assert.Equal("SkillTree Expanded", mods[0].DisplayName);
        Assert.Equal("2.1.0", mods[0].Version);
        Assert.True(mods[0].IsInstalled);
        Assert.True(mods[0].IsEnabled);
        Assert.Contains("SkillTreeExpanded", mods[0].Aliases);

        Assert.Equal("eml-tweaks", mods[1].DisplayName);  // never null or empty
        Assert.Equal(ModLoader.Eml, mods[1].Loader);
        Assert.True(mods[1].IsInstalled);
        Assert.False(mods[1].IsEnabled);
    }

    [Fact]
    public void Mods_queries_cross_loader_entries_with_prefix_and_aliases()
    {
        var prev = ModsBackend.Current;
        var tmp = Path.Combine(Path.GetTempPath(), "kiln-known-mods-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);
        try
        {
            var profile = new HostProfile
            {
                KnownMods =
                [
                    new KnownModInfo
                    {
                        Id = "skilltree-expanded",
                        Loader = ModLoader.ShroudForge,
                        LoaderName = "shroudforge",
                        DisplayName = "SkillTree Expanded",
                        Version = "2.1.0",
                        IsInstalled = true,
                        IsEnabled = true,
                        Aliases = ["SkillTreeExpanded"],
                    },
                    new KnownModInfo
                    {
                        Id = "skilltree-expanded",
                        Loader = ModLoader.Eml,
                        LoaderName = "eml",
                        DisplayName = "Old EML Copy",
                        Version = "1.0.0",
                        IsInstalled = true,
                        IsEnabled = false,
                    },
                    new KnownModInfo
                    {
                        Id = "disabled-sf",
                        Loader = ModLoader.ShroudForge,
                        LoaderName = "shroudforge",
                        DisplayName = "Disabled SF",
                        Version = "0.8.0",
                        IsInstalled = true,
                        IsEnabled = false,
                    },
                ],
            };
            using var mgr = new ModManager(new FakeHost(), Path.Combine(tmp, "mods"), Path.Combine(tmp, "data"),
                new ModManagerOptions { Profile = profile });
            ModsBackend.Current = mgr;

            Assert.Equal(3, Mods.Known.Count);
            Assert.True(Mods.IsInstalled("skilltree-expanded"));
            Assert.True(Mods.IsEnabled("skilltree-expanded"));
            Assert.Equal("2.1.0", Mods.VersionOf("skilltree-expanded"));  // prefers enabled entry

            Assert.True(Mods.IsEnabled("SkillTreeExpanded", ModLoader.ShroudForge));  // alias
            Assert.True(Mods.IsEnabled("shroudforge:skilltree-expanded"));  // prefix syntax
            Assert.True(Mods.IsInstalled("eml:skilltree-expanded"));
            Assert.False(Mods.IsEnabled("eml:skilltree-expanded"));
            Assert.Equal("1.0.0", Mods.VersionOf("skilltree-expanded", ModLoader.Eml));

            Assert.True(Mods.IsInstalled("disabled-sf", ModLoader.ShroudForge));
            Assert.False(Mods.IsEnabled("disabled-sf", ModLoader.ShroudForge));
            Assert.False(Mods.IsInstalled("missing-mod"));
            Assert.Null(Mods.VersionOf("missing-mod"));
        }
        finally
        {
            ModsBackend.Current = prev;
            try { Directory.Delete(tmp, true); } catch { }
        }
    }
}
