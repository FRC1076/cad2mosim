// SPDX-License-Identifier: GPL-3.0-or-later
// Starts Python (Pyodide) with cad2ascope and cad2mosim in it. The page's worker (worker.js) and the test in Node
// (tests/pyodide_runner.mjs) both use this, so the test checks what the page runs.
//
// loadPyodide, indexURL: from Pyodide.  info: site-info.json.  read(path): a site file's bytes.  stage(text): progress.
export async function startPython({ loadPyodide, indexURL, info, read, stage }) {
  const py = await loadPyodide({ indexURL });
  stage("Loading the math libraries");
  await py.loadPackage(info.pyodide_packages, { messageCallback: () => {} });
  stage("Loading cad2ascope and cad2mosim");
  // Unpacked onto sys.path rather than installed: the wheels ask for Python 3.12, and Pyodide is newer.
  for (const path of Object.values(info.wheels)) {
    py.unpackArchive(await read(path), "wheel", { extractDir: "/lib/wheels" });
  }
  py.runPython("import sys; sys.path.insert(0, '/lib/wheels')");
  py.FS.mkdirTree("/work/in");
  return py;
}

// Builds one robot. Returns the result cad2mosim.web.build describes, plus the zip's bytes and the previews' bytes.
export function buildRobot(py, { zipName, zip, configText, robotName }, stage) {
  const web = py.pyimport("cad2mosim.web");
  const path = "/work/in/" + (zipName.replace(/[^A-Za-z0-9 ._()-]/g, "_") || "export.zip");
  const bytes = (proxy) => {
    const data = proxy.toJs();
    proxy.destroy();
    return data;
  };
  try {
    py.FS.writeFile(path, zip);
    const result = JSON.parse(web.build(path, configText || "", robotName || "", stage));
    if (result.error) return result;
    for (const p of result.previews) p.data = bytes(web.preview(p.file));
    result.zip = bytes(web.download());
    return result;
  } finally {
    if (py.FS.analyzePath(path).exists) py.FS.unlink(path);
    web.destroy();
  }
}
