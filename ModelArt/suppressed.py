"""Suppressed family: side profiles in ModelArt coordinates."""


def build(m, id):
    if id in ('asval', 'vss'):
        _nine(m, id == 'vss')
    elif id == 'mp5sd':
        _sd(m)
    elif id == 'dvl10':
        _diver(m)
    else:
        raise ValueError(id)


def _pad(m, z, top, bottom):
    mid = (top + bottom) / 2
    m.profile('rubber', [(z, top-7), (z+7, top), (z+19, top-1),
                         (z+19, bottom+2), (z+9, bottom), (z+1, bottom+5),
                         (z+4, mid-15), (z+4, mid+16)], 37, 2)
    for y in (top-18, bottom+18):
        m.rivet(z+12, y, 37)


def _walnut(m):
    # Carved comb, palm swell and swept return form one large thumb opening.
    _pad(m, -319, 55, -77)
    m.profile('wood', [(-303, 53), (-240, 55), (-166, 54), (-104, 49),
                       (-49, 52), (-37, 43), (-41, 23), (-75, 18),
                       (-129, 21), (-207, 17), (-229, 10), (-240, -5),
                       (-243, -25), (-237, -42), (-221, -53), (-192, -57),
                       (-69, -59), (-42, -51), (-29, -69), (-52, -84),
                       (-143, -80), (-241, -79), (-303, -74)], 34, 3)
    m.profile('wood', [(-84, 30), (-12, 30), (21, 12), (18, -6),
                       (9, -15), (-8, -62), (-5, -76), (-12, -90),
                       (-53, -90), (-72, -78), (-79, -59), (-62, -53),
                       (-49, -32), (-43, -10), (-48, 6), (-59, 14),
                       (-86, 20)], 36, 3)
    m.profile('amber', [(-297, 47), (-220, 49), (-147, 47), (-79, 40),
                        (-91, 33), (-209, 31), (-237, 25), (-252, 12),
                        (-266, -11), (-282, -14), (-294, -3)], 35, 1.8)
    m.slab('wood', -281, 34, -174, 40, 3, 35.8, .25)
    m.slab('amber', -268, -64, -90, -70, 5, 35, .4)
    m.slab('amber', -14, 2, -40, -69, 22, 37, 1)
    for z, y, w in [(-268, -41, 34), (-27, -34, 37), (-64, 32, 36)]:
        m.rivet(z, y, w, 8)
    m.slab('shadow', -287, -29, -287, -50, 6, 35)


def _folder(m):
    _pad(m, -305, 55, -65)
    m.profile('steel', [(-290, 53), (-275, 53), (-263, 41), (-268, 24),
                        (-273, -33), (-257, -48), (-266, -61), (-290, -61)], 24, 2)
    m.rod('steel', -277, 42, -49, 45, 15)
    m.rod('black', -251, 42.3, -111, 44.2, 17)
    m.rod('steel', -275, -52, -50, 21, 14)
    m.rod('edge', -258, -46.5, -243, -41.6, 16)
    m.profile('steel', [(-85, 51), (-42, 57), (-39, 11), (-78, 4),
                        (-85, 16), (-75, 26), (-75, 37)], 26, 2)
    m.rod('edge', -59, 9, -59, 57, 18)
    m.rod('steel', -59, 24, -59, 42, 21)
    m.rivet(-277, 38, 24, 7)
    m.rivet(-277, -47, 24, 7)
    m.grip(0, 12, 25, 104, 'black', 32)


