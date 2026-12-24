// SPDX-License-Identifier: MIT
// Opt-in prop hitting for Kiln.Blocks area shapes (since 1.0): AreaBlock, AroundBlock, ConeBlock, ZoneBlock, BeamBlock.
//
// How it works:
//   1. An area block with HitProps != PropTargets.None calls Kiln's sync native kiln.AreaProps(caster, place, damage, attackMod, specId)
//      on the Impact job thread. The native only copies the arguments into a lock-free queue (zero tick-thread calls).
//   2. On the server tick thread, AreaPropRuntime drains the queue, merges multiple damage effects from the same area burst, queries
//      overlapping colliders via Queries.CollidersInBox (O(hits) broad-phase physics scene), resolves root breakable props (cached by
//      template GUID; plants with SpawnTime excluded unless PropTargets.PropsAndPlants), and tests exact shape containment.
//   3. The game concludes at most one hit per target per step: each prop receives at most one hit per step; overlapping bursts in the
//      same step defer their follow-up hit to the next step (re-verifying the prop still stands within 0.5 m).
//   4. Hits run through Kiln's compiled HitProgram via Abilities.RunProgram(..., Root = caster), calling the game's applyDamage
//      through kiln.AreaPropNext. Because Root = caster and vanilla applyDamage runs, Flame Altar base permissions and destructible
//      rules apply identically to a player's own tool or weapon swing.
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Numerics;

namespace Kiln;

internal static class AreaPropRuntime
{
    internal const string QueueNativeName = "kiln.AreaProps";
    internal static readonly uint QueueNativeHash = RunNatives.Fnv(QueueNativeName);
    internal static readonly NativeArg[] QueueNativeArgs =
    [
        new("ecs.EntityId"),        // args[0] caster
        new("WorldTransform"),      // args[1] place (origin + orientation)
        new("impact.DamageSetup"),  // args[2] 52-byte damage setup
        new("float32"),             // args[3] attackMod
        new("uint32"),              // args[4] specId
    ];

    internal const string NextNativeName = "kiln.AreaPropNext";
    internal static readonly uint NextNativeHash = RunNatives.Fnv(NextNativeName);
    internal static readonly NativeArg[] NextNativeArgs =
    [
        new("uint32"),                                                      // args[0] batchId
        new("ecs.EntityId", NativeArgDirection.Out),                        // args[1] target
        new("impact.DamageSetup", NativeArgDirection.Out),                  // args[2] damage (52 B)
        new("float32", NativeArgDirection.Out),                             // args[3] attackMod
        new("AttributeReference", NativeArgDirection.Out),                  // args[4] scale attribute GUID
        new("impact.AttackCategoryMask", NativeArgDirection.Out),           // args[5] attack category
        new("impact.PushBackForce", NativeArgDirection.Out),                // args[6] pushback
        new("impact.HitReactionType", NativeArgDirection.Out),              // args[7] hit reaction
    ];

    internal static readonly uint CfgBatch = BlockIds.Fnv("kiln.blocks.AreaPropBatch");
    private const uint ProgramType = 0xd4922d88u;
    private const double StandTolerance = 0.5;
    private const ulong BatchKeepSteps = 64;
    private const ulong DeferKeepSteps = 8;

    internal readonly record struct QueuedBurst(
        uint ImpactId,
        EntityId Self,
        EntityId Caster,
        WorldPosition Origin,
        Quaternion Rotation,
        byte[] Damage,
        float AttackMod,
        uint SpecId);

    internal readonly record struct PropHit(
        EntityId Target,
        byte[] Damage,
        float AttackMod,
        byte Category,
        bool Physical,
        Knockback Push,
        Flinch Reaction);

    private readonly record struct DeferredHit(
        EntityId Caster,
        WorldPosition RecordedAt,
        PropHit Hit,
        ulong DueStep,
        ulong ExpiresStep);

    internal sealed class PropBatch(PropHit[] hits, ulong step)
    {
        public readonly PropHit[] Hits = hits;
        public readonly ulong Step = step;
        public int Cursor;
    }

