"""Blender cleanup: generated GLB -> game-ready FBX + albedo PNG + preview.

Run:
  /Applications/Blender.app/Contents/MacOS/Blender -b --python blender_cleanup.py -- <model.glb|.fbx> <Id> <provider> [--yaw N]

Steps: import -> join -> merge by distance -> drop tiny loose parts -> recalc normals -> decimate to the budget
(asset_specs.py) -> align the footprint to the axes -> turn the FRONT to Blender -Y (orient.tsv, else automatic by
comparing renders with the concept / front view) -> uniform scale (footprint / height) -> origin bottom centre ->
one material with the base-colour texture (PNG, max 2048, no alpha) -> FBX like Assets/Resources/Models/*.fbx ->
preview render from the 3/4 camera of Art/Blender/*.blend.

Writes (Art/Generated/<provider>/):
  fbx/<Id>.fbx, fbx/<Id>_Albedo.png, fbx/<Id>.report.json, previews/<Id>.png
"""
import json
import math
import os
import sys
import tempfile

import bmesh
import bpy
import numpy as np
from mathutils import Matrix, Vector

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
from asset_specs import CELL_SIZE, ROOT, spec  # noqa: E402

MAX_TEX = 2048
TINY_PART_SHARE = 0.004      # loose part with < 0.4 % of the faces ...
TINY_PART_SIZE = 0.04        # ... and a bbox diagonal < 4 % of the model's is removed
DEFAULT_YAW = {"meshy": 0, "tripo": -90, "trellis": 0}   # used only when neither table nor auto decide
CMP = 48                      # comparison image size for the automatic front detection


def args():
    a = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    if len(a) < 3:
        sys.exit("usage: blender -b --python blender_cleanup.py -- <model.glb> <Id> <provider> [--yaw N]")
    yaw = None
    if "--yaw" in a:
        i = a.index("--yaw")
        yaw = float(a[i + 1])
        del a[i:i + 2]
    return os.path.abspath(a[0]), a[1], a[2], yaw


def orient_table(provider, asset_id):
    """orient.tsv: provider <tab> id <tab> yaw (quarter turn after axis alignment, degrees) [<tab> noalign]."""
    path = os.path.join(HERE, "orient.tsv")
    if not os.path.exists(path):
        return None, True
    with open(path, encoding="utf-8") as f:
        for line in f:
            p = [x.strip() for x in line.rstrip("\n").split("\t")]
            if len(p) >= 3 and not p[0].startswith("#") and p[0] == provider and p[1] == asset_id:
                return float(p[2]), not (len(p) > 3 and p[3] == "noalign")
    return None, True


# ------------------------------------------------------------------------------------------------ mesh helpers

def import_model(path):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    ext = os.path.splitext(path)[1].lower()
    if ext in (".glb", ".gltf"):
        bpy.ops.import_scene.gltf(filepath=path)
    elif ext == ".fbx":
        bpy.ops.import_scene.fbx(filepath=path)
    elif ext == ".obj":
        bpy.ops.wm.obj_import(filepath=path)
    else:
        sys.exit(f"unsupported model format {ext}")
    meshes = [o for o in bpy.context.scene.objects if o.type == "MESH"]
    if not meshes:
        sys.exit("no mesh in " + path)
    # bake every transform (glTF root nodes, axis conversion) into the meshes, then join
    for o in meshes:
        mw = o.matrix_world.copy()
        o.parent = None
        o.matrix_world = mw
    for o in list(bpy.context.scene.objects):
        if o.type != "MESH":
            bpy.data.objects.remove(o, do_unlink=True)
    bpy.ops.object.select_all(action="DESELECT")
    for o in meshes:
        o.select_set(True)
    bpy.context.view_layer.objects.active = meshes[0]
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
    if len(meshes) > 1:
        bpy.ops.object.join()
    return bpy.context.view_layer.objects.active


def tri_count(ob):
    return sum(len(p.vertices) - 2 for p in ob.data.polygons)


def bbox(ob):
    co = np.empty(len(ob.data.vertices) * 3, np.float32)
    ob.data.vertices.foreach_get("co", co)
    co = co.reshape(-1, 3)
    return co.min(axis=0), co.max(axis=0)


