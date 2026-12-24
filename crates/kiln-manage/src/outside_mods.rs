//! Mods that change the game directly, in places Kiln and its mods use too (owner, 2026-12-23 and 12-24): while one is
//! on, some of Kiln's features or other mods can stop working, and Kiln does not step aside for it. The launcher says
//! so when one is added, on its row while it is on, in Kiln Doctor and in a support report. It is a warning only:
//! nothing is refused, switched off, moved or deleted.
//!
//! Recognised by what the files say (the id in the mod's manifest, the DLLs it ships) and by the Nexus Mods page the
//! launcher installed it from, never by a word in a file name. A Kiln mod or a Kiln plugin is never one of them: that
//! is the Kiln version the player is told to ask its author for. Every other mod is left alone, and so are the other
//! engines and their loaders themselves (EML, ShroudForge, Greeneye are supported).

use crate::library::LibraryRef;
use crate::manifest::ModKind;
use crate::paths::DataDirs;
use std::collections::HashMap;
use std::path::Path;

/// Where the player finds a text to send to a mod's author.
pub const SHARE_AUTHOR_URL: &str = "https://frostdev.io/kiln/why#share-author";

/// One such mod. To warn about another, add a row to [`OUTSIDE_MODS`].
struct OutsideMod {
    /// The name the warning says.
    name: &'static str,
    /// The `id` in its `mod.json`, which is its Library id too.
    ids: &'static [&'static str],
    /// DLLs only this mod ships.
    dlls: &'static [&'static str],
    /// DLL names many mods use, each with texts inside the file, any one of which shows it is this mod's.
    marked_dlls: &'static [(&'static str, &'static [&'static str])],
    /// Its pages on Nexus Mods.
    nexus: &'static [u64],
}

const OUTSIDE_MODS: &[OutsideMod] = &[
    // a Lua library for EML that changes the game's code itself; World Edit and Rusty City need it
    OutsideMod { name: "Rusty Core", ids: &["rusty_core"], dlls: &[], marked_dlls: &[], nexus: &[543] },
    // the city builder on Rusty Core
    OutsideMod { name: "Rusty City", ids: &["rusty_city"], dlls: &[], marked_dlls: &[], nexus: &[] },
    // its xinput1_4.dll is loaded by the game itself and uses <game>\mods\rusty_core; rusty_boot.dll is its helper
    // (rusty_vkfix.log is what it leaves in the game folder, seen in players' reports)
    OutsideMod {
        name: "World Edit",
        ids: &[],
        dlls: &["rusty_boot.dll"],
        marked_dlls: &[("xinput1_4.dll", &["rusty_core", "rusty_city", "rusty_vkfix"])],
        nexus: &[527],
    },
    // a Greeneye mod that patches places Kiln uses (0.2.0: id wayfarer-pack, Wayfarer.dll)
    OutsideMod { name: "Wayfarer", ids: &["wayfarer-pack"], dlls: &["Wayfarer.dll"], marked_dlls: &[], nexus: &[558] },
];

/// The most of a DLL read to look for its mark.
const MARK_READ_MAX: u64 = 32 * 1024 * 1024;

/// Which of those mods this is, by the name the warning says. `kind` is how Kiln runs it, `ids` what it is called
/// (Library id, manifest id), `path` its folder or its DLL, `nexus` the Nexus Mods page it was installed from.
pub fn recognise(kind: ModKind, ids: &[&str], path: Option<&Path>, nexus: Option<u64>) -> Option<&'static str> {
    if matches!(kind, ModKind::Kiln | ModKind::Plugin) {
        return None;
    }
    ids.iter()
        .find_map(|id| OUTSIDE_MODS.iter().find(|m| m.ids.iter().any(|x| x.eq_ignore_ascii_case(id))))
        .map(|m| m.name)
        .or_else(|| path.and_then(by_files))
        .or_else(|| nexus.and_then(by_nexus))
}

fn by_nexus(page: u64) -> Option<&'static str> {
    OUTSIDE_MODS.iter().find(|m| m.nexus.contains(&page)).map(|m| m.name)
}

