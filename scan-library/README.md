# Scan library (local only)

Real intraoral scans for the demo showcase. Everything in this folder except this README is ignored by git and left
out of Docker builds. Compose mounts it read-only at `/scan-library` for the seed step.

When the Production showcase is seeded (`PMS_SHOWCASE=true`), each showcase patient gets a scan from here:

- A lower-jaw scan when the patient's case is on a lower tooth (Universal 17 to 32), an upper-jaw scan for 1 to 16,
  and alternating jaws otherwise.
- Files are found by name anywhere under this folder: `<id>_upper.obj` or `<id>_lower.obj` (`.stl` and `.ply` work
  too). Each must be under the 50 MB upload limit.
- With no files here, the showcase falls back to small placeholder scans.

Set `PMS_SCAN_LIBRARY` to use a folder somewhere else.

## Teeth3DS

The layout the seed expects matches a Teeth3DS download unzipped as is:

```
scan-library/teeth3ds/data_part_1/upper/<id>/<id>_upper.obj
scan-library/teeth3ds/data_part_1/lower/<id>/<id>_lower.obj
```

Teeth3DS is published for research by its authors (https://crns-smartvision.github.io/teeth3ds). Check its terms
before showing it outside a private demo, and never commit the scans.

## X-rays

PNG or JPEG files in `xrays/` (up to 12, 20 MB each) become Owen Takahashi's X-rays instead of the synthetic placeholders.
A file name containing `pan` makes it a panoramic, `bw` or `bitewing` a bitewing, and `pa` or `periapical` a periapical;
otherwise the first file is treated as the panoramic. Reset the demo's database for new files to be picked up.
