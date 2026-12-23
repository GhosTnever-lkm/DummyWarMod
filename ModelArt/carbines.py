"""Side profiles and relief work for the five western rifle meshes."""


def build(m, id):
    hk = id == 'hk416'
    m4 = id == 'm4a1'
    long = id == 'm110'
    scar = id == 'scarh'
    bull = id == 'x95'
    tip = {'hk416': 618, 'm4a1': 635, 'm110': 697, 'scarh': 660, 'x95': 315}[id]
    bore = 52 if m4 else 56
    metal = 'fde' if long or scar else 'steel'
    shell = 'olive' if bull else metal
    p, b, s = m.profile, m.box, m.slab

    def side_strip(mat, z, y, end, up, h, x):
        for sign in (-1, 1):
            s(mat, z, y, end, up, h, 2, .4, sign*x)

    def port(z, y, span, x):
        # Stepped lip, shadow channel and the visible part of the carrier.
        s('black', z, y, z+span, y, 19, 4, 1, x)
        s('shadow', z, y, z+span, y, 14, 2, .5, x+2)
        s('edge', z+11, y, z+span-2, y, 10, 2, .5, x+3)
        b('steel', z+span-10, y, 4, 9, 2, .4, x+4)
        p('black', [(z-24, y+5), (z-12, y+10), (z-10, y-10),
                    (z-17, y-10)], 10, 1.5, x+2)

    def selector(z, y, x):
        m.pin('black', z, y, 14, 2*x+4)
        s('edge', z, y, z-15, y+4, 6, 4, .6, -x-2)
        m.pin('edge', z, y, 6, 2*x+6)
        for dz, dy in ((-12, 9), (0, 13), (12, 9)):
            b('edge', z+dz, y+dy, 3, 2, 2, .3, -x)

    def fore_end(a, end, roof, floor, mat, bays):
        # Open lower windows between the two spars. The barrel is visible
        # behind the diagonal webs rather than painted onto a solid block.
        length = end-a
        center = (a+end)/2
        m.barrel('black', a-3, end+2, bore, 21)
        p(mat, [(a, roof-4), (a+6, roof), (end-6, roof), (end, roof-6),
                (end, bore-5), (a, bore-5)], 43, 3)
        b(mat, center, floor+4, length, 9, 38, 2)
        b('steel', center, floor-2, length-8, 6, 21, 1)
        for z in (a+7, end-7):
            b(mat, z, (floor+roof)/2, 15, roof-floor, 44, 2)
            m.rivet(z, bore-10, 44, 6)
        step = (length-34)/bays
        for i in range(bays):
            z = a+17+step*i
            side_strip('shadow', z+4, bore+10, z+step-5, bore+10, 8, 21.5)
            if i:
                p(mat, [(z-6, floor+6), (z+1, floor+6),
                        (z+6, bore-3), (z-1, bore-3)], 37, 1)
        # Separate side rail and teeth, short rail covers on the SASS.
        for x in (-22, 22):
            b('black', center, bore-1, length-12, 11, 4, 1, x)
            if long:
                for i in range(3):
                    z = a+58+96*i
                    b('fde', z, bore-1, 91, 13, 6, 1.5, x)
                    for j in range(-3, 4):
                        b('fde', z+11*j, bore-1, 5, 14, 8, .7, x)
            else:
                for z in range(a+13, end-9, 12):
                    b(mat, z, bore-1, 7, 14, 7, .8, x)
        m.rail(a+1, end-1, roof-1)

    if bull:
        # High comb flowing into the shoulder, scalloped belly and rear well.
        p(shell, [(-319, 79), (-295, 84), (-131, 84), (-97, 79), (74, 79),
                  (94, 67), (94, 30), (71, 20), (58, 4), (-18, 4), (-42, 14),
                  (-88, 12), (-112, -6), (-186, -6), (-202, 6), (-245, 5),
                  (-307, -22), (-320, -17)], 46, 4)
        p('black', [(-330, 75), (-321, 86), (-312, 84), (-312, -22),
                    (-326, -24), (-330, -14)], 49, 2)
        p('black', [(-314, 77), (-304, 87), (-125, 87), (-110, 80),
                    (-133, 71), (-293, 71)], 49, 2)
        p(shell, [(-306, 58), (-275, 64), (-224, 64), (-210, 42),
                  (-243, 16), (-300, -3)], 49, 3)
        side_strip('black', -292, 19, -264, 29, 10, 24.5)
        for z, y in ((-290, 48), (-209, 23), (-88, 28), (-39, 54), (52, 21)):
            m.rivet(z, y, 49, 8)
        port(-178, 54, 57, 23)
        s('black', -182, 51, -120, 51, 21, 4, 1, -23)
        s(shell, -180, 51, -122, 51, 15, 4, 1, -24)
        b('black', -149, -5, 82, 12, 44, 2)
        m.mag('magpoly', -149, 3, 151, 63, 26, 23, 3, 2)
        m.grip(0, 11, 16, 104, 'black', 32)
        m.guard(14, 7, 13, 51)
        # Wraparound knuckle bow, open through to the pistol grip.
        p(shell, [(54, 10), (77, 24), (71, -13), (53, -73), (39, -89),
                  (-14, -95), (-16, -84), (34, -78), (43, -67), (57, -13)], 17, 2)
        selector(4, 24, 23)
        side_strip('shadow', 6, 58, 76, 58, 10, 23)
        m.pin('steel', 61, 58, 9, 27, -32)
        b('black', 61, 58, 19, 14, 13, 3, -44)
        p(shell, [(78, 78), (221, 78), (231, 67), (231, 35), (212, 23),
                  (85, 23), (74, 39)], 50, 4)
        for z in range(93, 214, 25):
            side_strip('shadow', z, 63, z+11, 63, 9, 25)
        side_strip('black', 98, 43, 206, 43, 21, 25)
        for z in range(101, 210, 11):
            b(shell, z, 43, 7, 17, 54, 1.5)
        b('steel', 161, 22, 136, 8, 22, 1)
        m.rail(-105, 232, 77)
        m.sight(-91, 83, 100, False)
        m.sight(218, 83, 100)
        start = 225
    else:
        # Forged lower: the front of the open guard disappears into the
        # rear wall of the well. All magazine details travel with the feed.
        lower = 'black' if scar else metal
        mag_z = 145 if scar else 123 if long else 125 if hk else 122
        wide = scar or long
        half = 44 if wide else 38
        left, right = mag_z-half, mag_z+half
        heel = -12 if wide else -9
        toe = -9 if wide else 1 if hk else -3
        p(lower, [(-49, 51), (-20, 40), (right+10, 40), (right+10, 26),
                  (right, 20), (right, toe), (left, heel), (left-8, 4),
                  (17, 4), (5, -4), (-22, 2), (-29, 20), (-49, 24)], 33, 2)
        p(lower, [(left, 29), (right-6, 29), (right, 21), (right, toe),
                  (left, heel), (left-4, heel+8)], 39, 2)
        p(lower, [(left-5, heel+7), (right+3, toe+7), (right+4, toe-2),
                  (left-5, heel-2)], 43, 2)
        m.grip(0, 8, 17 if hk else 27, 99, 'black', 31)
        m.guard(13, 6, 13, left-11)
        selector(-5, 17, 16.5)
        for z, y in ((-33, 32), (28, 19), (49, 26), (right+3, 33)):
            m.rivet(z, y, 35, 7)
        s('black', left-20, 19, left+11, 19, 9, 5, .7, -19)
        m.pin('edge', left-10, 19, 10, 38)
        s('black', left-9, 28, left-6, 44, 8, 7, .7, -18)
        b('edge', left-6, 44, 14, 10, 5, 1, -21)
        if wide:
            m.mag('mag', mag_z, 2, 128 if scar else 109, 76, 28, 0, 3, 0)
            if scar:
                for y in (-37, -67, -97):
                    b('mag', mag_z, y, 69, 6, 31, 1)
        else:
            m.mag('magpoly' if hk else 'mag', mag_z, 7, 158, 62, 26, 26, 3, 3)

        if scar:
            # Stepped boot with inset toe, sliding cheekpiece and hinge lugs.
            p('fde', [(-296, 62), (-273, 66), (-225, 61), (-182, 45),
                      (-172, 14), (-205, 4), (-242, -42), (-268, -54),
                      (-294, -51)], 42, 4)
            p('black', [(-307, 51), (-302, 65), (-292, 63), (-290, -52),
                        (-300, -55), (-307, -44)], 45, 2)
            p('fde', [(-246, 51), (-214, 68), (-66, 68), (-52, 49),
                      (-60, 17), (-220, 13)], 36, 3)
            p('fde', [(-237, 58), (-207, 78), (-112, 78), (-83, 62),
                      (-94, 51), (-224, 47)], 44, 3)
            side_strip('black', -190, 32, -99, 33, 9, 18)
            side_strip('black', -265, -14, -245, 10, 12, 21)
            m.pin('steel', -218, 28, 20, 46)
            m.pin('edge', -218, 28, 13, 48)
            m.rod('black', -57, 16, -57, 79, 21, 14)
            b('fde', -57, 47, 24, 64, 42, 3)
            m.pin('steel', -62, 46, 17, 48)
            p('fde', [(-51, 81), (359, 81), (371, 71), (371, 32), (357, 23),
                      (205, 23), (186, 36), (-51, 36)], 44, 4)
            side_strip('shadow', 29, 68, 233, 68, 9, 22)
            port(95, 51, 74, 22)
            m.pin('steel', 201, 68, 9, 32, -34)
            b('black', 199, 68, 23, 12, 14, 2, -48)
            for z in (215, 235, 340, 358):
                m.rivet(z, 32, 45, 7)
            for z in range(255, 351, 21):
                side_strip('shadow', z, 67, z+9, 67, 8, 22)
            b('black', 303, 48, 124, 14, 48, 1)
            for z in range(246, 365, 11):
                b('steel', z, 48, 6, 18, 54, 1)
            b('black', 289, 22, 161, 9, 23, 1)
            m.rail(-49, 369, 80)
            b('steel', 382, 62, 31, 48, 29, 4)
            m.barrel('black', 389, 414, 74, 16)
            m.sight(-20, 86, 116, False)
            m.sight(381, 85, 116)
            start = 364
        else:
            roof = 79 if hk else 72 if m4 else 77
            hand = 190 if long else 181
            start = 505 if long else 405 if hk else 435
            p(metal, [(-49, 66), (-39, roof), (hand, roof), (hand, 41),
                      (hand-15, 34), (2, 34), (-29, 39), (-49, 45)], 35, 3)
            m.barrel(metal, -50, hand+2, bore, 38)
            b(metal, 67, roof-5, 222, 11, 23, 2)
            b('black', -47, roof-7, 15, 9, 61, 2)
            s('steel', -44, roof-8, -25, roof-9, 8, 9, 1, -26)
            port(66, bore, 85 if long else 72, 19)
            m.rod('black', 52, bore-12, 153, bore-12, 5, 20)
            s(metal, -9, 45, 22, 51, 17, 13, 1, 20)
            m.pin('black', -8, 45, 14, 10, 25)
            side_strip(metal, 15, 39, 63, 39, 7, 18)
            m.rail(-42, hand-2, roof-1)
            fore_end(hand, start, roof, 31 if long else 24,
                     'fde' if m4 or long else 'steel', 9 if long else 8 if m4 else 6)
            m.sight(-23, roof+5, 104 if m4 else roof+23, False)
            if m4:
                # A-frame with open triangular lightening cut.
                b('steel', 421, 75, 37, 7, 23, 1)
                m.slab('steel', 407, 76, 426, 94, 7, 12)
                m.slab('steel', 435, 76, 429, 94, 8, 12)
                m.sight(427, 93, 104)
                m.stock(-48, bore)
            elif hk:
                m.sight(381, 84, 102)
                m.barrel('steel', -206, -43, 56, 29)
                m.barrel('black', -75, -46, 56, 36)
                p('black', [(-272, 70), (-253, 77), (-131, 77), (-116, 64),
                            (-121, 39), (-145, 26), (-250, 27), (-257, -31),
                            (-273, -34)], 40, 3)
                p('black', [(-261, -35), (-260, -15), (-177, 37),
                            (-147, 34), (-155, 24), (-242, -32)], 30, 2)
                s('steel', -279, -27, -277, 62, 18, 44, 2)
                side_strip('steel', -243, 53, -146, 53, 17, 20)
                m.pin('edge', -193, 32, 12, 43)
                m.pin('shadow', -193, 32, 8, 45)
                s('steel', -205, 26, -168, 19, 8, 25)
            else:
                m.sight(480, 82, 100)
                p('fde', [(-301, 73), (-272, 78), (-69, 76), (-45, 67),
                          (-45, 42), (-85, 35), (-249, -19), (-285, -33),
                          (-301, -32)], 39, 5)
                side_strip('fde', -280, 58, -79, 57, 29, 19.5)
                side_strip('steel', -278, -7, -250, 2, 10, 19.5)
                b('steel', -302, 20, 11, 103, 41, 2)
                for y in (-15, 49):
                    m.barrel('edge', -320, -305, y, 13)
                m.barrel('black', -321, -306, 18, 29)
                p('black', [(-333, 69), (-326, 77), (-316, 73), (-316, -35),
                            (-328, -36), (-333, -27)], 43, 2)
                for y in range(-21, 69, 10):
                    b('steel', -333, y, 4, 5, 36, .7)

    # Visible barrel steps and bored muzzle with recessed port graphics.
    m.barrel('steel', start-5, tip-30, bore, 21 if long or scar else 17)
    m.barrel('black', start-1, start+17, bore, 28)
    if hk or long:
        m.barrel('steel', start-5, start+26, bore+14, 12)
        b('steel', start+8, bore+7, 15, 28, 21, 2)
    if not bull:
        m.barrel('black', tip-65, tip-47, bore, 23)
    m.barrel('edge', tip-43, tip-38, bore, 24)
    if scar:
        b('steel', tip-23, bore, 38, 26, 28, 3)
        for z in (tip-32, tip-21, tip-11):
            side_strip('shadow', z, bore-5, z+1, bore+5, 6, 14)
        m.barrel('black', tip-6, tip, bore, 22, 11)
    else:
        m.barrel('black', tip-38, tip, bore, 24, 11)
        side_strip('shadow', tip-26, bore, tip-7, bore, 6, 12)
        m.barrel('steel', tip-36, tip-31, bore, 25)