/// By the DLL `path` is, or by the DLLs in the folder `path` and its `native` folder (EML's place for a mod's DLLs).
fn by_files(path: &Path) -> Option<&'static str> {
    if path.is_file() {
        return by_dll(path);
    }
    [path.to_path_buf(), path.join("native")].iter().find_map(|dir| {
        std::fs::read_dir(dir).ok()?.flatten().map(|e| e.path()).filter(|p| p.is_file()).find_map(|p| by_dll(&p))
    })
}

/// Which of those mods the DLL at `file` belongs to.
fn by_dll(file: &Path) -> Option<&'static str> {
    let name = file.file_name()?.to_str()?;
    OUTSIDE_MODS
        .iter()
        .find(|m| {
            m.dlls.iter().any(|d| d.eq_ignore_ascii_case(name))
                || m.marked_dlls.iter().any(|(d, marks)| d.eq_ignore_ascii_case(name) && holds(file, marks))
        })
        .map(|m| m.name)
}

/// The DLL at `file` holds one of the texts `marks`. Looked at once while the file stays as it is (the mod list asks often).
fn holds(file: &Path, marks: &'static [&'static str]) -> bool {
    static SEEN: std::sync::OnceLock<crate::filecache::Memo<bool>> = std::sync::OnceLock::new();
    // one list of marks per DLL name, so the path alone is the key
    SEEN.get_or_init(|| crate::filecache::Memo::new(64))
        .get(file, |f| -> std::io::Result<bool> {
            use std::io::Read;
            let mut bytes = Vec::new();
            std::fs::File::open(f)?.take(MARK_READ_MAX).read_to_end(&mut bytes)?;
            Ok(marks.iter().any(|mark| crate::pe::contains_text(&bytes, mark)))
        })
        .unwrap_or(false)
}

/// The Nexus Mods page of every Library entry the launcher installed from there, by kind, id and hash
/// (`<data>/nexus/installs.json`, read only). A file that cannot be read says nothing.
pub(crate) fn nexus_pages(dirs: &DataDirs) -> HashMap<(ModKind, String, String), u64> {
    #[derive(serde::Deserialize)]
    struct Installs {
        #[serde(default)]
        mods: Vec<crate::nexus::catalog::InstallRecord>,
    }
    let path = crate::nexus::catalog::root_of(dirs).join("installs.json");
    let Ok(Some(installs)) = crate::util::read_json::<Installs>(&path) else { return HashMap::new() };
    let mut out = HashMap::new();
    for rec in installs.mods {
        let Ok(page) = rec.mod_id.parse::<u64>() else { continue };
        for r in rec.refs {
            out.insert((r.kind, r.id, r.hash), page);
        }
    }
    out
}

/// Adds `name` to a list of names, once.
pub(crate) fn say(names: &mut Vec<String>, name: &str) {
    if !names.iter().any(|n| n == name) {
        names.push(name.to_string());
    }
}

/// Which of those mods the Library entries `refs` are, each name once: what an add says.
pub(crate) fn among(dirs: &DataDirs, refs: &[LibraryRef]) -> Vec<String> {
    let pages = nexus_pages(dirs);
    let mut out = Vec::new();
    for r in refs {
        // an add-on holds files for another mod's folder and is no mod of its own
        let Ok(rec) = crate::library::record(dirs, r) else { continue };
        if rec.addon_for.is_some() {
            continue;
        }
        let folder = crate::library::checked_entry(dirs, r).ok();
        let ids: Vec<&str> = std::iter::once(rec.id.as_str()).chain(rec.manifest_id.as_deref()).collect();
        let page = pages.get(&(r.kind, r.id.clone(), r.hash.clone())).copied();
        if let Some(name) = recognise(r.kind, &ids, folder.as_deref(), page) {
            say(&mut out, name);
        }
    }
    out
}