def _nine(m, vss):
    if vss:
        _walnut(m)
    else:
        _folder(m)
    # Narrow stamped lower with shouldered well and inset removable magazine.
    m.profile('steel', [(-55, 54), (164, 56), (170, 30), (154, 17),
                        (142, 14), (137, 0), (73, -4), (64, 6),
                        (24, 6), (12, 11), (-35, 12), (-55, 21)], 38, 2.5)
    m.guard(16, 9, 14, 51)
    m.slab('steel', 67, 9, 60, -13, 9, 17)
    m.box('black', 106, 4, 72, 13, 40, 2)
    m.mag('magpoly', 106, 11, 99 if vss else 165, 59, 27, 8 if vss else 33, 3, 3)
    m.profile('steel', [(-54, 48), (-49, 62), (-31, 72), (124, 72),
                        (140, 65), (166, 64), (166, 46)], 40, 3)
    m.barrel('steel', -28, 124, 62, 26)
    m.slab('shadow', -34, 48, 119, 48, 3, 40.8, .25)
    m.slab('shadow', 30, 57, 116, 57, 12, 3, .6, 20)
    m.slab('edge', 67, 57, 113, 57, 9, 3, .5, 21)
    m.pin('steel', 64, 57, 10, 24, 31)
    m.pin('edge', 64, 57, 13, 8, 43)
    m.profile('black', [(-38, 39), (56, 39), (62, 32), (53, 22),
                        (-23, 22), (-38, 29)], 5, 1, -20)
    m.slab('edge', -30, 34, 50, 34, 4, 3, .3, -23)
    m.slab('steel', -19, 31, 14, 15, 8, 5, .5, 20)
    for z, y in [(-44, 33), (-19, 31), (48, 29), (78, 15), (130, 18), (145, 38)]:
        m.rivet(z, y, 46 if z in (-19, 48) else 38, 6)
    m.rail(-28, 112, 74)
    # Flared lower hand stop and waisted polymer fore-end under the jacket.
    m.barrel('steel', 150, 568, 55, 41)
    m.profile('black', [(145, 45), (189, 48), (209, 40), (283, 39),
                        (295, 46), (308, 44), (310, 23), (301, 10),
                        (178, 9), (162, 5), (149, 12)], 49, 2.8)
    m.slab('rubber', 178, 24, 286, 24, 16, 50, .8)
    for z in range(188, 283, 11):
        m.slab('black', z, 18, z+5, 30, 4, 51, .3)
    m.rivet(159, 25, 49, 7)
    m.barrel('black', 151, 172, 55, 46)
    m.barrel('edge', 170, 176, 55, 45)
    m.profile('steel', [(176, 70), (191, 82), (235, 82), (251, 69)], 23, 2)
    m.slab('edge', 184, 85, 228, 81, 5, 18)
    m.box('steel', 207, 85, 13, 10, 24)
    m.sight(182, 76, 94, False)
    m.barrel('black', 300, 313, 55, 44)
    m.barrel('steel', 505, 531, 55, 45)
    m.sight(518, 74, 94)
    m.barrel('black', 552, 570, 55, 43)
    m.barrel('edge', 570, 574, 55, 40, 14)


def _sd(m):
    # Retractable twin slide tucked into the stamped channels.
    _pad(m, -278, 74, -21)
    m.profile('black', [(-262, 71), (-246, 68), (-231, 54), (-231, 36),
                        (-246, 25), (-252, -9), (-262, -17)], 41, 2)
    for x in (-17, 17):
        m.slab('steel', -248, 46, 36, 46, 14, 7, 1, x)
        m.slab('edge', -231, 49, -69, 49, 2, 8, .15, x)
    m.profile('steel', [(-58, 62), (161, 62), (168, 34), (147, 19),
                        (101, 17), (79, 23), (-49, 26)], 35, 2)
    m.barrel('steel', -57, 162, 59, 34)
    m.profile('black', [(-72, 70), (-61, 77), (-47, 76), (-43, 27),
                        (-55, 19), (-69, 27)], 45, 2)
    m.rivet(-57, 35, 45, 8)
    m.profile('black', [(-48, 34), (80, 34), (87, 12), (69, 2), (26, 4),
                        (18, -13), (-19, -9), (-26, 8), (-44, 16)], 37, 2)
    m.grip(0, 7, 30, 98, 'black', 32)
    m.guard(17, 7, 15, 52)
    m.pin('edge', -5, 19, 14, 40)
    m.slab('steel', -5, 19, -25, 11, 9, 44)
    for z, y in [(4, 28), (10, 21), (9, 13)]:
        m.slab('accent', z, y, z+5, y, 2, 38, .15)
    m.profile('steel', [(73, 32), (130, 32), (137, 18), (141, -22),
                        (82, -29), (76, -20)], 36, 2)
    m.slab('steel', 84, -24, 139, -18, 8, 38)
    m.rivet(84, 4, 37, 8)
    m.slab('shadow', 99, 11, 122, 14, 8, 37)
    m.slab('steel', 78, -8, 71, -24, 7, 19)
    m.mag('mag', 110, -12, 146, 41, 24, 28, 2, 10)
    m.slab('shadow', 47, 53, 114, 53, 16, 4, .7, 18)
    m.slab('edge', 77, 53, 111, 53, 12, 3, .7, 20)
    m.slab('steel', 51, 42, 148, 42, 6, 38)
    m.rail(-16, 125, 75)
    m.box('steel', -35, 77, 33, 10, 22)
    m.rod('steel', -37, 80, -35, 91, 19)
    m.rod('black', -35, 90, -32, 106, 16)
    m.pin('shadow', -33, 100, 6, 17)
    # Charging tube above the broad ribbed SD sleeve.
    m.barrel('steel', 142, 492, 55, 44)
    m.barrel('black', 149, 341, 54, 62)
    for z in range(162, 332, 9):
        m.barrel('rubber', z, z+5, 54, 65, n=16)
    m.barrel('steel', 337, 347, 55, 61)
    m.barrel('edge', 347, 351, 55, 48)
    m.barrel('black', 483, 496, 55, 45)
    m.barrel('steel', 496, 500, 55, 42, 13)
    m.profile('steel', [(129, 72), (159, 87), (327, 87), (331, 75)], 17, 1)
    m.barrel('steel', 152, 333, 86, 15)
    m.slab('shadow', 174, 87, 265, 87, 5, 17)
    m.pin('steel', 254, 87, 9, 28, -18)
    m.slab('black', 239, 89, 260, 89, 13, 17, 1, -32)
    m.sight(320, 88, 106)
    m.rivet(143, 35, 35, 6)


