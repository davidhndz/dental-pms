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
  await page.getByRole("button", { name: "Sign out" }).click();
  await expect(page.getByRole("heading", { name: "Staff sign in" })).toBeVisible();
}

async function post(page: Page, path: string, data: object) {
  const csrf = await page.request.get("/api/v1/auth/csrf");
  expect(csrf.ok()).toBeTruthy();
  const { token } = await csrf.json();
  const response = await page.request.post(`/api/v1${path}`, { headers: { "X-CSRF-TOKEN": token }, data });
  expect(response.ok(), await response.text()).toBeTruthy();
  return response.json();
}

test("dashboard follows the staff handoff from registration, signing and treatment through checkout and payment", async ({
  page,
}) => {
  test.setTimeout(60_000);
  const lastName = `Notes${Date.now()}`;
  const name = `Jordan ${lastName}`;
  const nav = page.getByRole("navigation", { name: "Primary navigation" });
  const dashboard = nav.getByRole("link", { name: "Dashboard" });
  const financial = page.getByRole("region", { name: "Practice financial report" });
  const visit = page.getByRole("region", { name: "Selected appointment" });
  const summary = (heading: string) =>
    page.locator("section").filter({ has: page.getByRole("heading", { name: heading, exact: true }) });

  await signIn(page, "frontdesk");
  await page.getByRole("link", { name: "Register patient" }).click();
  await page.getByLabel("First name").fill("Jordan");
  await page.getByLabel("Last name").fill(lastName);
  await page.getByLabel("Date of birth").fill("1988-05-14");
  await page.getByRole("button", { name: "Register patient" }).click();
  await expect(page.getByRole("heading", { name })).toBeVisible();
  const profile = page.url();
  const patient = new URL(profile).pathname.split("/").at(-1);
  await expect(page.getByRole("button", { name: "Notes", exact: true })).toHaveCount(0);

  const optionResponse = await page.request.get("/api/v1/scheduling/options");
  expect(optionResponse.ok()).toBeTruthy();
  const settings = await optionResponse.json();
  const date = new Date(`${settings.today}T00:00:00Z`);
  date.setUTCDate(date.getUTCDate() + 29 - date.getUTCDay());
  const day = date.toISOString().slice(0, 10);
  const offset =
    new Intl.DateTimeFormat("en-US", {
      timeZone: settings.timezone,
      timeZoneName: "longOffset",
    })
      .formatToParts(new Date(`${day}T21:00:00Z`))
      .find((part) => part.type === "timeZoneName")
      ?.value.slice(3) || "+00:00";
  const appointment = await post(page, "/appointments", {
    patientId: patient,
    providerId: settings.providers.find((item: { name: string }) => item.name === "Dr. Morgan Ellis").id,
    operatoryId: settings.operatories.find((item: { name: string }) => item.name === "Operatory 1").id,
    appointmentTypeId: settings.appointmentTypes.find((item: { name: string }) => item.name === "Exam").id,
    scheduledStart: `${day}T14:00:00${offset}`,
  });
  await post(page, `/appointments/${appointment.id}/check-in`, { expectedVersion: appointment.version });
  await dashboard.click();
  await expect(summary("Waiting queue").getByRole("link", { name })).toBeVisible();
  await expect(financial).toHaveCount(0);

  await signOut(page);
  await signIn(page, "provider");
  await dashboard.click();
  await summary("Waiting queue").getByRole("link", { name }).click();
  await visit.getByRole("button", { name: "Start visit" }).click();
  await visit.getByRole("link", { name: "Open visit note" }).click();
  await page.getByLabel("Subjective", { exact: true }).fill("Synthetic visit history");
  await page.getByLabel("Objective", { exact: true }).fill("Synthetic exam observations");
  await page.getByLabel("Assessment", { exact: true }).fill("Synthetic assessment");
  await page.getByLabel("Plan", { exact: true }).fill("Review at follow-up");
  await page.getByRole("button", { name: "Save draft" }).click();
  await expect(page.getByText("Draft saved.", { exact: true })).toBeVisible();
  await page.getByLabel("Plan", { exact: true }).fill("Review at next recall");
  await expect(page.getByRole("button", { name: "Sign note", exact: true })).toBeDisabled();
  await page.getByRole("button", { name: "Save draft" }).click();
  await page.getByRole("button", { name: "Sign note", exact: true }).click();
  await page.getByRole("button", { name: "Confirm signature" }).click();
  await expect(page.getByRole("heading", { name: "Signed SOAP note" })).toBeVisible();
  await expect(page.getByLabel("Subjective", { exact: true })).toHaveCount(0);

  await page.getByRole("button", { name: "Add addendum" }).click();
  await page.getByLabel("Addendum", { exact: true }).fill("Synthetic correction for the handoff.");
  await page.getByRole("button", { name: "Save addendum" }).click();
  await expect(page.getByText("Addendum saved.", { exact: true })).toBeVisible();
  await expect(
    page
      .getByRole("region", { name: "Signed note" })
      .getByRole("list")
      .getByText("Synthetic correction for the handoff."),
  ).toBeVisible();
  await page.reload();
  await expect(page.getByText("Synthetic correction for the handoff.")).toBeVisible();
  await expect(page.getByText("Review at next recall")).toBeVisible();

  await dashboard.click();
  await summary("In treatment").getByRole("link", { name }).click();
  await visit.getByRole("button", { name: "Record procedure" }).click();
  const procedure = visit.getByLabel("Procedure", { exact: true });
  const exam = procedure.locator("option").filter({ hasText: "Comprehensive exam" });
  await expect(exam).toHaveCount(1);
  await procedure.selectOption({ label: (await exam.textContent()) ?? "" });
  await visit.getByRole("button", { name: "Save completed procedure" }).click();
  await expect(visit.getByText("Charge posted: $85.00")).toBeVisible();
  await visit.getByRole("button", { name: "Complete visit", exact: true }).click();
  await expect(visit).toContainText("Completed");

  await signOut(page);
  await signIn(page, "frontdesk");
  await dashboard.click();
  await summary("Completed visits").getByRole("link", { name }).click();
  await visit.getByRole("button", { name: "Check out", exact: true }).click();
  await expect(visit).toContainText("Checked out");
  await visit.getByRole("link", { name: "Open patient ledger" }).click();
  await expect(page.getByText("$85.00 account balance")).toBeVisible();
  await page.getByRole("button", { name: "Record payment" }).click();
  await page.getByLabel("Amount (USD)").fill("35.00");
  await page.getByRole("button", { name: "Save payment" }).click();
  await expect(page.getByText("$50.00 account balance")).toBeVisible();

  await signOut(page);
  await signIn(page, "admin");
  await dashboard.click();
  await expect(financial).toBeVisible();
  await expect(financial.getByRole("heading", { name: "Production and collections over seven days" })).toBeVisible();
  await expect(summary("Completed visits").getByRole("link", { name })).toBeVisible();
});
