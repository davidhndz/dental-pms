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

async function post(page: Page, path: string, data: object) {
  const csrf = await page.request.get("/api/v1/auth/csrf");
  expect(csrf.ok()).toBeTruthy();
  const { token } = await csrf.json();
  const result = await page.request.post(`/api/v1${path}`, { headers: { "X-CSRF-TOKEN": token }, data });
  expect(result.ok(), await result.text()).toBeTruthy();
  return result.json();
}

test("complete a restoration, update the dental chart and record a partial payment and reversal", async ({ page }) => {
  const lastName = `Completion${Date.now()}`;
  const name = `Avery ${lastName}`;
  await signIn(page, "frontdesk");
  const patient = await post(page, "/patients", { firstName: "Avery", lastName, birthDate: "1992-04-10" });
  await signOut(page);
  await signIn(page, "provider");
  const finding = await post(page, `/patients/${patient.id}/findings`, {
    toothNumber: 30,
    condition: "Decay",
    surfaces: ["Occlusal"],
    note: "Synthetic decay",
  });
  const plan = await post(page, "/treatment-plans", { patientId: patient.id, name: "Synthetic billing plan" });
  const catalog = await page.request.get("/api/v1/treatment-catalog");
  expect(catalog.ok()).toBeTruthy();
  const entries: { id: string; name: string }[] = await catalog.json();
  const restoration = entries.find((entry) => entry.name === "Composite restoration");
  expect(restoration).toBeDefined();
  const treatment = await post(page, `/treatment-plans/${plan.id}/items`, {
    catalogId: restoration?.id,
    toothNumber: 30,
    surfaces: ["Occlusal"],
    findingId: finding.id,
  });

  await signOut(page);
  await signIn(page, "frontdesk");
  await post(page, `/treatment-items/${treatment.id}/accept`, { expectedVersion: treatment.version });
  const options = await page.request.get("/api/v1/scheduling/options");
  expect(options.ok()).toBeTruthy();
  const settings = await options.json();
  const date = new Date(`${settings.today}T00:00:00Z`);
  date.setUTCDate(date.getUTCDate() + 22 - date.getUTCDay());
  const day = date.toISOString().slice(0, 10);
  // Take the first open time that week rather than a fixed one, so demo bookings never collide with it.
  const providerId = settings.providers.find((provider: { name: string }) => provider.name === "Dr. Morgan Ellis").id;
  const appointmentTypeId = settings.appointmentTypes.find((type: { name: string }) => type.name === "Exam").id;
  const search = await page.request.get(
    `/api/v1/availability/next?patientId=${patient.id}&appointmentTypeId=${appointmentTypeId}&providerId=${providerId}` +
      `&from=${encodeURIComponent(`${day}T00:00:00Z`)}&days=14&limit=1`,
  );
  expect(search.ok(), await search.text()).toBeTruthy();
  const [slot] = (await search.json()).slots;
  const appointment = await post(page, "/appointments", {
    patientId: patient.id,
    providerId,
    operatoryId: slot.operatoryId,
    appointmentTypeId,
    scheduledStart: slot.start,
    treatmentItemIds: [treatment.id],
  });
  await post(page, `/appointments/${appointment.id}/check-in`, { expectedVersion: appointment.version });

  await signOut(page);
  await signIn(page, "provider");
  await page.goto(`/schedule?date=${day}`);
  await page.getByRole("region", { name: "Appointment and patient flow list" }).getByRole("button", { name }).click();
  await page.getByRole("button", { name: "Start visit" }).click();
  await page.getByRole("button", { name: "Record procedure" }).click();
  await page.getByLabel("Confirmed chart change").selectOption("ExistingRestoration");
  const current = page.getByLabel("Current finding");
  const decay = current.locator("option").filter({ hasText: "Synthetic decay" });
  await expect(decay).toHaveCount(1);
  await current.selectOption({ label: (await decay.textContent()) ?? "" });
  await page.getByLabel("I confirm this change to the dental chart").check();
  await page.getByRole("button", { name: "Save completed procedure" }).click();
  await expect(page.getByText("Charge posted: $250.00")).toBeVisible();
  await page.getByRole("button", { name: "Complete visit", exact: true }).click();
  await expect(page.getByRole("region", { name: "Selected appointment" })).toContainText("Completed");
  await page.getByRole("link", { name: "Open patient profile" }).click();
  await expect(page.getByRole("button", { name: "Billing", exact: true })).toHaveCount(0);
  await page.getByRole("button", { name: "Chart", exact: true }).click();
  await expect(page.getByRole("button", { name: /^Tooth 30:/ })).toHaveAccessibleName(
    /Existing restoration.*Completed/,
  );

  await signOut(page);
  await signIn(page, "frontdesk");
  await page.goto(`/patients/${patient.id}?tab=billing`);
  await expect(page.getByText("$250.00 account balance")).toBeVisible();
  await page.getByRole("button", { name: "Record payment", exact: true }).click();
  await page.getByLabel("Amount (USD)").fill("100.00");
  await page.getByRole("button", { name: "Save payment" }).click();
  await expect(page.getByText("$150.00 account balance")).toBeVisible();
  await page.getByRole("button", { name: "Reverse payment", exact: true }).click();
  await page.getByLabel("Reason", { exact: true }).fill("Duplicate synthetic payment record");
  await page.getByRole("button", { name: "Confirm reversal" }).click();
  await expect(page.getByText("$250.00 account balance")).toBeVisible();
  await expect(page.getByRole("button", { name: "Reverse payment", exact: true })).toHaveCount(0);
});
