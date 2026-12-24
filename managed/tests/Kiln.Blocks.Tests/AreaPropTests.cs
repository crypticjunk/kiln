// SPDX-License-Identifier: MIT
// 1.0: opt-in prop hitting on Kiln.Blocks area shapes (AreaBlock, AroundBlock, ConeBlock, ZoneBlock, BeamBlock).
using System.Buffers.Binary;
using System.Numerics;
using Xunit;

namespace Kiln.BlockTests;

[Collection("area props")]
public sealed class AreaPropTests : IDisposable
{
    public void Dispose()
    {
        AreaPropRuntime.ResetForTest();
        AreaPropRuntime.NativesOff = static () => false;
    }

    private static ModBlocks NewMod(string id) => new(id, 1) { ManifestClients = "mod" };

    private static string ProgramListing(ModBlocks mod) =>
        string.Join("\n---\n", mod.Programs.Values.Select(p => p.Listing));

    private static EffectBlock BlastDamage() => new()
    {
        Damage = Damage.Fire(25) + new DamageBlock { Wood = 18, Stone = 10, Metal = 5 },
    };

    [Fact]
    public void DisplayName_is_plain_English_and_never_empty()
    {
        Assert.Equal("None", PropTargets.None.DisplayName());
        Assert.Equal("Props", PropTargets.Props.DisplayName());
        Assert.Equal("Props and plants", PropTargets.PropsAndPlants.DisplayName());
        Assert.False(string.IsNullOrWhiteSpace(((PropTargets)99).DisplayName()));
    }

    [Fact]
    public void Breakable_template_filter_respects_shields_and_SpawnTime_plant_choice()
    {
        var crate = new HashSet<string> { "Destructible", "ColliderResourceComponent" };
        var crop = new HashSet<string> { "Destructible", "SpawnTime" };
        var altar = new HashSet<string> { "Destructible", "BaseIdComponent" };
        var ore = new HashSet<string> { "Destructible", "MiningNode" };
        var dummy = new HashSet<string> { "Destructible", "Faction" };
        var shielded = new HashSet<string> { "Destructible", "DamageSusceptibility" };
        var root = new HashSet<string> { "Destructible", "DynamicUpgrade" };

        Assert.False(PropAreaGeometry.IsBreakableTemplate(crate.Contains, PropTargets.None));
        Assert.True(PropAreaGeometry.IsBreakableTemplate(crate.Contains, PropTargets.Props));
        Assert.True(PropAreaGeometry.IsBreakableTemplate(crate.Contains, PropTargets.PropsAndPlants));

        Assert.False(PropAreaGeometry.IsBreakableTemplate(crop.Contains, PropTargets.Props));
        Assert.True(PropAreaGeometry.IsBreakableTemplate(crop.Contains, PropTargets.PropsAndPlants));

        foreach (var blocked in new[] { altar, ore, dummy, shielded, root })
        {
            Assert.False(PropAreaGeometry.IsBreakableTemplate(blocked.Contains, PropTargets.Props));
            Assert.False(PropAreaGeometry.IsBreakableTemplate(blocked.Contains, PropTargets.PropsAndPlants));
        }
    }

