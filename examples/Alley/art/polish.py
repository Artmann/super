"""Finish the night street after bicycle.py, garden.py and lanterns.py, before export.py.
Run in Blender. Dimensions in metres. Rebuilds the finishing collection and
reshapes the original basalt slabs and kick boards in place.
"""
import bpy
import bmesh
from math import cos, sin, tau
from mathutils import Vector as V, Matrix
from random import Random

scene = bpy.context.scene
assert scene.name == "Izakaya | Night"
# Evaluate newly built fittings before reading the lamp shade bounds.
bpy.context.view_layer.update()
name = "Night | Joinery and street details"
root = scene.collection.children.get(name)
if root:
    for obj in list(root.all_objects):
        bpy.data.objects.remove(obj, do_unlink=True)
    for child in list(root.children):
        bpy.data.collections.remove(child)
else:
    root = bpy.data.collections.new(name)
    scene.collection.children.link(root)

rng = Random(1977)
rand = rng.uniform
X,Y,Z = V((1,0,0)), V((0,1,0)), V((0,0,1))
iron, brass, copper, steel = "Black iron", "Aged brass", "Copper gutter", "Pewter"
oak, dark, cedar = "Oiled oak", "Smoked cedar", "Heartwood"


def bounds(o):
    corners = [o.matrix_world @ V(p) for p in o.bound_box]
    return [V([f(p[i] for p in corners) for i in range(3)]) for f in (min,max)]


def group(label):
    global collection
    collection = bpy.data.collections.new(label)
    root.children.link(collection)


bm = bmesh.new()
materials = []


def assign(verts, mat, smooth=False):
    if mat not in materials:
        materials.append(mat)
    index = materials.index(mat)
    for v in verts:
        for f in v.link_faces:
            f.material_index = index
            f.smooth = smooth and len(f.verts)==4


def block(p, size, mat, angle=0):
    matrix = Matrix.Translation(p) @ Matrix.Rotation(angle,4,'Z') @ Matrix.Diagonal((*size,1))
    assign(bmesh.ops.create_cube(bm,size=1,matrix=matrix)['verts'],mat)


def stud(a,b,r,mat,n=10,end=None):
    a,b = V(a),V(b)
    matrix = Matrix.Translation((a+b)*.5) @ (b-a).to_track_quat('Z','Y').to_matrix().to_4x4()
    assign(bmesh.ops.create_cone(bm,cap_ends=True,segments=n,radius1=r,
           radius2=r if end is None else end,depth=(b-a).length,matrix=matrix)['verts'],mat,n>8)


def pipe(path,r,mat,sides=8):
    path = list(map(V,path))
    for j,p in enumerate(path):
        d = (path[min(j+1,len(path)-1)]-path[max(0,j-1)]).normalized()
        u = d.orthogonal().normalized() if not j else (u-u.dot(d)*d).normalized()
        v = d.cross(u)
        ring = [bm.verts.new(p+r*(u*cos(tau*i/sides)+v*sin(tau*i/sides))) for i in range(sides)]
        if j:
            for i in range(sides):
                bm.faces.new((prev[i-1],prev[i],ring[i],ring[i-1]))
            assign(ring,mat,True)
        prev = ring


def ring(p,r,t,mat,u=X,v=Y):
    pipe([V(p)+r*(u*cos(tau*j/32)+v*sin(tau*j/32)) for j in range(33)],t,mat)


def finish(label,edge=0,segments=2):
    if not bm.verts:
        return
    center = sum((v.co for v in bm.verts),V())/len(bm.verts)
    bmesh.ops.translate(bm,vec=-center,verts=list(bm.verts))
    mesh = bpy.data.meshes.new(label)
    bm.to_mesh(mesh)
    bm.clear()
    for mat in materials:
        mesh.materials.append(bpy.data.materials[mat])
    materials.clear()
    mesh.update()
    obj = bpy.data.objects.new(label,mesh)
    collection.objects.link(obj)
    obj.location = center
    if edge:
        # Chamfer joinery, not every edge of the tiny screw heads and wires.
        weights=mesh.attributes.new("bevel_weight_edge","FLOAT","EDGE")
        for e in mesh.edges:
            a,b=e.vertices
            if (mesh.vertices[a].co-mesh.vertices[b].co).length>.022:
                weights.data[e.index].value=1
        mod = obj.modifiers.new("Edge wear","BEVEL")
        mod.limit_method='WEIGHT'
        mod.width = edge
        mod.segments = segments
        mod.harden_normals = True
        obj.modifiers.new("Weighted faces","WEIGHTED_NORMAL")


