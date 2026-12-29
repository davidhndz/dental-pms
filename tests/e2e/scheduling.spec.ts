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

test("staff book a patient, keep the form on conflict, and complete the visit handoff", async ({ page }) => {
  await signIn(page, "frontdesk");
  const lastName = `Schedule${Date.now()}`;
  await page.getByRole("link", { name: "Register patient" }).click();
  await page.getByLabel("First name").fill("Cameron");
  await page.getByLabel("Last name").fill(lastName);
  await page.getByLabel("Date of birth").fill("1992-04-10");
  await page.getByRole("button", { name: "Register patient" }).click();
  await expect(page.getByRole("heading", { name: `Cameron ${lastName}` })).toBeVisible();
  await page.getByRole("link", { name: "Book appointment" }).click();
  await page.getByRole("button", { name: "Place it on the calendar yourself" }).click();
  const optionResponse = await page.request.get("/api/v1/scheduling/options");
  expect(optionResponse.ok()).toBeTruthy();
  const schedule = await optionResponse.json();
  const day = new Date(`${schedule.today}T00:00:00Z`);
  day.setUTCDate(day.getUTCDate() + 8 - day.getUTCDay());
  let date = day.toISOString().slice(0, 10);
  for (let attempt = 0; attempt < 8; attempt++) {
    date = day.toISOString().slice(0, 10);
    const next = new Date(day);
    next.setUTCDate(day.getUTCDate() + 1);
    const query = new URLSearchParams({ from: day.toISOString(), to: next.toISOString() });
    const availability = await page.request.get(`/api/v1/appointments?${query}`);
    expect(availability.ok()).toBeTruthy();
    if ((await availability.json()).items.length === 0) break;
    day.setUTCDate(day.getUTCDate() + 7);
  }

  const editor = page.getByRole("heading", { name: "Confirm visit", exact: true });
  await expect(editor).toBeVisible();
  await page.getByRole("button", { name: "More options" }).click();
  await page.locator("#schedule-provider").selectOption({ label: "Dr. Morgan Ellis" });
  await page.locator("#schedule-operatory").selectOption({ label: "Operatory 1" });
  await page.locator("#schedule-type").selectOption({ label: "Exam" });
  await expect(page.getByLabel("Duration (minutes)")).toHaveValue("30");
  await page.getByLabel("Start time").fill(`${date}T13:00`);
  await page.getByRole("button", { name: "Confirm appointment" }).click();
  await expect(page.getByText("Appointment booked.")).toBeVisible();

  const flow = page.getByRole("region", { name: "Appointment and patient flow list" });
  const name = `Cameron ${lastName}`;
  await page.getByRole("button", { name: "Book appointment", exact: true }).click();
  await page.getByRole("button", { name: "Place it on the calendar yourself" }).click();
  await page.getByLabel("Find a patient").fill(lastName);
  await page.getByRole("button", { name: new RegExp(`^${name} · P-`) }).click();
  await page.getByRole("button", { name: "More options" }).click();
  await page.locator("#schedule-provider").selectOption({ label: "Dr. Morgan Ellis" });
  await page.locator("#schedule-operatory").selectOption({ label: "Operatory 1" });
  await page.locator("#schedule-type").selectOption({ label: "Exam" });
  await page.getByLabel("Start time").fill(`${date}T13:00`);
  await page.getByRole("button", { name: "Confirm appointment" }).click();
  await expect(page.getByRole("alert")).toContainText("already has an appointment");
  await expect(page.getByLabel("Start time")).toHaveValue(`${date}T13:00`);
  await page.getByRole("button", { name: "Close", exact: true }).click();
  await flow.getByRole("button", { name }).click();
  await page.getByRole("button", { name: "Check in", exact: true }).click();
  await expect(page.getByRole("region", { name: "Selected appointment" })).toContainText("Checked in");
  await expect(page.getByRole("button", { name: "Start visit" })).toHaveCount(0);

  await signOut(page);
  await signIn(page, "provider");
  await page.goto(`/schedule?date=${date}`);
  await flow.getByRole("button", { name }).click();
  await page.getByRole("button", { name: "Start visit" }).click();
  await page.getByRole("button", { name: "Complete visit" }).click();
  await expect(page.getByRole("region", { name: "Selected appointment" })).toContainText("Completed");

  await signOut(page);
  await signIn(page, "frontdesk");
  await page.goto(`/schedule?date=${date}`);
  await flow.getByRole("button", { name }).click();
  await page.getByRole("button", { name: "Check out", exact: true }).click();
  await expect(page.getByRole("region", { name: "Selected appointment" })).toContainText("Checked out");
  await page.getByRole("link", { name: "Open patient profile" }).click();
  await page.getByRole("button", { name: "Appointments", exact: true }).click();
  await expect(
    page
      .getByRole("region", { name: "Appointment history" })
      .or(page.getByRole("heading", { name: "Appointment history" })),
  ).toBeVisible();
  await expect(page.getByText(/Dr\. Morgan Ellis · Operatory 1 · Checked out/)).toBeVisible();
});

