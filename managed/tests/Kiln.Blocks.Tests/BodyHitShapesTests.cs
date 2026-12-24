// SPDX-License-Identifier: MIT
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace Kiln.BlockTests;

public sealed class BodyHitShapesTests : IDisposable
{
    private readonly NpcFixtureScope _npc = new();
    private readonly string _root = Path.Combine(Path.GetTempPath(), "kiln-hit-shapes-" + Guid.NewGuid().ToString("N"));
    private readonly Guid _skelGuid = new("aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeee0001");
    private readonly Guid _graphGuid = new("aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeee0002");
    private readonly Guid _modelGuid = new("aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeee0003");

    public BodyHitShapesTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "assets", "cooked"));
        Directory.CreateDirectory(Path.Combine(_root, "models"));
        File.WriteAllText(Path.Combine(_root, "models", "creature.glb"), "{}");
    }

    public void Dispose()
    {
        HitShapesRuntime.BackendOverride = null;
        _npc.Dispose();
        if (Directory.Exists(_root)) Directory.Delete(_root, true);
    }

    private void WriteCooked(string graphFile, IReadOnlyList<string>? joints, bool includeRest = true)
    {
        var graph = new JsonObject
        {
            ["guid"] = _graphGuid.ToString(),
            ["skeleton"] = _skelGuid.ToString(),
            ["states"] = new JsonObject
            {
                ["Idle"] = new JsonObject { ["id"] = "0x1490bed7", ["guid"] = "2e701760-3fb1-4e08-b14a-4e012cac15d0", ["engine"] = "Idle" },
            },
            ["slots"] = new JsonObject(),
        };
        if (joints != null)
        {
            graph["jointCount"] = joints.Count;
            graph["joints"] = new JsonArray(joints.Select(j => (JsonNode)JsonValue.Create(j)!).ToArray());
            if (includeRest)
            {
                var rest = new JsonArray();
                for (var i = 0; i < joints.Count; i++)
                    rest.Add(new JsonArray(new JsonArray(0.0, i * 0.1, 0.0), new JsonArray(0.0, 0.0, 0.0, 1.0)));
                graph["jointRest"] = rest;
            }
        }
        File.WriteAllText(Path.Combine(_root, "assets", "cooked", graphFile), graph.ToJsonString());

        var model = new JsonObject
        {
            ["guid"] = _modelGuid.ToString(),
            ["skeleton"] = _skelGuid.ToString(),
            ["boundingBox"] = new JsonObject
            {
                ["min"] = new JsonObject { ["x"] = -1.0, ["y"] = 0.0, ["z"] = -1.0 },
                ["max"] = new JsonObject { ["x"] = 1.0, ["y"] = 2.0, ["z"] = 1.0 },
            },
        };
        File.WriteAllText(Path.Combine(_root, "assets", "cooked", "models_creature.model.json"), model.ToJsonString());
    }

    private (CreatureHandle Handle, Lowered Low) CompileCreature(string name, BodyBlock body)
    {
        var mod = new ModBlocks("hs-test", 1) { ManifestClients = "mod", BootDirectory = _root };
        var (handle, low, _) = Compiler.Lower(mod, name, new CreatureBlock
        {
            Name = "Test Creature",
            Body = body,
            Animation = new AnimationBlock { Clips = "models/creature.glb", Idle = "Idle" },
            AI = AIs.Still,
        });
        return (Assert.IsType<CreatureHandle>(handle), low);
    }

    [Fact]
    public void Thirty_shapes_across_24_joints_use_zero_slots_and_strip_parent_combat_colliders()
    {
        var joints = Enumerable.Range(0, 24).Select(i => $"joint_{i:D2}").ToArray();
        WriteCooked("serpent.animation.graph.json", joints);

        // 30 shapes across 24 joints: multiple shapes per joint, boxes + capsules + spheres, 0 AttachmentSlots consumed!
        var shapes = new List<HitShapeBlock>();
        for (var i = 0; i < 24; i++)
        {
            shapes.Add(HitShapeBlock.Box(joints[i], new Vector3(0.4f, 0.3f, 0.35f), new Vector3(0.1f, 0f, 0f),
                name: i == 0 ? "head" : $"seg_{i:D2}", damageFactor: i == 0 ? 2.0f : 1.0f));
        }
        // Add 6 extra shapes sharing joints (two shapes on head, capsule on joint_01, sphere on joint_02, etc.)
        shapes.Add(HitShapeBlock.Box("joint_00", new Vector3(0.25f, 0.2f, 0.25f), new Vector3(0.5f, 0.1f, 0f), name: "head", damageFactor: 2.0f));
        shapes.Add(HitShapeBlock.Capsule("joint_01", 0.3f, 0.75f, new Vector3(0.2f, 0.0f, 0.0f), name: "neck"));
        shapes.Add(HitShapeBlock.Sphere("joint_02", 0.45f, new Vector3(0f, 0.2f, 0f), name: "crest", damageFactor: 1.5f));
        shapes.Add(HitShapeBlock.Box("joint_03", new Vector3(0.5f, 0.4f, 0.5f), name: "shell", damageFactor: 0.25f));
        shapes.Add(HitShapeBlock.Box("joint_04", new Vector3(0.5f, 0.4f, 0.5f), name: "shell", damageFactor: 0.25f));
        shapes.Add(HitShapeBlock.Capsule("joint_05", 0.2f, 0.4f, name: "claw_L", damageFactor: 0.0f, enabled: false));

        var body = new BodyBlock { Model = "models/creature.glb", HitShapes = shapes };
        var (handle, low) = CompileCreature("serpent", body);

        Assert.Equal(30, handle.HitShapes.Count);
        Assert.Empty(handle.AttachmentPoints);
        Assert.All(handle.HitShapes, s => Assert.False(string.IsNullOrWhiteSpace(s.DisplayName)));

        var templates = low.Json["templates"]!.AsArray();
        // Template 0 is the parent creature clone: must strip parent Combat colliders!
        var parentTpl = templates[0]!.AsObject();
        Assert.True((bool)parentTpl["stripCombatColliders"]!);

        // Child collider templates follow:
        // joint_00 has 2 boxes with identical (name="head", factor=2.0, enabled=true, kind=Box) -> merged into 1 child template!
        var headTpl = templates.Select(n => n!.AsObject())
            .Single(t => t["name"]!.GetValue<string>() == "hs-test.serpent.hs.0");
        Assert.Equal(BodyHitShapes.BaseColliderTemplate, (string)headTpl["base"]!);
        Assert.Equal("BoxColliderData", (string)headTpl["growArrays"]!["ColliderResourceComponent.colliders[0].dataArray"]!["type"]!);
        Assert.Equal(3, (int)headTpl["growArrays"]!["ColliderResourceComponent.colliders[0].dataArray"]!["count"]!);
        Assert.Equal(2, (int)headTpl["growArrays"]!["ColliderResourceComponent.colliders[0].joltObjects[0].shapeIndexList"]!);
        Assert.False((bool)headTpl["fields"]!["ColliderResourceComponent.colliders[0].dataArray[0].enabled"]!);
        Assert.Equal(1, (int)headTpl["fields"]!["ColliderResourceComponent.colliders[0].joltObjects[0].shapeIndexList[0]"]!);
        Assert.Equal(2, (int)headTpl["fields"]!["ColliderResourceComponent.colliders[0].joltObjects[0].shapeIndexList[1]"]!);
        // Child templates always start with ServerToggleState.state == false so Spawn.TryEntity (scale 1.0, parent root)
        // never builds a stale scale-1.0 Jolt shape; kiln_hit_shapes writes initial pose + scale and transitions 0 -> 1.
        Assert.False((bool)headTpl["fields"]!["ServerToggleState.state"]!);
        Assert.False((bool)headTpl["fields"]!["ColliderResourceComponent.colliders[0].dataArray[1].colliderModeSetup.death"]!);
        Assert.False((bool)headTpl["fields"]!["ColliderResourceComponent.colliders[0].dataArray[1].colliderModeSetup.divingDeath"]!);
        Assert.Contains("ServerToggleState", headTpl["addComponents"]!.AsArray().Select(x => x!.GetValue<string>()));

        // Verify capsule X-axis alignment: center (0.2, 0, 0), halfLength 0.75 along +X -> bottom sphere at (-0.55, 0, 0), length 1.5
        var summary = low.Json["hitShapes"]!.AsArray();
        var neckIdx = summary.Select((n, idx) => (n!.AsObject(), idx)).Single(x => (string?)x.Item1["name"] == "neck").idx;
        var neckTpl = templates[1 + neckIdx]!.AsObject();
        var neckFields = neckTpl["fields"]!.AsObject();
        Assert.Equal(-0.55f, (float)neckFields["ColliderResourceComponent.colliders[0].dataArray[0].offset.x"]!, 3);
        Assert.Equal(0f, (float)neckFields["ColliderResourceComponent.colliders[0].dataArray[0].offset.y"]!, 3);
        Assert.Equal(1.5f, (float)neckFields["ColliderResourceComponent.colliders[0].dataArray[0].shape.length"]!, 3);
        Assert.Equal(0.3f, (float)neckFields["ColliderResourceComponent.colliders[0].dataArray[0].shape.radius"]!, 3);
        Assert.Equal(0, (int)neckFields["ColliderResourceComponent.colliders[0].joltObjects[0].shapeIndexList[0]"]!);

        // Verify sphere group uses SphereColliderData and skips dataArray[0]
        var crestIdx = summary.Select((n, idx) => (n!.AsObject(), idx)).Single(x => (string?)x.Item1["name"] == "crest").idx;
        var crestTpl = templates[1 + crestIdx]!.AsObject();
        Assert.Equal("SphereColliderData", (string)crestTpl["growArrays"]!["ColliderResourceComponent.colliders[0].dataArray"]!["type"]!);
        Assert.Equal(0.45f, (float)crestTpl["fields"]!["ColliderResourceComponent.colliders[0].dataArray[1].shape.radius"]!, 3);
        Assert.Equal(1, (int)crestTpl["fields"]!["ColliderResourceComponent.colliders[0].joltObjects[0].shapeIndexList[0]"]!);

        // Verify disabled-at-spawn claw_L starts with ServerToggleState.state == false
        var clawIdx = summary.Select((n, idx) => (n!.AsObject(), idx)).Single(x => (string?)x.Item1["name"] == "claw_L").idx;
        var clawTpl = templates[1 + clawIdx]!.AsObject();
        Assert.False((bool)clawTpl["fields"]!["ServerToggleState.state"]!);
    }

    [Fact]
    public void Creature_without_hitShapes_is_completely_unchanged()
    {
        WriteCooked("plain.animation.graph.json", ["root", "spine"]);
        var (handle, low) = CompileCreature("plain", new BodyBlock { Model = "models/creature.glb" });

        Assert.Empty(handle.HitShapes);
        var templates = low.Json["templates"]!.AsArray();
        Assert.Single(templates);
        Assert.Null(templates[0]!["stripCombatColliders"]);
        Assert.Null(low.Json["hitShapes"]);
    }

    [Fact]
    public void Json_parsing_and_validation_handle_all_three_primitives_and_reject_invalid_fields()
    {
        var body = BlockJson.Parse<BodyBlock>("""
            {
              "model": "models/creature.glb",
              "hitShapes": [
                { "joint": "shell_top", "shape": "box", "center": [0, 0.5, 0], "halfSize": [0.8, 0.4, 0.9], "orientation": [0, 0, 0, 1], "name": "shell", "damageFactor": 0.25 },
                { "joint": "head", "shape": "capsule", "radius": 0.25, "halfLength": 0.35, "name": "head", "damageFactor": 2.0, "enabled": false },
                { "joint": "claw_R", "shape": "sphere", "radius": 0.2, "damageFactor": 0 }
              ]
            }
            """);
        Assert.Equal(3, body.HitShapes!.Count);
        Assert.Equal(HitShapeKind.Box, body.HitShapes[0].Shape);
        Assert.Equal(0.25f, body.HitShapes[0].DamageFactor);
        Assert.Equal(Quaternion.Identity, body.HitShapes[0].Orientation);
        Assert.Equal(HitShapeKind.Capsule, body.HitShapes[1].Shape);
        Assert.False(body.HitShapes[1].Enabled);
        Assert.Equal(HitShapeKind.Sphere, body.HitShapes[2].Shape);
        Assert.Equal(0f, body.HitShapes[2].DamageFactor);
        Assert.Null(body.HitShapes[2].Name);

        WriteCooked("bad.animation.graph.json", ["root"]);
        Assert.Equal("body.hitShapes[0].joint",
            Assert.Throws<BlockError>(() => CompileCreature("bad", new BodyBlock
            {
                Model = "models/creature.glb",
                HitShapes = [HitShapeBlock.Box("missing_joint", Vector3.One)],
            })).Field);

        Assert.Equal("body.hitShapes[0].damageFactor",
            Assert.Throws<BlockError>(() => CompileCreature("bad", new BodyBlock
            {
                Model = "models/creature.glb",
                HitShapes = [HitShapeBlock.Box("root", Vector3.One, damageFactor: -0.5f)],
            })).Field);

        Assert.Equal("body.hitShapes[0].damageFactor",
            Assert.Throws<BlockError>(() => CompileCreature("bad", new BodyBlock
            {
                Model = "models/creature.glb",
                HitShapes = [HitShapeBlock.Box("root", Vector3.One, damageFactor: float.NaN)],
            })).Field);

        Assert.Equal("body.hitShapes[0].damageFactor",
            Assert.Throws<BlockError>(() => CompileCreature("bad", new BodyBlock
            {
                Model = "models/creature.glb",
                HitShapes = [HitShapeBlock.Box("root", Vector3.One, damageFactor: float.PositiveInfinity)],
            })).Field);

        // JSON null for non-nullable damageFactor or enabled must be rejected cleanly.
        Assert.Throws<JsonException>(() => BlockJson.Parse<BodyBlock>("""
            { "model": "models/creature.glb", "hitShapes": [{ "joint": "root", "shape": "box", "halfSize": [1, 1, 1], "damageFactor": null }] }
            """));
        Assert.Throws<JsonException>(() => BlockJson.Parse<BodyBlock>("""
            { "model": "models/creature.glb", "hitShapes": [{ "joint": "root", "shape": "box", "halfSize": [1, 1, 1], "enabled": null }] }
            """));

        Assert.Equal("body.hitShapes[0].halfSize",
            Assert.Throws<BlockError>(() => CompileCreature("bad", new BodyBlock
            {
                Model = "models/creature.glb",
                HitShapes = [new HitShapeBlock { Joint = "root", Shape = HitShapeKind.Box }],
            })).Field);

        Assert.Equal("body.hitShapes",
            Assert.Throws<BlockError>(() => CompileCreature("bad", new BodyBlock
            {
                Template = Bodies.Vukah.Template,
                HitShapes = [HitShapeBlock.Box("root", Vector3.One)],
            })).Field);
    }

    [Fact]
    public void Runtime_toggle_and_readback_work_for_shared_and_distinct_names()
    {
        var fake = new FakeBackend(new EntityId(777),
        [
            new FakePart(new EntityId(801), 0, "head", "head", 2.0f, true),
            new FakePart(new EntityId(802), 1, "shell_a", "shell", 0.25f, true),
            new FakePart(new EntityId(803), 2, "shell_b", "shell", 0.25f, true),
            new FakePart(new EntityId(804), 3, "claw_L", "claw_L", 0.0f, false),
        ]);
        HitShapesRuntime.BackendOverride = fake;

        var id = new EntityId(777);
        var cref = Creatures.Of(id);

        Assert.True(CreatureHitShapes.IsEnabled(id, "head"));
        Assert.True(cref.IsHitShapeEnabled("shell"));
        Assert.False(cref.IsHitShapeEnabled("claw_L"));
        Assert.Null(cref.IsHitShapeEnabled("nonexistent"));

        // Retract head into shell -> disabled
        Assert.Equal(1, cref.SetHitShapeEnabled("head", false));
        Assert.False(CreatureHitShapes.IsEnabled(id, "head"));

        // Raise guard claw -> enabled
        Assert.Equal(1, CreatureHitShapes.SetEnabled(id, "claw_L", true));
        Assert.True(cref.IsHitShapeEnabled("claw_L"));

        // Disable shared "shell" -> switches both parts off
        Assert.Equal(2, cref.SetHitShapeEnabled("shell", false));
        Assert.False(cref.IsHitShapeEnabled("shell"));

        var live = cref.GetHitShapes();
        Assert.Equal(4, live.Count);
        Assert.All(live, p => Assert.False(string.IsNullOrWhiteSpace(p.DisplayName)));
        Assert.Equal(new EntityId(801), live[0].PartEntity);
        Assert.False(live[0].Enabled);
        Assert.False(live[0].Active);
        Assert.True(live[3].Enabled);
        Assert.True(live[3].Active);
    }

    private sealed class FakePart(EntityId part, int jointIndex, string joint, string? name, float factor, bool enabled)
    {
        public EntityId Part { get; } = part;
        public int JointIndex { get; } = jointIndex;
        public string Joint { get; } = joint;
        public string? Name { get; } = name;
        public float Factor { get; } = factor;
        public bool Enabled { get; set; } = enabled;
    }

    private sealed class FakeBackend(EntityId target, List<FakePart> parts) : IHitShapesBackend
    {
        public int SetEnabled(EntityId creature, string name, bool enabled)
        {
            if (creature != target) return 0;
            var n = 0;
            foreach (var p in parts)
            {
                if (string.Equals(p.Name, name, StringComparison.Ordinal))
                {
                    p.Enabled = enabled;
                    n++;
                }
            }
            return n;
        }

        public IReadOnlyList<LiveHitShape> Get(EntityId creature) =>
            creature != target
                ? []
                : parts.Select(p => new LiveHitShape(p.Part, p.JointIndex, p.Joint, p.Name, p.Factor, p.Enabled, p.Enabled)).ToList();
    }
}