# Fit the front entry to the existing door leaves. Slim diamond lattice at the
# foot of the paper leaves lets the orange light read through the open centres.
group("Izakaya • sash and joinery")
for x,y in [(-2.086,3.514),(-1.991,4.476)]:
    for i in range(5):
        c = V((x,y+.086+i*.172,.93))
        for side in (-1,1):
            for end in (-1,1):
                stud(c+Y*(.081*side),c+Z*(.097*end),.005,oak,4)
        stud(c-Y*.085,c+Y*.085,.0045,cedar,4)
    for z in (.367,.713):
        block((x-.009,y+.43,z),(.024,.861,.014),oak)
        for j in range(7):
            p=V((x-.003,y+.061+j*.123,z))
            stud(p,p+X*.01,.0045,iron,8)
    for z in (.31,.766):
        for j in (.027,.833):
            p=V((x+.011,y+j,z))
            block(p,(.006,.052,.045),iron)
            for k in (-1,1):
                a=p+Y*.016*k
                stud(a,a+.006*X,.004,brass,8)
finish("Diamond kumiko, pegged rails and corner irons",.0009)

# Raised cheeks and a shaped plinth at the entry, with a split bamboo return.
for y in (3.3445,5.4145):
    for i in range(4):
        x=-1.819-.059*i
        block((x,y-.005,1.284),(.054,rand(.012,.023),2.02),rng.choice([cedar,oak,dark]))
        for z in (.352,2.184):
            stud((x,y,z),(x,y-.021,z),.005,iron,8)
    for z,h,depth in [(.287,.087,.039),(.342,.014,.047),(.36,.012,.032),(2.21,.04,.034)]:
        block((-1.907,y-depth*.5,z),(.241,depth,h),dark)
    for i in range(2):
        x=-1.856-i*.101
        stud((x,y-.035,.282),(x,y-.045,.282),.012,iron,8)
        stud((x,y-.044,.282),(x,y-.05,.282),.006,brass,6)
finish("Reeded jamb liners, plinth and clinch bolts",.002)
for i in range(11):
    p=V((-1.589,2.14+i*.34,2.411))
    ring(p,.027,.0029,oak,X,Z)
for y in (2.095,5.59):
    for j in range(6):
        ring((-1.589,y+j*.006,2.411),.028,.0032,"Bamboo",X,Z)
    stud((-1.59,y,2.4),(-1.87,y,2.552),.013,iron)
finish("Bamboo nodes and bound rail ends")

# Carved end grain on the projecting grill sign. Repeat the plum from the noren.
p=V((-1.3765,6.0,1.759))
for z in (1.002,1.939):
    block((p.x,5.996,z),(.11,.013,.046),iron)
    for side in (-1,1):
        x=p.x+side*.036
        stud((x,5.997,z),(x,5.981,z),.006,brass,8)
for side in (-1,1):
    block((p.x+side*.046,5.998,1.47),(.008,.01,.867),cedar)
ring(p,.036,.0024,brass,X,Z)
for i in range(5):
    q=p+.018*(X*sin(tau*i/5)+Z*cos(tau*i/5))
    stud(q,q-Y*.004,.0098,brass,12,.008)
finish("Grill sign • carved border and plum inlay",.0008)

# The electrical recesses face both the camera and the street. Split the broad
# faces into narrow staves; leave room for the original meter doors.
group("Ramen • service joinery")
for obj in list(scene.objects):
    if obj.name.split(".")[0]!="Reveal":
        continue
    a,b=bounds(obj)
    for j in range(3):
        x=a.x+.03+j*.06
        block((x,a.y-.004,1.278),(.056,rand(.012,.022),2.34),rng.choice([dark,cedar,oak]))
        for z in (.235,1.185,2.198):
            stud((x,a.y,z),(x,a.y-.018,z),.0042,iron,7)
    for z in (.18,2.266):
        block((a.x+.09,a.y-.013,z),(.186,.019,.032),iron)
        for x in (a.x+.019,a.x+.161):
            stud((x,a.y-.018,z),(x,a.y-.027,z),.006,steel,6)
