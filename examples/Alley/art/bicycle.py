"""Build the alley's step-through bicycle in metres. Run in Blender before export.py."""
import bpy
from math import sin, cos, pi, tau
from mathutils import Vector as V, Matrix

scene = bpy.context.scene
assert scene.name == "Izakaya | Night"
root = scene.collection.children["Props | Delivery bicycle.001"]
for item in list(root.all_objects):
    bpy.data.objects.remove(item, do_unlink=True)
for old in list(root.children):
    bpy.data.collections.remove(old)

# Local X points towards the drive side, Y runs from the fork to the rear hub.
X, Y, Z = V((1,0,0)), V((0,1,0)), V((0,0,1))
front = V((0,0,.35))
rear = V((0,1.12,.35))
bb = V((0,.635,.296))
seat = V((0,.79,.836))
head = V((0,.143,.79))
axis = V((0,.274,.962)).normalized()
pose = Matrix.Translation((-.865,6.535,.0005)) @ Matrix.Rotation(-.30,4,'Z') @ Matrix.Rotation(-.052,4,'Y')
turn = Matrix.Translation(head) @ Matrix.Rotation(-.115,4,axis) @ Matrix.Translation(-head)
paint, nickel, alloy, rubber, hide, trim, black = (
    "Oxblood enamel", "Polished nickel", "Satin alloy", "Tyre rubber", "Chestnut hide", "Coachline", "Gunmetal")
finishes = {
    paint: ((.165,.019,.035),.355,.24),
    nickel: ((.43,.43,.415),.295,.92),
    alloy: ((.34,.35,.37),.405,.83),
    rubber: ((.014,.012,.014),.61,0),
    hide: ((.081,.027,.014),.45,0),
    trim: ((.79,.525,.197),.36,.62),
    black: ((.052,.049,.054),.39,.68),
    "Basket wire": ((.415,.315,.207),.345,.72),
    "Sidewall": ((.192,.134,.081),.54,0),
    "Ruby reflector": ((.64,.006,.003),.18,.21),
    "Amber reflector": ((.97,.265,.009),.21,.18),
    "Headlight glass": ((.71,.66,.5),.18,.28),
}
for name,(color,rough,metal) in finishes.items():
    m = bpy.data.materials.get(name) or bpy.data.materials.new(name)
    m.use_nodes = True
    m.diffuse_color = (*color,1)
    bsdf = next(n for n in m.node_tree.nodes if n.type == 'BSDF_PRINCIPLED')
    bsdf.inputs["Base Color"].default_value = (*color,1)
    bsdf.inputs["Roughness"].default_value = rough
    bsdf.inputs["Metallic"].default_value = metal


def group(name, steer=False):
    global collection, transform
    collection = bpy.data.collections.new("Cycle | "+name)
    root.children.link(collection)
    transform = pose @ turn if steer else pose


def begin():
    global vertices, faces, materials, slots, flat
    vertices, faces, materials, slots, flat = [], [], [], [], []


def face(indices, material, smooth=True):
    if material not in materials:
        materials.append(material)
    faces.append(indices)
    slots.append(materials.index(material))
    flat.append(smooth)


def finish(name, pivot, bevel=0):
    mesh = bpy.data.meshes.new(name)
    mesh.from_pydata([v-V(pivot) for v in vertices], [], faces)
    for material in materials:
        mesh.materials.append(bpy.data.materials[material])
    mesh.polygons.foreach_set("material_index",slots)
    mesh.polygons.foreach_set("use_smooth",flat)
    mesh.update()
    obj = bpy.data.objects.new(name,mesh)
    collection.objects.link(obj)
    obj.matrix_world = transform @ Matrix.Translation(pivot)
    if bevel:
        mod = obj.modifiers.new("Rounded edges","BEVEL")
        mod.width,mod.segments,mod.harden_normals = bevel,3,True
        obj.modifiers.new("Face normals","WEIGHTED_NORMAL")
    begin()
    return obj


