// SPDX-License-Identifier: MIT
// Self-contained bot-runnable lab probe for Part 1 (joint-attached creature hit shapes).
//
// Auto-runs on a server once a player or lab bot joins (no human-typed admin command required), spawning
// `hitshape-dummy` (24 hit shapes across 15 joints, 0 attachment slots, initial scale 1.5) and `plain-dummy`
// (same model, no hitShapes), and verifies:
//   1. All 24 shapes compile & bind with 0 slots; initially enabled parts active, `claw_r` disabled, child scale == 1.5.
//   2. Live animation pose tracking (`Bend` locomotion state moves child hit-shape world positions via anim/ExportJoints).
//   3. Baseline plain creature takes normal damage (`HitShapeName == null, HitShapeDamageFactor == 1.0`).
//   4. Per-shape DamageFactor (head 2.0x, shell 0.25x), event metadata on Hurt / Knockback / Damaged, and single-hit
//      multi-part deduplication (overlapping blast keeps highest-damage head 2.0x; hook override preserves head on Damaged).
//   5. 0.0x damageFactor: 0 damage with no EntityHurtEvent hook; fires EntityHurtEvent (OriginalAmount=0) with hook and
//      honors hook override (Amount=17).
//   6. Runtime toggle by shared name ("shell" -> 3 parts) and distinct name ("claw_r" enabled on demand).
//   7. Runtime scale change (1.5 -> 2.5) + same-step toggle-off ("guard" stays OFF while "head" rebuilds at higher Y).
//   8. Live Faction sync on taming (Faction.PlayerAlly propagates to children; player-owned blast spares tamed dummy).
//   9. Teleport (+30 m X) moves all child colliders with the parent.
//  10. Death cleanup: killing parent despawns all child collider entities and clears CreatureHitShapes.Get.
//
// Also registers interactive `/hitshapes run | inspect | toggle | state | scale | override` commands.
using Kiln;

namespace HitShapesLab;

public sealed class HitShapesLabMod : Mod
{
    private const string Tag = "hit-shapes-lab";

    private int? _overrideAmount;
    private bool _waiting;
    private bool _autoStarted;
    private int _pass, _fail;

    private readonly List<IDisposable> _subs = [];
    private IDisposable? _hurtSub;
    private readonly List<EntityHurtEvent> _hurts = [];
    private readonly List<EntityKnockbackEvent> _kbs = [];
    private readonly List<EntityDamagedEvent> _damaged = [];
    private readonly List<EntityId> _spawned = [];

    public override void OnLoad()
    {
        SubscribeHurt();

        _subs.Add(Events.On<EntityKnockbackEvent>(e =>
        {
            _kbs.Add(e);
            if (e.HitShapeName != null || e.HitShapeDamageFactor != 1f)
                Log.Info($"[{Tag}] KB target={e.Target.Value} part={e.Part.Value} shape={e.HitShapeName ?? "<none>"} factor={e.HitShapeDamageFactor:F2}");
        }));

        _subs.Add(Events.On<EntityDamagedEvent>(e =>
        {
            _damaged.Add(e);
            if (e.HitShapeName != null || e.HitShapeDamageFactor != 1f)
                Log.Info($"[{Tag}] DAMAGED target={e.Target.Value} root={e.RootTarget.Value} shape={e.HitShapeName ?? "<none>"} " +
                         $"factor={e.HitShapeDamageFactor:F2} amt={e.Amount}");
        }));

        Commands.Register("hitshapes", OnCommand,
            usage: "run | inspect <id> | toggle <id> <name> <on|off> | state <id> <name> | scale <id> <factor> | override <amount|off>",
            description: "Inspect, toggle, scale, or run automated checks on custom creature hit shapes");

        _subs.Add(Events.On<ServerStartedEvent>(_ => StartAutoWait()));
        if (Mods.Side == ModSide.Server || Lifecycle.IsServerRunning)
            StartAutoWait();
    }

    private void StartAutoWait()
    {
        if (_waiting || _autoStarted) return;
        _waiting = true;
        _ = WaitForPlayerAndRunAsync();
    }

