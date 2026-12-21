"""
Tooth segmentation service for the demo branch.

Runs iMeshSegNet (Wu et al., IEEE TMI 2022) with the checkpoint its authors trained on Teeth3DS, on the CPU.
POST /segment with a scan (OBJ or STL) returns an FDI tooth number for every triangle, in the file's own triangle order,
so the PMS can line the result up with the mesh it already shows. 0 means gum.

Steps, as in the authors' predict.py (without the optional graph cut, which is how their published test scores were
measured):
1. simplify the mesh to about 10,000 triangles (quadric decimation),
2. 15 features per triangle: its 3 corners, its centre and its normal, normalised per scan,
3. the network gives one of 17 classes per simplified triangle,
4. each original triangle takes the class of the 3 nearest simplified triangles (weighted by distance).
"""
import io
import os
import re
import threading
import time

import numpy as np
import torch
import trimesh
from fastapi import FastAPI, File, Form, HTTPException, UploadFile
from scipy.spatial import cKDTree
from vtkmodules.util.numpy_support import numpy_to_vtk, numpy_to_vtkIdTypeArray, vtk_to_numpy
from vtkmodules.vtkCommonCore import vtkPoints
from vtkmodules.vtkCommonDataModel import vtkCellArray, vtkPolyData
from vtkmodules.vtkFiltersCore import vtkQuadricDecimation

from imeshsegnet import iMeshSegNet

CHECKPOINT = os.environ.get("SEGMENTER_CHECKPOINT", "/model/iMeshSegNet_17_classes_teeth3ds.tar")
NUM_CELLS = 10_000
MODEL_NAME = "iMeshSegNet (Teeth3DS checkpoint)"

torch.set_num_threads(max(1, os.cpu_count() or 1))
_model = iMeshSegNet(num_classes=17, num_channels=15)
_model.load_state_dict(torch.load(CHECKPOINT, map_location="cpu", weights_only=True)["model_state_dict"])
_model.eval()
# One scan at a time: a second request waits instead of doubling the memory the model needs.
_lock = threading.Lock()


def _test_ids():
    ids = set()
    for arch in ("upper", "lower"):
        path = os.path.join(os.path.dirname(CHECKPOINT), "split", f"testing_{arch}.txt")
        if os.path.exists(path):
            ids.update(line.strip().lower() for line in open(path) if line.strip())
    return ids


# Teeth3DS's official test split. The checkpoint's published score (Dice 0.914) was measured on these scans.
TEST_IDS = _test_ids()

app = FastAPI(title="Tooth segmentation (demo)")


def read_obj(data: bytes):
    """Vertices and triangles of an OBJ in file order (polygons are fanned into triangles, like the PMS reader)."""
    vertices, faces = [], []
    for raw in data.decode("utf-8", errors="replace").splitlines():
        if raw.startswith("v "):
            vertices.append(raw.split()[1:4])
        elif raw.startswith("f "):
            ids = [int(part.split("/")[0]) for part in raw.split()[1:]]
            ids = [i - 1 if i > 0 else len(vertices) + i for i in ids]
            for k in range(1, len(ids) - 1):
                faces.append((ids[0], ids[k], ids[k + 1]))
    return np.asarray(vertices, dtype=np.float64), np.asarray(faces, dtype=np.int64)


def read_mesh(data: bytes, fmt: str):
    fmt = fmt.lower().lstrip(".")
    if fmt == "obj":
        return read_obj(data)
    if fmt in ("stl", "ply"):
        mesh = trimesh.load(io.BytesIO(data), file_type=fmt, process=False)
        return np.asarray(mesh.vertices, dtype=np.float64), np.asarray(mesh.faces, dtype=np.int64)
    raise HTTPException(status_code=415, detail=f"Unsupported scan format: {fmt}")


def simplify(vertices, faces, target):
    """VTK quadric decimation to about `target` triangles, the same filter the authors' preprocessing uses (via vedo)."""
    if len(faces) <= target:
        return vertices, faces
    points = vtkPoints()
    points.SetData(numpy_to_vtk(np.ascontiguousarray(vertices), deep=True))
    cells = vtkCellArray()
    cells.SetData(numpy_to_vtkIdTypeArray(np.arange(0, 3 * len(faces) + 1, 3, dtype=np.int64), deep=True),
                  numpy_to_vtkIdTypeArray(np.ascontiguousarray(faces.ravel()), deep=True))
    mesh = vtkPolyData()
    mesh.SetPoints(points)
    mesh.SetPolys(cells)
    decimate = vtkQuadricDecimation()
    decimate.SetInputData(mesh)
    decimate.SetTargetReduction(1 - target / len(faces))
    decimate.Update()
    out = decimate.GetOutput()
    small_vertices = vtk_to_numpy(out.GetPoints().GetData()).astype(np.float64)
    small_faces = vtk_to_numpy(out.GetPolys().GetConnectivityArray()).reshape(-1, 3).astype(np.int64)
    if len(small_faces) > target * 1.5:
        raise HTTPException(status_code=422, detail="The scan could not be simplified enough to segment.")
    return small_vertices, small_faces