    private static readonly object SpecGate = new();
    private static readonly ConcurrentDictionary<uint, PropAreaSpec> Specs = new();
    private static readonly ConcurrentQueue<QueuedBurst> Pending = new();
    private static readonly List<DeferredHit> Deferred = [];
    private static readonly HashSet<EntityId> StruckThisStep = [];
    private static readonly ConcurrentDictionary<uint, PropBatch> Batches = new();
    private static readonly ConcurrentDictionary<(Guid Template, PropTargets Targets), bool> BreakableCache = new();
    private static readonly HashSet<string> Warned = [];
    private static uint _nextBatchId;

    private static Guid _hitProgram;
    private static bool _hitProgramBuilt;

    // ---- test seams ----------------------------------------------------------------------------------------------

    /// <summary>Tests: false keeps the service tick from starting during compilation tests.</summary>
    internal static bool AutoStart = true;

    internal static Func<WorldPosition, WorldPosition, EntityId, EntityQueryResult> QueryColliders { get; set; } = DefaultQueryColliders;
    internal static Func<EntityId, EntityInfo?> InspectOf { get; set; } = DefaultInspect;
    internal static Func<EntityId, WorldPosition?> PositionOf { get; set; } = static e => World.Position(e);
    internal static Func<EntityId, bool> ExistsOf { get; set; } = static e => World.Exists(e);
    internal static Func<EntityId, string, bool> HasComponent { get; set; } = static (e, name) => World.Has(e, name);
    internal static Func<Guid, PropTargets, bool> IsBreakableTemplateOf { get; set; } = DefaultIsBreakableTemplate;
    internal static Func<uint, uint, Vector3, bool?> GroundedHitOf { get; set; } =
        static (impact, self, pos) => ZoneLineRuntime.Table.HitIfPresent(impact, self, pos, PropAreaGeometry.PropMargin);
    internal static Action<uint, EntityId, WorldPosition, PropHit[]>? DispatchOverride { get; set; }

    internal static Func<bool> NativesOff = static () =>
    {
        try { return Capabilities.Get(AbilitiesCaps.NativesSync).State == CapabilityState.Unavailable; }
        catch (Exception e) when (e is KilnUnavailableException or InvalidOperationException) { return false; }
    };

    private static int _withoutLogged;

    internal static void Without(string block)
    {
        if (Interlocked.Exchange(ref _withoutLogged, 1) != 0) return;
        try
        {
            Backend.Current.Log(0, LogLevel.Warn, $"kiln.blocks: {AbilitiesCaps.NativesSync} is off on this game build ({Capabilities.Why(AbilitiesCaps.NativesSync)}): " +
                $"area HitProps cannot run, areas hit creatures only as before (first: {block})");
        }
        catch (Exception e) when (e is KilnUnavailableException or InvalidOperationException) { }
    }

    // ---- spec registration (compile time) ------------------------------------------------------------------------

    internal static uint AddSpec(PropAreaSpec spec)
    {
        var key = spec.Key;
        var id = RunNatives.Fnv(key);
        if (id == 0) id = 1;
        lock (SpecGate)
        {
            while (Specs.TryGetValue(id, out var existing) && existing.Key != key) id = id + 1 == 0 ? 1 : id + 1;
            Specs[id] = spec;
        }
        Want();
        return id;
    }

    internal static PropAreaSpec? GetSpec(uint id) => Specs.TryGetValue(id, out var s) ? s : null;

    // ---- sync native handlers (Impact job thread) ----------------------------------------------------------------

    internal static byte CallQueue(ref NativeCall call)
    {
        var caster = call.GetEntity(0);
        if (caster.IsNone) return 0;
        var placeSpan = call.BytesCore(1);
        if (!ZoneLineRuntime.ReadTransform(placeSpan, out var origin, out var rotation)) return 0;
        var dmgSpan = call.BytesCore(2);
        if (dmgSpan.Length != 52) return 0;
        var attackMod = call.GetFloat(3);
        if (!float.IsFinite(attackMod)) attackMod = 1f;
        var specId = call.GetU32(4);
        if (specId == 0 || !Specs.ContainsKey(specId)) return 0;
        var dmg = dmgSpan.ToArray();
        Pending.Enqueue(new QueuedBurst(call.ImpactId, call.Self, caster, origin, rotation, dmg, attackMod, specId));
        return 1;
    }

