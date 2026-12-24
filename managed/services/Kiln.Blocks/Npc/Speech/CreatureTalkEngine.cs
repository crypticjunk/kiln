// SPDX-License-Identifier: MIT
// Server/client coordination for creature speech bubbles and creature talk menus (1.0, kiln#426):
//   - Handshake property kiln.npc.creature_talk = "1" identifies 1.0 clients capable of creature speech bubbles and
//     Kiln's creature talk window; 33.x and vanilla clients receive none of these messages and stay quiet.
//   - On the host, any non-NPC creature entity (SpeechCapabilitiesOf includes CreatureTalkMenu) with effective
//     Npcs.Topics or Npcs.MenuLine automatically gets a Kiln-owned Talk interaction offer (OfferVerbs.Talk, range 5 m)
//     via Offers.TryAddAs (never clobbering existing game or mod offers; removed on clear/despawn/unload/world end).
//   - Accepting the Talk offer opens CreatureTalkWindow locally (host's player) or via gated CreatureTalkOpenMsg on
//     kiln:npcdialog v1 (joined 1.0 clients), honoring MenuLine, MenuSay, Topics (with OpenScreen), and Farewells.
namespace Kiln;

internal sealed record CreatureTopicWire(
    uint Id,
    string Label,
    string Reply,
    byte Hint,
    bool Close,
    byte OpenScreen,
    uint OpenScreenTarget);

internal sealed record CreatureTalkOpenMsg(
    uint Entity,
    string SpeakerName,
    string MenuLine,
    string Farewell,
    CreatureTopicWire[] Topics);

internal sealed record CreatureTalkCloseMsg(uint Entity);

internal static partial class NpcSpeechEngine
{
    /// <summary>Handshake property announced by 1.0 clients supporting creature speech bubbles and creature talk menus.</summary>
    public const string CreatureTalkProperty = "kiln.npc.creature_talk";
    public const ushort MsgCreatureTalkOpen = 10, MsgCreatureTalkClose = 11;

    private const byte CreatureTalkOfferRangeMeters = 5;
    private const double CreatureTalkMaxAcceptDistanceMeters = 7.5;

    // Entities currently carrying a Kiln-owned creature Talk offer on the host.
    private static readonly HashSet<uint> CreatureTalkOffers = new();
    // Entities where Offers.TryAddAs refused (e.g. already has a game/mod offer): avoid spamming every tick.
    private static readonly HashSet<uint> CreatureTalkOfferRefused = new();
    // Entities classified on the tick thread as non-NPC creatures (used to keep creature SayMsg off 33.x peers).
    private static readonly HashSet<uint> KnownCreatures = new();
    // Per-(entity, kind, player) open counts for creature MenuLine/Farewell SpeechPick selection on the host.
    private static readonly Dictionary<(uint Entity, NpcLineKind Kind, uint Player), (int Opens, int Last)> CreatureLineOpens = new();

    // Test seams for creature talk offer lifecycle and client dispatch (null in production).
    internal static Func<EntityId, Action<OfferAccepted>, (bool Ok, string Reason)>? AddOfferHook;
    internal static Func<EntityId, bool>? RemoveOfferHook;
    internal static Func<EntityId, EntityId, bool>? InTalkRangeHook;
    internal static Func<EntityId, string>? SpeakerNameHook;
    internal static Action<Action>? ClientPostHook;

    internal static void RegisterCreatureTalkMessages(NetChannel ch)
    {
        ch.Register<CreatureTalkOpenMsg>(MsgCreatureTalkOpen, EncodeCreatureTalkOpen, DecodeCreatureTalkOpen,
                static (m, _) => Received(m), NetDirection.ToClient)
          .Register<CreatureTalkCloseMsg>(MsgCreatureTalkClose, static (m, w) => w.UInt32(m.Entity),
                static (ref NetReader r) => new CreatureTalkCloseMsg(r.UInt32()),
                static (m, _) => Received(m), NetDirection.ToClient);
    }

    internal static bool IsKnownCreature(uint entity)
    {
        lock (Gate) return KnownCreatures.Contains(entity);
    }

