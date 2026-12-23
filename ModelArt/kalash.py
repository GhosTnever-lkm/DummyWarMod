"""Side-profile studies for the six AK-family game meshes."""


def build(m, id):
    # Heel, fore-end cap and crown. Grip stays at the art origin throughout.
    heel, cap, tip = {
        'akm': (-325, 352, 555),
        'aks74u': (-310, 320, 420),
        'vityaz': (-310, 299, 390),
        'rpk74': (-335, 372, 730),
        'ak12': (-337, 369, 605),
        'saiga12': (-325, 414, 640),
    }[id]
    short = id == 'aks74u'
    smg = id == 'vityaz'
    heavy = id == 'rpk74'
    modern = id == 'ak12'
    sport = id == 'saiga12'
    steel, edge, dark, poly = 'steel', 'edge', 'shadow', 'black'
    furniture = poly if smg or modern or sport else 'wood' if heavy else 'amber'
    p = m.profile

    def swivel(z, y, x):
        # Bent rectangular sling eye with open center.
        m.pin(steel, z, y, 8, 10, x)
        for dz, dy in ((-15, 4), (-15, -9)):
            m.rod(edge, z, y, z+dz, y+dy, 3, x, 8)
        m.rod(edge, z-15, y+4, z-15, y-9, 3, x, 8)

    if short or smg:
        # Both pressed channels terminate inside the same sloped butt shoe.
        p(steel, [(-310, 45), (-305, 51), (-292, 51), (-282, 40),
                  (-271, -39), (-273, -56), (-290, -58), (-298, -52)], 31, 2)
        p(dark, [(-310, 45), (-306, 48), (-302, 44), (-290, -47),
                 (-290, -57), (-298, -52)], 33, 1.6)
        p(steel, [(-300, 46), (-105, 60), (-65, 58), (-65, 38),
                  (-100, 40), (-289, 30)], 24, 3)
        p(steel, [(-288, -49), (-282, -31), (-108, 25), (-83, 41),
                  (-66, 38), (-66, 19), (-95, 12)], 19, 2.5)
        m.slab(dark, -273, -37, -111, 16, 6, 21)
        m.slab(edge, -280, 41, -105, 53, 3, 25, .4)
        p(steel, [(-110, 53), (-82, 61), (-57, 59), (-55, 14),
                  (-89, 17), (-109, 36)], 27, 3)
        m.rod(edge, -70, 11, -70, 63, 13, -13)
        m.pin(dark, -43, 36, 17, 39)
        m.rivet(-43, 36, 39, 11)
        m.rivet(-290, 32, 31, 7)
        m.rivet(-282, -37, 31, 7)
        swivel(-278, -20, -17)
        if smg:
            m.slab(poly, -252, 41, -148, 48, 23, 30, 3)
            for z in (-237, -171):
                m.rivet(z, 41+(.07*(z+252)), 30)
    elif modern:
        # Adjustable stepped cheek piece, cut-out heel and inset lock paddle.
        m.barrel(steel, -256, -54, 47, 34)
        m.barrel(edge, -103, -86, 47, 40)
        m.box(poly, -76, 39, 31, 54, 39, 4)
        m.rivet(-76, 36, 39, 13)
        p(poly, [(-326, 57), (-304, 68), (-208, 68), (-185, 58),
                 (-162, 56), (-157, 39), (-175, 23), (-265, 16),
                 (-290, 1), (-296, -32), (-322, -38)], 39, 4)
        p(poly, [(-311, -36), (-293, -13), (-211, 23), (-189, 23),
                 (-196, 9), (-280, -34)], 23, 3)
        p(dark, [(heel, 56), (-330, 62), (-320, 60), (-314, -36),
                 (-320, -43), (-331, -41)], 43, 2)
        m.slab(dark, -299, 49, -215, 49, 17, 40, 2)
        m.slab(steel, -261, 15, -208, 17, 12, 41, 2)
        m.rivet(-291, 49, 41, 11)
        swivel(-293, 22, -21)
    else:
        # Separate silhouettes: laminated club, full polymer comb, swept walnut wrist.
        if heavy:
            outline = [(-327, 39), (-313, 47), (-117, 60), (-61, 59),
                       (-58, 17), (-147, 6), (-171, -3), (-185, -21),
                       (-187, -42), (-211, -59), (-312, -68)]
        elif sport:
            outline = [(-317, 49), (-305, 56), (-166, 62), (-139, 57),
                       (-62, 58), (-61, 15), (-114, 15), (-148, 8),
                       (-282, -46), (-302, -49)]
        else:
            outline = [(-317, 38), (-307, 45), (-166, 58), (-143, 57),
                       (-122, 49), (-102, 49), (-86, 57), (-58, 57),
                       (-58, 17), (-99, 16), (-143, 8), (-277, -53), (-302, -57)]
        p(furniture, outline, 40, 4.5)
        top, toe = outline[0], outline[-1]
        p(poly if sport else steel, [(heel, top[1]-3), (top[0]+4, top[1]+3),
                                    (toe[0]+5, toe[1]+2), (toe[0]-9, toe[1]-2)], 42, 2)
        if sport:
            m.slab(dark, -284, 20, -157, 36, 19, 41, 2)
            m.slab(poly, -282, 20, -159, 36, 11, 42, 2)
        elif heavy:
            p('amber', [(-299, 33), (-222, 39), (-170, 33), (-213, 16),
                        (-281, 13), (-305, 20)], 42, 3)
        m.slab(steel, -108, 52, -62, 55, 8, 12)
        m.pin(steel, -233, -6, 10, 43)
        swivel(-233, -6, -23)

    # Folded receiver skin below the crowned cover. The back of the grip
    # tucks into the lip; stamped trigger loop meets a separate catch.
    p(steel, [(-66, 62), (181, 62), (190, 48), (186, 18), (157, 10),
              (74, 8), (57, 6), (-23, 6), (-64, 12)], 36, 2.6)
    m.grip(0, 12, 20 if modern or smg else 28, 99, poly if smg or modern or sport else 'bakelite', 31)
    m.guard(18, 9, 13, 47)
    p(steel, [(55, 11), (76, 11), (77, 0), (72, -13), (63, -12), (60, -3)], 21, 1.5)
    m.slab(edge, 68, -4, 59, -20, 6, 14)
    m.rivet(68, -4, 21, 6)
    p(steel, [(-63, 57), (-60, 70), (-50, 80), (-33, 84), (135, 84),
              (158, 78), (162, 56)], 34, 3)
    m.barrel(steel, -42, 150, 72, 29)
    m.box(edge, -61, 69, 14, 11, 16, 2)
    m.slab(dark, -58, 57, 158, 57, 3.5, 37, .5)
    if modern or smg:
        m.rail(-43, 166, 84)
    elif not short and not sport:
        for z in (-24, 23, 68):
            m.slab(steel, z, 59, z+3, 83, 7, 36, 1)
    # Port, bolt face and hooked handle on the right, scope dovetail on the left.
    m.slab(dark, 27, 59, 142, 59, 15, 4, 1, 18)
    m.slab(edge, 75, 59, 133, 59, 11, 4, 1, 19)
    m.pin(steel, 77, 59, 10, 29, 31)
    m.slab(steel, 77, 59, 69, 62, 10, 10, 1, 42)
    if id != 'akm':
        p(steel, [(-30, 47), (73, 47), (83, 39), (78, 28), (11, 27),
                  (-3, 18), (-23, 21)], 7, 1.4, -20)
        m.slab(edge, -24, 40, 73, 40, 6, 5, .7, -24)
        m.slab(dark, 11, 32, 61, 32, 4, 4, .5, -23)
    p(steel, [(-27, 47), (-16, 53), (83, 32), (102, 31), (104, 24),
              (84, 22), (-22, 34)], 6, 1.2, 20)
    m.slab(edge, 83, 26, 102, 27, 5, 10, .5, 23)
    m.pin(steel, -19, 43, 16, 10, 21)
    m.slab(dark, 96, 19, 137, 20, 10, 37, 1)
    for z, y in [(-54, 52), (-48, 21), (10, 19), (44, 19), (146, 46), (165, 46), (155, 28)]:
        m.rivet(z, y, 36, 6)

    # A single continuous sweep, including the portion hidden by the lips.
    if smg:
        p(poly, [(76, 14), (152, 14), (145, -23), (138, -32),
                 (89, -29), (79, -19)], 39, 3)
        m.slab(dark, 90, -16, 135, -18, 8, 40)
        m.mag('magpoly', 113, -14, 178, 43, 26, 23, 2, 3)
    elif sport:
        p(poly, [(70, 13), (181, 17), (174, -9), (159, -14), (78, -13)], 44, 2.5)
        m.mag('magpoly', 124, 0, 158, 90, 35, 28, 4, 4)
    else:
        m.slab(steel, 78, 10, 151, 11, 9, 37, 1)
        if heavy:
            m.mag('magred', 114, 20, 242, 68, 28, 71, 2, 6)
        elif short:
            m.mag('magred', 114, 20, 179, 65, 27, 42, 1, 5)
        elif modern:
            m.mag('magpoly', 114, 20, 183, 68, 28, 37, 4, 4)
        else:
            m.mag('mag', 114, 20, 185, 69, 27, 70, 5, 7)

    # Barrel and gas tube are visible between the furniture halves.
    brake = tip - (64 if short or modern else 43 if smg or heavy else 29)
    m.barrel(steel, 164, brake+3, 55, 29 if sport else 23 if heavy else 19)
    m.barrel(steel, 168, cap+6, 73, 20)
    p(steel, [(147, 62), (150, 86), (185, 86), (209, 74),
              (212, 56), (191, 43), (171, 42)], 30, 2.5)
    m.rivet(181, 74, 30, 8)
    if modern:
        p(poly, [(172, 55), (184, 62), (cap, 62), (cap+5, 38),
                 (cap-9, 21), (206, 21), (182, 27)], 47, 4)
        p(poly, [(195, 61), (211, 84), (cap-8, 84), (cap, 63)], 39, 3)
        m.rail(208, cap-6, 82)
        m.slab(dark, 204, 24, cap-14, 24, 11, 30, 1.5)
        for z in range(206, cap-26, 32):
            m.slab(dark, z, 46, z+19, 46, 9, 48, 1)
            m.slab(dark, z+8, 71, z+24, 71, 7, 40, 1)
        m.rivet(190, 43, 47, 8)
    elif sport:
        p(poly, [(173, 57), (202, 68), (381, 68), (414, 59),
                 (407, 38), (380, 24), (228, 18), (199, 15), (178, 22)], 48, 5)
        p(poly, [(191, 65), (205, 84), (346, 84), (377, 72), (383, 63)], 38, 3)
        m.slab(dark, 219, 41, 363, 46, 19, 49, 2)
        m.slab(poly, 221, 40, 359, 45, 10, 50, 1.5)
        for z in range(230, 350, 21):
            m.slab(dark, z, 59, z+8, 71, 7, 41, .9)
        m.rivet(394, 52, 48, 9)
    else:
        # Palm swell and raised thumb ledge. Scallop the top edge of the
        # lower handguard so the tube reads through the cooling slots.
        count = 4 if heavy else 2
        lower = [(174, 52), (188, 60)]
        for i in range(count):
            z = 211 + i*(cap-246)/(count-1)
            lower.extend([(z, 60), (z+5, 54), (z+18, 54), (z+22, 60)])
        lower.extend([(cap, 60), (cap, 28), (cap-12, 22), (236, 21),
                      (210, 17), (193, 18), (180, 27)])
        p(furniture, lower, 44, 2)
        crest = 88 if short else 85
        p(furniture, [(201, 63), (204, 76), (215, crest), (cap-21, crest),
                      (cap-10, 79), (cap-6, 63)], 38, 3)
        if smg:
            for z in range(197, 285, 13):
                m.slab(poly, z, 46, z+4, 26, 7, 48, 1)
        else:
            p(furniture, [(186, 42), (210, 45), (cap-18, 42), (cap-12, 36),
                          (cap-38, 29), (223, 26), (199, 23), (189, 29)], 49, 2.5)
        m.box(steel, cap, 44, 10, 41, 46, 2)
        m.barrel(steel, cap-9, cap+5, 74, 26)
    swivel(cap-19 if sport or modern else cap-3, 41, -26)

    # Tangent leaf with open notch, or rear flip ears carried on the cover.
    if modern or short:
        rear = -32 if modern else 86
        m.sight(rear, 89 if modern else 84, 105, False)
    else:
        p(steel, [(127, 85), (130, 95), (190, 88), (198, 80), (164, 78)], 18, 1.5)
        m.slab(edge, 138, 92, 185, 86, 5, 20)
        m.box(steel, 162, 90, 14, 11, 28, 2)
        for side in (-9, 9):
            m.box(steel, 132, 97, 10, 12, 8, 1, side)

    combined = short or smg or modern or sport
    block = cap+17 if combined else cap+54
    front = block if combined else brake-30
    if combined:
        p(steel, [(cap-4, 78), (block+3, 84), (block+13, 78),
                  (block+14, 45), (block+6, 37), (cap+5, 40)], 26, 2)
    else:
        m.barrel(steel, cap, block-12, 74, 19)
        p(steel, [(block-27, 84), (block-12, 84), (block+12, 61),
                  (block+10, 39), (block-11, 39), (block-13, 58),
                  (block-28, 67)], 23, 2)
        m.barrel(steel, block-12, block+13, 55, 28)
        m.rod(edge, cap, 34, front+14, 34, 4, 0, 8)
        m.barrel(steel, front+6, front+20, 34, 8)
    m.rivet(block, 50, 26, 7)
    m.barrel(steel, front-14, front+14, 55, 31 if sport else 28)
    p(steel, [(front-15, 38), (front-10, 65), (front-6, 87),
              (front+6, 87), (front+11, 65), (front+12, 32),
              (front-4, 30), (front-6, 38)], 18, 1.8)
    m.pin(edge, front, 85, 12, 29)
    for x in (-11, 11):
        p(steel, [(front-9, 82), (front-7, 100), (front-2, 107),
                  (front+6, 104), (front+9, 82)], 5, 1, x)
    m.rod(edge, front, 85, front, 102, 4)

    # Folded bipod legs flank the cleaning rod, with offset pressed feet.
    if heavy:
        m.pin(steel, 626, 48, 24, 47)
        m.rivet(626, 48, 47, 12)
        for x in (-19, 19):
            m.rod(steel, 626, 47, 565, 27, 14, x)
            m.rod(steel, 568, 28, 401, 23, 11, x)
            m.rod(edge, 483, 25.5, 471, 25, 15, x)
            p(steel, [(421, 30), (409, 34), (389, 33), (384, 8),
                      (396, 4), (405, 17), (421, 19)], 17, 2, x)
        m.pin(steel, 410, 28, 9, 43)

    m.barrel(edge, brake-5, brake+6, 55, 32 if sport else 25)
    if short:
        m.barrel(steel, brake+4, tip-27, 55, 32)
        m.barrel(steel, tip-31, tip, 55, 24, 16)
        m.barrel(steel, tip-10, tip-2, 55, 29)
    elif id == 'akm':
        m.barrel(steel, brake+3, tip-11, 55, 22, 11)
        p(steel, [(tip-17, 53), (tip-7, 53), (tip, 44), (tip-17, 44)], 17, 1)
    elif sport:
        m.barrel(steel, brake, tip, 55, 34, 23)
        m.barrel(edge, tip-11, tip-7, 55, 35)
    else:
        m.barrel(steel, brake+4, tip, 55, 30 if modern else 26, 14)
        for z in range(brake+14, tip-5, 12):
            m.slab(dark, z, 49, z+3, 61, 6, 30 if modern else 26, .7)
