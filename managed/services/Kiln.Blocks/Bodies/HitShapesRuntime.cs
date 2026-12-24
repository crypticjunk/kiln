// SPDX-License-Identifier: MIT
// Runtime spawning, native binding, toggle and readback of joint-attached creature hit shapes.
using System.Collections.Concurrent;

namespace Kiln;

/// <summary>Runtime control and readback for custom joint-attached hit shapes defined on <see cref="BodyBlock.HitShapes"/>.
/// Since 1.0.</summary>
[ServerOnly]
public static class CreatureHitShapes
{
    /// <summary>Switches every custom hit shape with <paramref name="name"/> on <paramref name="creature"/> on or off
    /// while the creature lives. Returns the number of matched hit-shape parts (0 when none match, the creature has no
    /// custom hit shapes, or on a late call after mod unload). Tick thread.</summary>
    [ServerOnly, TickThreadOnly]
    public static int SetEnabled(EntityId creature, string name, bool enabled)
    {
        if (creature.IsNone) throw new ArgumentException("A valid creature entity is required.", nameof(creature));
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (HitShapesRuntime.BackendOverride is { } test) return test.SetEnabled(creature, name, enabled);
        if (!ModContext.TryCallerOrRetired("CreatureHitShapes.SetEnabled", out var mod)) return 0;
        Services.RequireTickThread("CreatureHitShapes.SetEnabled");
        if (ModContext.LateCall("CreatureHitShapes.SetEnabled", mod)) return 0;
        return HitShapesRuntime.SetEnabledNative(creature, name, enabled);
    }

    /// <summary>Reads the current enabled state of custom hit shapes named <paramref name="name"/> on
    /// <paramref name="creature"/>: <c>true</c> if any matching part is enabled, <c>false</c> if all matching parts are
    /// disabled, or <c>null</c> when no matching hit shape exists on the creature (or on a late call). Tick thread.</summary>
    [ServerOnly, TickThreadOnly]
    public static bool? IsEnabled(EntityId creature, string name)
    {
        if (creature.IsNone) throw new ArgumentException("A valid creature entity is required.", nameof(creature));
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var parts = Get(creature);
        var found = false;
        foreach (var p in parts)
        {
            if (!string.Equals(p.Name, name, StringComparison.Ordinal)) continue;
            found = true;
            if (p.Enabled) return true;
        }
        return found ? false : null;
    }

    /// <summary>Reads the live state of every custom hit-shape part attached to <paramref name="creature"/>, or an empty
    /// list when the creature has none (or on a late call after mod unload). Tick thread.</summary>
    [ServerOnly, TickThreadOnly]
    public static IReadOnlyList<LiveHitShape> Get(EntityId creature)
    {
        if (creature.IsNone) throw new ArgumentException("A valid creature entity is required.", nameof(creature));
        if (HitShapesRuntime.BackendOverride is { } test) return test.Get(creature);
        if (!ModContext.TryCallerOrRetired("CreatureHitShapes.Get", out var mod)) return [];
        Services.RequireTickThread("CreatureHitShapes.Get");
        if (ModContext.LateCall("CreatureHitShapes.Get", mod)) return [];
        return HitShapesRuntime.GetNative(creature);
    }

    extension(CreatureRef creature)
    {
        /// <summary>Switches every custom hit shape with <paramref name="name"/> on this creature on or off. Returns the
        /// number of matched parts. Tick thread. Since 1.0.</summary>
        [ServerOnly, TickThreadOnly]
        public int SetHitShapeEnabled(string name, bool enabled) => SetEnabled(creature.Entity, name, enabled);

        /// <summary>Reads the current enabled state of custom hit shapes named <paramref name="name"/> on this creature,
        /// or <c>null</c> when none match. Tick thread. Since 1.0.</summary>
        [ServerOnly, TickThreadOnly]
        public bool? IsHitShapeEnabled(string name) => IsEnabled(creature.Entity, name);

        /// <summary>Reads the live state of every custom hit-shape part on this creature. Tick thread. Since 1.0.</summary>
        [ServerOnly, TickThreadOnly]
        public IReadOnlyList<LiveHitShape> GetHitShapes() => Get(creature.Entity);
    }
}

internal interface IHitShapesBackend
{
    int SetEnabled(EntityId creature, string name, bool enabled);
    IReadOnlyList<LiveHitShape> Get(EntityId creature);
}

internal static unsafe class HitShapesRuntime
{
    private sealed record Attached(NpcCreature Block, List<EntityRef> Parts, Dictionary<int, string> JointNames);

    private static readonly ConcurrentDictionary<uint, Attached> Bound = new();
    private static bool _warnedUnavailable;

