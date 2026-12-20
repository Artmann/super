"""Rebuild the four paper lanterns in the night scene before running export.py."""
import bpy
import numpy as np
from math import sin, cos, pi, tau, atan2
from mathutils import Vector
from pathlib import Path

scene = bpy.context.scene
assert scene.name == "Izakaya | Night"
folder = Path(bpy.data.filepath).parent.parent / "content" / "lanterns"
folder.mkdir(exist_ok=True)
name = "Night | Paper lanterns"
group = scene.collection.children.get(name)
if group:
    for obj in list(group.objects):
        bpy.data.objects.remove(obj, do_unlink=True)
else:
    group = bpy.data.collections.new(name)
    scene.collection.children.link(group)
    for obj in list(scene.objects):
        if obj.name.split(".")[0] in {"Lantern", "Hanger", "Cap", "Base", "Paper lantern", "End cap", "Cord"}:
            bpy.data.objects.remove(obj, do_unlink=True)

# Hand-lettered brush paths in a 100-unit square. Third coordinate is brush radius.
characters = [
    [ # 居
        [(19,10,3),(24,17,5),(21,54,4),(16,72,4),(6,88,1)],
        [(20,14,3),(75,8,5),(83,11,5),(77,30,4)],
        [(23,33,3),(78,29,4)], [(25,53,3),(87,46,5),(94,48,1)],
        [(55,36,5),(54,64,4)], [(34,66,4),(38,94,4)],
        [(36,67,3),(78,62,5),(82,65,4),(77,92,5)],
        [(38,89,3),(76,86,4)]],
    [ # 酒
        [(10,12,2),(22,18,5)], [(5,37,2),(17,42,5)],
        [(6,78,2),(14,84,5),(27,54,1)],
        [(31,16,3),(85,9,5),(94,11,1)],
        [(48,15,4),(48,42,4),(45,51,3),(37,59,1)],
        [(66,13,4),(65,47,4),(69,51,3),(80,50,3)],
        [(30,32,4),(32,93,4)], [(31,33,3),(83,27,5),(88,30,4),(86,87,5),(82,94,2)],
        [(33,68,3),(84,63,3)], [(32,88,3),(85,84,4)]],
    [ # 屋
        [(18,10,3),(22,18,5),(20,57,4),(15,74,4),(5,89,1)],
        [(21,14,3),(77,8,5),(82,10,4),(79,25,4)], [(23,29,3),(78,25,3)],
        [(27,42,3),(86,37,4)], [(48,41,4),(33,60,3),(75,53,2)],
        [(66,46,1),(82,57,4)], [(55,59,4),(54,87,4)],
        [(32,75,3),(78,69,4)], [(21,92,3),(84,86,5),(94,88,1)]],
]


def lettering(x, y, glyph):
    distance = np.full(x.shape, 100, dtype=np.float32)
    for stroke in glyph:
        for (a,b,r),(c,d,s) in zip(stroke,stroke[1:]):
            t = np.clip(((x-a)*(c-a)+(y-b)*(d-b))/((c-a)**2+(d-b)**2),0,1)
            dist = np.hypot(x-a-t*(c-a),y-b-t*(d-b)) - 1.24*(r+t*(s-r))
            distance = np.minimum(distance, dist)
    return np.clip(.5-distance,0,1)


