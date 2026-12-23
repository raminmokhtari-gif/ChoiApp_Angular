import {
  AfterViewInit, Component, ElementRef, NgZone, OnDestroy, ViewChild, signal
} from '@angular/core';
import * as THREE from 'three';

interface City { lat: number; lon: number; }

const CITIES: City[] = [
  { lat: 40.7, lon: -74.0 }, { lat: 51.5, lon: -0.1 }, { lat: 48.8, lon: 2.3 },
  { lat: 25.2, lon: 55.3 }, { lat: 19.0, lon: 72.8 }, { lat: 1.35, lon: 103.8 },
  { lat: 22.3, lon: 114.2 }, { lat: 35.7, lon: 139.7 }, { lat: -33.9, lon: 151.2 },
  { lat: -26.2, lon: 28.0 }, { lat: 6.5, lon: 3.4 }, { lat: -23.5, lon: -46.6 },
  { lat: 19.4, lon: -99.1 }, { lat: 34.0, lon: -118.2 }, { lat: 43.7, lon: -79.4 },
  { lat: 30.0, lon: 31.2 }, { lat: 55.7, lon: 37.6 }, { lat: 41.0, lon: 29.0 },
  { lat: 37.5, lon: 127.0 }, { lat: 31.2, lon: 121.5 }, { lat: 13.7, lon: 100.5 },
  { lat: -6.2, lon: 106.8 }, { lat: -1.3, lon: 36.8 }, { lat: -34.6, lon: -58.4 },
  { lat: -33.4, lon: -70.6 }, { lat: 41.9, lon: -87.6 }, { lat: 25.8, lon: -80.2 },
  { lat: 40.4, lon: -3.7 }, { lat: 52.5, lon: 13.4 }, { lat: 24.7, lon: 46.7 }
];

const ROTATION_PERIOD_S = 40; // one full turn every 40 seconds

function latLonToVec3(lat: number, lon: number, radius: number): THREE.Vector3 {
  const phi = (90 - lat) * (Math.PI / 180);
  const theta = (lon + 180) * (Math.PI / 180);
  return new THREE.Vector3(
    -radius * Math.sin(phi) * Math.cos(theta),
    radius * Math.cos(phi),
    radius * Math.sin(phi) * Math.sin(theta)
  );
}

@Component({
  selector: 'app-earth-globe',
  standalone: true,
  template: `
    <div class="earth-stage" #stage aria-hidden="true"></div>
    @if (fallback()) {
      <div class="earth-fallback" aria-hidden="true">
        <div class="earth-fallback-ball"></div>
      </div>
    }
  `,
  styles: [`
    :host { display: block; position: relative; width: 100%; height: 100%; }
    .earth-stage { position: absolute; inset: 0; }
    .earth-stage canvas { display: block; width: 100%; height: 100%; }
    .earth-fallback { position: absolute; inset: 0; display: grid; place-items: center; }
    .earth-fallback-ball {
      width: min(68%, 58vh); aspect-ratio: 1; border-radius: 50%;
      background: radial-gradient(circle at 36% 32%, #bfe4ff 0%, #3b8bf0 26%, #10326e 62%, #04102a 100%);
      box-shadow: 0 0 70px 14px rgba(59,130,246,.45), inset -22px -18px 60px rgba(0,4,20,.75);
      position: relative; overflow: hidden;
    }
    .earth-fallback-ball::after {
      content: ""; position: absolute; inset: 0; border-radius: 50%;
      background-image: url('/earth/earth-blue-marble.jpg');
      background-size: 200% 100%; background-position: 35% 50%;
      mix-blend-mode: screen; opacity: .55; filter: saturate(1.6) hue-rotate(8deg);
    }
  `]
})
export class EarthGlobeComponent implements AfterViewInit, OnDestroy {
  @ViewChild('stage', { static: true }) stage!: ElementRef<HTMLDivElement>;
  fallback = signal(false);