finish("Service recess • slatted fascia and iron straps",.0015)
# Brace the right hanger back to the timber reveal. The two saddles share
# the load with the overhead rail without a backing panel behind the glass.
block((1.461,6.123,2.104),(.093,.031,.362),iron)
for z in (1.951,2.071,2.254):
    for x in (1.435,1.487):
        stud((x,6.111,z),(x,6.099,z),.009,steel,6)
for z in (2.092,2.321):
    stud((1.367,5.695,z),(1.461,6.123,z-.047),.013,iron,8)
    stud((1.367,5.695,z-.019),(1.367,5.695,z+.018),.015,steel,12)
stud((1.367,5.695,2.321),(1.461,6.123,1.984),.011,steel,8)
for x,y,z in [(1.199,5.845,2.306),(1.367,5.695,2.32)]:
    block((x,y,z),(.046,.044,.054),iron)
    stud((x,y-.021,z),(x,y-.031,z),.01,brass,6)
finish("Neon • bolted wall bracket and rail saddles",.002)
for y in (5.695,5.845):
    p=V((1.367 if y<5.8 else 1.199,y,2.32 if y<5.8 else 2.306))
    stud(p-Z*.028,p+Z*.012,.008,steel,12)
    stud(p-Z*.031,p-Z*.018,.011,iron,6)
pipe([(1.21,5.85,2.301),(1.236,5.821,2.281),(1.38,5.68,2.284),
      (1.57,5.494,2.3),(1.653,5.41,2.29),(1.691,5.39,2.21),(1.703,5.39,2.06)],.005,iron)
block((1.694,5.39,2.088),(.063,.144,.171),iron)
block((1.657,5.39,2.088),(.014,.129,.15),steel)
finish("Neon • ferrules, flex and junction box",.002)


# Work in facade coordinates, including the two buildings across the bend.
# Derive widths and setbacks from the modeled bays rather than a repeating kit.
for shop in list(scene.collection.children):
    parts=[o for o in shop.all_objects if o.type=='MESH']
    if not any(o.name.startswith("Shell and posts") for o in parts):
        continue
    group("Trim • "+shop.name)
    across = shop.name.startswith(("End bend","Night | Side passage"))
    normal = -Y if across else (X if shop.name.startswith("West") else -X)
    along = X if across else Y
    def board(p,w,d,h,mat):
        block(p,(w,d,h) if across else (d,w,h),mat)
    for o in sorted(parts,key=lambda item:item.name):
        a,b = bounds(o)
        label = o.name.split(".")[0]
        w=(b-a).dot(along)
        base=(a+b)*.5+normal*abs((b-a).dot(normal))*.5
        base.z=a.z
        if label.startswith("Sliding door"):
            p=base+along*(w*.5-.071)+Z*.796
            board(p,.052,.014,.194,iron)
            board(p+normal*.01,.029,.012,.123,dark)
            for s in (-1,1):
                q=p+Z*.078*s
                stud(q,q+.013*normal,.005,brass,8)
                q=p+Z*.058*s
                stud(q,q+normal*.034,.007,brass)
            stud(p+normal*.034-Z*.058,p+normal*.034+Z*.058,.008,brass)
            board(base+Z*.048,w-.032,.019,.079,oak)
            for s in (-1,1):
                for z in (.047,.48):
                    q=base+along*s*(w*.5-.059)+Z*z
                    stud(q,q+normal*.015,.009,iron,8)
        elif label.startswith("Shuttered bay"):
            board(base-normal*.104,.088+w,.325,.048,dark)
            board(base+normal*.045-Z*.031,w+.11,.059,.019,copper)
            for side in (-1,1):
                p=base+along*side*(w*.5-.127)
                board(p-Z*.069-normal*.108,.079,.297,.124,oak)
                stud(p-Z*.088,p-Z*.088+.052*normal,.012,iron,8)
                for z in (.18,b.z-a.z-.2):
                    q=p+Z*z
                    board(q,.19,.014,.031,iron)
                    for k in (-1,1):
                        v=q+along*k*.063
                        stud(v,v+normal*.014,.007,steel,6)
        elif label.startswith("Shop window"):
            board(base-Z*.021-normal*.051,w,.199,.045,oak)
            board(base-Z*.051+normal*.038,w,.032,.016,copper)
        elif label.startswith("Rainwater goods"):
            for side in (-1,1):
                p=base+along*side*(w*.5-.044)+Z*.068-normal*.065
                stud(p-along*.014,p+along*.014,.071,copper,16)
                stud(p-along*.004,p+along*.004,.075,iron,16)
        elif label=="Counter and apron":
            p=base+Z*(b.z-a.z)
            board(p,w+.016,.094,.035,oak)
            for j in range(3):
                q=p+along*(j-1)*w*.36
                board(q-.077*Z,.046,.048,.134,cedar)
                stud(q-.113*Z,q-.11*Z+.032*normal,.009,iron,6)
    finish("Window stools, door pulls and shutter hardware",.0018,1)

