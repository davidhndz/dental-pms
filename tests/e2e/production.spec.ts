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
  await expect(page.locator('input[value="Pro 2 class production printer"]')).toBeVisible();
  await page.getByRole("button", { name: "Board", exact: true }).click();

  // Other orders may share the database, so open the one case whose scan is not confirmed yet.
  const demo = page.locator(".ready-row").filter({ hasText: "Confirm scan" }).first();
  await demo.locator(".case-title").click();
  await page.getByRole("complementary", { name: "Appliance details" }).getByText("Advanced", { exact: true }).click();
  const card = page.locator("aside section.production-requirement");
  await card.getByRole("button", { name: "Confirm input", exact: true }).click();
  await expect(card.getByText("Input confirmed", { exact: false })).toBeVisible();
  await card.getByText("Plan job", { exact: true }).click();
  const next = new Date();
  next.setUTCDate(next.getUTCDate() + 10);
  while (next.getUTCDay() !== 1) next.setUTCDate(next.getUTCDate() + 1);
  await card.getByLabel("Setup start", { exact: false }).fill(`${next.toISOString().slice(0, 10)}T09:00`);
  await card.getByRole("combobox", { name: "Printer", exact: true }).selectOption({ label: "Pro 2 class production printer" });
  await card.getByRole("combobox", { name: "Station", exact: true }).selectOption({ label: "Demo finishing station" });
  for (const task of ["Setup staff", "Unload staff", "Post Process staff"]) {
    await card.getByRole("combobox", { name: task, exact: true }).selectOption({ label: "Riley Chen" });
  }
  await card.getByRole("spinbutton", { name: "Print minutes", exact: true }).fill("55");
  await card.getByRole("button", { name: "Save production plan" }).click();
  await expect(card.getByRole("heading", { name: "Attempt 1 · Scheduled" })).toBeVisible();
  await expect(card.locator(".production-attempt p").filter({ hasText: "Pro 2 class production printer" })).toBeVisible();

  // The planned print appears on the printer calendar for that week.
  await page.getByRole("button", { name: "Week", exact: true }).click();
  const chip = page.locator(".cal-chip").filter({ hasText: /9:10 AM/ });
  for (let weeks = 0; weeks < 4 && !(await chip.count()); weeks++) {
    await page.getByRole("button", { name: "Next", exact: true }).click();
    await page.waitForTimeout(300);
  }
  await expect(chip.first()).toBeVisible();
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
    compatibilityTag: "night-guard-resin",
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

  await page.reload();
  await page.getByRole("button", { name: "Schedule waiting cases" }).click();
  const proposal = page.getByLabel("Proposed schedule");
  await expect(proposal).toContainText("starts");
  await proposal.getByRole("button", { name: /^Schedule \d+$/ }).click();
  // Other demo cases may still be waiting afterwards, so check this case's job rather than the panel.
  await expect.poll(async () => {
    const jobs = await (await page.request.get(`${base}/jobs`)).json();
    return jobs.find(({ job }) => job.fabricationRequirementId === requirement.id).job.status;
  }).toBe("Scheduled");
});

test("admin removes an unused printer only after entering their password", async ({ page }) => {
  await page.goto("/login");
  await page.getByLabel("Username").fill("admin");
  await page.getByLabel("Password").fill(process.env.PMS_DEMO_PASSWORD ?? "DentalDemo!2026");
  await page.getByRole("button", { name: "Sign in" }).click();
  await page.getByRole("link", { name: "Production", exact: true }).click();
  await page.getByRole("button", { name: "Equipment and staff" }).click();

  await page.getByText("Add printer", { exact: true }).click();
  const add = page.locator("details", { hasText: "Add printer" }).locator("form");
  await add.getByLabel("Name").fill("Printer to remove");
  await add.getByLabel("Compatibility tags", { exact: false }).fill("demo-model");
  await add.getByRole("button", { name: "Add equipment" }).click();

  const form = page.locator("form", { has: page.locator('input[value="Printer to remove"]') });
  await form.getByText("Remove this printer", { exact: true }).click();
  const remove = form.getByRole("button", { name: "Remove printer", exact: true });
  await expect(remove).toBeDisabled();
  await form.getByLabel("Your password").fill("not the password");
  await remove.click();
  await expect(page.getByText("That password is not correct.")).toBeVisible();
  await expect(page.locator('input[value="Printer to remove"]')).toBeVisible();

  await form.getByLabel("Your password").fill(process.env.PMS_DEMO_PASSWORD ?? "DentalDemo!2026");
  await remove.click();
  await expect(page.locator('input[value="Printer to remove"]')).toHaveCount(0);
});