/// Which of those mods are on in the game's profile, or load from its folder, each name once: Kiln Doctor's and the
/// support report's line. `found` is the game folder's scan ([`crate::found::scan`]).
pub(crate) fn in_game(
    dirs: Option<&DataDirs>,
    game: &Path,
    profile: Option<&crate::profile::ProfileFile>,
    found: Option<&crate::found::FoundReport>,
) -> Vec<String> {
    let mut out = Vec::new();
    if let Some(file) = profile {
        let view = crate::report::profile_view(file);
        let on: Vec<LibraryRef> = ModKind::ALL
            .into_iter()
            .flat_map(|kind| view.mods.list(kind).iter().filter(|m| m.enabled).map(move |m| (kind, m)))
            .map(|(kind, m)| LibraryRef { kind, id: m.id.clone(), version: m.version.clone(), hash: m.hash.clone() })
            .collect();
        // the Library's entry knows its files; without one (a server, a report without the launcher) the id does
        for name in dirs.map(|d| among(d, &on)).unwrap_or_default() {
            say(&mut out, &name);
        }
        for name in on.iter().filter_map(|r| recognise(r.kind, &[&r.id], None, None)) {
            say(&mut out, name);
        }
    }
    for m in found.into_iter().flat_map(|f| &f.mods).filter(|m| m.state == crate::found::FoundState::Loads) {
        let Some(kind) = m.kind else { continue };
        let ids: Vec<&str> = m.id.as_deref().into_iter().collect();
        if let Some(name) = recognise(kind, &ids, Some(&game.join(&m.path)), None) {
            say(&mut out, name);
        }
    }
    // a DLL the game loads by itself, put there by hand: it runs whatever the profile says
    for dll in OUTSIDE_MODS.iter().flat_map(|m| m.marked_dlls).map(|(dll, _)| game.join(dll)) {
        if let Some(name) = dll.is_file().then(|| by_dll(&dll)).flatten() {
            say(&mut out, name);
        }
    }
    out
}

