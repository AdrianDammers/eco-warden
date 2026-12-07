"""Build a low-poly moose from the ithappy Deer_001 model.

Usage: blender -b --factory-startup --python build_moose.py -- <path to ithappy Deer_001.fbx> <out_dir> [stage]
Needs render_lib.py (same folder) for the preview renders.

The deer is warped by one smooth spatial function that is applied to the mesh
vertices AND to the bone joints, so the skin stays aligned with the skeleton and
the deer's idle/walk/run animations keep working on the new proportions.
Coordinates are world space: forward is -Y, up is +Z, the deer's right side is -X.
"""
import bpy, bmesh, sys, math, os
from mathutils import Vector, Matrix

argv = sys.argv[sys.argv.index("--") + 1:]
DEER, OUT = argv[0], argv[1]
STAGE = argv[2] if len(argv) > 2 else "all"
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import render_lib as R


def smoothstep(x, a, b):
    t = min(1.0, max(0.0, (x - a) / (b - a)))
    return t * t * (3 - 2 * t)


# --- original deer landmarks (world space, read from the rig) -----------------
SCULL_HEAD = Vector((0.0, -0.688, 1.354))
SCULL_DIR = Vector((0.0, -0.159, -0.052)).normalized()   # head bone: forward, slightly down
NECK_PIVOT = Vector((0.0, -0.30, 1.00))                 # where the neck leaves the chest
LEG_TOP = 0.60                                          # below this height everything is leg


def warp(p):
    p = Vector(p)
    # 1. Longer, heavier muzzle with a drooping, overhanging nose.
    head_mask = smoothstep(p.z, 1.12, 1.22) * smoothstep(-p.y, 0.56, 0.66)
    proj = (p - SCULL_HEAD).dot(SCULL_DIR)
    s = proj - 0.04
    if s > 0 and head_mask > 0:
        axis_pt = SCULL_HEAD + SCULL_DIR * proj
        r = p - axis_pt
        r *= 1.0 + 2.8 * s * head_mask            # blunt, bulbous nose instead of a pointed snout
        up = max(0.0, r.z)                        # the upper lip overhangs the mouth
        p = axis_pt + r + SCULL_DIR * ((0.75 * s + 1.2 * up * s) * head_mask)
        p.z -= 0.45 * s * s * head_mask
    # 2. Thicker neck and broader barrel-shaped body.
    neck_mask = smoothstep(-p.y, 0.25, 0.45) * smoothstep(p.z, 0.8, 0.95) * (1 - head_mask)
    body_mask = smoothstep(p.z, LEG_TOP - 0.02, LEG_TOP + 0.15)
    p.x *= 1.0 + 0.30 * neck_mask + 0.16 * body_mask * (1 - neck_mask)
    # 3. Shoulder hump.
    p.z += 0.15 * math.exp(-((p.y + 0.18) / 0.20) ** 2) * smoothstep(p.z, 0.86, 1.05)
    # ...and hindquarters a little lower than the withers.
    p.z -= 0.06 * smoothstep(p.y, 0.05, 0.45) * smoothstep(p.z, 0.70, 1.00)
    # 4. Neck held lower and more forward: rotate neck + head down around the neck base.
    w = smoothstep(-p.y, 0.30, 0.48) * smoothstep(p.z, 0.75, 0.95)
    if w > 0:
        a = math.radians(34) * w
        d = p - NECK_PIVOT
        p = NECK_PIVOT + Vector((d.x, d.y * math.cos(a) - d.z * math.sin(a), d.y * math.sin(a) + d.z * math.cos(a)))
    # 5. Short tail.
    tail_mask = smoothstep(p.y, 0.50, 0.60) * smoothstep(p.z, 0.80, 0.90)
    if tail_mask > 0:
        base = Vector((0.0, 0.56, 1.0))
        p = base + (p - base) * (1 - 0.70 * tail_mask)
    # 6. Long legs: stretch everything below the body, lift everything above it.
    k = 1.38
    p.z = p.z * k if p.z < LEG_TOP else p.z + LEG_TOP * (k - 1)
    # 7. A moose is much bigger than a deer.
    return p * SIZE


SIZE = 1.3


