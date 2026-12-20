"""Replace the remaining alley proxies. Run in Blender's night scene before export.py."""
import bpy
import bmesh
from math import sin, cos, pi, tau
from mathutils import Vector as V, Matrix

scene = bpy.context.scene
assert scene.name == "Izakaya | Night"
name = "Night | Street fittings"
root = scene.collection.children.get(name)
if root:
    for obj in list(root.all_objects):
        bpy.data.objects.remove(obj,do_unlink=True)
    for child in list(root.children):
        bpy.data.collections.remove(child)
else:
    root = bpy.data.collections.new(name)
    scene.collection.children.link(root)

# Use the existing prop transforms as layout markers. Only remove the old meshes.
def proxies(collection, labels):
    for obj in list(scene.collection.children[collection].objects):
        if obj.name.split(".")[0] in labels:
            bpy.data.objects.remove(obj,do_unlink=True)


proxies("East 01.001", {"Crate","Service cabinet","High unit","Plinth"})
proxies("Props | Shop equipment.001", {"Vent grille","Crate rib","Vent slot","Crate rim","Handhold","Fan well","Motor"})
proxies("Props | Rainwater pipes.001", {"Downpipe","Elbow","Strap"})
proxies("Props | Shop signs.001", {"Pavement sign","Sign face","Foot"})
proxies("Props | Street lighting.001", {"Cable","Shade","Pendant","Lamp arm","Bulb"})
proxies("Night | Service wall", {"Conduit","Feed","Meter box"})
proxies("Night | Drainage", {"Drain cover","Drain slot"})
proxies("Night | Side passage", {"Side light"})
proxies("00 Street.001", {"Planter"})

iron,steel,brass,rubber = "Gunmetal","Satin alloy","Aged brass","Tyre rubber"
cream,red,yellow,clay = "Powder coat","Lacquer red","Marigold","Kiln terracotta"
palette = {
    cream: ((.59,.563,.493),.46,.13),
    red: ((.55,.026,.012),.27,0),
    yellow: ((.97,.425,.014),.24,0),
    "Zinc casing": ((.51,.54,.56),.32,.81),
    clay: ((.42,.155,.077),.73,0),
    "Celadon": ((.124,.244,.203),.31,0),
    "Pewter": ((.165,.195,.214),.34,.73),
    "Porcelain": ((.69,.67,.59),.28,.05),
    "Bottle": ((.016,.063,.029),.21,.19),
    "Cast stone": ((.24,.205,.168),.64,0),
    "Graphite grille": ((.058,.064,.073),.67,.24),
    "Channel iron": ((.054,.05,.052),.53,.61),
}
for label,(rgb,rough,metal) in palette.items():
    m = bpy.data.materials.get(label) or bpy.data.materials.new(label)
    m.use_nodes = True
    m.diffuse_color = (*rgb,1)
    bsdf = next(n for n in m.node_tree.nodes if n.type == "BSDF_PRINCIPLED")
    bsdf.inputs["Base Color"].default_value = m.diffuse_color
    bsdf.inputs["Roughness"].default_value = rough
    bsdf.inputs["Metallic"].default_value = metal

X,Y,Z = V((1,0,0)),V((0,1,0)),V((0,0,1))


def group(label,position):
    global collection,origin
    collection=bpy.data.collections.new(label)
    root.children.link(collection)
    origin=V(position)


def begin():
    global bm,slots
    bm=bmesh.new()
    slots=[]


def material(label):
    if label not in slots:
        slots.append(label)
    return slots.index(label)


def assign(verts,label,smooth=False):
    index=material(label)
    for v in verts:
        for f in v.link_faces:
            f.material_index=index
            f.smooth=smooth and len(f.verts)==4


def box(p,d,m,angle=0):
    rot=Matrix.Rotation(angle,3,'X')
    vs=bmesh.ops.create_cube(bm,size=1)['verts']
    for v in vs:
        v.co=V(p)+rot@V([a*b for a,b in zip(v.co,d)])
    assign(vs,m)


