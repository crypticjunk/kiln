// SPDX-License-Identifier: MIT
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Xunit;

namespace Kiln.Contract.Tests;

/// <summary>GreeneyeDS ports, gap row 18 (0.2.0-dev.32.12): "which NPC runs which workshop" is already a Kiln read. The
/// catalog's NPC row carries the workshop id the game's NpcResource names (native catalog.cpp), and that id is the one
/// Gameplay's recipe reads take and answer: Knowledge.Npcs[..].Workshop -> Gameplay.WorkshopRecipes(workshop) ->
/// Gameplay.Recipe(id).Workshop. Fake kiln.knowledge and kiln.gameplay tables with invented ids.</summary>
public sealed unsafe class NpcWorkshopLinkTests : FakeTableTest
{
    private const uint Blacksmith = 0x51a0c001, Alchemist = 0x51a0c002, Forge = 0xf0e1d2c3, Lab = 0xa1b2c3d4;
    private const uint BlacksmithLabel = 0x70010001, AlchemistLabel = 0x70010002;
    private const uint Sword = 0x1001, Bars = 0x1002, Potion = 0x2001;

    private static readonly (string Name, uint Id, uint Workshop, uint Label)[] Roster =
    [
        ("NPC_Workshop_Blacksmith01", Blacksmith, Forge, BlacksmithLabel),
        ("NPC_Workshop_Alchemist01", Alchemist, Lab, AlchemistLabel),
        ("NPC_Fireplace_Ghost", 0x51a0c003, 0, 0),   // no workshop: 0
    ];

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static uint CatalogCount(uint catalog) => catalog == 1 ? (uint)Roster.Length : 0;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int Npc(uint i, KnowledgeNative.Npc* n, byte* name, nuint cap, nuint* len)
    {
        if (i >= Roster.Length || n == null || n->Size < (uint)sizeof(KnowledgeNative.Npc)) return KnowledgeNative.InvalidArgument;
        var (debug, id, workshop, _) = Roster[i];
        n->NpcId = id;
        n->Workshop = workshop;
        n->Unlocked = 0xff;
        var bytes = Encoding.UTF8.GetBytes(debug);
        bytes.AsSpan().CopyTo(new Span<byte>(name, (int)cap - 1));
        name[bytes.Length] = 0;
        *len = (nuint)bytes.Length;
        return KnowledgeNative.Ok;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int NpcWorkshopLabel(uint i, uint* outLabel)
    {
        if (outLabel == null) return KnowledgeNative.InvalidArgument;
        *outLabel = 0;
        if (i >= Roster.Length) return KnowledgeNative.NotFound;
        *outLabel = Roster[i].Label;
        return KnowledgeNative.Ok;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int WorkshopRecipes(uint workshop, uint* ids, uint cap, uint* n)
    {
        uint[] list = workshop switch { Forge => [Sword, Bars], Lab => [Potion], _ => [] };
        for (var i = 0; i < list.Length && i < cap; i++) ids[i] = list[i];
        *n = (uint)list.Length;
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int Recipe(uint id, GameplayNative.Recipe* r)
    {
        var workshop = id switch { Sword or Bars => Forge, Potion => Lab, _ => 0u };
        if (workshop == 0) return 2;
        r->Id = id;
        r->Workshop = workshop;
        r->OutputCount = 1;
        r->Outputs[0] = 0x9000 + id;
        r->Outputs[1] = 1;
        return 0;
    }

    private const int Many = 700;

    /// <summary>Like the native read: fills what fits, says how many there are, BUFFER_TOO_SMALL (5) when not all do.</summary>
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int LongList(uint workshop, uint* ids, uint cap, uint* n)
    {
        for (var i = 0; i < Many && i < cap; i++) ids[i] = 0x3000u + (uint)i;
        *n = Many;
        return Many > cap ? 5 : 0;
    }

    [Fact]
    public void A_workshop_list_longer_than_512_recipes_comes_whole()
    {
        var g = Alloc<GameplayNative.Table>();
        g->Header = new ServiceHeader { Size = (uint)sizeof(GameplayNative.Table), Version = 1 };
        g->WorkshopRecipes = &LongList;
        Serve("kiln.gameplay", g, typeof(GameplayNative), "_table");
        Swap(typeof(Gameplay), "_listening", 1);

        var ids = Gameplay.WorkshopRecipes(Forge);
        Assert.Equal(Many, ids.Count);
        Assert.Equal(0x3000u + Many - 1, ids[^1]);
    }

    [Fact]
    public void An_npcs_workshop_id_leads_to_the_recipes_it_runs_and_back()
    {
        var k = Alloc<KnowledgeNative.Table>();
        k->Header = new ServiceHeader { Size = (uint)sizeof(KnowledgeNative.Table), Version = 1 };
        k->CatalogCount = &CatalogCount;
        k->Npc = &Npc;
        Swap(typeof(KnowledgeNative), "_looked", false);
        Serve("kiln.knowledge", k, typeof(KnowledgeNative), "_table");
        var g = Alloc<GameplayNative.Table>();
        g->Header = new ServiceHeader { Size = (uint)sizeof(GameplayNative.Table), Version = 1 };
        g->WorkshopRecipes = &WorkshopRecipes;
        g->Recipe = &Recipe;
        Serve("kiln.gameplay", g, typeof(GameplayNative), "_table");
        Swap(typeof(Gameplay), "_listening", 1);

        var smith = Knowledge.FindNpc("NPC_Workshop_Blacksmith01")!;
        Assert.Equal((Blacksmith, Forge), (smith.NpcId, smith.Workshop));
        Assert.Equal([Sword, Bars], Gameplay.WorkshopRecipes(smith.Workshop));
        Assert.Equal(Forge, Gameplay.Recipe(Sword)!.Workshop);

        // and back: the NPC whose workshop makes a recipe
        var potion = Gameplay.Recipe(Potion)!;
        Assert.Equal("NPC_Workshop_Alchemist01", Knowledge.Npcs.Single(n => n.Workshop == potion.Workshop).DebugName);
        // an NPC without a workshop says 0 (to the recipe reads, 0 is hand crafting, not this NPC)
        Assert.Equal(0u, Knowledge.FindNpc("NPC_Fireplace_Ghost")!.Workshop);
        // older native table without npc_workshop_label: WorkshopLabelTag is 0 and WorkshopLabel is null
        Assert.Equal(0u, smith.WorkshopLabelTag);
        Assert.Null(smith.WorkshopLabel);
        Assert.Null(smith.WorkshopLabelIn("de-de"));
    }

    [Fact]
    public void An_npcs_workshop_label_reads_from_the_appended_native_slot()
    {
        var full = Alloc<KnowledgeNative.NpcLabelTable>();
        full->V10GuardGet.V3317.V3214.V3214.V3213.V29.V1.Header = new ServiceHeader { Size = (uint)sizeof(KnowledgeNative.NpcLabelTable), Version = 1 };
        full->V10GuardGet.V3317.V3214.V3214.V3213.V29.V1.CatalogCount = &CatalogCount;
        full->V10GuardGet.V3317.V3214.V3214.V3213.V29.V1.Npc = &Npc;
        full->NpcWorkshopLabel = &NpcWorkshopLabel;
        Swap(typeof(KnowledgeNative), "_looked", false);
        Serve("kiln.knowledge", &full->V10GuardGet.V3317.V3214.V3214.V3213.V29.V1, typeof(KnowledgeNative), "_table");

        var smith = Knowledge.FindNpc("NPC_Workshop_Blacksmith01")!;
        Assert.Equal(BlacksmithLabel, smith.WorkshopLabelTag);
        Assert.False(string.IsNullOrWhiteSpace(smith.WorkshopLabel));
        Assert.False(string.IsNullOrWhiteSpace(smith.WorkshopLabelIn("de-de")));

        var ghost = Knowledge.FindNpc("NPC_Fireplace_Ghost")!;
        Assert.Equal(0u, ghost.WorkshopLabelTag);
        Assert.Null(ghost.WorkshopLabel);
        Assert.Null(ghost.WorkshopLabelIn("en-us"));
    }
}
