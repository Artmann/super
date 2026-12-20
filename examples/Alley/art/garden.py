"""Rebuild the night garden from the planter positions. Run before export.py."""
import bpy
import math
import random
from collections import Counter
from math import sin, cos, tau, pi
from mathutils import Vector as V

scene = bpy.context.scene
if scene.name != "Izakaya | Night":
    raise RuntimeError("Select the night scene")
rng = random.Random(7051)
rand = rng.uniform
up = V((0, 0, 1))
counts = Counter()
garden = "Night | Living garden"
root = scene.collection.children.get(garden)
if root:
    for obj in list(root.all_objects):
        bpy.data.objects.remove(obj, do_unlink=True)
    for child in list(root.children):
        bpy.data.collections.remove(child)
else:
    root = bpy.data.collections.new(garden)
    scene.collection.children.link(root)

for name in ("Props | Garden.001", "Props | Cherry canopy.001",
             "Props | Fallen petals.001", "Night | Garden accents"):
    for obj in list(scene.collection.children[name].objects):
        if not obj.name.startswith(("Plant pot", "Pot lip")):
            bpy.data.objects.remove(obj, do_unlink=True)

palette = {
    "Camellia": (.045, .115, .022), "Jade": (.065, .19, .053),
    "Citron": (.21, .32, .047), "Fern": (.087, .245, .038),
    "Spring": (.27, .38, .082), "Bronze leaf": (.27, .11, .04),
    "Twigs": (.095, .039, .015), "Cherry bark": (.091, .036, .029),
    "Calyx": (.32, .029, .042), "Blush": (1, .40, .52),
    "Pearl pink": (1, .69, .74), "Rosebud": (.94, .19, .36),
    "Pollen": (1, .58, .094), "Filament": (1, .76, .52),
    "Loam": (.035, .016, .009),
}
for name, rgb in palette.items():
    if name not in bpy.data.materials:
        mat = bpy.data.materials.new(name)
        mat.use_nodes = True
        mat.diffuse_color = (*rgb, 1)
        bsdf = next(n for n in mat.node_tree.nodes if n.type == "BSDF_PRINCIPLED")
        bsdf.inputs["Base Color"].default_value = mat.diffuse_color
        bsdf.inputs["Roughness"].default_value = .38 if name in ("Camellia","Jade") else .62


def radial(a):
    return V((cos(a), sin(a), 0))


def axes(d):
    u = d.orthogonal().normalized()
    return u, d.cross(u).normalized()