/// The sentence Kiln Doctor and the support report say about these mods (English; the launcher has its own words).
pub(crate) fn text(names: &[String]) -> String {
    let one = names.len() == 1;
    format!(
        "{} {} the game directly, in places Kiln and its mods use too. While {} on, some of Kiln's features or other mods \
         can stop working, and a game update can break {}. Kiln doesn't step aside for {}. You can keep using {}; if \
         something acts up, try without {} first. Better: ask {} for a Kiln version ({SHARE_AUTHOR_URL}).",
        names.join(", "),
        if one { "changes" } else { "change" },
        if one { "it is" } else { "they are" },
        if one { "it" } else { "them" },
        if one { "it" } else { "them" },
        if one { "it" } else { "them" },
        if one { "it" } else { "them" },
        if one { "its author" } else { "their authors" },
    )
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::path::PathBuf;

    struct Temp(PathBuf);
    impl Temp {
        fn new(name: &str) -> Temp {
            let d = std::env::temp_dir().join(format!("kiln-outside-{name}-{}", std::process::id()));
            let _ = std::fs::remove_dir_all(&d);
            std::fs::create_dir_all(&d).unwrap();
            Temp(d)
        }
    }
    impl Drop for Temp {
        fn drop(&mut self) {
            let _ = std::fs::remove_dir_all(&self.0);
        }
    }

    fn put(root: &Path, rel: &str, data: &[u8]) -> PathBuf {
        let p = root.join(rel);
        std::fs::create_dir_all(p.parent().unwrap()).unwrap();
        std::fs::write(&p, data).unwrap();
        p
    }

    fn wide(s: &str) -> Vec<u8> {
        s.encode_utf16().flat_map(|c| c.to_le_bytes()).collect()
    }

    #[test]
    fn each_known_mod_is_recognised_by_its_id() {
        for (kind, id, name) in [
            (ModKind::Eml, "rusty_core", "Rusty Core"),
            (ModKind::ShroudForge, "rusty_core", "Rusty Core"),
            (ModKind::Eml, "rusty_city", "Rusty City"),
            (ModKind::Greeneye, "wayfarer-pack", "Wayfarer"),
            (ModKind::Greeneye, "Wayfarer-Pack", "Wayfarer"),
        ] {
            assert_eq!(recognise(kind, &[id], None, None), Some(name), "{id}");
        }
        // the manifest's id counts when the Library's is another
        assert_eq!(recognise(ModKind::Eml, &["rusty-core-2", "rusty_core"], None, None), Some("Rusty Core"));
    }

    #[test]
    fn each_known_mod_is_recognised_by_its_dlls() {
        let t = Temp::new("dlls");
        put(&t.0, "boot/rusty_boot.dll", b"MZ");
        put(&t.0, "edit/xinput1_4.dll", b"MZ\0rusty_runtime.log\0mods\\rusty_core\\mod.json\0");
        put(&t.0, "edit-wide/xinput1_4.dll", &wide("mods\\rusty_core\\mod.json"));
        put(&t.0, "edit-log/xinput1_4.dll", b"MZ\0rusty_vkfix.log\0");
        put(&t.0, "way/Wayfarer.dll", b"MZ");
        put(&t.0, "way-native/native/WAYFARER.DLL", b"MZ");
        for (folder, name) in [
            ("boot", "World Edit"),
            ("edit", "World Edit"),
            ("edit-wide", "World Edit"),
            ("edit-log", "World Edit"),
            ("way", "Wayfarer"),
            ("way-native", "Wayfarer"),
        ] {
            assert_eq!(recognise(ModKind::Native, &["some-id"], Some(&t.0.join(folder)), None), Some(name), "{folder}");
        }
        // a DLL on its own (a mod found in the game folder)
        assert_eq!(recognise(ModKind::Native, &["x"], Some(&t.0.join("edit/xinput1_4.dll")), None), Some("World Edit"));
    }

    #[test]
    fn each_known_nexus_page_is_recognised() {
        for (page, name) in [(543, "Rusty Core"), (527, "World Edit"), (558, "Wayfarer")] {
            assert_eq!(recognise(ModKind::Native, &["x"], None, Some(page)), Some(name), "{page}");
        }
    }

    #[test]
    fn supported_mods_stay_unmarked() {
        let t = Temp::new("supported");
        // another Greeneye mod, an EML mod that only carries Rusty Core's API file, another mod's xinput1_4.dll
        put(&t.0, "find/find.dll", b"MZ\0GreeneyeModStart\0");
        put(&t.0, "find/mod.json", br#"{"id":"find"}"#);
        put(&t.0, "gardens/src/rusty_core_api.lua", b"-- optional");
        put(&t.0, "gardens/README-wayfarer.md", b"rusty_core wayfarer");
        put(&t.0, "pad/xinput1_4.dll", b"MZ\0XInputGetState\0mods\\eml\\mod.json\0");
        for (kind, id, folder, page) in [
            (ModKind::Greeneye, "find", "find", Some(100)),
            (ModKind::Eml, "embervale_night_gardens", "gardens", None),
            (ModKind::Native, "xinput1_4-3408ea", "pad", None),
            (ModKind::Greeneye, "wayfarer-maps", "find", None),
            (ModKind::Eml, "rusty_core_addon", "gardens", None),
        ] {
            assert_eq!(recognise(kind, &[id], Some(&t.0.join(folder)), page), None, "{id}");
        }
    }

    #[test]
    fn a_kiln_mod_or_plugin_is_never_marked() {
        let t = Temp::new("kiln");
        put(&t.0, "w/Wayfarer.dll", b"MZ");
        for kind in [ModKind::Kiln, ModKind::Plugin] {
            assert_eq!(recognise(kind, &["wayfarer-pack", "rusty_core"], Some(&t.0.join("w")), Some(558)), None);
        }
    }

    #[test]
    fn the_sentence_counts_the_mods() {
        let one = text(&["Wayfarer".into()]);
        assert!(one.starts_with("Wayfarer changes the game directly") && one.contains("While it is on") && one.contains(SHARE_AUTHOR_URL), "{one}");
        let two = text(&["Rusty Core".into(), "World Edit".into()]);
        assert!(two.starts_with("Rusty Core, World Edit change the game directly") && two.contains("While they are on"), "{two}");
    }
}