    [Fact]
    public void Geometry_tests_circle_ring_cone_beam_and_lines()
    {
        var origin = new WorldPosition(0, 1.0, 0);
        var identity = Quaternion.Identity; // +Z forward, +X right

        // Circle: includes prop standing on the floor right below chest height (y=0 vs origin.y=1.0).
        var circle = new PropAreaSpec(PropAreaKind.Circle, PropTargets.Props, 4, 0, 0, 0, 0, false, false, 0, 0, false, Knockback.None, Flinch.Light);
        Assert.True(PropAreaGeometry.Contains(circle, origin, identity, new WorldPosition(3.5, 0, 0)));
        Assert.True(PropAreaGeometry.Contains(circle, origin, identity, new WorldPosition(4.5, 0.2, 0))); // within 0.75 prop margin
        Assert.False(PropAreaGeometry.Contains(circle, origin, identity, new WorldPosition(5.5, 0, 0)));

        // Ring: excludes center hole and outside radius.
        var ring = new PropAreaSpec(PropAreaKind.Ring, PropTargets.Props, 6, 3, 0, 0, 0, false, false, 0, 0, false, Knockback.None, Flinch.Light);
        Assert.False(PropAreaGeometry.Contains(ring, origin, identity, new WorldPosition(1, 0, 0)));
        Assert.True(PropAreaGeometry.Contains(ring, origin, identity, new WorldPosition(4.5, 0, 0)));
        Assert.False(PropAreaGeometry.Contains(ring, origin, identity, new WorldPosition(8, 0, 0)));

        // Cone (60 degrees around +Z): ahead inside, behind & wide-side outside.
        var cone = new PropAreaSpec(PropAreaKind.Cone, PropTargets.Props, 8, 0, 60, 0, 0, false, false, 0, 0, false, Knockback.None, Flinch.Light);
        Assert.True(PropAreaGeometry.Contains(cone, origin, identity, new WorldPosition(0, 0, 5)));
        Assert.False(PropAreaGeometry.Contains(cone, origin, identity, new WorldPosition(5, 0, 1)));
        Assert.False(PropAreaGeometry.Contains(cone, origin, identity, new WorldPosition(0, 0, -4)));

        // Beam along +Z (range 10, width 2): on line inside, beside outside, past end outside.
        var beam = new PropAreaSpec(PropAreaKind.Beam, PropTargets.Props, 10, 0, 0, 0, 2, false, false, 0, 0, false, Knockback.None, Flinch.Light);
        Assert.True(PropAreaGeometry.Contains(beam, origin, identity, new WorldPosition(0.5, 0.5, 6)));
        Assert.False(PropAreaGeometry.Contains(beam, origin, identity, new WorldPosition(3, 0.5, 6)));
        Assert.False(PropAreaGeometry.Contains(beam, origin, identity, new WorldPosition(0, 0.5, 12)));

        // Across wall (length 8 along +X centered on origin, width 2): side-to-side hits, deep forward misses.
        var wall = new PropAreaSpec(PropAreaKind.Line, PropTargets.Props, 0, 0, 0, 8, 2, true, false, 0, 0, false, Knockback.None, Flinch.Light);
        Assert.True(PropAreaGeometry.Contains(wall, origin, identity, new WorldPosition(-3.8, 0.5, 0.5)));
        Assert.True(PropAreaGeometry.Contains(wall, origin, identity, new WorldPosition(3.8, 0.5, -0.5)));
        Assert.False(PropAreaGeometry.Contains(wall, origin, identity, new WorldPosition(0, 0.5, 3)));

        // Grounded line consults groundedHit callback and falls back when null.
        var grounded = new PropAreaSpec(PropAreaKind.Line, PropTargets.Props, 0, 0, 0, 8, 2, true, true, 4, 0, false, Knockback.None, Flinch.Light);
        Assert.True(PropAreaGeometry.Contains(grounded, origin, identity, new WorldPosition(0, 50, 0), _ => true));
        Assert.False(PropAreaGeometry.Contains(grounded, origin, identity, new WorldPosition(0, 0.5, 0), _ => false));
        Assert.True(PropAreaGeometry.Contains(grounded, origin, identity, new WorldPosition(2, 0.5, 0), _ => null));

        // BoundingBox clamps to MaxColliderExtent.
        var huge = new PropAreaSpec(PropAreaKind.Circle, PropTargets.Props, 500, 0, 0, 0, 0, false, false, 0, 0, false, Knockback.None, Flinch.Light);
        var (_, half) = PropAreaGeometry.BoundingBox(huge, origin, identity);
        Assert.True(half.X <= Queries.MaxColliderExtent && half.Y <= Queries.MaxColliderExtent && half.Z <= Queries.MaxColliderExtent);
    }