def rod(a,b,r,m,n=10,r2=None):
    a,b=V(a),V(b)
    axis=b-a
    transform=Matrix.Translation((a+b)*.5)@axis.to_track_quat('Z','Y').to_matrix().to_4x4()
    vs=bmesh.ops.create_cone(bm,cap_ends=True,segments=n,radius1=r,radius2=r if r2 is None else r2,
                             depth=axis.length,matrix=transform)['verts']
    assign(vs,m,True)


def tube(points,r,m,n=8,loop=False):
    pts=list(map(V,points))
    rings=[]
    for i,p in enumerate(pts):
        a=pts[i-1] if i or loop else pts[0]
        b=pts[(i+1)%len(pts)] if loop or i+1<len(pts) else p
        d=(b-a).normalized()
        u=d.orthogonal().normalized() if i==0 else (u-u.dot(d)*d).normalized()
        v=d.cross(u)
        rings.append([bm.verts.new(p+r*(cos(tau*j/n)*u+sin(tau*j/n)*v)) for j in range(n)])
    for i in range(0 if loop else 1,len(rings)):
        a,b=rings[i-1],rings[i]
        for j in range(n):
            f=bm.faces.new((a[j-1],a[j],b[j],b[j-1]))
            f.material_index=material(m)
            f.smooth=True


def hoop(p,r,t,m,axes=(X,Y),count=40):
    tube([V(p)+r*(cos(tau*i/count)*axes[0]+sin(tau*i/count)*axes[1]) for i in range(count)],t,m,8,True)


def lathe(profile,m,n=36):
    rings=[]
    for z,r in profile:
        rings.append([bm.verts.new((cos(tau*j/n)*r,sin(tau*j/n)*r,z)) for j in range(n)])
    for a,b in zip(rings,rings[1:]):
        for j in range(n):
            f=bm.faces.new((a[j-1],a[j],b[j],b[j-1]))
            f.material_index=material(m)
            f.smooth=True


def finish(label,bevel=0):
    mesh=bpy.data.meshes.new(label)
    bm.to_mesh(mesh)
    bm.free()
    for m in slots:
        mesh.materials.append(bpy.data.materials[m])
    mesh.update()
    obj=bpy.data.objects.new(label,mesh)
    collection.objects.link(obj)
    obj.location=origin
    if bevel:
        mod=obj.modifiers.new("Edge radius","BEVEL")
        mod.width=bevel
        mod.segments=2
        mod.harden_normals=True
        obj.modifiers.new("Weighted faces","WEIGHTED_NORMAL")
    begin()
    return obj


