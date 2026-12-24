// SPDX-License-Identifier: MIT
// Creature speech bubbles and creature talk menus (1.0, kiln#426):
//   - Npcs.SpeechCapabilitiesOf (keeping Npcs.CanSpeak unchanged)
//   - Creature Npcs.Say gating (1.0 peers get creature SayMsg; 33.x peers get nothing and stay quiet)
//   - Server-side creature Talk offer lifecycle (add/remove/despawn/non-clobber/never on real NPCs)
//   - Local and remote (1.0 joined client) creature talk windows: MenuLine, MenuSay, Topics, Close, Farewells,
//     localization, range check, vendor/crafting OpenScreen topics, and 33.x peer quietness.
using System.Runtime.InteropServices;
using Xunit;

namespace Kiln.BlockTests;

[Collection("NpcSpeech")]
public sealed unsafe class CreatureTalkTests : IDisposable
{
    private static long _now = 100_000;
    private static bool _host = true;
    private static readonly EntityId HostPlayer = new(10);
    private static readonly EntityId Remote10Player = new(20);
    private static readonly EntityId Remote33Player = new(30);
    private static readonly EntityId FriendlyNpc = new(100);
    private static readonly EntityId CalmMerchant = new(200);
    private static readonly EntityId HostileWolf = new(300);
    private static readonly EntityId WorkshopStation = new(400);

    private static SpeechNative.Table* _table;
    private static readonly List<object> Wire = [];
    private static readonly List<(uint Peer, object Msg)> ToPeers = [];
    private static readonly List<SpeechPeer> Peers = [];
    private static readonly Dictionary<uint, EntitySpeechCapabilities> Caps = new();
    private static readonly Dictionary<uint, Action<OfferAccepted>> ActiveOffers = new();
    private static readonly HashSet<uint> RefusedOffers = [];
    private static readonly List<CreatureTalkSession> OpenedSessions = [];
    private static readonly List<(EntityId Target, EntityScreenKind Kind)> OpenedScreens = [];
    private static readonly List<(uint Entity, UiText Text, uint Ms)> ShownBubbles = [];
    private static bool _inRange = true;

    public CreatureTalkTests()
    {
        if (_table == null)
        {
            _table = (SpeechNative.Table*)NativeMemory.AllocZeroed((nuint)sizeof(SpeechNative.Table));
            _table->HeaderSize = (uint)sizeof(SpeechNative.Table);
            _table->HeaderVersion = SpeechNative.Version;
            _table->Set = &FakeSet;
            _table->Say = &FakeSay;
            _table->Text = &FakeText;
            _table->ClearAll = &FakeClear;
            _table->GetStatus = &FakeStatus;
            _table->SetLines = &FakeSetLines;
            _table->Next = &FakeNext;
            _table->Events = &FakeEvents;
            _table->DialogStatus = &FakeDialogStatus;
            _table->MenuSay = &FakeMenuSay;
            _table->Topics = &FakeTopics;
        }
        _now = 100_000;
        _host = true;
        _inRange = true;
        Wire.Clear();
        ToPeers.Clear();
        Peers.Clear();
        Caps.Clear();
        ActiveOffers.Clear();
        RefusedOffers.Clear();
        OpenedSessions.Clear();
        OpenedScreens.Clear();
        ShownBubbles.Clear();

        Caps[FriendlyNpc.Value] = EntitySpeechCapabilities.NativeNpcBubble | EntitySpeechCapabilities.NativeNpcMenu;
        Caps[CalmMerchant.Value] = EntitySpeechCapabilities.CreatureBubble | EntitySpeechCapabilities.CreatureTalkMenu;
        Caps[HostileWolf.Value] = EntitySpeechCapabilities.CreatureBubble | EntitySpeechCapabilities.CreatureTalkMenu;

        NpcSpeechEngine.Clock = () => _now;
        NpcSpeechEngine.HostHook = () => _host;
        NpcSpeechEngine.SendHook = m => Wire.Add(m);
        NpcSpeechEngine.SendToHook = (p, m) => { ToPeers.Add((p.Id, m)); return true; };
        NpcSpeechEngine.PeersHook = () => Peers.ToArray();
        NpcSpeechEngine.ServerDialogHook = () => true;
        NpcSpeechEngine.LocalPlayerHook = () => HostPlayer;
        SpeechNative.TableHook = () => (nint)_table;
        Npcs.CapabilitiesHook = e => Caps.TryGetValue(e.Value, out var c) ? c : EntitySpeechCapabilities.None;
        NpcSpeechEngine.AddOfferHook = (e, cb) =>
        {
            if (RefusedOffers.Contains(e.Value)) return (false, "another offer already sits on this entity");
            ActiveOffers[e.Value] = cb;
            return (true, "");
        };
        NpcSpeechEngine.RemoveOfferHook = e => ActiveOffers.Remove(e.Value);
        NpcSpeechEngine.InTalkRangeHook = (_, _) => _inRange;
        NpcSpeechEngine.SpeakerNameHook = e => e == CalmMerchant ? "Vukah Trader" : $"Creature #{e.Value}";
        NpcSpeechEngine.ClientPostHook = work => work();
        CreatureTalkWindow.OpenHook = s => OpenedSessions.Add(s);
        CreatureTalkWindow.OpenScreenHook = (t, k) => OpenedScreens.Add((t, k));
        CreatureTalkWindow.ShowBubbleHook = (e, t, ms) => ShownBubbles.Add((e, t, ms));
        CreatureTalkWindow.LanguageHook = () => "en-us";

        NpcSpeechEngine.ResetForTests();
    }

