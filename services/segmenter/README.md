# Tooth segmentation service (demo branch)

A small Python service that labels every triangle of an intraoral scan with its tooth, using **iMeshSegNet**
(Wu et al., IEEE TMI 2022) and the checkpoint its authors trained on **Teeth3DS**. It runs on the CPU.

- `POST /segment` (form fields `file`, `format` = obj/stl/ply, `arch` = upper/lower, optional `name`) returns an FDI
  tooth number per triangle in the file's own order, plus timings and `heldOut`.
- `GET /health`

How it works: the scan is simplified to about 10,000 triangles with VTK's quadric decimation (as the authors'
preprocessing does), the network labels each simplified triangle, and each original triangle takes the label of its 3
nearest simplified triangles. No graph-cut clean-up, which is how the published test score was measured.

| | |
| --- | --- |
| Published test score | Dice 0.914 on Teeth3DS's 600 test scans (authors' Teeth3DS notes) |
| Time | about 3–8 s per jaw on 2–4 CPU cores |
| Memory | about 0.3 GB idle, up to about 1.7 GB on a 400,000-triangle scan |

`heldOut` is true only for scans in Teeth3DS's official test lists (fetched at build time from the 3DTeethSeg
repository, pinned commit). Scans from the other Teeth3DS parts were part of the model's training data, so a score on
them is optimistic; the PMS says so next to the score.

## Licences and credits

- `imeshsegnet.py` is copied unchanged from https://github.com/Tai-Hsien/MeshSegNet (MIT, see `LICENSE-MeshSegNet`).
  Lian et al., "Deep Multi-Scale Mesh Feature Learning for Automated Labeling of Raw Dental Surfaces From 3D Intraoral
  Scanners", IEEE TMI 2020; Wu et al., "Two-Stage Mesh Deep Learning for Automated Tooth Segmentation and Landmark
  Localization on 3D Intraoral Scans", IEEE TMI 2022.
- The checkpoint is downloaded at build time and never stored in this repository. It was trained on Teeth3DS
  (Ben-Hamadou et al.), licensed CC BY-NC-ND 4.0: non-commercial use only.