    internal static byte CallNext(ref NativeCall call)
    {
        var batchId = call.GetU32(0);
        if (batchId == 0 || !Batches.TryGetValue(batchId, out var batch)) return 0;
        var idx = Interlocked.Increment(ref batch.Cursor) - 1;
        if ((uint)idx >= (uint)batch.Hits.Length)
        {
            Batches.TryRemove(batchId, out _);
            return 0;
        }
        ref readonly var hit = ref batch.Hits[idx];
        call.SetU32(1, hit.Target.Value);
        var dmgSpan = call.BytesCore(2);
        if (dmgSpan.Length != 52) return 0;
        hit.Damage.AsSpan(0, 52).CopyTo(dmgSpan);
        call.SetFloat(3, hit.AttackMod);
        var scaleSpan = call.BytesCore(4);
        if (scaleSpan.Length != 16) return 0;
        (hit.Physical ? EffectEmitter.PhysicalScale : EffectEmitter.MagicScale).TryWriteBytes(scaleSpan);
        var catSpan = call.BytesCore(5);
        if (catSpan.Length != 1) return 0;
        catSpan[0] = hit.Category;
        var pushSpan = call.BytesCore(6);
        if (pushSpan.Length != 1) return 0;
        pushSpan[0] = (byte)hit.Push;
        var reactSpan = call.BytesCore(7);
        if (reactSpan.Length != 2) return 0;
        BinaryPrimitives.WriteUInt16LittleEndian(reactSpan, (ushort)hit.Reaction);
        return 1;
    }

    /// <summary>Tests: enqueue a burst directly without an Impact VM call.</summary>
    internal static void EnqueueForTest(QueuedBurst burst) => Pending.Enqueue(burst);

    /// <summary>Tests: inspect a live batch by id.</summary>
    internal static PropBatch? BatchForTest(uint batchId) => Batches.TryGetValue(batchId, out var b) ? b : null;

    // ---- compiled HitProgram (registered once with kiln.assets + kiln.abilities) ---------------------------------

    internal static ProgramBuilder BuildHitProgram()
    {
        var b = new ProgramBuilder("kiln.blocks.area_props") { Stable = true };
        var batchId = b.V("batchId", ImpactType.Uint32, default, CfgBatch);
        var caster = b.V("caster", ImpactType.Entity);
        var target = b.V("target", ImpactType.Entity);
        var pos = b.V("targetPos", ImpactType.Float3);
        var damage = b.V("damage", ImpactType.Damage);
        var attackMod = b.V("attackMod", ImpactType.Float);
        var scale = b.V("scale", ImpactType.Attribute);
        var category = b.V("category", ImpactType.AttackMask);
        var push = b.V("push", ImpactType.Push);
        var reaction = b.V("reaction", ImpactType.Reaction);
        var blocked = b.V("blocked", ImpactType.Bool);
        var normal = b.V("normal", ImpactType.Float3, [0, 0, 0, 0, 0, 0, 0x80, 0x3f, 0, 0, 0, 0]);
        var dir = b.VByte("direction", ImpactType.Direction, 1);
        var zero = b.VFloat("zero", 0);
        var special = b.VInt("special", 0);
        var weapon = b.V("weapon", ImpactType.WeaponCategory);
        var material = b.V("material", ImpactType.Material);
        var yes = b.VBool("yes", true);
        var no = b.VBool("no", false);
        var visceral = b.VByte("visceral", ImpactType.Visceral, 0);
        var linger = b.VTime("linger", 0.25);

        var loop = b.NewLabel();
        var done = b.NewLabel();
        b.BeginCode();
        b.Call("getRoot", null, caster);
        b.Pop();
        b.Mark(loop);
        b.CallNative(NextNativeName, NextNativeHash, "next", [batchId, target, damage, attackMod, scale, category, push, reaction]);
        b.IfFalse(done);
        b.Call("getTransform", null, null, pos, target);
        b.Pop();
        b.Call("applyDamage", null,
            blocked, caster, target, pos,
            normal, dir, attackMod, zero, zero, null, special,
            scale, push, reaction, damage,
            category, weapon, material, null, no, yes, no, visceral, no, no);
        b.Pop();
        b.Goto(loop);
        b.Mark(done);
        b.Wait(linger);
        b.DestroySelf();
        b.Halt();
        b.BeginShutdown();
        b.Halt();
        return b;
    }

