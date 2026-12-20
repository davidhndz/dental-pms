# Tooth chart pictures

The pictures in this folder are rendered from the tooth models of Open Dental's tooth chart
(`SparksToothChart/Resources/tooth*.obj` and `implant.obj`), as published in
[OpenPMS Dental](https://github.com/Marysville-Dental-Center/OpenPMS-Dental) at commit `a276fa68582115b55aab720a59d1c7dbd645a05f`.

- Licence: GNU Affero General Public License v3 or later (https://www.gnu.org/licenses/agpl-3.0.html).
  These pictures are a work derived from those models and are offered under the same licence.
- Original models: Open Dental Software, Inc., released under the GNU GPL; OpenPMS Dental distributes them under the AGPL.
- Root canal lines (`src/client/src/features/clinical/tooth-chart-geometry.json`): converted from `ToothGraphic.GetRctLines` in the same repository.
- How they were made: `tools/tooth-chart/` in this repository renders each model from the cheek side and the biting
  side with three.js, plus one mask per surface (mesial, distal, facial, lingual, occlusal) and the crown, so the chart
  can colour work onto the surface it touches. Teeth 9 to 24 and the matching primary teeth are mirrored, as in the
  original chart.

Strips hold 52 cells, teeth 1 to 32 then A to T. Each cell is 12 mm wide at 8 pixels per mm.