group("Street • water and power")
# Street lamp cages share the spun shades' centres. Roll the lower rim and
# run four thin guards below the exposed bulb, with a second smaller foot ring.
for o in list(scene.objects):
    if o.name.split(".")[0]!="Enamel bell shade":
        continue
    a,b=bounds(o)
    p=(a+b)*.5
    p.z=a.z
    ring(p,.222,.0045,copper)
    ring(p-Z*.108,.051,.003,iron)
    ring(p-Z*.03,.077,.0024,brass)
    for j in range(4):
        d=X*cos(j*tau/4)+Y*sin(j*tau/4)
        pipe([p+d*.092+Z*.045,p+d*.078-Z*.033,p+d*.051-Z*.108,p+d*.029-Z*.12,p-Z*.12],.0026,iron)
finish("Pendant lamps • rolled rims and wire guards")
for x,y,z,w,h,t in [(1.45,5.885,.646,1.01,.92,.418),(1.515,4.82,2.38,.86,.52,.355)]:
    # Formed sheet-metal cover with seams, inspection screws and corner clips.
    top=z+h*.5+.023
    for side in (-1,1):
        a=x+side*(t*.5-.025)
        block((a,y,top),(.016,w-.045,.009),"Zinc casing")
        for b in (y-w*.5+.037,y+w*.5-.037):
            stud((a,b,top),(a,b,top+.009),.007,steel,6)
            block((a,b,top-.037),(.035,.025,.02),iron)
    yy=y-w*.5-.013
    for i in range(2):
        p=V((x-.091+i*.106,yy,z+h*.406))
        block(p,(.078,.005,.028),steel)
        for k in (-1,1):
            stud(p+X*.028*k,p+X*.028*k-Y*.007,.004,iron,6)
    for j in range(4):
        a=tau*(j+.5)/4
        p=V((x-t*.5-.026,y-.073,z))+(cos(a)*Y+sin(a)*Z)*(.371 if w>1 else .211)
        stud(p,p-X*.035,.009,steel,8)
        stud(p-X*.033,p-X*.04,.006,iron,6)
finish("Condenser • stamped lids, guard bolts and latches",.0013)

# Crown caps and paper neck bands on the returnables. Match the empty sockets.
for row in range(2):
    for j in (-1,0,1):
        for k in range(4):
            if row and (j,k) in [(0,0),(1,1),(-1,3)]:
                continue
            p=V((1.415+j*.132,4.856+(k-1.5)*.13,.15+row*.371))
            stud(p+Z*.242,p+Z*.27,.0188,"Unbleached linen",16)
            stud(p+Z*.298,p+Z*.309,.023,rng.choice(["Lacquer red",brass,iron]),16,.021)
            ring(p+Z*.307,.02,.0015,steel)
    for j in range(3):
        p=V((1.172,4.856+(j-1)*.127,.112+row*.371+.222))
        block(p,(.005,.074,.026),"Lacquer red" if not row else "Marigold")
        for k in (-1,1):
            stud(p+Y*k*.027,p+Y*k*.027-X*.003,.004,iron,6)