    public void Dispose()
    {
        NpcSpeechEngine.ResetForTests();
        CreatureTalkWindow.ResetForTests();
        NpcSpeechEngine.Clock = static () => Environment.TickCount64;
        NpcSpeechEngine.HostHook = null;
        NpcSpeechEngine.SendHook = null;
        NpcSpeechEngine.SendToHook = null;
        NpcSpeechEngine.PeersHook = null;
        NpcSpeechEngine.ServerDialogHook = null;
        NpcSpeechEngine.LocalPlayerHook = null;
        SpeechNative.TableHook = null;
        Npcs.CapabilitiesHook = null;
        NpcSpeechEngine.AddOfferHook = null;
        NpcSpeechEngine.RemoveOfferHook = null;
        NpcSpeechEngine.InTalkRangeHook = null;
        NpcSpeechEngine.SpeakerNameHook = null;
        NpcSpeechEngine.ClientPostHook = null;
    }

    [UnmanagedCallersOnly] private static int FakeSet(uint npc, uint mode, uint* tags, uint n) => 0;
    [UnmanagedCallersOnly] private static int FakeSay(uint npc, uint tag, uint ms) => 0;
    [UnmanagedCallersOnly] private static int FakeText(uint tag, byte* json, nuint len) => 0;
    [UnmanagedCallersOnly] private static int FakeClear() => 0;
    [UnmanagedCallersOnly] private static int FakeStatus(SpeechNative.Status* s) => 0;
    [UnmanagedCallersOnly] private static int FakeSetLines(uint npc, uint kind, uint mode, uint* tags, uint n, uint pick, uint seed) => 0;
    [UnmanagedCallersOnly] private static int FakeNext(uint npc, uint kind, int line) => 0;
    [UnmanagedCallersOnly] private static int FakeEvents(SpeechNative.Event* o, uint max, uint* n) { if (n != null) *n = 0; return 0; }
    [UnmanagedCallersOnly] private static int FakeDialogStatus(SpeechNative.DialogStatus* s) => 0;
    [UnmanagedCallersOnly] private static int FakeMenuSay(uint npc, uint tag) => 0;
    [UnmanagedCallersOnly] private static int FakeTopics(uint npc, SpeechNative.Topic* t, uint n) => 0;

    [Fact]
    public void Speech_capabilities_distinguish_friendly_npcs_from_creatures_and_none()
    {
        Assert.Equal(EntitySpeechCapabilities.NativeNpcBubble | EntitySpeechCapabilities.NativeNpcMenu,
            Npcs.SpeechCapabilitiesOf(FriendlyNpc));
        Assert.Equal(EntitySpeechCapabilities.CreatureBubble | EntitySpeechCapabilities.CreatureTalkMenu,
            Npcs.SpeechCapabilitiesOf(HostileWolf));
        Assert.Equal(EntitySpeechCapabilities.None, Npcs.SpeechCapabilitiesOf(new EntityId(999)));
    }

