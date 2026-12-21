import {
  ACESFilmicToneMapping,
  Box3,
  BufferAttribute,
  BufferGeometry,
  Color,
  DirectionalLight,
  DoubleSide,
  Group,
  HemisphereLight,
  Mesh,
  MeshStandardMaterial,
  Object3D,
  PerspectiveCamera,
  PMREMGenerator,
  Raycaster,
  Scene,
  SphereGeometry,
  SRGBColorSpace,
  Vector2,
  Vector3,
  WebGLRenderer,
} from 'three';
import { OrbitControls } from 'three/examples/jsm/controls/OrbitControls.js';
import { RoomEnvironment } from 'three/examples/jsm/environments/RoomEnvironment.js';
import { OBJLoader } from 'three/examples/jsm/loaders/OBJLoader.js';
import { PLYLoader } from 'three/examples/jsm/loaders/PLYLoader.js';
import { STLLoader } from 'three/examples/jsm/loaders/STLLoader.js';
import type { Vector3Tuple } from './imaging-api';
import { fitDistance, isClick } from './scan-math';

export type SceneMarker = { id: string; point: Vector3Tuple; normal: Vector3Tuple; color: string };
/** A click on the scan. `tooth` is the Universal number under it when the scan is labelled, 0 for gum, null otherwise. */
export type Pick = {
  point: Vector3Tuple;
  normal: Vector3Tuple;
  x: number;
  y: number;
  tooth: number | null;
};
export type LabelPosition = { id: string; x: number; y: number; visible: boolean };

export type ScanScene = {
  load(buffer: ArrayBuffer, format: 'stl' | 'ply' | 'obj'): { triangles: number };
  setMarkers(markers: SceneMarker[]): void;
  /** Colours each tooth from a per-triangle map. Returns false when the map does not fit the loaded mesh. */
  setToothMap(map: Uint8Array | null): boolean;
  highlightTooth(tooth: number | null): void;
  /** Tints teeth by colour, such as the condition recorded on each one. */
  setToothTints(tints: ReadonlyMap<number, string>): void;
  /** Gives every tooth its own colour, to compare two labellings of the same scan. */
  setColorByTooth(on: boolean): void;
  /** A spot on top of a labelled tooth to pin a note to, in the file's own coordinates. */
  toothAnchor(tooth: number): { point: Vector3Tuple; normal: Vector3Tuple } | null;
  /** Turns the camera to a labelled tooth. */
  focusTooth(tooth: number): void;
  setMarking(on: boolean): void;
  focus(id: string | null): void;
  resetView(): void;
  turn(): void;
  setAutoRotate(on: boolean): void;
  onPick(handler: (pick: Pick) => void): void;
  onMarkerClick(handler: (id: string) => void): void;
  onFrame(handler: (labels: LabelPosition[]) => void): void;
  dispose(): void;
};

const FOV = 35;
/** The starting orientation: the same as pressing Turn 90° three times. */
const START_TURN = (3 * Math.PI) / 2;
const TOOTH = new Color('#efe7da');
const GUM = new Color('#e2aaa4');
const HIGHLIGHT = new Color('#2f9e7e');
// Neighbouring teeth get clearly different colours, so a boundary or a wrong number stands out.
const PALETTE = [
  '#4e79a7',
  '#f28e2b',
  '#59a14f',
  '#e15759',
  '#76b7b2',
  '#edc948',
  '#b07aa1',
  '#ff9da7',
  '#9c755f',
].map((hex) => new Color(hex));

/**
 * A small three.js scene for one intraoral scan: soft studio light, orbit controls, click-to-pin and camera moves to a
 * pin. Marker points are kept in the file's own coordinates, so a pin lands in the same place every time the scan opens.
 */
