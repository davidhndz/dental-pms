import { expect, test, type Page } from "@playwright/test";

const owen = "da100000-0000-4000-8007-000000000106";

async function signIn(page: Page, username: string) {
  await page.goto("/login");
  await page.getByLabel("Username").fill(username);
  await page.getByLabel("Password").fill(process.env.PMS_DEMO_PASSWORD ?? "DentalDemo!2026");
  await page.getByRole("button", { name: "Sign in" }).click();
  await expect(page.getByRole("navigation", { name: "Primary navigation" })).toBeVisible();
}

test("a patient's text becomes a suggested reschedule that the front desk applies with one click", async ({ page }) => {
  await signIn(page, "frontdesk");
  await page.goto("/messages");
  // The demo seeds one such text; on a rerun, play Owen and let the agent read a new one.
  const tagged = page.locator(".thread-row", { has: page.locator(".suggestion-tag") }).first();
  const seeded = await tagged.waitFor({ timeout: 15_000 }).then(() => true, () => false);
  if (seeded) await tagged.click();
  else await page.goto(`/messages?patient=${owen}`);
  const thread = page.getByRole("region", { name: /^Messages with / });
  await expect(thread).toBeVisible();
  const suggestions = thread.getByRole("region", { name: "Suggested changes" });
  const card = suggestions.getByRole("article").first();
  if (!seeded) {
    await thread.getByPlaceholder(/type the patient's reply/).fill("Could I move it to Wednesday afternoon instead?");
    await thread.getByRole("button", { name: "Simulate reply" }).click();
  }

  await expect(card).toBeVisible({ timeout: 40_000 });
  await expect(card).toContainText("asked to reschedule");
  await expect(card).toContainText("Suggested by");
  const chosen = card.locator(".proposal-option.chosen strong").first();
  const label = (await chosen.textContent()) ?? "";
  expect(label).toMatch(/^Move to /);
  await expect(card.getByLabel("Text to the patient")).toHaveValue(/^Hi \w+,/);

  await card.getByRole("button", { name: "Apply" }).click();
  await expect(suggestions.getByRole("status")).toContainText("Applied.");
  await expect(suggestions.getByRole("status")).toContainText("Text sent.");
  const when = label.replace(/^Move to /, "");
  // The wording is Claude's when a key is set and the template's otherwise; the new time is in it either way.
  await expect(thread.locator(".bubbles")).toContainText(when);
});

test("a failed print gets a recovery plan on Production that the manager applies", async ({ page }) => {
  await signIn(page, "manager");
  await page.goto("/production");
  const suggestions = page.getByRole("region", { name: "Suggested changes" });
  const card = suggestions.getByRole("article").first();
  // The demo seeds a failed crown print; on a rerun there may be nothing left to recover.
  const waiting = await card.waitFor({ timeout: 15_000 }).then(() => true, () => false);
  test.skip(!waiting, "No failed print is waiting on this demo.");

  await expect(card).toContainText("Print failed:");
  await expect(card.getByRole("radio").first()).toBeVisible();
  await card.getByRole("button", { name: "Apply" }).click();
  await expect(suggestions.getByRole("status")).toContainText("Applied.");
  await expect(suggestions.getByRole("status")).toContainText(/Reprint (scheduled|queued)/);
});
