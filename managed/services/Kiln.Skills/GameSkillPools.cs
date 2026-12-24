// SPDX-License-Identifier: MIT
// Kiln.Skills (1.0, kiln#393): named point pools for game-tree nodes, built on kiln.skills' cost-ledger machinery.
// Mods define named pools with code-computed per-player totals (e.g. by character level) and assign game-tree or shadow
// nodes to pools via skills/*.json ("pool": "utility"), GameNodeDefinition.Pool, GameNodeEdit.Pool, or
// GameTree.SetNodePool. Each pool is tracked and refunded independently across unlock, unlearn, respec, and join checks.
//
// Save safety: every pool-paid level's game-point discount and pool charge is persisted in Kiln.Saves
// ("skillPoolPaid:<characterId>", owner "kiln-skills"). At startup Kiln.Skills enables pool_wait even when 0 pools are
// defined, so removing a pool mod never triggers the game's LoginCheck tree reset; learned skills remain learned and
// discounted until unlearned or respecced.
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;

namespace Kiln;

/// <summary>Definition of a named point pool for game-tree nodes (<see cref="GameTree.DefinePool"/>). Since 1.0
/// (kiln#393).</summary>
public sealed class GameSkillPool
{
    private readonly string _displayName = "";

    /// <summary>Unique pool identifier (1..63 ASCII bytes: letters, digits, <c>.</c>, <c>_</c>, <c>-</c>, <c>:</c>),
    /// referenced by <c>"pool"</c> in <c>skills/*.json</c>, <see cref="GameNodeDefinition.Pool"/>,
    /// <see cref="GameNodeEdit.Pool"/>, or <see cref="GameTree.SetNodePool"/>.</summary>
    public required string Id { get; init; }

    /// <summary>Player-facing name shown on the SKILLS page and in refusal notices. Never null or empty (defaults to
    /// <see cref="Id"/>).</summary>
    public string DisplayName
    {
        get => string.IsNullOrWhiteSpace(_displayName) ? Id : _displayName;
        init => _displayName = string.IsNullOrWhiteSpace(value) ? "" : value.Trim();
    }

    /// <summary>Optional accent colour used for this pool on the SKILLS page and hovered node badge.</summary>
    public Color? Color { get; init; }

    /// <summary>Computes a player's total point budget in this pool (for example, based on character level or mod
    /// progression). Values below 0 are clamped to 0. Called on the server tick thread.</summary>
    public required Func<EntityId, int> TotalFor { get; init; }
}

/// <summary>A player's budget and spent points in one named game-tree point pool. Since 1.0 (kiln#393).</summary>
/// <param name="PoolId">The pool's identifier.</param>
/// <param name="DisplayName">The player-facing pool name (never null or empty).</param>
/// <param name="Total">Total points granted to this player in this pool.</param>
/// <param name="Spent">Points currently spent on unlocked levels paid from this pool.</param>
/// <param name="Color">Optional accent colour for UI display.</param>
public readonly record struct GamePoolPoints(string PoolId, string DisplayName, int Total, int Spent, Color? Color)
{
    /// <summary>Points still free to spend in this pool (<c>Math.Max(0, Total - Spent)</c>).</summary>
    public int Available => Math.Max(0, Total - Spent);

    /// <summary>True when <see cref="Spent"/> exceeds <see cref="Total"/> (for example after a mod reduced the budget).
    /// Learned skills stay learned; further unlocks in this pool are refused until under budget or respecced.</summary>
    public bool OverBudget => Spent > Total;

    /// <summary>Short summary for logs and tooltips.</summary>
    public override string ToString() => $"{DisplayName}: {Spent}/{Total} ({Available} left)";
}

/// <summary>One pool entry sent from server to Kiln 1.0 clients on <c>kiln:skills</c> v1. Since 1.0 (kiln#393).</summary>
public sealed record GamePoolClientEntry(string PoolId, string DisplayName, int Total, int Spent, string? ColorHex);

/// <summary>Server to client on <c>kiln:skills</c> v1: active named point pools, their per-player budgets/spent counts,
/// node-to-pool assignments, and the total game-point discount of pool-paid levels for client prediction. Kiln 33.x
/// clients silently ignore this unknown message id; vanilla clients rely on the server's authoritative check. Since 1.0
/// (kiln#393).</summary>
public sealed record GamePoolsStateMessage(List<GamePoolClientEntry> Pools, Dictionary<string, string> NodePools, int TotalDiscount);

internal static unsafe class GameSkillPoolsRuntime
{
    internal const string DataKey = "skillPoolPaid";
    private const uint ServerWorld = 0;
    internal const int PendingSteps = 500;

    private sealed class PoolRegistration
    {
        public required GameSkillPool Pool;
        public ModContext? Owner;
    }

