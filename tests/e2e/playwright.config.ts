import { defineConfig, devices } from '@playwright/test';

export default defineConfig({
  testDir: '.',
  use: {
    ...devices['Desktop Chrome'],
    baseURL: process.env.PMS_BASE_URL ?? 'http://localhost:8080',
    trace: 'retain-on-failure',
  },
});