begin()
for upper in [False,True]:
    group("Condenser • wall" if upper else "Condenser • street",
          (1.515,4.82,2.38) if upper else (1.45,5.885,.646))
    w,h,t=(.86,.52,.355) if upper else (1.01,.92,.418)
    edge=-t/2
    casing="Zinc casing"
    box((0,0,0),(t,w,h),casing)
    finish("Folded casing",.013)
    box((0,0,h/2+.009),(t+.026,w+.02,.029),casing)
    box((0,0,-h/2+.009),(t+.016,w+.018,.031),"Pewter")
    box((edge-.008,w*.414,0),(.021,w*.15,h-.042),casing)
    for sign in [-1,1]:
        box((0,sign*w*.344,-h/2-.022),(t+.069,.065,.044),steel)
        if upper:
            box((.219,sign*w*.344,-.145),(.044,.065,.34),iron)
            rod((.208,sign*w*.344,-.441),(-.132,sign*w*.344,-.283),.017,iron)
        else:
            box((0,sign*w*.344,-h/2-.061),(t+.024,.081,.052),rubber)
    finish("Top seam, access door and feet",.003)
    # A recessed dark disc behind the pitched fan blades and concentric wire guard.
    r=.201 if upper else .352
    p=V((edge-.014,-.073,0))
    rod(p+X*.017,p,r*1.04,rubber,56)
    hoop(p,r*1.045,.011,casing,(Y,Z),64)
    finish("Fan shroud")
    for i in range(5):
        a=tau*i/5
        blade=[]
        for j in range(6):
            f=j/5
            v=p-X*(.004+.008*f)
            for k in [-1,1]:
                theta=a+.48*f+k*(.22+.134*sin(pi*f))
                blade.append(bm.verts.new(v+(Y*cos(theta)+Z*sin(theta))*r*(.14+.79*f)))
            if j:
                face=bm.faces.new((blade[-4],blade[-2],blade[-1],blade[-3]))
                face.material_index=material("Pewter")
    rod(p,p-X*.027,r*.19,iron,32)
    rod(p-X*.027,p-X*.033,r*.077,steel,20)
    rotor=finish("Fan impeller")
    rotor.data.transform(Matrix.Translation(-p))
    rotor.location+=p
    # At street level the wire loops are almost edge-on. Space them far
    # enough apart to avoid a band of subpixel highlights across the hub.
    rings = 12 if upper else 9
    for j in range(1,rings+1):
        radius = r*(.105+.888*j/rings)
        hoop(p-X*.04,radius,.0025 if upper else .004,steel if upper else "Graphite grille",(Y,Z),48)
    for i in range(12):
        d=Y*cos(tau*i/12)+Z*sin(tau*i/12)
        rod(p-X*.044+d*r*.1,p-X*.044+d*r,.0032,iron if upper else "Graphite grille",6)
    finish("Fan safety grille")
    # Folded service panel above the low intake bank on the short end.
    box((0,-w/2-.002,h*.196),(t*.79,.008,h*.416),iron)
    box((0,-w/2-.007,h*.196),(t*.77,.011,h*.405),casing)
    finish("Pressed service door",.003)
    for j in range(5 if upper else 9):
        z=-h*.07-j*.032
        box((-.039,-w/2-.003,z),(t*.55,.008,.019),iron)
        box((-.04,-w/2-.012,z+.009),(t*.58,.031,.009),casing,-.32)
    for x in [edge+.022,-edge-.022]:
        for z in [-h*.41,0,h*.41]:
            rod((x,-w/2,z),(x,-w/2-.009,z),.007,steel,6)
    box((t*.22,-w/2-.015,h*.197),(.09,.008,.092),"Pewter")
    for j in range(6):
        box((t*.22,-w/2-.02,h*.197+.03-j*.012),(.064,.003,.004),cream)
    finish("Cooling slots and service plate",.001)
    for k in range(2):
        x=.067+k*.043
        tube([(x,w/2,-.088),(x,w/2+.067,-.088),(x,w/2+.097,-.119),
              (x,w/2+.097,-.246),(x+.025,w/2+.097,-.279),(.32,w/2+.097,-.279)],.013,"Copper gutter")
        rod((x,w/2,-.088),(x,w/2+.041,-.088),.021,brass,6)
    finish("Refrigerant lines")

for i,m in enumerate([red,yellow]):
    group("Bottle crate • "+m,(1.415,4.856,.112+i*.371))
    box((0,0,.019),(.448,.571,.038),m)
    for s in [-1,1]:
        for z,h in [(.056,.067),(.227,.044),(.346,.046)]:
            box((s*.219,0,z),(.028,.588,h),m)
            box((0,s*.282,z),(.451,.028,h),m)
        for k in [-1,1]:
            box((s*.208,k*.272,.19),(.052,.049,.35),m)
            box((s*.218,k*.211,.286),(.028,.142,.094),m)
            box((k*.167,s*.281,.286),(.106,.028,.094),m)
        for j in range(-2,3):
            box((s*.22,j*.088,.144),(.035,.017,.167),m)
        for j in range(-1,2):
            box((j*.099,s*.282,.149),(.019,.032,.157),m)
    finish("Moulded open sides and handholds",.005)
    for s in [-1,1]:
        for z in [.025,.09,.207,.324,.361]:
            box((s*.236,0,z),(.011,.61,.012),m)
            box((0,s*.297,z),(.48,.015,.012),m)
        for x in [-.159,.159]:
            box((x,s*.297,.142),(.012,.017,.236),m)
    for y in [-.126,0,.126]:
        box((0,y,.102),(.416,.008,.144),m)
    for x in [-.066,.066]:
        box((x,0,.103),(.008,.53,.144),m)
    finish("Stacking lips and partitions",.002)
    for j in range(-1,2):
        for k in range(4):
            if i and (j,k) in [(0,0),(1,1),(-1,3)]:
                continue
            p=V((j*.132,(k-1.5)*.13,.038))
            rod(p,p+.194*Z,.046,"Bottle",18)
            rod(p+.194*Z,p+.235*Z,.046,"Bottle",18,.018)
            rod(p+.235*Z,p+.296*Z,.018,"Bottle",14)
            rod(p+.294*Z,p+.305*Z,.022,"Bottle",14)
    finish("Returnable bottles")

