// SPDX-License-Identifier: GPL-3.0-or-later
// The page: takes an export, has worker.js build the robot, and offers the zip. It finds elements by id only.
const $ = (id) => document.getElementById(id);
let zipFile = null;
let configText = "";
let building = false;
let urls = []; // object URLs of the last result, freed before the next one

// ---- the worker ----
let worker = null;
let nextId = 1;
const waiting = new Map();

function startWorker() {
  worker = new Worker(new URL("worker.js", import.meta.url), { type: "module" });
  worker.onmessage = ({ data: msg }) => {
    const w = waiting.get(msg.id);
    if (!w) return;
    if (msg.type === "stage") return w.stage(msg.text);
    waiting.delete(msg.id);
    if (msg.type === "done") return w.resolve(msg.result);
    if (msg.fatal) stopWorker(msg.message); // Python can't be trusted any more; the next build starts a new one
    w.reject(new Error(msg.message));
  };
  worker.onerror = (e) => stopWorker(`The page stopped working (${e.message || "no details"}). Reload it and try again.`);
}

function stopWorker(why) {
  worker.terminate();
  worker = null;
  for (const w of waiting.values()) w.reject(new Error(why));
  waiting.clear();
}

function ask(message, stage = () => {}, transfer = []) {
  if (!worker) startWorker();
  const id = nextId++;
  return new Promise((resolve, reject) => {
    waiting.set(id, { resolve, reject, stage });
    worker.postMessage({ id, ...message }, transfer);
  });
}

// ---- choosing files ----
function setZip(file) {
  if (!file || building) return;
  zipFile = file;
  $("drop-text").textContent = `${file.name} (${(file.size / 1e6).toFixed(1)} MB)`;
  $("build").disabled = false;
}

function showError(e) {
  $("error-text").textContent = e.message;
  $("error").hidden = false;
  $("error").scrollIntoView({ block: "nearest" });
}

$("zip-file").addEventListener("change", (e) => setZip(e.target.files[0]));
const drop = $("drop");
for (const type of ["dragenter", "dragover"]) drop.addEventListener(type, () => drop.classList.add("over"));
for (const type of ["dragleave", "drop"]) drop.addEventListener(type, () => drop.classList.remove("over"));
// A file dropped beside the box would otherwise make the browser leave the page.
document.addEventListener("dragover", (e) => e.preventDefault());
document.addEventListener("drop", (e) => {
  e.preventDefault();
  setZip(e.dataTransfer.files[0]);
});

$("sample").addEventListener("click", async () => {
  try {
    const r = await fetch("sample.zip");
    if (!r.ok) throw new Error(`The sample robot could not be downloaded (HTTP ${r.status}).`);
    setZip(new File([await r.blob()], "sample.zip"));
  } catch (e) {
    showError(e);
  }
});

$("config-file").addEventListener("change", async (e) => {
  const file = e.target.files[0];
  configText = file ? await file.text() : "";
  $("config-clear").hidden = !file;
});
$("config-clear").addEventListener("click", () => {
  $("config-file").value = "";
  configText = "";
  $("config-clear").hidden = true;
});

// ---- building ----
$("build").addEventListener("click", async () => {
  building = true;
  $("build").disabled = true;
  $("error").hidden = true;
  $("result").hidden = true;
  $("progress").hidden = false;
  const started = performance.now();
  const seconds = () => Math.round((performance.now() - started) / 1000);
  const clock = setInterval(() => ($("elapsed").textContent = `${seconds()} s so far. A big robot can take a few minutes.`), 1000);
  $("elapsed").textContent = "";
  $("stage").textContent = "Reading the export";
  try {
    const zip = await zipFile.arrayBuffer().catch(() => {
      throw new Error("The browser couldn't read that file. If it changed or moved since you chose it, choose it again.");
    });
    const request = { cmd: "build", zipName: zipFile.name, zip, configText, robotName: $("robot-name").value };
    showResult(await ask(request, (text) => ($("stage").textContent = text), [zip]), seconds());
  } catch (e) {
    showError(e);
  } finally {
    clearInterval(clock);
    building = false;
    $("progress").hidden = true;
    $("build").disabled = false;
  }
});

function fileUrl(data, type) {
  const url = URL.createObjectURL(new Blob([data], { type }));
  urls.push(url);
  return url;
}

function list(id, lines) {
  $(id).replaceChildren(...lines.map((text) => Object.assign(document.createElement("li"), { textContent: text })));
}

function showResult(result, seconds) {
  urls.forEach((u) => URL.revokeObjectURL(u));
  urls = [];
  $("result-title").textContent = `${result.name} is ready (built in ${seconds} s)`;
  $("download").href = fileUrl(result.zip, "application/zip");
  $("download").download = result.zip_name;
  $("size").textContent = `${(result.zip.length / 1e6).toFixed(1)} MB, ${result.triangles.toLocaleString()} triangles`;
  list("summary", result.summary);
  list("warnings", result.warnings);
  $("warnings-box").hidden = !result.warnings.length;
  $("warnings-title").textContent = `Notes about the CAD (${result.warnings.length})`;
  $("folder").textContent = result.name;
  $("previews").replaceChildren(...result.previews.map((p) => {
    const figure = document.createElement("figure");
    const img = Object.assign(document.createElement("img"), { src: fileUrl(p.data, "image/png"), alt: p.caption });
    figure.append(img, Object.assign(document.createElement("figcaption"), { textContent: p.caption }));
    return figure;
  }));
  $("result").hidden = false;
  $("result-title").focus();
}

// ---- start ----
fetch("site-info.json").then((r) => r.json()).then((info) => {
  $("version").textContent = `cad2mosim ${info.cad2mosim} (${info.commit}), with cad2ascope ${info.cad2ascope}.`;
}).catch(() => {});
// Load Python now, so it's ready by the time the files are chosen. If this fails, building says why.
ask({ cmd: "load" }).catch(() => {});
