import { expect, test } from "@playwright/test";

test("manager works the outside lab list, closes the day and opens a follow-up list", async ({ page }) => {
  await page.goto("/login");
  await page.getByLabel("Username").fill("manager");
  await page.getByLabel("Password").fill(process.env.PMS_DEMO_PASSWORD ?? "DentalDemo!2026");
  await page.getByRole("button", { name: "Sign in" }).click();
  const nav = page.getByRole("navigation", { name: "Primary navigation" });

  await nav.getByRole("link", { name: "Production", exact: true }).click();
  await page.getByRole("button", { name: "Outside labs" }).click();
  const labs = page.getByRole("region", { name: "Outside lab cases" });
  await expect(labs.getByRole("row", { name: /Clear retainer set/ })).toContainText("Overdue from the lab");
  const bridge = labs.getByRole("row", { name: /Bridge, 3 units/ });
  // On a fresh demo the bridge is waiting to go out; a rerun finds it already sent.
  const send = bridge.getByRole("button", { name: "Mark sent" });
  if (await send.isVisible()) await send.click();
  await expect(bridge).toContainText("At the lab");
  await expect(bridge.getByRole("button", { name: "Mark received" })).toBeVisible();

  await nav.getByRole("link", { name: "Billing", exact: true }).click();
  await page.getByRole("button", { name: "Close the day" }).first().click();
  const close = page.getByRole("region", { name: "Close the day" });
  await expect(close.getByText("Production", { exact: true })).toBeVisible();
  await expect(close.getByRole("heading", { name: "Needs attention today" })).toBeVisible();
  await expect(close.getByRole("button", { name: /Close (the day|anyway)/ })).toBeVisible();

  await page.getByRole("button", { name: "Reports", exact: true }).click();
  const followUp = page.getByRole("region", { name: "Follow-up lists" });
  await followUp.getByRole("button", { name: /Lab cases at risk/ }).click();
  await expect(followUp.getByRole("table", { name: "Lab cases at risk" })).toContainText("Clear retainer set");
});
