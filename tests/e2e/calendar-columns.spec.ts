import { expect, test, type Page } from "@playwright/test";

const ZONE = "America/Los_Angeles";
const ELLIS = "da100000-0000-4000-8004-000000000001";
const HART = "da100000-0000-4000-8004-000000000002";
const OPERATORY_ONE = "da100000-0000-4000-8006-000000000001";
const OPERATORY_TWO = "da100000-0000-4000-8006-000000000002";
const EXAM = "da100000-0000-4000-8009-000000000001";
const patientId = (number: number) => `da100000-0000-4000-8007-${String(number).padStart(12, "0")}`;

async function signInAsFrontDesk(page: Page) {
  await page.goto("/login");
  await page.getByLabel("Username").fill("frontdesk");
  await page.getByLabel("Password").fill(process.env.PMS_DEMO_PASSWORD ?? "DentalDemo!2026");
  await page.getByRole("button", { name: "Sign in" }).click();
  await page.getByRole("navigation", { name: "Primary navigation" }).getByRole("link", { name: "Patients", exact: true }).click();
  await expect(page.getByRole("heading", { name: "Patients", exact: true })).toBeVisible();
}

function offsetOn(date: string) {
  const parts = new Intl.DateTimeFormat("en-US", { timeZone: ZONE, timeZoneName: "longOffset" })
    .formatToParts(new Date(`${date}T12:00:00Z`));
  const value = parts.find((part) => part.type === "timeZoneName")?.value ?? "GMT";
  return value === "GMT" ? "Z" : value.slice(3);
}

async function bookViaApi(
  page: Page,
  date: string,
  time: string,
  patient: number,
  operatory: string,
  provider = ELLIS,
  exam: object = {},
) {
  const csrf = await (await page.request.get("/api/v1/auth/csrf")).json();
  const response = await page.request.post("/api/v1/appointments", {
    headers: { "X-CSRF-TOKEN": csrf.token },
    data: {
      patientId: patientId(patient),
      providerId: provider,
      operatoryId: operatory,
      appointmentTypeId: EXAM,
      scheduledStart: `${date}T${time}:00${offsetOn(date)}`,
      durationMinutes: 30,
      ...exam,
    },
  });
  expect(response.status()).toBe(201);
  return response.json() as Promise<{ id: string; patientName: string }>;
}

async function startOf(page: Page, id: string) {
  const response = await page.request.get(`/api/v1/appointments/${id}`);
  return response.json() as Promise<{ scheduledStart: string; providerId: string }>;
}

async function emptyWeekday(page: Page, daysAhead: number) {
  const options = await (await page.request.get("/api/v1/scheduling/options")).json();
  const day = new Date(`${options.today}T00:00:00Z`);
  day.setUTCDate(day.getUTCDate() + daysAhead);
  while ([0, 6].includes(day.getUTCDay())) day.setUTCDate(day.getUTCDate() + 1);
  return day.toISOString().slice(0, 10);
}

