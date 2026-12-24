// SPDX-License-Identifier: MIT
// End-phase lab probe for Part 2: DriveFlightVelocity / ReadFlight when the server stops moving a flying creature
// because every player is horizontally far from it (~268 m+ along the ground, while 400 m straight up still moves).
//
// Commands (run as a joined player or lab bot):
//   /flight-probe spawn    — spawn a stock flying creature 150 m up, circle at 20 m/s, verify Airborne/Accepted
//   /flight-probe status   — report phase, result, drive result, ReadFlight.Velocity, actual 1 s speed, horizontal dist
//   /flight-probe far      — teleport player 280 m horizontally aside; verify Suspended + Velocity == 0 + actual ~0 m/s
//   /flight-probe high     — spawn flyer 400 m straight above player; verify Airborne/Accepted + moving
//   /flight-probe back     — teleport player back near the creature; verify Airborne/Accepted + moving again
//   /flight-probe cleanup  — release lease and destroy creature
using System.Numerics;
using Kiln;

namespace FlightSuspendedLab;

public sealed class FlightSuspendedLabMod : Mod
{
    private const string Tag = "flight-suspended-lab";
    private const string FlyerTemplate = "Enemy_Vulture_Hover_Roaming_Coldheights";
    private const float CircleSpeedMps = 20f;
    private const float CircleRadiusM = 60f;

    private EntityRef _flyer;
    private ControlLeaseId _lease;
    private WorldPosition _center;
    private WorldPosition _homePlayerPos;
    private double _angle;
    private FlightResult _lastDriveResult = FlightResult.NotStarted;
    private FlightReading _lastReading;
    private readonly Queue<(ulong Step, WorldPosition Pos)> _history = new();
    private double _measuredMps;
    private bool _active;

    public override void OnLoad()
    {
        Commands.Register("flight-probe", OnCommand,
            usage: "<spawn|status|far|high|back|cleanup>",
            description: "Flight suspended lab probe");
        Context.Tick.Pre += OnTick;
        Log.Info($"{Tag}: ready (/flight-probe spawn|status|far|high|back|cleanup)");
    }

    public override void OnUnload()
    {
        Context.Tick.Pre -= OnTick;
        Cleanup();
    }

    private void OnCommand(CommandContext ctx)
    {
        var verb = ctx.Args.Count > 0 ? ctx.Args[0].ToLowerInvariant() : "status";
        var player = ctx.Source.IsPlayer ? ctx.Source.Player : EntityId.None;
        switch (verb)
        {
            case "spawn":
                _ = SpawnAsync(player, 150.0);
                ctx.Reply("spawning flying creature 150 m above you...");
                break;
            case "high":
                _ = SpawnAsync(player, 400.0);
                ctx.Reply("spawning flying creature 400 m straight above you...");
                break;
            case "far":
                if (!player.IsNone && World.Position(player) is { } p)
                {
                    if (_homePlayerPos == default) _homePlayerPos = p;
                    var dest = new WorldPosition(_homePlayerPos.X + 280.0, _homePlayerPos.Y + 5.0, _homePlayerPos.Z);
                    _ = Teleport.To(player, dest);
                    ctx.Reply("teleporting player 280 m horizontally aside; check /flight-probe status after 2 s");
                }
                else
                    ctx.Reply("no player position available");
                break;
            case "back":
                if (!player.IsNone && _homePlayerPos != default)
                {
                    _ = Teleport.To(player, _homePlayerPos);
                    ctx.Reply("teleporting player back; check /flight-probe status after 2 s");
                }
                else
                    ctx.Reply("no saved player position");
                break;
            case "cleanup":
                Cleanup();
                ctx.Reply("cleaned up");
                break;
            default:
                ctx.Reply(FormatStatus(player));
                break;
        }
    }

