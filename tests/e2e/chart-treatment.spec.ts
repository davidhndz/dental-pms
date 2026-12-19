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

test("chart a finding, propose treatment, then book and release it from the worklist", async ({ page }) => {
  const lastName = `Chart${Date.now()}`;
  const fullName = `Morgan ${lastName}`;
  await signIn(page, "frontdesk");
  await page.getByRole("link", { name: "Register patient" }).click();
  await page.getByLabel("First name").fill("Morgan");
  await page.getByLabel("Last name").fill(lastName);
  await page.getByLabel("Date of birth").fill("1985-03-20");
  await page.getByRole("button", { name: "Register patient" }).click();
  await expect(page.getByRole("heading", { name: fullName })).toBeVisible();
  const patientUrl = page.url();
  await expect(page.getByRole("button", { name: "Chart", exact: true })).toHaveCount(0);

  await signOut(page);
  await signIn(page, "provider");
  await page.goto(patientUrl);
  await page.getByRole("button", { name: "Chart", exact: true }).click();
  const tooth = page.getByRole("button", { name: /^Tooth 30:/ });
  await tooth.focus();
  await tooth.press("Enter");
  await page.getByRole("button", { name: "Mark examined" }).click();
  await expect(page.getByText(/Last examined/)).toBeVisible();
  await page.getByRole("button", { name: "Add note" }).click();
  const form = page.getByRole("form", { name: "Note on the selected tooth" });
  await form.getByLabel("Decay", { exact: true }).check();
  await form.getByLabel("Occlusal", { exact: true }).check();
  await form.getByLabel("Note", { exact: true }).fill("Synthetic finding for the S04 walkthrough.");
  await form.getByRole("button", { name: "Save note" }).click();
  await expect(tooth).toHaveAccessibleName(/Decay/);
  await page.reload();
  await page.getByRole("button", { name: "Chart", exact: true }).click();
  await page.getByRole("button", { name: /^Tooth 30:/ }).click();
  await expect(page.getByText("Synthetic finding for the S04 walkthrough.")).toBeVisible();
  await page.getByRole("button", { name: "Propose from this" }).click();
  await page.getByLabel("Plan name").fill("Synthetic restorative plan");
  await page.getByRole("button", { name: "Save plan" }).click();
  const procedure = page.getByLabel("Procedure", { exact: true });
  const restoration = procedure.locator("option").filter({ hasText: "Composite restoration" });
  await expect(restoration).toHaveCount(1);
  await procedure.selectOption({ label: (await restoration.textContent()) ?? "" });
  await expect(page.getByLabel("Tooth (1–32 or A–T)")).toHaveValue("30");
  await expect(page.getByLabel("Occlusal", { exact: true })).toBeChecked();
  await page.getByRole("button", { name: "Save proposal" }).click();
  await expect(page.getByText("Proposed", { exact: true })).toBeVisible();

  await signOut(page);
  await signIn(page, "frontdesk");
  await page.goto(patientUrl);
  await page.getByRole("button", { name: "Treatments", exact: true }).click();
  await page.getByRole("button", { name: "Record acceptance" }).click();
  await expect(page.getByText("Accepted", { exact: true })).toBeVisible();
  await expect(page.getByText(/Quoted/)).toHaveCount(0);
  await page.goto("/schedule?panel=treatment");
  const row = page.getByRole("region", { name: "To book" }).getByRole("listitem").filter({ hasText: fullName });
  await row.getByRole("button", { name: "Book", exact: true }).click();
  await expect(page.getByLabel(/Composite restoration/)).toBeChecked();
  await page.locator("#schedule-provider").selectOption({ label: "Dr. Morgan Ellis" });
  await page.locator("#schedule-operatory").selectOption({ label: "Operatory 1" });
  await page.locator("#schedule-type").selectOption({ label: "Treatment" });
  await expect(page.getByLabel("Duration (minutes)")).toHaveValue("40");
  // Take the first open time rather than a fixed one, so demo bookings and the day of the week never collide.
  await page.getByRole("button", { name: "Find next available" }).click();
  const suggestion = page.getByRole("complementary").locator(".record-list button").first();
  await expect(suggestion).toBeVisible();
  await suggestion.click();
  await page.getByRole("button", { name: "Confirm appointment" }).click();
  await expect(page.getByText("Appointment booked.")).toBeVisible();
  await expect(page.getByText("Linked treatment: Composite restoration")).toBeVisible();

  await page.getByRole("button", { name: "Cancel appointment", exact: true }).click();
  await page.getByRole("button", { name: "Confirm cancellation" }).click();
  await expect(page.getByText("Linked treatment: Composite restoration (released)")).toBeVisible();
  await page.goto("/schedule?panel=treatment");
  await expect(row.getByRole("button", { name: "Book", exact: true })).toBeVisible();
});