class Batch:
    """One editable mesh per organ group, with local UVs per leaf or petal."""
    def __init__(self):
        self.points, self.uv, self.faces, self.ids, self.names = [], [], [], [], []

    def point(self, p, uv=(.5, .5)):
        self.points.append(tuple(p))
        self.uv.append(uv)
        return len(self.points)-1

    def face(self, mat, *indices):
        if mat not in self.names:
            self.names.append(mat)
        self.faces.append(indices)
        self.ids.append(self.names.index(mat))

    def save(self, group, name, origin):
        if not self.faces:
            return
        me = bpy.data.meshes.new(name)
        me.from_pydata([tuple(V(p)-origin) for p in self.points], [], self.faces)
        for mat in self.names:
            me.materials.append(bpy.data.materials[mat])
        me.polygons.foreach_set("material_index", self.ids)
        me.polygons.foreach_set("use_smooth", [True]*len(me.polygons))
        layer = me.uv_layers.new(name="Botanical")
        layer.data.foreach_set("uv", [f for loop in me.loops for f in self.uv[loop.vertex_index]])
        me.update()
        obj = bpy.data.objects.new(name, me)
        obj.location = origin
        group.objects.link(obj)

    def branch(self, path, r, tip, mat="Twigs", sides=5):
        distance = 0
        for i, p in enumerate(path):
            d = (path[min(i+1, len(path)-1)]-path[max(0, i-1)]).normalized()
            if i:
                distance += (p-path[i-1]).length
                u = (u-d*u.dot(d)).normalized()
                v = d.cross(u)
            else:
                u, v = axes(d)
            radius = r+(tip-r)*i/(len(path)-1)
            ring = []
            for j in range(sides+1):
                a = tau*j/sides
                width = radius
                if mat == "Cherry bark":
                    # Lobed bark, with a flared root collar and calluses at branch forks.
                    width *= 1+.056*sin(5*a+distance*3)+.038*sin(3*a-distance*7)
                    if r > .06:
                        width *= 1+.34*max(0,1-distance/.28)**2+.105*cos(i*pi/4)**8
                ring.append(self.point(p+width*(u*cos(a)+v*sin(a)), (j/sides, distance/.45)))
            if i:
                for j in range(sides):
                    self.face(mat, prev[j], prev[j+1], ring[j+1], ring[j])
            prev = ring
        self.face(mat, *ring[:-1])

    def bead(self, p, axis, length, radius, mat, sides=5):
        u, v = axes(axis)
        a = self.point(p-axis*length)
        b = self.point(p+axis*length)
        rim = [self.point(p+radius*(cos(tau*i/sides)*u+sin(tau*i/sides)*v)) for i in range(sides)]
        for i in range(sides):
            self.face(mat, a, rim[i], rim[i-1])
            self.face(mat, b, rim[i-1], rim[i])

    def leaf(self, p, d, length, width, mat, droop, steps=5):
        counts["leaves"] += 1
        d = d.normalized()
        side = up.cross(d).normalized()
        normal = d.cross(side)
        twist, curve = rand(-.78,.78), rand(-.16,.16)
        base = self.point(p, (.5, .015))
        for i in range(1,steps):
            t = i/steps
            mid = p+length*(d*t-up*droop*t*t+side*curve*t*t)
            spread = (side*cos(twist*t)+normal*sin(twist*t))*width*sin(pi*t)**.77
            rim = mid+normal*(width*.23*sin(pi*t))
            row = [self.point(rim-spread,(.01,t)),self.point(mid,(.5,t)),self.point(rim+spread,(.99,t))]
            for k in range(2):
                if i==1:
                    self.face(mat,base,row[k],row[k+1])
                else:
                    self.face(mat,prev[k],row[k],row[k+1],prev[k+1])
            prev = row
        tip = self.point(p+length*(d-up*droop+side*curve),(.5,.985))
        for k in range(2):
            self.face(mat,prev[k],tip,prev[k+1])

    def petal(self, p, d, n, length, mat, flat=False):
        side = n.cross(d).normalized()
        h = .028 if flat else rand(.14,.41)
        base = self.point(p,(.5,.015))
        for i, (t,w) in enumerate(((.29,.215),(.59,.354),(.79,.377),(.914,.318))):
            c = p+length*(d*t+n*h*t*t)
            left,right = c-side*w*length,c+side*w*length
            row = [self.point(left,(.02,t)),self.point(c-n*length*(.065 if not flat else .01),(.5,t)),
                   self.point(right,(.98,t))]
            for j in range(2):
                if i==0:
                    self.face(mat,base,row[j],row[j+1])
                else:
                    self.face(mat,prev[j],row[j],row[j+1],prev[j+1])
            prev = row
        # Two rounded lobes with the characteristic central notch.
        for j in range(2):
            sign = 2*j-1
            arc = [prev[j]]
            for f in (1,2,3):
                x = (1-f/4) if j==0 else f/4
                t = .934+.076*sin(pi*x)-.02*x
                point = p+length*(d*t+side*(sign*.318*x)+n*(h*t*t-.035*(1-x)))
                arc.append(self.point(point,(.5+sign*.48*x,.985)))
            arc.append(prev[j+1])
            for k in range(1,len(arc)-1):
                self.face(mat,arc[0],arc[k],arc[k+1])
        counts["petals"] += 1

def group(name):
    c = bpy.data.collections.new(name)
    root.children.link(c)
    return c