def paper(label, color, ribs, red):
    # The paper itself emits. Bamboo hoops interrupt the light from the core.
    w,h = 2048,1024
    rng = np.random.default_rng(ribs)
    v,u = np.mgrid[0:h,0:w].astype(np.float32)
    u = (u+.5)/w
    v = (v+.5)/h
    def noise(cols,rows):
        grid = rng.normal(size=(rows+1,cols+1)).astype(np.float32)
        grid[:,-1] = grid[:,0]
        x,y = u*cols,v*rows
        i,j = x.astype(int),y.astype(int)
        a,b = x-i,y-j
        return ((1-a)*((1-b)*grid[j,i]+b*grid[j+1,i])+
                a*((1-b)*grid[j,i+1]+b*grid[j+1,i+1])).astype(np.float32)

    fibre = .045*noise(140,310)+.048*noise(480,240)+.023*noise(19,14)
    phase = ribs*v+.025*np.sin(3*tau*u+4*v)
    distance = np.abs(phase-np.round(phase))
    core = .21+.71*np.sin(pi*v)**.94
    if red:
        core = (.12+.84*np.sin(pi*v)**2)*(.51+.49*np.cos(tau*u)**6)
    glow = core*(1-.60*np.exp(-(distance/.127)**2))*(1+fibre)
    # Paint the reverse too. Restrict stroke evaluation to the printed panels.
    for center in (.5,0,1):
        for i in ([1] if red else [0,1,2]):
            dx,dy = (.11,.18) if red else (.074,.109)
            cy = .5+(1-i)*.213
            section = np.s_[int((cy-dy)*h):int((cy+dy)*h),max(0,int((center-dx)*w)):int((center+dx)*w)]
            x = 50+50*(u[section]-center)/dx
            y = 50+50*(cy-v[section])/dy
            ink = lettering(x+fibre[section]*3,y+fibre[section]*3,characters[i])
            glow[section] *= 1-.998*ink
    img = bpy.data.images.new(label, width=w, height=h, alpha=False)
    pixels = np.ones((h,w,4),dtype=np.float32)
    linear = np.clip(glow[:,:,None],0,1)
    pixels[:,:,:3] = np.where(linear < .0031308,12.92*linear,1.055*linear**(1/2.4)-.055)
    img.pixels.foreach_set(pixels.ravel())
    img.file_format = "PNG"
    img.filepath_raw = str(folder/(label+".png"))
    img.save()
    img.pack()
    m = bpy.data.materials.get(label) or bpy.data.materials.new(label)
    m.use_nodes = True
    tree = m.node_tree
    tree.nodes.clear()
    tex = tree.nodes.new("ShaderNodeTexImage")
    tex.image = img
    tex.location=(-580,0)
    mix = tree.nodes.new("ShaderNodeMixRGB")
    mix.blend_type = "MULTIPLY"
    mix.inputs[0].default_value=1
    mix.inputs[2].default_value=(*color,1)
    mix.location=(-330,0)
    lit = tree.nodes.new("ShaderNodeEmission")
    lit.inputs["Strength"].default_value=3.6
    out = tree.nodes.new("ShaderNodeOutputMaterial")
    out.location=(240,0)
    tree.links.new(tex.outputs[0],mix.inputs[1])
    tree.links.new(mix.outputs[0],lit.inputs[0])
    tree.links.new(lit.outputs[0],out.inputs[0])
    return m


ivory = paper("Chochin", (1,.335,.064), 32, False)
scarlet = paper("Akane", (1,.038,.009), 26, True)
iron = bpy.data.materials["Black iron"]
brass = bpy.data.materials["Aged brass"]

def mesh_part(label, verts, faces, mat, smooth=True):
    mesh = bpy.data.meshes.new(label)
    mesh.from_pydata(verts,[],faces)
    mesh.materials.append(mat)
    if smooth:
        mesh.polygons.foreach_set("use_smooth",[True]*len(faces))
    obj = bpy.data.objects.new(label,mesh)
    obj.location = origin
    group.objects.link(obj)
    return mesh


def lathe(label, profile, mat, shade=False):
    verts,faces,coords = [],[],[]
    n = 72 if shade else 40
    for j,(z,r) in enumerate(profile):
        for i in range(n):
            angle = facing+tau*(i/n-.5)
            # Slightly uneven hoop tension and a pair of shallow dents in the paper.
            radius = r
            if shade:
                v = j/(len(profile)-1)
                radius += sin(pi*v)**2 * (.0013*sin(7*angle+z*13+y) + .0007*cos(11*angle-z*22))
                for a,t in [(facing+.87,.28),(facing-1.09,.68)]:
                    radius -= .0045*max(0,1-((angle-a)/.33)**2-((v-t)/.125)**2)**2
            verts.append((radius*cos(angle),radius*sin(angle),z))
            if j:
                a = (j-1)*n+i
                b = (j-1)*n+(i+1)%n
                faces.append((a,b,b+n,a+n))
                coords.extend([(i/n,(j-1)/(len(profile)-1)),((i+1)/n,(j-1)/(len(profile)-1)),
                               ((i+1)/n,j/(len(profile)-1)),(i/n,j/(len(profile)-1))])
    if not shade:
        faces.extend([tuple(reversed(range(n))),tuple(range(len(verts)-n,len(verts)))])
    mesh = mesh_part(label,verts,faces,mat,shade)
    if shade:
        uv = mesh.uv_layers.new(name="Paper wrap")
        uv.data.foreach_set("uv",[v for pair in coords for v in pair])


