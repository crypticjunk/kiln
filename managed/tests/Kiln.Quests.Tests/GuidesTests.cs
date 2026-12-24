// SPDX-License-Identifier: MIT
// Native journal guides (Kiln.Quests/Guides.cs): deterministic ids, JSON loading, manifest parsing, code export / bake
// diffing, unlock/lock persistence across removal and return, and late-call safety.
using System.Text.Json.Nodes;
using Xunit;

namespace Kiln.QuestTests;

public sealed class GuidesTests : IDisposable
{
    private readonly List<GuideDefinition> _cleanup = [];

    public void Dispose()
    {
        foreach (var g in _cleanup) Guides.ForgetBlock(g);
        HostAccess.Current = null;
    }

    private static ModContext MakeMod(string id, ulong owner) =>
        HostAccess.CreateContext(new ModInfo(id, id, "1.0.0", "."), owner, ".");

    private GuideDefinition Register(ModContext mod, GuideDefinition g)
    {
        HostAccess.Current = mod;
        try { Guides.Define(g); }
        finally { HostAccess.Current = null; }
        _cleanup.Add(g);
        return g;
    }

    [Fact]
    public void Deterministic_ids_match_uuidv5_fnv1a()
    {
        Assert.Equal(NativeIds.Fnv(NativeIds.Derive("goose-mod", "guide", "getting-started")), NativeIds.Guide("goose-mod", "getting-started"));
        Assert.Equal(NativeIds.Fnv(NativeIds.Derive("goose-mod", "guidepage", "getting-started.page1")), NativeIds.GuidePage("goose-mod", "getting-started", "page1"));
        Assert.Equal(NativeIds.Fnv(NativeIds.Derive("goose-mod", "guidecat", "mod-lore")), NativeIds.GuideCategory("goose-mod", "mod-lore"));
    }

    [Fact]
    public void Json_loads_guides_and_isolates_invalid_entries()
    {
        const string json = """
            {
              "format": 1,
              "guides": {
                "welcome": {
                  "title": { "en": "Welcome", "de": "Willkommen" },
                  "kind": "tutorial",
                  "priority": 80,
                  "pages": [
                    { "id": "intro", "title": "Start", "text": { "en": "Hello", "de": "Hallo" }, "itemIcon": "0x11223344" },
                    { "id": "secret", "text": "Hidden tip", "unlock": "code" }
                  ]
                },
                "chronicle": {
                  "title": "Chronicle",
                  "kind": "lore",
                  "scope": "world",
                  "category": { "id": "mod_lore", "title": { "en": "Mod Lore" }, "art": "0x0e0bc447", "pivot": [0.25, -0.5], "scale": 1.15 },
                  "unlock": "code",
                  "pages": [
                    { "id": "ch1", "text": "Chapter 1" }
                  ]
                },
                "broken": {
                  "title": "Bad",
                  "kind": "invalid_kind",
                  "pages": [{ "id": "p1", "text": "x" }]
                }
              }
            }
            """;
        var pack = new QuestPack();
        QuestJson.Read((JsonObject)JsonNode.Parse(json)!, "guides.json", pack);
        Assert.Single(pack.Errors);
        Assert.Contains("broken", pack.Errors[0], StringComparison.Ordinal);
        Assert.Equal(2, pack.Guides.Count);

        var welcome = pack.Guides.Single(g => g.Id == "welcome");
        Assert.Equal(GuideKind.Tutorial, welcome.Kind);
        Assert.Equal(80, welcome.Priority);
        Assert.Equal(GuideUnlock.Start, welcome.Unlock);
        Assert.Equal("Willkommen", welcome.Title.For("de"));
        Assert.Equal(2, welcome.Pages.Count);
        Assert.Equal("0x11223344", welcome.Pages[0].ItemIcon);
        Assert.Equal(GuidePageUnlock.Code, welcome.Pages[1].Unlock);

        var chronicle = pack.Guides.Single(g => g.Id == "chronicle");
        Assert.Equal(GuideKind.Lore, chronicle.Kind);
        Assert.Equal(GuideScope.World, chronicle.Scope);
        Assert.Equal(GuideUnlock.Code, chronicle.Unlock);
        Assert.NotNull(chronicle.Category);
        Assert.True(chronicle.Category!.IsCustom);
        Assert.Equal("mod_lore", chronicle.Category.Id);
        Assert.Equal("0x0e0bc447", chronicle.Category.Art);
        Assert.Equal(0.25f, chronicle.Category.PivotX);
        Assert.Equal(-0.5f, chronicle.Category.PivotY);
        Assert.Equal(1.15f, chronicle.Category.Scale);
    }

