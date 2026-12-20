import { expect, test } from "@playwright/test";

// A 1x1 grayscale PNG: enough for the server, which checks the file's first bytes.
const png = Buffer.from(
  "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAAAAAA6fptVAAAACklEQVR4nGNgAAAAAgABSK+kcQAAAABJRU5ErkJggg==",
  "base64",
);

test("hygienist uploads a bitewing, sees it in the full-mouth series, and adds a note on it", async ({ page }) => {
  const lastName = `Xray${Date.now()}`;
  await page.goto("/login");
  await page.getByLabel("Username").fill("hygienist");
  await page.getByLabel("Password").fill(process.env.PMS_DEMO_PASSWORD ?? "DentalDemo!2026");
  await page.getByRole("button", { name: "Sign in" }).click();
  await page.getByRole("navigation", { name: "Primary navigation" }).getByRole("link", { name: "Patients", exact: true }).click();
  await page.getByRole("link", { name: "Register patient" }).click();
  await page.getByLabel("First name").fill("Ray");
  await page.getByLabel("Last name").fill(lastName);
  await page.getByLabel("Date of birth").fill("1985-07-14");
  await page.getByRole("button", { name: "Register patient" }).click();
  await expect(page.getByRole("heading", { name: `Ray ${lastName}` })).toBeVisible();

  await page.getByRole("button", { name: "X-rays", exact: true }).click();
  await expect(page.getByText("No X-rays or photos yet.")).toBeVisible();
  await page.getByRole("button", { name: "Upload image" }).click();
  await page.getByLabel("Image file").setInputFiles({ name: "bw-right.png", mimeType: "image/png", buffer: png });
  await page.getByLabel("Teeth shown").fill("2-5, 28-31");
  await page.getByRole("button", { name: "Upload", exact: true }).click();

  const series = page.getByLabel("Full-mouth series");
  await expect(series.getByRole("button", { name: /Open bitewing #2–5, 28–31/ })).toBeVisible();
  await expect(series.getByText("Left bitewing")).toBeVisible(); // an empty slot keeps its label

  await series.getByRole("button", { name: /Open bitewing/ }).click();
  await page.getByRole("button", { name: "Image note" }).click();
  await page.locator(".xray-frame").click({ position: { x: 20, y: 20 } });
  await page.getByLabel("Note").fill("Calculus on 3 distal");
  await page.getByRole("button", { name: "Save", exact: true }).click();
  await expect(page.locator(".xray-mark-list")).toContainText("Calculus on 3 distal");
  await page.getByRole("button", { name: "Back to images" }).click();
  await expect(page.getByRole("row").filter({ hasText: "Bitewing" })).toContainText("1");
});

test("dentist adds a tooth note on an X-ray and finds it on the chart", async ({ page }) => {
  const text = `Distal bone loss ${Date.now()}`;
  await page.goto("/login");
  await page.getByLabel("Username").fill("provider");
  await page.getByLabel("Password").fill(process.env.PMS_DEMO_PASSWORD ?? "DentalDemo!2026");
  await page.getByRole("button", { name: "Sign in" }).click();
  await page.waitForURL(/\/today/);
  // Owen Takahashi's demo series: real periapicals when the scan library is mounted, drawn placeholders otherwise.
  await page.goto("/patients/da100000-0000-4000-8007-000000000106?tab=xrays");
  await page.getByLabel("Lower teeth").getByRole("button", { name: /Open periapical/ }).first().click();

  await page.getByRole("button", { name: "Tooth note" }).click();
  await page.locator(".xray-frame").click({ position: { x: 60, y: 60 } });
  const which = page.getByRole("group", { name: "Which tooth" });
  const first = which.getByRole("button").first();
  const tooth = ((await first.textContent()) ?? "").replace("#", "").trim();
  await first.click();
  await page.getByPlaceholder(/What you see on this tooth/).fill(text);
  await page.getByRole("button", { name: "Save note" }).click();

  const notes = page.getByRole("region", { name: "Tooth notes" });
  await expect(notes).toContainText(text);
  await expect(notes).toContainText("from this X-ray");
  await expect(page.getByTitle(new RegExp(text))).toContainText(`#${tooth}`);

  await notes.getByRole("listitem").filter({ hasText: text }).getByRole("button", { name: "Show on chart" }).click();
  await expect(page).toHaveURL(new RegExp(`tab=chart&tooth=${tooth}`));
  const side = page.getByLabel("Selected tooth");
  await expect(side.getByRole("heading", { name: `Tooth ${tooth}`, exact: true })).toBeVisible();
  await expect(side).toContainText(text);
  await expect(side).toContainText("from an X-ray");
});

