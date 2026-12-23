"""Heavy weapon art. Keep the muzzle, support and ejection landmarks of the kits."""


def _bipod(m, z, y, reach, spread):
    # Folded, with separate pivot ears, tension braces and angled rubber feet.
    d = 1 if reach > 0 else -1
    m.profile('steel', [(z-21,y+24),(z+19,y+24),(z+13,y-5),
                        (z+6,y-12),(z-10,y-12)], 38, 2)
    m.pin('black', z, y, 23, 2*spread+8)
    m.rivet(z, y, 2*spread+14, 12)
    for x in (-spread, spread):
        tip = z + reach
        joint = z + reach*.56
        m.rod('steel', z, y, joint, y-6, 15, x)
        m.rod('edge', joint-d*4, y-6, tip, y-11, 10, x)
        m.rod('black', joint-d*12, y-5, joint+d*6, y-6, 18, x)
        m.rod('edge', z+d*6, y+14, z+reach*.34, y-4, 5, x, 8)
        m.slab('black', z, y, z+d*6, y+14, 12, 9, 1, x)
        m.slab('rubber', tip-d*9, y-12, tip, y-7, 18, 19, 2, x)


def _pad(m, z, y, width):
    m.profile('rubber', [(z,y+53),(z+7,y+61),(z+23,y+58),(z+23,y-56),
                         (z+14,y-62),(z+2,y-57),(z+6,y-7)], width, 2)
    for i in range(-3, 4):
        m.slab('shadow', z+10, y+i*13, z+16, y+i*13+2, 5, width+1)


def _m82(m):
    p = m.profile
    _pad(m, -358, 23, 55)
    p('steel', [(-339,78),(-305,82),(-145,82),(-116,58),(-89,26),
                (-181,15),(-245,12),(-284,-11),(-318,-31),(-339,-31)], 49, 4)
    p('black', [(-328,70),(-322,86),(-306,91),(-167,91),(-145,83),(-145,70)], 52, 3)
    m.slab('shadow', -313, 6, -295, 16, 11, 51)
    m.slab('edge', -281, 33, -178, 33, 7, 50)
    p('steel', [(-159,71),(-144,85),(392,85),(417,74),(417,39),(397,24),
                (222,24),(203,31),(-130,31),(-159,42)], 54, 5)
    p('black', [(-148,38),(372,38),(372,18),(353,12),(221,12),(208,-6),
                (75,-12),(57,4),(-16,4),(-43,17),(-132,20)], 49, 3)
    m.rail(-108, 387, 84, 26)
    m.grip(0, 10, 27, 104)
    m.guard(11, 6, 16, 57)
    m.box('steel', 143, 0, 146, 16, 55, 3)
    p('mag', [(81,7),(204,7),(201,-110),(191,-126),(92,-132),(85,-122)], 43, 3)
    for z in (97, 120, 164, 188):
        m.slab('mag', z, -18, z+1, -111, 9, 47, 1.5)
    m.slab('mag', 89, -128, 198, -122, 10, 48, 1)
    m.slab('shadow', -69, 55, 186, 55, 22, 7, 1, 26)
    m.slab('edge', 75, 55, 179, 55, 15, 6, 1, 28)
    m.pin('steel', 70, 54, 13, 36, 39)
    m.pin('black', 70, 54, 19, 13, 55)
    for z in (-132, -42, 18, 205, 389):
        m.rivet(z, 42, 55, 9)
    for z in range(227, 397, 25):
        m.pin('edge', z, 58, 20, 55)
        m.pin('shadow', z, 58, 16, 57)
    # Carry loop stowed alongside the rail, clear of the optical centreline.
    for z, end in ((216,243),(355,331)):
        m.pin('steel', z, 77, 15, 20, -31)
        m.rod('edge', z, 77, end, 103, 9, -36)
    m.barrel('rubber', 236, 338, 103, 17, 0, -36)
    _bipod(m, 353, 2, 288, 36)
    m.barrel('black', 406, 451, 56, 46)
    m.barrel('edge', 442, 457, 56, 40)
    m.barrel('steel', 448, 963, 56, 32)
    for x in (-14, 14):
        for y in (49, 63):
            m.slab('shadow', 481, y, 911, y, 5, 3, .5, x)
    # Swept arrowhead vanes widen outboard; negative space between the two rows.
    m.barrel('black', 934, 960, 56, 40)
    m.barrel('shadow', 954, 1054, 56, 30)
    for y in (32, 80):
        p('steel', [(946,y),(956,y+6),(1047,y+6),(1055,y-5),(950,y-5)], 92, 1.5)
    for z in (980, 1037):
        for x, sweep in ((0,0),(-22,10),(22,10),(-40,21),(40,21)):
            a = z - sweep
            p('steel', [(a-16,30),(a+8,30),(a+17,80),(a-8,80)], 24, 2, x)
    m.barrel('edge', 1046, 1060, 56, 38, 17)


