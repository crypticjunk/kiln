//! One cook asked for (Play's, "Cook again") runs at a time for each game in this program. One asked for while another
//! runs does not fail on the game's lock ([`crate::state::lock_game`]): it waits its turn, hears what the running one
//! says, gets what it cooked, and then cooks only what is left (docs/kiln/launcher/app.md "Cooking mods"). The
//! background cook needs no turn: it gives way ([`crate::give_way`]) and Play joins it ([`crate::cook_ahead`]).
//!
//! Another program that holds the game's lock (kilnctl, `kiln cook`, a second launcher) has no turn to wait for:
//! [`past_busy`] tries again until the lock is free.

use crate::cook::{CookJob, ModCook};
use crate::Result;
use std::path::Path;

/// The `detail.kind` of a cook canceled while it waited for another: the window ends the start it belonged to
/// (launcher/src/shell/cook.ts).
pub const WAITING_KIND: &str = "waiting_for_cook";

/// One thing the running cook said, as its own progress shows it.
#[derive(Debug, Clone)]
pub struct Step {
    pub active: usize,
    pub done: usize,
    pub total: usize,
    pub failed: usize,
    pub job: CookJob,
    pub line: Option<String>,
    pub ended: bool,
}

/// Who asks for a turn.
pub enum For<'a> {
    /// A start of the game (Play's cook): next in line.
    Start,
    /// "Cook again": after every waiting start, and not while `start_coming()` says a start is between its cook and its
    /// game (it takes the game's lock next).
    Asked { start_coming: &'a dyn Fn() -> bool },
}

/// The turn of one game's cook, held until [`Turn::finish`] or dropped.
pub struct Turn {
    before: Vec<(ModCook, String)>,
}

/// Takes the turn of the cook of the game in `game_dir`: at once when no other runs, else after it. Meanwhile `heard`
/// gets what the running one says (None: there is a wait, and nothing to show of it yet). `canceled` ends the wait
/// (`Canceled`, [`WAITING_KIND`]); the cook that runs goes on.
pub fn take(_game_dir: &Path, _who: For<'_>, _heard: &mut dyn FnMut(Option<&Step>), _canceled: &dyn Fn() -> bool) -> Result<Turn> {
    Ok(Turn { before: Vec::new() })
}

impl Turn {
    /// What the cooks this one waited for cooked, and what was added by [`Turn::joined`], each with the identity it was
    /// due with ([`crate::cook::cook_due_after_events`]'s `before`).
    pub fn before(&self) -> &[(ModCook, String)] {
        &self.before
    }

    /// Adds what a background cook this one joined cooked.
    pub fn joined(&mut self, _cooked: &[(ModCook, String)]) {}

    /// Passes what this cook says to whoever waits.
    pub fn said(&self, _step: Step) {}

    /// "Cook again" of a mod the cook this one waited for has just cooked: its result, as long as the mod is still the
    /// one that was cooked (`jobs`: the plan now). None: cook it.
    pub fn just_cooked(&self, _id: &str, _jobs: &[CookJob]) -> Option<ModCook> {
        None
    }

    /// The cook is done: whoever waits gets what it cooked, and the turn is free.
    pub fn finish(self, _mods: &[ModCook]) {}
}