test("staff drag appointments between provider columns and a conflicting drop is reverted", async ({ page }) => {
  await signInAsFrontDesk(page);
  const date = await emptyWeekday(page, 60);
  const first = await bookViaApi(page, date, "09:00", 1, OPERATORY_ONE);
  const second = await bookViaApi(page, date, "10:00", 2, OPERATORY_TWO);
  await page.goto(`/schedule?date=${date}`);
  await expect(page.getByRole("columnheader", { name: "Dr. Avery Hart" })).toBeVisible();
  await expect(page.getByRole("columnheader", { name: "Dr. Morgan Ellis" })).toBeVisible();

  const eventOf = (name: string) => page.locator(".fc-timegrid-event").filter({ hasText: name });
  async function drag(name: string, targetX: number, deltaY: number) {
    const box = await eventOf(name).boundingBox();
    if (!box) throw new Error(`${name} is not on the calendar`);
    await page.mouse.move(box.x + box.width / 2, box.y + 6);
    await page.mouse.down();
    await page.mouse.move(targetX, box.y + 6 + deltaY / 2, { steps: 6 });
    await page.mouse.move(targetX, box.y + 6 + deltaY, { steps: 6 });
    await page.mouse.up();
  }

  const hartHeader = await page.getByRole("columnheader", { name: "Dr. Avery Hart" }).boundingBox();
  const ellisHeader = await page.getByRole("columnheader", { name: "Dr. Morgan Ellis" }).boundingBox();
  if (!hartHeader || !ellisHeader) throw new Error("Column headers are not visible");
  const hourHeight = 86;

  await drag(second.patientName, ellisHeader.x + ellisHeader.width / 2, -hourHeight);
  await expect(page.getByRole("alert")).toContainText("already has an appointment");
  const unchanged = Date.parse(`${date}T10:00:00${offsetOn(date)}`);
  expect(Date.parse((await startOf(page, second.id)).scheduledStart)).toBe(unchanged);
  await expect(eventOf(second.patientName)).toBeVisible();

  await drag(first.patientName, hartHeader.x + hartHeader.width / 2, 0);
  await expect(page.getByRole("status").filter({ hasText: "moved to" })).toBeVisible();
  expect((await startOf(page, first.id)).providerId).toBe(HART);
});

test("dragging a visit keeps the doctor's exam the same number of minutes in", async ({ page }) => {
  await signInAsFrontDesk(page);
  const date = await emptyWeekday(page, 75);
  const visit = await bookViaApi(page, date, "09:00", 1, OPERATORY_ONE, ELLIS, {
    examProviderId: HART,
    examOffsetMinutes: 15,
    examMinutes: 10,
  });
  await page.goto(`/schedule?date=${date}`);
  const event = page.locator(".fc-timegrid-event").filter({ hasText: visit.patientName });
  const box = await event.boundingBox();
  if (!box) throw new Error("The visit is not on the calendar");
  await page.mouse.move(box.x + box.width / 2, box.y + 6);
  await page.mouse.down();
  await page.mouse.move(box.x + box.width / 2, box.y + 60, { steps: 6 });
  await page.mouse.move(box.x + box.width / 2, box.y + 92, { steps: 6 });
  await page.mouse.up();
  await expect(page.getByRole("status").filter({ hasText: "moved to" })).toBeVisible();

  const moved = await (await page.request.get(`/api/v1/appointments/${visit.id}`)).json();
  expect(Date.parse(moved.scheduledStart)).toBeGreaterThan(Date.parse(`${date}T09:00:00${offsetOn(date)}`));
  expect(moved.exam.providerId).toBe(HART);
  expect(Date.parse(moved.exam.start) - Date.parse(moved.scheduledStart)).toBe(15 * 60_000);
  expect(Date.parse(moved.exam.end) - Date.parse(moved.exam.start)).toBe(10 * 60_000);
});

test("clicking a slot opens the booking drawer with the column's provider selected", async ({ page }) => {
  await signInAsFrontDesk(page);
  const date = await emptyWeekday(page, 90);
  await page.goto(`/schedule?date=${date}`);
  const hartHeader = await page.getByRole("columnheader", { name: "Dr. Avery Hart" }).boundingBox();
  if (!hartHeader) throw new Error("Column header is not visible");
  await page.mouse.click(hartHeader.x + hartHeader.width / 2, hartHeader.y + hartHeader.height + 120);
  const drawer = page.getByRole("complementary", { name: "Appointment panel" });
  await expect(drawer.getByRole("heading", { name: "Confirm visit" })).toBeVisible();
  await expect(drawer.getByLabel("Visit summary")).toContainText("Dr. Avery Hart");
  await drawer.getByRole("button", { name: "More options" }).click();
  await expect(drawer.locator("#schedule-provider")).toHaveValue(HART);
  await expect(page.getByRole("region", { name: "Daily calendar" })).toBeVisible();
});