def face_normals(vertices, faces):
    normals = np.cross(vertices[faces[:, 1]] - vertices[faces[:, 0]], vertices[faces[:, 2]] - vertices[faces[:, 0]])
    return normals / np.maximum(np.linalg.norm(normals, axis=1, keepdims=True), 1e-12)


def features(vertices, faces, normals):
    """The authors' compute_features: 9 corner coordinates, 3 for the centre, 3 for the normal."""
    vertices = vertices - vertices.mean(axis=0)
    cells = vertices[faces].reshape(-1, 9)
    centres = vertices[faces].mean(axis=1)
    cells = (cells - np.tile(vertices.mean(axis=0), 3)) / np.tile(vertices.std(axis=0), 3)
    centres = (centres - vertices.min(axis=0)) / (vertices.max(axis=0) - vertices.min(axis=0))
    normals = (normals - normals.mean(axis=0)) / normals.std(axis=0)
    return np.column_stack((cells, centres, normals)).astype("float32")


def class_to_fdi(classes, arch):
    """Classes 1..8 are FDI 11..18 (upper) or 31..38 (lower); 9..16 are 21..28 or 41..48. 0 stays gum."""
    classes = np.asarray(classes)
    right, left = (10, 20) if arch == "upper" else (30, 40)
    return np.where(classes == 0, 0, np.where(classes <= 8, right + classes, left + classes - 8)).astype(np.int32)


def held_out(name, arch):
    stem = os.path.splitext(os.path.basename(name or ""))[0].lower()
    if not stem:
        return None
    # The PMS demo names Teeth3DS scans "<patient>-teeth3ds-<id>-<arch>".
    tagged = re.search(r"teeth3ds-([a-z0-9]+)", stem)
    if tagged:
        stem = tagged.group(1)
    key = stem if stem.endswith(("_upper", "_lower")) else f"{stem}_{arch}"
    if key in TEST_IDS:
        return True
    # Teeth3DS ids are 8 letters and digits; anything else is not from the dataset.
    base = key.rsplit("_", 1)[0]
    return False if len(base) == 8 and base.isalnum() else None


@app.get("/health")
def health():
    return {"status": "ok", "model": MODEL_NAME}


@app.post("/segment")
async def segment(file: UploadFile = File(...), format: str = Form(...), arch: str = Form(...), name: str = Form("")):
    if arch not in ("upper", "lower"):
        raise HTTPException(status_code=400, detail="arch must be upper or lower")
    data = await file.read()
    started = time.perf_counter()
    vertices, faces = read_mesh(data, format)
    if len(faces) < 100:
        raise HTTPException(status_code=422, detail="The scan has too few triangles to segment.")

    small_vertices, small_faces = simplify(vertices, faces, NUM_CELLS)
    simplified = time.perf_counter()

    x = torch.from_numpy(features(small_vertices, small_faces, face_normals(small_vertices, small_faces)).T[None])
    with _lock, torch.no_grad():
        probabilities = _model(x)[0].numpy()
    small_classes = probabilities.argmax(axis=-1)
    inferred = time.perf_counter()

    # Back to every original triangle: the 3 nearest simplified triangles, weighted by 1/distance.
    centres = small_vertices[small_faces].mean(axis=1)
    distance, nearest = cKDTree(centres).query(vertices[faces].mean(axis=1), k=3)
    weights = 1.0 / np.maximum(distance, 1e-9)
    votes = np.zeros((len(faces), 17))
    for k in range(3):
        np.add.at(votes, (np.arange(len(faces)), small_classes[nearest[:, k]]), weights[:, k])
    classes = votes.argmax(axis=1)
    done = time.perf_counter()

    return {
        "model": MODEL_NAME,
        "triangles": int(len(faces)),
        "simplifiedTriangles": int(len(small_faces)),
        "seconds": round(done - started, 2),
        "inferenceSeconds": round(inferred - simplified, 2),
        # True: a Teeth3DS test scan the model never trained on. False: another Teeth3DS scan (training data). None: not
        # a Teeth3DS file name, so unknown.
        "heldOut": held_out(name, arch),
        "fdi": class_to_fdi(classes, arch).tolist(),
    }
