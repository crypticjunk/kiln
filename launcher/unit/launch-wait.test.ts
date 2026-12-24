// The wait for a start (shell/play.ts useLaunchMemo) ends when the backend's watcher says the game has gone
// (kiln://game "stopped", which useBackendEvents hands to noteGameStopped), also when the window never drew that game
// as running: it closed at once, and the status that came with "started" already found it gone. The window said
// "Starting", with Play off, for two more minutes.
import { afterEach, expect, test } from "bun:test";
import { gameActive, noteGameStopped } from "../src/shell/gameActive";
import { noteRunRead, rememberLaunch, useLaunchMemo } from "../src/shell/play";

const waits = (game: string) => useLaunchMemo.getState().at[game] !== undefined;

afterEach(() => {
  useLaunchMemo.setState({ at: {}, mode: {}, since: {}, process: {} });
  gameActive.reset();
});

test("the backend saw the game go before any read said it runs: the wait is over", () => {
  rememberLaunch("client-steam", "profile");
  noteGameStopped("client-steam");
  expect(waits("client-steam")).toBe(false);
  expect(useLaunchMemo.getState().mode["client-steam"]).toBeUndefined();
});

test("another game's stop leaves the wait", () => {
  rememberLaunch("client-steam", "profile");
  noteGameStopped("client-other");
  expect(waits("client-steam")).toBe(true);
});

test("a late stop of a run read before this start leaves the wait; this start's own game ends it", async () => {
  noteRunRead("client-steam");
  await Bun.sleep(5);
  rememberLaunch("client-steam", "profile");
  noteGameStopped("client-steam");
  expect(waits("client-steam")).toBe(true);
  noteGameStopped("client-steam");
  expect(waits("client-steam")).toBe(false);
});

test("a run this start's window has read is left to the control, which ends it when it reads the game gone", () => {
  rememberLaunch("client-steam", "profile");
  useLaunchMemo.setState({ since: { "client-steam": 1 } });
  noteRunRead("client-steam");
  noteGameStopped("client-steam");
  expect(waits("client-steam")).toBe(true);
});