    [Fact]
    public void Default_None_preserves_exact_bytecode_and_emits_no_AreaProps()
    {
        var modA = NewMod("ap-same");
        Compiler.Lower(modA, "nova", new SpellBlock
        {
            Name = "Nova",
            Cast = new CastBlock { ManaCost = 10 },
            Delivery = new AroundBlock { Radius = 5, Effects = [BlastDamage()] },
        });
        var modB = NewMod("ap-same");
        Compiler.Lower(modB, "nova", new SpellBlock
        {
            Name = "Nova",
            Cast = new CastBlock { ManaCost = 10 },
            Delivery = new AroundBlock { Radius = 5, HitProps = PropTargets.None, Effects = [BlastDamage()] },
        });
        Assert.Equal(modA.Programs.Values.Single().Blob, modB.Programs.Values.Single().Blob);
        Assert.DoesNotContain("kiln.AreaProps", ProgramListing(modA));
    }

    [Fact]
    public void HitProps_emits_AreaProps_on_Area_Around_Cone_Zone_Beam_and_ChannelBeam()
    {
        var areaMod = NewMod("ap-area");
        Compiler.Lower(areaMod, "bolt", new SpellBlock
        {
            Name = "Fireball",
            Cast = new CastBlock { ManaCost = 10 },
            Delivery = new ProjectileBlock
            {
                OnImpact = [new EffectBlock { Area = new AreaBlock { Radius = 4, HitProps = PropTargets.Props, Effects = [BlastDamage()] } }],
            },
        });
        Assert.Contains("kiln.AreaProps(", ProgramListing(areaMod));

        var aroundMod = NewMod("ap-around");
        Compiler.Lower(aroundMod, "shock", new SpellBlock
        {
            Name = "Shockwave",
            Cast = new CastBlock { ManaCost = 10 },
            Delivery = new AroundBlock { Radius = 5, HitProps = PropTargets.Props, Effects = [BlastDamage()] },
        });
        Assert.Contains("kiln.AreaProps(", ProgramListing(aroundMod));

        var coneMod = NewMod("ap-cone");
        Compiler.Lower(coneMod, "breath", new SpellBlock
        {
            Name = "Flame Breath",
            Cast = new CastBlock { ManaCost = 10 },
            Delivery = new ConeBlock { Range = 7, Angle = 60, HitProps = PropTargets.PropsAndPlants, Effects = [BlastDamage()] },
        });
        Assert.Contains("kiln.AreaProps(", ProgramListing(coneMod));

        var zoneMod = NewMod("ap-zone");
        Compiler.Lower(zoneMod, "wall", new SpellBlock
        {
            Name = "Flame Wall",
            Cast = new CastBlock { ManaCost = 10 },
            Delivery = new ZoneBlock
            {
                Shape = AreaShape.Line, Length = 8, Width = 2, Across = true, FollowsGround = true,
                Seconds = 6, TickEvery = 1, HitProps = PropTargets.Props,
                OnStart = [BlastDamage()], Effects = [BlastDamage()],
            },
        });
        // Both onStart and effects emit kiln.AreaProps.
        Assert.Equal(2, ProgramListing(zoneMod).Split("kiln.AreaProps(").Length - 1);

        var beamMod = NewMod("ap-beam");
        Compiler.Lower(beamMod, "ray", new SpellBlock
        {
            Name = "Scorching Ray",
            Cast = new CastBlock { ManaCost = 10 },
            Delivery = new BeamBlock { Range = 15, Width = 1.5f, Seconds = 2, HitProps = PropTargets.Props, Effects = [BlastDamage()] },
        });
        Assert.Contains("kiln.AreaProps(", ProgramListing(beamMod));

        var channelMod = NewMod("ap-chan");
        Compiler.Lower(channelMod, "chan", new SpellBlock
        {
            Name = "Cutter Beam",
            Cast = new CastBlock { Channel = new ChannelBlock { ManaPerSecond = 5 } },
            Delivery = new BeamBlock { Range = 15, Width = 1.5f, HitProps = PropTargets.Props, Effects = [BlastDamage()] },
        });
        Assert.Contains("kiln.AreaProps(", ProgramListing(channelMod));
    }