finish("Bottle collars and pressed crate tabs")
for x,y in [(-1,18),(1,23)]:
    for side in (-1,1):
        block((x+side*.192,y,.81),(.032,.39,.028),iron)
        for z in (.145,.779):
            p=V((x+side*.184,y-.182,z))
            stud(p,p-Y*.012,.009,brass,6)
    block((x,y,.893),(.46,.416,.017),iron)
    block((x,y,.905),(.433,.388,.013),copper)
finish("Lightboxes • weather caps and corner studs",.003)


group("Garden • planted beds")
pots=sorted((o for o in scene.objects if o.name.startswith("Pot lip")),key=lambda o:o.location.y)
for i,pot in enumerate(pots):
    p=pot.location+Z*.039
    for j in range(34):
        a=rand(0,tau)
        q=p+rand(.025,.149)*(cos(a)*X+sin(a)*Y)
        verts=bmesh.ops.create_icosphere(bm,subdivisions=1,radius=rand(.009,.027))['verts']
        for v in verts:
            v.co.z*=.52
            v.co.x*=rand(.72,1.21)
            v.co+=q
        assign(verts,rng.choice(["Loam","Loam","Loam","Cast stone","Slate"]))
    # Small, folded lanceolate leaves at soil level, below the larger canes.
    for j in range(5):
        a=rand(0,tau)
        q=p+.125*(X*cos(a)+Y*sin(a))
        for k in range(7):
            angle=a+k*2.39
            d=cos(angle)*X+sin(angle)*Y
            side=d.cross(Z)
            length=rand(.055,.147)
            mat=rng.choice(["Camellia","Jade","Fern"])
            for step in range(7):
                t=step/6
                c=q+length*(d*t**1.55+Z*(1.9*t-1.42*t*t))
                w=.001+length*.105*sin(t*3.14159)
                row=[bm.verts.new(c+s*w*side-Z*(abs(s)*w*.36)) for s in (-1,0,1)]
                if step:
                    for m in range(2):
                        bm.faces.new((prev[m],prev[m+1],row[m+1],row[m]))
                    assign(row,mat,True)
                prev=row
    finish("Underplanting and river pebbles")
    if i in (0,2,3,4,7):
        a=p+Y*.099-X*.025
        b=a+Z*rand(.74,1.09)-Y*.046
        stud(a-Z*.036,b,.009,"Bamboo",10,.006)
        for t in (.26,.57,.88):
            c=a.lerp(b,t)
            stud(c-Z*.008,c+Z*.008,.011,oak,10)
            for k in range(3):
                ring(c-Y*.034+Z*(.004*k),.043,.0022,"Unbleached linen")
        finish("Bamboo stake and garden twine")
    if i in (1,3,4,6):
        # Exposed aggregate, a maker's stamp and drainage hole in the cast pot.
        q=p-Y*.223-Z*.035
        block(q,(.069,.006,.049),"Cast stone")
        ring(q-Y*.004,.015,.002,steel,X,Z)
        for j in range(5):
            c=q+.009*(X*sin(tau*j/5)+Z*cos(tau*j/5))
            stud(c,c-Y*.005,.004,steel,8)
        stud(p-Y*.149-Z*.507,p-Y*.163-Z*.507,.012,"Loam",12)
        finish("Planter • stamped cartouche and weep hole",.001)

group("Street • cast iron")
# Small inset water valve cover, with a circular hinge, sunburst tread, keyways
# and a raised plum mark. Keep the centre of the road clear for reflections.
p=V((-.327,6.31,.003))
stud(p-Z*.008,p+Z*.001,.145,iron,56)
stud(p,p+Z*.003,.126,"Channel iron",56)
for r in (.14,.124,.049):
    ring(p+.003*Z,r,.0025,steel)
for j in range(24):
    a=tau*j/24
    d=X*cos(a)+Y*sin(a)
    for k in range(2):
        c=p+Z*.004+d*(.058+.031*k)
        stud(c,c+.023*d+.006*d.cross(Z),.003,iron,6)
for j in range(5):
    q=p+.024*(X*cos(tau*j/5)+Y*sin(tau*j/5))
    stud(q,q+.005*Z,.013,steel,12)
