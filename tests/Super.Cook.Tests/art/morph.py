"""Makes morph.fbx, a rigged triangle with two shape keys, one of them animated, with Blender:
blender -b --factory-startup --python morph.py -- morph.fbx"""
import bpy
import sys

out = sys.argv[-1]
bpy.ops.wm.read_factory_settings(use_empty=True)
scene = bpy.context.scene
scene.render.fps = 30; scene.frame_start = 0; scene.frame_end = 30
arm = bpy.data.objects.new("rig", bpy.data.armatures.new("rig")); scene.collection.objects.link(arm)
bpy.context.view_layer.objects.active = arm
bpy.ops.object.mode_set(mode='EDIT')
b = arm.data.edit_bones.new("neck"); b.head = (0, 0, 0); b.tail = (0, 0, 1)
bpy.ops.object.mode_set(mode='OBJECT')
mesh = bpy.data.meshes.new("tent"); mesh.from_pydata([(0, 0, 0), (1, 0, 0), (0, 0, 1)], [], [(0, 1, 2)])
mesh.materials.append(bpy.data.materials.new("skin"))
o = bpy.data.objects.new("tent", mesh); scene.collection.objects.link(o); o.parent = arm
o.vertex_groups.new(name="neck").add([0, 1, 2], 1.0, 'REPLACE')
o.modifiers.new("rig", 'ARMATURE').object = arm
o.shape_key_add(name="Basis", from_mix=False)
wide = o.shape_key_add(name="wide", from_mix=False); wide.data[1].co = (1.5, 0, 0)
tall = o.shape_key_add(name="tall", from_mix=False); tall.data[2].co = (0, 0, 3)
for f, w in ((0, 0.0), (15, 0.8), (30, 0.0)):
    tall.value = w; tall.keyframe_insert("value", frame=f)
for f in (0, 30):
    arm.pose.bones["neck"].keyframe_insert("location", frame=f)
bpy.ops.export_scene.fbx(filepath=out, add_leaf_bones=False, bake_anim_use_nla_strips=False, bake_anim_use_all_actions=False)
