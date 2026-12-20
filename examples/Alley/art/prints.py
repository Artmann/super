"""Generate the shop's print and transmission maps with Python, Pillow and NumPy."""
import ast
from pathlib import Path
import numpy as np
from PIL import Image, ImageDraw, ImageFilter, ImageFont

art = Path(__file__).parent
content = art.parent / "content"
out = content / "shop"
out.mkdir(exist_ok=True)
rng = np.random.default_rng(515)
size = 1024
y, x = np.mgrid[:size, :size].astype(np.float32)


def field(n):
    noise = rng.normal(128, 32, (n, n)).clip(0,255).astype("uint8")
    return np.asarray(Image.fromarray(noise).resize((size,size), Image.Resampling.BICUBIC),float)-128


# Reuse the lantern artist's strokes, with some dry edges where the dye skipped.
tree = ast.parse((art / "lanterns.py").read_text(encoding="utf-8-sig"))
glyphs = next(ast.literal_eval(n.value) for n in tree.body if isinstance(n,ast.Assign)
              and getattr(n.targets[0],"id","")=="characters")
u = (x-512)/7.65+50+field(42)*.009
v = (y-485)/5.81+50+field(36)*.012
ink = np.zeros_like(u)
for stroke in glyphs[1]:
    for (a,b,r),(c,d,s) in zip(stroke,stroke[1:]):
        t = np.clip(((u-a)*(c-a)+(v-b)*(d-b))/((c-a)**2+(d-b)**2),0,1)
        ink = np.maximum(ink, (r+(s-r)*t-np.hypot(u-a-t*(c-a),v-b-t*(d-b)))*5+.5)
ink = np.clip(ink,0,1)*np.clip(1.02+field(362)*.003,0,1)
Image.fromarray((ink*255).astype("uint8")).save(content/"materials"/"sake.png")

# Shadows cast onto the paper by objects inside. Blur varies with shelf depth.
for index,name in enumerate(("bar","kitchen","inn")):
    transmission = 205 + 33*np.sin(x*.004+.6*index)*np.sin(y*.004+.3)
    transmission += field(6)*.51 + field(38)*.17 + field(411)*.12
    for row,h in enumerate(([602,941],[427,867],[774])[index]):
        layer = Image.new("L",(size,size))
        draw = ImageDraw.Draw(layer)
        draw.rectangle((0,h,1024,h+18),108)
        for k in range(8):
            if rng.random()<.32:
                continue
            a = 38+k*129+int(rng.integers(-13,15))
            w = int(rng.integers(25,49))
            b = h-int(rng.integers(94,235))
            shade = int(rng.integers(62,142))
            draw.rounded_rectangle((a-w,b+56,a+w,h),16,shade)
            draw.polygon([(a-w,b+76),(a-14,b+42),(a+14,b+42),(a+w,b+76)],shade)
            draw.rectangle((a-14,b,a+14,b+47),shade)
            draw.rectangle((a-17,b,a+17,b+12),shade)
            draw.rectangle((a-w+4,b+81,a+w-4,min(h,b+117)),int(shade*.78))
        transmission -= np.asarray(layer.filter(ImageFilter.GaussianBlur(9+row*3)))*.68
    # Condensation trails interrupt the light.
    for j in range(105):
        a,b=rng.integers(0,size,2)
        r=int(rng.integers(1,4))
        transmission[b:b+int(rng.integers(6,93)),a:a+r]*=.94
    Image.fromarray(transmission.clip(30,255).astype("uint8")).save(out/(name+".png"))

font="C:/Windows/Fonts/YuGothB.ttc"
for name,base,fg,title,lines in [
    ("specials","#282525","#ecd7a8","本日のおすすめ",["焼き鳥　　四百円","枝豆　　　三百円","冷奴　　　三百円","地酒　　　五百円"]),
    ("service","#cfc8ad","#2c2d30","注意　高温",["点検中は電源を切る","製造番号　四七二一"]),
    ("brewery","#d88512","#653011","東山酒店",["容器返却"])]:
    width,height=(512,780) if name=="specials" else (512,240)
    im=Image.new("RGB",(width,height),base)
    d=ImageDraw.Draw(im)
    d.rectangle((12,12,width-13,height-13),outline=fg,width=3)
    d.text((256,30),title,font=ImageFont.truetype(font,55),fill=fg,anchor="mt")
    if name=="specials":
        d.line((42,117,470,117),fill="#af5841",width=6)
        for i,line in enumerate(lines):
            for j,c in enumerate(line):
                d.text((412-i*103,157+j*71),c,font=ImageFont.truetype(font,54),fill=fg,anchor="mt")
        d.rectangle((37,690,94,747),fill="#ae4629")
        d.text((65,690),"酒",font=ImageFont.truetype(font,46),fill=fg,anchor="mt")
    else:
        for i,line in enumerate(lines):
            d.text((256,112+i*46),line,font=ImageFont.truetype(font,31),fill=fg,anchor="mt")
    im.save(out/(name+".png"))


# Feather the steam to transparent edges even at the largest sprite size.
radius = ((x-512)**2+(y-512)**2)/512**2
alpha = (np.maximum(0,1-radius)**3 * (185+field(7)+field(22))).clip(0,255)
mist = Image.new("RGBA",(size,size),"white")
mist.putalpha(Image.fromarray(alpha.astype("uint8")))
mist.resize((128,128)).save(content/"rain"/"steam.png")