def clean_mesh(ob):
    lo, hi = bbox(ob)
    diag = float(np.linalg.norm(hi - lo))
    bm = bmesh.new()
    bm.from_mesh(ob.data)
    before_v = len(bm.verts)
    bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=diag * 1e-5)
    merged = before_v - len(bm.verts)
    # loose parts (face islands)
    bm.faces.ensure_lookup_table()
    seen, islands = set(), []
    for f in bm.faces:
        if f.index in seen:
            continue
        stack, isl = [f], []
        seen.add(f.index)
        while stack:
            g = stack.pop()
            isl.append(g)
            for e in g.edges:
                for h in e.link_faces:
                    if h.index not in seen:
                        seen.add(h.index)
                        stack.append(h)
        islands.append(isl)
    total = len(bm.faces)
    kill, killed_parts = [], 0
    for isl in islands:
        pts = np.array([v.co[:] for f in isl for v in f.verts])
        d = float(np.linalg.norm(pts.max(axis=0) - pts.min(axis=0)))
        if len(isl) < TINY_PART_SHARE * total and d < TINY_PART_SIZE * diag:
            kill += isl
            killed_parts += 1
    if kill:
        bmesh.ops.delete(bm, geom=kill, context="FACES")
    loose_verts = [v for v in bm.verts if not v.link_faces]
    if loose_verts:
        bmesh.ops.delete(bm, geom=loose_verts, context="VERTS")
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    bm.to_mesh(ob.data)
    bm.free()
    ob.data.update()
    return dict(merged_verts=merged, islands=len(islands), removed_parts=killed_parts, removed_faces=len(kill))


def decimate(ob, budget):
    before = tri_count(ob)
    for _ in range(3):
        cur = tri_count(ob)
        if cur <= budget * 1.02:
            break
        m = ob.modifiers.new("Decimate", "DECIMATE")
        m.decimate_type = "COLLAPSE"
        m.ratio = budget / cur
        m.use_collapse_triangulate = True
        bpy.context.view_layer.objects.active = ob
        bpy.ops.object.modifier_apply(modifier=m.name)
    return before, tri_count(ob)


def rotate_z(ob, deg):
    if abs(deg) < 1e-6:
        return
    ob.data.transform(Matrix.Rotation(math.radians(deg), 4, "Z"))
    ob.data.update()


def footprint_align_angle(ob):
    """Angle (deg, -45..45) that turns the min-area XY bounding rectangle onto the axes."""
    co = np.empty(len(ob.data.vertices) * 3, np.float32)
    ob.data.vertices.foreach_get("co", co)
    xy = co.reshape(-1, 3)[:, :2]
    if len(xy) > 20000:
        xy = xy[np.random.default_rng(0).choice(len(xy), 20000, replace=False)]
    best, best_a = None, 0.0
    for a in np.arange(-45.0, 45.0, 0.5):
        r = math.radians(a)
        c, s = math.cos(r), math.sin(r)
        x = xy[:, 0] * c - xy[:, 1] * s
        y = xy[:, 0] * s + xy[:, 1] * c
        area = (x.max() - x.min()) * (y.max() - y.min())
        if best is None or area < best - 1e-9:
            best, best_a = area, a
    return float(best_a)


def scale_and_origin(ob, sp):
    lo, hi = bbox(ob)
    size = hi - lo
    if sp["fit"] == "height":
        s = sp["h"] / max(size[2], 1e-6)
    elif sp["fit"] == "width":
        s = sp["w"] / max(size[0], size[1], 1e-6)
    else:
        fill = sp.get("fill", 0.97)
        s = min(sp["w"] * CELL_SIZE * fill / max(size[0], 1e-6), sp["d"] * CELL_SIZE * fill / max(size[1], 1e-6))
    centre = Vector(((lo[0] + hi[0]) / 2, (lo[1] + hi[1]) / 2, lo[2]))
    ob.data.transform(Matrix.Diagonal((s, s, s, 1.0)) @ Matrix.Translation(-centre))
    ob.data.update()
    ob.location = (0, 0, 0)
    lo, hi = bbox(ob)
    return s, [round(float(v), 3) for v in (hi - lo)]


# ------------------------------------------------------------------------------------------------ material / texture

def base_colour_image(ob):
    for m in ob.data.materials:
        if not m or not m.use_nodes:
            continue
        for n in m.node_tree.nodes:
            if n.type == "BSDF_PRINCIPLED":
                link = n.inputs["Base Color"].links
                node = link[0].from_node if link else None
                # follow simple chains (e.g. a multiply with vertex colour) back to an image node
                while node is not None and node.type != "TEX_IMAGE":
                    nxt = [l.from_node for i in node.inputs for l in i.links]
                    node = nxt[0] if nxt else None
                if node is not None and node.image:
                    return node.image
        for n in m.node_tree.nodes:
            if n.type == "TEX_IMAGE" and n.image:
                return n.image
    return None