for side in (-1,1):
    block(p+X*.082*side+Z*.006,(.032,.013,.004),iron)
finish("Water stop • foundry cover")
for side in (-1,1):
    for j in range(23):
        y=3.5+j
        for sign in (-1,1):
            q=V((side*1.126+.048*sign,y+.028,.001))
            stud(q-Z*.005,q+Z*.002,.007,steel,6)
        for k in range(rng.randrange(2,7)):
            q=V((side*rand(1.151,1.187),y+rand(0,1),.002))
            verts=bmesh.ops.create_icosphere(bm,subdivisions=1,radius=rand(.004,.015))['verts']
            for v in verts:
                v.co.z*=.51
                v.co+=q
            assign(verts,rng.choice(["Slate","Cast stone","Loam"]))
finish("Drain • countersunk fixings and washed grit")
group("Last orders")
def card(center, across, width, height, name):
    mesh=bpy.data.meshes.new(name)
    mesh.from_pydata([V(center)+across*(i*width/2)+Z*(j*height/2)
                      for i,j in [(-1,-1),(1,-1),(1,1),(-1,1)]],[],[(0,1,2,3)])
    uv=mesh.uv_layers.new()
    for loop,pair in zip(uv.data,[(0,0),(1,0),(1,1),(0,1)]):
        loop.uv=pair
    mesh.materials.append(bpy.data.materials.get(name) or bpy.data.materials.new(name))
    collection.objects.link(bpy.data.objects.new(name,mesh))

block((-1.38,5.94,1.52),(.26,.044,.4),dark)
card((-1.38,5.916,1.52),X,.227,.36,"Menu print")
for z in [1.35,1.69]:
    stud((-1.38,5.915,z),(-1.38,5.91,z),.006,brass)
card((1.405,5.364,.841),X,.145,.068,"Inspection print")
block((1.171,4.856,.711),(.014,.108,.052),"Marigold")
card((1.163,4.856,.711),-Y,.094,.042,"Brewery print")
for y in [4.79,4.925]:
    block((1.164,y,.711),(.008,.006,.036),"Marigold")
finish("Pin board and moulded cartouche",.002)

p=V((-1.68,5.24,.197))
stud(p,p+.32*Z,.09,"Celadon",32,.106)
stud(p+.32*Z,p+.322*Z,.098,iron,32)
for h in [.024,.286,.315]:
    ring(p+h*Z,.09+.05*h,.005,"Celadon")
stud(p+.32*Z,p+.86*Z,.009,steel)
for i in range(10):
    d=X*cos(i*tau/10)+Y*sin(i*tau/10)
    stud(p+.32*Z+d*.019,p+.771*Z+d*.05,.013,"Blue cotton",8,.026)
ring(p+.575*Z,.054,.007,dark)
pipe([p+.86*Z+.05*((1-cos(i*tau/28))*X+sin(i*tau/28)*Z) for i in range(17)],.012,oak)
finish("Folded parasol and glazed crock")
for i in range(4):
    p=V((-1.23,8.35+i*.115,.974))
    h=rand(.14,.20)
    stud(p,p+h*Z,.041,"Bottle",16)
    stud(p+h*Z,p+(h+.045)*Z,.041,"Bottle",16,.014)
    stud(p+(h+.045)*Z,p+(h+.106)*Z,.014,"Bottle",16)
    stud(p+(h+.098)*Z,p+(h+.112)*Z,.016,brass,16)
    stud(p+.035*Z,p+.11*Z,.042,"Unbleached linen",16)
for i in range(5):
    p=V((-1.23,8.94,.974+.014*i))
    stud(p,p+.022*Z,.049,"Porcelain",24,.083)
ring((-1.23,9.17,.992),.058,.012,"Celadon")
stud((-1.23,9.17,.974),(-1.23,9.17,.986),.061,"Celadon",24)
finish("Counter service")
stud((1.52,7.36,.27),(1.62,7.59,1.25),.013,"Bamboo")
stud((1.50,7.32,.11),(1.52,7.36,.32),.072,"Bamboo",18,.018)
ring((1.52,7.36,.293),.026,.005,dark)
for y in (5.54,5.94,6.32):
    block((1.67,y,1.9),(.055,.024,.081),steel)