    [Fact]
    public void Hostile_creature_say_reaches_1_0_peers_and_keeps_33_x_peers_quiet()
    {
        var peer10 = new SpeechPeer(1, Remote10Player, Dialog: true, CreatureTalk: true);
        var peer33 = new SpeechPeer(2, Remote33Player, Dialog: true, CreatureTalk: false);
        Peers.AddRange([peer10, peer33]);

        var res = Npcs.Say(HostileWolf, UiText.Of(("en", "Intruders!"), ("de", "Eindringlinge!")), TimeSpan.FromSeconds(5));
        Assert.True(res.Ok);
        Assert.True(Npcs.IsSaying(HostileWolf));

        // 1.0 peer got the creature SayMsg; 33.x peer stayed completely quiet.
        Assert.Contains(ToPeers, x => x.Peer == 1 && x.Msg is SayMsg sm && sm.Npc == HostileWolf.Value && sm.Ms == 5000);
        Assert.DoesNotContain(ToPeers, x => x.Peer == 2 && x.Msg is SayMsg sm && sm.Npc == HostileWolf.Value);

        // Join snapshot for a 33.x peer also omits creature SayMsgs while including friendly NPC SayMsgs.
        ToPeers.Clear();
        Npcs.Say(FriendlyNpc, "Welcome!", TimeSpan.FromSeconds(5));
        ToPeers.Clear();
        NpcSpeechEngine.JoinSnapshot(peer33);
        Assert.Contains(ToPeers, x => x.Peer == 2 && x.Msg is SayMsg sm && sm.Npc == FriendlyNpc.Value);
        Assert.DoesNotContain(ToPeers, x => x.Peer == 2 && x.Msg is SayMsg sm && sm.Npc == HostileWolf.Value);

        Npcs.StopSaying(HostileWolf);
        Assert.False(Npcs.IsSaying(HostileWolf));
    }

    [Fact]
    public void Offer_lifecycle_adds_for_creatures_skips_friendly_npcs_and_cleans_up_on_clear_or_despawn()
    {
        Npcs.Topics(FriendlyNpc).Set(new NpcTopic("hi", "Hello"));
        Npcs.Topics(CalmMerchant).Set(new NpcTopic("wares", "Show your wares"));
        NpcSpeechEngine.Tick();

        Assert.False(ActiveOffers.ContainsKey(FriendlyNpc.Value));
        Assert.True(ActiveOffers.ContainsKey(CalmMerchant.Value));

        // Despawn removes the offer cleanly.
        Caps.Remove(CalmMerchant.Value);
        NpcSpeechEngine.Tick();
        Assert.False(ActiveOffers.ContainsKey(CalmMerchant.Value));

        // Re-appearing creature gets the offer again, then clearing topics removes it.
        Caps[CalmMerchant.Value] = EntitySpeechCapabilities.CreatureBubble | EntitySpeechCapabilities.CreatureTalkMenu;
        NpcSpeechEngine.Tick();
        Assert.True(ActiveOffers.ContainsKey(CalmMerchant.Value));

        Npcs.Topics(CalmMerchant).Clear();
        NpcSpeechEngine.Tick();
        Assert.False(ActiveOffers.ContainsKey(CalmMerchant.Value));
    }

    [Fact]
    public void Existing_offer_on_creature_is_not_clobbered()
    {
        RefusedOffers.Add(CalmMerchant.Value);
        Npcs.Topics(CalmMerchant).Set(new NpcTopic("wares", "Show your wares"));
        NpcSpeechEngine.Tick();
        Assert.False(ActiveOffers.ContainsKey(CalmMerchant.Value));
    }

