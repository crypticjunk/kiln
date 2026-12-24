// Mods that change the game outside Kiln (kiln_manage::outside_mods, `?outside`): a small mark on the row while one is
// on, its text one click away in the mod's details (the Deck too), the add's details and Doctor, and no switch taken away.
import { expect, test, type Page } from "@playwright/test";

/** A press and release on the Deck's native reader (src-tauri/src/deck/gamepad.rs). */
const press = async (page: Page, button: string) => {
  for (const pressed of [true, false])
    await page.evaluate(([b, p]) => (window as unknown as { __kilnMock: { emit: (n: string, v: unknown) => void } }).__kilnMock
      .emit("kiln://gamepad", { kind: "button", button: b, pressed: p, repeat: false, device: "event9" }), [button, pressed] as const);
  await page.waitForTimeout(60);
};
const ASK = "How to ask for a Kiln version";

test("a mod that changes the game outside Kiln is marked while it is on, with the text one click away", async ({ page }) => {
  await page.goto("/?outside#/");
  await page.locator(".k-splash").waitFor({ state: "detached" });
  const list = page.locator(".k-hero").getByRole("list", { name: "Mods" });
  const row = (name: string) => list.getByRole("listitem").filter({ has: page.getByText(name, { exact: true }) });

  const mark = row("Wayfarer").getByTestId("mod-outside");
  await expect(mark).toHaveText("Changes the game outside Kiln", { timeout: 10_000 });
  await expect(row("Wayfarer").getByRole("switch")).toBeEnabled();
  // off, and a supported mod of the same engine: no mark
  await expect(row("Rusty Core")).toBeVisible();
  await expect(row("Rusty Core").getByTestId("mod-outside")).toHaveCount(0);
  await expect(row("Zoom Out").getByTestId("mod-outside")).toHaveCount(0);

  await mark.click();
  const details = page.getByTestId("mod-details-outside");
  await expect(details).toContainText("Wayfarer changes the game directly, in places Kiln and its mods use too.");
  await expect(details.getByRole("button", { name: "How to ask for a Kiln version" })).toBeVisible();

  // switched off, the mark goes; switched on again, it is back
  await row("Wayfarer").getByRole("switch").click();
  await expect(row("Wayfarer").getByTestId("mod-outside")).toHaveCount(0);
  await row("Wayfarer").getByRole("switch").click();
  await expect(row("Wayfarer").getByTestId("mod-outside")).toBeVisible();
});

for (const [look, query] of [["Classic", ""], ["Hearth Dusk", "&lookChoice=new"]] as const) {
  test(`the Deck marks it and says why behind Y (${look})`, async ({ page }) => {
    await page.goto(`/?deck=steamdeck&outside${query}#/deck/mods`);
    await page.locator(".k-splash").waitFor({ state: "detached" });
    const row = (id: string) => page.locator(`[data-deck-id="${id}"]`);
    const way = row("mod-greeneye-wayfarer-pack");
    await expect(way).toContainText("Changes the game outside Kiln", { timeout: 10_000 });
    const y = page.locator('.deck-hint[data-hint="y"]');
    // Classic has no mod details: Y is there for the marked mod only
    if (look === "Classic") {
      await row("mod-greeneye-zoom-out").focus();
      await expect(y).toHaveCount(0);
    }
    await way.focus();
    await expect(y).toContainText("Details");
    await press(page, "y");
    const say = page.getByTestId("mod-details-outside");
    await expect(say).toContainText("Wayfarer changes the game directly, in places Kiln and its mods use too.");
    await expect(row("detail-share-author")).toContainText(ASK);
    await press(page, "b");
    await expect(say).toHaveCount(0);
  });
}

test("the add's details say it, with how to ask for a Kiln version", async ({ page }) => {
  await page.goto("/#/");
  await page.locator(".k-splash").waitFor({ state: "detached" });
  await page.evaluate(async () => {
    const { detailsAction, leftOutLine, staysIfDetails, summarize } = await import("/src/shell/importResult.tsx");
    const { toast } = await import("/src/ui/Toast.tsx");
    const sum = summarize({ imported: [], existing: [], skipped: [], notes: [], names: {}, outside: ["Wayfarer"] });
    const d = { heading: "Added", summary: sum };
    toast.ok("Added Wayfarer", leftOutLine(sum), { actions: detailsAction(d), ...staysIfDetails(d) });
  });
  const item = page.locator(".k-toast", { hasText: "Added Wayfarer" });
  await expect(item).toContainText("Wayfarer changes the game directly");
  await item.getByRole("button", { name: "Details" }).click();
  const dlg = page.getByRole("dialog", { name: "What was added" });
  await expect(dlg.getByTestId("import-outside")).toContainText("Wayfarer changes the game directly");
  await expect(dlg.getByRole("button", { name: ASK })).toBeVisible();
});

test("Doctor has one line for it, with how to ask for a Kiln version", async ({ page }) => {
  await page.goto("/?outside#/doctor");
  await page.locator(".k-splash").waitFor({ state: "detached" });
  await expect(page.getByText("Wayfarer changes the game outside Kiln")).toBeVisible({ timeout: 10_000 });
  await expect(page.getByRole("button", { name: ASK })).toBeVisible();
});
