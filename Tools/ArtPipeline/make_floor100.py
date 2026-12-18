# Builds Assets/Resources/Models/Floor100.fbx (seamless 100 x 50 grass floor) from the 50 x 50 "Floor" in Art/Blender/Props.blend:
# two copies side by side, the soil rim and slab side at the seam removed, one grid line kept. Does not save the .blend.
# Run: /Applications/Blender.app/Contents/MacOS/Blender -b Art/Blender/Props.blend --python Tools/ArtPipeline/make_floor100.py

import bpy, bmesh
src=bpy.data.objects['Floor']
mw=src.matrix_world.copy()
def piece(offset, drop_side):
    me=src.data.copy()
    bm=bmesh.new(); bm.from_mesh(me)
    bm.transform(mw)
    kill=[]
    for f in bm.faces:
        xs=[v.co.x for v in f.verts]
        lo,hi=min(xs),max(xs)
        mat=f.material_index
        if drop_side>0:   # remove the right edge (rim, border line, slab side)
            if (mat==2 and lo>=24.99) or (mat==0 and lo>=24.999): kill.append(f)
        else:
            if (mat==2 and hi<=-24.99) or (mat==1 and hi<=-24.97) or (mat==0 and hi<=-24.999): kill.append(f)
    bmesh.ops.delete(bm, geom=kill, context='FACES')
    for v in bm.verts: v.co.x += offset
    bm.to_mesh(me); bm.free()
    ob=bpy.data.objects.new('FloorPiece', me); bpy.context.scene.collection.objects.link(ob)
    print('piece', offset, 'removed', len(kill))
    return ob
a=piece(-25.0, +1); b=piece(25.0, -1)
for o in bpy.context.scene.objects: o.select_set(False)
a.select_set(True); b.select_set(True); bpy.context.view_layer.objects.active=a
bpy.ops.object.join()
a.name='Floor100'; a.data.name='Floor100'
bpy.ops.object.mode_set(mode='EDIT'); bpy.ops.mesh.select_all(action='SELECT'); bpy.ops.mesh.remove_doubles(threshold=0.0001); bpy.ops.object.mode_set(mode='OBJECT')
vs=[v.co for v in a.data.vertices]
print('Floor100 x[%.2f,%.2f] y[%.2f,%.2f] polys %d'%(min(v.x for v in vs),max(v.x for v in vs),min(v.y for v in vs),max(v.y for v in vs),len(a.data.polygons)))
for o in bpy.context.scene.objects: o.select_set(False)
a.select_set(True)
bpy.ops.export_scene.fbx(filepath="/Users/florentin/Desktop/Long Pigs/Assets/Resources/Models/Floor100.fbx", use_selection=True, object_types={"MESH"},
    apply_scale_options="FBX_SCALE_ALL", axis_forward="-Z", axis_up="Y", bake_space_transform=True,
    path_mode="AUTO", embed_textures=False, mesh_smooth_type="FACE", use_mesh_modifiers=True, add_leaf_bones=False, bake_anim=False)