    [Fact]
    public void Local_creature_talk_flow_handles_menu_line_pick_reply_close_and_farewell()
    {
        var picked = new List<(EntityId Player, string TopicId)>();
        var menuLine = Npcs.MenuLine(CalmMerchant);
        menuLine.Pick = SpeechPick.InOrder;
        menuLine.Replace("Welcome, traveler.", "Back again?");
        Npcs.Farewells(CalmMerchant).Replace("Safe travels.");
        Npcs.Topics(CalmMerchant).Set(
            new NpcTopic("ask", "What do you sell?")
            {
                Reply = new UiText("Herbs and charms."),
                Hint = NpcTopicHint.Hint,
                OnPick = ctx =>
                {
                    picked.Add((ctx.Player, ctx.Topic.Id));
                    ctx.Reply("Fresh stock just arrived!");
                },
            },
            new NpcTopic("bye", "Take care.")
            {
                Reply = new UiText("Until next time!"),
                Close = true,
                OnPick = ctx => picked.Add((ctx.Player, ctx.Topic.Id)),
            });

        NpcSpeechEngine.Tick();
        Assert.True(ActiveOffers.TryGetValue(CalmMerchant.Value, out var accept));

        // Out of range -> ignored
        _inRange = false;
        accept(new OfferAccepted(HostPlayer, CalmMerchant));
        Assert.Empty(OpenedSessions);

        // In range -> opens local game-look window with MenuLine and Topics
        _inRange = true;
        accept(new OfferAccepted(HostPlayer, CalmMerchant));
        var session = Assert.Single(OpenedSessions);
        Assert.Equal("Vukah Trader", session.SpeakerName);
        Assert.Equal("Welcome, traveler.", session.MenuLine?.For("en"));
        Assert.Equal("Safe travels.", session.Farewell?.For("en"));
        Assert.Equal(2, session.Topics.Length);

        // Pick non-closing topic -> OnPick runs on Tick -> ctx.Reply updates speech box
        Assert.True(CreatureTalkWindow.SimulatePickForTests(session.Topics[0].WireId));
        Assert.Equal("Herbs and charms.", CreatureTalkWindow.Active?.CurrentSpeech?.For("en"));
        NpcSpeechEngine.Tick();
        Assert.Single(picked);
        Assert.Equal((HostPlayer, "ask"), picked[0]);
        Assert.Equal("Fresh stock just arrived!", CreatureTalkWindow.Active?.CurrentSpeech?.For("en"));

        // Pick closing topic -> closes window, shows reply as 5s creature speech bubble, runs OnPick
        Assert.True(CreatureTalkWindow.SimulatePickForTests(session.Topics[1].WireId));
        Assert.Null(CreatureTalkWindow.Active);
        var bubble = Assert.Single(ShownBubbles);
        Assert.Equal(CalmMerchant.Value, bubble.Entity);
        Assert.Equal("Until next time!", bubble.Text.For("en"));
        Assert.Equal(5000u, bubble.Ms);
        NpcSpeechEngine.Tick();
        Assert.Equal(2, picked.Count);
        Assert.Equal((HostPlayer, "bye"), picked[1]);

        // Second open picks InOrder line #2 ("Back again?"), and Leave shows Farewell as a 4s creature bubble
        ShownBubbles.Clear();
        accept(new OfferAccepted(HostPlayer, CalmMerchant));
        Assert.Equal("Back again?", OpenedSessions[1].MenuLine?.For("en"));
        CreatureTalkWindow.SimulateLeaveForTests();
        var fw = Assert.Single(ShownBubbles);
        Assert.Equal("Safe travels.", fw.Text.For("en"));
        Assert.Equal(4000u, fw.Ms);
    }

