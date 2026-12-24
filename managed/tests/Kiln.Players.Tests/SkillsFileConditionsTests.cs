// SPDX-License-Identifier: MIT
using System.Text.Json.Nodes;
using Xunit;

namespace Kiln.PlayerTests;

public sealed class SkillsFileConditionsTests
{
    private static readonly KnownModInfo[] SampleMods =
    [
        new()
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
        new()
        {
            Id = "disabled-sf",
            Loader = ModLoader.ShroudForge,
            LoaderName = "shroudforge",
            DisplayName = "Disabled SF",
            Version = "1.0.0",
            IsInstalled = true,
            IsEnabled = false,
        },
        new()
        {
            Id = "companion",
            Loader = ModLoader.Kiln,
            LoaderName = "kiln",
            DisplayName = "Companion",
            Version = "1.4.2",
            IsInstalled = true,
            IsEnabled = true,
        },
    ];

    [Fact]
    public void Evaluates_when_unless_shorthands_versions_and_side()
    {
        var r1 = SkillsFileConditions.Evaluate(
            JsonNode.Parse("""{"when":{"shroudforgeMod":"skilltree-expanded","version":"^2.0.0"}}""")!.AsObject(),
            SampleMods, ModSide.Server);
        Assert.True(r1.Valid && r1.Matched && r1.HadConditions);

        var r2 = SkillsFileConditions.Evaluate(
            JsonNode.Parse("""{"when":{"mod":"shroudforge:skilltree-expanded","version":">=3.0"}}""")!.AsObject(),
            SampleMods, ModSide.Server);
        Assert.True(r2.Valid && !r2.Matched);

        var r3 = SkillsFileConditions.Evaluate(
            JsonNode.Parse("""{"when":{"shroudforgeMod":"disabled-sf"}}""")!.AsObject(),
            SampleMods, ModSide.Server);
        Assert.True(r3.Valid && !r3.Matched);

        var r4 = SkillsFileConditions.Evaluate(
            JsonNode.Parse("""{"when":{"shroudforgeMod":"disabled-sf","installed":true}}""")!.AsObject(),
            SampleMods, ModSide.Server);
        Assert.True(r4.Valid && r4.Matched);

        var r5 = SkillsFileConditions.Evaluate(
            JsonNode.Parse("""{"unless":{"shroudforgeMod":"skilltree-expanded"}}""")!.AsObject(),
            SampleMods, ModSide.Server);
        Assert.True(r5.Valid && !r5.Matched);

        var r6 = SkillsFileConditions.Evaluate(
            JsonNode.Parse("""{"when":[{"mod":"companion"},{"side":"client"}]}""")!.AsObject(),
            SampleMods, ModSide.Client);
        Assert.True(r6.Valid && r6.Matched);

        var r7 = SkillsFileConditions.Evaluate(
            JsonNode.Parse("""{"when":{"unknownKey":true}}""")!.AsObject(),
            SampleMods, ModSide.Server);
        Assert.False(r7.Valid);
        Assert.False(r7.Matched);
    }
}