    private static bool EnsureHitProgram()
    {
        if (DispatchOverride is not null) return true;
        if (!Abilities.Available || !Assets.Available) return false;
        if (!_hitProgramBuilt)
        {
            var b = BuildHitProgram();
            var (guid, blob) = b.Build("kiln.blocks");
            var owner = BlocksBridge.ServiceOwner("kiln.blocks");
            Assets.RegisterAs(owner, new AssetKey(guid, ProgramType), blob);
            _hitProgram = guid;
            _hitProgramBuilt = true;
            Abilities.Programs.Refresh();
        }
        var id = Abilities.Programs.IdOf(_hitProgram);
        if (Abilities.Programs.Info(id) is not null) return true;
        Abilities.Programs.Refresh();
        return Abilities.Programs.Info(id) is not null;
    }

    // ---- service tick lifecycle ----------------------------------------------------------------------------------

    private static IDisposable? _tick;
    private static int _wanted, _registered, _stoppingSubscribed;
    private static bool _warmed, _wasServerWorld;

    internal static void Want()
    {
        if (!AutoStart || Interlocked.Exchange(ref _wanted, 1) != 0) return;
        _tick = BlocksBridge.AddTick("kiln blocks area props", Tick);
    }

    internal static void ClearWorldState()
    {
        while (Pending.TryDequeue(out _)) { }
        Deferred.Clear();
        StruckThisStep.Clear();
        Batches.Clear();
        BreakableCache.Clear();
        Warned.Clear();
    }

    internal static void ResetForTest()
    {
        ClearWorldState();
        Specs.Clear();
        QueryColliders = DefaultQueryColliders;
        InspectOf = DefaultInspect;
        PositionOf = static e => World.Position(e);
        ExistsOf = static e => World.Exists(e);
        HasComponent = static (e, name) => World.Has(e, name);
        IsBreakableTemplateOf = DefaultIsBreakableTemplate;
        GroundedHitOf = static (impact, self, pos) => ZoneLineRuntime.Table.HitIfPresent(impact, self, pos, PropAreaGeometry.PropMargin);
        DispatchOverride = null;
        _warmed = false;
    }

    private static void Tick(ulong step)
    {
        if (Interlocked.Exchange(ref _stoppingSubscribed, 1) == 0)
        {
            using var noModFlow = ModAttribution.WithoutModFlow();
            try { Events.On<ServerStoppingEvent>(_ => ClearWorldState()); }
            catch (Exception e) when (e is KilnUnavailableException or InvalidOperationException)
            {
                WarnOnce($"kiln.blocks: area props hear of no world end here: {e.Message}");
            }
        }
        if (!_warmed)
        {
            _warmed = true;
            Warm();
        }
        Register();
        if (!ServerWorldLinks.Here)
        {
            if (_wasServerWorld)
            {
                _wasServerWorld = false;
                ClearWorldState();
            }
            return;
        }
        _wasServerWorld = true;
        ProcessTick(step);
    }

    internal static void Warm()
    {
        try
        {
            AbilitiesDispatch.Warm(CallQueue, QueueNativeArgs.Length);
            AbilitiesDispatch.Warm(CallNext, NextNativeArgs.Length);
        }
        catch (Exception e) when (e is KilnUnavailableException or InvalidOperationException or ArgumentException or NotSupportedException)
        {
        }
    }

    private static void Register()
    {
        if (Volatile.Read(ref _registered) != 0 || !ServerWorldLinks.Here || !Capabilities.Is(AbilitiesCaps.NativesSync)) return;
        _registered = 1;
        try { _ = ImpactVariableLayout.Data.Get(); }
        catch (Exception e) when (e is KilnUnavailableException or InvalidOperationException or ArgumentException or NotSupportedException) { }
        RegisterOne(QueueNativeName, CallQueue, QueueNativeArgs);
        RegisterOne(NextNativeName, CallNext, NextNativeArgs);
    }

    private static void RegisterOne(string name, NativeSyncHandler fn, NativeArg[] args)
    {
        try
        {
            if (!Abilities.Natives.RegisterKiln(name, fn, args).Ok)
                WarnOnce($"kiln.blocks: {name} was refused: area HitProps will not damage props");
        }
        catch (Exception e) when (e is KilnUnavailableException or InvalidOperationException or ArgumentException)
        {
            WarnOnce($"kiln.blocks: {name} is not registered ({e.Message}): area HitProps will not damage props");
        }
    }

