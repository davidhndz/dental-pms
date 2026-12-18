import { defineConfig, devices } from '@playwright/test';

const port = Number(process.env.PMS_E2E_PORT ?? '18080');
if (!Number.isInteger(port) || port < 1024 || port > 65535 || port === 8080) {
  throw new Error('Set PMS_E2E_PORT to an available port above 1023, other than the demo port 8080.');
}
const baseURL = `http://127.0.0.1:${port}`;

export default defineConfig({
  testDir: '.',
  // The scenarios share one database. Parallel schedule writes invalidate optimizer proposals.
  workers: 1,
  webServer: {
    command: 'sh ./serve-test-stack.sh',
    url: `${baseURL}/health/ready`,
    reuseExistingServer: false,
    timeout: 180_000,
    gracefulShutdown: { signal: 'SIGTERM', timeout: 20_000 },
    stdout: 'ignore',
    stderr: 'pipe',
  },
  use: {
    ...devices['Desktop Chrome'],
    baseURL,
    trace: 'retain-on-failure',
  },
});
