import bpy, sys, math, os
sys.path.insert(0, "/private/tmp/claude-501/s/925610323249/scratchpad"); import render_lib as R
from mathutils import Vector
args = sys.argv[sys.argv.index("--")+1:]
out, files = args[0], args[1:]
bpy.ops.wm.read_factory_settings(use_empty=True)
x = 0.0
for f in files:
    before = set(bpy.data.objects)
    bpy.ops.import_scene.fbx(filepath=f)
    new = [o for o in bpy.data.objects if o not in before]
    rig = next(o for o in new if o.type == "ARMATURE")
    if rig.animation_data: rig.animation_data.action = None
    for pb in rig.pose.bones: pb.matrix_basis.identity()
    rig.rotation_euler.z = math.radians(-90)      # face screen-left
    bpy.context.view_layer.update()
    meshes = [o for o in new if o.type == "MESH"]
    mn, mx = R.world_bbox(meshes)
    rig.location.x += x - mn.x
    x += (mx.x - mn.x) + 0.35
    bpy.context.view_layer.update()
R.relink()
sc = bpy.context.scene
for name, d in (("side", (0, -1, 0.12)), ("threeq", (0.45, -1, 0.45))):
    R.render_views(out, views=((name, d),), wide=(2400, 700))
