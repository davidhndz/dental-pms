import { expect, test, type Page } from "@playwright/test";

async function signIn(page: Page, username: string) {
  await page.goto("/login");
  await page.getByLabel("Username").fill(username);
  await page.getByLabel("Password").fill(process.env.PMS_DEMO_PASSWORD ?? "DentalDemo!2026");
  await page.getByRole("button", { name: "Sign in" }).click();
  await page.getByRole("navigation", { name: "Primary navigation" }).getByRole("link", { name: "Patients", exact: true }).click();
  await expect(page.getByRole("heading", { name: "Patients", exact: true })).toBeVisible();
}

async function signOut(page: Page) {
  await page.locator(".user-menu > summary").click();
  await page.getByRole("button", { name: "Sign out" }).click();
  await expect(page.getByRole("heading", { name: "Staff sign in" })).toBeVisible();
}

test("order a night guard with a scan and let the system plan printing and the fitting visit", async ({ page }) => {
  const lastName = `Guard${Date.now()}`;
  const fullName = `Riley ${lastName}`;
  await signIn(page, "frontdesk");
  await page.getByRole("link", { name: "Register patient" }).click();
  await page.getByLabel("First name").fill("Riley");
  await page.getByLabel("Last name").fill(lastName);
  await page.getByLabel("Date of birth").fill("1990-06-12");
  await page.getByRole("button", { name: "Register patient" }).click();
  await expect(page.getByRole("heading", { name: fullName })).toBeVisible();
  const patientUrl = page.url();

  await signOut(page);
  await signIn(page, "provider");
  await page.goto(patientUrl);
  await page.getByRole("button", { name: "Treatments", exact: true }).click();
  await page.getByRole("button", { name: "New plan" }).click();
  await page.getByLabel("Plan name").fill("Synthetic night guard plan");
  await page.getByRole("button", { name: "Save plan" }).click();
  const procedure = page.getByLabel("Procedure", { exact: true });
  await procedure.selectOption({ label: (await procedure.locator("option").filter({ hasText: /Night guard/ }).first().textContent()) ?? "" });
  await page.getByRole("button", { name: "Save proposal" }).click();
  await expect(page.getByText("Proposed", { exact: true })).toBeVisible();

  await signOut(page);
  await signIn(page, "frontdesk");
  await page.goto(patientUrl);
  await page.getByRole("button", { name: "Treatments", exact: true }).click();
  await page.getByRole("button", { name: "Order appliance" }).click();
  const order = page.getByRole("region", { name: "Order appliance" });
  await expect(order.getByRole("button", { name: "Plan order" })).toBeDisabled();
  await order.getByLabel("Scan file").setInputFiles({
    name: "synthetic-guard.stl",
    mimeType: "application/octet-stream",
    buffer: Buffer.from("solid synthetic\nendsolid synthetic\n"),
  });
  await expect(order.getByText(/synthetic-guard.stl.*attached/)).toBeVisible();
  await order.getByRole("button", { name: "In 2 weeks" }).click();
  await order.getByRole("button", { name: "Plan order" }).click();
  const plan = order.getByLabel("Order plan");
  await expect(plan.getByText(/Print starts .* and is ready/)).toBeVisible();
  await expect(plan.getByText("Wash and cure")).toBeVisible();
  await expect(plan.getByRole("radio").first()).toBeChecked();
  await expect(order.getByText("Confirming records that the patient accepted this treatment.")).toBeVisible();
  await order.getByRole("button", { name: "Confirm order" }).click();
  await expect(page.getByText(/Night guard ordered/)).toBeVisible();
  await expect(page.getByText(/Fitting visit booked for/)).toBeVisible();

  await page.getByRole("button", { name: "Done" }).click();
  await expect(page.getByText("Scheduled", { exact: true })).toBeVisible();
  await page.getByRole("link", { name: "Production" }).click();
  const scheduledColumn = page.getByRole("region", { name: "Scheduled", exact: true });
  await expect(scheduledColumn.locator(".kanban-card").filter({ hasText: fullName })).toBeVisible();
  await page.getByRole("button", { name: "List", exact: true }).click();
  const row = page.locator(".case-row").filter({ hasText: fullName });
  await expect(row).toContainText("Night guard");
  await expect(row.locator(".stage-chip")).toHaveText("Scheduled");
  await expect(row).toContainText("Fitting");
});
