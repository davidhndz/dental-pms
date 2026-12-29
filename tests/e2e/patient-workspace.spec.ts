import { expect, test, type Page } from "@playwright/test";

async function signIn(page: Page, username: string) {
  await page.goto("/login");
  await page.getByLabel("Username").fill(username);
  await page.getByLabel("Password").fill(process.env.PMS_DEMO_PASSWORD ?? "DentalDemo!2026");
  await page.getByRole("button", { name: "Sign in" }).click();
  await page.getByRole("navigation", { name: "Primary navigation" }).getByRole("link", { name: "Patients", exact: true }).click();
  await expect(page.getByRole("heading", { name: "Patients", exact: true })).toBeVisible();
}

test("front desk registers and finds a patient while clinical alert details stay restricted", async ({ page }) => {
  const lastName = `Demo${Date.now()}`;
  await signIn(page, "frontdesk");
  await expect(page.getByRole("link", { name: "Settings" })).toHaveCount(0);
  await page.getByRole("link", { name: "Register patient" }).click();
  await page.getByLabel("First name").fill("Rene");
  await page.getByLabel("Last name").fill(lastName);
  await page.getByLabel("Date of birth").fill("1990-06-12");
  await page.getByLabel("Phone").fill("555-010-5151");
  await page.getByRole("button", { name: "Register patient" }).click();
  await expect(page.getByRole("heading", { name: `Rene ${lastName}` })).toBeVisible();
  await page.getByRole("link", { name: "Edit patient" }).click();
  await page.getByLabel("Responsible party").fill("Synthetic Responsible Party");
  await page.getByRole("button", { name: "Save changes" }).click();
  await expect(page.getByText("Synthetic Responsible Party")).toBeVisible();

  await page.getByRole("navigation", { name: "Primary navigation" }).getByRole("link", { name: "Patients" }).click();
  await page.getByLabel("Search by name or patient ID").fill(lastName.toLowerCase());
  await page.getByRole("button", { name: "Search", exact: true }).click();
  await page.getByRole("link", { name: `Rene ${lastName}` }).click();
  await page.getByRole("button", { name: "Deactivate patient" }).click();
  await page.getByRole("button", { name: "Confirm deactivation" }).click();
  await expect(page.getByText(/P-[A-F0-9]+ · Inactive/)).toBeVisible();
  await page.getByRole("navigation", { name: "Primary navigation" }).getByRole("link", { name: "Patients" }).click();
  await page.getByLabel("Search by name or patient ID").fill("garcia ana");
  await page.getByRole("button", { name: "Search", exact: true }).click();
  await page.getByRole("link", { name: "Ana García" }).click();
  await expect(page.getByText("1 active clinical alert", { exact: true })).toBeVisible();
  await expect(page.getByText("Synthetic allergy alert.", { exact: false })).toHaveCount(0);

  await page.locator(".user-menu > summary").click();
  await page.getByRole("button", { name: "Sign out" }).click();
  await expect(page.getByRole("heading", { name: "Staff sign in" })).toBeVisible();
  await signIn(page, "provider");
  await page.getByRole("navigation", { name: "Primary navigation" }).getByRole("link", { name: "Patients" }).click();
  await page.getByLabel("Search by name or patient ID").fill("garcia ana");
  await page.getByRole("button", { name: "Search", exact: true }).click();
  await page.getByRole("link", { name: "Ana García" }).click();
  await expect(
    page.getByRole("complementary", { name: "Clinical alerts" }).getByText("Synthetic allergy alert. Review the patient's reported history."),
  ).toBeVisible();
  await page.getByRole("button", { name: "Medical history", exact: true }).click();
  await page.getByRole("button", { name: "Add history item" }).click();
  await expect(page.getByLabel("Category").getByRole("option", { name: "Alert" })).toHaveCount(1);
});

test("administrator saves practice settings and can open provider hours", async ({ page }) => {
  await signIn(page, "admin");
  await page.getByRole("link", { name: "Settings" }).click();
  const practiceName = page.getByLabel("Practice name");
  const originalName = await practiceName.inputValue();
  await practiceName.fill("Dental Practice S02");
  await page.getByRole("button", { name: "Save practice settings" }).click();
  await expect(page.getByRole("status")).toHaveText("Practice settings saved.");
  await page.reload();
  await expect(practiceName).toHaveValue("Dental Practice S02");

  await practiceName.fill(originalName);
  await page.getByRole("button", { name: "Save practice settings" }).click();
  await expect(page.getByRole("status")).toHaveText("Practice settings saved.");
  await page.getByRole("button", { name: "Providers", exact: true }).click();
  await page
    .getByRole("row")
    .filter({ hasText: "Dr. Morgan Ellis" })
    .getByRole("button", { name: "Availability" })
    .click();
  await expect(page.getByRole("heading", { name: "Dr. Morgan Ellis availability" })).toBeVisible();
  await expect(page.getByLabel("Opens", { exact: true }).first()).toHaveValue("08:00");
});