    [Fact]
    public void Eternal_twin_preserves_HitProps_and_JSON_parses_hitProps()
    {
        var spell = BlockJson.Parse<SpellBlock>("""
            {
              "name": "Quake",
              "cast": { "manaCost": 15 },
              "delivery": {
                "type": "around",
                "radius": 6,
                "hitProps": "propsAndPlants",
                "effects": [ { "damage": { "blunt": 20, "stone": 12 } } ]
              },
              "eternal": { "damage": { "mul": 1.25 }, "delivery": { "radius": { "mul": 1.5 } } }
            }
            """);
        Assert.Equal(PropTargets.PropsAndPlants, ((AroundBlock)spell.Delivery).HitProps);
        var mod = NewMod("ap-eternal");
        Compiler.Lower(mod, "quake", spell);
        // Both base delivery and eternal delivery emit kiln.AreaProps.
        Assert.Equal(2, ProgramListing(mod).Split("kiln.AreaProps(").Length - 1);

        var effect = BlockJson.Parse<EffectBlock>("""
            { "area": { "radius": 4, "hitProps": "props", "effects": [ { "damage": { "fire": 10, "wood": 8 } } ] } }
            """);
        Assert.Equal(PropTargets.Props, effect.Area!.HitProps);
    }

    [Fact]
    public void Invalid_HitProps_enum_is_refused_and_NativesOff_skips_emission()
    {
        var mod = NewMod("ap-bad");
        var err = Assert.Throws<BlockError>(() => Compiler.Lower(mod, "bad", new SpellBlock
        {
            Name = "Bad",
            Cast = new CastBlock(),
            Delivery = new AroundBlock { Radius = 4, HitProps = (PropTargets)99, Effects = [BlastDamage()] },
        }));
        Assert.Equal("delivery.hitProps", err.Field);

        AreaPropRuntime.NativesOff = static () => true;
        var offMod = NewMod("ap-off");
        Compiler.Lower(offMod, "nova", new SpellBlock
        {
            Name = "Nova",
            Cast = new CastBlock(),
            Delivery = new AroundBlock { Radius = 4, HitProps = PropTargets.Props, Effects = [BlastDamage()] },
        });
        Assert.DoesNotContain("kiln.AreaProps", ProgramListing(offMod));
    }

