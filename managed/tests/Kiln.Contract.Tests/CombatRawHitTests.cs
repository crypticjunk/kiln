// SPDX-License-Identifier: MIT
// Combat.RawHit (0.2.0-dev.33.31, for Harvesting.HitWith): a creature's or nobody's felling blow reaches kiln.combat for
// a resource node that has no Health yet, as a game hit, with the attacker and the source the caller chose. What the
// game then does is static reading (docs/re/combat.md "Resource nodes and harvest hits") until a server lab.
using Xunit;

namespace Kiln.Contract.Tests;

public sealed unsafe class CombatRawHitTests : FakeTableTest
{
    private const uint Tree = 40021, Dragon = 41000, Slot = 16;

    private static readonly List<CombatNative.DamageRequest> Sent = [];
    private static bool _hits;

    [System.Runtime.InteropServices.UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static int FakeSetListener(delegate* unmanaged[Cdecl]<CombatNative.Event*, uint, void*, uint> fn, void* user) => 0;

    [System.Runtime.InteropServices.UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static int FakeGetHealth(uint e, CombatNative.Health* h) => 3;  // a node has none before its first hit

    [System.Runtime.InteropServices.UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static int FakeDamage(ulong owner, CombatNative.DamageRequest* r, ulong* id)
    {
        Sent.Add(*r);
        *id = (ulong)Sent.Count;
        return 0;
    }

    [System.Runtime.InteropServices.UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static int FakeStatus(CombatNative.Status* s)
    {
        s->Health = 1;
        s->Hits = _hits ? (byte)1 : (byte)0;
        return 0;
    }

    [System.Runtime.InteropServices.UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static int FakeRelease(ulong owner) => 0;

    public CombatRawHitTests()
    {
        Sent.Clear();
        _hits = true;
        var t = Alloc<CombatNative.TableV3>();
        t->V2.V1.Header = new ServiceHeader { Size = (uint)sizeof(CombatNative.TableV3), Version = 1 };
        t->V2.V1.SetListener = &FakeSetListener;
        t->V2.V1.GetHealth = &FakeGetHealth;
        t->V2.V1.Damage = &FakeDamage;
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

    [Fact]
    public void A_felling_blow_reaches_kiln_combat_for_a_node_with_no_health_yet()
    {
        Assert.Null(Combat.RawHit(new EntityId(Tree), new EntityId(Slot), new EntityId(Dragon), 1_000_000));
        var r = Assert.Single(Sent);
        Assert.Equal((Tree, Slot, Dragon, 1_000_000, CombatNative.DamageAsGameHit), (r.Target, r.Attacker, r.Source, r.Amount, r.Flags));
        // the public call keeps its rule: no health, no hit
        var dropped = Combat.Damage(new EntityId(Tree), 10, new EntityId(Dragon));
        Assert.Equal(HitState.Dropped, dropped.GetAwaiter().GetResult().State);
        Assert.Single(Sent);
    }

    [Fact]
    public void Without_hits_on_this_build_nothing_is_sent_and_it_says_so()
    {
        _hits = false;
        Assert.Contains("kiln.combat", Combat.RawHit(new EntityId(Tree), new EntityId(Slot), new EntityId(Slot), 1));
        Assert.Empty(Sent);
    }
}
