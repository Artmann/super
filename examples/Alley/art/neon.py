"""Open neon bowl for the ramen shop. Run in the night scene before export.py."""
import bpy
from math import sin, cos, pi, tau
from mathutils import Vector

scene = bpy.context.scene
assert scene.name == "Izakaya | Night"
signs = scene.collection.children["Props | Shop signs.001"]
for o in list(signs.objects):
    if o.name.split(".")[0] in {"Blade sign", "Sign bracket", "Steam", "Bowl"}:
        bpy.data.objects.remove(o, do_unlink=True)

name = "Ramen | Suspended neon"
group = signs.children.get(name)
if group:
    for o in list(group.objects):
        bpy.data.objects.remove(o, do_unlink=True)
else:
    group = bpy.data.collections.new(name)
    signs.children.link(group)

neon = bpy.data.materials["Ramen"]
shader = next(n for n in neon.node_tree.nodes if n.type == "BSDF_PRINCIPLED")
shader.inputs["Emission Color"].default_value = (1,.024,.219,1)
shader.inputs["Emission Strength"].default_value = 30
metal = bpy.data.materials["Gunmetal"]
origin = Vector((1.265,5.75,1.765))


def tube(label, points, radius=.0036, material=neon, closed=False):
    # Local XY is the face of the sign. Positive depth faces the street.
    path = [Vector((1.07*x, 1.07*y + .065*x, z)) for x,y,z in points]
    vertices, faces = [], []
    sides = 12
    for i, point in enumerate(path):
        before = path[i-1] if i or closed else point
        after = path[(i+1)%len(path)] if closed or i+1<len(path) else point
        tangent = (after-before).normalized()
        if not i:
            u = tangent.orthogonal().normalized()
        else:
            u = (u-tangent*tangent.dot(u)).normalized()
        v = tangent.cross(u)
        for j in range(sides):
            a = tau*j/sides
            vertices.append(point+radius*(u*cos(a)+v*sin(a)))
    for i in range(len(path) if closed else len(path)-1):
        a,b = i*sides,((i+1)%len(path))*sides
        for j in range(sides):
            k = (j+1)%sides
            faces.append((a+j,a+k,b+k,b+j))
    if not closed:
        faces.extend([tuple(reversed(range(sides))),tuple(range(len(vertices)-sides,len(vertices)))])
    mesh = bpy.data.meshes.new(label)
    mesh.from_pydata(vertices,[],faces)
    mesh.materials.append(material)
    mesh.polygons.foreach_set('use_smooth',[True]*len(faces))
    mesh.update()
    obj = bpy.data.objects.new(label,mesh)
    group.objects.link(obj)
    obj.location = origin
    obj.rotation_euler = (pi/2,0,-.73)


def arc(start,end,count=48):
    return [start+(end-start)*i/count for i in range(count+1)]


# The lip has a gap behind the steam, with a continuous lower edge.
w = .148
tube("Oval lip", [(w*cos(a),.029*sin(a),.004) for a in arc(2.03,tau+1.11,88)])
tube("Porcelain bowl", [(w*cos(a),.143*sin(a),0) for a in arc(pi,tau,64)])
tube("Foot ring", [(-.054,-.135,0),(-.057,-.161,0),(-.055,-.166,0),
                   (-.049,-.168,0),(.049,-.168,0),(.055,-.166,0),(.057,-.161,0),(.054,-.135,0)],.0034)

for i,(x,h,phase) in enumerate([(-.047,.212,.12),(0,.247,-.14),(.048,.225,.22)]):
    points=[]
    for t in arc(0,1,54):
        wave = .019*sin(tau*t+phase)
        points.append((x-wave+.009*t, .015+(h-.015)*t,.008))
    tube("Steam %d"%(i+1),points,.0033)
    for p in (points[0],points[-1]):
        tube("Electrode",[p,(p[0],p[1],-.021)],.0036,metal)

# Rigid hangers behind the glass. The stand-offs meet the curved bowl and lip.
hanger = bpy.data.materials["Pewter"]
for side in (-1,1):
    x = side*.105
    tube("Drop rod",[(x,-.106,-.027),(x,.515,-.027)],.007,hanger)
    for y in (.275,.453):
        tube("Hanger locknut",[(x,y,-.027),(x,y+.018,-.027)],.011,metal)
    for y in (-.101,.020):
        tube("Stand-off",[(x,y,-.035),(x,y,0)],.006,metal)
tube("Mounting rail",[(-.148,.515,-.027),(.61,.515,-.027)],.018,hanger)
tube("Suspension crossbar",[(-.123,.30,-.027),(.121,.30,-.027)],.008,metal)
tube("Feed",[(-.105,.507,-.027),(-.105,.485,-.027),(-.093,.466,-.027),(-.083,.434,-.027),
             (-.078,.313,-.027),(-.065,.24,-.027),(-.04,.212,-.027)],.0023,metal)