def _awm(m):
    p = m.profile
    _pad(m, -337, 0, 48)
    for z in (-313, -301):
        m.box('black', z, 0, 14, 108, 43, 2)
    # Hooked butt and two bridges around a genuine through-opening for the thumb.
    p('olive', [(-297,50),(-120,50),(-75,36),(-63,18),(-78,1),(-79,-32),
                (-62,-54),(-87,-64),(-132,-38),(-220,-24),(-235,-28),
                (-249,-52),(-297,-52)], 43, 4)
    for z in (-250, -149):
        m.rod('edge', z, 43, z, 69, 14)
    p('black', [(-285,55),(-278,74),(-257,79),(-124,79),(-100,68),(-98,55)], 50, 3)
    m.slab('black', -236, 3, -151, -10, 15, 45)
    p('olive', [(-107,49),(167,49),(189,39),(371,39),(400,30),(395,11),
                (178,8),(157,-12),(76,-12),(61,2),(18,2),(-2,14),(-61,18),(-94,24)], 46, 3)
    p('olive', [(-89,-42),(-56,-59),(-43,-55),(-24,-4),(-34,24),(16,21),
                (20,3),(-4,-54),(-1,-78),(-12,-89),(-52,-89),(-95,-60)], 35, 3)
    m.slab('rubber', -5, -6, -29, -68, 16, 38, 2)
    m.guard(10, 6, 15, 56)
    m.box('black', 115, -6, 104, 16, 45, 2)
    m.mag('mag', 114, 1, 82, 85, 33, 2, 2, -5)
    for z,y in ((-270,25),(-100,11),(-43,-73),(41,23),(164,21),(273,23),(361,23)):
        m.rivet(z, y, 37 if y < -50 else 46, 8)
    m.barrel('steel', -78, 212, 58, 39)
    m.barrel('black', -89, -57, 58, 34)
    m.box('steel', 77, 72, 245, 12, 32, 2)
    m.rail(-45, 199, 77)
    m.slab('shadow', 33, 58, 151, 58, 23, 8, 1, 18)
    m.barrel('edge', 44, 152, 57, 13, 0, 18)
    m.pin('edge', -21, 57, 17, 41, 25)
    m.rod('edge', -21, 57, -46, 12, 11, 43)
    m.pin('black', -46, 12, 26, 24, 43, 16)
    m.slab('black', 207, 34, 369, 34, 8, 47, 1)
    m.barrel('steel', 208, 272, 58, 33)
    m.barrel('steel', 268, 800, 58, 26)
    m.slab('edge', 311, 58, 742, 58, 5, 27)
    _bipod(m, 373, -1, 199, 24)
    m.barrel('edge', 778, 792, 58, 32)
    m.barrel('black', 790, 850, 58, 37, 12)
    for z in (806, 831):
        m.slab('shadow', z-3, 51, z+2, 65, 13, 38, 1)