def tube(path, radius, material, count=10, loop=False):
    pts = list(map(V,path))
    start = len(vertices)
    for i,p in enumerate(pts):
        d = (pts[(i+1)%len(pts) if loop else min(i+1,len(pts)-1)]-
             pts[i-1 if loop or i else 0]).normalized()
        if not i:
            u = d.orthogonal().normalized()
        else:
            u = (u-d*u.dot(d)).normalized()
        v = d.cross(u)
        r = radius[i] if isinstance(radius,list) else radius
        for j in range(count):
            angle = tau*j/count
            vertices.append(p+r*(u*cos(angle)+v*sin(angle)))
    for i in range(len(pts) if loop else len(pts)-1):
        a,b = start+i*count,start+((i+1)%len(pts))*count
        for j in range(count):
            k = (j+1)%count
            face((a+j,a+k,b+k,b+j),material)
    if not loop:
        face(tuple(reversed(range(start,start+count))),material,False)
        face(tuple(range(len(vertices)-count,len(vertices))),material,False)


def rod(a,b,r,m=nickel,n=12):
    tube([a,b],r,m,n)


def curve(points,r,m,n=12,steps=6):
    pts = list(map(V,points))
    path=[]
    for i,(a,b) in enumerate(zip(pts,pts[1:])):
        da = (b-pts[max(i-1,0)])*.48
        db = (pts[min(i+2,len(pts)-1)]-a)*.48
        for j in range(steps):
            t=j/steps
            path.append(a.lerp(b,t*t*(3-2*t))+da*t*(1-t)**2-db*t*t*(1-t))
    tube(path+[pts[-1]],r,m,n)


def hoop(p,r,w,m,plane=(Y,Z),n=96,sides=8):
    tube([p+r*(plane[0]*cos(tau*i/n)+plane[1]*sin(tau*i/n)) for i in range(n)],w,m,sides,True)


def box(p,size,m):
    start=len(vertices)
    vertices.extend(V(p)+V((x*size[0],y*size[1],z*size[2]))*.5
                    for z in (-1,1) for y in (-1,1) for x in (-1,1))
    for f in [(0,2,3,1),(4,5,7,6),(0,1,5,4),(1,3,7,5),(3,2,6,7),(2,0,4,6)]:
        face(tuple(start+i for i in f),m,False)


def wheel_point(p,a,r):
    return p+r*(Y*cos(a)+Z*sin(a))