  private renderer?: THREE.WebGLRenderer;
  private scene?: THREE.Scene;
  private camera?: THREE.PerspectiveCamera;
  private globe?: THREE.Mesh;
  private ringMeshes: { mesh: THREE.Mesh; speed: number }[] = [];
  private arcs: { curve: THREE.QuadraticBezierCurve3; dot: THREE.Mesh; speed: number; offset: number }[] = [];
  private raf = 0;
  private last = 0;
  private clock = 0;
  private running = false;
  private reduced = false;
  private resizeObs?: ResizeObserver;
  private onVis = () => this.handleVisibility();
  private onReduced = () => this.handleReducedChange();

  constructor(private zone: NgZone) {}

  ngAfterViewInit() {
    this.reduced = window.matchMedia('(prefers-reduced-motion: reduce)').matches;
    if (!this.webglAvailable()) { this.fallback.set(true); return; }
    try {
      this.init();
    } catch {
      this.fallback.set(true);
      this.dispose();
      return;
    }
    document.addEventListener('visibilitychange', this.onVis);
    const mq = window.matchMedia('(prefers-reduced-motion: reduce)');
    mq.addEventListener?.('change', this.onReduced);
    if (this.reduced || document.hidden) this.renderOnce();
    else this.start();
  }

  ngOnDestroy() {
    document.removeEventListener('visibilitychange', this.onVis);
    window.matchMedia('(prefers-reduced-motion: reduce)').removeEventListener?.('change', this.onReduced);
    this.dispose();
  }

  private webglAvailable(): boolean {
    try {
      const c = document.createElement('canvas');
      return !!(c.getContext('webgl2') || c.getContext('webgl'));
    } catch { return false; }
  }