for h in [1.88,1.916]:
    pipe([(1.69,5.39,2.1),(1.65,5.39,h+.045),(1.65,5.44,h),(1.65,6.36,h),
          (1.64,6.43,h-.07),(1.62,6.43,1.31),(1.41,6.43,1.28)],.009,iron)
finish("Service conduit and broom")
for x,y in [(-1.19,5.48),(1.19,5.23),(-1.19,7.36),(1.19,9.4),(-1.19,10.5)]:
    for i in range(24):
        p=V((x,y+rand(-.09,.09),.094))
        stud(p,p+V((rand(-.06,.06),rand(-.04,.04),rand(.044,.144))),.006,
             rng.choice(["Fern","Camellia"]),5,.0004)
finish("Verge shoots")
bm.free()

# Carve narrow, tapered splits into the lower boards. Keep the backs square
# against the frame, with the original bevels and material on each plank.
for obj in sorted(scene.objects,key=lambda o:o.name):
    if obj.name.split(".")[0] not in {"Recessed kick board","Apron board"}:
        continue
    mesh=obj.data
    if mesh.users>1:
        mesh=obj.data=mesh.copy()
    x,y,z=[max(abs(v.co[i]) for v in mesh.vertices) for i in range(3)]
    split=rand(-.56,.56)*y
    depth=rand(.002,.006)
    width=rand(.002,.005)
    rings=[]
    for t in (0,.18,.36,.68,1):
        h=z*(t*2-1)
        c=split+.002*sin(8*t)
        cut=depth*max(0,1-t/.36)
        rings.append([(-x,-y,h),(x,-y,h),(x,c-width,h),(x-cut,c,h),
                      (x,c+width,h),(x,y,h),(-x,y,h)])
    faces=[tuple(reversed(range(7))),tuple(range(28,35))]
    for k in range(0,28,7):
        for i in range(7):
            j=(i+1)%7
            faces.append((k+i,k+j,k+7+j,k+7+i))
    mesh.clear_geometry()
    mesh.from_pydata([p for row in rings for p in row],[],faces)
    mesh.update()

# Occasional long flags interrupt the four joints across the lane.
rows={}
for obj in scene.objects:
    if obj.name.split(".")[0]=="Wet slab":
        rows.setdefault(round(obj.location.y,3),[]).append(obj)
for i,y in enumerate(sorted(rows)):
    if len(rows[y])!=4 or i%5 not in (0,2,3):
        continue
    index=(i*7//5)%3
    a,b=sorted(rows[y],key=lambda o:o.location.x)[index:index+2]
    left,right=bounds(a)[0].x,bounds(b)[1].x
    a.scale.x*=(right-left)/(bounds(a)[1].x-left)
    a.location.x=(right+left)/2
    bpy.data.objects.remove(b,do_unlink=True)

# Cut back stone corners by different amounts without changing the grade of the
# reflective top or the per-slab tilts. Work in each stone's unscaled coordinates.
for obj in sorted(scene.objects,key=lambda o:o.name):
    if obj.name.split(".")[0]!="Wet slab":
        continue
    size=[max(abs(v.co[i]) for v in obj.data.vertices) for i in range(3)]
    x,y,z=size
    profile=[]
    for sx,sy in [(-1,-1),(1,-1),(1,1),(-1,1)]:
        a,b=rand(.005,.021)/obj.scale.x,rand(.005,.021)/obj.scale.y
        if rng.random()<.17:
            a*=1.83
            b*=1.47
        pair=[(sx*(x-a),sy*y),(sx*x,sy*(y-b))]
        profile.extend(pair[::-1] if sx==sy else pair)
    verts=[(u,v,h) for h in (-z,z) for u,v in profile]
    faces=[tuple(reversed(range(8))),tuple(range(8,16))]
    faces.extend((k,(k+1)%8,(k+1)%8+8,k+8) for k in range(8))
    if obj.data.users>1:
        obj.data=obj.data.copy()
    mesh=obj.data
    mesh.clear_geometry()
    mesh.from_pydata(verts,[],faces)
    mesh.update()
print("Finish pass:",len(root.all_objects),"assemblies")
