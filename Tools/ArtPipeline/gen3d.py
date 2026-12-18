#!/usr/bin/env python3
"""Image -> 3D with TRELLIS (free HF Space, default), Meshy and Tripo (for comparison). Output: Art/Generated/<provider>/<Id>.glb + <Id>.json.

Usage:
  gen3d.py [--provider trellis|meshy|tripo|both|all] [--force] [--dry-run] [--jobs N] [ids...]
  (default: trellis, every id in prompts.tsv; both = meshy + tripo; all = all three)

Inputs come from prep_views.py: Art/Concepts/Views/<Id>/{front,right,back,left}.png (multi-view) or concept.png.
API keys ONLY from the environment: MESHY_API_KEY, TRIPO_API_KEY (a provider without key is skipped).
TRELLIS needs no key but the python package gradio_client (see README).

Files per provider/asset (Art/Generated/<provider>/):
  <Id>.request.json  request body as sent (images replaced by file names, no keys)
  <Id>.task.json     task id + endpoint while running (a re-run resumes polling this task, no second charge)
  <Id>.json          raw final task JSON from the provider
  <Id>.glb           downloaded model (skipped next time unless --force)

API docs (read 2026-12-17):
  Meshy  https://docs.meshy.ai/en/api/v2/multi-image-to-3d , /en/api/v2/image-to-3d , /en/api/v2/tasks
  Tripo  https://developers.tripo3d.ai/en/docs/generation-multiview-to-model/standard.md ,
         .../generation-image-to-model/standard.md , .../files.md , .../task-query.md , .../rate-limits.md
"""
import argparse
import base64
import json
import os
import random
import sys
import threading
import time
from concurrent.futures import ThreadPoolExecutor, as_completed

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from asset_specs import ROOT, all_ids, spec  # noqa: E402

try:
    import requests
except ImportError:  # dry-run works without it
    requests = None

VIEWS_DIR = os.path.join(ROOT, "Art", "Concepts", "Views")
OUT_DIR = os.path.join(ROOT, "Art", "Generated")
TASK_TIMEOUT = 45 * 60          # seconds per task before giving up (the task id stays saved for a re-run)
HTTP_TIMEOUT = 120
_print_lock = threading.Lock()


def log(*a):
    with _print_lock:
        print(*a, flush=True)


# ---------------------------------------------------------------------------------------------------- HTTP helpers

class ApiError(Exception):
    def __init__(self, msg, status=None, body=None):
        super().__init__(msg)
        self.status = status
        self.body = body


def _retry_after(resp, attempt):
    ra = resp.headers.get("Retry-After") if resp is not None else None
    try:
        return max(1.0, float(ra))
    except (TypeError, ValueError):
        return min(60.0, 2.0 * (2 ** attempt)) + random.uniform(0, 1)


def http(method, url, *, key=None, idempotent=True, tries=6, **kw):
    """Request with retries on 429/5xx (and on network errors for idempotent calls). Never logs headers."""
    headers = kw.pop("headers", {})
    if key:
        headers["Authorization"] = f"Bearer {key}"
    for attempt in range(tries):
        try:
            resp = requests.request(method, url, headers=headers, timeout=HTTP_TIMEOUT, **kw)
        except (requests.ConnectionError, requests.Timeout) as e:
            # a create call that may have reached the server is not repeated (it would be charged twice)
            if not idempotent and not isinstance(e, requests.exceptions.ConnectTimeout):
                raise ApiError(f"{method} {url}: network error after sending ({type(e).__name__}); "
                               "check the provider dashboard before re-running") from None
            wait = min(60.0, 2.0 * (2 ** attempt))
            log(f"    network error ({type(e).__name__}), retry in {wait:.0f}s")
            time.sleep(wait)
            continue
        if resp.status_code == 429 or resp.status_code >= 500:
            wait = _retry_after(resp, attempt)
            log(f"    HTTP {resp.status_code} on {method} {url.split('?')[0]}, retry in {wait:.0f}s")
            time.sleep(wait)
            continue
        if resp.status_code >= 400:
            raise ApiError(f"{method} {url}: HTTP {resp.status_code}: {resp.text[:500]}", resp.status_code, resp.text)
        return resp
    raise ApiError(f"{method} {url}: gave up after {tries} tries")