  private init() {
    const host = this.stage.nativeElement;
    const w = Math.max(host.clientWidth, 1);
    const h = Math.max(host.clientHeight, 1);
    const small = w < 640;

    this.renderer = new THREE.WebGLRenderer({ antialias: true, alpha: true, powerPreference: 'low-power' });
    this.renderer.setPixelRatio(Math.min(window.devicePixelRatio || 1, small ? 1.25 : 1.75));
    this.renderer.setSize(w, h, false);
    this.renderer.outputColorSpace = THREE.SRGBColorSpace;
    // The canvas is created outside the Angular template, so set its CSS size here.
    // Without this, high-DPI screens show the canvas larger than the pane and shift the globe.
    this.renderer.domElement.style.cssText = 'display:block;width:100%;height:100%';
    host.appendChild(this.renderer.domElement);

    this.scene = new THREE.Scene();
    this.camera = new THREE.PerspectiveCamera(36, w / h, 0.1, 100);
    this.fitCamera(w, h);

    const loader = new THREE.TextureLoader();
    const map = loader.load('/earth/earth-blue-marble.jpg', undefined, undefined, () => {
      this.fallback.set(true);
      this.dispose();
    });
    const water = loader.load('/earth/earth-water.png');
    map.colorSpace = THREE.SRGBColorSpace;
    water.colorSpace = THREE.NoColorSpace;

    // Tilted container for the globe so the rotation axis is inclined.
    const tilt = new THREE.Group();
    tilt.rotation.z = -0.22;
    tilt.rotation.x = 0.12;
    this.scene.add(tilt);

    // ----- Earth surface -----
    const globeGeo = new THREE.SphereGeometry(1, small ? 64 : 96, small ? 44 : 64);
    const globeMat = new THREE.ShaderMaterial({
      uniforms: {
        uMap: { value: map },
        uWater: { value: water },
        uLight: { value: new THREE.Vector3(-0.45, 0.55, 0.85).normalize() }
      },
      vertexShader: /* glsl */`
        varying vec2 vUv;
        varying vec3 vNormalV;
        varying vec3 vNormalW;
        void main() {
          vUv = uv;
          vNormalV = normalize(normalMatrix * normal);
          vNormalW = normalize(mat3(modelMatrix) * normal);
          gl_Position = projectionMatrix * modelViewMatrix * vec4(position, 1.0);
        }
      `,
      fragmentShader: /* glsl */`
        uniform sampler2D uMap;
        uniform sampler2D uWater;
        uniform vec3 uLight;
        varying vec2 vUv;
        varying vec3 vNormalV;
        varying vec3 vNormalW;
        void main() {
          vec3 tex = texture2D(uMap, vUv).rgb;
          float lum = dot(tex, vec3(0.299, 0.587, 0.114));
          float water = texture2D(uWater, vUv).r;
          float land = 1.0 - smoothstep(0.25, 0.75, water);

          // Deep navy oceans, glowing cyan-blue land.
          vec3 ocean = mix(vec3(0.004, 0.022, 0.085), vec3(0.015, 0.10, 0.28), smoothstep(0.0, 0.22, lum));
          vec3 landCol = mix(vec3(0.035, 0.20, 0.62), vec3(0.24, 0.62, 1.0), smoothstep(0.06, 0.55, lum));
          vec3 base = mix(ocean, landCol, land);

          // Soft day/night lighting.
          float diff = max(dot(normalize(vNormalW), normalize(uLight)), 0.0);
          float shade = 0.38 + 0.82 * diff;

          // Fresnel rim glow.
          vec3 viewDir = vec3(0.0, 0.0, 1.0);
          float rim = pow(1.0 - max(dot(normalize(vNormalV), viewDir), 0.0), 3.0);

          vec3 col = base * shade;
          col += land * vec3(0.10, 0.42, 0.95) * 0.22 * (0.55 + 0.45 * diff);
          col += vec3(0.16, 0.58, 1.0) * rim * 1.15;

          gl_FragColor = vec4(col, 1.0);
          #include <colorspace_fragment>
        }
      `
    });
    this.globe = new THREE.Mesh(globeGeo, globeMat);
    tilt.add(this.globe);

    // ----- Atmosphere halo (outside, back faces) -----
    const atmoMat = new THREE.ShaderMaterial({
      transparent: true,
      blending: THREE.AdditiveBlending,
      depthWrite: false,
      side: THREE.BackSide,
      vertexShader: /* glsl */`
        varying vec3 vNormalV;
        varying vec3 vViewDir;
        void main() {
          vec4 mv = modelViewMatrix * vec4(position, 1.0);
          vNormalV = normalize(normalMatrix * normal);
          vViewDir = normalize(-mv.xyz);
          gl_Position = projectionMatrix * mv;
        }
      `,
      fragmentShader: /* glsl */`
        varying vec3 vNormalV;
        varying vec3 vViewDir;
        void main() {
          float rim = pow(1.0 - abs(dot(normalize(vNormalV), normalize(vViewDir))), 3.6);
          vec3 col = mix(vec3(0.08, 0.34, 0.95), vec3(0.32, 0.78, 1.0), rim);
          gl_FragColor = vec4(col * rim * 1.6, rim * 0.85);
        }
      `
    });
    const atmo = new THREE.Mesh(new THREE.SphereGeometry(1.16, 64, 48), atmoMat);
    this.scene.add(atmo);

    // ----- Network points on the surface -----
    const ptCount = CITIES.length + (small ? 24 : 46);
    const pos = new Float32Array(ptCount * 3);
    const phase = new Float32Array(ptCount);
    const size = new Float32Array(ptCount);
    const cityVecs: THREE.Vector3[] = [];
    for (let i = 0; i < ptCount; i++) {
      let lat: number, lon: number;
      if (i < CITIES.length) {
        lat = CITIES[i].lat; lon = CITIES[i].lon;
      } else {
        // Deterministic pseudo-random distribution for extra nodes.
        const r1 = Math.sin(i * 12.9898) * 43758.5453;
        const r2 = Math.sin(i * 78.233) * 12543.1234;
        lat = (Math.abs(r1 % 1) * 150) - 65;
        lon = (Math.abs(r2 % 1) * 360) - 180;
      }
      const v = latLonToVec3(lat, lon, 1.006);
      if (i < CITIES.length) cityVecs.push(v.clone());
      pos[i * 3] = v.x; pos[i * 3 + 1] = v.y; pos[i * 3 + 2] = v.z;
      phase[i] = (i * 1.618) % (Math.PI * 2);
      size[i] = i < CITIES.length ? (22 + (i % 5) * 3) : 12;
    }
    const ptGeo = new THREE.BufferGeometry();
    ptGeo.setAttribute('position', new THREE.BufferAttribute(pos, 3));
    ptGeo.setAttribute('aPhase', new THREE.BufferAttribute(phase, 1));
    ptGeo.setAttribute('aSize', new THREE.BufferAttribute(size, 1));
    const ptMat = new THREE.ShaderMaterial({
      transparent: true,
      blending: THREE.AdditiveBlending,
      depthWrite: false,
      uniforms: { uTime: { value: 0 }, uPr: { value: this.renderer.getPixelRatio() } },
      vertexShader: /* glsl */`
        attribute float aPhase;
        attribute float aSize;
        uniform float uTime;
        uniform float uPr;
        varying float vPulse;
        void main() {
          vec4 mv = modelViewMatrix * vec4(position, 1.0);
          vPulse = 0.55 + 0.45 * sin(uTime * 2.1 + aPhase);
          gl_PointSize = aSize * uPr * (0.75 + 0.5 * vPulse) / -mv.z;
          gl_Position = projectionMatrix * mv;
        }
      `,
      fragmentShader: /* glsl */`
        varying float vPulse;
        void main() {
          float d = length(gl_PointCoord - vec2(0.5));
          float core = smoothstep(0.18, 0.0, d);
          float halo = smoothstep(0.5, 0.0, d) * 0.55;
          float a = (core + halo) * (0.55 + 0.45 * vPulse);
          vec3 col = mix(vec3(0.22, 0.72, 1.0), vec3(0.85, 0.97, 1.0), core);
          gl_FragColor = vec4(col * a, a);
        }
      `
    });
    const points = new THREE.Points(ptGeo, ptMat);
    tilt.add(points);
    this.pointMat = ptMat;

    // ----- Connection arcs with moving light trails -----
    const pairs: [number, number][] = [
      [0, 1], [1, 3], [3, 4], [4, 5], [5, 6], [6, 7], [7, 8], [8, 5],
      [1, 14], [0, 12], [12, 13], [2, 15], [15, 9], [13, 7], [10, 1], [11, 0]
    ];
    const arcLineMat = new THREE.LineBasicMaterial({
      color: 0x38bdf8, transparent: true, opacity: 0.2,
      blending: THREE.AdditiveBlending, depthWrite: false
    });
    const dotGeo = new THREE.SphereGeometry(0.013, 8, 8);
    const dotMat = new THREE.MeshBasicMaterial({
      color: 0x9be7ff, transparent: true, opacity: 0.95, blending: THREE.AdditiveBlending, depthWrite: false
    });
    pairs.forEach(([a, b], idx) => {
      const start = cityVecs[a].clone().multiplyScalar(0.985);
      const end = cityVecs[b].clone().multiplyScalar(0.985);
      const dist = start.distanceTo(end);
      const mid = start.clone().add(end).multiplyScalar(0.5).normalize().multiplyScalar(1 + dist * 0.32);
      const curve = new THREE.QuadraticBezierCurve3(start, mid, end);
      const line = new THREE.Line(new THREE.BufferGeometry().setFromPoints(curve.getPoints(44)), arcLineMat);
      tilt.add(line);
      const dot = new THREE.Mesh(dotGeo, dotMat);
      tilt.add(dot);
      this.arcs.push({ curve, dot, speed: 0.09 + (idx % 4) * 0.02, offset: (idx * 0.37) % 1 });
    });

    // ----- Orbital rings (independent speeds) -----
    const orbit = new THREE.Group();
    orbit.rotation.x = 1.18;
    this.scene.add(orbit);
    const ringSpecs = [
      { r: 1.34, tube: 0.0038, arc: Math.PI * 1.45, color: 0x38bdf8, op: 0.55, speed: 0.16, tilt: 0.0 },
      { r: 1.48, tube: 0.003, arc: Math.PI * 1.15, color: 0x60a5fa, op: 0.38, speed: -0.11, tilt: 0.35 },
      { r: 1.62, tube: 0.0024, arc: Math.PI * 0.9, color: 0x22d3ee, op: 0.28, speed: 0.075, tilt: -0.3 }
    ];
    ringSpecs.forEach((s, i) => {
      const holder = new THREE.Group();
      holder.rotation.z = s.tilt;
      holder.rotation.y = i * 0.4;
      const geo = new THREE.TorusGeometry(s.r, s.tube, 6, 180, s.arc);
      const mat = new THREE.MeshBasicMaterial({
        color: s.color, transparent: true, opacity: s.op,
        blending: THREE.AdditiveBlending, depthWrite: false
      });
      const mesh = new THREE.Mesh(geo, mat);
      holder.add(mesh);
      orbit.add(holder);
      this.ringMeshes.push({ mesh, speed: s.speed });
    });

    // ----- Floating particles -----
    const pCount = small ? 180 : 340;
    const pPos = new Float32Array(pCount * 3);
    const pPhase = new Float32Array(pCount);
    const pSize = new Float32Array(pCount);
    for (let i = 0; i < pCount; i++) {
      const r1 = Math.abs(Math.sin(i * 91.17) * 43758.5453) % 1;
      const r2 = Math.abs(Math.sin(i * 47.31) * 24634.6345) % 1;
      const r3 = Math.abs(Math.sin(i * 13.57) * 15731.7431) % 1;
      const radius = 1.18 + r1 * 0.55;
      const theta = r2 * Math.PI * 2;
      const phi = Math.acos(2 * r3 - 1);
      pPos[i * 3] = radius * Math.sin(phi) * Math.cos(theta);
      pPos[i * 3 + 1] = radius * Math.cos(phi) * 0.85;
      pPos[i * 3 + 2] = radius * Math.sin(phi) * Math.sin(theta);
      pPhase[i] = r1 * Math.PI * 2;
      pSize[i] = 10 + r2 * 16;
    }
    const dustGeo = new THREE.BufferGeometry();
    dustGeo.setAttribute('position', new THREE.BufferAttribute(pPos, 3));
    dustGeo.setAttribute('aPhase', new THREE.BufferAttribute(pPhase, 1));
    dustGeo.setAttribute('aSize', new THREE.BufferAttribute(pSize, 1));
    const dustMat = new THREE.ShaderMaterial({
      transparent: true,
      blending: THREE.AdditiveBlending,
      depthWrite: false,
      uniforms: { uTime: { value: 0 }, uPr: { value: this.renderer.getPixelRatio() } },
      vertexShader: /* glsl */`
        attribute float aPhase;
        attribute float aSize;
        uniform float uTime;
        uniform float uPr;
        varying float vTw;
        void main() {
          vec3 p = position;
          p.y += sin(uTime * 0.55 + aPhase) * 0.075;
          p.x += cos(uTime * 0.32 + aPhase * 1.7) * 0.045;
          vec4 mv = modelViewMatrix * vec4(p, 1.0);
          vTw = 0.35 + 0.65 * (0.5 + 0.5 * sin(uTime * 1.3 + aPhase * 3.0));
          gl_PointSize = aSize * uPr * vTw / -mv.z;
          gl_Position = projectionMatrix * mv;
        }
      `,
      fragmentShader: /* glsl */`
        varying float vTw;
        void main() {
          float d = length(gl_PointCoord - vec2(0.5));
          float a = smoothstep(0.5, 0.0, d) * vTw;
          vec3 col = mix(vec3(0.28, 0.68, 1.0), vec3(0.85, 0.95, 1.0), vTw);
          gl_FragColor = vec4(col * a, a * 0.9);
        }
      `
    });
    const dust = new THREE.Points(dustGeo, dustMat);
    this.scene.add(dust);
    this.dustMat = dustMat;
    this.dust = dust;

    this.resizeObs = new ResizeObserver(() => this.resize());
    this.resizeObs.observe(host);
  }

