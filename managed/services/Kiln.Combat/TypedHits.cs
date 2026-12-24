// SPDX-License-Identifier: MIT
// Combat.DamageOfKind (since 0.2.0-dev.33.23; sailia's ask for More Spells): a typed hit. Combat.Damage, which has no kind, is
// Kiln's own true damage (kiln.combat queues the hit itself: no resistances, no damage number of a kind). With a kind the hit is the
// game's own: Kiln.Abilities runs Kiln's small Impact program (Kiln.Abilities TypedHits, programs/typed_hit.kimp) at the target, which
// calls the game's applyDamage from the attacker with the amount in that kind's place of the hit's DamageSetup. So the game does the
// rest as for any hit of that kind: the target's resistances (DamageSusceptibility) and armour, its guard, its damage number of that
// kind, its hit events, kill credit. The program gives no damage scale attribute and no attack factor: the amount is the hit's number
// before the target's defences. docs/re/combat.md "Damage computation" and "Block and parry".
//
// DamageOptions.Blockable (since 0.2.0-dev.33.31): the program's own entity is the striker, spawned where the blow comes from, so the
// game's guard check has that direction. A hit the guard takes changes no health and has no damaged event: the program's
// wasBlocked variable completes it (PollBlocked).
//
// The task: the hit's EntityDamagedEvent, matched by its source (the program's impact entity) or its program id, completes it Applied
// with the health before and after; while a typed hit waits, kiln.combat reports damaged events (Interest). A hit that changed no health
// (the target resisted all of it, god mode, it was gone) has no such event: Dropped after TypedHitSteps steps.
namespace Kiln;

/// <summary>A typed hit for Kiln.Abilities' program (Combat.DamageOfKind).</summary>
internal readonly record struct TypedHitRequest(EntityId Target, EntityId Attacker, DamageType Type, int Amount, HitReaction Reaction, byte PushBack,
    bool? Blockable = null, WorldPosition? From = null);

public static unsafe partial class Combat
{
    private sealed class TypedPending
    {
        public required TaskCompletionSource<HitResult> Source;
        public required ModContext? Mod;
        public required EntityId Target;
        public required int Amount;
        public required int HealthBefore;
        public required ulong Batch;
        public EntityId Impact;
        public uint Program;
        public Func<bool>? Blocked;  // the program's wasBlocked
        public ulong? BlockedAt;     // the batch that first read it true
    }

    private static readonly List<TypedPending> TypedHits = new();
    private static int _typedCount;

    /// <summary>Steps (hit batches) a typed hit waits for its damaged event before it is Dropped: the program lingers a second, and
    /// the game concludes a hit within a step or two of its applyDamage.</summary>
    internal const int TypedHitSteps = 90;

    /// <summary>Batches between the program saying "blocked" and the Blocked answer: a hit held a step for hurt handlers concludes
    /// one batch later, and a damaged event it has then (a guard that broke) is the better answer.</summary>
    internal const int BlockedHitSteps = 3;

    /// <summary>Kiln.Abilities' typed hit (set at its startup): runs Kiln's program for the request, and answers the impact entity
    /// that deals the hit, the program's id, and a read of the game's wasBlocked for this hit (false until the program ran, and
    /// once its entity is gone). Throws when the program cannot run (its message says why). Tests set their own.</summary>
    internal static Func<TypedHitRequest, (EntityId Impact, uint Program, Func<bool>? Blocked)>? TypedHitRunner;

