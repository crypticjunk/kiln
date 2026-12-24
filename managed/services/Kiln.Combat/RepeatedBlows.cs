// SPDX-License-Identifier: MIT
// EntityHurtEvent.IsRepeat (since 0.2.0-dev.33.31). The game records that an impact hit a target only when it applies the
// hit (docs/re/combat.md "Repeats of a blow"). kiln.combat drops a canceled hit before that, so the impact's program
// offers the same blow again. Kiln remembers the blows that did not land, by impact and target.
namespace Kiln;

public static unsafe partial class Combat
{
    /// <summary>Steps (hit batches) a refused blow is remembered after its last offer: a bound on the memory, far above the
    /// one or two steps between two offers of a blow that lasts.</summary>
    internal const int RepeatMemorySteps = 60;

    // (impact, target) of a blow that did not land -> the batch it was last offered in (tick thread only)
    private static readonly Dictionary<(uint Impact, uint Target), ulong> RefusedBlows = new();

    private static bool WasRefused(uint impact, uint target) =>
        impact != 0 && RefusedBlows.TryGetValue((impact, target), out var at) && HitBatch - at <= RepeatMemorySteps;

    private static void NoteBlow(uint impact, uint target, bool refused)
    {
        if (impact == 0) return;
        if (refused) RefusedBlows[(impact, target)] = HitBatch;
        else RefusedBlows.Remove((impact, target));
    }

    // kiln.combat drops a hit on a god-mode target when it applies it, after the handlers
    private static bool InGodMode(uint entity)
    {
        var t = CombatNative.T;
        return t != null && t->Invulnerable != null && t->Invulnerable(entity) != 0;
    }

    private static void ForgetOldBlows()
    {
        if (RefusedBlows.Count == 0 || HitBatch % RepeatMemorySteps != 0) return;
        foreach (var (blow, at) in RefusedBlows)
            if (HitBatch - at > RepeatMemorySteps)
                RefusedBlows.Remove(blow);  // removing while enumerating a Dictionary is allowed
    }
}