def _diver(m):
    # Adjustable comb and heel on a deep, open olive folding chassis.
    _pad(m, -327, 80, -49)
    m.box('steel', -306, 16, 15, 116, 31, 3)
    for y in (39, -11):
        m.barrel('edge', -303, -244, y, 13)
        m.barrel('steel', -296, -281, y, 18)
    m.profile('olive', [(-271, 52), (-256, 62), (-211, 62), (-198, 52),
                        (-105, 53), (-85, 62), (-60, 59), (-52, 31),
                        (-102, 25), (-212, 27), (-230, 15), (-231, -13),
                        (-246, -28), (-271, -25)], 35, 3)
    m.profile('olive', [(-258, -25), (-234, -7), (-173, -4), (-108, 34),
                        (-67, 36), (-81, 17), (-169, -22), (-238, -32)], 27, 2)
    m.slab('shadow', -212, -15, -177, -13, 5, 28)
    for z in (-222, -138):
        m.rod('edge', z, 46, z, 76, 12)
        m.rivet(z, 40, 35, 8)
    m.profile('black', [(-259, 74), (-237, 84), (-131, 84), (-102, 73),
                        (-113, 65), (-243, 65)], 41, 2.5)
    m.slab('rubber', -236, 76, -134, 76, 9, 42)
    m.pin('steel', -251, 0, 20, 41)
    m.rivet(-251, 0, 41, 10)
    m.rod('steel', -64, 15, -64, 63, 24)
    m.profile('olive', [(-61, 52), (172, 47), (184, 20), (161, -9),
                        (71, -10), (60, 7), (22, 8), (14, 1), (-20, 3),
                        (-34, 15), (-62, 17)], 46, 3)
    m.grip(0, 9, 15, 109, 'black', 34)
    m.guard(17, 10, 16, 49)
    m.box('black', 116, -6, 93, 14, 47, 2)
    m.mag('magpoly', 117, 1, 88, 78, 32, 2, 3, 2)
    m.slab('steel', 71, 7, 65, -19, 8, 19)
    m.barrel('steel', -54, 178, 55, 42)
    m.barrel('black', -63, -38, 55, 38)
    m.rail(-33, 165, 75)
    m.slab('shadow', 51, 55, 144, 55, 22, 5, 1, 20)
    m.slab('edge', 57, 55, 137, 55, 15, 4, .8, 22)
    m.pin('steel', 16, 54, 16, 32, 32)
    m.rod('edge', 16, 54, -7, 13, 11, 46)
    m.rod('black', -4, 19, -14, 0, 24, 46)
    for z in (-43, 31, 88, 145):
        m.rivet(z, 25, 46, 8)
    m.slab('black', 96, 12, 136, 12, 6, 47)
    # Slotted nose and separate collars break up the long cylindrical silhouette.
    m.barrel('steel', 165, 365, 55, 33)
    m.profile('olive', [(152, 45), (321, 42), (338, 32), (331, 14),
                        (312, 6), (171, 6), (153, 12)], 49, 2.5)
    for z in range(185, 309, 34):
        m.slab('shadow', z, 26, z+18, 26, 10, 50)
        m.slab('steel', z, 24, z+18, 24, 4, 50.6, .25)
    m.box('steel', 250, 5, 105, 8, 21)
    m.rivet(322, 25, 49, 8)
    m.barrel('steel', 353, 659, 55, 48)
    m.barrel('black', 347, 372, 55, 51)
    for z in (352, 359, 366, 630, 637, 644):
        m.barrel('rubber', z, z+3, 55, 52)
    m.barrel('black', 625, 656, 55, 50)
    m.barrel('edge', 659, 663, 55, 45, 16)