    /// <summary>
    /// Deals <paramref name="amount"/> damage of kind <paramref name="kind"/> to <paramref name="target"/> as the game's own hit from
    /// <paramref name="attacker"/>: the target's resistances to that kind and its armour apply, players see the game's damage
    /// number of that kind, and the game's hit events and kill credit follow as for any hit. <c>Combat.DamageOfKind(wolf, 20,
    /// DamageType.Poison, player)</c>. <see cref="Damage(EntityId, int, EntityId, DamageOptions)"/> is the hit without a kind (Kiln's own
    /// true damage). Since 0.2.0-dev.33.23.
    /// </summary>
    /// <remarks>
    /// <para>The amount is the hit's number before the target's defences: the attacker's damage bonuses do not scale it. A share of
    /// the target's maximum health is <c>amount = (int)(share * health.Max)</c> from <see cref="TryGetHealth"/> (blocks:
    /// <c>"maxHealthShare"</c> in a damage).</para>
    /// <para><b>Guard.</b> With <see cref="DamageOptions.Blockable"/> true the hit is a melee blow that the target's guard can block,
    /// as the game blocks an enemy's blow: from the attacker, or from <see cref="DamageOptions.BlockFrom"/>. Name one of them. Such a
    /// hit cannot crit. <c>false</c>: no guard stops it. Unset: the game still checks the target's guard against the attacker, and a
    /// crit is left to the game, which can give one to an attacker with a critical chance.</para>
    /// <para>Of <paramref name="options"/> only
    /// <see cref="DamageOptions.Reaction"/>, <see cref="DamageOptions.PushBack"/>, <see cref="DamageOptions.Blockable"/> and
    /// <see cref="DamageOptions.BlockFrom"/> apply (and <see cref="DamageOptions.AsGameHit"/>,
    /// which this hit always is: <see cref="EntityHurtEvent"/> handlers get it held, in the next Pre, like the game's hits);
    /// <c>Silent</c>, <c>NoCredit</c>, <c>ForceInterrupt</c>, <c>Source</c> and <c>Aggro</c> are for the hit without a kind and are
    /// refused here. <see cref="DamageType.Wood"/>, <c>Stone</c>, <c>Metal</c> and <c>Explosion</c> are the game's whole-number kinds
    /// for terrain and structures; <see cref="DamageType.Healing"/> is the game's healing part of a hit; what they do to a creature is
    /// the game's.</para>
    /// <para>The task completes Applied once the game reports the target's health change (<see cref="HitResult.HealthBefore"/>,
    /// <see cref="HitResult.HealthAfter"/>, <see cref="HitResult.Flags"/>; <see cref="HitResult.Amount"/> is the amount asked for).
    /// A hit the target's guard took completes Applied and <see cref="HitResult.Blocked"/> with the health unchanged; like the
    /// game's blocked hits it raises no <see cref="EntityHurtEvent"/> or <see cref="EntityDamagedEvent"/>. Dropped when no health
    /// changed otherwise (the target resisted all of it, god mode, it died or left first) or the target has no health. Server, tick
    /// thread; needs Kiln.Abilities' programs (<c>abilities.programs</c>) besides kiln.combat.</para>
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="amount"/> is 0 or less, or <paramref name="kind"/> is no kind.</exception>
    /// <exception cref="ArgumentException"><paramref name="options"/> sets one that does not apply to a typed hit, a
    /// <see cref="DamageOptions.BlockFrom"/> without <see cref="DamageOptions.Blockable"/> true, or a blockable hit with neither an
    /// attacker nor a place.</exception>
    /// <exception cref="InvalidOperationException">Off the tick thread, or the game's program registry is not loaded yet.</exception>
    /// <exception cref="KilnUnavailableException">kiln.combat, or Kiln.Abilities' programs, are not here.</exception>
    [TickThreadOnly]
    [RequiresCapability(CombatCaps.Service)]
    public static Task<HitResult> DamageOfKind(EntityId target, int amount, DamageType kind, EntityId attacker = default, DamageOptions? options = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(amount);
        if (!Enum.IsDefined(kind)) throw new ArgumentOutOfRangeException(nameof(kind), kind, "not one of the game's damage kinds");
        var o = options ?? DamageOptions.Default;
        if (TypedRefusal(o) is { } refused) throw new ArgumentException(refused, nameof(options));
        if (o.BlockFrom is not null && o.Blockable != true)
            throw new ArgumentException("BlockFrom is the place a blockable hit comes from: set Blockable = true with it", nameof(options));
        if (o.Blockable == true && o.BlockFrom is null && attacker.IsNone)
            throw new ArgumentException("a blockable hit comes from somewhere: name an attacker, or the place in BlockFrom", nameof(options));
        CombatNative.Require("Combat.DamageOfKind");
        Services.RequireTickThread("Combat.DamageOfKind");
        EnsureListener();
        if (!TryGetHealth(target, out var h))
            return Task.FromResult(new HitResult(HitState.Dropped, target, amount, -1, -1, false, 0));
        var run = TypedHitRunner ?? throw new KilnUnavailableException("abilities.programs", "Kiln.Abilities is not loaded: a typed hit is its program's");
        var mod = ModContext.CurrentMod;
        var p = new TypedPending
        {
            Source = new TaskCompletionSource<HitResult>(TaskCreationOptions.RunContinuationsAsynchronously),
            Mod = mod,
            Target = target,
            Amount = amount,
            HealthBefore = h.Current,
            Batch = HitBatch,
        };
        lock (Gate)
        {
            TypedHits.Add(p);
            Volatile.Write(ref _typedCount, TypedHits.Count);
            Watch(mod);
        }
        // kiln.combat reports damaged events from now (widened at once where it takes a hold filter, else from the next Pre)
        HitWatch.Push();
        try
        {
            (p.Impact, p.Program, p.Blocked) = run(new TypedHitRequest(target, attacker, kind, amount, o.Reaction, o.PushBack,
                o.Blockable, o.BlockFrom));
        }
        catch
        {
            lock (Gate)
            {
                TypedHits.Remove(p);
                Volatile.Write(ref _typedCount, TypedHits.Count);
            }
            throw;
        }
        return p.Source.Task;
    }