    [Fact]
    public void Manifest_parser_reads_guides_and_defaults_empty_when_absent()
    {
        const string manifest = """
            {
              "mods": [
                {
                  "id": "guide-mod",
                  "ok": true,
                  "knowledge": { "g.almanac.unlock": "0x11112222", "g.almanac.p2.unlock": "0x33334444" },
                  "quests": [],
                  "lines": [],
                  "npcs": [],
                  "markers": [],
                  "guides": [
                    {
                      "id": "almanac",
                      "fullId": "guide-mod:almanac",
                      "kind": "lore",
                      "scope": "player",
                      "entryId": "0xaaaa0001",
                      "categoryId": "0xbbbb0002",
                      "unlock": "code",
                      "unlockId": "0x11112222",
                      "pages": [
                        { "id": "p1", "entryId": "0xcccc0001", "unlock": "inherit", "unlockId": "0x00000000" },
                        { "id": "p2", "entryId": "0xcccc0002", "unlock": "code", "unlockId": "0x33334444" }
                      ]
                    }
                  ]
                },
                {
                  "id": "old-mod",
                  "ok": true,
                  "knowledge": {},
                  "quests": [],
                  "lines": [],
                  "npcs": [],
                  "markers": []
                }
              ]
            }
            """;
        var mods = NativeQuests.Parse(manifest);
        Assert.Equal(2, mods.Count);
        var gm = mods[0];
        var g = Assert.Single(gm.Guides);
        Assert.Equal("guide-mod:almanac", g.FullId);
        Assert.Equal("lore", g.Kind);
        Assert.Equal(0xaaaa0001u, g.EntryId);
        Assert.Equal(0xbbbb0002u, g.CategoryId);
        Assert.Equal(0x11112222u, g.UnlockId);
        Assert.Equal(2, g.Pages.Count);
        Assert.Equal("p2", g.Pages[1].Id);
        Assert.Equal(0x33334444u, g.Pages[1].UnlockId);
        Assert.Empty(mods[1].Guides);
    }

    [Fact]
    public void Code_guide_exports_for_boot_and_respects_baked_and_data_file_ownership()
    {
        var mod = MakeMod("guide-export", 501);
        var g = Register(mod, new GuideDefinition
        {
            Id = "handbook",
            Title = UiText.Of(("en", "Handbook"), ("de", "Handbuch")),
            Kind = GuideKind.Lore,
            Priority = 75,
            Category = GuideCategoryDefinition.Custom("field_notes", UiText.Of(("en", "Field Notes")), art: "0x0e0bc447"),
            Unlock = GuideUnlock.Code,
            Pages =
            [
                new GuidePageDefinition { Id = "p1", Title = "Basics", Text = "Page one", ItemIcon = "0xdeadbeef" },
                new GuidePageDefinition { Id = "p2", Text = "Page two", Unlock = GuidePageUnlock.Code },
            ],
        });

        var doc = NativeExport.Document("guide-export", out var missing)!;
        Assert.Contains("guide-export:handbook", missing);
        var exported = (JsonObject)doc["guides"]!["handbook"]!;
        Assert.Equal("lore", (string?)exported["kind"]);
        Assert.Equal(75, (int?)exported["priority"]);
        Assert.Equal("code", (string?)exported["unlock"]);
        Assert.Equal("field_notes", (string?)exported["category"]!["id"]);
        Assert.Equal("0xdeadbeef", (string?)exported["pages"]![0]!["itemIcon"]);
        Assert.Equal("code", (string?)exported["pages"]![1]!["unlock"]);

        // Baked file matching code leaves nothing to write to kiln/data; differing code names the guide
        var baked = (JsonObject)doc.DeepClone();
        Assert.Null(NativeExport.ForDataFile(doc, baked));
        Assert.Null(NativeExport.BakedDifference(baked, doc));
        var changed = (JsonObject)doc.DeepClone();
        changed["guides"]!["handbook"]!["priority"] = 90;
        Assert.Contains("guide handbook differs", NativeExport.BakedDifference(baked, changed), StringComparison.Ordinal);

        // Data-file guides are excluded from code export
        NativeExport.DefinedInData('g', g.FullId, true);
        try { Assert.Null(NativeExport.Document("guide-export", out _)); }
        finally { NativeExport.DefinedInData('g', g.FullId, false); }
        mod.Retire();
    }

