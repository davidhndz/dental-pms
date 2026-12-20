# Rendering the tooth chart pictures

The chart's pictures (`src/client/public/teeth/`) are rendered from Open Dental's tooth models. See that folder's
`NOTICE.md` for the source and the AGPL licence.

1. Download the `.obj` files from `SparksToothChart/Resources` of
   https://github.com/Marysville-Dental-Center/OpenPMS-Dental into a folder named `models` next to `render.html`, and
   link three.js as `three` (for example `ln -s ../../src/client/node_modules/three three`).
2. Extract `rct.json` (the root canal lines in `ToothGraphic.GetRctLines`) if you want to regenerate
   `src/client/src/features/clinical/tooth-chart-geometry.json (with each crown's biting edge)`.
3. Serve the folder (`python3 -m http.server 8765`) and run `node render.mjs all out` with Playwright installed. The
   strips are written to `out/`; copy them into `src/client/public/teeth/`.
