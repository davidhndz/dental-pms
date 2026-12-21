import { expect, test } from "@playwright/test";
import { hasScanLibrary, noScanLibrary } from "./scan-library";

const owen = "da100000-0000-4000-8007-000000000106";

test("a provider runs AI tooth segmentation on a scan and sees it scored against the expert labels", async ({ page }) => {
  test.skip(!hasScanLibrary, noScanLibrary);
  test.setTimeout(90_000);
  await page.goto("/login");
  await page.getByLabel("Username").fill("provider");
  await page.getByLabel("Password").fill(process.env.PMS_DEMO_PASSWORD ?? "DentalDemo!2026");
  await page.getByRole("button", { name: "Sign in" }).click();
  await expect(page.getByRole("navigation", { name: "Primary navigation" })).toBeVisible();
  await page.goto(`/patients/${owen}?tab=chart`);

  const panel = page.getByRole("region", { name: "AI tooth segmentation" });
  await expect(panel).toBeVisible({ timeout: 15_000 });
  // A rerun finds the saved result instead of the button.
  const run = panel.getByRole("button", { name: "Segment with AI" });
  if (await run.isVisible()) await run.click();

  await expect(panel.getByText("Tooth outlines", { exact: false })).toBeVisible({ timeout: 60_000 });
  // A fresh run switches to the AI labels; a saved result opens in chart colours.
  await panel.getByRole("button", { name: "AI labels" }).click();
  await expect(panel.getByRole("button", { name: "AI labels" })).toHaveAttribute("aria-pressed", "true");
  await expect(panel).toContainText("training data");
  await panel.getByRole("button", { name: "Expert labels" }).click();
  await expect(panel.getByRole("button", { name: "Expert labels" })).toHaveAttribute("aria-pressed", "true");
});

test("a scan waiting in the inbox is labelled by the AI before anyone files it", async ({ page }) => {
  test.skip(!hasScanLibrary, noScanLibrary);
  test.setTimeout(90_000);
  await page.goto("/login");
  await page.getByLabel("Username").fill("admin");
  await page.getByLabel("Password").fill(process.env.PMS_DEMO_PASSWORD ?? "DentalDemo!2026");
  await page.getByRole("button", { name: "Sign in" }).click();
  await expect(page.getByRole("navigation", { name: "Primary navigation" })).toBeVisible();
  await page.goto("/scan-inbox");
  // Fresh scans, in case earlier runs filed the demo ones. Exact matches are filed automatically, so keep going
  // until one waits here and the model has labelled it.
  const labelled = page.getByText(/Teeth labelled by AI in/).first();
  for (let attempt = 0; attempt < 8 && !(await labelled.isVisible()); attempt++) {
    await page.getByRole("button", { name: "Simulate a scan" }).click();
    await labelled.waitFor({ timeout: 10_000 }).catch(() => undefined);
  }
  await expect(page.getByText(/Teeth labelled by AI in/).first()).toBeVisible({ timeout: 60_000 });
  // Pin the item by its name: its "labelled by AI" line is replaced by the panel once the preview opens.
  const label = await page.getByRole("article").filter({ hasText: /Teeth labelled by AI/ }).first().getAttribute("aria-label");
  const item = page.getByRole("article", { name: label ?? "" }).first();
  await item.getByRole("button", { name: "Show 3D" }).click();
  await expect(item.getByRole("region", { name: "AI tooth segmentation" })).toBeVisible();
  await expect(item.getByRole("button", { name: "AI labels" })).toHaveAttribute("aria-pressed", "true");
});