    public override void OnUnload()
    {
        _hurtSub?.Dispose();
        _hurtSub = null;
        foreach (var s in _subs) s.Dispose();
        _subs.Clear();
        CleanupSpawned();
    }

    private void SubscribeHurt()
    {
        if (_hurtSub != null) return;
        _hurtSub = Events.On<EntityHurtEvent>(e =>
        {
            _hurts.Add(e);
            Log.Info($"[{Tag}] HURT target={e.Target.Value} part={e.Part.Value} shape={e.HitShapeName ?? "<none>"} " +
                     $"factor={e.HitShapeDamageFactor:F2} orig={e.OriginalAmount} amt={e.Amount}");
            if (_overrideAmount is { } forced && e.HitShapeName != null)
            {
                e.Amount = forced;
                Log.Info($"[{Tag}] HURT hook overrode amount -> {e.Amount}");
            }
        });
    }

    private void UnsubscribeHurt()
    {
        _hurtSub?.Dispose();
        _hurtSub = null;
    }

    private void Check(bool ok, string what)
    {
        if (ok) _pass++;
        else _fail++;
        Log.Info($"{Tag}: {(ok ? "PASS" : "FAIL")} {what}");
    }

    private async Task Steps(int n)
    {
        for (var i = 0; i < n; i++) await Context.Scheduler.NextTick();
    }

    private static EntityId FindFirstPlayer()
    {
        foreach (var p in Players.All)
            if (p.InGame && !p.Entity.IsNone && World.Position(p.Entity) is not null)
                return p.Entity;
        return EntityId.None;
    }

