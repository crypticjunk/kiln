// Mods that change the game outside Kiln (kiln_manage::outside_mods, `?outside`): a small mark on the row while one is
// on, its text one click away in the mod's details, and no switch taken away.
import { expect, test } from "@playwright/test";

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