/// Runs `cook` until it no longer finds the game's lock, or what else it needs, held by another program: a cook asked
/// for is never answered with `busy`. `waiting` is called after each refusal; `canceled` ends it ([`WAITING_KIND`]).
pub fn past_busy<T>(cook: &mut dyn FnMut() -> Result<T>, _waiting: &mut dyn FnMut(), _canceled: &dyn Fn() -> bool) -> Result<T> {
    cook()
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::cook::CookReason;
    use crate::ErrorCode;
    use std::path::PathBuf;
    use std::sync::atomic::{AtomicBool, Ordering};
    use std::sync::mpsc::{RecvTimeoutError, channel};
    use std::time::Duration;

    /// Long enough for a thread that may go on to have gone on.
    const SOON: Duration = Duration::from_millis(400);
    const AT_LAST: Duration = Duration::from_secs(20);

    fn job(id: &str, identity: &str) -> CookJob {
        CookJob { id: id.into(), name: id.to_uppercase(), folder: PathBuf::from(id), package: None, identity: identity.into(), kiln: None,
                  reason: Some(CookReason::NotCooked), last: None }
    }

    fn cooked(id: &str, ok: bool) -> ModCook {
        ModCook { id: id.into(), name: id.to_uppercase(), reason: CookReason::NotCooked, ok, error: (!ok).then(|| "boom".into()) }
    }

    fn step(id: &str, identity: &str, line: &str) -> Step {
        Step { active: 1, done: 0, total: 2, failed: 0, job: job(id, identity), line: Some(line.into()), ended: false }
    }

    fn game(name: &str) -> PathBuf {
        std::env::temp_dir().join(format!("kiln-cook-turn-{name}-{}", std::process::id()))
    }

    const NEVER: &dyn Fn() -> bool = &|| false;

    /// A cook asked for in a thread of its own: its turn's `before` and the lines it heard arrive once it has the turn,
    /// which it then holds until `done` is dropped.
    struct Second {
        got: std::sync::mpsc::Receiver<(Vec<(String, bool, String)>, Vec<String>)>,
        done: std::sync::mpsc::Sender<()>,
        thread: std::thread::JoinHandle<()>,
    }

    fn second(dir: &Path, start: bool, coming: std::sync::Arc<AtomicBool>) -> Second {
        let (got_tx, got) = channel();
        let (done, done_rx) = channel::<()>();
        let dir = dir.to_owned();
        let thread = std::thread::spawn(move || {
            let mut lines = Vec::new();
            let start_coming = || coming.load(Ordering::SeqCst);
            let who = if start { For::Start } else { For::Asked { start_coming: &start_coming } };
            let turn = take(&dir, who, &mut |s| lines.extend(s.and_then(|s| s.line.clone())), NEVER).unwrap();
            let before = turn.before().iter().map(|(m, identity)| (m.id.clone(), m.ok, identity.clone())).collect();
            got_tx.send((before, lines)).unwrap();
            let _ = done_rx.recv_timeout(AT_LAST);
        });
        Second { got, done, thread }
    }

    fn nobody() -> std::sync::Arc<AtomicBool> {
        Default::default()
    }

    #[test]
    fn a_second_cook_waits_for_the_first_hears_it_and_gets_what_it_cooked() {
        let dir = game("second");
        let first = take(&dir, For::Start, &mut |_| {}, NEVER).unwrap();
        first.said(step("a", "i1", "a: before the second came"));
        let play = second(&dir, true, nobody());
        assert_eq!(play.got.recv_timeout(SOON).err(), Some(RecvTimeoutError::Timeout), "it must wait");
        first.said(step("b", "i2", "b: while the second waits"));
        first.finish(&[cooked("a", true), cooked("b", false)]);
        let (before, lines) = play.got.recv_timeout(AT_LAST).unwrap();
        assert_eq!(before, [("a".to_string(), true, "i1".to_string()), ("b".to_string(), false, "i2".to_string())]);
        // what the running one said last is shown at once, then everything it says
        assert_eq!(lines, ["a: before the second came", "b: while the second waits"]);
        drop(play.done);
        play.thread.join().unwrap();
    }

    #[test]
    fn what_a_joined_background_cook_cooked_reaches_whoever_waits() {
        let dir = game("joined");
        let mut first = take(&dir, For::Start, &mut |_| {}, NEVER).unwrap();
        first.joined(&[(cooked("a", true), "i1".into())]);
        assert_eq!(first.before().len(), 1);
        let play = second(&dir, true, nobody());
        assert_eq!(play.got.recv_timeout(SOON).err(), Some(RecvTimeoutError::Timeout), "it must wait");
        first.finish(&[cooked("a", true)]);
        assert_eq!(play.got.recv_timeout(AT_LAST).unwrap().0, [("a".to_string(), true, "i1".to_string())]);
        drop(play.done);
        play.thread.join().unwrap();
    }

    #[test]
    fn a_stopped_cook_leaves_the_next_to_cook_everything() {
        let dir = game("stopped");
        let first = take(&dir, For::Start, &mut |_| {}, NEVER).unwrap();
        first.said(step("a", "i1", "a: cooking"));
        let play = second(&dir, true, nobody());
        assert_eq!(play.got.recv_timeout(SOON).err(), Some(RecvTimeoutError::Timeout), "it must wait");
        drop(first); // canceled, or failed as a whole
        assert_eq!(play.got.recv_timeout(AT_LAST).unwrap().0, []);
        drop(play.done);
        play.thread.join().unwrap();
    }

    #[test]
    fn a_canceled_wait_ends_and_the_running_cook_goes_on() {
        let dir = game("canceled");
        let first = take(&dir, For::Start, &mut |_| {}, NEVER).unwrap();
        let (mut waited, stop) = (false, AtomicBool::new(false));
        let e = take(&dir, For::Start, &mut |_| {
            waited = true;
            stop.store(true, Ordering::SeqCst);
        }, &|| stop.load(Ordering::SeqCst)).err().expect("canceled");
        assert!(waited);
        assert_eq!(e.code, ErrorCode::Canceled);
        assert_eq!(e.detail.unwrap()["kind"], WAITING_KIND);
        // the first still holds the turn, and a canceled start no longer goes before a "Cook again"
        let again = second(&dir, false, nobody());
        assert_eq!(again.got.recv_timeout(SOON).err(), Some(RecvTimeoutError::Timeout), "it must wait");
        first.finish(&[]);
        again.got.recv_timeout(AT_LAST).unwrap();
        drop(again.done);
        again.thread.join().unwrap();
    }

    #[test]
    fn a_start_goes_before_a_cook_again() {
        let dir = game("order");
        let first = take(&dir, For::Start, &mut |_| {}, NEVER).unwrap();
        let again = second(&dir, false, nobody());
        std::thread::sleep(SOON);
        let play = second(&dir, true, nobody());
        std::thread::sleep(SOON);
        first.finish(&[]);
        play.got.recv_timeout(AT_LAST).unwrap();
        assert_eq!(again.got.recv_timeout(SOON).err(), Some(RecvTimeoutError::Timeout), "the start's turn");
        drop(play.done);
        play.thread.join().unwrap();
        again.got.recv_timeout(AT_LAST).unwrap();
        drop(again.done);
        again.thread.join().unwrap();
    }

    #[test]
    fn cook_again_waits_while_a_start_is_on_its_way_to_the_game() {
        let dir = game("coming");
        let coming = std::sync::Arc::new(AtomicBool::new(true));
        let again = second(&dir, false, coming.clone());
        assert_eq!(again.got.recv_timeout(SOON).err(), Some(RecvTimeoutError::Timeout), "it must wait");
        coming.store(false, Ordering::SeqCst);
        again.got.recv_timeout(AT_LAST).unwrap();
        drop(again.done);
        again.thread.join().unwrap();
    }

    #[test]
    fn a_mod_just_cooked_by_the_cook_waited_for_is_not_cooked_again() {
        let dir = game("just");
        let mut turn = take(&dir, For::Start, &mut |_| {}, NEVER).unwrap();
        turn.joined(&[(cooked("a", true), "i1".into())]);
        assert_eq!(turn.just_cooked("a", &[job("a", "i1")]), Some(cooked("a", true)));
        assert_eq!(turn.just_cooked("a", &[job("a", "updated since")]), None);
        assert_eq!(turn.just_cooked("b", &[job("b", "i2")]), None);
    }

    #[test]
    fn another_programs_cook_is_waited_for_not_answered_with_busy() {
        let dir = game("busy");
        std::fs::create_dir_all(dir.join(crate::paths::game::KILN)).unwrap();
        let held = crate::state::lock_game(&dir, Duration::ZERO, NEVER).unwrap().unwrap();
        let other = std::thread::spawn(move || {
            std::thread::sleep(Duration::from_millis(600));
            drop(held);
        });
        let mut waits = 0;
        let got = past_busy(&mut || crate::state::lock_game(&dir, Duration::from_millis(100), NEVER).map(|l| l.is_some()), &mut || waits += 1, NEVER);
        other.join().unwrap();
        assert!(got.unwrap());
        assert!(waits > 0);

        let _held = crate::state::lock_game(&dir, Duration::ZERO, NEVER).unwrap().unwrap();
        let stop = AtomicBool::new(false);
        let e = past_busy(&mut || crate::state::lock_game(&dir, Duration::from_millis(50), NEVER).map(|_| ()),
                          &mut || stop.store(true, Ordering::SeqCst), &|| stop.load(Ordering::SeqCst)).unwrap_err();
        assert_eq!(e.code, ErrorCode::Canceled);
        assert_eq!(e.detail.unwrap()["kind"], WAITING_KIND);
        let _ = std::fs::remove_dir_all(&dir);
    }
}