    /// <summary>Tests: replaces the native kiln.creatures backend for <see cref="CreatureHitShapes"/>.</summary>
    internal static IHitShapesBackend? BackendOverride;

    internal static bool IsAttached(EntityId parent) => Bound.ContainsKey(parent.Value);

    internal static void Reset() => Bound.Clear();

    internal static void Prune()
    {
        if (Bound.IsEmpty) return;
        foreach (var id in Bound.Keys)
        {
            var e = new EntityId(id);
            if (World.Exists(e) && !IsDead(e)) continue;
            if (Bound.TryRemove(id, out var old))
            {
                var t = HitShapesNative.Get();
                if (t != null) t->Unbind(id);
                DestroyParts(old.Parts);
            }
        }
    }

    internal static void Unload(string modId)
    {
        if (Bound.IsEmpty || string.IsNullOrEmpty(modId)) return;
        var onTick = NpcServerSide.Now;
        var table = onTick ? HitShapesNative.Get() : null;
        foreach (var kv in Bound)
        {
            if (!string.Equals(kv.Value.Block.Mod, modId, StringComparison.Ordinal)) continue;
            if (Bound.TryRemove(kv.Key, out var old))
            {
                if (table != null) table->Unbind(kv.Key);
                if (onTick) DestroyParts(old.Parts);
            }
        }
    }

    private static bool IsDead(EntityId parent)
    {
        try { return Creatures.Of(parent).Inspect() is { Dead: true }; }
        catch (Exception e) when (e is KilnUnavailableException or InvalidOperationException or NotSupportedException or ArgumentException)
        {
            return false;
        }
    }

    internal static void Attach(NpcCreature c, EntityId parent)
    {
        if (c.HitShapeGroups.Count == 0 || parent.IsNone || !NpcServerSide.Now) return;
        if (Bound.ContainsKey(parent.Value)) return;
        if (!World.Exists(parent) || IsDead(parent)) return;

        var table = HitShapesNative.Get();
        if (table == null)
        {
            if (!_warnedUnavailable)
            {
                _warnedUnavailable = true;
                BlocksBridge.Log(LogLevel.Warn, $"blocks: creature {c.Name}: kiln.creatures does not expose hit shapes on this build; using parent colliders");
            }
            return;
        }
        var status = new HitShapesNative.Status { Size = (uint)sizeof(HitShapesNative.Status) };
        if (table->GetStatus(&status) != HitShapesNative.Ok || status.Available == 0)
        {
            if (!_warnedUnavailable)
            {
                _warnedUnavailable = true;
                BlocksBridge.Log(LogLevel.Warn, $"blocks: creature {c.Name}: joint-attached hit shapes are unavailable on this game build; using parent colliders");
            }
            return;
        }
        if (!World.TryGetPosition(parent, out var pos)) return;

        var id = parent.Value;
        var comps = new List<SpawnComponent>(4)
        {
            SpawnComponent.Of("ImpactHierarchy", Words(id, id, 0u, id)),
            SpawnComponent.Of("DespawnLink", Words(id, 1u)),
            SpawnComponent.Of("OwnerRelationship", Words(id)),
        };
        if (World.ReadBytes(parent, "Faction") is { } faction) comps.Add(SpawnComponent.Of("Faction", faction));

        var spawned = new List<EntityRef>(c.HitShapeGroups.Count);
        var descs = new HitShapesNative.PartDesc[c.HitShapeGroups.Count];
        var jointNames = new Dictionary<int, string>();
        var opts = new SpawnOptions { Tag = $"blocks:{c.Mod}:hitshape", Flags = SpawnFlags.Transient, Components = comps };

        for (var i = 0; i < c.HitShapeGroups.Count; i++)
        {
            var g = c.HitShapeGroups[i];
            var res = Spawn.TryEntity(g.TemplateName, pos, 0f, opts);
            if (!res.Ok)
            {
                DestroyParts(spawned);
                BlocksBridge.Log(LogLevel.Warn, $"blocks: creature {c.Name}: could not spawn hit shape {g.TemplateName} for {parent}: {res.Reason}");
                return;
            }
            spawned.Add(res.Entity);
            jointNames[g.JointIndex] = g.Joint;

            var d = new HitShapesNative.PartDesc
            {
                Size = (uint)sizeof(HitShapesNative.PartDesc),
                PartEntity = res.Entity.Id.Value,
                JointIndex = (ushort)g.JointIndex,
                Enabled = g.InitialEnabled ? (byte)1 : (byte)0,
                DamageFactor = g.DamageFactor,
                RestPosX = g.RestPos.X,
                RestPosY = g.RestPos.Y,
                RestPosZ = g.RestPos.Z,
                RestRotX = g.RestRot.X,
                RestRotY = g.RestRot.Y,
                RestRotZ = g.RestRot.Z,
                RestRotW = g.RestRot.W,
            };
            HitShapesNative.WriteName(d.Name, g.Name);
            descs[i] = d;
        }

        int rc;
        fixed (HitShapesNative.PartDesc* ptr = descs)
            rc = table->Bind(c.Owner.Native, parent.Value, ptr, (uint)descs.Length);
        if (rc != HitShapesNative.Ok)
        {
            DestroyParts(spawned);
            BlocksBridge.Log(LogLevel.Warn, $"blocks: creature {c.Name}: could not bind {descs.Length} hit shape(s) on {parent} (rc {rc})");
            return;
        }
        Bound[parent.Value] = new Attached(c, spawned, jointNames);
    }