    /// <summary>Why <paramref name="o"/> does not fit a typed hit; null when it does.</summary>
    internal static string? TypedRefusal(DamageOptions o)
    {
        var not = new List<string>();
        if (o.Silent) not.Add("Silent");
        if (o.NoCredit) not.Add("NoCredit");
        if (o.ForceInterrupt) not.Add("ForceInterrupt");
        if (!o.Source.IsNone) not.Add("Source");
        if (o.Aggro != 1f) not.Add("Aggro");
        return not.Count == 0 ? null
            : $"a hit with a damage kind is the game's own: of DamageOptions only Reaction, PushBack, Blockable and BlockFrom apply ({string.Join(", ", not)} is for Combat.Damage without a kind)";
    }

    /// <summary>The damaged events of this batch that answer a typed hit: the creature's own event (not a weak spot's) whose source
    /// is the hit's impact entity, or whose program is Kiln's typed hit program.</summary>
    private static void MatchTyped(CombatNative.Event* events, uint count)
    {
        TypedPending[] all;
        lock (Gate) all = TypedHits.ToArray();
        for (uint i = 0; i < count; ++i)
        {
            ref readonly var e = ref events[i];
            if (e.Kind != CombatNative.Damaged) continue;
            var root = e.Part != 0 ? e.Part : e.Target;
            if (e.Target != root) continue;  // a weak spot's own event: its creature's comes too
            // the hit whose own impact dealt it first; only then one of the program's (every typed hit runs the same program, so
            // a match by program alone took the oldest pending hit's place when two landed on one target: review 33.23)
            uint source = e.Source, program = e.ProgramId;
            var match = Array.Find(all, p => Waiting(p, root) && source == p.Impact.Value)
                ?? (program == 0 ? null : Array.Find(all, p => Waiting(p, root) && program == p.Program));
            if (match is null) continue;
            EndTyped(match, new HitResult(HitState.Applied, match.Target, match.Amount, e.HealthBefore, e.HealthAfter,
                e.HealthBefore > 0 && e.HealthAfter <= 0, (int)(HitBatch - match.Batch)) { Flags = (HitFlags)e.HitFlags });
        }
    }

    /// <summary>Typed hits the target's guard took: no health changed, so no damaged event answers them. The program's wasBlocked
    /// says so; Applied and Blocked <see cref="BlockedHitSteps"/> batches after, unless a damaged event came first.</summary>
    private static void PollBlocked()
    {
        TypedPending[] all;
        lock (Gate) all = TypedHits.ToArray();
        foreach (var p in all)
        {
            if (p.BlockedAt is null)
            {
                try { if (p.Blocked?.Invoke() == true) p.BlockedAt = HitBatch; }
                catch (Exception e) when (e is InvalidOperationException or NotSupportedException or KilnUnavailableException) { }
            }
            else if (HitBatch - p.BlockedAt.Value >= BlockedHitSteps)
                EndTyped(p, new HitResult(HitState.Applied, p.Target, p.Amount, p.HealthBefore, p.HealthBefore, false,
                    (int)(HitBatch - p.Batch)) { Flags = HitFlags.Blocked });
        }
    }

    private static bool Waiting(TypedPending p, uint root) => !p.Source.Task.IsCompleted && p.Target.Value == root && !p.Impact.IsNone;

    /// <summary>Typed hits that waited <see cref="TypedHitSteps"/> batches without a damaged event: Dropped (no health changed).</summary>
    private static void ExpireTyped()
    {
        TypedPending[] all;
        lock (Gate) all = TypedHits.ToArray();
        foreach (var p in all)
        {
            if (HitBatch - p.Batch < TypedHitSteps) continue;
            var now = -1;
            try { if (TryGetHealth(p.Target, out var h)) now = h.Current; }
            catch (Exception e) when (e is InvalidOperationException or KilnUnavailableException) { }
            EndTyped(p, new HitResult(HitState.Dropped, p.Target, p.Amount, p.HealthBefore, now, false, (int)(HitBatch - p.Batch)));
        }
    }

    private static void EndTyped(TypedPending p, HitResult r)
    {
        lock (Gate)
        {
            TypedHits.Remove(p);
            Volatile.Write(ref _typedCount, TypedHits.Count);
        }
        p.Source.TrySetResult(r);
    }

    // The mod unloads: its typed hits' tasks end (Retire).
    private static List<TypedPending> TakeTyped(ModContext mod)
    {
        var drop = TypedHits.Where(p => ReferenceEquals(p.Mod, mod)).ToList();
        TypedHits.RemoveAll(p => ReferenceEquals(p.Mod, mod));
        Volatile.Write(ref _typedCount, TypedHits.Count);
        return drop;
    }
}
