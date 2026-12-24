// SPDX-License-Identifier: MIT
// Combat.DamageOfKind (since 0.2.0-dev.33.23): Kiln.Combat asks, this runs the hit. Kiln's program
// TypedHits/programs/typed_hit.kimp is put into the world's ImpactRegistry (as Harvest's) and run with Abilities.RunProgram at the
// target, Root = the attacker, its DamageSetup the amount in the kind's place: the game's applyDamage does the rest (resistances,
// armour, guard, the damage number of the kind). A blockable hit (DamageOptions.Blockable, 33.31) runs where the blow comes from
// instead, and the program's own entity strikes. Kiln.Combat TypedHits.cs completes the call's task from the hit's damaged event,
// or from the program's wasBlocked (Blocked here).
namespace Kiln;

internal static class TypedHits
{
    /// <summary>Kiln's typed hit program (TypedHits/programs/typed_hit.kimp; fixed forever).</summary>
    internal static readonly Guid Program = new("6b696c6e-7479-7064-8000-000000000001");

    /// <summary>The program's variables the configs set.</summary>
    internal const string TargetVariable = "Target::value", DamageVariable = "Hit::damageSetup",
        ReactionVariable = "HitReaction::value", PushBackVariable = "Pushback::value";

    /// <summary>The guard's: the three the configs set, and the one Kiln reads.</summary>
    internal const string CategoryVariable = "AttackCategory::value", CanBeBlockedVariable = "CanBeBlocked::value",
        StandInVariable = "StandIn::value", BlockedVariable = "Hit::wasBlocked";

    private static byte[]? _blob;
    private static string? _refused;

    /// <summary>Kiln.Combat's seam: set at Kiln.Abilities' startup.</summary>
    internal static void Install() => Combat.TypedHitRunner = Run;

    /// <summary>The setup of one hit: <paramref name="amount"/> in <paramref name="type"/>'s place, every other kind 0.</summary>
    internal static DamageSetup Setup(DamageType type, int amount)
    {
        var s = new DamageSetup();
        return type switch
        {
            DamageType.Cut => s with { Cut = amount },
            DamageType.Pierce => s with { Pierce = amount },
            DamageType.Blunt => s with { Blunt = amount },
            DamageType.Fire => s with { Fire = amount },
            DamageType.Ice => s with { Ice = amount },
            DamageType.Fog => s with { Fog = amount },
            DamageType.Lightning => s with { Lightning = amount },
            DamageType.Healing => s with { Healing = amount },
            DamageType.Poison => s with { Poison = amount },
            DamageType.Wood => s with { Wood = amount },
            DamageType.Stone => s with { Stone = amount },
            DamageType.Metal => s with { Metal = amount },
            DamageType.Explosion => s with { Explosion = amount },
            _ => throw new ArgumentOutOfRangeException(nameof(type), type, "not one of the game's damage kinds"),
        };
    }

    /// <summary>The configs of one hit.</summary>
    internal static ImpactConfigs Configs(TypedHitRequest r) => new()
    {
        [TargetVariable] = r.Target,
        [DamageVariable] = Setup(r.Type, r.Amount),
        [ReactionVariable] = (int)r.Reaction,
        [PushBackVariable] = (int)r.PushBack,
        [CategoryVariable] = (int)(r.Blockable == true ? AttackCategories.Melee : AttackCategories.Other),
        [CanBeBlockedVariable] = r.Blockable != false,
        [StandInVariable] = r.Blockable == true,
    };

