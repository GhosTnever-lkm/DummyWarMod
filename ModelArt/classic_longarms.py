"""Original close-camera meshes for the five classic long arms."""


def _receiver(m, mat, rear, front, top, bottom, magz, maglen, griplean):
    p = m.profile
    p(mat, [(rear, top-8), (rear+18, top), (front-18, top), (front, top-11),
            (front, bottom+12), (front-18, bottom), (rear+28, bottom),
            (rear, bottom+12)], 48, 3)
    m.slab('shadow', rear+28, top-13, front-32, top-13, 10, 25, 1)
    m.slab('edge', rear+35, bottom+10, front-45, bottom+10, 7, 34, .8)
    for z in (rear+22, rear+88, front-28): m.rivet(z, (top+bottom)/2, 52, 7)
    m.mag(mat if mat.startswith('mag') else 'mag', magz, bottom+2, maglen, 64, 27, 18, 3, 1)
    m.grip(rear+45, bottom+3, griplean, 108, 'black', 31)
    m.guard(rear+61, bottom+4, 14, 55)
    m.pin('edge', rear+31, bottom+38, 10, 54)


def _rail(m, rear, front, y):
    m.rail(rear, front, y, 24)
    for z in range(rear+15, front-8, 18): m.box('edge', z, y+4, 6, 7, 28, .6)


def _stock(m, rear, y, kind):
    if kind == 'svd':
        m.profile('wood', [(rear,y+48),(rear-42,y+43),(rear-205,y+25),(rear-230,y-16),
                           (rear-207,y-49),(rear-48,y-35),(rear,y-28)], 45, 4)
        m.slab('amber', rear-65,y+30,rear-196,y+9,8,47,1)
    elif kind == 'pkm':
        m.profile('olive', [(rear,y+48),(rear-44,y+45),(rear-185,y+26),(rear-225,y-8),
                           (rear-205,y-45),(rear-66,y-50),(rear,y-31)], 52, 4)
        m.slab('rubber',rear-216,y-8,rear-184,y-26,18,56,2)
    elif kind == 'm60':
        m.profile('black', [(rear,y+44),(rear-30,y+52),(rear-190,y+28),(rear-225,y-6),
                           (rear-200,y-39),(rear-54,y-48),(rear,y-30)], 50, 4)
        m.slab('rubber',rear-217,y-8,rear-183,y-25,20,53,2)
    else:
        m.profile('steel', [(rear,y+40),(rear-45,y+44),(rear-180,y+20),(rear-215,y-18),
                           (rear-190,y-43),(rear-45,y-39),(rear,y-27)], 44, 3)


def _barrel(m, start, muzzle, bore, heavy=False):
    hole = min(bore * .55, 14 if heavy else 10)
    m.barrel('steel', start, muzzle-34, bore, 34 if heavy else 25, 0)
    m.barrel('black', muzzle-55, muzzle-35, bore, 42 if heavy else 30)
    m.barrel('edge', muzzle-32, muzzle-25, bore, 38 if heavy else 27, hole)
    m.barrel('steel', muzzle-22, muzzle, bore, 35 if heavy else 24, hole)


def build(m, id):
    if id == 'urgi':
        _receiver(m, 'steel', -80, 190, 117, 24, 98, 170, 22)
        _stock(m, -74, 70, 'rifle'); _rail(m, -61, 181, 119)
        m.barrel('black', 180, 430, 88, 20); _barrel(m, 424, 713, 88)
        m.sight(-36,119,141,False)
        m.box('steel', 35, 102, 118, 11, 8, 1); m.pin('edge', 112, 64, 9, 54)
    elif id == 'uar10':
        _receiver(m, 'fde', -92, 215, 113, 28, 112, 185, 20)
        _stock(m, -86, 76, 'rifle'); _rail(m, -75, 207, 116)
        m.barrel('steel', 205, 505, 85, 22); m.box('fde', 340, 94, 235, 15, 38, 2)
        _barrel(m, 500, 720, 85); m.sight(-48,116,139,False)
        for z in (245,285,325,365,405): m.slab('shadow',z,86,z+13,86,8,42,1)
    elif id == 'svd':
        _receiver(m, 'steel', -72, 224, 113, 30, 103, 205, 27)
        _stock(m, -66, 74, 'svd'); _rail(m, -50, 214, 116)
        m.box('wood', 265, 82, 270, 48, 38, 3); m.slab('shadow',270,102,520,102,9,40,1)
        _barrel(m, 220, 925, 58, False); m.sight(-35,117,141,False)
    elif id == 'pkm':
        _receiver(m, 'steel', -92, 260, 140, 39, 133, 220, 25)
        _stock(m, -86, 79, 'pkm'); _rail(m, -64, 248, 143)
        m.box('steel', 158, 27, 150, 17, 66, 3)
        m.slab('mag', 105, -8, 205, -103, 10, 48, 1)
        _barrel(m, 252, 850, 75, True); m.sight(234,142,171,False); m.sight(776,142,171)
        m.pin('edge', 176, 72, 12, 62); m.rod('steel', 325, 22, 390, -4, 9, 25)
    elif id == 'm60':
        _receiver(m, 'steel', -98, 250, 145, 36, 132, 210, 23)
        _stock(m, -92, 83, 'm60'); _rail(m, -70, 238, 148)
        m.box('steel', 126, 31, 175, 19, 68, 3)
        m.slab('mag', 88, -4, 210, -101, 11, 50, 1)
        _barrel(m, 244, 790, 78, True); m.sight(232,146,176,False); m.sight(727,146,176)
        for z in range(286, 520, 32): m.slab('shadow',z,112,z+15,112,8,52,1)
    else:
        raise KeyError(id)