    private async Task WaitForPlayerAndRunAsync()
    {
        try
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (sw.Elapsed.TotalSeconds < 300)
            {
                if (_autoStarted) return;
                if (Lifecycle.IsServerRunning && Spawn.WorldRunning && !FindFirstPlayer().IsNone)
                {
                    _autoStarted = true;
                    await Steps(180);  // let player/bot settle for ~3 s
                    var player = FindFirstPlayer();
                    if (!player.IsNone) await RunAutomatedTrialAsync(player);
                    return;
                }
                await Steps(30);
            }
        }
        catch (Exception ex)
        {
            Log.Info($"{Tag}: FAIL WaitForPlayerAndRunAsync threw: {ex}");
        }
    }

    private async Task RunAutomatedTrialAsync(EntityId player)
    {
        _pass = 0;
        _fail = 0;
        _overrideAmount = null;
        SubscribeHurt();
        Log.Info($"{Tag}: starting automated live trial with player {player.Value}");
        try
        {
            var dummyHandle = Blocks.Find("hitshape-dummy", "hit-shapes-lab") as CreatureHandle;
            var plainHandle = Blocks.Find("plain-dummy", "hit-shapes-lab") as CreatureHandle;
            Check(dummyHandle != null && plainHandle != null,
                "both hitshape-dummy and plain-dummy blocks compiled (run build-assets.py first if missing)");
            if (dummyHandle == null || plainHandle == null) return;

            Check(dummyHandle.HitShapes.Count == 24 && dummyHandle.AttachmentPoints.Count == 0,
                $"hitshape-dummy has 24 hit shapes and 0 attachment points (shapes={dummyHandle.HitShapes.Count})");

            if (World.Position(player) is not { } pPos)
            {
                Check(false, "player position available");
                return;
            }

            var dummyPos = new WorldPosition(pPos.X + 8.0, pPos.Y + 0.2, pPos.Z);
            var plainPos = new WorldPosition(pPos.X - 8.0, pPos.Y + 0.2, pPos.Z);
            var dummy = await dummyHandle.Spawn(dummyPos);
            await Context.Scheduler.NextTick();
            var plain = await plainHandle.Spawn(plainPos);
            await Context.Scheduler.NextTick();
            _spawned.Add(dummy);
            _spawned.Add(plain);

            await Steps(20);  // let child colliders spawn, first_sync toggle 0 -> 1, and anim/ExportJoints run

            // 1. Inspect parts: 24 shapes -> 24 child parts (head's sphere and box differ in HitShapeKind), initial scale 1.5, claw_r disabled.
            var parts = CreatureHitShapes.Get(dummy);
            var headPart = parts.FirstOrDefault(p => p.Name == "head");
            var guardPart = parts.FirstOrDefault(p => p.Name == "guard");
            var clawPart = parts.FirstOrDefault(p => p.Name == "claw_r");
            var shellParts = parts.Where(p => p.Name == "shell").ToList();
            Check(parts.Count == 24 && headPart != null && guardPart != null && clawPart != null && shellParts.Count == 3,
                $"child hit-shape parts bound (count={parts.Count}, shell={shellParts.Count})");
            if (headPart == null || guardPart == null || clawPart == null) return;

            Check(headPart.Enabled && headPart.Active && guardPart.Enabled && guardPart.Active,
                $"initially enabled shapes are active (head={headPart.Active}, guard={guardPart.Active})");
            Check(!clawPart.Enabled && !clawPart.Active,
                $"initially disabled claw_r starts inactive (enabled={clawPart.Enabled}, active={clawPart.Active})");
            Check(CreatureHitShapes.Get(plain).Count == 0, "plain-dummy has 0 custom hit shapes");

            // 1b. Child entities are internal colliders: must NOT pollute Spawn.Tracked or Creatures.Near!
            var partSet = parts.Select(p => p.PartEntity).ToHashSet();
            var trackedLeak = Spawn.Tracked.Count(t => partSet.Contains(t.Entity));
            var nearLeak = Creatures.Near(dummyPos, 20.0).Count(e => partSet.Contains(e));
            Check(trackedLeak == 0 && nearLeak == 0,
                $"child hit-shape entities excluded from Spawn.Tracked and Creatures.Near (trackedLeak={trackedLeak}, nearLeak={nearLeak})");

            // Check child scale == 1.5 (initial scale != 1.0 propagated to CurrentTransform)
            var headTfBytes = World.ReadBytes(headPart.PartEntity, "CurrentTransform");
            var childScaleX = headTfBytes != null && headTfBytes.Length >= 52 ? BitConverter.ToSingle(headTfBytes, 40) : 0f;
            Check(MathF.Abs(childScaleX - 1.5f) < 0.05f,
                $"initial scale 1.5 propagated to child CurrentTransform (scaleX={childScaleX:F2})");

            // 2. Animation pose tracking: switch to Bend state and verify head child position moves!
            var headIdlePos = World.Position(headPart.PartEntity);
            AnimationLease? bendLease = null;
            if (dummyHandle.States.TryGetValue("bend", out var bendId))
            {
                var req = ActorAnimations.OverrideLocomotionStates(dummy, bendId, bendId, priority: 10);
                bendLease = req.Lease;
            }
            await Steps(30);
            var headBendPos = World.Position(headPart.PartEntity);
            if (bendLease != null) ActorAnimations.Release(bendLease);
            await Steps(20);
            var movedDist = headIdlePos is { } a && headBendPos is { } b ? a.DistanceTo(b) : 0.0;
            Check(movedDist > 0.05, $"anim/ExportJoints moves child hit shape during Bend clip (delta={movedDist:F3} m)");

            // Helper: fire a controlled blast owned by player and collect events for target.
            async Task<(List<EntityHurtEvent> Hurts, List<EntityKnockbackEvent> Kbs, List<EntityDamagedEvent> Dmg, int HealthDelta)>
                FireBlastAsync(EntityId target, WorldPosition at, float radius, int bluntDamage = 100)
            {
                var before = Combat.GetHealth(target)?.Current ?? 0;
                _hurts.Clear();
                _kbs.Clear();
                _damaged.Clear();
                _ = await Explosions.Explode(at, new ExplosionSpec
                {
                    Owner = player,
                    Radius = radius,
                    ExactRadius = true,
                    Damage = new DamageSetup { Blunt = bluntDamage },
                    Look = ExplosionLook.Tnt,
                    Reaction = HitReaction.Medium,
                    PushBack = PushBack.Small,
                });
                await Context.Scheduler.NextTick();
                await Steps(10);
                var after = Combat.GetHealth(target)?.Current ?? 0;
                return (
                    _hurts.Where(h => h.Target == target).ToList(),
                    _kbs.Where(k => k.Target == target).ToList(),
                    _damaged.Where(d => d.RootTarget == target || d.Target == target).ToList(),
                    before - after);
            }

            // 3. Baseline plain creature (no hitShapes): HitShapeName null, factor 1.0
            var plainHit = await FireBlastAsync(plain, plainPos with { Y = plainPos.Y + 1.0 }, 1.5f, 100);
            var baseDmg = plainHit.Dmg.FirstOrDefault()?.Amount ?? 0;
            Check(plainHit.Hurts.Count == 1 && plainHit.Dmg.Count == 1 && baseDmg > 0 &&
                  plainHit.Hurts[0].HitShapeName == null && plainHit.Hurts[0].HitShapeDamageFactor == 1f &&
                  plainHit.Dmg[0].HitShapeName == null && plainHit.Dmg[0].HitShapeDamageFactor == 1f,
                $"plain-dummy baseline unchanged (amt={baseDmg}, hurts={plainHit.Hurts.Count}, dmg={plainHit.Dmg.Count})");

            // 4a. Overlapping blast across whole hitshape-dummy: single hit (NO double damage!), head (2.0x) wins!
            var headPosNow = World.Position(headPart.PartEntity) ?? dummyPos;
            var multiHit = await FireBlastAsync(dummy, dummyPos with { Y = dummyPos.Y + 1.5 }, 4.5f, 100);
            var headAmt = multiHit.Dmg.FirstOrDefault()?.Amount ?? 0;
            Check(multiHit.Hurts.Count == 1 && multiHit.Dmg.Count == 1 &&
                  multiHit.Hurts[0].HitShapeName == "head" && MathF.Abs(multiHit.Hurts[0].HitShapeDamageFactor - 2.0f) < 0.01f &&
                  multiHit.Dmg[0].HitShapeName == "head" && MathF.Abs(multiHit.Dmg[0].HitShapeDamageFactor - 2.0f) < 0.01f &&
                  baseDmg > 0 && Math.Abs(headAmt - baseDmg * 2) <= 2,
                $"multi-part blast deduplicates to 1 hit on head 2.0x (amt={headAmt}, base={baseDmg}, hurts={multiHit.Hurts.Count}, dmg={multiHit.Dmg.Count})");
            Check(multiHit.Kbs.Any(k => k.HitShapeName == "head" && MathF.Abs(k.HitShapeDamageFactor - 2.0f) < 0.01f),
                $"EntityKnockbackEvent carries HitShapeName=head, factor=2.0 (kbs={multiHit.Kbs.Count})");

            // 4b. Multi-part hook override (equalizes group members): Damaged MUST still report leader "head"!
            _overrideAmount = 123;
            var overrideMulti = await FireBlastAsync(dummy, dummyPos with { Y = dummyPos.Y + 1.5 }, 4.5f, 100);
            _overrideAmount = null;
            Check(overrideMulti.Dmg.Count == 1 && overrideMulti.Dmg[0].Amount == 123 &&
                  overrideMulti.Dmg[0].HitShapeName == "head" && MathF.Abs(overrideMulti.Dmg[0].HitShapeDamageFactor - 2.0f) < 0.01f,
                $"multi-part hook override preserves leader head on EntityDamagedEvent (amt={overrideMulti.Dmg.FirstOrDefault()?.Amount}, shape={overrideMulti.Dmg.FirstOrDefault()?.HitShapeName})");

            // 4c. Toggle everything except "shell" off -> hit shell (0.25x)!
            var allNames = parts.Select(p => p.Name).Where(n => !string.IsNullOrEmpty(n)).Distinct().ToList();
            foreach (var nm in allNames)
                if (nm != "shell") CreatureHitShapes.SetEnabled(dummy, nm!, false);
            await Steps(5);
            var shellPos = World.Position(shellParts[0].PartEntity) ?? dummyPos;
            var shellHit = await FireBlastAsync(dummy, shellPos, 0.75f, 100);
            var shellAmt = shellHit.Dmg.FirstOrDefault()?.Amount ?? 0;
            Check(shellHit.Hurts.Count == 1 && shellHit.Dmg.Count == 1 &&
                  shellHit.Hurts[0].HitShapeName == "shell" && MathF.Abs(shellHit.Hurts[0].HitShapeDamageFactor - 0.25f) < 0.01f &&
                  baseDmg > 0 && Math.Abs(shellAmt - Math.Round(baseDmg * 0.25)) <= 2,
                $"shell hit scales to 0.25x (amt={shellAmt}, expected~{Math.Round(baseDmg * 0.25)})");

            // 5. 0.0x damageFactor: isolate "guard" (0.0x)
            var shellMatched = CreatureHitShapes.SetEnabled(dummy, "shell", false);
            CreatureHitShapes.SetEnabled(dummy, "guard", true);
            await Steps(5);
            Check(shellMatched == 3 && CreatureHitShapes.IsEnabled(dummy, "shell") == false,
                $"shared name 'shell' disabled all 3 parts (matched={shellMatched})");

            // 5a. Without EntityHurtEvent hook: 0x deals 0 damage!
            UnsubscribeHurt();
            await Steps(3);
            var guardPos = World.Position(guardPart.PartEntity) ?? dummyPos;
            var zeroNoHook = await FireBlastAsync(dummy, guardPos, 0.75f, 100);
            Check(zeroNoHook.HealthDelta == 0,
                $"0.0x damageFactor without EntityHurtEvent hook deals 0 damage (delta={zeroNoHook.HealthDelta})");

            // 5b. With EntityHurtEvent hook: fires with OriginalAmount=0, override to 17 lands!
            SubscribeHurt();
            await Steps(3);
            _overrideAmount = 17;
            var zeroWithHook = await FireBlastAsync(dummy, guardPos, 0.75f, 100);
            _overrideAmount = null;
            Check(zeroWithHook.Hurts.Count == 1 && zeroWithHook.Hurts[0].HitShapeName == "guard" &&
                  zeroWithHook.Hurts[0].HitShapeDamageFactor == 0f && zeroWithHook.Hurts[0].OriginalAmount == 0 &&
                  zeroWithHook.Dmg.Count == 1 && zeroWithHook.Dmg[0].Amount == 17,
                $"0.0x with EntityHurtEvent hook fires (orig=0) and honors override -> 17 (hurts={zeroWithHook.Hurts.Count}, dmg={zeroWithHook.Dmg.FirstOrDefault()?.Amount})");

            // 5c. Disabling guard (all shapes now disabled) must stop hits completely — proves ServerToggleState=0 removes
            //     the child Jolt collider AND parent root Combat collider was really stripped!
            CreatureHitShapes.SetEnabled(dummy, "guard", false);
            await Steps(5);
            var allOffHit = await FireBlastAsync(dummy, dummyPos with { Y = dummyPos.Y + 1.5 }, 4.5f, 100);
            Check(allOffHit.Hurts.Count == 0 && allOffHit.Dmg.Count == 0 && allOffHit.HealthDelta == 0,
                $"disabling all hit shapes yields 0 hits and proves parent root Combat collider was stripped (hurts={allOffHit.Hurts.Count}, delta={allOffHit.HealthDelta})");

            // 6. Enable initially-disabled claw_r -> active and hittable
            var clawMatched = CreatureHitShapes.SetEnabled(dummy, "claw_r", true);
            await Steps(5);
            var clawState = CreatureHitShapes.Get(dummy).First(p => p.Name == "claw_r");
            Check(clawMatched == 1 && clawState.Enabled && clawState.Active,
                $"initially disabled claw_r enabled at runtime (active={clawState.Active})");

            // 7. Runtime scale change (1.5 -> 2.5) + same-step toggle-off ("claw_r" OFF, "head" ON):
            //    toggle-off MUST win and stay OFF, while head rebuilds at scale 2.5, higher Y, and takes a hit!
            CreatureHitShapes.SetEnabled(dummy, "head", true);
            await Steps(5);
            var headYAt15 = World.Position(headPart.PartEntity)?.Y ?? 0.0;
            Creatures.Of(dummy).Scale = 2.5f;
            CreatureHitShapes.SetEnabled(dummy, "claw_r", false);  // same step as scale change!
            await Steps(10);
            var afterScale = CreatureHitShapes.Get(dummy);
            var headAfter = afterScale.First(p => p.Name == "head");
            var clawAfter = afterScale.First(p => p.Name == "claw_r");
            var headAfterPos = World.Position(headPart.PartEntity);
            var headYAt25 = headAfterPos?.Y ?? 0.0;
            var headAfterTf = World.ReadBytes(headPart.PartEntity, "CurrentTransform");
            var headScale25 = headAfterTf != null && headAfterTf.Length >= 52 ? BitConverter.ToSingle(headAfterTf, 40) : 0f;
            var scaledHit = await FireBlastAsync(dummy, headAfterPos ?? dummyPos, 1.2f, 100);
            Check(headAfter.Enabled && headAfter.Active && headYAt25 > headYAt15 + 0.5 && MathF.Abs(headScale25 - 2.5f) < 0.05f &&
                  scaledHit.Hurts.Count == 1 && scaledHit.Hurts[0].HitShapeName == "head",
                $"runtime scale 1.5 -> 2.5 rebuilt head at scale {headScale25:F2}, Y {headYAt15:F2} -> {headYAt25:F2}, and kept it hittable (hurts={scaledHit.Hurts.Count})");
            Check(!clawAfter.Enabled && !clawAfter.Active,
                $"same-step toggle-off during scale change won and stayed OFF (enabled={clawAfter.Enabled}, active={clawAfter.Active})");

            // 8. Faction / Taming live sync: switch dummy to PlayerAlly -> children get PlayerAlly & player blast spares it!
            Creatures.Of(dummy).Faction = Faction.PlayerAlly;
            await Steps(10);
            var childFac = World.ReadBytes(headPart.PartEntity, "Faction");
            var parentFac = World.ReadBytes(dummy, "Faction");
            var facSynced = childFac != null && parentFac != null && childFac.Length >= 1 && parentFac.Length >= 1 && childFac[0] == parentFac[0];
            var tamedHit = await FireBlastAsync(dummy, World.Position(headPart.PartEntity) ?? dummyPos, 1.5f, 100);
            Check(facSynced && tamedHit.Hurts.Count == 0 && tamedHit.HealthDelta == 0,
                $"taming/faction change synced to child colliders and spared player blast (facMatch={facSynced}, hurts={tamedHit.Hurts.Count})");
            Creatures.Of(dummy).Faction = Faction.Vukah;
            await Steps(5);

            // 9. Teleport: move dummy +30 m X -> child follows!
            var tpDest = dummyPos with { X = dummyPos.X + 30.0 };
            _ = await Teleport.To(dummy, tpDest);
            await Context.Scheduler.NextTick();
            await Steps(10);
            var headAfterTp = World.Position(headPart.PartEntity);
            Check(headAfterTp is { } tp && Math.Abs(tp.X - tpDest.X) < 3.0,
                $"teleport moved child hit shapes with parent (headX={headAfterTp?.X:F1}, targetX={tpDest.X:F1})");

            // 10. Death cleanup: kill dummy -> all child entities despawn and CreatureHitShapes.Get empties!
            var partIds = parts.Select(p => p.PartEntity).ToList();
            _ = await Combat.Kill(dummy, player);
            await Context.Scheduler.NextTick();
            await Steps(30);
            var leftovers = partIds.Count(id => World.Exists(id));
            var afterDeath = CreatureHitShapes.Get(dummy);
            Check(leftovers == 0 && afterDeath.Count == 0,
                $"killing parent removed all child hit-shape entities and cleared binding (leftovers={leftovers}, bound={afterDeath.Count})");
        }
        catch (Exception ex)
        {
            Check(false, $"exception during automated trial: {ex}");
        }
        finally
        {
            _overrideAmount = null;
            SubscribeHurt();
            CleanupSpawned();
            Log.Info($"{Tag} done: {_pass} PASS, {_fail} FAIL");
        }
    }

    private void CleanupSpawned()
    {
        foreach (var e in _spawned)
            try { if (World.Exists(e)) Spawn.Destroy(e); } catch { }
        _spawned.Clear();
    }

    private void OnCommand(CommandContext ctx)
    {
        var args = ctx.Args;
        if (args.Count == 0)
        {
            ctx.Reply("Usage: /hitshapes run | inspect <id> | toggle <id> <name> <on|off> | state <id> <name> | scale <id> <factor> | override <amount|off>");
            return;
        }
        switch (args[0].ToLowerInvariant())
        {
            case "run":
            {
                var p = ctx.Source.IsPlayer && !ctx.Source.Player.IsNone ? ctx.Source.Player : FindFirstPlayer();
                if (p.IsNone) { ctx.Reply("no in-game player available"); return; }
                _autoStarted = true;
                _ = RunAutomatedTrialAsync(p);
                ctx.Reply($"running automated hit-shapes trial with player {p.Value}...");
                break;
            }
            case "inspect" when args.Count >= 2 && uint.TryParse(args[1], out var id):
            {
                var parts = CreatureHitShapes.Get(new EntityId(id));
                ctx.Reply($"Entity {id}: {parts.Count} hit shape part(s)");
                foreach (var p in parts)
                    Log.Info($"[{Tag}] PART parent={id} part={p.PartEntity.Value} joint={p.Joint ?? $"#{p.JointIndex}"} " +
                             $"name={p.Name ?? "<unnamed>"} factor={p.DamageFactor:F2} enabled={p.Enabled} active={p.Active}");
                break;
            }
            case "toggle" when args.Count >= 4 && uint.TryParse(args[1], out var id):
            {
                var on = args[3].Equals("on", StringComparison.OrdinalIgnoreCase) || args[3] == "1" || args[3].Equals("true", StringComparison.OrdinalIgnoreCase);
                var n = Creatures.Of(new EntityId(id)).SetHitShapeEnabled(args[2], on);
                var now = Creatures.Of(new EntityId(id)).IsHitShapeEnabled(args[2]);
                var msg = $"toggle entity={id} name={args[2]} -> matched={n} now={now}";
                Log.Info($"[{Tag}] {msg}");
                ctx.Reply(msg);
                break;
            }
            case "state" when args.Count >= 3 && uint.TryParse(args[1], out var id):
            {
                var now = Creatures.Of(new EntityId(id)).IsHitShapeEnabled(args[2]);
                ctx.Reply($"state entity={id} name={args[2]} -> {(now is { } b ? b.ToString() : "none")}");
                break;
            }
            case "scale" when args.Count >= 3 && uint.TryParse(args[1], out var id) && float.TryParse(args[2], out var scale):
            {
                Creatures.Of(new EntityId(id)).Scale = scale;
                var msg = $"scale entity={id} -> {scale:F2}";
                Log.Info($"[{Tag}] {msg}");
                ctx.Reply(msg);
                break;
            }
            case "override" when args.Count >= 2:
            {
                if (args[1].Equals("off", StringComparison.OrdinalIgnoreCase))
                {
                    _overrideAmount = null;
                    ctx.Reply("hurt amount override off");
                }
                else if (int.TryParse(args[1], out var amt) && amt >= 0)
                {
                    _overrideAmount = amt;
                    ctx.Reply($"hurt amount override = {amt}");
                }
                break;
            }
            default:
                ctx.Reply("Unknown /hitshapes subcommand");
                break;
        }
    }
}
