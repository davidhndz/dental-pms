import { expect, test, type Page } from "@playwright/test";

async function signIn(page: Page, username: string) {
  await page.goto("/login");
  await page.getByLabel("Username").fill(username);
  await page.getByLabel("Password").fill(process.env.PMS_DEMO_PASSWORD ?? "DentalDemo!2026");
  await page.getByRole("button", { name: "Sign in" }).click();
  await page.getByRole("navigation", { name: "Primary navigation" }).getByRole("link", { name: "Patients", exact: true }).click();
  await expect(page.getByRole("heading", { name: "Patients", exact: true })).toBeVisible();
}

/** A 20 mm cube as an ASCII STL: a real mesh to click on, with no patient data in the repository. */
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

test("pin a finding on the 3D scan, present the options and book the same-day print in one accept", async ({ page }) => {
  test.setTimeout(90_000);
  const lastName = `Scan${Date.now()}`;
  const fullName = `Avery ${lastName}`;
  await signIn(page, "provider");
  await page.getByRole("link", { name: "Register patient" }).click();
  await page.getByLabel("First name").fill("Avery");
  await page.getByLabel("Last name").fill(lastName);
  await page.getByLabel("Date of birth").fill("1988-03-02");
  await page.getByRole("button", { name: "Register patient" }).click();
  await expect(page.getByRole("heading", { name: fullName })).toBeVisible();
  const patientUrl = page.url();

  await page.getByRole("button", { name: "Chart", exact: true }).click();
  await expect(page.getByText("No intraoral scan yet.", { exact: false })).toBeVisible();
  await page.getByLabel(/Scan file/).setInputFiles({ name: "synthetic-lower.stl", mimeType: "model/stl", buffer: cubeStl() });
  await page.getByLabel("Arch").selectOption("lower");
  await page.getByRole("button", { name: "Upload scan" }).click();
  await expect(page.getByText(/12 triangles/)).toBeVisible();

  // The synthetic scan has no tooth labels, so the tooth comes from the chart and the click places the pin.
  await page.getByRole("button", { name: /^Tooth 19:/ }).click();
  await page.getByRole("button", { name: "Add note" }).click();
  await expect(page.getByText("Click the scan to pin this note", { exact: false })).toBeVisible();
  const stage = page.locator(".scan-stage");
  // Scroll the scan clear of the sticky patient header before clicking its centre.
  await stage.evaluate((element) => element.scrollIntoView({ block: "center" }));
  const box = (await stage.boundingBox())!;
  await page.mouse.click(box.x + box.width / 2, box.y + box.height / 2);
  await expect(page.getByText("Pinned where you clicked", { exact: false })).toBeVisible();
  const form = page.getByRole("form", { name: "Note on the selected tooth" });
  await form.getByLabel("Decay", { exact: true }).check();
  await form.getByLabel("Occlusal").check();
  await form.getByLabel("Note", { exact: true }).fill("Cracked cusp");
  const treatment = form.getByLabel("Propose treatment (optional)");
  await treatment.selectOption({
    label: (await treatment.locator("option").filter({ hasText: /Chairside crown/ }).first().textContent()) ?? "",
  });
  await form.getByRole("button", { name: "Save note" }).click();

  const pin = page.locator(".pin-row").filter({ hasText: "Tooth 19" });
  await expect(pin).toContainText("Decay");
  await expect(pin).toContainText("Chairside crown");
  await expect(page.locator(".scan-pin-label").filter({ hasText: "19" })).toHaveCount(1);

  await page.getByRole("button", { name: "Prepare presentation" }).click();
  const prepare = page.getByRole("region", { name: "Prepare presentation" });
  await prepare.getByRole("button", { name: "Build presentation" }).click();
  // With a key, Claude writes the words (several seconds); without one, the template does. Either names the tooth.
  await expect(prepare.getByLabel("Headline")).toHaveValue(/\S/, { timeout: 60_000 });
  await expect(prepare.getByText(/How this was written: (template|anthropic)/)).toBeVisible();
  await expect(prepare.getByText(/Printed here/).first()).toBeVisible();
  await prepare.getByRole("button", { name: "Approve and present to patient" }).click();

  await expect(page.getByRole("heading", { level: 1 })).toBeVisible();
  const sameDay = page.locator('.option-card[data-kind="SameDay"]');
  await expect(sameDay).toHaveAttribute("data-selected", "true");
  await expect(sameDay).toContainText(/Ready (today|tomorrow|.*) at/);
  await expect(page.getByText(/not a guarantee of benefits/)).toBeVisible();
  await sameDay.getByLabel("How would you like to pay?").selectOption("6");
  await page.getByLabel("Your name").fill(fullName);
  const pad = page.locator(".signature-pad canvas");
  await pad.scrollIntoViewIfNeeded();
  const area = (await pad.boundingBox())!;
  await page.mouse.move(area.x + 20, area.y + area.height / 2);
  await page.mouse.down();
  await page.mouse.move(area.x + area.width / 2, area.y + 20, { steps: 6 });
  await page.mouse.move(area.x + area.width - 20, area.y + area.height - 20, { steps: 6 });
  await page.mouse.up();
  await expect(page.getByText("Signed", { exact: true })).toBeVisible();
  await page.getByRole("button", { name: "Accept and book" }).click();
  await expect(page.getByRole("heading", { name: new RegExp(`All set, ${fullName}`) })).toBeVisible();
  await expect(page.getByText(/Printing booked/).first()).toBeVisible();

  await page.goto(patientUrl);
  await page.getByRole("link", { name: "Production" }).click();
  // A crown is designed and approved before it prints, so the case waits in Design and plan. Its print slot may be
  // today or a later day depending on the clock, so the calendar is not checked here.
  const designColumn = page.getByRole("region", { name: "Design and plan", exact: true });
  await expect(designColumn.getByRole("link", { name: fullName })).toBeVisible();
});
