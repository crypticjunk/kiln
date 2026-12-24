// SPDX-License-Identifier: MIT
// End-phase lab probe for Part 1 (joint-attached creature hit shapes).
// Logs EntityHurtEvent, EntityKnockbackEvent and EntityDamagedEvent with HitShapeName & HitShapeDamageFactor,
// and provides chat commands to inspect parts, toggle shapes by name, override hurt damage, and rescale creatures live.
using Kiln;

namespace HitShapesLab;

public sealed class HitShapesLabMod : Mod
{
    private int? _overrideAmount;
    private readonly List<IDisposable> _subs = [];

    public override void OnLoad()
    {
        _subs.Add(Events.On<EntityHurtEvent>(e =>
        {
            Log.Info($"[hit-shapes-lab] HURT target={e.Target.Value} part={e.Part.Value} shape={e.HitShapeName ?? "<none>"} " +
                     $"factor={e.HitShapeDamageFactor:F2} orig={e.OriginalAmount} amt={e.Amount}");
            if (_overrideAmount is { } forced && e.HitShapeName != null)
            {
                e.Amount = forced;
                Log.Info($"[hit-shapes-lab] HURT hook overrode amount -> {e.Amount}");
            }
        }));

        _subs.Add(Events.On<EntityKnockbackEvent>(e =>
        {
            if (e.HitShapeName != null || e.HitShapeDamageFactor != 1f)
                Log.Info($"[hit-shapes-lab] KB target={e.Target.Value} part={e.Part.Value} shape={e.HitShapeName ?? "<none>"} factor={e.HitShapeDamageFactor:F2}");
        }));

        _subs.Add(Events.On<EntityDamagedEvent>(e =>
        {
            if (e.HitShapeName != null || e.HitShapeDamageFactor != 1f)
                Log.Info($"[hit-shapes-lab] DAMAGED target={e.Target.Value} root={e.RootTarget.Value} shape={e.HitShapeName ?? "<none>"} " +
                         $"factor={e.HitShapeDamageFactor:F2} amt={e.Amount}");
        }));

        Commands.Register("hitshapes", OnCommand,
            usage: "inspect <id> | toggle <id> <name> <on|off> | state <id> <name> | scale <id> <factor> | override <amount|off>",
            description: "Inspect, toggle, or scale custom creature hit shapes");
    }

    public override void OnUnload()
    {
        foreach (var s in _subs) s.Dispose();
        _subs.Clear();
    }

    private void OnCommand(CommandContext ctx)
    {
        var args = ctx.Args;
        if (args.Count == 0)
        {
            ctx.Reply("Usage: /hitshapes inspect <id> | toggle <id> <name> <on|off> | state <id> <name> | scale <id> <factor> | override <amount|off>");
            return;
        }
        switch (args[0].ToLowerInvariant())
        {
            case "inspect" when args.Count >= 2 && uint.TryParse(args[1], out var id):
            {
                var parts = CreatureHitShapes.Get(new EntityId(id));
                ctx.Reply($"Entity {id}: {parts.Count} hit shape part(s)");
                foreach (var p in parts)
                    Log.Info($"[hit-shapes-lab] PART parent={id} part={p.PartEntity.Value} joint={p.Joint ?? $"#{p.JointIndex}"} " +
                             $"name={p.Name ?? "<unnamed>"} factor={p.DamageFactor:F2} enabled={p.Enabled} active={p.Active}");
                break;
            }
            case "toggle" when args.Count >= 4 && uint.TryParse(args[1], out var id):
            {
                var on = args[3].Equals("on", StringComparison.OrdinalIgnoreCase) || args[3] == "1" || args[3].Equals("true", StringComparison.OrdinalIgnoreCase);
                var n = Creatures.Of(new EntityId(id)).SetHitShapeEnabled(args[2], on);
                var now = Creatures.Of(new EntityId(id)).IsHitShapeEnabled(args[2]);
                var msg = $"toggle entity={id} name={args[2]} -> matched={n} now={now}";
                Log.Info($"[hit-shapes-lab] {msg}");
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
                Log.Info($"[hit-shapes-lab] {msg}");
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
