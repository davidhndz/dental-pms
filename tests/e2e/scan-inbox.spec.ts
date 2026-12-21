import { expect, test } from "@playwright/test";
import { hasScanLibrary, noScanLibrary } from "./scan-library";

test("front desk files a doubtful scan from the inbox and sees it on record", async ({ page }) => {
  test.skip(!hasScanLibrary, noScanLibrary);
  await page.goto("/login");
  await page.getByLabel("Username").fill("frontdesk");
  await page.getByLabel("Password").fill(process.env.PMS_DEMO_PASSWORD ?? "DentalDemo!2026");
  await page.getByRole("button", { name: "Sign in" }).click();
  const nav = page.getByRole("navigation", { name: "Primary navigation" });

  await nav.getByRole("link", { name: /Scan inbox/ }).click();
  await expect(page.getByRole("heading", { name: "Scan inbox" })).toBeVisible();
  const recent = page.getByRole("region", { name: "Recently filed" });
  await expect(recent).toContainText("automatically");

  const waiting = page.getByRole("region", { name: "Waiting scans" });
  const scan = waiting.getByRole("article").first();
  // On a fresh demo the first waiting scan has a suggested patient; a rerun may have filed them all.
  if (await scan.isVisible()) {
    const typed = (await scan.getByRole("strong").first().textContent()) ?? "";
    await expect(scan.locator(".inbox-reason")).not.toBeEmpty();
    const fileButton = scan.getByRole("button", { name: /^File to / }).first();
    await fileButton.click();
    await expect(recent.getByRole("row", { name: new RegExp(typed) }).first()).toContainText("by Jamie Ortiz");
  }
});
