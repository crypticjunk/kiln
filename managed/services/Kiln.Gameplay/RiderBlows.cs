// SPDX-License-Identifier: MIT
// Blows as on the ground for somebody in a seat that asks for it (RideSeat.GroundBlows, since 0.2.0-dev.33.31;
// docs/re/player-state.md "Blows from a seat"). The game picks a weapon's move by the bit for standing on the ground. A seated
// player counts as falling, so a held key gives the move for the air where it would give the heavy blow, and after one blow in
// the air no other comes until they stand. While a key of a blow is down, and only for the one game program that picks the
// move, such a rider has that bit. The server and the rider's own game, which runs the program ahead of it, both do this.
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;

namespace Kiln;

internal static class RiderBlows
{
    /// <summary>The handshake property of a game that does this for its own player.</summary>
    internal const string Property = "kiln.rides.blows";
    private const string Program = "player_control_action_sequence", Actor = "Actor", Input = "PlayerInput";
    private const string Without = "somebody seated strikes as in the air";
    private const long Forgets = 5000;  // milliseconds, as a screen does (SeatedRiders)

    /// <summary>Where the game keeps what somebody is in, one bit each, with the bit for standing on the ground; and which keys
    /// they hold, with those of a blow and those of a weapon's own skill.</summary>
    internal sealed record Layout(int States, ulong Ground, int Keys, ulong Blow, ulong Skill)
    {
        internal static Layout? Read(Func<string, GameType?> find)
        {
            if (find("keen::ecs::" + Actor)?.Field("currentState") is not { } states || states.Type.Resolved.Size != 8 || // kiln-game-value: not a game value: the width of a ulong
                find("keen::ecs::" + Input)?.Field("fromClient") is not { } client ||
                find("keen::ecs::ClientPlayerInputData")?.Field("digitalInput") is not { } held || held.Type.Resolved.Size != 8) // kiln-game-value: not a game value: the width of a ulong
                return null;
            var keys = find("keen::ecs::PlayerInputType");
            ulong ground = Bits(find("keen::actor::StateFlag"), "Grounded"), blow = Bits(keys, "MainhandAction"),
                skill = Bits(keys, "SpecialAbility");
            return ground != 0 && blow != 0 && skill != 0
                ? new(states.Offset, ground, client.Offset + held.Offset, blow, skill) : null;
        }

        // The value of that name, and for a key those of its tap, hold and release.
        private static ulong Bits(GameType? names, string name)
        {
            ulong bits = 0;
            if (names is { Kind: GameTypeKind.Enum })
                foreach (var (value, bit) in names.EnumValues)
                    if (bit is >= 0 and < 64 && (value == name || value.StartsWith(name + "_", StringComparison.Ordinal)))
                        bits |= 1UL << (int)bit;
            return bits;
        }
    }

    /// <summary>One world's run of the program: who has the bit from Kiln between its two stages.</summary>
    internal sealed class Stance
    {
        private readonly ConcurrentDictionary<EntityId, byte> _put = new();
        private volatile bool _takesOff;  // the stage after the program runs: without it nothing is put there

        /// <summary>Somebody has the bit: what takes it off has to run, whoever still sits.</summary>
        internal bool Holds => !_put.IsEmpty;

        /// <summary>Before the program. A weapon's own skill is left out: the game has some for the ground alone, a leap for
        /// one.</summary>
        internal void Before(EntityId who, ref byte actor, in byte input, Layout at)
        {
            if (!_takesOff) return;
            var keys = Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref Unsafe.AsRef(in input), at.Keys));
            if ((keys & at.Blow) == 0 || (keys & at.Skill) != 0) return;
            if (_put.ContainsKey(who))
            {
                _takesOff = false;  // it wasn't taken off the last time
                return;
            }
            ref var states = ref Unsafe.Add(ref actor, at.States);
            var now = Unsafe.ReadUnaligned<ulong>(ref states);
            if ((now & at.Ground) != 0) return;  // theirs already
            _put[who] = 1;
            Unsafe.WriteUnaligned(ref states, now | at.Ground);
        }

        /// <summary>After it: true when <paramref name="who"/> has the bit from <see cref="Before"/>.</summary>
        internal bool Owes(EntityId who)
        {
            _takesOff = true;
            return !_put.IsEmpty && _put.TryRemove(who, out _);
        }

        /// <summary>Takes it off again. What else the program changed stays.</summary>
        internal static void TakeOff(ref byte actor, Layout at)
        {
            ref var states = ref Unsafe.Add(ref actor, at.States);
            Unsafe.WriteUnaligned(ref states, Unsafe.ReadUnaligned<ulong>(ref states) & ~at.Ground);
        }
    }

    // The server: who gets it, told every two seconds by the seats and forgotten five after the last time.
    private static readonly ConcurrentDictionary<EntityId, long> Served = new();

    private static readonly SeatStages Server = new(Program, WorldKind.Server,
        static () => Ready(static () => !Served.IsEmpty, Serves), Without);

    private static readonly SeatStages Screen = new(Program, WorldKind.Prediction,
        static () => Ready(static () => SeatedRiders.Any, Told), Without);

    /// <summary>Whether that player's own game does this too: it predicts their blows. One with an older Kiln, or none, keeps
    /// the game's own, and so does the server for them.</summary>
    internal static Func<EntityId, bool> Plays = static rider =>
        Game.IsHostPlayer(rider) || !Network.Available ||
        Network.Peers.FirstOrDefault(p => p.Player == rider) is not { } peer || peer.Properties.ContainsKey(Property);

    /// <summary>Server, tick thread: what the seats tell the players near, for this side's own stage.</summary>
    internal static void Serve(RiderSeated seated)
    {
        if (seated.Flags != RiderSeated.GroundBlows || !Plays(seated.Rider))
        {
            Served.TryRemove(seated.Rider, out _);
            return;
        }
        Served[seated.Rider] = SeatedRiders.Now() + Forgets;
        Server.Want();
    }

    /// <summary>A player's own game, after <see cref="SeatedRiders.Heard"/>.</summary>
    internal static void Heard(RiderSeated seated)
    {
        if (seated.Sound && seated.Flags == RiderSeated.GroundBlows) Screen.Want();
    }

    /// <summary>The server has <paramref name="rider"/> strike as on the ground.</summary>
    internal static bool Serves(EntityId rider) => Served.TryGetValue(rider, out var until) && until > SeatedRiders.Now();

    private static bool Told(EntityId rider) => SeatedRiders.Sits(rider, out var flags) && flags == RiderSeated.GroundBlows;

    private static Action<ProgramWrap>? Ready(Func<bool> anybody, Func<EntityId, bool> rides)
    {
        if (!GameTypes.Available || Layout.Read(GameTypes.Find) is not { } at) return null;
        var stance = new Stance();
        return wrap => wrap.When(_ => anybody() || stance.Holds)
            .BeforeEach((ref EntityView e) =>
            {
                if (rides(e.Entity) && e.Has(Actor) && e.Has(Input))
                    stance.Before(e.Entity, ref e.WriteUnmarked<byte>(Actor), in e.Read<byte>(Input), at);
            })
            .AfterEach((ref EntityView e) =>
            {
                if (stance.Owes(e.Entity)) Stance.TakeOff(ref e.WriteUnmarked<byte>(Actor), at);
            });
    }
}
