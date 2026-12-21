import { expect, test } from "@playwright/test";

test("dentist sends a crown design back, then approves the new revision", async ({ page, browser }) => {
  await page.goto("/login");
  await page.getByLabel("Username").fill("provider");
  await page.getByLabel("Password").fill(process.env.PMS_DEMO_PASSWORD ?? "DentalDemo!2026");
  await page.getByRole("button", { name: "Sign in" }).click();
  await page.getByRole("link", { name: "Production", exact: true }).click();
  await page.getByRole("button", { name: "List", exact: true }).click();

  const crown = page.locator(".case-row").filter({ hasText: "design is ready" }).first();
  // A rerun finds the crown already approved; this test needs a fresh demo for its first half.
  test.skip(!(await crown.isVisible()), "No design waiting for review (demo already used).");
  const caseTitle = (await crown.locator(".case-title").innerText()).trim();
  await crown.locator(".case-title").click();
  const design = page.getByRole("region", { name: "Design and plan" });
  await expect(design).toContainText("Revision 1 is ready for review");
  await expect(design).toContainText("margin traced");

  await design.getByRole("button", { name: "Send back for changes" }).click();
  await design.getByLabel("What should change?").fill("Open the distal contact");
  await design.getByRole("button", { name: "Send back", exact: true }).click();
  await expect(design).toContainText("preparing revision 2");

  // Let the simulated designer finish, as an administrator would with the demo controls.
  const admin = await (await browser.newContext()).newPage();
  await admin.goto("/login");
  await admin.getByLabel("Username").fill("admin");
  await admin.getByLabel("Password").fill(process.env.PMS_DEMO_PASSWORD ?? "DentalDemo!2026");
  await admin.getByRole("button", { name: "Sign in" }).click();
  await admin.waitForURL(/\/today/);
  const simulator = await admin.evaluate(async () => (await fetch("/api/v1/demo/simulator")).status);
  test.skip(simulator === 404, "The simulated designer runs only with the demo simulator on (PMS_SIMULATOR).");
  const fired = await admin.evaluate(async () => {
    const token = (await (await fetch("/api/v1/auth/csrf")).json()).token;
    const response = await fetch("/api/v1/demo/simulator/events", {
      method: "POST",
      headers: { "Content-Type": "application/json", "X-CSRF-TOKEN": token },
      body: JSON.stringify({ kind: "design-ready" }),
    });
    return response.status;
  });
  expect(fired).toBe(200);
  await admin.context().close();
  await page.reload();
  await page.getByRole("button", { name: "List", exact: true }).click();
  // Reopen the same case: other tests may have their own designs ready by now.
  await page.locator(".case-title", { hasText: caseTitle }).first().click();
  await expect(design).toContainText("Revision 2 is ready for review");
  await expect(design).toContainText("Changed as asked: Open the distal contact");
  await design.getByRole("button", { name: "Approve revision 2" }).click();
  await expect(design).toContainText("Revision 2 approved");
  await design.getByText("Revisions (2)").click();
  await expect(design.getByRole("list", { name: "Design revisions" })).toContainText("Sent back for changes");
});
