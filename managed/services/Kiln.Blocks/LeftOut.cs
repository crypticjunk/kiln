// SPDX-License-Identifier: MIT
// One bad block doesn't take the mod with it (0.2.0-dev.33.31). A block that is broken is left out with what really needs
// it: a data block says so in kiln.log, and code that names such a block gets a handle that says it was left out instead
// of an exception out of OnLoad. "Left out because broken" is a list of its own (ModBlocks.Broken), so that a block left
// out on purpose can be another list beside it.

namespace Kiln;

/// <summary>A block Kiln left out because it is broken.</summary>
/// <param name="Label">"effect frost", "creature fox": how the log names it.</param>
/// <param name="Why">What is wrong, in the words of its <see cref="BlockError"/>.</param>
/// <param name="Needs">The block this one was left out for: a name of the same mod, "mod:name" of another; null: it is
/// broken itself.</param>
internal sealed record BrokenBlock(string Label, string Why, string? Needs);

internal static class LeftOutBlocks
{
    /// <summary>The kinds whose handle is a plain <see cref="BlockHandle{T}"/>: one can stand for a block that isn't
    /// there. A kind with a handle type of its own is listed in <see cref="StandIn{T}"/> or not at all.</summary>
    private static readonly HashSet<Type> Plain =
    [
        typeof(AbilityBlock), typeof(AIBlock), typeof(AnimationBlock), typeof(ArmorBlock), typeof(AttackBlock), typeof(BeardBlock),
        typeof(BedBlock), typeof(BehaviourBlock), typeof(BodyBlock), typeof(BodyPartBlock), typeof(CharacterColorBlock),
        typeof(CharacterPresetBlock), typeof(ContainerBlock), typeof(CosmeticBlock), typeof(DoorBlock), typeof(EffectBlock),
        typeof(HairBlock), typeof(HudLineBlock), typeof(ItemBlock), typeof(KeyBindingBlock), typeof(NpcMotionsBlock),
        typeof(PerkBlock), typeof(PetBlock), typeof(PropBlock), typeof(RarityRollBlock), typeof(RarityUpgradeBlock),
        typeof(RecipeBlock), typeof(RoutineBlock), typeof(RuleBlock), typeof(ScreenEffectBlock), typeof(SeatBlock),
        typeof(SoundBlock), typeof(StatusBlock), typeof(StrengthBlock), typeof(SurfaceBlock), typeof(TalentBlock),
        typeof(TalentTreeBlock), typeof(TamingBlock), typeof(TerrainBrushBlock), typeof(TriggerBlock), typeof(WandBlock),
        typeof(WeaponBlock), typeof(WindowBlock),
    ];

    /// <summary>The handle code gets for a block that was left out, of the type <see cref="Blocks.Define{T}"/> promises
    /// for its kind. It names nothing in the game. Null: a kind whose handle can't stand for a block that isn't there,
    /// and its Define throws.</summary>
    internal static BlockHandle<T>? StandIn<T>(string mod, string name, T block, string why) where T : class, IBlock
    {
        var game = $"{mod}.{name}";
        BlockHandle? handle = (IBlock)block switch
        {
            SpellBlock s => new SpellHandle(mod, name, Guid.Empty, game, s, null) { LeftOut = why },
            CreatureBlock c => new CreatureHandle(mod, name, Guid.Empty, game, c,
                new NpcCreature { Mod = mod, Name = name, Variant = $"{mod}:{name}", Template = "", Owner = default }) { LeftOut = why },
            NpcBlock n => new NpcHandle(mod, name, Guid.Empty, game, n,
                System.Collections.Frozen.FrozenDictionary<string, BodyAttachmentPoint>.Empty, null) { LeftOut = why },
            VfxBlock v => new VfxBlockHandle(mod, name, Guid.Empty, v, VfxBlockStatus.NotHere) { LeftOut = why },
            MaterialBlock m => new MaterialBlockHandle(mod, name, Guid.Empty, m, VfxBlockStatus.NotHere) { LeftOut = why },
            _ => Plain.Contains(block.GetType()) ? new BlockHandle<T>(mod, name, Guid.Empty, game, block) { LeftOut = why } : null,
        };
        return handle as BlockHandle<T>;
    }

    /// <summary>The broken block at the end of <paramref name="name"/>'s chain of what it needs (itself when it is one).</summary>
    internal static string RootOf(ModBlocks mod, string name)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        while (mod.Broken.TryGetValue(name, out var b) && b.Needs is { } needs && mod.Broken.ContainsKey(needs) && seen.Add(name)) name = needs;
        return name;
    }

    /// <summary>After a data pass: one line for each block that is broken itself, with everything that went with it (what
    /// code defined before the pass too).</summary>
    /// <param name="failed">The pass's blocks that did not compile, in file order, each with its error line.</param>
    internal static void Say(ModBlocks mod, List<(string Name, string Message)> failed)
    {
        var here = failed.Select(f => f.Name).ToHashSet(StringComparer.Ordinal);
        foreach (var (name, message) in failed)
        {
            var root = RootOf(mod, name);
            if (root != name && here.Contains(root)) continue;  // said with the block it needs
            var with = mod.Broken.Where(x => x.Key != name && RootOf(mod, x.Key) == name).Select(x => x.Value.Label).Order(StringComparer.Ordinal).ToList();
            BlocksBridge.Log(LogLevel.Error, $"blocks: {mod.Id}: {message}" + (with.Count > 0 ? $"; left out with it: {string.Join(", ", with)}" : ""));
        }
    }
}