def bake_albedo(ob, asset_id, out_dir):
    """Writes <Id>_Albedo.png (sRGB, no alpha, <= MAX_TEX) and gives the object ONE simple material using it."""
    src = base_colour_image(ob)
    mat = bpy.data.materials.new(f"{asset_id}_Mat")
    mat.use_nodes = True
    nt = mat.node_tree
    bsdf = nt.nodes["Principled BSDF"]
    bsdf.inputs["Metallic"].default_value = 0.0
    bsdf.inputs["Roughness"].default_value = 1.0
    if "Specular IOR Level" in bsdf.inputs:
        bsdf.inputs["Specular IOR Level"].default_value = 0.0
    info = {"texture": None}
    if src is not None and src.size[0] > 0:
        w, h = src.size
        k = min(1.0, MAX_TEX / max(w, h))
        if k < 1.0:
            src.scale(max(1, int(w * k)), max(1, int(h * k)))
            w, h = src.size
        px = np.empty(w * h * 4, np.float32)
        src.pixels.foreach_get(px)
        px = px.reshape(-1, 4)
        px[:, 3] = 1.0  # albedo: opaque (unlit / URP base map without alpha surprises)
        name = f"{asset_id}_Albedo"
        img = bpy.data.images.new(name, w, h, alpha=False)
        img.colorspace_settings.name = "sRGB"
        img.pixels.foreach_set(px.ravel())
        path = os.path.join(out_dir, name + ".png")
        img.filepath_raw = path
        img.file_format = "PNG"
        img.save()
        img.filepath = path
        tex = nt.nodes.new("ShaderNodeTexImage")
        tex.image = img
        nt.links.new(tex.outputs["Color"], bsdf.inputs["Base Color"])
        info = {"texture": os.path.basename(path), "texture_size": [w, h], "source_image": src.name}
    else:
        # no texture: keep the vertex/flat colour of the first material if there is one
        old = ob.data.materials[0] if ob.data.materials else None
        if old and old.use_nodes:
            for n in old.node_tree.nodes:
                if n.type == "BSDF_PRINCIPLED":
                    bsdf.inputs["Base Color"].default_value = n.inputs["Base Color"].default_value
    ob.data.materials.clear()
    ob.data.materials.append(mat)
    return info


# ------------------------------------------------------------------------------------------------ rendering

def look_at(cam, target):
    d = Vector(target) - cam.location
    cam.rotation_euler = d.to_track_quat("-Z", "Y").to_euler()


def setup_world(colour=(0.82, 0.82, 0.84)):
    w = bpy.data.worlds.new("W")
    w.use_nodes = True
    w.node_tree.nodes["Background"].inputs["Color"].default_value = (*colour, 1)
    w.node_tree.nodes["Background"].inputs["Strength"].default_value = 1.0
    bpy.context.scene.world = w


def render_small(ob, direction, path, ortho=True):
    """Flat textured silhouette render (Workbench) from a direction, used for the automatic front detection."""
    sc = bpy.context.scene
    sc.render.engine = "BLENDER_WORKBENCH"
    sc.display.shading.light = "FLAT"
    sc.display.shading.color_type = "TEXTURE"
    sc.render.film_transparent = True
    sc.render.resolution_x = sc.render.resolution_y = 160
    sc.render.image_settings.file_format = "PNG"
    sc.render.image_settings.color_mode = "RGBA"
    sc.view_settings.view_transform = "Standard"
    lo, hi = bbox(ob)
    c = Vector(((lo + hi) / 2).tolist())
    r = float(np.linalg.norm(hi - lo)) / 2
    cam = sc.camera
    if cam is None:
        cam = bpy.data.objects.new("CmpCam", bpy.data.cameras.new("CmpCam"))
        sc.collection.objects.link(cam)
        sc.camera = cam
    cam.data.type = "ORTHO" if ortho else "PERSP"
    cam.data.ortho_scale = 2.2 * r
    cam.location = c + Vector(direction).normalized() * (4 * r + 1)
    cam.data.clip_end = 20 * r + 10
    look_at(cam, c)
    sc.render.filepath = path
    bpy.ops.render.render(write_still=True)


def load_rgba(path):
    img = bpy.data.images.load(path, check_existing=False)
    w, h = img.size
    px = np.empty(w * h * 4, np.float32)
    img.pixels.foreach_get(px)
    bpy.data.images.remove(img)
    return px.reshape(h, w, 4)