begin()
for p,label in [(front,"Front"),(rear,"Rear")]:
    group(label+" wheel",p==front)
    hoop(p,.328,.022,rubber,n=112,sides=20)
    for sign in (-1,1):
        hoop(p+sign*X*.0175,.316,.0032,"Sidewall",n=112)
        hoop(p+sign*X*.021,.33,.001,rubber,n=112)
        hoop(p+sign*X*.009,.348,.00165,rubber,n=112)
        for i in range(92):
            a=tau*i/92
            rod(wheel_point(p,a,.3496),wheel_point(p,a+.016*sign,.345)+sign*X*.013,
                .00115,rubber,5)
    tyre = finish(label+" • tread and casings",p)
    hoop(p,.302,.0105,alloy,n=112,sides=12)
    for s in (-1,1):
        hoop(p+X*s*.009,.306,.0026,nickel,n=112)
        hoop(p+X*s*.009,.298,.0021,black,n=112)
    rod(p-X*.044,p+X*.044,.021 if p==rear else .014,alloy,24)
    rod(p-X*.079,p+X*.079,.005,black)
    for s in (-1,1):
        rod(p+X*s*.031,p+X*s*.036,.027,nickel,24)
        rod(p+X*s*.039,p+X*s*.051,.012,black)
        rod(p+X*s*.061,p+X*s*.069,.013,nickel,6)
    finish(label+" • rim and hub",p)
    for i in range(36):
        a=tau*i/36
        sign=(-1)**i
        b=a+(-1)**(i//2)*tau*5/36
        start=wheel_point(p+sign*.035*X,b,.023)
        end=wheel_point(p,a,.297)
        rod(start,end,.00115,nickel,6)
        rod(end.lerp(start,.047),end,.0023,alloy,7)
    a=.46 if p==rear else 2.71
    rod(wheel_point(p,a,.292),wheel_point(p,a,.263),.003,nickel)
    rod(wheel_point(p,a,.263),wheel_point(p,a,.256),.004,rubber)
    finish(label+" • crossed spokes and valve",p)
    # The tyre is the wheel's parent. Rotate its local X to spin the assembly.
    bpy.context.view_layer.update()
    for part in collection.objects:
        if part != tyre:
            part.parent = tyre
            part.matrix_parent_inverse = tyre.matrix_world.inverted()

group("Step-through frame")
rod(bb,seat,.0165,paint,20)
rod(head-axis*.025,head+axis*.148,.024,paint,24)
curve([head,(0,.275,.479),(0,.39,.353),(0,.507,.315),bb],.023,paint,20)
curve([head+axis*.097,(0,.282,.627),(0,.442,.512),(0,.621,.468),(0,.687,.473)],.014,paint,18)
rod((0,.435,.346),(0,.435,.52),.009,paint)
rod(bb-.061*X,bb+.061*X,.026,black,24)
finish("Brazed low-step frame",bb)
for s in (-1,1):
    curve([bb+X*s*.027,(s*.043,.75,.302),(s*.058,.98,.327),rear+X*s*.055],.0095,paint)
    curve([(s*.012,.773,.778),(s*.043,.874,.682),(s*.054,1.025,.485),rear+X*s*.055],.008,paint)
    rod(rear+X*s*.05,rear+X*s*.061,.023,paint)
rod((-.041,.847,.71),(.041,.847,.71),.0075,paint)
finish("Chainstays and seatstays",rear)
for t in [-.025,-.008,.124,.149]:
    rod(head+axis*t,head+axis*(t+.006),.026,trim,24)
for s in (-1,1):
    curve([(s*.016,.176,.676),(s*.023,.275,.479),(s*.023,.39,.353),(s*.022,.507,.315)],.00135,trim,6)
finish("Head badge bands and coachlines",head)

group("Fork and steering",True)
crown=head-axis*.049
rod(crown-.047*X,crown+.047*X,.019,nickel,20)
for s in (-1,1):
    curve([crown+X*s*.037,(s*.05,.083,.568),(s*.053,.052,.418),front+X*s*.054],.012,paint,16)
    rod(front+X*s*.05,front+X*s*.061,.016,nickel)
rod(crown,head,.017,alloy)
finish("Raked fork and crown",crown)

# A quill stem and swept-back city bars.
quill=head+axis*.293
bar=V((0,.121,1.083))
rod(head+axis*.15,quill,.0125,nickel,20)
rod(head+axis*.15,head+axis*.177,.0215,black,8)
rod(quill,bar,.013,nickel)
rod(bar-.022*X,bar+.022*X,.019,alloy,24)
rod(quill,quill+.01*Z,.008,black,6)
for s in (-1,1):
    curve([bar,(s*.117,.12,1.085),(s*.184,.147,1.13),(s*.236,.218,1.153),
           (s*.286,.333,1.159)],.0116,nickel,18)
finish("Swept bars and quill stem",bar)
for s in (-1,1):
    a=V((s*.238,.222,1.153))
    b=V((s*.288,.338,1.159))
    d=(b-a).normalized()
    tube([a,a+.008*d,b-.012*d,b],[.014,.017,.019,.016],hide,20)
    for k in range(10):
        p=a.lerp(b,(k+1)/11)
        rod(p,p+.002*d,.0178+.00016*k,hide,16)
    rod(a-.006*d,a+.002*d,.018,nickel,20)
    rod(b,b+.006*d,.015,trim,16)
    rod(a-.019*d,a-.008*d,.0155,black,18)
    pivot=a+V((s*.028,-.043,-.021))
    rod(a-.012*d,pivot,.008,alloy)
    rod(pivot-Z*.008,pivot+Z*.009,.007,black,8)
    curve([pivot,pivot+V((s*.029,.017,-.015)),b+V((s*.051,-.046,-.036)),
           b+V((s*.055,-.03,-.034))],.0053,nickel)
    finish(("Right" if s>0 else "Left")+" grip and brake lever",a)
    cable=[pivot,(s*.195,.067,1.065),(s*.091,.052,.995),(s*.047,.096,.908)]
    if s>0:
        cable.extend([(.039,.133,.775),(.029,.119,.74)])
    else:
        cable.extend([(-.036,.281,.655),(-.029,.469,.537),(-.028,.721,.51),
                      (-.036,.786,.663),(-.025,.87,.667)])
    curve(cable,.0027,rubber,8)
    finish("Brake housing",pivot)
bell=V((-.192,.143,1.168))
rod(bell-.04*Z,bell,.007,black)
for i in range(6):
    rod(bell+Z*i*.0035,bell+Z*(i+1)*.0035,.026*(1-(i/6)**2)**.5,trim,24)
rod(bell+.02*Z,bell+.024*Z,.006,nickel)
rod(bell,bell+V((-.015,.04,.003)),.004,black)
finish("Thumb bell",bell)

for p,label in [(front,"Front"),(rear,"Rear")]:
    group(label+" mudguard",p==front)
    # Rolled edges along a shallow curved sheet, clear of the 44 mm tyres.
    start,end=((-7,136) if p==front else (-22,158))
    a0,a1=start*pi/180,end*pi/180
    for i in range(65):
        a=a0+(a1-a0)*i/64
        for k in range(11):
            t=(k-5)*.242
            vertices.append(wheel_point(p+X*.032*sin(t),a,.338+.032*cos(t)))
            if k*i:
                j=len(vertices)-1
                face((j-12,j-11,j,j-1),paint)
    for s in (-1,1):
        tube([wheel_point(p+s*X*.030,a0+(a1-a0)*i/64,.35) for i in range(65)],.0024,nickel,7)
        for degrees in ([24] if p==front else [8,42]):
            rod(p+X*s*.06,wheel_point(p+X*s*.027,degrees*pi/180,.356),.0027,alloy)
    finish(label+" • flared fender and stays",p)
    a=1.27 if p==front else 2.26
    pivot=wheel_point(p,a,.389)
    for s in (-1,1):
        pad=wheel_point(p+s*X*.017,a,.302)
        rod(pad-Y*.018,pad+Y*.018,.006,rubber)
        curve([pivot, pivot+X*.042*s, pad+X*.015*s,pad],.0055,alloy)
    rod(pivot-.012*Y,pivot+.012*Y,.009,black,6)
    finish(label+" caliper",pivot)

group("Saddle and springs")
post=(seat-bb).normalized()
rod(seat-.016*post,seat+.076*post,.013,nickel,18)
rod(seat-.025*post,seat,.020,black,18)
rod(seat-.027*X,seat+.027*X,.006,nickel,6)
saddle=V((0,.791,.957))
for s in (-1,1):
    curve([(s*.022,.693,.953),(s*.022,.767,.9),(s*.052,.852,.898)],.0045,alloy)
    tube([V((s*.052+.014*cos(.38*k),.852+.014*sin(.38*k),.898+.00054*k))
          for k in range(76)],.0026,nickel,6)
finish("Seatpost, rails and suspension coils",seat)
sections=[(-.159,.006,.007,.004),(-.145,.025,.014,.003),(-.113,.028,.017,0),
          (-.052,.042,.022,-.007),(.014,.081,.028,-.006),(.064,.094,.035,0),
          (.099,.086,.034,.006),(.119,.059,.026,.008),(.127,.008,.009,.009)]
for i,(y,w,h,z) in enumerate(sections):
    for k in range(24):
        a=tau*k/24
        vertices.append(saddle+V((w*cos(a),y,h*sin(a)+z)))
    if i:
        for j in range(24):
            k=(j+1)%24
            a=24*(i-1)
            face((a+j,a+j+24,a+k+24,a+k),hide)
face(tuple(range(24)),hide)
face(tuple(reversed(range(len(vertices)-24,len(vertices)))),hide)
leather=finish("Shaped leather saddle",saddle)
leather.modifiers.new("Soft leather","SUBSURF").levels=2
for s in (-1,1):
    curve([saddle+V((s*w,y,z)) for y,w,h,z in sections],.0018,black,7)
    for y,w,h,z in sections[4:7]:
        p=saddle+V((s*w*.86,y,z+h*.5))
        rod(p,p+Z*.0035,.004,trim)
finish("Piping and saddle rivets",saddle)

group("Transmission")
drive=.047
ring=bb+X*drive
cog=rear+X*drive
for p,r,n in [(ring,.089,44),(cog,.039,19)]:
    hoop(p,r-.004,.006,black)
    hoop(p+X*.003,r-.009,.003,nickel)
    for i in range(n):
        a=tau*i/n
        rod(wheel_point(p,a,r-.003),wheel_point(p,a,r+.004),.003,alloy,6)
    for k in range(5):
        a=tau*k/5
        rod(p,wheel_point(p,a,r-.006),.008,black)
        if p==ring:
            q=wheel_point(p,a,.071)
            rod(q,q+.01*X,.0045,nickel,6)
finish("Chainring and rear sprocket",ring)
alpha=pi/2-.105
outline=[wheel_point(cog,alpha-i*alpha/18,.043) for i in range(36)]
outline.extend(wheel_point(ring,-alpha-i*(tau-2*alpha)/44,.093) for i in range(45))
tube(outline,.004,black,7,True)
for a,b in [(outline[-1],outline[0]),(outline[36],outline[35])]:
    for j in range(37):
        p=a.lerp(b,j/37)
        rod(p-.005*X,p+.005*X,.0021,alloy,5)
finish("Roller chain",ring)
for s in (-1,1):
    base=bb+X*s*.061
    pedal=base+V((0,-.139*s,-.088*s))
    rod(base,pedal,.011,alloy)
    rod(base-X*.011,base+X*.011,.016,nickel,8)
    rod(pedal,pedal+X*s*.112,.006,nickel)
    finish("Forged crank",base)
    center=pedal+X*s*.064
    for k in (-1,1):
        box(center+k*.028*Y,(.102,.017,.024),rubber)
        box(center+k*.037*Y,(.064,.003,.012),"Amber reflector")
        box(center+k*.044*X,(.009,.069,.014),alloy)
    finish("Platform pedal",center,.002)

group("Front carrier",True)
basket=V((0,-.139,.786))
wire="Basket wire"


def corner(u,v,t):
    return basket+V((u*(.174+.059*t),v*(.112+.049*t)-.021*t,.239*t))


def rim(t,r):
    a=corner(-1,-1,t)
    b=corner(1,1,t)
    path=[]
    for j in range(4):
        x=b.x-.031 if j in (0,3) else a.x+.031
        y=b.y-.031 if j<2 else a.y+.031
        for k in range(7):
            angle=pi*.5*(j+k/6)
            path.append(V((x+.031*cos(angle),y+.031*sin(angle),a.z)))
    tube(path,r,wire,8,True)


for t in [0,.28,.59,.9,1]:
    rim(t,.0063 if t in (0,1) else .0025)
finish("Basket • rolled rails",basket)
for s in (-1,1):
    for i in range(-6,7):
        x=i*.137
        rod(corner(x,s,0),corner(x,s,1),.00245,wire,6)
    for i in range(-3,4):
        y=i*.24
        rod(corner(s,y,0),corner(s,y,1),.00245,wire,6)
    for k in (-1,1):
        rod(corner(.941*s,.912*k,0),corner(.962*s,.937*k,1),.003,wire)
for i in range(-6,7):
    rod(corner(.137*i,-1,0),corner(.137*i,1,0),.002,wire,6)
for i in range(-3,4):
    rod(corner(-1,.24*i,0),corner(1,.24*i,0),.002,wire,6)
finish("Basket • tapered wire mesh",basket)
for s in (-1,1):
    curve([front+s*.062*X,(s*.068,-.132,.656),(s*.071,-.175,.765),(s*.071,-.167,.781),
           (s*.071,-.022,.781)],.005,alloy)
    rod((s*.062,-.018,.937),(0,.184,.959),.0055,black)
    rod((s*.062,-.023,.926),(s*.062,-.001,.926),.007,nickel,6)
box((0,-.014,.926),(.163,.008,.053),black)
finish("Axle struts and basket clamp",basket)
lamp=V((.097,-.21,.705))
rod(lamp,basket+X*.09,.005,alloy)
tube([lamp+Y*t for t in [-.062,-.052,.008,.038,.053]],[.038,.044,.043,.028,.009],black,24)
hoop(lamp-.062*Y,.039,.005,nickel,(X,Z),40)
rod(lamp-.066*Y,lamp-.063*Y,.035,"Headlight glass",32)
finish("Dynamo lamp",lamp)
# The stamped badge is clamped through the basket wires, just under the rolled lip.
badge=corner(0,-1,.76)-Y*.006
box(badge,(.106,.007,.048),black)
box(badge-Y*.004,(.098,.004,.041),hide)
finish("Basket • leather badge",badge,.002)
for s in (-1,1):
    p=badge+s*X*.041
    rod(p+.009*Y,p-.009*Y,.0036,trim,10)
    for k in range(7):
        x=s*(.159+.0055*k)
        p=corner(x/.233,-1,1)
        hoop(p,.0066,.00175,hide,(Y,Z),16,6)
hoop(badge-.007*Y,.015,.0013,trim,(X,Z),28,6)
for i in range(5):
    a=tau*i/5
    p=badge+.008*(X*sin(a)+Z*cos(a))
    rod(p-.006*Y,p-.008*Y,.0041,trim,10)
finish("Basket • crest, rivets and rim lashings",badge)
# Ribbed glass and two screws recessed into the lamp bezel.
for i in range(-5,6):
    p=lamp-.066*Y+i*.0057*X
    dz=(.034**2-(i*.0057)**2)**.5
    rod(p-Z*dz,p+Z*dz,.00115,"Headlight glass",6)
for s in (-1,1):
    p=lamp+s*.039*X
    rod(p-.064*Y,p-.069*Y,.0038,alloy,8)
finish("Dynamo • fluted lens and bezel screws",lamp)

group("Luggage carrier")
rack=V((0,1.168,.792))
for s in (-1,1):
    curve([(s*.016,.774,.777),(s*.064,.976,.792),(s*.064,1.159,.792),
           (s*.064,1.344,.792),(s*.059,1.365,.792),(0,1.37,.792)],.006,nickel)
    for y in [1.029,1.326]:
        rod(rear+X*s*.066,(s*.062,y,.789),.005,alloy)
    rod((s*.029,1.013,.813),(s*.029,1.327,.807),.003,black)
    tube([V((s*(.026+.00068*k),1.012+.011*cos(k*.55),.802+.011*sin(k*.55))) for k in range(43)],
         .0018,nickel,6)
for y in [1.011,1.118,1.225,1.326]:
    rod((-.064,y,.792),(.064,y,.792),.0045,alloy)
rod((-.044,.774,.777),(.044,.774,.777),.0075,black)
for s in (-1,1):
    rod((s*.032,.774,.777),(s*.042,.774,.777),.011,nickel,6)
rod((-.029,1.327,.807),(.029,1.327,.807),.003,black)
finish("Rear rack and sprung clip",rack)
# A loop of rubber-coated cable with a brass lock across the rack.
for j in range(3):
    hoop(rack+Z*(.029+j*.009),.083,.0044,rubber,(X,Y),48)
lock=rack+X*.078+Z*.038
rod(lock-.038*Y,lock+.031*Y,.016,black,16)
rod(lock-.04*Y,lock-.031*Y,.014,trim,16)
for j in range(4):
    hoop(lock+Y*(.009*j-.017),.016,.0018,alloy,(X,Z),20)
finish("Coiled cable lock and combination barrel",rack)
box((0,1.363,.766),(.112,.019,.057),black)
box((0,1.377,.766),(.09,.014,.036),"Ruby reflector")
finish("Tail reflector",rack,.005)
stand=V((-.048,.776,.31))
rod(stand,stand+.10*X,.014,black)
curve([stand,(-.138,.847,.156),(-.222,.929,.022),(-.247,.941,.022)],.0085,alloy)
rod((-.221,.927,.022),(-.255,.945,.024),.011,rubber)
finish("Kickstand",stand)
print("Bicycle parts:",len(root.all_objects))