def load_deer():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=DEER)
    R.relink(os.path.normpath(os.path.join(os.path.dirname(DEER), "..", "Textures", "Texture.png")))
    rig = next(o for o in bpy.data.objects if o.type == "ARMATURE")
    mesh = next(o for o in bpy.data.objects if o.type == "MESH")
    return rig, mesh


def uv_center(me, f):
    uv = me.uv_layers.active.data
    return sum((uv[l].uv for l in f.loop_indices), Vector((0, 0))) / f.loop_total


def remove_deer_antlers(mesh):
    """The deer antlers are the faces UV-mapped to the dark cell near (0.843, 0.102)."""
    me = mesh.data
    bm = bmesh.new(); bm.from_mesh(me)
    uvl = bm.loops.layers.uv.active
    doomed = []
    for f in bm.faces:
        c = sum((l[uvl].uv for l in f.loops), Vector((0, 0))) / len(f.loops)
        if abs(c.x - 0.843) < 0.01 and abs(c.y - 0.102) < 0.01:
            doomed.append(f)
    bmesh.ops.delete(bm, geom=doomed, context="FACES")
    loose = [v for v in bm.verts if not v.link_faces]
    bmesh.ops.delete(bm, geom=loose, context="VERTS")
    bm.to_mesh(me); bm.free()
    return len(doomed)


def scale_ears(mesh, factor=1.3):
    me = mesh.data; M = mesh.matrix_world; Mi = M.inverted()
    for side, head in (("ear.R", Vector((-0.117, -0.632, 1.46))), ("ear.L", Vector((0.117, -0.632, 1.46)))):
        g = mesh.vertex_groups[side].index
        for v in me.vertices:
            wgt = next((e.weight for e in v.groups if e.group == g), 0.0)
            if wgt > 0:
                wp = M @ v.co
                v.co = Mi @ (head + (wp - head) * (1 + (factor - 1) * wgt))


def apply_warp(rig, mesh):
    M = mesh.matrix_world; Mi = M.inverted()
    for v in mesh.data.vertices:
        v.co = Mi @ warp(M @ v.co)
    bpy.context.view_layer.objects.active = rig
    bpy.ops.object.mode_set(mode="EDIT")
    RM = rig.matrix_world; RMi = RM.inverted()
    eb = rig.data.edit_bones
    for b in eb:  # warp tails first, then heads (connected heads follow their parent's tail)
        b.tail = RMi @ warp(RM @ b.tail)
    for b in eb:
        if not b.use_connect:
            b.head = RMi @ warp(RM @ b.head)
    for b in eb:
        if b.name.startswith("ear."):
            h = RM @ b.head; t = RM @ b.tail
            b.tail = RMi @ (h + (t - h) * 1.3)
    bpy.ops.object.mode_set(mode="OBJECT")


def bone_world(rig, name):
    b = rig.data.bones[name]
    return rig.matrix_world @ b.head_local, rig.matrix_world @ b.tail_local


# Antler outline in the palm plane: u = out from the skull, v = towards the back.
PALM = [(0.00, -0.035), (0.07, -0.07), (0.09, -0.17), (0.13, -0.085), (0.20, -0.10), (0.25, -0.17),
        (0.26, -0.075), (0.31, -0.05), (0.39, -0.06), (0.33, 0.0), (0.41, 0.035), (0.33, 0.065),
        (0.38, 0.13), (0.29, 0.11), (0.30, 0.20), (0.22, 0.14), (0.19, 0.21), (0.14, 0.12),
        (0.06, 0.07), (0.00, 0.03)]