  private pointMat?: THREE.ShaderMaterial;
  private dustMat?: THREE.ShaderMaterial;
  private dust?: THREE.Points;

  /** Frame the globe and every orbital ring inside the canvas at any pane shape. */
  private fitCamera(w: number, h: number) {
    if (!this.camera) return;
    const aspect = Math.max(w / h, 0.25);
    const halfFov = THREE.MathUtils.degToRad(this.camera.fov / 2);
    const halfH = Math.max(1.42, 1.74 / aspect);
    this.camera.aspect = aspect;
    this.camera.position.set(0, 0, halfH / Math.tan(halfFov));
    this.camera.updateProjectionMatrix();
  }

  private resize() {
    if (!this.renderer || !this.camera) return;
    const host = this.stage.nativeElement;
    const w = Math.max(host.clientWidth, 1);
    const h = Math.max(host.clientHeight, 1);
    this.fitCamera(w, h);
    this.renderer.setSize(w, h, false);
    if (!this.running) this.renderOnce();
  }

  private start() {
    if (this.running) return;
    this.running = true;
    this.last = performance.now();
    this.zone.runOutsideAngular(() => {
      const tick = (now: number) => {
        if (!this.running) return;
        const dt = Math.min((now - this.last) / 1000, 0.05);
        this.last = now;
        this.advance(dt);
        this.render();
        this.raf = requestAnimationFrame(tick);
      };
      this.raf = requestAnimationFrame(tick);
    });
  }

