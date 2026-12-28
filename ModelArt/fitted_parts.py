"""Original furniture in a common attachment frame. Coordinates are in art units."""
from math import pi, sin, cos


def grip_vertical_grip(m):
    # A flared palm stop and a turned handle, with real negative space around the nut.
    m.shoe(41, 'black', 25)
    m.box('steel', 0, -8.8, 34, 6.8, 24, 1.7)
    m.pin('shadow', -5, -6.5, 8, 28)
    m.pin('titan', -5, -6.5, 5.6, 29)
    m.box('shadow', -5, -6.5, 3.8, 1.1, 29.3, .12)
    m.post('steel', 0, -98, -10, 23)
    for y, a, b, col in [(-11, 6, 33, 'black'),(-16, 5, 30, 'rubber'),(-20, 4, 27, 'black'),
                         (-49, 59, 28, 'black'),(-81, 9, 30, 'black'),(-88, 7, 33, 'rubber'),
                         (-94, 6, 30, 'steel'),(-98, 3, 24, 'rubber')]:
        m.post(col, 0, y-a/2, y+a/2, b)
    if m.lod < 2:
        for i in range(10):
            m.post('rubber', 0, -24-i*5.45, -22.3-i*5.45, 28.7)
        for s in (-1,1):
            m.slab('black',0,-69,0,-34,8.8,1.4,.5,s*14)
            m.slab('steel',0,-64,0,-39,2.8,.9,.36,s*14.55)
    if not m.lod:
        for i in range(18):
            a=i*pi/9
            m.post('black',14.7*cos(a),-96,-91,1.25,14.7*sin(a))
        m.box('edge',0,-99.5,3,1,13,.2)


def grip_angled_afg(m):
    # Empty triangular window, two distinct lips, offset latch and moulded ribs.
    m.shoe(91, 'steel', 23, 1)
    m.profile('black',[(-46,-4),(-32,-5),(8,-27),(22,-32),(36,-26),
                       (44,-32),(32,-43),(12,-46),(-7,-39),(-45,-15)],27,2.4)
    m.profile('black',[(24,-6),(43,-6),(40,-27),(46,-34),(39,-43),
                       (33,-36),(26,-28),(31,-16),(24,-12)],27,2)
    m.profile('rubber',[(-44,-14),(-35,-16),(9,-38),(19,-40),(21,-46),
                        (5,-46),(-29,-30),(-40,-23)],29,1.8)
    m.slab('black',-6,-33,-12,-44,8,25,1.3)
    for z in (-31,31):
        m.pin('edge',z,-8,7,29)
        m.pin('shadow',z,-8,4,29.5)
    if m.lod<2:
        for j in range(6):
            m.slab('black',-35+6.3*j,-22-3.1*j,-32+6.3*j,-18.3-3.1*j,2.4,30,.44)
        m.slab('steel',-17,-9,24,-9,2,26,.45)
        m.pin('edge',31,-31,6.5,29)


def _knob(m,z,y,w):
    m.pin('shadow',z,y,12,w+1)
    m.pin('steel',z,y,9,w+3)
    m.pin('titan',z,y,6,w+3.6)
    if m.lod<2: m.slab('shadow',z-1.4,y-1,z+1.4,y+1,1.25,w+3.9,.2)


def stock_tactical_buffer(m):
    from attachments import _plate, _pad
    _plate(m)
    m.barrel('steel',-114,21,7,27)
    m.barrel('edge',8,16,7,31)
    m.barrel('black',-4,9,7,30)
    m.box('black',-17,-7,69,9,14,1.3)
    p=m.profile
    p('black',[(-130,20),(-114,27),(-39,27),(-27,21),(-24,9),(-26,-12),
               (-42,-20),(-99,-17),(-117,-43),(-117,-64),(-131,-66)],39,4)
    p('black',[(-126,-61),(-113,-47),(-68,-18),(-38,-14),(-42,-24),
               (-91,-53),(-109,-62)],25,2.2)
    p('rubber',[(-126,15),(-112,22),(-46,22),(-35,15),(-37,9),(-113,9),(-124,6)],40,2.7)
    m.slab('steel',-89,-14,-49,-20,8,28,1.2)
    m.box('steel',-130,-20,7,90,36,2.1)
    _pad(m,-131,-20,93,40,14)
    _knob(m,-106,-6,40)
    m.pin('shadow',-106,-6,5,44.1)
    m.rivet(-39,0,39,6)
    if m.lod < 2:
        for z in (-22,-15,-8): m.pin('shadow',z,-8,4,15)
        m.slab('rubber',-82,-1,-47,-2,5,40)
        m.slab('steel',-118,-46,-117,-22,4.4,41)
        m.slab('shadow',-120,-43,-119,-25,2.4,42)