def build_antler(bm, base, side):
    """One palmate antler: a short beam out of the skull ending in a cupped, flat palm with tines."""
    out = Vector((side, 0.0, 0.0))                     # side = -1 right, +1 left
    tilt = math.radians(8)
    u_ax = (out * math.cos(tilt) + Vector((0, 0, 1)) * math.sin(tilt)).normalized()
    v_ax = Vector((0.0, 0.75, 0.66)).normalized()      # palm rises up and back, like a dish
    w_ax = u_ax.cross(v_ax).normalized()
    if w_ax.z < 0:
        w_ax = -w_ax
    sc = SIZE * 0.95
    beam_end = base + (out * 0.10 + Vector((0, 0.015, 0.05))) * sc

    def to_world(u, v, w):
        w += 0.75 * max(0.0, u - 0.08) ** 2              # cup: the outer edge curls upwards
        return beam_end + (u_ax * u + v_ax * v + w_ax * w) * sc

    thick = 0.024
    top = [bm.verts.new(to_world(u, v, thick / 2)) for u, v in PALM]
    bot = [bm.verts.new(to_world(u, v, -thick / 2)) for u, v in PALM]
    faces = [bm.faces.new(top), bm.faces.new(list(reversed(bot)))]
    n = len(PALM)
    for i in range(n):
        j = (i + 1) % n
        faces.append(bm.faces.new((top[i], top[j], bot[j], bot[i])))
    bmesh.ops.triangulate(bm, faces=faces[:2], ngon_method="EAR_CLIP")
    # Beam: a six-sided tube from the skull into the palm.
    seg = 6
    axis = (beam_end + u_ax * 0.03 * sc) - base
    q = axis.to_track_quat("Z", "Y")
    rings = []
    for t, rad in ((0.0, 0.030), (1.0, 0.024)):
        ring = []
        for k in range(seg):
            a = 2 * math.pi * k / seg
            ring.append(bm.verts.new(base + axis * t + q @ Vector((math.cos(a) * rad, math.sin(a) * rad, 0)) * sc))
        rings.append(ring)
    for k in range(seg):
        l = (k + 1) % seg
        bm.faces.new((rings[0][k], rings[0][l], rings[1][l], rings[1][k]))
    bm.faces.new(list(reversed(rings[0])))
    bm.faces.new(rings[1])
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])


def build_dewlap(bm, top, length):
    """The 'bell': a flap of skin hanging under the moose's throat."""
    seg = 6
    rings = []
    for t, (rx, ry) in ((0.0, (0.028, 0.07)), (0.55, (0.022, 0.045)), (1.0, (0.012, 0.022))):
        c = top + Vector((0, 0.02 * t, -length * t))
        rings.append([bm.verts.new(c + Vector((math.cos(2 * math.pi * k / seg) * rx,
                                                 math.sin(2 * math.pi * k / seg) * ry, 0)) * SIZE)
                      for k in range(seg)])
    for a, b in zip(rings, rings[1:]):
        for k in range(seg):
            l = (k + 1) % seg
            bm.faces.new((a[k], b[k], b[l], a[l]))
    bm.faces.new(list(reversed(rings[0])))
    tip = bm.verts.new(top + Vector((0, 0.02, -length * 1.08)))
    for k in range(seg):
        bm.faces.new((rings[-1][k], tip, rings[-1][(k + 1) % seg]))
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])


def add_parts(rig, mesh):
    """Adds antlers and dewlap as a separate object, skins them to the head and joins them in."""
    ear_r, _ = bone_world(rig, "ear.R")
    ear_l, _ = bone_world(rig, "ear.L")
    scull_h, scull_t = bone_world(rig, "scull")
    fwd = (scull_t - scull_h).normalized()
    bm_ant = bmesh.new()
    for ear, side in ((ear_r, -1), (ear_l, 1)):
        base = ear + Vector((-side * 0.03, 0, 0.0)) * SIZE + fwd * 0.03 * SIZE + Vector((0, 0, 0.015)) * SIZE
        build_antler(bm_ant, base, side)
    # Throat: lowest point of the skin just behind the jaw.
    M = mesh.matrix_world
    pts = [M @ v.co for v in mesh.data.vertices]
    near = [p for p in pts if abs(p.x) < 0.05 * SIZE and scull_h.y - 0.02 * SIZE < p.y < scull_h.y + 0.08 * SIZE]
    throat = min(near, key=lambda p: p.z)
    bm_dew = bmesh.new()
    build_dewlap(bm_dew, throat + Vector((0, 0, 0.02 * SIZE)), 0.19 * SIZE)

    new_objs = []
    for name, bm, groups in (("Antlers", bm_ant, {"scull": 1.0}),
                             ("Dewlap", bm_dew, {"scull": 0.5, "spine.008": 0.5})):
        me = bpy.data.meshes.new(name)
        bm.normal_update(); bm.to_mesh(me); bm.free()
        ob = bpy.data.objects.new(name, me)
        bpy.context.scene.collection.objects.link(ob)
        ob.matrix_world = M.copy()
        me.transform(M.inverted())
        layer = me.uv_layers.new(name=mesh.data.uv_layers.active.name)
        for d in layer.data:
            d.uv = NEW_PART_UV
        for g, wgt in groups.items():
            ob.vertex_groups.new(name=g).add(range(len(me.vertices)), wgt, "REPLACE")
        ob.data.materials.append(mesh.data.materials[0])
        new_objs.append(ob)
    names = {o.name for o in new_objs}
    bpy.ops.object.select_all(action="DESELECT")
    for ob in new_objs:
        ob.select_set(True)
    mesh.select_set(True)
    bpy.context.view_layer.objects.active = mesh
    bpy.ops.object.join()
    return names


