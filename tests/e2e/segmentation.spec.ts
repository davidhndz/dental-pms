import { expect, test } from "@playwright/test";

const owen = "da100000-0000-4000-8007-000000000106";

test("a provider runs AI tooth segmentation on a scan and sees it scored against the expert labels", async ({ page }) => {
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
  await expect(panel.getByRole("button", { name: "AI labels" })).toHaveAttribute("aria-pressed", "true");
  await expect(panel).toContainText("training data");
  await panel.getByRole("button", { name: "Expert labels" }).click();
  await expect(panel.getByRole("button", { name: "Expert labels" })).toHaveAttribute("aria-pressed", "true");
});