def stock_sniper_cheekrest(m):
    from attachments import _plate, _pad
    _plate(m)
    m.barrel('steel',-114,21,7,29)
    m.barrel('edge',8,16,7,31)
    m.profile('black',[(7,21),(-88,24),(-112,20),(-117,-55),(-103,-64),(-94,-64),
                     (-81,-28),(-20,-20),(6,-3)],37,3)
    m.profile('fde',[(-9,14),(-89,17),(-107,6),(-106,-42),(-92,-43),
                     (-76,-20),(-38,-14),(-16,-6)],39,2.6)
    for z in (-36,-88): m.post('titan',z,17,37,7)
    m.profile('rubber',[(-110,32),(-31,29),(-18,35),(-24,45),(-39,47),(-97,47),(-111,42)],40,3.6)
    m.slab('black',-98,40,-35,38,5,41,1.3)
    for y in (10,-43): m.barrel('edge',-132,-106,y,12)
    m.box('black',-128,-16,9,96,34,2.2)
    _pad(m,-130,-16,101,38,15)
    _knob(m,-96,6,39)
    _knob(m,-97,-30,39)
    m.slab('shadow',-76,0,-34,2,8,40)
    m.slab('steel',-72,0,-35,2,3,40.6)
    if m.lod<2:
        for k in range(9): m.box('accent',-69+4*k,7,1,2+(k%4==0)*2,40.5,.1)
        m.rivet(-26,5,39)


def stock_skeleton_folded(m):
    from attachments import _plate, _pad
    _plate(m)
    m.box('black',10,5,20,36,31,2)
    m.post('steel',15,-17,25,13,-14)
    m.post('edge',15,-15,-8,14,-14)
    m.post('edge',15,17,24,14,-14)
    m.profile('steel',[(12,20),(-119,24),(-128,16),(-124,6),(1,6),(11,12)],28,2.1)
    m.profile('steel',[(9,7),(-11,6),(-120,-44),(-122,-62),(-101,-55),(8,-7)],18,2.2)
    m.box('black',-122,-19,14,90,32,3)
    _pad(m,-127,-19,97,37,12)
    m.profile('rubber',[(-101,25),(-89,31),(-23,30),(-17,21),(-19,12),(-101,11)],33,2.7)
    m.slab('shadow',-106,-42,-17,-2,5,19,.8)
    m.slab('steel',-50,-16,-57,9,8,15,.9)
    _knob(m,7,6,31)
    _knob(m,-120,-41,32)
    if m.lod<2:
        m.slab('black',-89,20,-32,20,4,34)
        m.slab('edge',-121,17,-120,0,6,33,1.1)
        m.slab('shadow',-121,15,-120,2,3,34,.6)


def grip_gp25(m):
    m.shoe(74,'steel',24)
    m.profile('black',[(-53,-10),(-30,-5),(25,-5),(46,-16),(48,-45),
                       (31,-56),(-44,-56),(-57,-42)],42,3.4)
    m.box('black',-7,-13,86,15,38,2.3)
    m.tube('black',12,117,49,35,y=-34,n=32)
    m.tube('edge',111,121,52,35.5,y=-34,n=32)
    m.tube('shadow',35,119,36,32,y=-34)
    m.post('shadow',18,-41,-28,6)
    m.barrel('shadow',15,22,-34,38)
    for z in (29,48,85,103): m.tube('steel',z,z+6,51,47,y=-34)
    m.slab('steel',-41,-30,-6,-30,15,43,1)
    m.pin('shadow',-13,-30,10,44)
    m.profile('rubber',[(-44,-46),(-20,-45),(-12,-60),(-15,-77),(-38,-80),
                        (-49,-75),(-50,-69),(-41,-63)],32,2.9)
    m.box('steel',-10,-70,43,6,14,1)
    m.slab('steel',10,-69,16,-51,5,14)
    if m.lod<2:
        for i in range(4): m.slab('black',-42+i*2,-55-i*5,-22+i,-57-i*5,2.2,33,.4)
        for z in (-32,7,30): m.rivet(z,-18,42)
        for i in range(6): m.slab('black',58+4*i,-29,58+4*i,-38,1.5,49.8,.3)


PARTS = {fn.__name__:fn for fn in (grip_vertical_grip,grip_angled_afg,stock_tactical_buffer,
                                    stock_sniper_cheekrest,stock_skeleton_folded,grip_gp25)}