# Preserve the pot names used by garden.py and the original soil height.
garden=scene.collection.children["Props | Garden.001"]
for o in list(garden.objects):
    if o.name.startswith(("Plant pot","Pot lip")):
        bpy.data.objects.remove(o,do_unlink=True)

for i,(x,y) in enumerate([(-1.48,3.08),(-1.45,5.84),(-1.4,7.23),(-1.48,10.38),
                          (1.49,10.8),(1.45,14),(-1.4,15.46),(-1.44,20),(1.42,22),(-.98,28.6)]):
    group("Planter %02d"%(i+1),(x,y,.61))
    if i in (1,3,4,6):
        # Taper the base and turn the lip onto the inside of the opening.
        profile=[(-.516,.15),(-.494,.153),(-.473,.169),(-.087,.197),(-.076,.204),
                 (-.061,.204),(-.052,.199),(-.043,.222),(.044,.222),(.054,.214),
                 (.054,.179),(.024,.176)]
        rings=[]
        for z,r in profile:
            ring=[]
            for j in range(4):
                for k in range(5):
                    a=j*pi/2+k*pi/8
                    ring.append(bm.verts.new(((r-.016)*(1 if j in [0,3] else -1)+.016*cos(a),
                                              (r-.016)*(1 if j in [0,1] else -1)+.016*sin(a),z)))
            rings.append(ring)
        for a,b in zip(rings,rings[1:]):
            for j in range(len(a)):
                face=bm.faces.new((a[j-1],a[j],b[j],b[j-1]))
                face.material_index=material("Cast stone")
        finish("Pot lip",.002)
        box((0,0,.022),(.356,.356,.036),"Loam")
        finish("Square soil bed",.004)
        for s in [-1,1]:
            box((.203*s,0,-.055),(.009,.405,.009),iron)
            box((0,.203*s,-.055),(.405,.009,.009),iron)
        finish("Recessed reveal",.002)
    else:
        m=clay if i in (0,5,7) else "Celadon"
        lathe([(-.516,.127),(-.497,.128),(-.487,.146),(-.451,.153),(-.406,.156),
               (-.226,.19),(-.157,.195),(-.092,.194),(-.082,.184),(-.037,.19),(.018,.19)],m)
        finish("Plant pot")
        lathe([(-.042,.19),(-.038,.206),(-.027,.214),(.027,.214),(.046,.206),(.052,.185),
               (.046,.177),(.016,.175)],m)
        finish("Pot lip")
        for z,r in [(-.137,.196),(-.12,.196),(-.39,.16),(-.372,.164)]:
            hoop((0,0,z),r,.0037,m)
        finish("Wheel-thrown bands")

