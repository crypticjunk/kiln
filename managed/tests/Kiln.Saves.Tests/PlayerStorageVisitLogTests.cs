// SPDX-License-Identifier: MIT
// kiln#436, second half: the log lines that say what the player's copy got.
using Xunit;

namespace Kiln;

public sealed partial class PlayerStorageStoreTests
{
    // ---- what kiln.log says ----

    private static NetContext From(NetPeer peer, NetDirection direction, Action<NetChannel> register)
    {
        var channel = (NetChannel)Activator.CreateInstance(typeof(NetChannel), Hidden, null, ["kiln:character", "1", false, null, 256 * 1024], null)!;
        register(channel);
        return (NetContext)Activator.CreateInstance(typeof(NetContext), Hidden, null, [channel, peer, direction], null)!;
    }

    private static void Close(object session) => typeof(CharacterSync).GetMethod("Close", Hidden)!.Invoke(null, [session]);

    [Fact]
    public void A_visit_that_never_updated_the_players_copy_says_so_when_it_ends()
    {
        using var h = new InstanceHarness();
        using var s = new HostedSession();
        var backend = Backend.Current;
        var tap = new Tap();
        try
        {
            Backend.Current = tap;
            var type = s.Session.GetType();
            type.GetField("Local")!.SetValue(s.Session, false);
            type.GetField("Speaks")!.SetValue(s.Session, false);
            type.GetField("HelloTried")!.SetValue(s.Session, true);  // a player with Kiln, whose offer never came
            Close(s.Session);
            var line = Assert.Single(tap.With("hosted player character"));
            Assert.Contains("left; its copy was never updated in this visit", line.Text);
        }
        finally { Backend.Current = backend; }
    }

    [Fact]
    public void The_end_of_a_visit_says_the_last_revision_sent_and_the_next_join_a_copy_that_differs()
    {
        using var h = new InstanceHarness();
        using var s = new HostedSession();
        var store = InstanceHarness.Store.Storage;
        store.Native = new Persist();
        var leaving = (System.Collections.IList)typeof(CharacterSync).GetField("Leaving", Hidden)!.GetValue(null)!;
        var backend = Backend.Current;
        var tap = new Tap();
        try
        {
            Backend.Current = tap;
            store.Join(s.Character, new EntityId(1), "join", null, true, local: true);
            h.Save(1);
            CharacterSync.OnWorldSaving(SaveReason.Request);
            SaveWriter.Shared.Drain("test");
            Close(s.Session);
            HostedSession.Sessions.Clear();
            Assert.Contains("left; the last revision sent to its copy: 1", Assert.Single(tap.With(" left")).Text);

            // the same file again: nothing to say
            Offer(s);
            Assert.Empty(tap.With("this server last sent"));
            // an older file (the last update never got there, or a restored copy)
            CharacterSidecar.Apply(s.Character.Id, 0, new(), null);
            Offer(s);
            Assert.Contains("offers revision 0, this server last sent revision 1", Assert.Single(tap.With("this server last sent")).Text);
        }
        finally
        {
            Backend.Current = backend;
            leaving.Clear();
            store.Native = null;
        }
    }

    [Fact]
    public void An_acknowledgement_that_comes_after_the_session_closed_is_said_once()
    {
        using var h = new InstanceHarness();
        using var s = new HostedSession();
        var store = InstanceHarness.Store.Storage;
        store.Native = new Persist();
        var leaving = (System.Collections.IList)typeof(CharacterSync).GetField("Leaving", Hidden)!.GetValue(null)!;
        var sender = typeof(CharacterSync).GetProperty("UpdateSender", Hidden);
        var oldSender = sender?.GetValue(null);
        var backend = Backend.Current;
        var tap = new Tap();
        var sent = new List<CharUpdate>();
        try
        {
            Backend.Current = tap;
            sender?.SetValue(null, (Func<NetPeer, CharUpdate, bool>)((_, u) => { sent.Add(u); return true; }));
            var peer = ReadyPeer();
            var type = s.Session.GetType();
            type.GetField("Local")!.SetValue(s.Session, false);
            type.GetField("Peer")!.SetValue(s.Session, peer);
            store.Join(s.Character, new EntityId(1), "join", null, true);
            h.Save(1);
            CharacterSync.OnWorldSaving(SaveReason.Request);
            var revision = Assert.Single(sent).Revision;
            Close(s.Session);
            HostedSession.Sessions.Clear();
            var onAck = typeof(CharacterSync).GetMethod("OnAck", Hidden)!;
            var ctx = From(peer, NetDirection.ToServer, c => c.RegisterJson<CharAck>());
            onAck.Invoke(null, [new CharAck(s.Character.Id, revision), ctx]);
            onAck.Invoke(null, [new CharAck(s.Character.Id, revision), ctx]);
            Assert.Contains($"confirmed revision {revision} after the session closed", Assert.Single(tap.With("after the session closed")).Text);
        }
        finally
        {
            sender?.SetValue(null, oldSender);
            Backend.Current = backend;
            leaving.Clear();
            store.Native = null;
        }
    }

    [Fact]
    public void The_players_game_logs_the_revision_it_wrote_not_at_every_save()
    {
        using var h = new InstanceHarness();
        using var s = new HostedSession();
        var client = typeof(CharacterSync).GetField("_clientCharacter", Hidden)!;
        var oldClient = (Guid)client.GetValue(null)!;
        var backend = Backend.Current;
        var tap = new Tap();
        try
        {
            Backend.Current = tap;
            var onHello = typeof(CharacterSync).GetMethod("OnHello", Hidden)!;
            var onUpdate = typeof(CharacterSync).GetMethod("OnUpdate", Hidden)!;
            var ctx = From(ReadyPeer(), NetDirection.ToClient, c => { c.RegisterJson<CharAck>(); c.RegisterJson<CharOffer>(); });
            onHello.Invoke(null, [new CharHello(s.Character.Id, null, true, 204800, 0), ctx]);
            void Update(long revision, bool final) => onUpdate.Invoke(null, [new CharUpdate(s.Character.Id, revision, new(), final), ctx]);
            Update(4, false);
            Update(5, false);
            Update(6, false);
            Update(7, true);
            var info = tap.With("is on disk").Where(l => l.Level == LogLevel.Info).Select(l => l.Text).ToList();
            Assert.Equal(2, info.Count);
            Assert.Contains("revision 4", info[0]);
            Assert.Contains("revision 7", info[1]);
        }
        finally
        {
            Backend.Current = backend;
            client.SetValue(null, oldClient);
        }
    }
}