def normalise(rgba):
    """Crop to alpha, fit (aspect kept) into CMP x CMP, nearest-neighbour."""
    a = rgba[..., 3] > 0.5
    ys, xs = np.nonzero(a)
    out = np.zeros((CMP, CMP, 4), np.float32)
    if len(xs) == 0:
        return out
    crop = rgba[ys.min():ys.max() + 1, xs.min():xs.max() + 1]
    h, w = crop.shape[:2]
    s = (CMP - 2) / max(h, w)
    nh, nw = max(1, int(round(h * s))), max(1, int(round(w * s)))
    yi = np.minimum((np.arange(nh) / s).astype(int), h - 1)
    xi = np.minimum((np.arange(nw) / s).astype(int), w - 1)
    y0, x0 = (CMP - nh) // 2, (CMP - nw) // 2
    out[y0:y0 + nh, x0:x0 + nw] = crop[yi][:, xi]
    return out


def similarity(a, b):
    ma, mb = a[..., 3] > 0.5, b[..., 3] > 0.5
    iou = (ma & mb).sum() / max(1, (ma | mb).sum())
    # colour layout: mean colour per 6 x 6 block where both are covered
    g = CMP // 6
    diffs = []
    for by in range(6):
        for bx in range(6):
            sa, sb = ma[by * g:(by + 1) * g, bx * g:(bx + 1) * g], mb[by * g:(by + 1) * g, bx * g:(bx + 1) * g]
            if sa.sum() > g and sb.sum() > g:
                ca = a[by * g:(by + 1) * g, bx * g:(bx + 1) * g, :3][sa].mean(axis=0)
                cb = b[by * g:(by + 1) * g, bx * g:(bx + 1) * g, :3][sb].mean(axis=0)
                diffs.append(float(np.abs(ca - cb).mean()))
    cdiff = float(np.mean(diffs)) if diffs else 0.5
    return float(iou) - 1.5 * cdiff, float(iou), cdiff


def auto_front(ob, asset_id):
    """Tries the 4 quarter turns; compares renders with the concept (front-left 3/4 view, ~35 deg from above)
    and the sheet's FRONT view. Returns (best_yaw, scores) or (None, {}) without reference images."""
    views = os.path.join(ROOT, "Art", "Concepts", "Views", asset_id)
    refs = []
    concept = os.path.join(views, "concept.png")
    front = os.path.join(views, "front.png")
    el = math.radians(35)
    if os.path.exists(concept):
        refs.append(("concept", normalise(load_rgba(concept)),
                     (-math.sin(math.radians(45)) * math.cos(el), -math.cos(math.radians(45)) * math.cos(el), math.sin(el))))
    if os.path.exists(front):
        refs.append(("front", normalise(load_rgba(front)), (0, -1, 0.0001)))
    if not refs:
        return None, {}
    tmp = tempfile.mkdtemp(prefix="lp_front_")
    scores = {}
    for yaw in (0, 90, 180, 270):
        rotate_z(ob, yaw)
        total, parts = 0.0, {}
        for name, ref, d in refs:
            p = os.path.join(tmp, f"{name}_{yaw}.png")
            render_small(ob, d, p)
            sc, iou, cd = similarity(normalise(load_rgba(p)), ref)
            total += sc
            parts[name] = dict(score=round(sc, 3), iou=round(iou, 3), colour_diff=round(cd, 3))
        rotate_z(ob, -yaw)
        scores[yaw] = dict(total=round(total, 3), **parts)
    best = max(scores, key=lambda k: scores[k]["total"])
    return best, scores