    [Fact]
    public void Unlock_lock_reads_scope_and_persistence_across_mod_removal_and_return()
    {
        var mod = MakeMod("guide-runtime", 502);
        var startGuide = Register(mod, new GuideDefinition
        {
            Id = "starter",
            Title = "Starter Tips",
            Pages = [new GuidePageDefinition { Id = "p1", Text = "Visible immediately" }],
        });
        var codeGuide = Register(mod, new GuideDefinition
        {
            Id = "secrets",
            Title = "Secrets",
            Kind = GuideKind.Lore,
            Category = GuideCategoryDefinition.FromGame(0x0e0bc447u),
            Unlock = GuideUnlock.Code,
            Pages =
            [
                new GuidePageDefinition { Id = "p1", Text = "Inherited" },
                new GuidePageDefinition { Id = "p2", Text = "Secret page", Unlock = GuidePageUnlock.Code },
            ],
        });
        var worldGuide = Register(mod, new GuideDefinition
        {
            Id = "chronicle",
            Title = "World Chronicle",
            Scope = GuideScope.World,
            Unlock = GuideUnlock.Code,
            Pages = [new GuidePageDefinition { Id = "entry", Text = "Shared across world" }],
        });

        var alice = QuestHolder.Synthetic("guide-alice");
        var bob = QuestHolder.Synthetic("guide-bob");

        // Start guide is always unlocked; Unlock/Lock refused clearly
        Assert.True(Guides.IsUnlocked(alice, startGuide.FullId));
        Assert.False(Guides.Unlock(alice, startGuide.FullId).Ok);
        Assert.False(Guides.Lock(alice, startGuide.FullId).Ok);

        // Code guide starts locked per player
        Assert.False(Guides.IsUnlocked(alice, codeGuide.FullId));
        Assert.False(Guides.IsUnlocked(alice, codeGuide.FullId, "p1"));
        Assert.False(Guides.IsUnlocked(alice, codeGuide.FullId, "p2"));

        // Unlocking an inherited page explicitly is refused with clear guidance
        var inheritedRefusal = Guides.Unlock(alice, codeGuide.FullId, "p1");
        Assert.False(inheritedRefusal.Ok);
        Assert.Contains("inherits", inheritedRefusal.Reason, StringComparison.OrdinalIgnoreCase);

        // Unlock guide for Alice only
        var u1 = Guides.Unlock(alice, codeGuide.FullId);
        Assert.True(u1.Ok);
        Assert.True(u1.Changed);
        var u1Again = Guides.Unlock(alice, codeGuide.FullId);
        Assert.True(u1Again.Ok);
        Assert.False(u1Again.Changed);

        Assert.True(Guides.IsUnlocked(alice, codeGuide.FullId));
        Assert.True(Guides.IsUnlocked(alice, codeGuide.FullId, "p1"));
        Assert.False(Guides.IsUnlocked(alice, codeGuide.FullId, "p2"));
        Assert.False(Guides.IsUnlocked(bob, codeGuide.FullId));

        // Unlock page p2 for Alice
        var u2 = Guides.Unlock(alice, codeGuide.FullId, "p2");
        Assert.True(u2.Ok && u2.Changed);
        Assert.True(Guides.IsUnlocked(alice, codeGuide.FullId, "p2"));

        var state = Guides.State(alice, codeGuide.FullId)!;
        Assert.Equal("Secrets", state.DisplayName);
        Assert.Equal(0x0e0bc447u, state.CategoryId);
        Assert.True(state.Unlocked);
        Assert.True(state.Page("p1")!.Unlocked);
        Assert.True(state.Page("p2")!.Unlocked);

        // World guide unlocked via Alice is unlocked for Bob too
        Assert.True(Guides.Unlock(alice, worldGuide.FullId).Ok);
        Assert.True(Guides.IsUnlocked(bob, worldGuide.FullId));

        // Mod unloads (removal): definitions disappear, persisted unlock records survive
        mod.Retire();
        Assert.Null(Guides.Find(codeGuide.FullId));
        Assert.False(Guides.IsUnlocked(alice, codeGuide.FullId));

        // Mod returns: re-defining restores Alice's unlocked guide & page from the book
        var mod2 = MakeMod("guide-runtime", 503);
        Register(mod2, new GuideDefinition
        {
            Id = "secrets",
            Title = "Secrets",
            Kind = GuideKind.Lore,
            Category = GuideCategoryDefinition.FromGame(0x0e0bc447u),
            Unlock = GuideUnlock.Code,
            Pages =
            [
                new GuidePageDefinition { Id = "p1", Text = "Inherited" },
                new GuidePageDefinition { Id = "p2", Text = "Secret page", Unlock = GuidePageUnlock.Code },
            ],
        });
        Assert.True(Guides.IsUnlocked(alice, codeGuide.FullId));
        Assert.True(Guides.IsUnlocked(alice, codeGuide.FullId, "p2"));
        Assert.False(Guides.IsUnlocked(bob, codeGuide.FullId));

        // Lock removes unlock state cleanly
        var locked = Guides.Lock(alice, codeGuide.FullId, "p2");
        Assert.True(locked.Ok && locked.Changed);
        Assert.False(Guides.IsUnlocked(alice, codeGuide.FullId, "p2"));
        Assert.True(Guides.Lock(alice, codeGuide.FullId).Ok);
        Assert.False(Guides.IsUnlocked(alice, codeGuide.FullId));
        mod2.Retire();
    }