for i,(x,y,reach) in enumerate([(-1.61,5.69,.44),(-1.49,9.79,.65),(-1.55,15.2,.68),
                             (1.25,4.23,.44),(1.54,6.83,.73),(1.53,12.3,.61),(1.52,16.3,.61)]):
    group("Rainwater %02d"%(i+1),(x,y,0))
    sign=1 if x<0 else -1
    end=2.58 if i==0 else [0,2.7,2.8,2.71,2.71,2.65,2.65][i]
    def pipe(d,h):
        return V((d*sign,0,h))
    # Divert the izakaya outlet around the square fern planter.
    offset=-.169*Y if i==0 else V((0,0,0))
    # Keep the flared outlets above the raised kerb.
    tube([pipe(.182,.17)+offset,pipe(.132,.17)+offset,pipe(.081,.182)+offset,pipe(.032,.217)+offset,
          pipe(.006,.266)+offset,pipe(0,.311)+offset,pipe(0,.72)+offset,pipe(0,.774)+offset*.91,
          pipe(0,.955)+offset*.085,pipe(0,1.008),pipe(0,2.25),pipe(.012,2.306),pipe(.046,2.346),
          pipe(reach-.056,end-.109),pipe(reach-.012,end-.067),pipe(reach,end-.026),pipe(reach,end)],.047,"Pewter",18)
    rod(pipe(reach,end-.068),pipe(reach,end+.026),.059,"Pewter",18,.089)
    finish("Bent zinc downpipe and hopper")
    rod(pipe(.16,.17)+offset,pipe(.191,.17)+offset,.052,"Pewter",18)
    rod(pipe(.19,.17)+offset,pipe(.192,.17)+offset,.043,rubber,18)
    for d in (.16,.19):
        hoop(pipe(d,.17)+offset,.052,.003,steel,(Y,Z),24)
    finish("Outlet ferrule")
    for h in [.37,1.31,2.18]:
        rod(pipe(0,h-.021),pipe(0,h+.021),.054,iron,20)
        for z in [h-.02,h+.02]:
            hoop((0,0,z),.054,.003,"Pewter",count=20)
        for side in [-1,1]:
            span=.464 if i==3 else .174
            box((-(span/2+.005)*sign,.048*side,h),(span,.018,.034),iron)
            if i==3:
                rod((.067,.048*side,h),(.452,.048*side,h-.148),.009,iron)
            rod((0,.053*side,h),(sign*.021,.053*side,h),.008,steel,6)
        clip=finish("Wall clips, flanges and bolts")
        if h<.72:
            clip.location+=offset

for i,(x,y,w) in enumerate([(1.41,6.43,.319),(1.54,7.63,.423),(1.33,12.94,.494),(1.77,16.98,.566)]):
    # Keep the two near cabinets clear of the suspended bowl.
    height = 1.28 if i < 2 else 1.46
    group("Electrical %02d"%(i+1),(x,y,height))
    box((0,0,0),(.171,w,.472),"Pewter")
    box((-.091,0,0),(.021,w-.022,.439),cream)
    box((-.105,0,.079),(.015,.194,.134),iron)
    for k in range(7):
        box((-.109,0,-.067-.018*k),(.018,.181,.009),"Pewter")
    for side in [-1,1]:
        rod((-.117,side*(w/2-.033),.181),(-.095,side*(w/2-.033),.181),.006,steel)
    finish("Breaker cabinet",.004)
    rod((-.111,0,.079),(-.144,0,.079),.058,"Porcelain",24)
    rod((-.144,0,.079),(-.146,0,.079),.046,"Window shade",24)
    rod((-.148,0,.079),(-.148,.023,.106),.003,red)
    finish("Meter and dial")
    for side in [-1,1]:
        for a,b in [(.14-height,-.236),(.236,2.603-height)]:
            rod((0,side*.082,a),(0,side*.082,b),.016,"Pewter")
            for z in [a+.034,b-.034]:
                rod((0,side*.082,z-.02),(0,side*.082,z+.02),.023,iron,8)
    finish("Galvanized conduit")

group("Overhead service",(0,0,0))
for i in range(3):
    y=11+.47*i
    tube([(-1.86+3.83*t,y+.052*sin(pi*t),4.09+.075*i-(2.53-i*.17)*t*(1-t))
          for t in (j/40 for j in range(41))],.009,rubber)
    for s in [-1,1]:
        p=V((1.84*s,y,4.09+.075*i))
        rod(p-X*.12,p+X*.12,.028,iron)
        for k in range(3):
            q=p+X*(k*.026-.026)
            rod(q-X*.006,q+X*.006,.049,"Porcelain",14)
    tube([(1.408+.037*i,4.12+4.18*t,2.59+.049*i-.914*t*(1-t))
          for t in (j/32 for j in range(33))],.008,rubber)
finish("Slack lines and spool insulators")

