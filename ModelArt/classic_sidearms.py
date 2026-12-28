"""Original game-art silhouettes for the remaining classic weapons."""

def _pistol(m, id):
    if id == 'g17':
        m.profile('steel', [(-28,48),(-28,65),(-20,72),(132,72),(145,64),(145,46)], 27, 2)
        m.box('edge', 34, 70, 18, 4, 23, .7)
        m.barrel('steel', -13, 150, 53, 17, 7)
        m.grip(4, 43, lean=20, height=92, mat='black', width=28); m.guard(39,27,12,43)
        m.profile('black', [(-25,43),(30,43),(34,27),(30,8),(13,2),(-20,8),(-31,27)], 29, 2)
        m.sight(111,71,81,True); m.sight(-18,67,77,False)
        m.mag('magpoly', 6, 14, 82, depth=53, width=22, bend=8, ribs=2)
    else:
        m.profile('steel', [(-30,43),(-30,61),(-20,69),(151,69),(168,60),(168,42)], 29, 2.2)
        m.slab('edge', -3,67,125,67,3,30,.6); m.barrel('steel', -12,165,51,18,7)
        m.grip(-3,40,lean=27,height=102,mat='black',width=30); m.guard(42,24,13,47)
        m.profile('black', [(-28,39),(34,39),(38,22),(31,5),(10,0),(-23,8),(-34,26)], 31, 2)
        m.sight(130,68,79,True); m.sight(-20,64,76,False)
        m.mag('mag', 7, 10, 89, depth=54, width=23, bend=5, ribs=2)

def _shotgun(m, id):
    long = id == 'mp153'; z = 420 if long else 360
    m.profile('steel', [(-55,62),(-28,91),(64,94),(92,77),(102,48),(-40,40)], 42, 2.8)
    m.barrel('steel', 35, z, 76 if long else 68, 34 if long else 30, 22, n=24)
    m.box('black', 48, 53, 88, 18, 37, 2); m.grip(8,47,lean=18,height=88,mat='black',width=31)
    m.guard(51,31,14,52); m.sight(z-24,78,89,True); m.rail(34,128,base_y=91,width=24)
    if id == 'vepr12': m.mag('magpoly', 30, 18, 120, depth=65, width=29, bend=18, ribs=3)
    else: m.profile('black', [(-48,46),(-20,39),(-16,-62),(12,-78),(38,-68),(34,40)], 32, 2)

def _rifle(m, id):
    if id == 'm4super':
        m.profile('black', [(-100,52),(-72,84),(58,86),(100,67),(93,42),(-70,38)], 43, 3)
        m.grip(0,46,lean=18,height=96,mat='black',width=31); m.stock( -95, 57)
        m.barrel('steel',60,680,68,28,18); m.box('steel',40,84,95,12,36,1.5); m.rail(10,105,base_y=89,width=27)
        m.guard(42,28,13,45); m.mag('magpoly', 20, 18, 112, depth=61, width=25, bend=9, ribs=3); m.sight(102,91,103,True)
    else:
        m.profile('steel', [(-125,54),(-95,86),(70,87),(110,68),(105,42),(-85,39)], 46, 3)
        m.barrel('steel',52,250,109,62,32,20); m.box('black', 2,55,92,18,40,2); m.grip(-6,49,lean=14,height=92,mat='black',width=32)
        m.stock(-112,58); m.guard(40,28,14,48); m.rail(5,110,base_y=92,width=28); m.sight(106,92,105,True)
        m.mag('magpoly', 30, 14, 118, depth=65, width=28, bend=20, ribs=3)

def _launcher(m, id):
    if id == 'rgm40':
        m.profile('black', [(-150,45),(-120,78),(90,80),(122,58),(105,35),(-120,32)], 54, 3)
        m.barrel('steel',95,269,13,62,48,34,n=24); m.grip(-18,43,lean=15,height=84,mat='black',width=34); m.stock(-125,58)
        m.rail(-20,70,base_y=89,width=30); m.sight(70,84,111,True); m.box('steel',35,72,70,12,42,1.5)
        m.muzzle = (269, 13)
    else:
        m.profile('olive', [(-220,75),(-190,125),(70,132),(118,106),(98,70),(-180,56)], 118, 4)
        m.barrel('steel',80,190,109,48,32,18,n=24); m.stock(-170,132); m.grip(-12,75,lean=10,height=105,mat='black',width=42)
        m.rail(-30,45,base_y=166,width=34); m.sight(55,165,205,True); m.box('steel',-20,114,75,18,72,2)
        m.muzzle = (190, 109)

def build(m, id):
    if id in ('g17','m1911'): _pistol(m,id)
    elif id in ('mp153','vepr12'): _shotgun(m,id)
    elif id == 'm4super': _rifle(m,id)
    elif id == 'rpg7': _launcher(m,id)
    elif id == 'rgm40': _launcher(m,id)
    else: raise KeyError(id)
