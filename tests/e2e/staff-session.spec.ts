import { expect, test } from '@playwright/test';

for (const [username, role] of [
  ['admin', 'Administrator'],
  ['frontdesk', 'Front desk'],
  ['provider', 'Dentist'],
]) {
  test(`${role} can sign in and sign out`, async ({ page }) => {
    await page.goto('/');
    await expect(page.getByRole('heading', { name: 'Staff sign in' })).toBeVisible();
    await page.getByLabel('Username').fill(username);
    await page.getByLabel('Password').fill(process.env.PMS_DEMO_PASSWORD ?? 'DentalDemo!2026');
    await page.getByRole('button', { name: 'Sign in' }).click();
    await page.locator('.user-menu > summary').click();
    await expect(page.locator('.user-menu-panel .muted')).toContainText(role);

    await page.reload();
    await page.locator('.user-menu > summary').click();
    await expect(page.getByRole('button', { name: 'Sign out' })).toBeVisible();
    await page.getByRole('button', { name: 'Sign out' }).click();
    await expect(page.getByRole('heading', { name: 'Staff sign in' })).toBeVisible();
  });
}