# --- colours -------------------------------------------------------------------
TARGETS = {
    "body":   (0.16, 0.10, 0.07),   # very dark brown coat
    "head":   (0.26, 0.17, 0.12),
    "legs":   (0.60, 0.52, 0.44),   # pale grey-brown lower legs
    "inner":  (0.45, 0.35, 0.28),   # inside the ears
    "antler": (0.80, 0.71, 0.55),   # pale bone colour
}


SWATCH = {"body": (16, 9), "head": (16, 8), "inner": (16, 5), "legs": (16, 4), "antler": (16, 2)}
NEW_PART_UV = (0.0123, 0.0123)


def palette_points(img):
    """UV of the centre of a flat swatch in the shared ithappy palette (51 px cells, top half)."""
    W, H = img.size
    import numpy as np
    px = np.array(img.pixels[:]).reshape(H, W, 4)[:, :, :3]
    pts = {}
    for k, (col, row) in SWATCH.items():
        x, y_top = col * 51 + 25, row * 51 + 25
        u, v = (x + 0.5) / W, 1 - (y_top + 0.5) / H
        pts[k] = Vector((u, v))
        print("palette", k, "uv", (round(u, 4), round(v, 4)), "colour", tuple(round(float(c), 2) for c in px[int(v * H), x]))
    return pts


def find_palette_points(img):
    """For each target colour, the UV of the closest flat (watermark-free) spot of the shared palette."""
    import numpy as np
    W, H = img.size
    px = np.array(img.pixels[:]).reshape(H, W, 4)[:, :, :3]
    best = {}
    r = 4
    for y in range(r, H - r, 3):
        for x in range(r, W - r, 3):
            patch = px[y - r:y + r + 1, x - r:x + r + 1]
            if patch.std(axis=(0, 1)).max() > 0.004:
                continue
            c = px[y, x]
            for k, t in TARGETS.items():
                d = float(((c - np.array(t)) ** 2).sum())
                if k not in best or d < best[k][0]:
                    best[k] = (d, ((x + 0.5) / W, (y + 0.5) / H), tuple(round(float(v), 2) for v in c))
    for k, (d, uv, c) in best.items():
        print("palette", k, "uv", tuple(round(a, 4) for a in uv), "colour", c, "dist", round(d, 4))
    return {k: Vector(v[1]) for k, v in best.items()}


LEG_GROUPS = ("thigh", "shin", "foot", "toe")