    internal sealed class SavedPoolRow
    {
        public int Discount { get; set; }
        public int PoolPaid { get; set; }
        public string PoolId { get; set; } = "";
    }

    internal sealed class SavedPoolRecord
    {
        public Dictionary<string, List<SavedPoolRow>> Nodes { get; set; } = new(StringComparer.Ordinal);
    }

    private static readonly object Gate = new();
    private static readonly List<PoolRegistration> PoolOrder = [];
    private static readonly Dictionary<string, PoolRegistration> PoolById = new(StringComparer.Ordinal);
    private static readonly Dictionary<uint, string> CodeNodePools = new();
    private static readonly HashSet<ModContext> WatchedMods = [];

    // Persistence & server player tracking (mirrors RulesSkillCost.cs).
    private static readonly Dictionary<uint, (ulong Steam, string Key)> Owners = new();
    private static readonly Dictionary<uint, (Player Player, string Key, int Steps)> Pending = new();
    private static readonly Dictionary<uint, Dictionary<string, int>> LastTotals = new();
    private static readonly Dictionary<uint, string> LastClientSyncHash = new();
    private static readonly HashSet<(uint Entity, string PoolId)> OverBudgetLogged = [];
    private static ulong _savedSeq = ulong.MaxValue;
    private static int _ticks;
    private static bool _started;
    private static volatile bool _syncDirty;

    // Client-side view synced from server (joined clients) or read directly (host).
    private static volatile GamePoolPoints[] _clientPools = [];
    private static volatile Dictionary<uint, string> _clientNodePools = new();

    // Test seam for unit tests without a native host.
    internal static Func<EntityId, string, int>? SpentOverrideForTests;

    private static SkillsNative.Table10Pools* PoolsTable()
    {
        var t = SkillsNative.T;
        return t != null && t->Size >= (uint)sizeof(SkillsNative.Table10Pools) ? (SkillsNative.Table10Pools*)t : null;
    }

    internal static void Start()
    {
        if (_started) return;
        _started = true;
        GameNodeUnlockingHost.PoolLookup = PoolOf;
        var pt = PoolsTable();
        if (pt == null) return;
        try
        {
            if (!Players.Available) return;
            Events.On<PlayerJoinedEvent>(static e => Joined(e.Player));
            Events.On<PlayerLeftEvent>(static e => Left(e.Player));
            Events.On<WorldSavingEvent>(static e => Saving(e));
            // Always wait for saved skillPoolPaid records at join even when 0 pools are currently defined,
            // so removing a pool mod never makes the game's LoginCheck reset a player's learned tree.
            if (pt->PoolWait != null) pt->PoolWait(1);
        }
        catch (Exception ex)
        {
            SkillsInternals.Info($"skill pool persistence off here: {ex.Message}");
        }
    }

