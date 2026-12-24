// SPDX-License-Identifier: MIT
// Custom joint-attached hit shapes metadata on EntityHurtEvent, EntityKnockbackEvent and EntityDamagedEvent (since 1.0).
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Xunit;

namespace Kiln.Contract.Tests;

public sealed unsafe class CombatCustomHitShapeTests : FakeTableTest
{
    private static nint _listener;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int FakeSetListener(delegate* unmanaged[Cdecl]<CombatNative.Event*, uint, void*, uint> fn, void* user)
    {
        _listener = (nint)fn;
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int FakeStatus(CombatNative.Status* s)
    {
        s->Health = s->Hits = 1;
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int FakeRelease(ulong owner) => 0;

    public CombatCustomHitShapeTests()
    {
        _listener = 0;
        var t = Alloc<CombatNative.TableV3>();
        t->V2.V1.Header = new ServiceHeader { Size = (uint)sizeof(CombatNative.TableV3), Version = 1 };
        t->V2.V1.SetListener = &FakeSetListener;
        t->V2.V1.GetStatus = &FakeStatus;
        t->V2.V1.ReleaseOwner = &FakeRelease;
        Swap(typeof(Combat), "_listening", 0);
        Serve("kiln.combat", (CombatNative.Table*)t, typeof(CombatNative), "_t");
    }

    public override void Dispose()
    {
        Mod.Retire();
        base.Dispose();
    }

    private static CombatNative.Event MakeEvent(uint kind, int amount, bool present, string? name, float factor, ulong id = 1)
    {
        var ev = new CombatNative.Event
        {
            Size = (uint)sizeof(CombatNative.Event),
            Kind = kind,
            Id = id,
            Target = 400,
            Part = present ? 401u : 400u,
            Attacker = 1,
            Source = 2,
            Amount = amount,
            HealthBefore = 100,
            HealthAfter = Math.Max(0, 100 - amount),
            HealthMax = 100,
            PushBack = 10,
            Reaction = (ushort)HitReaction.Light,
            HitShapePresent = present ? (byte)1 : (byte)0,
            HitShapeDamageFactor = factor,
        };
        if (present && !string.IsNullOrEmpty(name))
        {
            var bytes = Encoding.UTF8.GetBytes(name);
            var n = Math.Min(bytes.Length, 63);
            for (var i = 0; i < n; i++) ev.HitShapeName[i] = bytes[i];
        }
        return ev;
    }

    [Fact]
    public void Event_struct_is_224_bytes_and_reports_hit_shape_name_and_damage_factor()
    {
        Assert.Equal(224, sizeof(CombatNative.Event));

        var hurts = new List<EntityHurtEvent>();
        var kbs = new List<EntityKnockbackEvent>();
        var damaged = new List<EntityDamagedEvent>();
        using var a = Events.On<EntityHurtEvent>(e =>
        {
            hurts.Add(e);
            if (e.HitShapeName == "guard_claw") e.Amount = 15;  // mod hook overrides 0x damage to 15
        });
        using var b = Events.On<EntityKnockbackEvent>(kbs.Add);
        using var c = Events.On<EntityDamagedEvent>(damaged.Add);

        var batch = new[]
        {
            MakeEvent(CombatNative.Hurt, 200, true, "head", 2.0f, 1),
            MakeEvent(CombatNative.Knockback, 200, true, "head", 2.0f, 1),
            MakeEvent(CombatNative.Damaged, 200, true, "head", 2.0f, 2),
            MakeEvent(CombatNative.Hurt, 0, true, "guard_claw", 0.0f, 3),
            MakeEvent(CombatNative.Hurt, 150, true, null, 1.5f, 4),
            MakeEvent(CombatNative.Hurt, 100, false, null, 0.0f, 5),
        };

        Assert.True(Combat.EnsureListener());
        fixed (CombatNative.Event* p = batch)
            ((delegate* unmanaged[Cdecl]<CombatNative.Event*, uint, void*, uint>)_listener)(p, (uint)batch.Length, null);

        Assert.Equal(4, hurts.Count);
        Assert.Equal(("head", 2.0f, 200), (hurts[0].HitShapeName, hurts[0].HitShapeDamageFactor, hurts[0].Amount));
        Assert.Equal(("guard_claw", 0.0f, 0, 15), (hurts[1].HitShapeName, hurts[1].HitShapeDamageFactor, hurts[1].OriginalAmount, hurts[1].Amount));
        Assert.Equal(15, batch[3].Amount);  // hook override written back to native event!
        Assert.Null(hurts[2].HitShapeName);
        Assert.Equal(1.5f, hurts[2].HitShapeDamageFactor);
        Assert.Null(hurts[3].HitShapeName);
        Assert.Equal(1.0f, hurts[3].HitShapeDamageFactor);  // absent shape defaults to 1.0

        var kb = Assert.Single(kbs);
        Assert.Equal(("head", 2.0f), (kb.HitShapeName, kb.HitShapeDamageFactor));

        var dmg = Assert.Single(damaged);
        Assert.Equal(("head", 2.0f), (dmg.HitShapeName, dmg.HitShapeDamageFactor));
    }
}
