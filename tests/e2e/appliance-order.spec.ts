import { expect, test, type Page } from "@playwright/test";

async function signIn(page: Page, username: string) {
  await page.goto("/login");
  await page.getByLabel("Username").fill(username);
  await page.getByLabel("Password").fill(process.env.PMS_DEMO_PASSWORD ?? "DentalDemo!2026");
  await page.getByRole("button", { name: "Sign in" }).click();
  await page.getByRole("navigation", { name: "Primary navigation" }).getByRole("link", { name: "Patients", exact: true }).click();
  await expect(page.getByRole("heading", { name: "Patients", exact: true })).toBeVisible();
}

function cubeStl() {
  const s = 10;
  const v = (x: number, y: number, z: number) => `vertex ${x * s} ${y * s} ${z * s}`;
  const faces: [number[], number[][]][] = [
    [[0, 0, 1], [[-1, -1, 1], [1, -1, 1], [1, 1, 1], [-1, 1, 1]]],
    [[0, 0, -1], [[-1, -1, -1], [-1, 1, -1], [1, 1, -1], [1, -1, -1]]],
    [[0, 1, 0], [[-1, 1, -1], [-1, 1, 1], [1, 1, 1], [1, 1, -1]]],
    [[0, -1, 0], [[-1, -1, -1], [1, -1, -1], [1, -1, 1], [-1, -1, 1]]],
    [[1, 0, 0], [[1, -1, -1], [1, 1, -1], [1, 1, 1], [1, -1, 1]]],
    [[-1, 0, 0], [[-1, -1, -1], [-1, -1, 1], [-1, 1, 1], [-1, 1, -1]]],
  ];
  const lines = ["solid synthetic_cube"];
  for (const [n, [a, b, c, d]] of faces)
    for (const tri of [[a, b, c], [a, c, d]]) {
      lines.push(`facet normal ${n.join(" ")}`, "outer loop", ...tri.map((p) => v(p[0], p[1], p[2])), "endloop", "endfacet");
    }
  lines.push("endsolid synthetic_cube");
  return Buffer.from(lines.join("\n"));
}

async function signOut(page: Page) {
  await page.locator(".user-menu > summary").click();
  await page.getByRole("button", { name: "Sign out" }).click();
  await expect(page.getByRole("heading", { name: "Staff sign in" })).toBeVisible();
}

test("order a night guard with a scan and let the system plan printing and the fitting visit", async ({ page }) => {
  const lastName = `Guard${Date.now()}`;
  const fullName = `Riley ${lastName}`;
  await signIn(page, "frontdesk");
  await page.getByRole("link", { name: "Register patient" }).click();
  await page.getByLabel("First name").fill("Riley");
  await page.getByLabel("Last name").fill(lastName);
  await page.getByLabel("Date of birth").fill("1990-06-12");
  await page.getByRole("button", { name: "Register patient" }).click();
  await expect(page.getByRole("heading", { name: fullName })).toBeVisible();
  const patientUrl = page.url();

  await signOut(page);
  await signIn(page, "provider");
  await page.goto(patientUrl);
  await page.getByRole("button", { name: "Treatments", exact: true }).click();
  await page.getByRole("button", { name: "New plan" }).click();
  await page.getByLabel("Plan name").fill("Synthetic night guard plan");
  await page.getByRole("button", { name: "Save plan" }).click();
  const procedure = page.getByLabel("Procedure", { exact: true });
  await procedure.selectOption({ label: (await procedure.locator("option").filter({ hasText: /Night guard/ }).first().textContent()) ?? "" });
  await page.getByRole("button", { name: "Save proposal" }).click();
  await expect(page.getByText("Proposed", { exact: true })).toBeVisible();
  // Orders use a scan already on the record, so the patient's scan goes on the chart first.
  await page.getByRole("button", { name: "Chart", exact: true }).click();
  await page.getByLabel(/Scan file/).setInputFiles({ name: "synthetic-guard.stl", mimeType: "model/stl", buffer: cubeStl() });
  await page.getByLabel("Arch").selectOption("upper");
  await page.getByRole("button", { name: "Upload scan" }).click();
  await expect(page.getByText(/12 triangles/)).toBeVisible();

  await signOut(page);
  await signIn(page, "frontdesk");
  await page.goto(patientUrl);
  await page.getByRole("button", { name: "Treatments", exact: true }).click();
  await page.getByRole("button", { name: "Order appliance" }).click();
  const order = page.getByRole("region", { name: "Order appliance" });
  // No file to attach: the scan on the record is picked already.
  await expect(order.locator('input[type="file"]')).toHaveCount(0);
  await expect(order.getByLabel("Scan")).toContainText("synthetic-guard.stl");
  await order.getByRole("button", { name: "In 2 weeks" }).click();
  await order.getByRole("button", { name: "Plan order" }).click();
  const plan = order.getByLabel("Order plan");
  await expect(plan.getByText(/Print starts .* and is ready/)).toBeVisible();
  await expect(plan.getByText("Wash and cure")).toBeVisible();
  await expect(plan.getByRole("radio").first()).toBeChecked();
  await expect(order.getByText("Confirming records that the patient accepted this treatment.")).toBeVisible();
  await order.getByRole("button", { name: "Confirm order" }).click();
  await expect(page.getByText(/Night guard ordered/)).toBeVisible();
  await expect(page.getByText(/Fitting visit booked for/)).toBeVisible();

  await page.getByRole("button", { name: "Done" }).click();
  await expect(page.getByText("Scheduled", { exact: true })).toBeVisible();
  await page.getByRole("link", { name: "Production" }).click();
  const row = page.locator(".ready-row").filter({ hasText: fullName });
  await expect(row).toContainText("Night guard");
  await expect(row.locator(".ready-status")).toContainText("Starts");
  // The needed time is the fitting that was just booked.
  await expect(row.locator(".ready-when")).not.toHaveText("—");
});