    [Fact]
    public void Vendor_crafting_topic_opens_entity_screen_and_suppresses_farewell()
    {
        var pickCount = 0;
        Npcs.Farewells(CalmMerchant).Replace("Goodbye!");
        Npcs.Topics(CalmMerchant).Set(
            new NpcTopic("craft_self", "Trade")
            {
                OpenScreen = EntityScreenKind.NpcCrafting,
                OnPick = _ => pickCount++,
            },
            new NpcTopic("craft_station", "Use Workshop")
            {
                OpenScreen = EntityScreenKind.StationCrafting,
                OpenScreenTarget = WorkshopStation,
                OnPick = _ => pickCount++,
            });

        NpcSpeechEngine.Tick();
        ActiveOffers[CalmMerchant.Value](new OfferAccepted(HostPlayer, CalmMerchant));
        var session = Assert.Single(OpenedSessions);

        // Self-targeted NpcCrafting screen
        Assert.True(CreatureTalkWindow.SimulatePickForTests(session.Topics[0].WireId));
        Assert.Null(CreatureTalkWindow.Active);
        Assert.Empty(ShownBubbles);  // farewell suppressed when opening crafting screen
        Assert.Single(OpenedScreens);
        Assert.Equal((CalmMerchant, EntityScreenKind.NpcCrafting), OpenedScreens[0]);
        NpcSpeechEngine.Tick();
        Assert.Equal(1, pickCount);

        // Explicit station target
        ActiveOffers[CalmMerchant.Value](new OfferAccepted(HostPlayer, CalmMerchant));
        Assert.True(CreatureTalkWindow.SimulatePickForTests(session.Topics[1].WireId));
        Assert.Equal((WorkshopStation, EntityScreenKind.StationCrafting), OpenedScreens[1]);
        NpcSpeechEngine.Tick();
        Assert.Equal(2, pickCount);
    }

    [Fact]
    public void Joined_1_0_client_gets_creature_talk_wire_and_33_x_client_stays_quiet()
    {
        var peer10 = new SpeechPeer(1, Remote10Player, Dialog: true, CreatureTalk: true);
        var peer33 = new SpeechPeer(2, Remote33Player, Dialog: true, CreatureTalk: false);
        Peers.AddRange([peer10, peer33]);

        Npcs.MenuLine(CalmMerchant).Replace([UiText.Of(("en", "Greetings!"), ("de", "Seid gegrüßt!"))]);
        Npcs.Topics(CalmMerchant).Set(new NpcTopic("trade", UiText.Of(("en", "Trade"), ("de", "Handeln")))
        {
            OpenScreen = EntityScreenKind.NpcCrafting,
            OpenScreenTarget = WorkshopStation,
        });
        NpcSpeechEngine.Tick();
        ToPeers.Clear();

        // 33.x player accepts Talk offer -> ZERO messages sent, stays quiet.
        ActiveOffers[CalmMerchant.Value](new OfferAccepted(Remote33Player, CalmMerchant));
        Assert.DoesNotContain(ToPeers, x => x.Peer == 2);

        // 1.0 player accepts Talk offer -> gets CreatureTalkOpenMsg; verify wire encode/decode roundtrip!
        ActiveOffers[CalmMerchant.Value](new OfferAccepted(Remote10Player, CalmMerchant));
        var sent = Assert.Single(ToPeers, x => x.Peer == 1 && x.Msg is CreatureTalkOpenMsg);
        var openMsg = (CreatureTalkOpenMsg)sent.Msg;

        var w = new NetWriter();
        NpcSpeechEngine.EncodeCreatureTalkOpen(openMsg, w);
        var r = new NetReader(w.ToArray());
        var decoded = NpcSpeechEngine.DecodeCreatureTalkOpen(ref r);
        Assert.Equal(CalmMerchant.Value, decoded.Entity);
        Assert.Equal("Vukah Trader", decoded.SpeakerName);
        Assert.Single(decoded.Topics);
        Assert.Equal((byte)EntityScreenKind.NpcCrafting, decoded.Topics[0].OpenScreen);
        Assert.Equal(WorkshopStation.Value, decoded.Topics[0].OpenScreenTarget);

        // Simulate receiving on joined 1.0 client (localized in German)
        _host = false;
        CreatureTalkWindow.LanguageHook = () => "de-de";
        NpcSpeechEngine.Received(decoded);
        var remoteSession = Assert.Single(OpenedSessions);
        Assert.True(remoteSession.IsRemote);
        Assert.Equal("Seid gegrüßt!", remoteSession.MenuLine?.For("de-de"));
        Assert.Equal("Handeln", remoteSession.Topics[0].Label.For("de-de"));
    }
}