    internal static void ClassifyEntityIfOnTickThread(EntityId entity)
    {
        if (entity.IsNone) return;
        EntitySpeechCapabilities caps;
        try
        {
            if (Npcs.CapabilitiesHook is null && (!Game.IsTickThread || !World.Available)) return;
            caps = Npcs.SpeechCapabilitiesOf(entity);
        }
        catch (Exception) { return; }
        lock (Gate)
        {
            if (caps.HasFlag(EntitySpeechCapabilities.CreatureBubble)) KnownCreatures.Add(entity.Value);
            else KnownCreatures.Remove(entity.Value);
        }
    }

    internal static bool SendCreatureTalkToPeer(SpeechPeer peer, object m)
    {
        if (!peer.CreatureTalk) return false;
        if (SendToHook is { } hook) return hook(peer, m);
        if (_dialog is null || peer.Net is not NetPeer np) return false;
        try
        {
            return m switch
            {
                CreatureTalkOpenMsg o => _dialog.SendTo(np, o),
                CreatureTalkCloseMsg c => _dialog.SendTo(np, c),
                _ => false,
            };
        }
        catch (Exception e) when (e is InvalidOperationException or KilnUnavailableException or ArgumentException)
        {
            if (Interlocked.Increment(ref _warned) <= 3)
                ModLog.Warn($"kiln.npcspeech: could not send creature talk to {np}: {e.Message}");
            return false;
        }
    }

    /// <summary>Broadcasts a SayMsg: friendly NPCs go to all kiln:npcspeech peers; classified non-NPC creatures go ONLY
    /// to 1.0 peers announcing <see cref="CreatureTalkProperty"/> so 33.x clients receive nothing and stay quiet.</summary>
    private static void BroadcastSayMessage(uint entity, SayMsg msg)
    {
        if (!IsKnownCreature(entity))
        {
            Send(msg);
            return;
        }
        if (PeersHook is not null || _channel is not null)
        {
            foreach (var peer in DialogPeers())
                if (peer.CreatureTalk) SendSpeechTo(peer, msg);
            return;
        }
        if (SendHook is { } hook) hook(msg);
    }

    /// <summary>Runs on the server tick inside <see cref="Tick"/> to keep Kiln-owned creature Talk offers in sync
    /// with entities that have Topics or MenuLine.</summary>
    internal static void TickCreatureTalk()
    {
        if (!IsHost) return;
        var npcs = Book.Npcs();
        var now = Clock();
        var wanted = new HashSet<uint>();
        foreach (var id in npcs)
        {
            var hasTopics = Book.EffectiveTopics(id, SpeechLayer.Local).Count > 0;
            var hasMenuLine = Book.Effective(id, NpcLineKind.MenuLine, now).Mode == SpeechMode.Replace;
            if (!hasTopics && !hasMenuLine) continue;

            var entity = new EntityId(id);
            EntitySpeechCapabilities caps;
            try
            {
                if (Npcs.CapabilitiesHook is null && !World.Available) continue;
                caps = Npcs.SpeechCapabilitiesOf(entity);
            }
            catch (Exception) { continue; }
            lock (Gate)
            {
                if (caps.HasFlag(EntitySpeechCapabilities.CreatureBubble)) KnownCreatures.Add(id);
                else KnownCreatures.Remove(id);
            }
            if (!caps.HasFlag(EntitySpeechCapabilities.CreatureTalkMenu)) continue;
            wanted.Add(id);
        }

        // Remove offers for creatures that no longer have topics/menu lines or despawned/died.
        uint[] toRemove;
        lock (Gate)
        {
            toRemove = CreatureTalkOffers.Where(id => !wanted.Contains(id)).ToArray();
            foreach (var id in toRemove) CreatureTalkOffers.Remove(id);
            foreach (var id in CreatureTalkOfferRefused.Where(id => !wanted.Contains(id)).ToArray())
                CreatureTalkOfferRefused.Remove(id);
        }
        foreach (var id in toRemove)
        {
            RemoveCreatureOffer(new EntityId(id));
            CloseCreatureTalkEverywhere(id);
        }

        // Ensure offers for wanted creatures.
        foreach (var id in wanted)
        {
            bool needAdd;
            lock (Gate) needAdd = !CreatureTalkOffers.Contains(id) && !CreatureTalkOfferRefused.Contains(id);
            if (!needAdd) continue;
            var entity = new EntityId(id);
            var (ok, reason) = TryAddCreatureOffer(entity);
            lock (Gate)
            {
                if (ok) CreatureTalkOffers.Add(id);
                else CreatureTalkOfferRefused.Add(id);
            }
            if (!ok && Interlocked.Increment(ref _warned) <= 5)
                ModLog.Info($"kiln.npcspeech: did not add Talk offer to creature {entity}: {reason}");
        }
    }