def _feed(m, z, side):
    # Pressed steel can for PKP, shorter flared belt pack for SAW.
    mat = 'magolive'
    if side > 0:
        m.profile(mat, [(z-71,8),(z+70,8),(z+70,-127),(z+60,-139),
                        (z-61,-139),(z-71,-129)], 84, 4)
        for dz in (-50, 50):
            m.slab(mat, z+dz, -30, z+dz, -114, 9, 90, 2)
        for sign in (-1, 1):
            m.slab(mat, z-35, -73+sign*38, z+35, -73-sign*38, 10, 90, 1)
        m.box(mat, z, -135, 133, 11, 88, 2)
    else:
        m.profile(mat, [(z-56,7),(z+51,7),(z+67,-36),(z+73,-102),
                        (z+54,-120),(z-51,-110),(z-60,-93)], 95, 5)
        m.slab(mat, z-46, -98, z+58, -108, 13, 99, 2)
        for dz in (-36, 30):
            m.slab(mat, z+dz, -16, z+dz+9, -99, 16, 100, 2)
    m.box(mat, z, -7, 148 if side > 0 else 124, 19, 104, 3)
    m.box(mat, z, -19, 26, 20, 108, 2)
    m.box('black', z, 8, 141, 16, 70, 2)
    # Linked rounds curve from the lip of the can into the side port.
    for dx, y in ((48,6),(57,16),(61,29),(60,42),(53,54),(41,60),(28,61)):
        x = dx*side
        m.barrel('brass', z-32, z+21, y, 10, 0, x, 8)
        m.barrel('brass', z+20, z+33, y, 6, 0, x, 8)
        m.barrel('black', z-18, z-5, y, 15, 0, x, 8)


def _pkp(m):
    p = m.profile
    _pad(m, -310, 12, 44)
    p('black', [(-291,63),(-239,65),(-108,58),(-41,59),(-41,19),(-86,18),
                (-106,31),(-222,39),(-244,32),(-252,-19),(-269,-40),(-291,-40)], 40, 3)
    p('black', [(-275,-38),(-249,-14),(-172,-8),(-131,-3),(-88,35),(-51,27),
                (-73,3),(-117,-23),(-195,-30),(-244,-44)], 28, 3)
    m.slab('rubber', -260, 60, -140, 56, 15, 44, 2)
    m.slab('shadow', -275, 15, -272, 36, 10, 42)
    m.rivet(-73, 31, 43, 10)
    p('steel', [(-58,63),(-40,75),(227,75),(252,63),(261,42),(240,15),
                (213,8),(66,8),(51,1),(-25,1),(-42,18)], 56, 3)
    p('black', [(-44,69),(-33,85),(42,98),(196,98),(228,80),(231,68)], 58, 3)
    m.slab('steel', 32, 83, 183, 83, 13, 61, 2)
    m.rail(-14, 169, 97, 22)
    m.box('steel', 7, 94, 50, 10, 39, 1)
    m.sight(-30, 83, 116, False)
    m.pin('edge', 220, 74, 21, 68)
    m.rivet(220, 74, 70, 12)
    m.slab('shadow', 59, 56, 165, 56, 21, 60, 1)
    m.slab('edge', 58, 44, 170, 44, 6, 62)
    m.slab('black', -22, 30, 159, 30, 10, 58)
    m.pin('steel', 154, 30, 10, 30, 38)
    m.pin('black', 154, 30, 16, 14, 51)
    for z in (-25, 29, 187, 229):
        m.rivet(z, 39, 58, 8)
    m.grip(0, 10, 34, 109)
    m.guard(10, 5, 13, 52)
    _feed(m, 142, 1)
    m.barrel('steel', 229, 763, 62, 35)
    m.barrel('black', 238, 397, 62, 43)
    for z in range(262, 392, 19):
        m.barrel('steel', z, z+7, 62, 49, 0, 0, 12)
    m.barrel('edge', 394, 411, 62, 42)
    m.barrel('steel', 232, 515, 28, 23)
    m.barrel('black', 501, 655, 28, 17)
    p('steel', [(615,57),(646,69),(664,60),(654,22),(645,16),(622,16)], 29, 3)
    m.pin('edge', 641, 30, 14, 37)
    # Keep the jacket truss and carry grip below the iron sight line.
    p('steel', [(259,78),(283,99),(315,108),(421,108),(464,101),(610,74),
                (555,70),(440,93),(420,96),(320,96),(297,76)], 17, 2)
    m.slab('rubber', 311, 103, 422, 103, 17, 27, 2)
    m.rivet(283, 87, 20, 8)
    m.barrel('black', 682, 735, 62, 43)
    m.sight(712, 79, 118)
    _bipod(m, 701, 26, -244, 30)
    m.barrel('edge', 741, 761, 62, 40)
    m.barrel('black', 757, 805, 62, 26)
    m.barrel('steel', 793, 848, 62, 31, 11)
    m.barrel('edge', 795, 801, 62, 33)
    m.slab('shadow', 809, 62, 838, 62, 7, 32)