def shrub(p, height, radius, habit, index):
    c = group(f"{index:02} {habit}")
    stem, foliage = Batch(), Batch()
    near = p.y < 9
    stem.branch([p-up*.018,p+up*.005],.18,.185,"Loam",24)
    toward = V((-1 if p.x>0 else 1,0,0))
    if habit == "Sword fern":
        for j in range(24):
            outward = radial(j*2.4)
            reach = rand(.18,.43)
            rise = height*rand(.55,1.08)
            path = []
            for k in range(14):
                t = k/13
                q = p+outward*reach*t**1.5+up*rise*(1.9*t-1.28*t*t)
                path.append(q)
                if k<3:
                    continue
                for sign in (-1,1):
                    d = sign*up.cross(outward)+outward*(.32+t*t)+up*(.54-t)
                    length = (.045+.113*sin(pi*t))*rand(.83,1.06)
                    foliage.leaf(q,d,length,length*.15,rng.choice(["Jade","Fern","Fern","Spring"]),.24,4)
            stem.branch(path,.0034,.0008)
    else:
        bamboo = habit == "Bamboo"
        for j in range(13 if near else 9):
            a = j*2.4
            reach = radius*rand(.32,.93)
            rise = height*(1 if j==0 else rand(.57,1.04))
            path = []
            for k in range(8):
                t = k/7
                lean = .025 if index == 1 else (.14 if near else .08)
                q = p+radial(a+.24*sin(t*4))*reach*t+up*rise*t+toward*lean*t
                path.append(q)
                if k<2:
                    continue
                direction = radial(k*2.4+a)
                end = q+direction*rand(.12,.25)+up*rand(.05,.19)
                if p.x<0:
                    end.x=max(-1.69,end.x)
                else:
                    end.x=min(1.61,end.x)
                mid = q.lerp(end,.53)+up*.044
                stem.branch([q,mid,end],.0048,.0014)
                for l in range(9 if near else 6):
                    f = (l+1)/(9 if near else 6)
                    anchor = q.lerp(mid,2*f) if f<.5 else mid.lerp(end,2*f-1)
                    d = radial(k*2.4+a+l*2.38)+up*rand(-.14,.91)
                    if bamboo:
                        d = d*.55+direction
                    size = rand(.14,.223) if bamboo else rand(.087,.157)
                    if habit=="Nandina":
                        size *= .92
                    color = rng.choice(["Jade","Camellia","Camellia","Citron"] if not bamboo else ["Jade","Fern","Citron"])
                    if l>=5 and k>5 and rng.random()<.54:
                        color = "Bronze leaf" if habit=="Nandina" else "Spring"
                    foliage.leaf(anchor,d,size,size*(.105 if bamboo else rand(.19,.27)),
                                 color,rand(.19,.58),6 if near else 4)
            stem.branch(path,.013 if bamboo else .019,.0039,sides=7)
            if bamboo:
                for q,r in zip(path[1:-1],path[2:]):
                    stem.branch([q,q.lerp(r,.043)],.014,.014,"Twigs",7)
    stem.save(c,"Canes and stems",p)
    foliage.save(c,"Leaf sprays",p)


pots = sorted((o for o in scene.objects if o.name.startswith("Pot lip")),key=lambda o:o.location.y)
habits = [
    (1.51,.32,"Camellia"), (.82,.29,"Sword fern"), (1.33,.27,"Nandina"),
    (1.27,.28,"Bamboo"), (1.04,.28,"Camellia"), (.86,.29,"Sword fern"),
    (1.28,.31,"Nandina"), (1.23,.32,"Bamboo"), (1.21,.25,"Camellia"), (.9,.28,"Sword fern"),
]
assert len(pots)==len(habits)
# Frame the lantern by placing the whole planter closer to the camera.
base = min((o for o in scene.objects if o.name.startswith("Plant pot")),
           key=lambda o: (o.location-pots[0].location).length)
base.location.y = pots[0].location.y = 3.08
for index,(pot,spec) in enumerate(zip(pots,habits)):
    shrub(pot.location+up*.043,*spec,index+1)


def flower(p, n, size):
    counts["flowers"] += 1
    u,v = axes(n)
    phase = rand(0,tau)
    shade = rng.choice(["Blush","Pearl pink","Pearl pink","Rosebud"])
    for k in range(5):
        a = phase+tau*k/5+rand(-.063,.063)
        d = u*cos(a)+v*sin(a)
        petals.petal(p,d,n,size*rand(.88,1.11),shade)
    centers.bead(p,n,.004,size*.206,"Calyx",7)
    for k in range(5):
        d = u*cos(tau*k/5)+v*sin(tau*k/5)
        end = p+size*(d*.215+n*rand(.21,.36))
        centers.branch([p,end],.00058,.00042,"Filament",3)
        centers.bead(end,n,.00132,.00102,"Pollen",4)