    internal static void ValidatePoolId(string id, string paramName)
    {
        if (string.IsNullOrWhiteSpace(id) || Encoding.UTF8.GetByteCount(id) >= 64)
            throw new ArgumentException("pool id must be 1..63 UTF-8 bytes", paramName);
        foreach (var c in id)
            if (!(char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-' or ':'))
                throw new ArgumentException($"pool id \"{id}\" may only use ASCII letters, digits, '.', '_', '-', ':'", paramName);
    }

    internal static void DefinePool(GameSkillPool pool)
    {
        ArgumentNullException.ThrowIfNull(pool);
        ValidatePoolId(pool.Id, nameof(pool));
        ArgumentNullException.ThrowIfNull(pool.TotalFor);
        if (!SkillsInternals.TryCaller("GameTree.DefinePool", out var mod)) return;

        lock (Gate)
        {
            if (mod is not null && WatchedMods.Add(mod))
            {
                if (!SkillsInternals.TryOnRetiring(mod, () => RetireMod(mod)))
                {
                    WatchedMods.Remove(mod);
                    return;
                }
            }
            if (PoolById.TryGetValue(pool.Id, out var existing))
            {
                existing.Pool = pool;
                existing.Owner = mod;
            }
            else
            {
                var reg = new PoolRegistration { Pool = pool, Owner = mod };
                PoolById[pool.Id] = reg;
                PoolOrder.Add(reg);
            }
            _syncDirty = true;
        }
        PushPoolDefineNative(pool);
        if (Kiln.Client.Available && Kiln.Client.IsClient) SkillTreeCanvas.EnsureDrawing();
    }

    internal static bool RemovePool(string poolId)
    {
        if (string.IsNullOrWhiteSpace(poolId)) return false;
        bool removed;
        lock (Gate)
        {
            if (PoolById.Remove(poolId, out var reg))
            {
                PoolOrder.Remove(reg);
                removed = true;
                _syncDirty = true;
            }
            else removed = false;
        }
        if (removed) PushPoolRemoveNative(poolId);
        return removed;
    }

    internal static IReadOnlyList<GameSkillPool> Pools
    {
        get
        {
            lock (Gate) return PoolOrder.Select(r => r.Pool).ToArray();
        }
    }

    internal static GameSkillPool? GetPool(string poolId)
    {
        if (string.IsNullOrWhiteSpace(poolId)) return null;
        lock (Gate) return PoolById.TryGetValue(poolId, out var reg) ? reg.Pool : null;
    }

    internal static void SetNodePool(uint nodeId, string? poolId)
    {
        if (nodeId == 0) throw new ArgumentException("nodeId must be non-zero", nameof(nodeId));
        var normalized = string.IsNullOrWhiteSpace(poolId) ? "" : poolId.Trim();
        if (normalized.Length > 0) ValidatePoolId(normalized, nameof(poolId));
        if (!SkillsInternals.TryCaller("GameTree.SetNodePool", out _)) return;

        lock (Gate)
        {
            CodeNodePools[nodeId] = normalized;
            _syncDirty = true;
        }
        PushNodePoolNative(nodeId, normalized);
    }

    internal static string? PoolOf(uint nodeId)
    {
        if (nodeId == 0) return null;
        lock (Gate)
        {
            if (CodeNodePools.TryGetValue(nodeId, out var code))
                return code.Length > 0 ? code : null;
        }
        var pt = PoolsTable();
        if (pt != null && pt->PoolNodeOf != null)
        {
            var buf = stackalloc byte[64];
            nuint len = 0;
            if (pt->PoolNodeOf(nodeId, buf, 64, &len) == SkillsNative.Ok && len > 0)
                return Encoding.UTF8.GetString(buf, (int)Math.Min(len, 63));
        }
        if (_clientNodePools.TryGetValue(nodeId, out var synced) && synced.Length > 0)
            return synced;
        return null;
    }

    internal static GamePoolPoints? PoolPoints(EntityId player, string poolId)
    {
        if (string.IsNullOrWhiteSpace(poolId)) return null;
        if (!TalentNet.ServerSide)
        {
            foreach (var p in _clientPools)
                if (string.Equals(p.PoolId, poolId, StringComparison.Ordinal)) return p;
            return null;
        }
        var pool = GetPool(poolId);
        if (pool is null) return null;
        var total = SafeTotal(pool, player);
        var spent = ReadSpent(player, pool.Id);
        return new GamePoolPoints(pool.Id, pool.DisplayName, total, spent, pool.Color);
    }

    internal static IReadOnlyList<GamePoolPoints> AllPoolPoints(EntityId player)
    {
        if (!TalentNet.ServerSide) return _clientPools;
        GameSkillPool[] pools;
        lock (Gate) pools = PoolOrder.Select(r => r.Pool).ToArray();
        if (pools.Length == 0) return [];
        var list = new GamePoolPoints[pools.Length];
        for (var i = 0; i < pools.Length; ++i)
        {
            var pool = pools[i];
            list[i] = new GamePoolPoints(pool.Id, pool.DisplayName, SafeTotal(pool, player), ReadSpent(player, pool.Id), pool.Color);
        }
        return list;
    }

    internal static void RefreshPools(EntityId player = default)
    {
        _syncDirty = true;
        if (!TalentNet.ServerSide) return;
        if (!player.IsNone)
        {
            UpdateTotalsForPlayer(player);
            SyncClientForPlayer(player, force: true);
            return;
        }
        if (!Players.Available) return;
        foreach (var p in Players.All)
        {
            if (!p.InGame || p.Entity.IsNone) continue;
            UpdateTotalsForPlayer(p.Entity);
            SyncClientForPlayer(p.Entity, force: true);
        }
    }

    // ---- client UI queries (used by SkillTreeCanvas in Step 7) ----

    internal static IReadOnlyList<GamePoolPoints> ClientPoolsSnapshot()
    {
        if (Kiln.Client.Available && Kiln.Client.IsHosting)
        {
            var host = TalentNet.HostEntity();
            return host.IsNone ? [] : AllPoolPoints(host);
        }
        return _clientPools;
    }

    internal static GamePoolPoints? ClientPoolForNode(uint nodeId)
    {
        var pid = PoolOf(nodeId);
        if (pid is null) return null;
        foreach (var p in ClientPoolsSnapshot())
            if (string.Equals(p.PoolId, pid, StringComparison.Ordinal)) return p;
        return null;
    }

    internal static (uint NodeId, long AgeMs) ReadHoveredNode()
    {
        var pt = PoolsTable();
        if (pt == null || pt->HoveredNode == null) return (0, -1);
        uint id = 0;
        long age = -1;
        return pt->HoveredNode(&id, &age) == SkillsNative.Ok ? (id, age) : (0, -1);
    }

    // ---- native bridge helpers ----

    private static void PushPoolDefineNative(GameSkillPool pool)
    {
        var pt = PoolsTable();
        if (pt == null || pt->PoolDefine == null) return;
        var idBytes = Encoding.UTF8.GetBytes(pool.Id);
        var nameBytes = Encoding.UTF8.GetBytes(pool.DisplayName);
        fixed (byte* ip = idBytes)
        fixed (byte* np = nameBytes)
        {
            var idStr = new SkillsNative.NativeText { Ptr = ip, Len = (nuint)idBytes.Length };
            var nameStr = new SkillsNative.NativeText { Ptr = np, Len = (nuint)nameBytes.Length };
            pt->PoolDefine(idStr, nameStr);
        }
    }

    private static void PushPoolRemoveNative(string poolId)
    {
        var pt = PoolsTable();
        if (pt == null || pt->PoolRemove == null) return;
        var idBytes = Encoding.UTF8.GetBytes(poolId);
        fixed (byte* ip = idBytes)
            pt->PoolRemove(new SkillsNative.NativeText { Ptr = ip, Len = (nuint)idBytes.Length });
    }

    private static void PushNodePoolNative(uint nodeId, string poolId)
    {
        var pt = PoolsTable();
        if (pt == null || pt->PoolSetNode == null) return;
        var idBytes = Encoding.UTF8.GetBytes(poolId);
        fixed (byte* ip = idBytes)
            pt->PoolSetNode(nodeId, new SkillsNative.NativeText { Ptr = idBytes.Length > 0 ? ip : null, Len = (nuint)idBytes.Length });
    }

    private static void PushTotalNative(EntityId player, string poolId, int total)
    {
        var pt = PoolsTable();
        if (pt == null || pt->PoolSetTotal == null || player.IsNone) return;
        var idBytes = Encoding.UTF8.GetBytes(poolId);
        fixed (byte* ip = idBytes)
            pt->PoolSetTotal(ServerWorld, player.Value, new SkillsNative.NativeText { Ptr = ip, Len = (nuint)idBytes.Length }, Math.Max(0, total));
    }

    private static int ReadSpent(EntityId player, string poolId)
    {
        if (SpentOverrideForTests is { } ov) return ov(player, poolId);
        var pt = PoolsTable();
        if (pt == null || pt->PoolSpent == null || player.IsNone) return 0;
        var idBytes = Encoding.UTF8.GetBytes(poolId);
        int spent = 0;
        fixed (byte* ip = idBytes)
            return pt->PoolSpent(ServerWorld, player.Value, new SkillsNative.NativeText { Ptr = ip, Len = (nuint)idBytes.Length }, &spent) == SkillsNative.Ok
                ? spent
                : 0;
    }

    private static int SafeTotal(GameSkillPool pool, EntityId player)
    {
        try
        {
            return Math.Max(0, pool.TotalFor(player));
        }
        catch (Exception ex)
        {
            SkillsInternals.Warn($"pool \"{pool.Id}\" TotalFor({player}) failed: {ex.Message}");
            return 0;
        }
    }

    private static void RetireMod(ModContext mod)
    {
        List<string> toRemove = [];
        lock (Gate)
        {
            WatchedMods.Remove(mod);
            foreach (var r in PoolOrder.ToArray())
            {
                if (r.Owner != mod) continue;
                PoolOrder.Remove(r);
                PoolById.Remove(r.Pool.Id);
                toRemove.Add(r.Pool.Id);
            }
            if (toRemove.Count > 0) _syncDirty = true;
        }
        foreach (var id in toRemove) PushPoolRemoveNative(id);
    }

    // ---- persistence (Kiln.Saves skillPoolPaid:<characterId>) ----

    internal static string DataKeyOf(Guid character) => character == Guid.Empty ? DataKey : $"{DataKey}:{character:N}";

    private static Guid CharacterOf(Player p)
    {
        try { return p.CharacterId; }
        catch { return Guid.Empty; }
    }

    internal static SavedPoolRecord ToRecord(IEnumerable<SkillsNative.PoolPaid> rows)
    {
        var rec = new SavedPoolRecord();
        foreach (var row in rows)
        {
            var copy = row;
            var key = $"0x{copy.Node:x8}";
            if (!rec.Nodes.TryGetValue(key, out var list)) rec.Nodes[key] = list = [];
            var pid = ReadUtf8(copy.PoolId, 64);
            list.Add(new SavedPoolRow { Discount = copy.Discount, PoolPaid = copy.PoolPaidPoints, PoolId = pid });
        }
        return rec;
    }

    internal static SkillsNative.PoolPaid[] FromRecord(SavedPoolRecord rec)
    {
        var list = new List<SkillsNative.PoolPaid>();
        foreach (var (k, rows) in rec.Nodes)
        {
            var node = GameTree.ParseHex(k);
            if (node == 0) continue;
            foreach (var r in rows.Take(16))
            {
                var item = new SkillsNative.PoolPaid
                {
                    Node = node,
                    Discount = r.Discount is > 0 and <= ushort.MaxValue ? (ushort)r.Discount : (ushort)0,
                    PoolPaidPoints = r.PoolPaid is > 0 and <= ushort.MaxValue ? (ushort)r.PoolPaid : (ushort)0,
                };
                WriteUtf8(r.PoolId ?? "", item.PoolId, 64);
                list.Add(item);
            }
        }
        return list.ToArray();
    }

    private static SkillsNative.PoolPaid[] ReadPaidNative(uint entity)
    {
        var pt = PoolsTable();
        if (pt == null || pt->PoolPaidGet == null) return [];
        uint n = 0;
        pt->PoolPaidGet(ServerWorld, entity, null, 0, &n);
        if (n == 0) return [];
        var buf = new SkillsNative.PoolPaid[n];
        fixed (SkillsNative.PoolPaid* p = buf) pt->PoolPaidGet(ServerWorld, entity, p, n, &n);
        return n < buf.Length ? buf[..(int)n] : buf;
    }

    private static void WritePaidNative(uint entity, SkillsNative.PoolPaid[] rows)
    {
        var pt = PoolsTable();
        if (pt == null || pt->PoolPaidSet == null) return;
        var empty = default(SkillsNative.PoolPaid);
        fixed (SkillsNative.PoolPaid* p = rows)
            pt->PoolPaidSet(ServerWorld, entity, rows.Length > 0 ? p : &empty, (uint)rows.Length);
    }

    private static void Save(ulong steamId, string key, SkillsNative.PoolPaid[] rows)
    {
        if (steamId == 0) return;
        try
        {
            SkillsInternals.RunAs(SkillsInternals.DataOwner, () =>
            {
                if (rows.Length > 0) PlayerData.Set(steamId, key, ToRecord(rows));
                else if (PlayerData.Contains(steamId, key)) PlayerData.Remove(steamId, key);
            });
        }
        catch (Exception ex)
        {
            SkillsInternals.Warn($"skill pool record of steam {steamId} not saved: {ex.Message}");
        }
    }

    private static bool TryLoad(Player p, string key, bool last, out SkillsNative.PoolPaid[] rows)
    {
        rows = [];
        try
        {
            rows = SkillsInternals.RunAs(SkillsInternals.DataOwner, () =>
                p.SteamId != 0 && PlayerData.TryGet<SavedPoolRecord>(p.SteamId, key, out var rec) ? FromRecord(rec) : []);
            return true;
        }
        catch (Exception ex) when (!last && ex is InvalidOperationException or KilnUnavailableException)
        {
            return false;
        }
        catch (Exception ex) when (ex is InvalidOperationException or KilnUnavailableException or ArgumentException or InvalidDataException)
        {
            SkillsInternals.Warn($"skill pool record of {p.Name}: {ex.Message}; counting nodes as game points");
            return true;
        }
    }

    private static void Joined(Player p)
    {
        var key = DataKeyOf(CharacterOf(p));
        (ulong Steam, string Key) before;
        bool stale;
        lock (Gate) stale = Owners.TryGetValue(p.Entity.Value, out before) && before != (p.SteamId, key);
        if (stale) Save(before.Steam, before.Key, ReadPaidNative(p.Entity.Value));
        lock (Gate) Pending.Remove(p.Entity.Value);
        if (!TryLoad(p, key, last: false, out var rows))
        {
            lock (Gate) Pending[p.Entity.Value] = (p, key, 0);
            return;
        }
        Give(p, key, rows);
    }

    private static void Give(Player p, string key, SkillsNative.PoolPaid[] rows)
    {
        WritePaidNative(p.Entity.Value, rows);
        lock (Gate)
        {
            Owners[p.Entity.Value] = (p.SteamId, key);
            LastClientSyncHash.Remove(p.Entity.Value);
        }
        UpdateTotalsForPlayer(p.Entity);
        if (rows.Length > 0)
            SkillsInternals.Info($"player {p.Name} ({p.Entity}): loaded {rows.Length} named-pool skill level(s) ({rows.Sum(r => r.Discount)} vanilla point(s) discounted)");
    }

    private static void Left(Player p)
    {
        (ulong Steam, string Key) owner;
        lock (Gate)
        {
            Pending.Remove(p.Entity.Value);
            LastTotals.Remove(p.Entity.Value);
            LastClientSyncHash.Remove(p.Entity.Value);
            OverBudgetLogged.RemoveWhere(x => x.Entity == p.Entity.Value);
            if (!Owners.TryGetValue(p.Entity.Value, out owner) || owner.Steam != p.SteamId) return;
            Owners.Remove(p.Entity.Value);
        }
        Save(owner.Steam, owner.Key, ReadPaidNative(p.Entity.Value));
        ForgetNative(p.Entity.Value);
    }

    private static void ForgetNative(uint entity)
    {
        var pt = PoolsTable();
        if (pt != null && pt->PoolForget != null) pt->PoolForget(ServerWorld, entity);
    }

    private static void SaveAll()
    {
        KeyValuePair<uint, (ulong Steam, string Key)>[] owners;
        lock (Gate) owners = Owners.ToArray();
        foreach (var (entity, o) in owners) Save(o.Steam, o.Key, ReadPaidNative(entity));
    }

    private static void Saving(WorldSavingEvent e)
    {
        SaveAll();
        if (e.Reason != SaveReason.Shutdown) return;
        uint[] entities;
        lock (Gate)
        {
            entities = [.. Owners.Keys];
            Owners.Clear();
            Pending.Clear();
            LastTotals.Clear();
            LastClientSyncHash.Clear();
            OverBudgetLogged.Clear();
        }
        foreach (var entity in entities) ForgetNative(entity);
    }

    // ---- server tick ----

    internal static void TickServer()
    {
        if (Pending.Count > 0) RetryPending();
        var dirty = _syncDirty;
        _syncDirty = false;
        var pt = PoolsTable();
        var seqChanged = false;
        if (pt != null && pt->PoolSeq != null)
        {
            var seq = pt->PoolSeq();
            if (seq != _savedSeq)
            {
                _savedSeq = seq;
                seqChanged = true;
                SaveAll();
            }
        }
        if (++_ticks % 25 != 0 && !dirty && !seqChanged) return;
        if (!Players.Available) return;
        foreach (var p in Players.All)
        {
            if (!p.InGame || p.Entity.IsNone) continue;
            var changed = UpdateTotalsForPlayer(p.Entity);
            SyncClientForPlayer(p.Entity, force: dirty || seqChanged || changed);
        }
    }

    private static void RetryPending()
    {
        KeyValuePair<uint, (Player Player, string Key, int Steps)>[] pending;
        lock (Gate) pending = Pending.ToArray();
        foreach (var (entity, (p, key, steps)) in pending)
        {
            var last = steps + 1 >= PendingSteps;
            if (!TryLoad(p, key, last, out var rows))
            {
                lock (Gate) Pending[entity] = (p, key, steps + 1);
                continue;
            }
            lock (Gate) Pending.Remove(entity);
            Give(p, key, rows);
        }
    }

    private static bool UpdateTotalsForPlayer(EntityId player)
    {
        GameSkillPool[] pools;
        lock (Gate) pools = PoolOrder.Select(r => r.Pool).ToArray();
        if (pools.Length == 0) return false;
        var anyChanged = false;
        Dictionary<string, int> prev;
        lock (Gate)
        {
            if (!LastTotals.TryGetValue(player.Value, out prev!))
                LastTotals[player.Value] = prev = new(StringComparer.Ordinal);
        }
        foreach (var pool in pools)
        {
            var total = SafeTotal(pool, player);
            bool changed;
            lock (Gate)
            {
                changed = !prev.TryGetValue(pool.Id, out var old) || old != total;
                if (changed) prev[pool.Id] = total;
            }
            if (changed)
            {
                PushTotalNative(player, pool.Id, total);
                anyChanged = true;
            }
            var spent = ReadSpent(player, pool.Id);
            if (spent > total)
            {
                bool shouldLog;
                lock (Gate) shouldLog = OverBudgetLogged.Add((player.Value, pool.Id));
                if (shouldLog)
                    SkillsInternals.Warn($"player entity {player} spends {spent} of {total} points in pool \"{pool.Id}\" ({pool.DisplayName}); " +
                                         "existing skills stay learned and further unlocks in this pool are blocked until points increase or the tree is respecced");
            }
            else
            {
                lock (Gate) OverBudgetLogged.Remove((player.Value, pool.Id));
            }
        }
        return anyChanged;
    }

    private static Dictionary<string, string> CollectNodePoolsSnapshot()
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        var t = SkillsNative.T;
        if (t != null)
        {
            var text = SkillsNative.Text((b, c, l) => t->Definitions((byte*)b, c, (nuint*)l), out _);
            if (JsonNode.Parse(text) is JsonArray arr)
            {
                foreach (var item in arr.OfType<JsonObject>())
                {
                    if (item["pool"]?.GetValue<string>() is not { } p) continue;
                    var idHex = (item["edit"] ?? item["id"])?.GetValue<string>();
                    if (string.IsNullOrEmpty(idHex)) continue;
                    if (p.Length == 0) map.Remove(idHex);
                    else map[idHex] = p;
                }
            }
        }
        lock (Gate)
        {
            foreach (var (nodeId, pid) in CodeNodePools)
            {
                var k = $"0x{nodeId:x8}";
                if (pid.Length == 0) map.Remove(k);
                else map[k] = pid;
            }
        }
        return map;
    }

    private static void SyncClientForPlayer(EntityId player, bool force)
    {
        if (!Network.Available) return;
        if (Network.PeerOf(player) is not { State: NetPeerState.Ready } peer ||
            !peer.HasChannel(TalentNet.ChannelName) ||
            !peer.Properties.TryGetValue(GameTreeGate.KeyPools, out var pv) || pv != "1")
            return;

        var points = AllPoolPoints(player);
        var nodePools = CollectNodePoolsSnapshot();
        var paid = ReadPaidNative(player.Value);
        var totalDiscount = 0;
        foreach (var row in paid) totalDiscount += row.Discount;

        var entries = new List<GamePoolClientEntry>(points.Count);
        var sig = new StringBuilder();
        sig.Append(totalDiscount).Append('|');
        foreach (var pt in points)
        {
            var hex = pt.Color is { } c ? GameNodeDefinition.ColorJson(c) : null;
            entries.Add(new GamePoolClientEntry(pt.PoolId, pt.DisplayName, pt.Total, pt.Spent, hex));
            sig.Append(pt.PoolId).Append('=').Append(pt.Spent).Append('/').Append(pt.Total).Append(';');
        }
        sig.Append('|').Append(nodePools.Count);
        var sigText = sig.ToString();
        lock (Gate)
        {
            if (!force && LastClientSyncHash.TryGetValue(player.Value, out var old) && old == sigText) return;
            LastClientSyncHash[player.Value] = sigText;
        }
        TalentNet.SendPools(player, new GamePoolsStateMessage(entries, nodePools, totalDiscount));
    }

    // ---- remote client ----

    internal static void OnClientMessage(GamePoolsStateMessage m)
    {
        if (Kiln.Client.Available && Kiln.Client.IsHosting) return;
        var list = new GamePoolPoints[m.Pools.Count];
        var nativeRows = new SkillsNative.ClientPool[m.Pools.Count];
        for (var i = 0; i < m.Pools.Count; ++i)
        {
            var e = m.Pools[i];
            list[i] = new GamePoolPoints(e.PoolId, string.IsNullOrWhiteSpace(e.DisplayName) ? e.PoolId : e.DisplayName,
                e.Total, e.Spent, ParseColorHex(e.ColorHex));
            var nr = new SkillsNative.ClientPool { Total = e.Total, Spent = e.Spent };
            WriteUtf8(e.PoolId, nr.PoolId, 64);
            WriteUtf8(list[i].DisplayName, nr.DisplayName, 64);
            nativeRows[i] = nr;
        }
        var nodeMap = new Dictionary<uint, string>();
        foreach (var (k, v) in m.NodePools)
        {
            var id = GameTree.ParseHex(k);
            if (id != 0 && !string.IsNullOrWhiteSpace(v)) nodeMap[id] = v;
        }
        _clientPools = list;
        _clientNodePools = nodeMap;
        if (list.Length > 0) SkillTreeCanvas.EnsureDrawing();
        var pt = PoolsTable();
        if (pt != null && pt->PoolClientSet != null)
        {
            var empty = default(SkillsNative.ClientPool);
            fixed (SkillsNative.ClientPool* p = nativeRows)
                pt->PoolClientSet(nativeRows.Length > 0 ? p : &empty, (uint)nativeRows.Length, Math.Max(0, m.TotalDiscount));
        }
    }

    internal static void ForgetClientSide()
    {
        _clientPools = [];
        _clientNodePools = new();
        var pt = PoolsTable();
        if (pt != null && pt->PoolClientSet != null) pt->PoolClientSet(null, 0, 0);
    }

    internal static Color? ParseColorHex(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex) || hex[0] != '#') return null;
        if (hex.Length == 7 &&
            byte.TryParse(hex.AsSpan(1, 2), System.Globalization.NumberStyles.HexNumber, null, out var r) &&
            byte.TryParse(hex.AsSpan(3, 2), System.Globalization.NumberStyles.HexNumber, null, out var g) &&
            byte.TryParse(hex.AsSpan(5, 2), System.Globalization.NumberStyles.HexNumber, null, out var b))
            return new Color(r, g, b);
        if (hex.Length == 9 &&
            byte.TryParse(hex.AsSpan(1, 2), System.Globalization.NumberStyles.HexNumber, null, out r) &&
            byte.TryParse(hex.AsSpan(3, 2), System.Globalization.NumberStyles.HexNumber, null, out g) &&
            byte.TryParse(hex.AsSpan(5, 2), System.Globalization.NumberStyles.HexNumber, null, out b) &&
            byte.TryParse(hex.AsSpan(7, 2), System.Globalization.NumberStyles.HexNumber, null, out var a))
            return new Color(r, g, b, a);
        return null;
    }

    private static string ReadUtf8(byte* p, int max)
    {
        var n = 0;
        while (n < max && p[n] != 0) n++;
        return Encoding.UTF8.GetString(p, n);
    }

    private static void WriteUtf8(string text, byte* dst, int cap)
    {
        if (dst == null || cap <= 0) return;
        var bytes = Encoding.UTF8.GetBytes(text);
        var n = Math.Min(bytes.Length, cap - 1);
        while (n > 0 && n < bytes.Length && (bytes[n] & 0xC0) == 0x80) n--;
        for (var i = 0; i < n; ++i) dst[i] = bytes[i];
        dst[n] = 0;
    }

    internal static void ResetForTests()
    {
        lock (Gate)
        {
            PoolOrder.Clear();
            PoolById.Clear();
            CodeNodePools.Clear();
            WatchedMods.Clear();
            Owners.Clear();
            Pending.Clear();
            LastTotals.Clear();
            LastClientSyncHash.Clear();
            OverBudgetLogged.Clear();
        }
        _clientPools = [];
        _clientNodePools = new();
        _savedSeq = ulong.MaxValue;
        _ticks = 0;
        _started = false;
        _syncDirty = false;
        SpentOverrideForTests = null;
    }
}

