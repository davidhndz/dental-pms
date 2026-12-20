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
  await page.getByRole("button", { name: "Add note" }).click();
  await page.locator(".xray-frame").click({ position: { x: 20, y: 20 } });
  await page.getByLabel("Note").fill("Calculus on 3 distal");
  await page.getByRole("button", { name: "Save", exact: true }).click();
  await expect(page.locator(".xray-mark-list")).toContainText("Calculus on 3 distal");
  await page.getByRole("button", { name: "Back to images" }).click();
  await expect(page.getByRole("row").filter({ hasText: "Bitewing" })).toContainText("1");
});