def _m249(m):
    p = m.profile
    # Para tubes seat inside a double lug; the hinged shoulder loop is folded.
    p('rubber', [(-313,66),(-305,76),(-289,72),(-278,51),(-278,-25),
                 (-291,-45),(-308,-42),(-304,7)], 43, 3)
    m.slab('steel', -290, -29, -290, 56, 16, 46, 2)
    m.slab('black', -291, 60, -205, 73, 10, 23, 1)
    m.rivet(-291, 59, 47, 11)
    for y in (10, 45):
        m.barrel('edge', -290, -39, y, 16)
        m.barrel('black', -119, -57, y, 23)
    m.barrel('rubber', -257, -121, 45, 29)
    p('steel', [(-88,58),(-71,72),(-41,72),(-21,34),(-31,3),(-69,-5),(-88,3)], 48, 2)
    m.rivet(-69, 27, 50, 13)
    p('steel', [(-58,67),(-37,77),(205,77),(245,62),(253,35),(229,10),
                (68,8),(50,-3),(-24,-3),(-55,18)], 61, 3)
    p('black', [(-39,67),(-32,87),(3,95),(156,95),(204,87),(219,72),
                (199,66),(40,64)], 67, 3)
    m.rail(1, 177, 94, 22)
    m.sight(-22, 86, 114, False)
    m.slab('steel', 46, 80, 173, 80, 10, 70, 1)
    m.pin('edge', 207, 71, 24, 76)
    m.rivet(207, 71, 77, 14)
    m.slab('shadow', -26, 41, 86, 41, 13, 63)
    m.slab('black', 124, 46, 184, 46, 25, 65, 2)
    m.slab('edge', 119, 33, 193, 33, 6, 69)
    m.pin('edge', 81, 41, 11, 29, 44)
    m.slab('rubber', 67, 41, 91, 41, 16, 14, 2, 57)
    for z in (-33, 45, 214):
        m.rivet(z, 21, 63, 9)
    m.grip(0, 8, 21, 103)
    m.guard(11, 3, 16, 52)
    _feed(m, 138, -1)
    m.barrel('steel', 230, 679, 58, 23)
    m.barrel('black', 245, 571, 29, 21)
    p('rubber', [(232,44),(254,56),(423,53),(452,40),(446,17),(427,8),
                 (260,8),(238,18)], 54, 4)
    for z in range(263, 425, 18):
        m.slab('black', z, 18, z+6, 40, 9, 59, 1)
    p('steel', [(238,45),(258,80),(270,85),(443,85),(463,70),(460,46)], 45, 3)
    for z in range(269, 445, 24):
        m.slab('shadow', z, 58, z+9, 74, 10, 47, 1)
    m.pin('black', 245, 57, 27, 89)
    m.rivet(245, 57, 90, 13)
    m.slab('steel', 245, 57, 265, 106, 15, 12, 2, 41)
    m.barrel('edge', 260, 391, 106, 11, 0, 41)
    m.barrel('black', 277, 383, 106, 21, 0, 41)
    for z in range(292, 377, 16):
        m.barrel('rubber', z, z+6, 106, 23, 0, 41, 10)
    p('steel', [(539,65),(555,79),(578,79),(591,61),(578,24),(560,17),(543,23)], 31, 3)
    m.barrel('edge', 575, 610, 32, 19)
    m.sight(570, 76, 115)
    _bipod(m, 557, 9, -241, 36)
    m.barrel('edge', 646, 661, 58, 28)
    m.barrel('black', 659, 705, 58, 31, 10)
    m.slab('shadow', 671, 58, 697, 58, 8, 32)


def build(m, id):
    {'m82': _m82, 'awm': _awm, 'pkp': _pkp, 'm249': _m249}[id](m)
