import { expect, test } from "@playwright/test";

test("admin opens printer setup and schedules the demo print with operator estimates", async ({ page }) => {
  await page.goto("/login");
  await page.getByLabel("Username").fill("admin");
  await page.getByLabel("Password").fill(process.env.PMS_DEMO_PASSWORD ?? "DentalDemo!2026");
  await page.getByRole("button", { name: "Sign in" }).click();
  await page.getByRole("link", { name: "Production", exact: true }).click();
  await expect(page.getByRole("heading", { name: "Production", exact: true })).toBeVisible();

  await page.getByRole("button", { name: "Equipment and staff" }).click();
  await expect(page.getByRole("heading", { name: "Printers", exact: true })).toBeVisible();
  await expect(page.locator('input[value="Demo printer 2"]')).toBeVisible();
  await page.getByRole("button", { name: "Queue", exact: true }).click();

  // Other orders may share the database, so work inside the card that still needs its input confirmed.
  const pending = page.locator("section.production-requirement").filter({ has: page.getByRole("button", { name: "Confirm input", exact: true }) }).first();
  const card = page.locator(`#${await pending.getAttribute("id")}`);
  await card.getByRole("button", { name: "Confirm input", exact: true }).click();
  await expect(card.getByText("Input confirmed", { exact: false })).toBeVisible();
  await card.getByText("Plan job", { exact: true }).click();
  const next = new Date();
  next.setUTCDate(next.getUTCDate() + 10);
  while (next.getUTCDay() !== 1) next.setUTCDate(next.getUTCDate() + 1);
  await card.getByLabel("Setup start", { exact: false }).fill(`${next.toISOString().slice(0, 10)}T09:00`);
  await card.getByRole("combobox", { name: "Printer", exact: true }).selectOption({ label: "Demo printer 1" });
  await card.getByRole("combobox", { name: "Station", exact: true }).selectOption({ label: "Demo finishing station" });
  for (const task of ["Setup staff", "Unload staff", "Post Process staff"]) {
    await card.getByRole("combobox", { name: task, exact: true }).selectOption({ label: "Practice Administrator" });
  }
  await card.getByRole("spinbutton", { name: "Print minutes", exact: true }).fill("55");
  await card.getByRole("button", { name: "Save production plan" }).click();
  await expect(card.getByRole("heading", { name: "Attempt 1 · Scheduled" })).toBeVisible();
  await page.reload();
  await expect(card.getByRole("heading", { name: "Attempt 1 · Scheduled" })).toBeVisible();
  await expect(card.locator(".production-attempt p").filter({ hasText: "Demo printer 1" })).toBeVisible();
  await page.getByRole("button", { name: "Timeline", exact: true }).click();
  await page.getByLabel("Timeline date").fill(next.toISOString().slice(0, 10));
  await expect(page.getByText("Planned occupancy 09:00–10:10", { exact: false })).toBeVisible();
  await expect(page.getByText("Planned print 09:10–10:05", { exact: false })).toBeVisible();
  await expect(page.getByRole("heading", { name: "Delivery deadlines" })).toBeVisible();
});

test("staff review optimizer recommendations and explicitly apply a feasible plan", async ({ page }) => {
  await page.goto("/login");
  await page.getByLabel("Username").fill("admin");
  await page.getByLabel("Password").fill(process.env.PMS_DEMO_PASSWORD ?? "DentalDemo!2026");
  await page.getByRole("button", { name: "Sign in" }).click();
  await page.getByRole("link", { name: "Production", exact: true }).click();
  await expect(page.getByRole("heading", { name: "Production", exact: true })).toBeVisible();

  const base = "/api/v1/production";
  const rows = await (await page.request.get(`${base}/requirements`)).json();
  const csrf = await (await page.request.get("/api/v1/auth/csrf")).json();
  const headers = { "X-CSRF-TOKEN": csrf.token };
  const created = await page.request.post(`${base}/requirements`, { headers, data: {
    treatmentItemId: rows[0].requirement.treatmentItemId,
    requiredBy: new Date(Date.now() + 5 * 86_400_000).toISOString(),
    compatibilityTag: "demo-model",
  } });
  expect(created.ok()).toBeTruthy();
  const requirement = await created.json();
  const approved = await page.request.post(`${base}/requirements/${requirement.id}/confirm-input`,
    { headers, data: { version: requirement.version } });
  expect(approved.ok()).toBeTruthy();
  const queued = await page.request.post(`${base}/jobs`, { headers, data: {
    requirementId: requirement.id, estimates: { setup: 10, print: 36, unload: 5, postProcess: 20 },
  } });
  expect(queued.ok()).toBeTruthy();

  await page.getByRole("button", { name: "Recommendations", exact: true }).click();
  await page.getByRole("button", { name: "Generate recommendations" }).click();
  await expect(page.getByText("36 min printing", { exact: false })).toBeVisible();
  const apply = page.getByRole("button", { name: "Apply proposal", exact: true });
  await expect(apply).toBeDisabled();
  await page.getByRole("checkbox", { name: "Confirm these assignments" }).check();
  await apply.click();
  await expect(page.getByRole("status").filter({ hasText: "Proposed jobs were scheduled" })).toBeVisible();
  const jobs = await (await page.request.get(`${base}/jobs`)).json();
  expect(jobs.find(({ job }) => job.fabricationRequirementId === requirement.id).job.status).toBe("Scheduled");
});
