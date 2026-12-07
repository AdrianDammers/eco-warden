import bpy, math, mathutils, os
TEX = "/Users/simonebilleri/Library/Mobile Documents/iCloud~md~obsidian/Documents/Knowledge/lezioni upc/NORMATIVE AND DYNAMIC VIRTUAL WORLDS/eco-warden/Assets/ithappy/Animals_FREE/Textures/Texture.png"
def relink(path=TEX):
    img = bpy.data.images.load(path, check_existing=True)
    for m in bpy.data.materials:
        if m.node_tree:
            for n in m.node_tree.nodes:
                if n.type == "TEX_IMAGE": n.image = img
    return img
def world_bbox(objs):
    dg = bpy.context.evaluated_depsgraph_get()
    pts=[]
    for o in objs:
        oe=o.evaluated_get(dg); me=oe.to_mesh()
        pts += [oe.matrix_world @ v.co for v in me.vertices]; oe.to_mesh_clear()
    mn=mathutils.Vector([min(p[i] for p in pts) for i in range(3)]); mx=mathutils.Vector([max(p[i] for p in pts) for i in range(3)])
    return mn,mx
def render_views(out_prefix, views=(("side",(1,0,0.15)),("front",(0,-1,0.15)),("threeq",(0.8,-0.8,0.4))), res=700, wide=None):
    sc=bpy.context.scene
    sc.render.engine="BLENDER_WORKBENCH"
    sc.display.shading.light="STUDIO"; sc.display.shading.color_type="TEXTURE"
    sc.display.shading.show_shadows=False
    sc.render.resolution_x=res; sc.render.resolution_y=res
    if wide: sc.render.resolution_x, sc.render.resolution_y = wide
    sc.render.film_transparent=False
    sc.world = sc.world or bpy.data.worlds.new("W")
    meshes=[o for o in sc.objects if o.type=="MESH" and not o.hide_render]
    mn,mx=world_bbox(meshes); c=(mn+mx)/2; size=max(mx-mn)
    cam_data=bpy.data.cameras.get("RC") or bpy.data.cameras.new("RC"); cam_data.type="ORTHO"; cam_data.ortho_scale=size*1.15
    cam=bpy.data.objects.get("RC") or bpy.data.objects.new("RC",cam_data)
    if cam.name not in sc.collection.objects: sc.collection.objects.link(cam)
    sc.camera=cam
    outs=[]
    for name,d in views:
        d=mathutils.Vector(d).normalized()
        cam.location=c+d*size*3
        cam.rotation_euler=(c-cam.location).to_track_quat('-Z','Y').to_euler()
        cam_data.clip_end=size*10
        sc.render.filepath=f"{out_prefix}_{name}.png"; bpy.ops.render.render(write_still=True); outs.append(sc.render.filepath)
    return outs