test("a draft block follows clicks on the calendar and nothing is booked until confirm", async ({ page }) => {
  await signIn(page, "frontdesk");
  const lastName = `Draft${Date.now()}`;
  await page.getByRole("link", { name: "Register patient" }).click();
  await page.getByLabel("First name").fill("Riley");
  await page.getByLabel("Last name").fill(lastName);
  await page.getByLabel("Date of birth").fill("1990-06-02");
  await page.getByRole("button", { name: "Register patient" }).click();
  await expect(page.getByRole("heading", { name: `Riley ${lastName}` })).toBeVisible();

  const day = new Date();
  day.setUTCDate(day.getUTCDate() + 15);
  while (day.getUTCDay() !== 2) day.setUTCDate(day.getUTCDate() + 1);
  const date = day.toISOString().slice(0, 10);
  const count = async () =>
    (await (await page.request.get(`/api/v1/appointments?from=${date}T00:00:00Z&to=${date}T23:59:59Z`)).json()).items
      .length;
  const before = await count();

  await page.goto(`/schedule?date=${date}`);
  await page.getByRole("button", { name: "Book appointment", exact: true }).click();
  await page.getByRole("button", { name: "Place it on the calendar yourself" }).click();
  await page.getByLabel("Find a patient").fill(lastName);
  await page.getByRole("button", { name: new RegExp(`^Riley ${lastName} · P-`) }).click();
  await page.getByRole("button", { name: "More options" }).click();
  await page.locator("#schedule-type").selectOption({ label: "Exam" });

  const draft = page.locator(".fc-event.draft-event");
  const clickAt = (time: string) =>
    page
      .locator(`.schedule-calendar .fc-timegrid-slot-lane[data-time="${time}"]`)
      .click({ position: { x: 30, y: 4 }, force: true });
  await clickAt("10:00:00");
  await expect(draft).toBeVisible();
  await expect(draft).toContainText(`Riley ${lastName}`);
  await expect(draft).toContainText("Exam");
  const first = await page.getByLabel("Start time").inputValue();
  expect(first.startsWith(date)).toBeTruthy();

  await clickAt("14:00:00");
  await expect(page.getByLabel("Start time")).not.toHaveValue(first);
  await expect(page.getByRole("button", { name: "Change patient" })).toBeVisible();
  await expect(draft).toHaveCount(1);

  await page.getByLabel("Duration (minutes)").fill("60");
  const box = await draft.boundingBox();
  expect(box!.height).toBeGreaterThan(60);
  expect(await count()).toBe(before);

  await page.getByRole("button", { name: "Close", exact: true }).click();
  await expect(draft).toHaveCount(0);
  expect(await count()).toBe(before);
});

test("Book a visit finds times six months out and on a picked date", async ({ page }) => {
  await signIn(page, "frontdesk");
  await page.goto("/schedule");
  await page.getByRole("button", { name: "Book appointment", exact: true }).click();
  const panel = page.getByRole("region", { name: "Book a visit" });
  await panel.getByLabel("Find a patient").fill("Brooks");
  await panel.getByRole("button", { name: /^Theo Brooks/ }).click();
  await panel.getByRole("combobox", { name: "Visit", exact: true }).selectOption({ label: "Hygiene" });

  const options = await (await page.request.get("/api/v1/scheduling/options")).json();
  const sixMonths = new Date(`${options.today}T12:00:00Z`);
  sixMonths.setUTCMonth(sixMonths.getUTCMonth() + 6);
  await panel.getByRole("button", { name: "6 months" }).click();
  const first = panel.locator(".find-time-results h3").first();
  await expect(first).toBeVisible();
  const shown = new Date(`${await first.textContent()} ${sixMonths.getUTCFullYear()}`);
  expect(shown.getTime()).toBeGreaterThanOrEqual(sixMonths.getTime() - 2 * 86_400_000);

  // Later moves the search on without starting over.
  const before = await first.textContent();
  await panel.getByRole("button", { name: "Later" }).click();
  await expect(first).not.toHaveText(before ?? "");

  // See open days lists every opening that day; shaded days show how open they are.
  await panel.getByRole("button", { name: "See open days" }).click();
  // Late in a busy month the remaining days may only be a little open.
  const openDay = panel.locator(".mini-month-grid button.open-many, .mini-month-grid button.open-few").first();
  await expect(openDay).toBeVisible();
  await openDay.click();
  await expect(panel.getByText(/^Open on /)).toBeVisible();
  const times = panel.locator(".find-time-results .slot-button");
  await expect(times.first()).toBeVisible();

  await times.first().click();
  await expect(page.getByRole("heading", { name: "Confirm visit", exact: true })).toBeVisible();
  await expect(page.getByRole("button", { name: "Book it" })).toBeVisible();
});