    internal static int SetEnabledNative(EntityId creature, string name, bool enabled)
    {
        var table = HitShapesNative.Get();
        if (table == null)
            throw new NotSupportedException("CreatureHitShapes.SetEnabled: kiln.creatures hit shapes are unavailable on this server build");
        var utf8 = System.Text.Encoding.UTF8.GetBytes(name);
        uint matched = 0;
        int rc;
        fixed (byte* p = utf8)
            rc = table->SetEnabled(creature.Value, new NativeStr { Ptr = p, Len = (nuint)utf8.Length }, enabled ? (byte)1 : (byte)0, &matched);
        if (rc == HitShapesNative.NotFound) return 0;
        if (rc == HitShapesNative.WrongThread) throw new InvalidOperationException("CreatureHitShapes.SetEnabled: must be called on the server tick thread");
        if (rc == HitShapesNative.Unavailable) throw new NotSupportedException("CreatureHitShapes.SetEnabled: hit shapes are unavailable on this server build");
        if (rc != HitShapesNative.Ok) throw new InvalidOperationException($"CreatureHitShapes.SetEnabled failed (rc {rc})");
        return (int)matched;
    }

    internal static IReadOnlyList<LiveHitShape> GetNative(EntityId creature)
    {
        var table = HitShapesNative.Get();
        if (table == null)
            throw new NotSupportedException("CreatureHitShapes.Get: kiln.creatures hit shapes are unavailable on this server build");
        uint total = 0;
        var rc = table->Get(creature.Value, null, 0, &total);
        if (rc == HitShapesNative.NotFound || total == 0) return [];
        if (rc == HitShapesNative.WrongThread) throw new InvalidOperationException("CreatureHitShapes.Get: must be called on the server tick thread");
        if (rc == HitShapesNative.Unavailable) throw new NotSupportedException("CreatureHitShapes.Get: hit shapes are unavailable on this server build");
        if (rc != HitShapesNative.Ok) throw new InvalidOperationException($"CreatureHitShapes.Get failed (rc {rc})");

        var buf = new HitShapesNative.PartState[total];
        for (var i = 0; i < buf.Length; i++) buf[i].Size = (uint)sizeof(HitShapesNative.PartState);
        uint count = 0;
        fixed (HitShapesNative.PartState* ptr = buf)
            rc = table->Get(creature.Value, ptr, (uint)buf.Length, &count);
        if (rc == HitShapesNative.NotFound) return [];
        if (rc != HitShapesNative.Ok) throw new InvalidOperationException($"CreatureHitShapes.Get failed (rc {rc})");

        Bound.TryGetValue(creature.Value, out var attached);
        var n = (int)Math.Min(count, (uint)buf.Length);
        var result = new LiveHitShape[n];
        for (var i = 0; i < n; i++)
        {
            var s = buf[i];
            string? joint = null;
            attached?.JointNames.TryGetValue(s.JointIndex, out joint);
            result[i] = new LiveHitShape(
                new EntityId(s.PartEntity), s.JointIndex, joint,
                HitShapesNative.ReadName(in s), s.DamageFactor,
                s.Enabled != 0, s.Active != 0);
        }
        return result;
    }

    private static void DestroyParts(List<EntityRef> parts)
    {
        foreach (var p in parts)
            try { if (Capabilities.Is("spawn.destroy")) Spawn.DestroyIfAlive(p); }
            catch (Exception e) when (e is KilnUnavailableException or InvalidOperationException) { }
    }

    private static byte[] Words(params uint[] words)
    {
        var bytes = new byte[words.Length * 4];
        for (var i = 0; i < words.Length; i++) BitConverter.TryWriteBytes(bytes.AsSpan(i * 4, 4), words[i]);
        return bytes;
    }
}