def download(url, path):
    tmp = path + ".part"
    for attempt in range(5):
        try:
            with requests.get(url, stream=True, timeout=HTTP_TIMEOUT) as r:  # signed URL, no auth header
                r.raise_for_status()
                with open(tmp, "wb") as f:
                    for chunk in r.iter_content(1 << 20):
                        f.write(chunk)
            os.replace(tmp, path)
            return
        except Exception as e:  # noqa: BLE001
            log(f"    download failed ({e}), retry")
            time.sleep(3 * (attempt + 1))
    raise ApiError(f"download failed: {url.split('?')[0]}")


def write_json(path, obj):
    with open(path, "w", encoding="utf-8") as f:
        json.dump(obj, f, indent=2, ensure_ascii=False)


def data_uri(path):
    with open(path, "rb") as f:
        return "data:image/png;base64," + base64.b64encode(f.read()).decode("ascii")


def model_ext(path):
    with open(path, "rb") as f:
        head = f.read(20)
    if head.startswith(b"glTF"):
        return ".glb"
    if head.startswith(b"Kaydara FBX") or head.startswith(b"; FBX"):
        return ".fbx"
    if head.startswith(b"PK"):
        return ".zip"
    return ".bin"


# ---------------------------------------------------------------------------------------------------- inputs

def views_for(asset_id):
    """('multi', {view: path}) or ('single', {'concept': path}) or (None, {})."""
    d = os.path.join(VIEWS_DIR, asset_id)
    concept = os.path.join(d, "concept.png")
    views = {v: os.path.join(d, f"{v}.png") for v in ("front", "right", "back", "left")}
    views = {k: p for k, p in views.items() if os.path.exists(p)}
    if spec(asset_id)["views"] == "multi" and "front" in views and len(views) >= 2:
        return "multi", views
    if os.path.exists(concept):
        return "single", {"concept": concept}
    if "front" in views:
        return "single", {"concept": views["front"]}
    return None, {}


# ---------------------------------------------------------------------------------------------------- Meshy

class Meshy:
    name = "meshy"
    env = "MESHY_API_KEY"
    base = "https://api.meshy.ai/openapi/v2"
    order = ["front", "right", "back", "left"]   # docs: front first, then up to three more views

    def __init__(self, key):
        self.key = key

    def common(self, asset_id):
        return {
            "ai_model": "latest",
            "should_texture": True,
            "texture_model": "meshy-7",      # required when should_texture; meshy-7 keeps the painted colours
            "enable_pbr": False,             # stylised hand-painted look: base colour only
            "texture_resolution": "2k",
            "remove_lighting": True,         # flat albedo for the game's own lighting
            "should_remesh": True,
            "topology": "triangle",
            "target_polycount": int(spec(asset_id)["budget"]),
            "target_formats": ["glb"],
            "origin_at": "bottom",
            "moderation": False,
        }

    def build(self, asset_id, mode, files, placeholder=False):
        """(url, body, body_for_log)"""
        body = self.common(asset_id)
        if mode == "multi":
            ordered = [files[v] for v in self.order if v in files]
            url = f"{self.base}/multi-image-to-3d"
            body["image_urls"] = [f"<{os.path.basename(p)} as data URI>" if placeholder else data_uri(p)
                                  for p in ordered]
            shown = dict(body, image_urls=[os.path.relpath(p, ROOT) for p in ordered])
        else:
            p = files["concept"]
            url = f"{self.base}/image-to-3d"
            body["image_url"] = f"<{os.path.basename(p)} as data URI>" if placeholder else data_uri(p)
            shown = dict(body, image_url=os.path.relpath(p, ROOT))
        return url, body, shown

    def create(self, asset_id, mode, files):
        url, body, shown = self.build(asset_id, mode, files)
        r = http("POST", url, key=self.key, json=body, idempotent=False)
        j = r.json()
        task_id = j.get("id") or j.get("result")
        if not task_id:
            raise ApiError(f"no task id in response: {str(j)[:300]}")
        return task_id, url, shown

    def poll(self, task_id):
        """(state, raw) with state in running/success/failed."""
        r = http("GET", f"{self.base}/tasks/{task_id}", key=self.key)
        j = r.json()
        st = j.get("status")
        if st == "SUCCEEDED":
            return "success", j, j.get("progress")
        if st in ("FAILED", "CANCELED", "EXPIRED"):
            return "failed", j, j.get("progress")
        return "running", j, j.get("progress")

    @staticmethod
    def model_url(raw):
        out = raw.get("output") or {}
        urls = out.get("model_urls") or raw.get("model_urls") or {}
        return urls.get("glb")

    poll_interval = 6.0