    [Fact]
    public void ProcessTick_merges_multi_damage_enforces_one_hit_per_prop_per_step_and_defers_overlap()
    {
        AreaPropRuntime.ResetForTest();

        var crateTpl = Guid.NewGuid();
        var plantTpl = Guid.NewGuid();
        var caster = new EntityId(1);
        var crate = new EntityId(10000);
        var plant = new EntityId(10001);
        var positions = new Dictionary<EntityId, WorldPosition>
        {
            [crate] = new WorldPosition(2, 0, 0),
            [plant] = new WorldPosition(3, 0, 0),
        };
        var templates = new Dictionary<EntityId, Guid>
        {
            [crate] = crateTpl,
            [plant] = plantTpl,
        };
        AreaPropRuntime.ExistsOf = e => e == caster || positions.ContainsKey(e);
        AreaPropRuntime.PositionOf = e => positions.TryGetValue(e, out var p) ? p : null;
        AreaPropRuntime.HasComponent = (_, _) => false;
        AreaPropRuntime.InspectOf = e => templates.TryGetValue(e, out var g)
            ? new EntityInfo(e, g, "Prop", positions[e], 0, false, 0, null, EntityId.None)
            : null;
        AreaPropRuntime.IsBreakableTemplateOf = (g, targets) =>
            g == crateTpl || (g == plantTpl && targets == PropTargets.PropsAndPlants);
        AreaPropRuntime.QueryColliders = (_, _, _) =>
            new EntityQueryResult(true, null, [crate, plant], 2, false);

        var dispatched = new List<(ulong Step, EntityId Caster, AreaPropRuntime.PropHit[] Hits)>();
        ulong currentStep = 0;
        AreaPropRuntime.DispatchOverride = (_, c, _, hits) => dispatched.Add((currentStep, c, hits));

        var specPropsOnly = AreaPropRuntime.AddSpec(new PropAreaSpec(
            PropAreaKind.Circle, PropTargets.Props, 5, 0, 0, 0, 0, false, false, 0, 0x04, false, Knockback.None, Flinch.Light));
        var specWithPlants = AreaPropRuntime.AddSpec(new PropAreaSpec(
            PropAreaKind.Circle, PropTargets.PropsAndPlants, 5, 0, 0, 0, 0, false, false, 0, 0x04, false, Knockback.None, Flinch.Light));

        var dmgA = new DamageSetup { Fire = 10, Wood = 6 }.ToBytes();
        var dmgB = new DamageSetup { Blunt = 5, Wood = 4 }.ToBytes();
        var origin = new WorldPosition(0, 1, 0);

        // Step 10: impact 1 has two damage effects (merged into 1 hit with Wood=10, Fire=10, Blunt=5),
        // and impact 2 overlaps the same crate + hits the plant (crate deferred to step 11, plant hit on step 10).
        AreaPropRuntime.EnqueueForTest(new(1, new EntityId(50), caster, origin, Quaternion.Identity, dmgA, 1f, specPropsOnly));
        AreaPropRuntime.EnqueueForTest(new(1, new EntityId(50), caster, origin, Quaternion.Identity, dmgB, 1f, specPropsOnly));
        AreaPropRuntime.EnqueueForTest(new(2, new EntityId(51), caster, origin, Quaternion.Identity, dmgA, 1f, specWithPlants));

        currentStep = 10;
        AreaPropRuntime.ProcessTick(10);

        Assert.Single(dispatched);
        Assert.Equal(2, dispatched[0].Hits.Length);
        var crateHit = Assert.Single(dispatched[0].Hits, h => h.Target == crate);
        var merged = DamageSetup.From(crateHit.Damage);
        Assert.Equal(10f, merged.Fire);
        Assert.Equal(5f, merged.Blunt);
        Assert.Equal(10f, merged.Wood);
        Assert.Single(dispatched[0].Hits, h => h.Target == plant);

        // Step 11: deferred hit on crate fires cleanly because crate still stands within 0.5 m.
        dispatched.Clear();
        currentStep = 11;
        AreaPropRuntime.ProcessTick(11);
        Assert.Single(dispatched);
        var deferredHit = Assert.Single(dispatched[0].Hits);
        Assert.Equal(crate, deferredHit.Target);
        Assert.Equal(6f, DamageSetup.From(deferredHit.Damage).Wood);

        // If a deferred prop disappears or moves before its due step, the deferred hit is dropped.
        dispatched.Clear();
        AreaPropRuntime.EnqueueForTest(new(3, new EntityId(52), caster, origin, Quaternion.Identity, dmgA, 1f, specPropsOnly));
        AreaPropRuntime.EnqueueForTest(new(4, new EntityId(53), caster, origin, Quaternion.Identity, dmgB, 1f, specPropsOnly));
        currentStep = 12;
        AreaPropRuntime.ProcessTick(12);
        Assert.Single(dispatched);
        dispatched.Clear();
        positions.Remove(crate); // destroyed!
        currentStep = 13;
        AreaPropRuntime.ProcessTick(13);
        Assert.Empty(dispatched);
    }

    [Fact]
    public void HitProgram_compiles_cleanly_with_AreaPropNext_and_applyDamage()
    {
        var b = AreaPropRuntime.BuildHitProgram();
        var (guid, blob) = b.Build("kiln.blocks");
        Assert.NotEqual(Guid.Empty, guid);
        Assert.NotEmpty(blob);
        var listing = b.Listing.ToString();
        Assert.Contains("kiln.AreaPropNext(", listing);
        Assert.Contains("applyDamage(", listing);
    }
}