# A single trunk forks over the lane. Each path starts on an existing branch.
paths = [
 [(-1.4,7.23,.65),(-1.39,7.16,1.13),(-1.28,7.08,1.56),(-1.34,7,2.01),
  (-1.19,6.99,2.42),(-.94,6.85,2.67),(-.72,6.8,2.92),(-.38,6.89,3.01),(.12,7,3.12)],
 [(-.72,6.8,2.92),(-.45,6.5,2.83),(-.16,6.24,2.67),(.03,6.38,2.59),(.35,6.27,2.48),(.57,6.26,2.39)],
 [(.12,7,3.12),(.39,7.25,2.94),(.58,7.27,2.84),(.85,7.55,2.69),(1.05,7.61,2.52)],
 [(-.94,6.85,2.67),(-.99,6.5,2.76),(-1.18,6.27,2.71),(-1.41,6.16,2.64)],
 [(-.38,6.89,3.01),(-.06,6.92,2.87),(.26,6.96,2.63),(.44,6.85,2.35)],
 [(.12,7,3.12),(.25,6.79,3.08),(.39,6.67,3.01),(.65,6.73,2.97)],
 [(-1.19,6.99,2.42),(-1.03,7.39,2.72),(-.58,7.81,2.98),(-.29,8.17,3.13)],
]
for index,coords in enumerate(paths):
    c = group(f"Sakura • {index+1:02}")
    path = list(map(V,coords))
    wood,petals,centers,shoots = Batch(),Batch(),Batch(),Batch()
    # Keep the attachment points fixed while rounding the elbows.
    curved = [path[0]]
    for i, (a,b) in enumerate(zip(path,path[1:])):
        tangent_a = (b-path[max(i-1,0)])*.48
        tangent_b = (path[min(len(path)-1,i+2)]-a)*.48
        for t in (.25,.5,.75,1):
            curved.append(a.lerp(b,t*t*(3-2*t))+tangent_a*t*(1-t)**2-tangent_b*t*t*(1-t))
    wood.branch(curved,.074 if index==0 else .031,.034 if index==0 else .004,"Cherry bark",24)
    if index == 0:
        for i in range(6):
            d=radial(i*tau/6+.21)
            wood.branch([path[0]+up*.18+d*.048, path[0]+up*.051+d*.079,
                         path[0]+d*.121, path[0]+d*.154-up*.024],.029,.007,"Cherry bark",9)
    for k in range(5 if index==0 else 1,len(path)):
        for j in range(4):
            start = curved[4*(k-1)+j]
            arm = radial(j*2.39+k*1.72+index)*rand(.12,.31)+up*rand(-.14,.16)
            mid = start+arm*.57+up*rand(-.06,.08)
            end = start+arm
            wood.branch([start,start.lerp(mid,.72),mid,mid.lerp(end,.35),end],.006,.0018,"Cherry bark",6)
            for pos in [mid,mid.lerp(end,.5),end]:
                spur = pos+radial(rand(0,tau))*.079+up*rand(-.087,.036)
                wood.branch([pos,spur],.003,.0015)
                for l in range(rng.randint(3,5)):
                    n = (radial(l*2.4+rand(-.5,.5))+V((0,-.52,rand(-1.4,.63)))).normalized()
                    p = spur+n*rand(.032,.068)
                    centers.branch([spur,p],.0012,.00085,"Calyx",4)
                    if rng.random()<.31:
                        centers.bead(p,n,.012,.007,"Rosebud",7)
                        centers.bead(p-n*.009,n,.006,.005,"Calyx")
                    else:
                        flower(p,n,rand(.023,.037))
                if rng.random()<.45:
                    shoots.leaf(pos,radial(rand(0,tau))+up*.38,.092,.019,"Bronze leaf",.28)
    for batch,name in [(wood,"Cherry bough"),(petals,"Petal whorls"),(centers,"Buds and stamens"),(shoots,"Young leaves")]:
        batch.save(c,name,path[0])

c = group("Windfall")
fallen = Batch()
for i in range(218):
    x = rand(-1.04,-.48) if i<117 else rand(-1.03,1.03)
    y = rand(5.33,9.3) if i<164 else rand(5,15)
    fallen.petal(V((x,y,.006)),radial(rand(0,tau)),up,rand(.019,.04),
                 rng.choice(["Blush","Pearl pink","Rosebud"]),True)
for x0,y0,n in [(-.93,6.35,76),(-.74,7.53,54),(-1.01,5.84,42),(.98,8.48,34),(-.94,10.32,38)]:
    for j in range(n):
        x=max(-1.04,min(1.04,rng.gauss(x0,.104)))
        y=rng.gauss(y0,.24)
        fallen.petal(V((x,y,rand(.005,.008))),radial(rand(0,tau)),up,rand(.022,.048),
                     rng.choice(["Pearl pink","Blush","Rosebud"]),True)
fallen.save(c,"Fallen petals",V((0,7,0)))
print(dict(counts))