test("the notification bell opens and the materials tab lists tanks and bottles", async ({ page }) => {
  await page.goto("/login");
  await page.getByLabel("Username").fill("admin");
  await page.getByLabel("Password").fill(process.env.PMS_DEMO_PASSWORD ?? "DentalDemo!2026");
  await page.getByRole("button", { name: "Sign in" }).click();
  await page.getByRole("button", { name: /^Notifications/ }).click();
  await expect(page.getByRole("region", { name: "Notifications" })).toBeVisible();
  await page.getByRole("button", { name: /^Notifications/ }).click();

  await page.getByRole("link", { name: "Production", exact: true }).click();
  await page.getByRole("button", { name: "Materials" }).click();
  await expect(page.getByRole("heading", { name: "Printer tanks" })).toBeVisible();
  await expect(page.getByRole("heading", { name: "Resin on the shelf" })).toBeVisible();
  await expect(page.getByRole("heading", { name: "Printer activity" })).toBeVisible();

  await page.getByRole("button", { name: "Economics" }).click();
  await expect(page.getByRole("list", { name: "Key figures" })).toBeVisible();
  await expect(page.getByRole("heading", { name: "Payback on the printer" })).toBeVisible();
  await page.getByText("Cost assumptions").click();
  await expect(page.getByLabel(/Staff cost per hour/)).toHaveValue("35");
});

test("a failed print shows under Needs you, and Reprint there schedules it again", async ({ page }) => {
  await page.goto("/login");
  await page.getByLabel("Username").fill("admin");
  await page.getByLabel("Password").fill(process.env.PMS_DEMO_PASSWORD ?? "DentalDemo!2026");
  await page.getByRole("button", { name: "Sign in" }).click();
  await page.getByRole("link", { name: "Production", exact: true }).click();
  const fail = page.getByRole("button", { name: "Fail a print" });
  await expect(page.getByRole("region", { name: "Needs you" })).toBeVisible();
  test.skip(!(await fail.isVisible()), "Failing a print needs the demo simulator (PMS_SIMULATOR).");

  const list = page.getByRole("region", { name: "Appliances by when they're needed" });
  const reprints = list.getByRole("button", { name: /^Reprint/ });
  const before = await reprints.count();
  await fail.click();
  await expect(reprints).toHaveCount(before + 1, { timeout: 15_000 });

  // One failure gets its own Reprint button; several share a row that shows them in the list.
  const row = page.locator(".needs-row.danger").filter({ hasText: /failed/ }).first();
  const button = row.getByRole("button");
  if ((await button.innerText()).startsWith("Show them")) {
    await button.click();
    await expect(page.locator(".ready-filter")).toContainText("prints failed");
    await reprints.first().click();
  } else {
    await button.click();
  }
  await expect(reprints).toHaveCount(before, { timeout: 15_000 });
});

test("the printer timeline scrolls across days and the heading follows", async ({ page }) => {
  await page.goto("/login");
  await page.getByLabel("Username").fill("admin");
  await page.getByLabel("Password").fill(process.env.PMS_DEMO_PASSWORD ?? "DentalDemo!2026");
  await page.getByRole("button", { name: "Sign in" }).click();
  await page.getByRole("link", { name: "Production", exact: true }).click();
  const calendar = page.getByRole("region", { name: "Printer calendar" });
  const strip = calendar.locator(".cal-scroll");
  await expect(strip).toBeVisible();
  // Three days on one strip, wider than the screen, opened partway in (on now or 7 am).
  const size = await strip.evaluate((el) => ({ left: el.scrollLeft, width: el.scrollWidth, view: el.clientWidth }));
  expect(size.width).toBeGreaterThan(size.view * 2);
  expect(size.left).toBeGreaterThan(0);
  const heading = calendar.getByRole("heading", { level: 2 });
  const first = await heading.innerText();
  // Scrolling a full day ahead moves the heading to the next day.
  await strip.evaluate((el) => el.scrollBy({ left: 24 * 96 }));
  await expect(heading).not.toHaveText(first);
  await calendar.getByRole("button", { name: "Now" }).click();
  await expect(heading).toHaveText(first);
});

test("the job panel moves a job to its next step", async ({ page }) => {
  await page.goto("/login");
  await page.getByLabel("Username").fill("admin");
  await page.getByLabel("Password").fill(process.env.PMS_DEMO_PASSWORD ?? "DentalDemo!2026");
  await page.getByRole("button", { name: "Sign in" }).click();
  await page.getByRole("link", { name: "Production", exact: true }).click();
  const rows = page.locator(".ready-row");
  await expect(rows.first()).toBeVisible();
  const panel = page.getByRole("complementary", { name: "Appliance details" });
  // Open cases until one has a step this person can do now.
  const count = await rows.count();
  let found = false;
  for (let index = 0; index < Math.min(count, 25) && !found; index++) {
    await rows.nth(index).locator(".case-title").click();
    const button = panel.locator(".case-next .primary-button");
    if ((await button.count()) && (await button.isEnabled())) {
      const before = (await button.innerText()).trim();
      page.once("dialog", (dialog) => void dialog.accept());
      await button.click();
      await expect(panel.locator(".case-next")).not.toContainText(before, { timeout: 15_000 });
      found = true;
    }
  }
  test.skip(!found, "No job has a step ready for the admin right now");
});