    private async Task SpawnAsync(EntityId playerId, double heightAbovePlayer)
    {
        try
        {
            Cleanup();
            if (playerId.IsNone || World.Position(playerId) is not { } p)
            {
                Log.Info($"{Tag}: FAIL no player position");
                return;
            }
            _homePlayerPos = p;
            _center = new WorldPosition(p.X, p.Y + heightAbovePlayer, p.Z);
            var startPos = new WorldPosition(_center.X + CircleRadiusM, _center.Y, _center.Z);
            _flyer = EntityRef.Of(await Spawn.Entity(FlyerTemplate, startPos, 0f,
                new SpawnOptions { Tag = Tag, Flags = SpawnFlags.Transient }));
            if (!_flyer.HasSerial)
            {
                Log.Info($"{Tag}: FAIL could not spawn {FlyerTemplate}");
                return;
            }
            var req = CreatureControl.Acquire(_flyer, ControlRole.PetFollow, CreatureControl.NewRequestId());
            if (!req.Ok)
            {
                Log.Info($"{Tag}: FAIL acquire refused: {req.Reason}");
                return;
            }
            _lease = req.Lease;
            var granted = await CreatureControl.WaitActive(_lease, 5.0);
            if (!granted.Ok)
            {
                Log.Info($"{Tag}: FAIL lease did not activate: {granted.Reason}");
                return;
            }
            var snap = CreatureControl.Inspect(_lease);
            if (snap is null || !snap.CanDrive)
            {
                Log.Info($"{Tag}: FAIL no driving snapshot");
                return;
            }
            var profile = new FlightProfile(CircleSpeedMps, 10f, 30f, float.PositiveInfinity);
            var takeOff = CreatureControl.TakeOff(snap, new FlightTakeOff { Mode = FlightMode.Hover, Profile = profile });
            Log.Info($"{Tag}: INFO spawned {_flyer.Id} at +{heightAbovePlayer:F0} m, TakeOff={takeOff.Phase}/{takeOff.Result}");
            _angle = 0;
            _active = true;
        }
        catch (Exception ex)
        {
            Log.Info($"{Tag}: FAIL exception in SpawnAsync: {ex.Message}");
        }
    }

    private void OnTick(in TickInfo tick)
    {
        if (!_active || _lease == default) return;
        var snap = CreatureControl.Inspect(_lease);
        if (snap is null || !snap.CanDrive) return;

        _lastReading = CreatureControl.ReadFlight(snap);
        if (World.Position(_flyer.Id) is { } pos)
        {
            _history.Enqueue((tick.Step, pos));
            while (_history.Count > 1 && tick.Step - _history.Peek().Step > 60)
                _history.Dequeue();
            var oldest = _history.Peek();
            var dt = (tick.Step - oldest.Step) / 60.0;
            if (dt >= 0.5)
            {
                var dx = pos.X - oldest.Pos.X;
                var dy = pos.Y - oldest.Pos.Y;
                var dz = pos.Z - oldest.Pos.Z;
                _measuredMps = Math.Sqrt(dx * dx + dy * dy + dz * dz) / dt;
            }
        }

        _angle += (CircleSpeedMps / CircleRadiusM) * (1.0 / 60.0);
        var tx = (float)(-Math.Sin(_angle));
        var tz = (float)Math.Cos(_angle);
        var dir = new Vector3(tx, 0f, tz);
        _lastDriveResult = CreatureControl.DriveFlightVelocity(snap, new FlightVelocity(dir * CircleSpeedMps, dir));
    }

    private string FormatStatus(EntityId player)
    {
        if (!_active) return $"{Tag}: inactive";
        var hdist = double.NaN;
        var vdist = double.NaN;
        if (!player.IsNone && World.Position(player) is { } p && World.Position(_flyer.Id) is { } f)
        {
            hdist = double.Hypot(f.X - p.X, f.Z - p.Z);
            vdist = f.Y - p.Y;
        }
        var readSpeed = _lastReading.Velocity.Length();
        var line = $"{Tag}: phase={_lastReading.Phase} result={_lastReading.Result} drive={_lastDriveResult} " +
                   $"readVel={readSpeed:F2} m/s actualVel={_measuredMps:F2} m/s hdist={hdist:F1} m vdist={vdist:F1} m";
        Log.Info(line);
        return line;
    }

    private void Cleanup()
    {
        _active = false;
        _history.Clear();
        _measuredMps = 0;
        if (_lease != default)
        {
            try { _ = CreatureControl.Release(_lease); } catch { }
            _lease = default;
        }
        if (_flyer.HasSerial)
        {
            try { Spawn.DestroyIfAlive(_flyer); } catch { }
            _flyer = default;
        }
    }
}
