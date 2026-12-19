import { expect, test } from "@playwright/test";

test("hygienist charts pocket depths and bleeding by keyboard, then finalizes the exam", async ({ page }) => {
  const lastName = `Perio${Date.now()}`;
  await page.goto("/login");
  await page.getByLabel("Username").fill("hygienist");
  await page.getByLabel("Password").fill(process.env.PMS_DEMO_PASSWORD ?? "DentalDemo!2026");
  await page.getByRole("button", { name: "Sign in" }).click();
  await page.getByRole("navigation", { name: "Primary navigation" }).getByRole("link", { name: "Patients", exact: true }).click();
  await page.getByRole("link", { name: "Register patient" }).click();
  await page.getByLabel("First name").fill("Pat");
  await page.getByLabel("Last name").fill(lastName);
  await page.getByLabel("Date of birth").fill("1979-03-02");
  await page.getByRole("button", { name: "Register patient" }).click();
  await expect(page.getByRole("heading", { name: `Pat ${lastName}` })).toBeVisible();

  await page.getByRole("button", { name: "Perio", exact: true }).click();
  await page.getByRole("button", { name: "Start perio exam" }).click();
  const grid = page.getByRole("application", { name: /Perio chart/ });
  await grid.focus();
  for (const key of ["3", "5", "b", "4", "2"]) await page.keyboard.press(key);

  const summary = page.getByLabel("Perio summary");
  await expect(summary).toContainText("Sites charted (of 192)4");
  await expect(summary).toContainText("Deepest pocket5 mm");
  await expect(page.getByRole("button", { name: /Tooth 1 facial: 5 mm pocket, bleeding/ })).toBeVisible();
  await expect(page.getByText("saved", { exact: false }).first()).toBeVisible();

  await page.getByRole("button", { name: "Finalize exam" }).click();
  await expect(page.getByText(/finalized by/)).toBeVisible();
  await page.getByRole("button", { name: "Back to perio history" }).click();
  await expect(page.getByRole("row").filter({ hasText: "Final" })).toHaveCount(1);
});