# ---------------------------------------------------------------------------------------------------- Tripo

class Tripo:
    name = "tripo"
    env = "TRIPO_API_KEY"
    base = "https://openapi.tripo3d.ai/v3"
    model = "v3.1-20260211"                       # H series, recommended in the docs
    order = ["front", "left", "back", "right"]    # server canonical order; we send view-keyed objects anyway

    def __init__(self, key):
        self.key = key
        self._tokens = {}

    def common(self, asset_id):
        return {
            "model": self.model,
            "texture": True,
            "pbr": False,                       # base colour only (hand-painted look)
            "texture_quality": "standard",
            "texture_alignment": "original_image",
            "smart_low_poly": True,             # game-ready low poly (500 - 20000 triangles)
            "quad": False,                      # quad=true would force FBX output
            "face_limit": int(spec(asset_id)["budget"]),
            "geometry_quality": "standard",
            "auto_size": False,
            # export_orientation left unset on purpose (the docs advise this when post-processing)
        }

    def upload(self, path):
        if path in self._tokens:
            return self._tokens[path]
        with open(path, "rb") as f:
            r = http("POST", f"{self.base}/files", key=self.key,
                     files={"file": (os.path.basename(path), f, "image/png")})
        j = r.json()
        tok = (j.get("data") or {}).get("file_token")
        if not tok:
            raise ApiError(f"upload of {os.path.basename(path)}: no file_token: {str(j)[:300]}")
        self._tokens[path] = tok
        return tok

    def build(self, asset_id, mode, files, placeholder=False):
        body = self.common(asset_id)
        tok = (lambda p: f"<file_token of {os.path.basename(p)}>") if placeholder else self.upload
        if mode == "multi":
            url = f"{self.base}/generation/multiview-to-model"
            body["inputs"] = [{v: tok(files[v])} for v in self.order if v in files]
            shown = dict(body, inputs=[{v: os.path.relpath(files[v], ROOT)} for v in self.order if v in files])
        else:
            url = f"{self.base}/generation/image-to-model"
            body["input"] = tok(files["concept"])
            shown = dict(body, input=os.path.relpath(files["concept"], ROOT))
        return url, body, shown

    def create(self, asset_id, mode, files):
        url, body, shown = self.build(asset_id, mode, files)
        r = http("POST", url, key=self.key, json=body, idempotent=False)
        j = r.json()
        if j.get("code") not in (0, None):
            raise ApiError(f"create failed: {str(j)[:400]}")
        task_id = (j.get("data") or {}).get("task_id")
        if not task_id:
            raise ApiError(f"no task_id in response: {str(j)[:300]}")
        return task_id, url, shown

    def poll(self, task_id):
        r = http("GET", f"{self.base}/tasks/{task_id}", key=self.key)
        j = r.json()
        d = j.get("data") or {}
        st = d.get("status")
        if st == "success":
            return "success", j, d.get("progress")
        if st in ("failed", "cancelled", "banned", "expired"):
            return "failed", j, d.get("progress")
        return "running", j, d.get("progress")   # queued / running / unknown

    @staticmethod
    def model_url(raw):
        out = (raw.get("data") or {}).get("output") or {}
        for k in ("model_url", "pbr_model", "model", "base_model"):
            v = out.get(k)
            if isinstance(v, dict):
                v = v.get("url")
            if v:
                return v
        return None

    poll_interval = 4.0