    private static (bool Ok, string Reason) TryAddCreatureOffer(EntityId entity)
    {
        if (AddOfferHook is { } hook) return hook(entity, OnCreatureTalkAccepted);
        try
        {
            var ok = Offers.TryAddAs(null, entity, null, OfferVerbs.Talk, OnCreatureTalkAccepted, out var reason,
                new OfferOptions { Sequence = OfferSequences.Touch, RangeMeters = CreatureTalkOfferRangeMeters });
            return (ok, reason);
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    private static void RemoveCreatureOffer(EntityId entity)
    {
        if (RemoveOfferHook is { } hook)
        {
            hook(entity);
            return;
        }
        try { Offers.RemoveAs(entity.Value, null); }
        catch (Exception) { }
    }

    private static void CloseCreatureTalkEverywhere(uint entity)
    {
        CreatureTalkWindow.CloseIfEntity(entity);
        var close = new CreatureTalkCloseMsg(entity);
        foreach (var peer in DialogPeers())
            if (peer.CreatureTalk) SendCreatureTalkToPeer(peer, close);
    }

    /// <summary>Host tick callback invoked when a player presses Talk (E) on a creature.</summary>
    internal static void OnCreatureTalkAccepted(OfferAccepted ev)
    {
        if (!IsHost || ev.Entity.IsNone || ev.Player.IsNone) return;
        if (!IsWithinCreatureTalkRange(ev.Player, ev.Entity)) return;

        var now = Clock();
        var topics = Book.EffectiveTopics(ev.Entity.Value, SpeechLayer.Local);
        var menuLineEff = Book.Effective(ev.Entity.Value, NpcLineKind.MenuLine, now);
        if (topics.Count == 0 && menuLineEff.Mode != SpeechMode.Replace) return;

        var farewellEff = Book.Effective(ev.Entity.Value, NpcLineKind.Farewell, now);
        var menuLine = PickCreatureLine(ev.Entity.Value, NpcLineKind.MenuLine, ev.Player, menuLineEff);
        var farewell = PickCreatureLine(ev.Entity.Value, NpcLineKind.Farewell, ev.Player, farewellEff);
        var speakerName = ResolveCreatureSpeakerName(ev.Entity);

        var local = LocalPlayer();
        if (!local.IsNone && local == ev.Player)
        {
            var localTopics = topics.Select(e => new CreatureTalkTopic(
                e.Wire, e.Topic.Label, e.Topic.Reply, e.Topic.Hint, e.Topic.Close,
                e.Topic.OpenScreen, e.Topic.OpenScreenTarget)).ToArray();
            var session = new CreatureTalkSession(ev.Entity.Value, speakerName, menuLine, farewell, localTopics, IsRemote: false);
            PostToClient(() => CreatureTalkWindow.Open(session));
            return;
        }

        // Joined player: send ONLY to 1.0 peers announcing CreatureTalkProperty; 33.x and vanilla clients stay quiet.
        var peer = DialogPeers().FirstOrDefault(p => PlayerOf(p) == ev.Player);
        if (peer is null || !peer.CreatureTalk) return;

        var wireTopics = topics.Select(e => new CreatureTopicWire(
            e.Wire,
            SpeechText.Json(e.Topic.Label),
            e.Topic.Reply is { } r ? SpeechText.Json(r) : "",
            (byte)e.Topic.Hint,
            e.Topic.Close,
            e.Topic.OpenScreen is { } sc ? (byte)sc : (byte)0,
            e.Topic.OpenScreenTarget.Value)).ToArray();

        SendCreatureTalkToPeer(peer, new CreatureTalkOpenMsg(
            ev.Entity.Value,
            speakerName,
            menuLine is not null ? SpeechText.Json(menuLine) : "",
            farewell is not null ? SpeechText.Json(farewell) : "",
            wireTopics));
    }

    private static bool IsWithinCreatureTalkRange(EntityId player, EntityId creature)
    {
        if (InTalkRangeHook is { } hook) return hook(player, creature);
        try
        {
            if (World.TryGetPosition(player, out var pp) && World.TryGetPosition(creature, out var cp))
                return pp.DistanceTo(cp) <= CreatureTalkMaxAcceptDistanceMeters;
        }
        catch (Exception) { }
        return true;
    }

    private static string ResolveCreatureSpeakerName(EntityId entity)
    {
        if (SpeakerNameHook is { } hook)
        {
            var n = hook(entity);
            if (!string.IsNullOrWhiteSpace(n)) return n;
        }
        try
        {
            if (Spawn.Inspect(entity) is { Template: { } guid } && Creatures.Template(guid) is { } tmpl &&
                !string.IsNullOrWhiteSpace(tmpl.DisplayName))
                return tmpl.DisplayName;
        }
        catch (Exception) { }
        return $"Creature #{entity.Value}";
    }

    private static UiText? PickCreatureLine(uint entity, NpcLineKind kind, EntityId player, SpeechEffect eff)
    {
        if (eff.Mode != SpeechMode.Replace || eff.Lines.Count == 0) return null;
        var n = eff.Lines.Count;
        var key = (entity, kind, player.Value);
        (int Opens, int Last) st;
        lock (Gate) st = CreatureLineOpens.TryGetValue(key, out var s) ? s : (0, -1);

        int idx;
        if (eff.Pick.Choose is { } choose)
        {
            var ctx = new NpcLineContext(new EntityId(entity), player, kind, st.Opens, st.Last, n);
            idx = Choose(choose, ctx);
        }
        else if (eff.Pick.Code == SpeechNative.PickOrder)
        {
            idx = (int)(((ulong)eff.Pick.Seed + (ulong)st.Opens) % (ulong)n);
        }
        else if (eff.Pick.Code == SpeechNative.PickSeeded)
        {
            idx = SeededIndex(eff.Pick.Seed, entity, (uint)st.Opens, (uint)n);
        }
        else
        {
            if (n == 1) idx = 0;
            else
            {
                var r = Random.Shared.Next(st.Last >= 0 && st.Last < n ? n - 1 : n);
                idx = st.Last >= 0 && st.Last < n && r >= st.Last ? r + 1 : r;
            }
        }

        lock (Gate) CreatureLineOpens[key] = (st.Opens + 1, idx >= 0 && idx < n ? idx : st.Last);
        return idx >= 0 && idx < n ? eff.Lines[idx] : null;
    }

    private static int SeededIndex(uint seed, uint entity, uint open, uint n)
    {
        if (n <= 1) return 0;
        var x = (((ulong)seed << 32) | entity) ^ ((ulong)open * 0x9e3779b97f4a7c15ul);
        x ^= x >> 30;
        x *= 0xbf58476d1ce4e5b9ul;
        x ^= x >> 27;
        x *= 0x94d049bb133111ebul;
        x ^= x >> 31;
        return (int)(x % n);
    }

    private static void PostToClient(Action work)
    {
        if (ClientPostHook is { } hook)
        {
            hook(work);
            return;
        }
        Client.Post(work);
    }

    internal static void OnCreatureTopicPicked(uint entity, uint wireId, bool isRemote)
    {
        if (!isRemote && IsHost)
        {
            if (LocalPlayer() is { IsNone: false } player) PickWork.Enqueue((entity, wireId, player));
        }
        else
        {
            Send(new PickedMsg(entity, wireId));
        }
    }

    internal static void Received(CreatureTalkOpenMsg m)
    {
        if (IsHost) return;
        try
        {
            var menuLine = m.MenuLine.Length > 0 ? SpeechText.FromJson(m.MenuLine) : null;
            var farewell = m.Farewell.Length > 0 ? SpeechText.FromJson(m.Farewell) : null;
            var topics = new CreatureTalkTopic[m.Topics.Length];
            for (var i = 0; i < m.Topics.Length; i++)
            {
                var w = m.Topics[i];
                EntityScreenKind? screen = w.OpenScreen != 0 && Enum.IsDefined((EntityScreenKind)w.OpenScreen)
                    ? (EntityScreenKind)w.OpenScreen
                    : null;
                topics[i] = new CreatureTalkTopic(
                    w.Id,
                    SpeechText.FromJson(w.Label),
                    w.Reply.Length > 0 ? SpeechText.FromJson(w.Reply) : null,
                    (NpcTopicHint)w.Hint,
                    w.Close,
                    screen,
                    new EntityId(w.OpenScreenTarget));
            }
            var speaker = string.IsNullOrWhiteSpace(m.SpeakerName) ? $"Creature #{m.Entity}" : m.SpeakerName;
            var session = new CreatureTalkSession(m.Entity, speaker, menuLine, farewell, topics, IsRemote: true);
            PostToClient(() => CreatureTalkWindow.Open(session));
        }
        catch (Exception e) when (e is FormatException or System.Text.Json.JsonException or ArgumentException) { }
    }

    internal static void Received(CreatureTalkCloseMsg m)
    {
        if (IsHost) return;
        PostToClient(() => CreatureTalkWindow.CloseIfEntity(m.Entity));
    }

    internal static void EncodeCreatureTalkOpen(CreatureTalkOpenMsg m, NetWriter w)
    {
        if (m.Topics.Length > NpcTopics.MaxTopics) throw new NetFormatException("too many creature topics");
        w.UInt32(m.Entity).String(m.SpeakerName).String(m.MenuLine).String(m.Farewell).Byte((byte)m.Topics.Length);
        foreach (var t in m.Topics)
            w.UInt32(t.Id).String(t.Label).String(t.Reply).Byte(t.Hint).Bool(t.Close).Byte(t.OpenScreen).UInt32(t.OpenScreenTarget);
    }

    internal static CreatureTalkOpenMsg DecodeCreatureTalkOpen(ref NetReader r)
    {
        var entity = r.UInt32();
        var speaker = r.String(128);
        var menuLine = r.String(MaxLineBytes);
        var farewell = r.String(MaxLineBytes);
        var n = r.Byte();
        if (n > NpcTopics.MaxTopics) throw new NetFormatException($"{n} creature topics");
        var topics = new CreatureTopicWire[n];
        for (var i = 0; i < n; i++)
        {
            var id = r.UInt32();
            var label = r.String(MaxLineBytes);
            var reply = r.String(MaxLineBytes);
            var hint = r.Byte();
            if (hint > (byte)NpcTopicHint.MainQuest) throw new NetFormatException($"topic hint {hint}");
            var close = r.Bool();
            var openScreen = r.Byte();
            var openTarget = r.UInt32();
            topics[i] = new CreatureTopicWire(id, label, reply, hint, close, openScreen, openTarget);
        }
        return new CreatureTalkOpenMsg(entity, speaker, menuLine, farewell, topics);
    }

    private static void ForgetCreatureTalk()
    {
        uint[] offers;
        lock (Gate)
        {
            offers = CreatureTalkOffers.ToArray();
            CreatureTalkOffers.Clear();
            CreatureTalkOfferRefused.Clear();
            KnownCreatures.Clear();
            CreatureLineOpens.Clear();
        }
        foreach (var id in offers) RemoveCreatureOffer(new EntityId(id));
        CreatureTalkWindow.CloseAll();
    }
}
