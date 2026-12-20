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

### DenPAR periapicals (recommended)

Unzip the DenPAR dataset anywhere under this folder, for example `scan-library/X-Ray/` with its `Training`,
`Validation` and `Testing` folders and the `Characteristics of radiographs included.xlsx` sheet. When the seed finds that
sheet, Owen Takahashi and Jordan Ellison each get ten real periapicals covering every region of the mouth. Each film is
tagged with the teeth the sheet lists, converted from FDI numbering to 1–32, without the patient's missing teeth. The
images come from different people and stand in for one patient's series. DenPAR has no bitewings, so those slots stay
empty.

DenPAR is published under CC BY 4.0 (https://zenodo.org/records/16645076). Credit: Rasnayaka, S., Leuke Bandara, D.,
Jayasundara, A. et al. "DenPAR: Annotated Intra-Oral Periapical Radiographs Dataset for Machine Learning." Scientific
Data 12, 1615 (2025), doi:10.1038/s41597-025-05906-9. Each imported image carries this credit in its notes.

### Your own images

Without DenPAR, PNG or JPEG files in `xrays/` (up to 12, 20 MB each) become Owen Takahashi's X-rays instead of the
synthetic placeholders. A file name containing `pan` makes it a panoramic, `bw` or `bitewing` a bitewing, and `pa` or
`periapical` a periapical; otherwise the first file is treated as the panoramic.

Reset the demo's database for new files to be picked up.