    [Fact]
    public void Validation_and_late_call_rejection()
    {
        var mod = MakeMod("guide-validate", 504);
        Assert.Throws<ArgumentException>(() => Register(mod, new GuideDefinition { Id = "bad:id", Title = "T", Pages = [new() { Id = "p1", Text = "x" }] }));
        Assert.Throws<ArgumentException>(() => Register(mod, new GuideDefinition { Id = "no-pages", Title = "T" }));
        Assert.Throws<ArgumentException>(() => Register(mod, new GuideDefinition { Id = "empty-title", Title = "", Pages = [new() { Id = "p1", Text = "x" }] }));
        Assert.Throws<ArgumentException>(() => Register(mod, new GuideDefinition { Id = "dup-page", Title = "T", Pages = [new() { Id = "p1", Text = "a" }, new() { Id = "p1", Text = "b" }] }));
        Assert.Throws<ArgumentException>(() => Register(mod, new GuideDefinition { Id = "missing-know", Title = "T", Unlock = GuideUnlock.Knowledge, Pages = [new() { Id = "p1", Text = "x" }] }));
        Assert.Throws<ArgumentException>(() => Register(mod, new GuideDefinition { Id = "neg-prio", Title = "T", Priority = -1, Pages = [new() { Id = "p1", Text = "x" }] }));

        // Late call after retire registers nothing
        mod.Retire();
        var late = new GuideDefinition { Id = "late-guide", Title = "Late", Pages = [new() { Id = "p1", Text = "x" }] };
        HostAccess.Current = mod;
        try { Guides.Define(late); }
        finally { HostAccess.Current = null; }
        Assert.Null(Guides.Find("guide-validate:late-guide"));
    }
}