public static unsafe partial class GameTree
{
    /// <summary>Defines or updates a named point pool for game-tree nodes (e.g. a second skill-point currency whose
    /// per-player total is computed from code). Nodes assigned to this pool via <c>skills/*.json</c> (<c>"pool"</c>),
    /// <see cref="GameNodeDefinition.Pool"/>, <see cref="GameNodeEdit.Pool"/>, or <see cref="SetNodePool"/> spend and
    /// refund points in this pool independently from vanilla skill points. Automatically removed when the calling mod
    /// unloads (existing learned skills stay learned and discounted so players never lose skills). Since 1.0
    /// (kiln#393).</summary>
    public static void DefinePool(GameSkillPool pool) => GameSkillPoolsRuntime.DefinePool(pool);

    /// <summary>Removes a named point pool definition. Existing player unlocks paid from this pool remain learned and
    /// discounted at join checks so removing a pool never resets a character's tree. Since 1.0 (kiln#393).</summary>
    public static bool RemovePool(string poolId) => GameSkillPoolsRuntime.RemovePool(poolId);

    /// <summary>All currently defined named game-tree point pools. Since 1.0 (kiln#393).</summary>
    public static IReadOnlyList<GameSkillPool> Pools => GameSkillPoolsRuntime.Pools;

    /// <summary>Looks up a defined named point pool by <paramref name="poolId"/>, or null if absent. Since 1.0
    /// (kiln#393).</summary>
    public static GameSkillPool? GetPool(string poolId) => GameSkillPoolsRuntime.GetPool(poolId);