def wire(label,path,r,mat):
    points = list(map(Vector,path))
    verts,faces = [],[]
    for i,p in enumerate(points):
        axis=(points[min(i+1,len(points)-1)]-points[max(0,i-1)]).normalized()
        if not i:
            u=axis.orthogonal().normalized()
        else:
            u=(u-axis*u.dot(axis)).normalized()
        v=axis.cross(u)
        for k in range(8):
            verts.append(p+r*(u*cos(tau*k/8)+v*sin(tau*k/8)))
            if i:
                a=(i-1)*8+k
                b=(i-1)*8+(k+1)%8
                faces.append((a,b,b+8,a+8))
    mesh_part(label,verts,faces,mat)


for x,y,z,r,h,ceiling,red in [
    (-1.46,3.528,1.92,.166,.49,2.77,False),
    (-1.01,6.25,2.12,.196,.705,2.65,False),
    (-.89,9.3,2.08,.188,.567,2.65,True),
    (-.715,12.2,2.035,.184,.533,2.79,True),
]:
    origin = Vector((x,y,z))
    facing = atan2(.65-y,.32-x)
    ribs = 26 if red else 32
    profile=[]
    for j in range(6*ribs+1):
        t = j/(6*ribs)
        shoulder = min(1,max(0,(abs(t-.5)-.286)/.214))
        radius = r*(.972+.028*sin(pi*t)-.46*(1-(1-shoulder**2)**.5))
        profile.append(((t-.5)*h,radius+.0016*cos(t*tau*ribs)))
    lathe("Pleated washi",profile,scarlet if red else ivory,True)
    for sign in (-1,1):
        collar=[(sign*(h/2+d),r*w) for d,w in
                [(-.009,.61),(0,.62),(.005,.566),(.037,.56),(.041,.59),(.047,.59),(.05,.52)]]
        lathe("Lacquered collar",sorted(collar),iron)
        lathe("Collar binding",sorted([(sign*(h/2+d),r*.57) for d in (.009,.0125)]),brass)
    top = h/2+.05
    wire("Bail",[(r*.43*cos(t),0,top+.077*sin(t)) for t in [pi*i/18 for i in range(19)]],.0042,iron)
    wire("Suspension",[(0,0,top+.071),(0,0,ceiling-z+.02)],.005,iron)
    lathe("Crimped ferrule",[(top+d,w) for d,w in
        [(.069,.008),(.073,.012),(.087,.012),(.089,.008),(.094,.008)]],brass)
    for side in (-1,1):
        x0=side*r*.43
        lathe_mesh = [(x0+.012*cos(tau*i/24),0,top+.009+.014*sin(tau*i/24)) for i in range(25)]
        wire("Bail eye",lathe_mesh,.0027,brass)
        wire("Bail seat",[(x0,0,top-.004),(x0,0,top+.005)],.009,iron)
    if red:
        wire("Wall arm",[(-1.36-x,0,ceiling-z),(.042,0,ceiling-z)],.019,iron)
        wire("Brace",[(-1.41-x,0,ceiling-z-.17),(-.116,0,ceiling-z)],.012,iron)
    lathe("Ceiling anchor",[(ceiling-z-.02,.022),(ceiling-z,.035),(ceiling-z+.012,.035)],iron)
    lathe("Bottom vent",[(-top-.009,r*.31),(-top,r*.35)],iron)