    // ---- tick processing -----------------------------------------------------------------------------------------

    internal static void ProcessTick(ulong step)
    {
        // Sweep any batch whose program never ran (e.g., caster disconnected before impact ran).
        if (!Batches.IsEmpty)
        {
            foreach (var (id, batch) in Batches)
                if (step > batch.Step + BatchKeepSteps) Batches.TryRemove(id, out _);
        }

        if (Pending.IsEmpty && Deferred.Count == 0) return;
        if (!EnsureHitProgram()) return;

        StruckThisStep.Clear();
        var perCaster = new Dictionary<EntityId, (WorldPosition At, List<PropHit> Hits)>();

        void AddHit(EntityId caster, WorldPosition at, PropHit hit)
        {
            if (!perCaster.TryGetValue(caster, out var list))
                perCaster[caster] = list = (at, []);
            list.Hits.Add(hit);
        }

        // 1. Drain deferred hits that are due on this step (from overlapping areas in an earlier step).
        if (Deferred.Count > 0)
        {
            for (var i = Deferred.Count - 1; i >= 0; i--)
            {
                var d = Deferred[i];
                if (step > d.ExpiresStep) { Deferred.RemoveAt(i); continue; }
                if (step < d.DueStep) continue;
                Deferred.RemoveAt(i);
                if (!ExistsOf(d.Caster) || !Stands(d.Hit.Target, d.RecordedAt)) continue;
                if (StruckThisStep.Add(d.Hit.Target))
                    AddHit(d.Caster, d.RecordedAt, d.Hit);
                else if (step < d.ExpiresStep)
                    Deferred.Add(d with { DueStep = step + 1 });
            }
        }

        // 2. Drain new bursts queued by Impact programs and merge multi-damage effects from the same area burst.
        var drained = new List<QueuedBurst>();
        while (Pending.TryDequeue(out var q)) drained.Add(q);
        if (drained.Count > 0)
        {
            var merged = MergeBursts(drained);
            for (var i = 0; i < merged.Count; i++)
            {
                var (burst, spec) = merged[i];
                if (!ExistsOf(burst.Caster)) continue;
                var (center, half) = PropAreaGeometry.BoundingBox(spec, burst.Origin, burst.Rotation);
                var query = QueryColliders(center, half, burst.Caster);
                if (!query.Ok || query.Entities.Count == 0) continue;

                Func<Vector3, bool?>? grounded = spec.Kind == PropAreaKind.Line && spec.Grounded
                    ? p => GroundedHitOf(burst.ImpactId, burst.Self.Value, p)
                    : null;

                var seenInBurst = new HashSet<EntityId>();
                for (var j = 0; j < query.Entities.Count; j++)
                {
                    var candidate = query.Entities[j];
                    if (candidate.IsNone || candidate.IsPlayer || candidate == burst.Caster) continue;
                    var info = InspectOf(candidate);
                    var root = candidate;
                    if (info is { Parent.IsNone: false })
                    {
                        root = info.Parent;
                        if (root.IsPlayer || root == burst.Caster) continue;
                        info = InspectOf(root);
                    }
                    if (!seenInBurst.Add(root)) continue;
                    if (HasComponent(root, "Movement") || HasComponent(root, "Faction")) continue;
                    if (info?.Template is not { } tplGuid || !IsBreakableTemplateOf(tplGuid, spec.Targets)) continue;
                    if (PositionOf(root) is not { } propPos) continue;
                    if (!PropAreaGeometry.Contains(spec, burst.Origin, burst.Rotation, propPos, grounded)) continue;

                    var hit = new PropHit(root, burst.Damage, burst.AttackMod, spec.Category, spec.Physical, spec.Push, spec.Reaction);
                    if (StruckThisStep.Add(root))
                        AddHit(burst.Caster, propPos, hit);
                    else
                        Deferred.Add(new DeferredHit(burst.Caster, propPos, hit, step + 1, step + DeferKeepSteps));
                }
            }
        }

        // 3. Dispatch one HitProgram per caster.
        foreach (var (caster, (at, hits)) in perCaster)
        {
            if (hits.Count == 0) continue;
            var arr = hits.ToArray();
            var batchId = NextBatchId();
            Batches[batchId] = new PropBatch(arr, step);
            if (DispatchOverride is { } testDispatch)
            {
                testDispatch(batchId, caster, at, arr);
                continue;
            }
            try
            {
                var task = Abilities.RunProgram(_hitProgram, at, new ImpactOptions
                {
                    Root = caster,
                    Tag = "kiln.blocks.props",
                    Configs = new ImpactConfigs { ["batchId"] = batchId },
                });
                if (task.IsFaulted)
                {
                    Batches.TryRemove(batchId, out _);
                    WarnOnce($"kiln.blocks: area prop hit program failed: {task.Exception?.GetBaseException().Message}");
                }
            }
            catch (Exception e) when (e is KilnUnavailableException or InvalidOperationException or ArgumentException)
            {
                Batches.TryRemove(batchId, out _);
                WarnOnce($"kiln.blocks: area prop hit program refused: {e.Message}");
            }
        }
    }