def render_preview(ob, path):
    """EEVEE render like Art/Previews (camera dir and sun lights copied from Art/Blender/FeedStore.blend)."""
    sc = bpy.context.scene
    for o in list(sc.objects):
        if o.type in ("CAMERA", "LIGHT"):
            bpy.data.objects.remove(o, do_unlink=True)
    sc.render.engine = "BLENDER_EEVEE_NEXT"
    if hasattr(sc, "eevee"):
        sc.eevee.taa_render_samples = 32
    sc.render.resolution_x, sc.render.resolution_y = 900, 700
    sc.render.film_transparent = False
    sc.view_settings.view_transform = "Standard"
    sc.render.image_settings.color_mode = "RGB"
    setup_world()
    for name, energy, rot in (("Key", 3.2, (0.873, 0.175, -0.611)), ("Fill", 0.8, (1.047, 0.0, 2.618))):
        ld = bpy.data.lights.new(name, "SUN")
        ld.energy = energy
        lo_ = bpy.data.objects.new(name, ld)
        lo_.rotation_euler = rot
        sc.collection.objects.link(lo_)
    lo, hi = bbox(ob)
    c = Vector(((lo + hi) / 2).tolist())
    r = float(np.linalg.norm(hi - lo)) / 2
    cd = bpy.data.cameras.new("Cam")
    cd.lens = 50
    cam = bpy.data.objects.new("Cam", cd)
    sc.collection.objects.link(cam)
    sc.camera = cam
    # FeedStore.blend: camera at (2.6, -4.6, 4.4), 50 mm -> same direction; distance so the model fills the frame
    cam.location = c + Vector((2.6, -4.6, 4.4)).normalized() * (3.0 * r)
    cd.clip_end = 50 * r + 10
    look_at(cam, c)
    sc.render.filepath = path
    bpy.ops.render.render(write_still=True)


# ------------------------------------------------------------------------------------------------ main

def main():
    src, asset_id, provider, yaw_arg = args()
    sp = spec(asset_id)
    out = os.path.join(ROOT, "Art", "Generated", provider)
    fbx_dir, prev_dir = os.path.join(out, "fbx"), os.path.join(out, "previews")
    os.makedirs(fbx_dir, exist_ok=True)
    os.makedirs(prev_dir, exist_ok=True)
    rep = {"id": asset_id, "provider": provider, "source": os.path.relpath(src, ROOT), "spec": sp}

    ob = import_model(src)
    ob.name = ob.data.name = asset_id
    rep["tris_in"] = tri_count(ob)
    rep["clean"] = clean_mesh(ob)
    rep["tris_before_decimate"], rep["tris_out"] = decimate(ob, sp["budget"])

    table_yaw, align = orient_table(provider, asset_id)
    rep["align_deg"] = footprint_align_angle(ob) if align else 0.0
    rotate_z(ob, rep["align_deg"])
    # texture first so the automatic front detection can compare colours
    rep.update(bake_albedo(ob, asset_id, fbx_dir))
    if yaw_arg is not None:
        yaw, how = yaw_arg, "argument"
    elif table_yaw is not None:
        yaw, how = table_yaw, "orient.tsv"
    else:
        best, scores = auto_front(ob, asset_id)
        rep["front_scores"] = scores
        yaw, how = (best, "auto") if best is not None else (DEFAULT_YAW.get(provider, 0), "default")
    rotate_z(ob, yaw)
    rep["yaw"], rep["yaw_source"] = yaw, how

    rep["scale"], rep["size_m"] = scale_and_origin(ob, sp)
    with bpy.context.temp_override(selected_editable_objects=[ob], active_object=ob, object=ob):
        bpy.ops.object.shade_smooth_by_angle(angle=math.radians(40))

    bpy.ops.object.select_all(action="DESELECT")
    ob.select_set(True)
    bpy.context.view_layer.objects.active = ob
    fbx = os.path.join(fbx_dir, f"{asset_id}.fbx")
    bpy.ops.export_scene.fbx(
        filepath=fbx, use_selection=True, object_types={"MESH"},
        apply_scale_options="FBX_SCALE_ALL", axis_forward="-Z", axis_up="Y", bake_space_transform=True,
        path_mode="COPY", embed_textures=False, mesh_smooth_type="FACE", use_mesh_modifiers=True,
        add_leaf_bones=False, bake_anim=False)
    rep["fbx"] = os.path.relpath(fbx, ROOT)
    # path_mode COPY also drops a copy into <Id>.fbm/; the texture already sits next to the FBX (Unity finds it
    # there by name), so the duplicate folder goes.
    fbm = os.path.join(fbx_dir, f"{asset_id}.fbm")
    if os.path.isdir(fbm):
        import shutil
        shutil.rmtree(fbm)

    prev = os.path.join(prev_dir, f"{asset_id}.png")
    render_preview(ob, prev)
    rep["preview"] = os.path.relpath(prev, ROOT)
    with open(os.path.join(fbx_dir, f"{asset_id}.report.json"), "w", encoding="utf-8") as f:
        json.dump(rep, f, indent=2)
    print("CLEANUP_OK", json.dumps({k: rep[k] for k in ("id", "provider", "tris_in", "tris_out", "yaw", "yaw_source",
                                                         "align_deg", "size_m")}))


main()