# ---------------------------------------------------------------------------------------------------- TRELLIS

class Trellis:
    """Free, keyless: Hugging Face Space trellis-community/TRELLIS through gradio_client (single image only).
    Space API (see the Space's "Use via API" page): /start_session, /preprocess_image(image),
    /generate_and_extract_glb(image, multiimages, seed, ss_guidance_strength, ss_sampling_steps,
    slat_guidance_strength, slat_sampling_steps, multiimage_algo, mesh_simplify, texture_size) -> (video, glb, glb_dl).
    ~35 s per asset; shared free GPU quota, so it runs one asset at a time."""
    name = "trellis"
    env = None
    space = "trellis-community/TRELLIS"
    params = dict(seed=0, ss_guidance_strength=7.5, ss_sampling_steps=12, slat_guidance_strength=3.0,
                  slat_sampling_steps=12, multiimage_algo="stochastic", mesh_simplify=0.95, texture_size=1024)

    @staticmethod
    def image(asset_id, files):
        """The isometric concept (TRELLIS works best on one 3/4 view), else the front view."""
        c = os.path.join(VIEWS_DIR, asset_id, "concept.png")
        return c if os.path.exists(c) else (files.get("concept") or files.get("front"))

    def build(self, asset_id, mode, files, placeholder=False):
        p = self.image(asset_id, files)
        return f"hf-space {self.space} /generate_and_extract_glb", None, dict(self.params, image=os.path.relpath(p, ROOT))

    def run(self, asset_id, out):
        try:
            from gradio_client import Client, handle_file
        except ImportError:
            raise ApiError("gradio_client missing: python3 -m venv ~/.venvs/hf && ~/.venvs/hf/bin/pip install "
                           "gradio_client, then run gen3d.py with that python") from None
        mode, files = views_for(asset_id)
        img = self.image(asset_id, files)
        url, _, shown = self.build(asset_id, mode, files)
        write_json(os.path.join(out, f"{asset_id}.request.json"), {"endpoint": url, "body": shown})
        last = None
        for attempt in range(3):
            try:
                c = Client(self.space, verbose=False)
                c.predict(api_name="/start_session")
                pre = c.predict(handle_file(img), api_name="/preprocess_image")
                p = self.params
                r = c.predict(handle_file(pre), [], p["seed"], p["ss_guidance_strength"], p["ss_sampling_steps"],
                              p["slat_guidance_strength"], p["slat_sampling_steps"], p["multiimage_algo"],
                              p["mesh_simplify"], p["texture_size"], api_name="/generate_and_extract_glb")
                glb = r[2] if r[2] else r[1]
                tmp = os.path.join(out, f"{asset_id}.download")
                import shutil
                shutil.copy(glb, tmp)
                path = os.path.join(out, asset_id + model_ext(tmp))
                os.replace(tmp, path)
                write_json(os.path.join(out, f"{asset_id}.json"), {"space": self.space, "result": [str(x) for x in r]})
                return path
            except Exception as e:  # noqa: BLE001  (quota / queue errors)
                last = e
                log(f"    [trellis:{asset_id}] attempt {attempt + 1} failed: {str(e)[:200]}")
                time.sleep(20 * (attempt + 1))
        raise ApiError(f"TRELLIS failed: {last}")


PROVIDERS = {"trellis": Trellis, "meshy": Meshy, "tripo": Tripo}


# ---------------------------------------------------------------------------------------------------- one job

