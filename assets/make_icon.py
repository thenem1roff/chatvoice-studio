"""Rebuild the original ChatVoice chat/wave mark with Python's standard library."""
import math, pathlib, struct

def clamp(x): return max(0, min(1, x))
def rounded(x,y,x0,y0,x1,y1,r):
    dx=abs(x-(x0+x1)/2)-(x1-x0)/2+r
    dy=abs(y-(y0+y1)/2)-(y1-y0)/2+r
    return math.hypot(max(dx,0),max(dy,0))+min(max(dx,dy),0)-r
def color(x,y):
    # A violet speech tile, with its own single cut corner/tail and a three-band wave.
    if rounded(x,y,.045,.045,.955,.86,.22)>0 and not (.20<=x<=.43 and .76<=y<=1.12-.72*x):
        return None
    t=clamp(.65*x+.35*y)
    c=(int(100-37*t),int(69-33*t),int(210-46*t))
    for cx,top,bottom,fg in ((.282,.365,.60,(252,250,255)),(.50,.223,.702,(142,252,239)),(.718,.305,.552,(252,250,255))):
        if rounded(x,y,cx-.057,top,cx+.057,bottom,.057)<=0:return fg
    return c
def dib(size):
    raw=bytearray(); mask=bytearray()
    for y in range(size-1,-1,-1):
        m=bytearray(((size+31)//32)*4)
        for x in range(size):
            rs=gs=bs=n=0
            for j in range(4):
                for i in range(4):
                    c=color((x+(i+.5)/4)/size,(y+(j+.5)/4)/size)
                    if c is not None:rs+=c[0];gs+=c[1];bs+=c[2];n+=1
            if n: raw.extend((bs//n,gs//n,rs//n,round(255*n/16)))
            else:raw.extend((0,0,0,0));m[x//8]|=0x80>>(x%8)
        mask+=m
    return struct.pack('<IiiHHIIiiII',40,size,size*2,1,32,0,len(raw)+len(mask),0,0,0,0)+raw+mask
sizes=(16,20,24,32,40,48,64,96,128,256)
images=[dib(s) for s in sizes];offset=6+len(sizes)*16
header=bytearray(struct.pack('<HHH',0,1,len(images)))
for size,im in zip(sizes,images):
    header.extend(struct.pack('<BBBBHHII',size%256,size%256,0,0,1,32,len(im),offset));offset+=len(im)
pathlib.Path(__file__).with_name('chatvoice.ico').write_bytes(header+b''.join(images))