export function createScanScene(container: HTMLElement): ScanScene {
  const renderer = new WebGLRenderer({
    antialias: true,
    alpha: true,
    preserveDrawingBuffer: false,
  });
  renderer.setPixelRatio(Math.min(window.devicePixelRatio || 1, 2));
  renderer.outputColorSpace = SRGBColorSpace;
  renderer.toneMapping = ACESFilmicToneMapping;
  renderer.toneMappingExposure = 1.05;
  renderer.domElement.className = 'scan-canvas';
  container.appendChild(renderer.domElement);

  const scene = new Scene();
  const environment = new PMREMGenerator(renderer);
  const room = new RoomEnvironment();
  scene.environment = environment.fromScene(room, 0.04).texture;
  scene.environmentIntensity = 0.55;

  const camera = new PerspectiveCamera(FOV, 1, 0.1, 5000);
  scene.add(camera);
  scene.add(new HemisphereLight(0xffffff, 0x8a9a95, 0.9));
  const key = new DirectionalLight(0xffffff, 1.6);
  key.position.set(0.6, 1, 1.4);
  camera.add(key);
  const rim = new DirectionalLight(0xdfeaff, 0.55);
  rim.position.set(-1.2, 0.4, -1);
  camera.add(rim);

  const controls = new OrbitControls(camera, renderer.domElement);
  controls.enableDamping = true;
  controls.dampingFactor = 0.08;
  controls.rotateSpeed = 0.75;
  controls.autoRotateSpeed = 0.6;
  controls.addEventListener('start', () => {
    flight = undefined;
    controls.autoRotate = false;
  });

  const model = new Group();
  const inner = new Group();
  const pins = new Group();
  model.add(inner);
  inner.add(pins);
  scene.add(model);

  let meshes: Mesh[] = [];
  let radius = 10;
  let markers: SceneMarker[] = [];
  let focused: string | null = null;
  let toothMap: Uint8Array | null = null;
  let highlighted: number | null = null;
  let tints = new Map<number, Color>();
  let byTooth = false;
  let marking = false;
  let pickHandler: ((pick: Pick) => void) | undefined;
  let markerHandler: ((id: string) => void) | undefined;
  let frameHandler: ((labels: LabelPosition[]) => void) | undefined;
  let flight:
    | { from: Vector3; to: Vector3; fromTarget: Vector3; toTarget: Vector3; start: number }
    | undefined;
  let frame = 0;
  const raycaster = new Raycaster();
  const pointer = new Vector2();

  function size() {
    const width = Math.max(container.clientWidth, 1);
    const height = Math.max(container.clientHeight, 1);
    renderer.setSize(width, height, false);
    camera.aspect = width / height;
    camera.updateProjectionMatrix();
  }
  const observer = new ResizeObserver(size);
  observer.observe(container);
  size();

  function clearMeshes() {
    for (const mesh of meshes) {
      inner.remove(mesh);
      mesh.geometry.dispose();
      (mesh.material as MeshStandardMaterial).dispose();
    }
    meshes = [];
  }

  function material(vertexColors: boolean) {
    return new MeshStandardMaterial({
      color: vertexColors ? 0xffffff : new Color('#efe7da'),
      vertexColors,
      roughness: 0.42,
      metalness: 0,
      side: DoubleSide,
    });
  }

  function geometries(buffer: ArrayBuffer, format: 'stl' | 'ply' | 'obj'): BufferGeometry[] {
    if (format === 'stl') return [new STLLoader().parse(buffer)];
    if (format === 'ply') return [new PLYLoader().parse(buffer)];
    const group = new OBJLoader().parse(new TextDecoder().decode(buffer));
    const found: BufferGeometry[] = [];
    group.traverse((child: Object3D) => {
      if (child instanceof Mesh) found.push(child.geometry as BufferGeometry);
    });
    return found;
  }

  /** Paints every triangle as tooth, gum or the highlighted tooth. Only for one non-indexed mesh, as OBJ files load. */
  function paintTeeth() {
    const mesh = meshes[0];
    if (!toothMap || !mesh) return;
    const geometry = mesh.geometry;
    const count = geometry.getAttribute('position').count;
    const colors = new Float32Array(count * 3);
    for (let triangle = 0; triangle < toothMap.length; triangle++) {
      const tooth = toothMap[triangle];
      const color =
        tooth === 0
          ? GUM
          : tooth === highlighted
            ? HIGHLIGHT
            : byTooth
              ? PALETTE[tooth % PALETTE.length]!
              : (tints.get(tooth as number) ?? TOOTH);
      for (let corner = 0; corner < 3; corner++) {
        const offset = (triangle * 3 + corner) * 3;
        colors[offset] = color.r;
        colors[offset + 1] = color.g;
        colors[offset + 2] = color.b;
      }
    }
    geometry.setAttribute('color', new BufferAttribute(colors, 3));
    const surface = mesh.material as MeshStandardMaterial;
    surface.vertexColors = true;
    surface.color.set(0xffffff);
    surface.needsUpdate = true;
  }

  /** The top of a labelled tooth: the triangle furthest along the tooth's average outward normal. */
  function anchorOf(tooth: number) {
    const mesh = meshes[0];
    if (!toothMap || !mesh) return null;
    const position = mesh.geometry.getAttribute('position');
    const a = new Vector3();
    const b = new Vector3();
    const c = new Vector3();
    const centroid = new Vector3();
    const normal = new Vector3();
    const centers: Vector3[] = [];
    for (let triangle = 0; triangle < toothMap.length; triangle++) {
      if (toothMap[triangle] !== tooth) continue;
      a.fromBufferAttribute(position, triangle * 3);
      b.fromBufferAttribute(position, triangle * 3 + 1);
      c.fromBufferAttribute(position, triangle * 3 + 2);
      const center = a.clone().add(b).add(c).divideScalar(3);
      centers.push(center);
      centroid.add(center);
      // The cross product's length is twice the area, so bigger triangles count for more.
      normal.add(b.clone().sub(a).cross(c.clone().sub(a)));
    }
    if (centers.length === 0) return null;
    centroid.divideScalar(centers.length);
    if (normal.lengthSq() === 0) normal.set(0, 1, 0);
    normal.normalize();
    let top = centers[0] as Vector3;
    let best = -Infinity;
    for (const center of centers) {
      const height = center.clone().sub(centroid).dot(normal);
      if (height > best) {
        best = height;
        top = center;
      }
    }
    return { point: top, normal };
  }

  function flyTo(point: Vector3, normal: Vector3) {
    model.updateMatrixWorld();
    const target = inner.localToWorld(point.clone());
    const direction = normal
      .clone()
      .transformDirection(inner.matrixWorld)
      .add(new Vector3(0, 0.35, 0))
      .normalize();
    controls.autoRotate = false;
    viewFrom(direction, target, radius * 1.5, true);
  }

  function markerSize() {
    return Math.max(radius * 0.022, 0.05);
  }

  function drawPins() {
    for (const child of [...pins.children]) {
      pins.remove(child);
      if (child instanceof Mesh) {
        child.geometry.dispose();
        (child.material as MeshStandardMaterial).dispose();
      }
    }
    const pinSize = markerSize();
    for (const marker of markers) {
      const color = new Color(marker.color);
      const pin = new Mesh(
        new SphereGeometry(pinSize, 20, 14),
        new MeshStandardMaterial({
          color,
          emissive: color,
          emissiveIntensity: 0.35,
          roughness: 0.3,
        }),
      );
      const normal = new Vector3(...marker.normal).normalize();
      pin.position.set(...marker.point).addScaledVector(normal, pinSize * 0.7);
      pin.userData.markerId = marker.id;
      pin.scale.setScalar(marker.id === focused ? 1.45 : 1);
      pins.add(pin);
    }
  }

  function viewFrom(direction: Vector3, target: Vector3, distance: number, animate: boolean) {
    const destination = target.clone().addScaledVector(direction.normalize(), distance);
    if (!animate) {
      camera.position.copy(destination);
      controls.target.copy(target);
      flight = undefined;
      return;
    }
    flight = {
      from: camera.position.clone(),
      to: destination,
      fromTarget: controls.target.clone(),
      toTarget: target,
      start: performance.now(),
    };
  }

  function resetView(animate = true) {
    // The bounding sphere is generous for a flat arch, so no extra margin: the jaw fills the frame without clipping.
    const distance = fitDistance(radius, FOV, camera.aspect, 1);
    focused = null;
    drawPins();
    viewFrom(new Vector3(0, 0.45, 1), new Vector3(0, 0, 0), distance, animate);
  }

  function screenOf(world: Vector3) {
    const projected = world.clone().project(camera);
    return {
      x: ((projected.x + 1) / 2) * container.clientWidth,
      y: ((1 - projected.y) / 2) * container.clientHeight,
      inFront: projected.z < 1,
    };
  }

  function labels(): LabelPosition[] {
    model.updateMatrixWorld();
    const lift = markerSize() * 2.2;
    return markers.map((marker) => {
      const normal = new Vector3(...marker.normal)
        .normalize()
        .transformDirection(inner.matrixWorld);
      const world = inner.localToWorld(new Vector3(...marker.point)).addScaledVector(normal, lift);
      const facing = normal.dot(camera.position.clone().sub(world)) > 0;
      const screen = screenOf(world);
      return { id: marker.id, x: screen.x, y: screen.y, visible: screen.inFront && facing };
    });
  }

  function cast(event: PointerEvent, targets: Object3D[]) {
    const bounds = renderer.domElement.getBoundingClientRect();
    pointer.set(
      ((event.clientX - bounds.left) / bounds.width) * 2 - 1,
      -((event.clientY - bounds.top) / bounds.height) * 2 + 1,
    );
    raycaster.setFromCamera(pointer, camera);
    return { hit: raycaster.intersectObjects(targets, false)[0], bounds };
  }

  let down: { x: number; y: number; time: number } | undefined;
  const onDown = (event: PointerEvent) => {
    down = { x: event.clientX, y: event.clientY, time: performance.now() };
  };
  const onUp = (event: PointerEvent) => {
    if (!down || !isClick(down, { x: event.clientX, y: event.clientY, time: performance.now() }))
      return;
    down = undefined;
    const pinHit = cast(event, pins.children).hit;
    if (pinHit && !marking) {
      markerHandler?.(pinHit.object.userData.markerId as string);
      return;
    }
    // A labelled scan always lets a click choose a tooth; an unlabelled one only takes clicks while placing a pin.
    if (!marking && !toothMap) return;
    const { hit, bounds } = cast(event, meshes);
    if (!hit?.face) return;
    const local = inner.worldToLocal(hit.point.clone());
    const normal = hit.face.normal.clone().normalize();
    const tooth =
      toothMap && hit.object === meshes[0] && hit.faceIndex != null
        ? (toothMap[hit.faceIndex] ?? null)
        : null;
    pickHandler?.({
      point: [local.x, local.y, local.z],
      normal: [normal.x, normal.y, normal.z],
      x: event.clientX - bounds.left,
      y: event.clientY - bounds.top,
      tooth,
    });
  };
  renderer.domElement.addEventListener('pointerdown', onDown);
  renderer.domElement.addEventListener('pointerup', onUp);

  function tick(now: number) {
    frame = requestAnimationFrame(tick);
    if (flight) {
      const t = Math.min((now - flight.start) / 650, 1);
      const eased = 1 - Math.pow(1 - t, 3);
      camera.position.lerpVectors(flight.from, flight.to, eased);
      controls.target.lerpVectors(flight.fromTarget, flight.toTarget, eased);
      if (t === 1) flight = undefined;
    }
    controls.update();
    renderer.render(scene, camera);
    frameHandler?.(labels());
  }
  frame = requestAnimationFrame(tick);

  return {
    load(buffer, format) {
      clearMeshes();
      toothMap = null;
      const loaded = geometries(buffer, format);
      if (loaded.length === 0) throw new Error('The file has no mesh.');
      let triangles = 0;
      for (const geometry of loaded) {
        if (!geometry.getAttribute('normal')) geometry.computeVertexNormals();
        const position = geometry.getAttribute('position');
        if (!position || position.count === 0) continue;
        triangles += geometry.index ? geometry.index.count / 3 : position.count / 3;
        const mesh = new Mesh(geometry, material(!!geometry.getAttribute('color')));
        meshes.push(mesh);
        inner.add(mesh);
      }
      if (meshes.length === 0) throw new Error('The file has no triangles.');
      // Scans arrive lying on their back; three quarter-turns stand them the right way up, teeth toward the viewer.
      model.rotation.set(START_TURN, 0, 0);
      inner.position.set(0, 0, 0);
      inner.updateMatrixWorld(true);
      const box = new Box3();
      for (const mesh of meshes) box.expandByObject(mesh);
      const center = box.getCenter(new Vector3());
      radius = Math.max(box.getSize(new Vector3()).length() / 2, 0.01);
      inner.position.copy(center).multiplyScalar(-1);
      camera.near = radius / 200;
      camera.far = radius * 200;
      camera.updateProjectionMatrix();
      controls.minDistance = radius * 0.15;
      controls.maxDistance = radius * 8;
      drawPins();
      resetView(false);
      return { triangles: Math.round(triangles) };
    },
    setToothMap(map) {
      const geometry = meshes[0]?.geometry;
      const fits =
        !!map &&
        meshes.length === 1 &&
        !!geometry &&
        !geometry.index &&
        geometry.getAttribute('position').count === map.length * 3;
      toothMap = fits ? map : null;
      paintTeeth();
      return fits;
    },
    highlightTooth(tooth) {
      if (tooth === highlighted) return;
      highlighted = tooth;
      paintTeeth();
    },
    setMarkers(next) {
      markers = next;
      drawPins();
    },
    setMarking(on) {
      marking = on;
      renderer.domElement.style.cursor = on ? 'crosshair' : '';
    },
    focus(id) {
      focused = id;
      drawPins();
      const marker = markers.find((item) => item.id === id);
      if (!marker) return;
      flyTo(new Vector3(...marker.point), new Vector3(...marker.normal).normalize());
    },
    setToothTints(next) {
      tints = new Map(
        [...next].map(([tooth, color]) => [tooth, TOOTH.clone().lerp(new Color(color), 0.6)]),
      );
      paintTeeth();
    },
    setColorByTooth(on) {
      if (on === byTooth) return;
      byTooth = on;
      paintTeeth();
    },
    toothAnchor(tooth) {
      const anchor = anchorOf(tooth);
      return anchor
        ? {
            point: [anchor.point.x, anchor.point.y, anchor.point.z],
            normal: [anchor.normal.x, anchor.normal.y, anchor.normal.z],
          }
        : null;
    },
    focusTooth(tooth) {
      const anchor = anchorOf(tooth);
      if (anchor) flyTo(anchor.point, anchor.normal);
    },
    resetView: () => resetView(true),
    turn() {
      model.rotation.x += Math.PI / 2;
      resetView(true);
    },
    setAutoRotate(on) {
      controls.autoRotate = on;
    },
    onPick(handler) {
      pickHandler = handler;
    },
    onMarkerClick(handler) {
      markerHandler = handler;
    },
    onFrame(handler) {
      frameHandler = handler;
    },
    dispose() {
      cancelAnimationFrame(frame);
      observer.disconnect();
      renderer.domElement.removeEventListener('pointerdown', onDown);
      renderer.domElement.removeEventListener('pointerup', onUp);
      controls.dispose();
      markers = [];
      drawPins();
      clearMeshes();
      environment.dispose();
      room.dispose?.();
      renderer.dispose();
      renderer.domElement.remove();
    },
  };
}