def find_existing(out, asset_id):
    for ext in (".glb", ".fbx", ".zip"):
        p = os.path.join(out, asset_id + ext)
        if os.path.exists(p):
            return p
    return None


def run_one(prov, asset_id, force=False):
    out = os.path.join(OUT_DIR, prov.name)
    os.makedirs(out, exist_ok=True)
    tag = f"[{prov.name}:{asset_id}]"
    existing = find_existing(out, asset_id)
    if existing and not force:
        log(f"{tag} skip, {os.path.relpath(existing, ROOT)} exists (--force to redo)")
        return "skipped"
    mode, files = views_for(asset_id)
    if not mode:
        log(f"{tag} no input images in {os.path.relpath(os.path.join(VIEWS_DIR, asset_id), ROOT)} (run prep_views.py)")
        return "failed"

    if prov.name == "trellis":
        path = prov.run(asset_id, out)
        log(f"{tag} done -> {os.path.relpath(path, ROOT)}")
        return "done"

    task_file = os.path.join(out, f"{asset_id}.task.json")
    task = None
    if os.path.exists(task_file) and not force:
        with open(task_file, encoding="utf-8") as f:
            task = json.load(f)
        log(f"{tag} resuming task {task['task_id']}")
    if task is None:
        try:
            task_id, url, shown = prov.create(asset_id, mode, files)
        except ApiError as e:
            if mode == "multi" and e.status is not None and 400 <= e.status < 500 and e.status not in (401, 402, 403):
                log(f"{tag} multi-view rejected ({e}); falling back to single image")
                mode, files = "single", {"concept": os.path.join(VIEWS_DIR, asset_id, "concept.png")}
                if not os.path.exists(files["concept"]):
                    raise
                task_id, url, shown = prov.create(asset_id, mode, files)
            else:
                raise
        write_json(os.path.join(out, f"{asset_id}.request.json"), {"endpoint": url, "body": shown})
        task = {"task_id": task_id, "endpoint": url, "mode": mode, "created": time.time()}
        write_json(task_file, task)
        log(f"{tag} created {mode} task {task_id}")

    t0, last = time.time(), -1
    interval = prov.poll_interval
    while True:
        state, raw, progress = prov.poll(task["task_id"])
        if progress is not None and progress != last:
            log(f"{tag} {state} {progress}%")
            last = progress
        if state != "running":
            break
        if time.time() - t0 > TASK_TIMEOUT:
            log(f"{tag} still running after {TASK_TIMEOUT // 60} min; re-run later to resume")
            return "failed"
        time.sleep(interval)
        interval = min(interval * 1.15, 20.0)

    write_json(os.path.join(out, f"{asset_id}.json"), raw)
    if state != "success":
        os.remove(task_file)  # next run creates a new task
        log(f"{tag} FAILED: {json.dumps(raw)[:400]}")
        return "failed"
    url = prov.model_url(raw)
    if not url:
        log(f"{tag} success but no model URL in the task JSON (see {asset_id}.json)")
        return "failed"
    tmp = os.path.join(out, f"{asset_id}.download")
    download(url, tmp)
    path = os.path.join(out, asset_id + model_ext(tmp))
    for old in (find_existing(out, asset_id),):
        if old and old != path:
            os.remove(old)
    os.replace(tmp, path)
    os.remove(task_file)
    log(f"{tag} done -> {os.path.relpath(path, ROOT)}")
    return "done"


