"""Rendered muzzle props. The back of every collar overlaps the rifle-local seat by a small lip."""
from math import sin, cos, pi


def _bands(m, z, r, length, n, color, h=1.2):
    if m.lod == 2: return
    for i in range(n):
        m.turned(lambda p: p.box(color, z, 0, length, 2.2, h, .29, r), i * 360/n)


def _lock(m, diameter, black=True):
    d=diameter
    m.tube('parker',-3,10,d-3,13,n=32)
    m.tube('titan',1,3,d-1,15,n=32,c=.4)
    m.tube('black' if black else 'steel',5,19,d,14,n=32)
    _bands(m,12,d/2,10,16,'oxide')
    m.tube('edge',18,21,d-2,14,c=.4)
    m.box('parker',10,0,12,7,3,1.4,-d/2)
    m.pin('shadow',11,0,4,4,-d/2)


def _can(m,length,d,mat,heavy=False):
    _lock(m,d-2,not heavy)
    m.lathe(mat,[(17,d*.42),(23,d*.5),(length-10,d*.5),(length-7,d*.47),
                 (length-7,8),(17,8)],n=36)
    m.tube('parker',length-10,length-3,d+.6,16,n=36)
    m.tube('oxide',length-5,length,d-5,12,n=36)
    m.tube('shadow',length-27,length-.4,14,10,n=24)
    m.tube('black',24,27,d+.7,d-2,n=32)
    for z in (33,length-16):
        m.tube('edge',z,z+1.9,d+.25,d-2,n=32,c=.3)
    if m.lod<2:
        for i in range(6):
            a=i*pi/3
            m.barrel('shadow',length-.4,length+.12,sin(a)*(.5*d-6),3,0,cos(a)*(.5*d-6),8)
        _bands(m,length-7,d/2+.08,4,12,'black',.85)
    if heavy:
        for i in range(5):
            m.tube('black',43+i*19,52+i*19,d+.9,d-2,n=32,c=.42)
        m.slab('oxide',60,0,129,0,10,1,.5,-d/2-.1)
    elif length>120:
        for z in (39,48,57):m.tube('oxide',z,z+4,d+.7,d-2,n=32,c=.5)
        if m.lod<2:
            for i in range(8):
                m.turned(lambda p: p.slab('parker',74,0,length-28,0,4,1.3,.4,d/2-.24),45*i)
    else:
        _bands(m,42,d/2,23,12,'steel',.9)


def muzzle_suppressor_socom(m): _can(m,171,36,'oxide')
def muzzle_suppressor_heavy(m): _can(m,218,41,'steel',True)
def muzzle_suppressor_compact(m): _can(m,105,34,'black')


def muzzle_suppressor_box(m):
    _lock(m,29)
    # Long bevels meet a recessed front plate, leaving the bore open.
    for side in (-1,1):
        m.box('oxide',96,0,155,32,9,2.8,side*12.1)
        m.box('steel',96,side*13.8,155,10,23,2.5)
        m.slab('parker',37,0,147,0,16,1.4,.5,side*16.5)
        m.slab('black',44,0,142,0,7,1,.4,side*17.2)
        if m.lod<2:
            for k in range(5):
                z=44+k*21.8
                m.slab('edge',z,-10,z+12,-10,1.5,1.1,.2,side*16.5)
    m.tube('black',20,176,21,11,n=32)
    m.tube('edge',172,177,25,13,n=32)
    for i in (-1,1):
        for j in (-1,1):m.barrel('titan',170,174,11*i,3.5,0,j*11)


def muzzle_compensator_dtk(m):
    _lock(m,25,False)
    m.tube('parker',18,42,28,12,n=32)
    m.tube('edge',27,30,29,15,n=32)
    for s in (-1,1):
        m.box('parker',52,s*10.8,29,6,17,1.3)
        m.slab('oxide',35,-9,43,9,6,4,.9,12*s)
    m.tube('steel',61,70,28,13,n=32)
    m.tube('titan',68,71,26,13,n=32)
    m.tube('shadow',65,70.7,14,11)


def muzzle_flashhider(m):
    _lock(m,23)
    m.tube('parker',17,35,24,11,n=32)
    for i in range(5):
        m.turned(lambda p: p.profile('steel',[(33,-4),(56,-4),(62,-1.8),(62,3.5),(31,4)],
                                    4,1.1,10.1),i*72)
    m.tube('edge',30,34,25,16,n=32)
    m.tube('oxide',53,57,25.5,18,n=32)


def muzzle_brake_threeport(m):
    _lock(m,27)
    for side in (-1,1):
        m.box('steel',51,side*11.7,67,6.5,19,1.4)
    for k in range(4):
        z=19+19*k
        for s in (-1,1):
            m.slab('oxide',z,-11,z+3,11,6,6,.82,s*10.5)
        if k==0 or k==3:m.tube('parker',z-3,z+6,29,12,n=32)
    m.tube('edge',81,84,27,12,n=32)
    if m.lod<2:
        for z in (30,49,68):m.post('shadow',z,14,15.2,5)


PARTS = {k:f for k,f in list(globals().items()) if k.startswith('muzzle_')}