def recolor(mesh, img, added_names):
    import numpy as np
    pal = palette_points(img)
    W, H = img.size
    px = np.array(img.pixels[:]).reshape(H, W, 4)[:, :, :3]
    me = mesh.data; M = mesh.matrix_world
    uv = me.uv_layers.active.data
    names = {g.index: g.name for g in mesh.vertex_groups}
    knee = 0.50 * SIZE
    counts = {}
    for f in me.polygons:
        c = sum((uv[l].uv for l in f.loop_indices), Vector((0, 0))) / f.loop_total
        x = min(W - 1, int(c.x * W)); y = min(H - 1, int(c.y * H))
        col = px[y, x]
        lum = float(col.mean())
        weights = {}
        for vi in f.vertices:
            for e in me.vertices[vi].groups:
                weights[names[e.group]] = weights.get(names[e.group], 0) + e.weight
        dom = max(weights, key=weights.get) if weights else ""
        zc = (M @ f.center).z
        grey = float(col.max() - col.min()) < 0.03
        if abs(c.x - NEW_PART_UV[0]) < 1e-4 and abs(c.y - NEW_PART_UV[1]) < 1e-4:
            cat = "antler" if weights.get("scull", 0) >= len(f.vertices) - 1e-3 and "spine.008" not in weights else "body"
        elif lum < 0.24 or grey:
            cat = None                                  # eyes, nose, hooves: keep
        elif dom.startswith("ear."):
            cat = "inner" if lum > 0.55 else "head"
        elif dom == "scull":
            cat = "head"
        elif any(g in dom for g in LEG_GROUPS) and zc < knee or "toe" in dom:
            cat = "legs"
        else:
            cat = "body"
        key = (cat, tuple(round(float(v), 2) for v in col))
        counts[key] = counts.get(key, 0) + 1
        if cat:
            for l in f.loop_indices:
                uv[l].uv = pal[cat]
    print("recoloured faces:", counts)


def main():
    rig, mesh = load_deer()
    for pb in rig.pose.bones:
        pb.matrix_basis.identity()
    actions = list(bpy.data.actions)
    if rig.animation_data:
        rig.animation_data.action = None
    n = remove_deer_antlers(mesh)
    print("removed antler faces:", n)
    scale_ears(mesh)
    apply_warp(rig, mesh)
    bpy.context.view_layer.update()
    added = add_parts(rig, mesh)
    recolor(mesh, next(i for i in bpy.data.images if i.size[0] > 0), added)
    for a in actions:
        for ly in a.layers:
            for st in ly.strips:
                for cb in st.channelbags:
                    for fc in cb.fcurves:
                        if fc.data_path.endswith("location"):
                            for kp in fc.keyframe_points:
                                kp.co.y *= SIZE; kp.handle_left.y *= SIZE; kp.handle_right.y *= SIZE
        fcs = [fc for ly in a.layers for st in ly.strips for cb in st.channelbags for fc in cb.fcurves]
        locs = [fc.data_path for fc in fcs if fc.data_path.endswith("location")]
        moving = sorted({fc.data_path for fc in fcs if fc.data_path.endswith("location") and
                         max(k.co.y for k in fc.keyframe_points) - min(k.co.y for k in fc.keyframe_points) > 1e-4})
        print("action", a.name, "animated translations:", moving)
    rig.name, rig.data.name = "Moose_001_rig", "Moose_001_rig"
    mesh.name, mesh.data.name = "Moose_001", "Moose_001"
    for a in actions:
        a.name = "Moose_001_" + a.name.split("_")[-1]
        a.use_fake_user = True
    R.render_views(os.path.join(OUT, "moose_" + STAGE))
    bpy.ops.wm.save_as_mainfile(filepath=os.path.join(OUT, "Moose_001.blend"))
    # Pose check: a few frames of every animation, seen from the side.
    rig.animation_data_create()
    for a in actions:
        rig.animation_data.action = a
        if a.slots:
            rig.animation_data.action_slot = a.slots[0]
        f0, f1 = int(a.frame_range[0]), int(a.frame_range[1])
        for i, f in enumerate((f0, f0 + (f1 - f0) // 3, f0 + 2 * (f1 - f0) // 3)):
            bpy.context.scene.frame_set(f)
            R.render_views(os.path.join(OUT, f"anim_{a.name}_{i}"), views=(("side", (1, 0, 0.15)),), res=360)
    rig.animation_data.action = None
    bpy.context.scene.frame_set(0)
    for pb in rig.pose.bones:
        pb.matrix_basis.identity()
    bpy.ops.object.select_all(action="DESELECT")
    rig.select_set(True); mesh.select_set(True)
    bpy.ops.export_scene.fbx(
        filepath=os.path.join(OUT, "Moose_001.fbx"), use_selection=True,
        object_types={"ARMATURE", "MESH"}, add_leaf_bones=False, path_mode="STRIP",
        bake_anim=True, bake_anim_use_all_actions=True, bake_anim_use_nla_strips=False,
        bake_anim_force_startend_keying=True, bake_anim_simplify_factor=0.0)


main()
