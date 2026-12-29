import { expect, test, type Page } from "@playwright/test";

const ELLIS = "da100000-0000-4000-8004-000000000001";
const OPERATORY_THREE = "da100000-0000-4000-8006-000000000003";
const EXAM = "da100000-0000-4000-8009-000000000001";

async function signInAsFrontDesk(page: Page) {
  await page.goto("/login");
  await page.getByLabel("Username").fill("frontdesk");
  await page.getByLabel("Password").fill(process.env.PMS_DEMO_PASSWORD ?? "DentalDemo!2026");
  await page.getByRole("button", { name: "Sign in" }).click();
  await page.getByRole("navigation", { name: "Primary navigation" }).getByRole("link", { name: "Patients", exact: true }).click();
  await expect(page.getByRole("heading", { name: "Patients", exact: true })).toBeVisible();
}

function weekdayAfter(todayIso: string, daysAhead: number) {
  const day = new Date(`${todayIso}T00:00:00Z`);
  day.setUTCDate(day.getUTCDate() + daysAhead);
  while (day.getUTCDay() === 0 || day.getUTCDay() === 6) day.setUTCDate(day.getUTCDate() + 1);
  return day;
}

test("week view shows one provider's week and a drag to another day persists", async ({ page }) => {
  await signInAsFrontDesk(page);
  const options = await (await page.request.get("/api/v1/scheduling/options")).json();
  const day = weekdayAfter(options.today, 120);
  const date = day.toISOString().slice(0, 10);
  // Monday to Thursday move forward a day; Friday moves back a day, so the target is always a weekday.
  const target = new Date(day);
  target.setUTCDate(day.getUTCDate() + (day.getUTCDay() === 5 ? -1 : 1));
  const targetDate = target.toISOString().slice(0, 10);

  const csrf = await (await page.request.get("/api/v1/auth/csrf")).json();
  const created = await page.request.post("/api/v1/appointments", {
    headers: { "X-CSRF-TOKEN": csrf.token },
    data: {
      patientId: "da100000-0000-4000-8007-000000000006",
      providerId: ELLIS,
      operatoryId: OPERATORY_THREE,
      appointmentTypeId: EXAM,
      scheduledStart: `${date}T18:00:00Z`,
      durationMinutes: 30,
    },
  });
  expect(created.status()).toBe(201);
  const appointment = (await created.json()) as { id: string; patientName: string };

  await page.goto(`/schedule?date=${date}&view=week`);
  await page.locator(".filter-menu > summary").click();
  await page.locator(".schedule-filter select").first().selectOption({ label: "Dr. Morgan Ellis" });
  await expect(page.getByRole("region", { name: "Weekly calendar" })).toBeVisible();
  const event = page.locator(".fc-timegrid-event").filter({ hasText: appointment.patientName });
  await expect(event).toBeVisible();

  const header = page.locator(`.fc-col-header-cell[data-date="${targetDate}"]`);
  await event.scrollIntoViewIfNeeded();
  const eventBox = await event.boundingBox();
  const headerBox = await header.boundingBox();
  if (!eventBox || !headerBox) throw new Error("Week columns are not visible");
  await event.hover({ position: { x: eventBox.width / 2, y: 8 } });
  await page.mouse.down();
  await page.mouse.move(headerBox.x + headerBox.width / 2, eventBox.y + 6, { steps: 10 });
  await page.mouse.up();
  await expect(page.getByRole("status").filter({ hasText: "moved to" })).toBeVisible();

  const moved = await (await page.request.get(`/api/v1/appointments/${appointment.id}`)).json();
  expect(moved.scheduledStart.slice(0, 10)).toBe(targetDate);
});

test("find next available fills the booking form and saves", async ({ page }) => {
  await signInAsFrontDesk(page);
  await page.goto("/schedule");
  await page.getByRole("button", { name: "Book appointment", exact: true }).click();
  await page.getByRole("button", { name: "Place it on the calendar yourself" }).click();
  await page.getByLabel("Find a patient").fill("Brooks");
  await page.getByRole("complementary").getByRole("button", { name: /^Theo Brooks/ }).click();
  await page.getByRole("button", { name: "More options" }).click();
  await page.locator("#schedule-type").selectOption({ label: "Exam" });
  await page.locator("#schedule-provider").selectOption({ label: "Dr. Avery Hart" });
  await page.getByRole("button", { name: "Find next available" }).click();
  const suggestion = page.getByRole("complementary").locator(".record-list button").first();
  await expect(suggestion).toBeVisible();
  await suggestion.click();
  await expect(page.locator("#schedule-operatory")).not.toHaveValue("");
  await page.getByRole("button", { name: "Confirm appointment" }).click();
  await expect(page.getByText("Appointment booked.")).toBeVisible();
});

test("week view picks which doctor or room to show beside the switch", async ({ page }) => {
  await signInAsFrontDesk(page);
  await page.goto("/schedule?view=week");
  await page.getByLabel("Provider to show").selectOption({ label: "Dr. Morgan Ellis" });
  await expect(page.locator(".schedule-title")).toContainText("Dr. Morgan Ellis");
  await page.getByRole("button", { name: "By operatory" }).click();
  await page.getByLabel("Operatory to show").selectOption({ label: "Operatory 2" });
  await expect(page.locator(".schedule-title")).toContainText("Operatory 2");
});

test("Filters, the profile menu and notifications close on a click elsewhere or Escape", async ({ page }) => {
  await signInAsFrontDesk(page);
  await page.goto("/schedule");
  const away = () => page.locator(".schedule-title").click();

  const filters = page.locator("details.filter-menu");
  await filters.locator("summary").click();
  await expect(filters).toHaveAttribute("open", "");
  await filters.getByLabel("Provider").selectOption({ label: "Dr. Morgan Ellis" });
  await expect(filters).toHaveAttribute("open", "");
  await away();
  await expect(filters).not.toHaveAttribute("open", "");

  const profile = page.locator("details.user-menu");
  await profile.locator("summary").click();
  await expect(profile).toHaveAttribute("open", "");
  await away();
  await expect(profile).not.toHaveAttribute("open", "");
  await profile.locator("summary").click();
  await page.keyboard.press("Escape");
  await expect(profile).not.toHaveAttribute("open", "");

  await page.getByRole("button", { name: /^Notifications/ }).click();
  const bell = page.getByRole("region", { name: "Notifications" });
  await expect(bell).toBeVisible();
  await away();
  await expect(bell).toHaveCount(0);
});

test("Escape closes the selected visit's side panel", async ({ page }) => {
  await signInAsFrontDesk(page);
  const from = new Date(Date.now() - 14 * 86_400_000).toISOString();
  const to = new Date(Date.now() + 14 * 86_400_000).toISOString();
  const list = await page.request.get(`/api/v1/appointments?${new URLSearchParams({ from, to })}`);
  expect(list.ok()).toBeTruthy();
  const first = (await list.json()).items[0];
  test.skip(!first, "No visits to open");
  const date = first.scheduledStart.slice(0, 10);
  await page.goto(`/schedule?date=${date}&visit=${first.id}`);
  const panel = page.getByRole("region", { name: "Selected appointment" });
  await expect(panel).toBeVisible();
  await page.locator(".schedule-title").click();
  await page.keyboard.press("Escape");
  await expect(panel).toHaveCount(0);
});
