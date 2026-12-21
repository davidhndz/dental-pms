import { existsSync } from "node:fs";
import { join } from "node:path";
import { fileURLToPath } from "node:url";

/**
 * The real scans live in scan-library/, which is not in the repository (see scan-library/README.md). Tests that need
 * them skip, with this reason, on a checkout without them, such as CI.
 */
export const hasScanLibrary = existsSync(
  join(process.env.PMS_SCAN_LIBRARY ?? fileURLToPath(new URL("../../scan-library", import.meta.url)), "teeth3ds"),
);
export const noScanLibrary = "Needs the scan library (scan-library/README.md), which is not in the repository.";