def dry_run(prov_cls, asset_id, has_key):
    mode, files = views_for(asset_id)
    prov = prov_cls() if prov_cls is Trellis else prov_cls(None)
    if not mode:
        log(f"[{prov.name}:{asset_id}] no input images (run prep_views.py)")
        return
    url, body, shown = prov.build(asset_id, mode, files, placeholder=True)
    if prov.name == "trellis":
        log(f"[trellis:{asset_id}] DRY RUN (no key needed)\n  {url}\n  " + json.dumps(shown))
        return
    lines = [f"[{prov.name}:{asset_id}] DRY RUN ({'key set' if has_key else 'no ' + prov.env + ' -> would be skipped'})"]
    if prov.name == "tripo":
        for p in files.values():
            lines.append(f"  POST {prov.base}/files  multipart file=@{os.path.relpath(p, ROOT)}  -> data.file_token")
    lines.append(f"  POST {url}")
    lines.append("  Authorization: Bearer ***")
    lines.append("  " + json.dumps(shown, indent=2).replace("\n", "\n  "))
    poll = f"{prov.base}/tasks/<id>"
    lines.append(f"  then poll GET {poll} until done, download GLB -> Art/Generated/{prov.name}/{asset_id}.glb")
    log("\n".join(lines))


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("ids", nargs="*", help="asset ids (default: all in prompts.tsv)")
    ap.add_argument("--provider", choices=["trellis", "meshy", "tripo", "both", "all"], default="trellis",
                    help="trellis (default, free, no key) | meshy | tripo | both (meshy+tripo) | all")
    ap.add_argument("--force", action="store_true", help="regenerate even if the model exists (costs credits)")
    ap.add_argument("--dry-run", action="store_true", help="print the requests, send nothing")
    ap.add_argument("--jobs", type=int, default=4, help="parallel tasks (default 4)")
    a = ap.parse_args()

    known = all_ids()
    ids = a.ids or known
    unknown = [i for i in ids if i not in known]
    if unknown:
        sys.exit(f"unknown ids: {', '.join(unknown)} (known: {', '.join(known)})")
    names = {"both": ["meshy", "tripo"], "all": ["trellis", "meshy", "tripo"]}.get(a.provider, [a.provider])

    if a.dry_run:
        for n in names:
            for i in ids:
                dry_run(PROVIDERS[n], i, bool(PROVIDERS[n].env and os.environ.get(PROVIDERS[n].env)))
        return

    if requests is None and set(names) - {"trellis"}:
        sys.exit("python package 'requests' missing: pip3 install requests")
    jobs, trellis_jobs = [], []
    for n in names:
        cls = PROVIDERS[n]
        if cls is Trellis:
            trellis_jobs = [(Trellis(), i) for i in ids]
            continue
        key = os.environ.get(cls.env, "").strip()
        if not key:
            log(f"[{n}] {cls.env} is not set -> skipping {n} (see README: export {cls.env}=... in ~/.zshrc)")
            continue
        prov = cls(key)
        jobs += [(prov, i) for i in ids]
    if not jobs and not trellis_jobs:
        sys.exit(1)

    results = {}

    def trellis_serial():   # the free Space has one shared GPU quota: one asset at a time
        for p, i in trellis_jobs:
            try:
                results[("trellis", i)] = run_one(p, i, a.force)
            except Exception as e:  # noqa: BLE001
                log(f"[trellis:{i}] ERROR {e}")
                results[("trellis", i)] = "failed"

    with ThreadPoolExecutor(max_workers=max(1, a.jobs) + 1) as ex:
        tf = ex.submit(trellis_serial) if trellis_jobs else None
        futs = {ex.submit(run_one, p, i, a.force): (p.name, i) for p, i in jobs}
        for f in as_completed(futs):
            n, i = futs[f]
            try:
                results[(n, i)] = f.result()
            except Exception as e:  # noqa: BLE001
                log(f"[{n}:{i}] ERROR {e}")
                results[(n, i)] = "failed"
        if tf:
            tf.result()
    failed = [f"{n}:{i}" for (n, i), r in results.items() if r == "failed"]
    log(f"\n{sum(r == 'done' for r in results.values())} done, "
        f"{sum(r == 'skipped' for r in results.values())} skipped, {len(failed)} failed"
        + (f": {', '.join(sorted(failed))}" if failed else ""))
    sys.exit(1 if failed else 0)


if __name__ == "__main__":
    main()
