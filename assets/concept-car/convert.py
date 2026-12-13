# Turns Unity Fan's "FREE Concept Car 004" FBX into concept-car.glb. Run it with Blender 4.3:
#
#   blender -b --factory-startup --python convert.py -- FC_04.fbx concept-car.glb
#
# The cooker only reads material values from glTF, so the car comes as a GLB. On the way it
# keeps the rig's five door clips under plain names and adds a still one of the car shut,
# takes out the flat ground shadow, which the renderer's own shadows replace, and takes the
# tyre maker's name off the sidewalls.
import sys

import bpy

source, target = sys.argv[-2], sys.argv[-1]

for thing in list(bpy.data.objects):
    bpy.data.objects.remove(thing)
bpy.ops.import_scene.fbx(filepath=source)

for thing in list(bpy.data.objects):
    if thing.name.endswith("ground_shadow"):
        bpy.data.objects.remove(thing)

# Only the rig's bones move in the file's takes; every other object has a still copy of
# each, so those go, and the rig's five takes are named for the doors they open.
clips = {
    "LeftDoorAction": "LeftDoor",
    "RightDoorAction": "RightDoor",
    "RearDoorAction": "Boot",
    "FrontDoorBumperAction": "Bonnet",
    "FrontDoorWindshieldAction": "Roof",
}
for thing in bpy.data.objects:
    if thing.type != "ARMATURE" and thing.animation_data:
        thing.animation_data_clear()
rig = next(thing for thing in bpy.data.objects if thing.type == "ARMATURE")
rig.animation_data.action = None
for action in list(bpy.data.actions):
    owner, _, take = action.name.partition("|")
    if owner == rig.name and take in clips:
        # The exporter makes one glTF animation of each NLA track, named for the track.
        action.name = clips[take]
        track = rig.animation_data.nla_tracks.new()
        track.name = clips[take]
        track.strips.new(clips[take], int(action.frame_range[0]), action)
    else:
        bpy.data.actions.remove(action)

# A still clip of the car shut, for it to rest in between the others. It's the first frame of
# a take rather than the rest pose, since the struts that hold the panels up rest turned.
opening = bpy.data.actions["LeftDoor"]
rig.animation_data.action = opening
bpy.context.scene.frame_set(int(opening.frame_range[0]))
shut = {bone.name: bone.matrix_basis.copy() for bone in rig.pose.bones}
bpy.context.view_layer.objects.active = rig
bpy.ops.object.mode_set(mode="POSE")
rig.animation_data.action = bpy.data.actions.new("Parked")
for bone in rig.pose.bones:
    bone.matrix_basis = shut[bone.name]
    for frame in (1, 25):
        bone.keyframe_insert("location", frame=frame)
        bone.keyframe_insert("rotation_quaternion", frame=frame)
bpy.ops.object.mode_set(mode="OBJECT")
track = rig.animation_data.nla_tracks.new()
track.name = "Parked"
track.strips.new("Parked", 1, rig.animation_data.action)
rig.animation_data.action = None

# The sidewall normal map spells out a real tyre's brand, which the CC0 dedication can't give away.
tyres = bpy.data.materials["rubber_tires"].node_tree
for node in list(tyres.nodes):
    if node.type in ("TEX_IMAGE", "NORMAL_MAP"):
        tyres.nodes.remove(node)

bpy.ops.export_scene.gltf(filepath=target, export_format="GLB", export_apply=True, export_animation_mode="NLA_TRACKS")