    /// <summary>Runs the program for <paramref name="r"/>: the impact entity, the program's id, and the read of its wasBlocked.
    /// It runs at the target; a blockable hit where the blow comes from (the entity is the striker then). Tick thread.</summary>
    /// <exception cref="InvalidOperationException">No position for the target or the attacker, the registry is still loading, or the
    /// program was refused.</exception>
    internal static (EntityId Impact, uint Program, Func<bool>? Blocked) Run(TypedHitRequest r)
    {
        if (World.Position(r.Target) is not { } target) throw new InvalidOperationException($"Combat.DamageOfKind: {r.Target} has no position");
        var at = At(r, target, World.Position);
        if (EnsureProgram() is { } why) throw new InvalidOperationException($"Combat.DamageOfKind: {why}");
        var task = Abilities.RunProgram(Program, at, new ImpactOptions
        {
            Root = r.Attacker,  // None: no attacker (no hierarchy, no faction); what getRoot answers then is the game's
            Configs = Configs(r),
            Tag = "typed hit",
        });
        if (task.IsFaulted) throw new InvalidOperationException($"Combat.DamageOfKind: the hit was not sent: {task.Exception?.GetBaseException().Message}");
        var (impact, id) = (task.Result, Abilities.Programs.IdOf(Program));
        return (impact, id, () => Blocked(impact, id));
    }

    /// <summary>Where the program's entity is spawned: at the target; for a blockable hit where the blow comes from, since the
    /// game reads the guard's angle from the striker's place (BlockFrom, else the attacker's).</summary>
    internal static WorldPosition At(TypedHitRequest r, WorldPosition target, Func<EntityId, WorldPosition?> positionOf) =>
        r.Blockable != true ? target
        : r.From ?? positionOf(r.Attacker)
          ?? throw new InvalidOperationException($"Combat.DamageOfKind: the attacker {r.Attacker} has no position: name the place the blow comes from in BlockFrom");

    /// <summary>The game's wasBlocked of the hit that <paramref name="impact"/> dealt: false until its program ran, and once the
    /// entity is gone.</summary>
    private static unsafe bool Blocked(EntityId impact, uint program)
    {
        if (Abilities.ImpactOf(impact) is not { } i || i.Program != Program || i.ImpactId == 0) return false;
        var t = AbilitiesNative.T;
        if (t == null || Abilities.FindVar(Abilities.Programs.Variables(program), BlockedVariable) is not { } v) return false;
        byte blocked = 0;
        uint len;
        return t->InstanceRead(i.ImpactId, (uint)v.Index, &blocked, 1, &len) == AbilitiesNative.Ok && blocked != 0;
    }

    /// <summary>Kiln's typed hit program, from TypedHits/programs/typed_hit.kimp (assembled with tools/impact).</summary>
    internal static byte[] Blob
    {
        get
        {
            if (_blob is { } b) return b;
            using var s = typeof(TypedHits).Assembly.GetManifestResourceStream("Kiln.TypedHits.typed_hit.bin")
                          ?? throw new InvalidOperationException("Kiln.Abilities has no typed_hit.bin");
            using var m = new MemoryStream();
            s.CopyTo(m);
            return _blob = m.ToArray();
        }
    }

    /// <summary>The program is in this world's ImpactRegistry with the variables the configs set: null, else why not.</summary>
    internal static string? EnsureProgram()
    {
        if (_refused is { } refused) return $"Kiln's typed hit program was refused: {refused}";
        var id = Abilities.Programs.IdOf(Program);
        try
        {
            Abilities.EnsureProgram(() => Abilities.Programs.Info(id) is not null, static () =>
            {
                Abilities.Programs.RegisterCore(Blob, out var waiting);
                return waiting;
            }, "Combat.DamageOfKind");
        }
        catch (ArgumentException e)
        {
            _refused = e.Message;
            return $"Kiln's typed hit program was refused: {e.Message}";
        }
        catch (Exception e) when (e is NotSupportedException)
        {
            return e.Message;
        }
        var vars = Abilities.Programs.Variables(id);
        return Abilities.FindVar(vars, TargetVariable) is { Size: 4 } && Abilities.FindVar(vars, DamageVariable) is { Size: 52 }
               && Abilities.FindVar(vars, StandInVariable) is { Size: 1 } && Abilities.FindVar(vars, BlockedVariable) is { Size: 1 }
            ? null
            : "Kiln's typed hit program in this world's registry is not the one Kiln ships (its variables differ)";
    }
}