    private static List<(QueuedBurst Burst, PropAreaSpec Spec)> MergeBursts(List<QueuedBurst> raw)
    {
        var list = new List<(QueuedBurst Burst, PropAreaSpec Spec)>(raw.Count);
        var byKey = new Dictionary<(uint ImpactId, EntityId Caster, string ShapeKey), int>();
        for (var i = 0; i < raw.Count; i++)
        {
            var b = raw[i];
            if (GetSpec(b.SpecId) is not { } spec) continue;
            var key = (b.ImpactId, b.Caster, spec.ShapeKey);
            if (byKey.TryGetValue(key, out var idx))
            {
                var (prev, prevSpec) = list[idx];
                var combined = PropAreaGeometry.CombineDamage(prev.Damage, prev.AttackMod, b.Damage, b.AttackMod);
                list[idx] = (prev with { Damage = combined, AttackMod = 1f }, prevSpec);
            }
            else
            {
                byKey[key] = list.Count;
                list.Add((b, spec));
            }
        }
        return list;
    }

    private static bool Stands(EntityId entity, WorldPosition expected) =>
        ExistsOf(entity) && PositionOf(entity) is { } now && now.DistanceTo(expected) < StandTolerance;

    private static uint NextBatchId()
    {
        uint id;
        do { id = Interlocked.Increment(ref _nextBatchId); } while (id == 0);
        return id;
    }

    private static EntityQueryResult DefaultQueryColliders(WorldPosition center, WorldPosition half, EntityId exclude)
    {
        try { return Queries.CollidersInBox(center, half, exclude); }
        catch (Exception e) when (e is KilnUnavailableException or InvalidOperationException or ArgumentException)
        {
            WarnOnce($"kiln.blocks: area prop collider query unavailable ({e.Message}): areas hit creatures only");
            return new EntityQueryResult(false, "Unavailable", [], 0, false);
        }
    }

    private static EntityInfo? DefaultInspect(EntityId entity)
    {
        try { return Spawn.Inspect(entity); }
        catch (Exception e) when (e is KilnUnavailableException or InvalidOperationException or NotSupportedException) { return null; }
    }

    private static bool DefaultIsBreakableTemplate(Guid templateGuid, PropTargets targets)
    {
        if (targets == PropTargets.None) return false;
        return BreakableCache.GetOrAdd((templateGuid, targets), static key =>
        {
            try
            {
                if (Content.Templates.Get(key.Template) is not { } entry) return false;
                return PropAreaGeometry.IsBreakableTemplate(part =>
                {
                    try { return entry.GetJson(part) != null; }
                    catch (KeyNotFoundException) { return false; }
                }, key.Targets);
            }
            catch (Exception e) when (e is KilnUnavailableException or InvalidOperationException or KeyNotFoundException)
            {
                return false;
            }
        });
    }

    private static void WarnOnce(string message)
    {
        lock (Warned)
        {
            if (!Warned.Add(message)) return;
        }
        try { Backend.Current.Log(0, LogLevel.Warn, message); }
        catch (Exception e) when (e is KilnUnavailableException or InvalidOperationException) { }
    }
}