for i,(x,y,h) in enumerate([(1.12,8.52,2.27),(-1.03,13,2.52),(1.04,15.46,2.36),
                          (1.10,21.13,2.55),(-.98,24,2.68),(1.17,29.03,2.45)]):
    group("Pendant %02d"%(i+1),(x,y,h))
    direction=Y if i==5 else X*(1 if x>0 else -1)
    wall=[.86,1.06,.58,.97,.635,.86][i]
    tube([direction*wall+.38*Z,direction*.091+.38*Z,direction*.039+.368*Z,
          direction*.009+.334*Z,.291*Z,.166*Z],.017,iron,12)
    rod(direction*wall+.38*Z,direction*(wall-.038)+.38*Z,.085,iron,24)
    rod((0,0,.117),(0,0,.219),.043,iron,24)
    for z in [.176,.19,.207]:
        hoop((0,0,z),.044,.003,brass)
    finish("Bent arm and lampholder")
    lathe([(.002,.222),(.009,.225),(.024,.198),(.056,.146),(.095,.106),(.139,.086),(.156,.063),(.157,.038)],"Celadon")
    lathe([(.15,.038),(.146,.061),(.13,.08),(.092,.099),(.05,.139),(.018,.194),(.002,.222)],"Porcelain")
    hoop((0,0,.003),.223,.006,iron)
    finish("Enamel bell shade")
    lathe([(-.071,.001),(-.065,.024),(-.042,.048),(-.011,.053),(.018,.046),(.047,.031),(.096,.024)],"Lamp")
    finish("Frosted bulb")

for i,(x,y,m) in enumerate([(-1,18,"Ice"),(1,23,"Honey")]):
    group("Shop lightbox %02d"%(i+1),(x,y,.50))
    box((0,0,0),(.392,.147,.74),iron)
    box((0,-.077,0),(.332,.018,.663),m)
    for sign in [-1,1]:
        box((sign*.18,-.086,0),(.025,.022,.71),"Pewter")
        box((sign*.155,0,-.38),(.034,.064,.111),iron)
        box((sign*.155,0,-.446),(.052,.37,.036),iron)
        for side in [-1,1]:
            rod((sign*.155,side*.132,-.448),(sign*.155,side*.132,-.491),.022,rubber)
    box((0,0,.373),(.428,.21,.033),iron)
    box((0,-.092,-.198),(.34,.012,.017),iron)
    finish("Illuminated sign and feet",.005)
    # A rising sun with three waves, cut against the luminous panel.
    rod((0,-.091,.127),(0,-.098,.127),.095,iron,32)
    for k in range(3):
        tube([(t,-.098,.02-.065*k+.024*sin(t*28)) for t in ((j-12)*.012 for j in range(25))],.012,iron)
    for k in range(5):
        box(((k-2)*.053,-.094,-.268),(.025,.01,.054),iron)
    finish("Sun and wave motif")
    tube([(-.093,0,.375),(-.093,0,.425),(-.079,0,.45),(.079,0,.45),(.093,0,.425),(.093,0,.375)],.009,steel)
    finish("Carrying handle")

group("Rear passage light",(-1.06,34.41,1.48))
box((0,0,0),(.47,.12,1.24),"Honey")
for i in range(6):
    box((0,-.076,i*.25-.625),(.495,.05,.028),"Heartwood")
for i in range(3):
    box((i*.228-.228,-.076,0),(.031,.057,1.291),"Heartwood")
box((0,-.062,.686),(.62,.27,.078),"Roof clay",.17)
finish("Transom and hood",.004)

for side in [-1,1]:
    group("Drainage • "+("east" if side==1 else "west"),(side*1.126,0,0))
    for j in range(26):
        y=4+j
        for sign in [-1,1]:
            box((.052*sign,y,-.004),(.018,.992,.009),"Channel iron")
            box((0,y+.474*sign,-.004),(.093,.044,.009),"Channel iron")
            rod((0,y+.474*sign,-.0001),(0,y+.474*sign,.002),.009,"Pewter",6)
        for k in range(19):
            box((0,y+(k-9)*.047,-.004),(.09,.017,.009),"Channel iron")
        if j%4==3 or j==25:
            finish("Slotted storm drain")
print("Fittings",len(root.children),len(root.all_objects))