    /// <summary>Assigns a game-tree node (game's own or Kiln/shadow) to a named point pool from code, overriding any
    /// file-level <c>"pool"</c>. Pass <c>null</c> or <c>""</c> to return the node to vanilla game skill points. Since
    /// 1.0 (kiln#393).</summary>
    public static void SetNodePool(uint nodeId, string? poolId) => GameSkillPoolsRuntime.SetNodePool(nodeId, poolId);

    /// <summary>Returns the named point pool id assigned to <paramref name="nodeId"/>, or null when it uses vanilla
    /// game skill points. Since 1.0 (kiln#393).</summary>
    public static string? PoolOf(uint nodeId) => GameSkillPoolsRuntime.PoolOf(nodeId);

    /// <summary>Returns <paramref name="player"/>'s current budget and spent points in <paramref name="poolId"/>, or
    /// null when that pool is not defined. Since 1.0 (kiln#393).</summary>
    public static GamePoolPoints? PoolPoints(EntityId player, string poolId) => GameSkillPoolsRuntime.PoolPoints(player, poolId);

    /// <summary>Returns <paramref name="player"/>'s current budget and spent points across every defined named pool.
    /// Since 1.0 (kiln#393).</summary>
    public static IReadOnlyList<GamePoolPoints> AllPoolPoints(EntityId player) => GameSkillPoolsRuntime.AllPoolPoints(player);

    /// <summary>Recomputes named pool totals for <paramref name="player"/> (or every in-game player when
    /// <see cref="EntityId.None"/>) and pushes updated totals to Kiln 1.0 clients right away. Since 1.0
    /// (kiln#393).</summary>
    public static void RefreshPools(EntityId player = default) => GameSkillPoolsRuntime.RefreshPools(player);
}