  private stop() {
    this.running = false;
    cancelAnimationFrame(this.raf);
  }

  private advance(dt: number) {
    this.clock += dt;
    if (this.globe) this.globe.rotation.y += (Math.PI * 2 / ROTATION_PERIOD_S) * dt;
    for (const r of this.ringMeshes) r.mesh.rotation.z += r.speed * dt;
    for (const a of this.arcs) {
      const t = (this.clock * a.speed + a.offset) % 1;
      const p = a.curve.getPoint(t);
      a.dot.position.copy(p);
      const s = Math.sin(Math.PI * t);
      a.dot.scale.setScalar(0.4 + s * 1.1);
    }
    if (this.dust) this.dust.rotation.y += dt * 0.02;
    if (this.pointMat) this.pointMat.uniforms['uTime'].value = this.clock;
    if (this.dustMat) this.dustMat.uniforms['uTime'].value = this.clock;
  }

  private render() {
    if (this.renderer && this.scene && this.camera) {
      this.renderer.render(this.scene, this.camera);
    }
  }

  private renderOnce() {
    if (this.globe && !this.clock) {
      this.globe.rotation.y = 2.35;
      this.advance(0.001);
    }
    this.render();
  }

  private handleVisibility() {
    if (document.hidden) { this.stop(); return; }
    if (!this.reduced && this.renderer && !this.running) this.start();
  }

  private handleReducedChange() {
    this.reduced = window.matchMedia('(prefers-reduced-motion: reduce)').matches;
    if (this.reduced) { this.stop(); this.renderOnce(); }
    else if (!document.hidden) this.start();
  }

  private dispose() {
    this.stop();
    this.resizeObs?.disconnect();
    this.resizeObs = undefined;
    if (this.scene) {
      this.scene.traverse(obj => {
        const mesh = obj as THREE.Mesh;
        if (mesh.geometry) mesh.geometry.dispose();
        const mat = mesh.material as THREE.Material | THREE.Material[] | undefined;
        if (Array.isArray(mat)) mat.forEach(m => m.dispose());
        else mat?.dispose();
      });
      this.scene.clear();
      this.scene = undefined;
    }
    this.arcs = [];
    this.ringMeshes = [];
    if (this.renderer) {
      this.renderer.dispose();
      this.renderer.domElement.remove();
      this.renderer = undefined;
    }
  }
}
