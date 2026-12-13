"use strict";

const reduceMotion = matchMedia("(prefers-reduced-motion: reduce)").matches;
document.documentElement.classList.add("js");

/* ---------- 3D starfield: stars travel toward the viewer; a short warp on load, then a slow drift ---------- */
const sky = document.getElementById("sky");
const ctx = sky.getContext("2d");
const STAR_COLORS = ["#F4F6FF", "#F4F6FF", "#F4F6FF", "#9DBBFF", "#F6CF72"];
let stars = [], w = 0, h = 0, dpr = 1;
let pointer = { x: 0, y: 0 }, view = { x: 0, y: 0 };
let heroVisible = true, tabVisible = !document.hidden;

function resize() {
  dpr = Math.min(window.devicePixelRatio || 1, 2);
  w = sky.clientWidth; h = sky.clientHeight;
  sky.width = Math.round(w * dpr); sky.height = Math.round(h * dpr);
  ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
  const count = Math.round(Math.min(900, (w * h) / 1600));
  stars = Array.from({ length: count }, () => spawn(Math.random()));
}

function spawn(z) {
  return { x: (Math.random() * 2 - 1) * 1.4, y: (Math.random() * 2 - 1) * 1.1, z, c: STAR_COLORS[(Math.random() * STAR_COLORS.length) | 0], px: null, py: null };
}

function drawSky(speed, dt) {
  ctx.clearRect(0, 0, w, h);
  const f = Math.max(w, h) * 0.55;
  const cx = w * 0.5 + view.x * 40, cy = h * 0.42 + view.y * 30;
  const streak = speed > 0.25;
  for (const s of stars) {
    s.z -= speed * dt;
    if (s.z <= 0.02) { Object.assign(s, spawn(1)); continue; }
    const sx = cx + (s.x / s.z) * f, sy = cy + (s.y / s.z) * f;
    if (sx < -20 || sx > w + 20 || sy < -20 || sy > h + 20) { Object.assign(s, spawn(1)); continue; }
    const depth = 1 - s.z;
    const r = Math.max(0.35, depth * 2.1);
    ctx.globalAlpha = Math.min(1, 0.15 + depth * 1.1);
    if (streak && s.px !== null) {
      ctx.strokeStyle = s.c; ctx.lineWidth = r; ctx.lineCap = "round";
      ctx.beginPath(); ctx.moveTo(s.px, s.py); ctx.lineTo(sx, sy); ctx.stroke();
    } else {
      ctx.fillStyle = s.c; ctx.beginPath(); ctx.arc(sx, sy, r, 0, Math.PI * 2); ctx.fill();
    }
    s.px = sx; s.py = sy;
  }
  ctx.globalAlpha = 1;
}

/* ---------- the stage: tilts toward the pointer, floats gently when idle ---------- */
const stage = document.getElementById("stage");
const halo = document.getElementById("halo");
let tilt = { x: 6, y: 14 }, hasPointer = false;

addEventListener("pointermove", (e) => {
  if (e.pointerType === "touch") return;
  hasPointer = true;
  pointer.x = e.clientX / innerWidth - 0.5;
  pointer.y = e.clientY / innerHeight - 0.5;
}, { passive: true });

function updateStage(t) {
  const tx = hasPointer ? 6 - pointer.y * 16 : 6 + Math.sin(t / 2600) * 3;
  const base = innerWidth < 960 ? 5 : 14; // narrow screens: less turn, so the model stays inside the viewport
  const ty = hasPointer ? base + pointer.x * 26 : base + Math.sin(t / 3400) * (base / 2.5);
  tilt.x += (tx - tilt.x) * 0.06;
  tilt.y += (ty - tilt.y) * 0.06;
  stage.style.setProperty("--rx", tilt.x.toFixed(2) + "deg");
  stage.style.setProperty("--ry", tilt.y.toFixed(2) + "deg");
  // a soft "audio" pulse behind the cover, like the app's reactive glow
  const level = 0.5 + 0.5 * Math.sin(t / 380) * Math.sin(t / 910 + 1);
  halo.style.setProperty("--glow", (0.92 + level * 0.16).toFixed(3));
}

/* ---------- main loop ---------- */
const start = performance.now();
let last = start;
function frame(now) {
  const dt = Math.min(0.05, (now - last) / 1000);
  last = now;
  const elapsed = (now - start) / 1000;
  // warp: fast at first, easing down to a drift over ~1.8 s
  const speed = 0.05 + 1.9 * Math.pow(Math.max(0, 1 - elapsed / 1.8), 3);
  view.x += (pointer.x - view.x) * 0.04;
  view.y += (pointer.y - view.y) * 0.04;
  if (heroVisible) { drawSky(speed, dt); updateStage(now); }
  if (heroVisible && tabVisible) requestAnimationFrame(frame); else running = false;
}
let running = false;
function run() { if (!running && !reduceMotion && heroVisible && tabVisible) { running = true; last = performance.now(); requestAnimationFrame(frame); } }

new IntersectionObserver(([e]) => { heroVisible = e.isIntersecting; run(); }).observe(document.querySelector(".hero"));
document.addEventListener("visibilitychange", () => { tabVisible = !document.hidden; run(); });
addEventListener("resize", () => { resize(); if (reduceMotion) drawSky(0, 0); });

resize();
if (reduceMotion) drawSky(0, 0); else run();

/* ---------- load sequence ---------- */
requestAnimationFrame(() => document.documentElement.classList.add("ready"));
stage.addEventListener("animationend", () => document.documentElement.classList.add("landed"), { once: true });

/* ---------- lyrics: the current line glides to the middle, as in the app's presentation mode ---------- */
const list = document.getElementById("lines");
const lines = [...list.children];
const progress = document.getElementById("progress");
let current = 0;
function showLine(i) {
  lines.forEach((li, k) => li.classList.toggle("on", k === i));
  const li = lines[i];
  list.style.transform = `translateY(${-(li.offsetTop + li.offsetHeight / 2)}px)`;
  progress.style.width = `${30 + (i / (lines.length - 1)) * 55}%`;
}
showLine(0);
addEventListener("resize", () => showLine(current));
if (!reduceMotion) setInterval(() => { if (tabVisible) showLine(current = (current + 1) % lines.length); }, 2800);

/* ---------- release details from GitHub (the button works without them) ---------- */
(async () => {
  try {
    const res = await fetch("https://api.github.com/repos/amirsakrGH/Samaia/releases/latest", { headers: { Accept: "application/vnd.github+json" } });
    if (!res.ok) return;
    const rel = await res.json();
    const asset = (rel.assets || []).find((a) => a.name === "Samaia-Setup-x64.exe");
    if (!asset) return;
    document.querySelectorAll("[data-download]").forEach((a) => { a.href = asset.browser_download_url; });
    const zip = (rel.assets || []).find((a) => a.name === "Samaia-win-x64.zip");
    if (zip) document.querySelectorAll("[data-portable]").forEach((a) => { a.href = zip.browser_download_url; });
    const mb = (asset.size / 1048576).toLocaleString("ar-EG-u-nu-latn", { maximumFractionDigits: 0 });
    const date = new Date(rel.published_at).toLocaleDateString("ar-EG-u-nu-latn", { year: "numeric", month: "long", day: "numeric" });
    const items = [`الإصدار ${rel.tag_name.replace(/^v/, "")}`, `${mb} ميجابايت`, date, "ويندوز 10 و11، 64 بت"];
    document.getElementById("release").replaceChildren(...items.map((t) => Object.assign(document.createElement("li"), { textContent: t })));
  } catch { /* offline or rate-limited: keep the static details */ }
})();
