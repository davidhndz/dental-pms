import { expect, test, type Page } from "@playwright/test";

/** True when the page itself scrolls sideways: something is wider than the screen. */
const scrollsSideways = (page: Page) =>
  page.evaluate(() => document.documentElement.scrollWidth > document.documentElement.clientWidth + 1);

test.describe("on a phone", () => {
  test.use({ viewport: { width: 375, height: 812 } });

  test("the menu slides in from a button and no main page scrolls sideways", async ({ page }) => {
    await page.goto("/login");
    await page.getByLabel("Username").fill("admin");
    await page.getByLabel("Password").fill(process.env.PMS_DEMO_PASSWORD ?? "DentalDemo!2026");
    await page.getByRole("button", { name: "Sign in" }).click();
    await expect(page.getByRole("heading", { name: /^Good (morning|afternoon|evening)/ })).toBeVisible();

    // The sidebar is off screen until the menu button opens it, and choosing a page closes it again.
    const menu = page.getByRole("button", { name: "Open menu" });
    await expect(menu).toBeVisible();
    await expect(page.getByRole("link", { name: "Patients", exact: true })).not.toBeInViewport();
    await menu.click();
    await expect(page.getByRole("link", { name: "Patients", exact: true })).toBeInViewport();
    await page.getByRole("link", { name: "Patients", exact: true }).click();
    await expect(page.getByRole("heading", { name: "Patients", exact: true })).toBeVisible();
    await expect(page.getByRole("button", { name: "Open menu" })).toBeVisible();

    for (const path of ["/today", "/schedule", "/patients", "/messages", "/scan-inbox", "/billing", "/production", "/settings"]) {
      await page.goto(path);
      await expect(page.locator("main")).toBeVisible();
      await page.waitForTimeout(1200); // the page fills in from its queries
      expect(await scrollsSideways(page), `${path} scrolls sideways`).toBe(false);
    }
  });
});

test.describe("on a tablet held upright", () => {
  test.use({ viewport: { width: 768, height: 1024 } });

  test("pages fit the screen", async ({ page }) => {
    await page.goto("/login");
    await page.getByLabel("Username").fill("provider");
    await page.getByLabel("Password").fill(process.env.PMS_DEMO_PASSWORD ?? "DentalDemo!2026");
    await page.getByRole("button", { name: "Sign in" }).click();
    await expect(page.getByRole("heading", { name: /^Good (morning|afternoon|evening)/ })).toBeVisible();
    for (const path of ["/today", "/schedule", "/patients", "/messages", "/production"]) {
      await page.goto(path);
      await expect(page.locator("main")).toBeVisible();
      await page.waitForTimeout(1200); // the page fills in from its queries
      expect(await scrollsSideways(page), `${path} scrolls sideways`).toBe(false);
    }
  });
});
