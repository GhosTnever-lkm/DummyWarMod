"""Shared visual language for mouldings, furniture and removable parts."""
from math import hypot

class Furniture:
    def guard(self,z,y,width=12,length=48):
        l=length
        p=[(-3,4),(1,4),(2,-14),(6,-19),(l-9,-19),(l-4,-16),(l-1,4),(l+4,4),(l+1,-17),(l-5,-23),(l-13,-25),(9,-24),(1,-21),(-3,-14)]
        self.profile('steel',[(z+u,y+v) for u,v in p],width,.9)
        self.profile('edge',[(z+u,y+v) for u,v in [(10,5),(19,5),(14,-5),(14,-10),(19,-16),(16,-16),(10,-11),(9,-4)]],6,.7)
        self.pin('edge',z+13,y+3,5,width+1)

    def grip(self,z,y,lean=23,height=95,mat='black',width=29):
        def at(u,h):return z+u-lean*h,y-height*h
        p=[(-16,-.09),(18,-.09),(20,.11),(15,.18),(14,.3),(17,.4),(16,.78),(20,.95),(18,1),(-19,1),(-22,.92),(-19,.76),(-20,.52),(-17,.31),(-12,.19),(-12,.12),(-20,.07)]
        self.profile(mat,[at(u,h) for u,h in p],width,3)
        trim='rubber' if mat=='black' else 'black'
        self.profile(trim,[at(u,h) for u,h in [(-20,.945),(19,.945),(19,1),(-18,1.025),(-21,.99)]],width+.7,1)
        panel='rubber' if mat in ('black','rubber') else mat
        self.profile(panel,[at(u,h) for u,h in [(-8,.24),(8,.24),(12,.42),(10,.87),(-13,.87),(-14,.59)]],width+1.1,1)
        for i in range(10 if self.lod<2 else 0):
            h=.38+i*.048
            self.slab(mat,*at(-11,h+.032),*at(9,h),1.6,width+2.4,.25)
        self.pin('edge',*at(0,.288),4.6,width+2.2,n=10)

    def mag(self,mat,z,y,length,depth=63,width=25,bend=24,ribs=3,tilt=0):
        # A single curved shell. The heel and each flute share the same smooth centreline.
        # Its local pivot is the feed end, so scaling an extended mag never unseats it.
        self.magPivot=(0,y,z)
        def at(t,u):
            dz=tilt+2*bend*t;h=hypot(length,dz)
            return z+t*(tilt+bend*t)+length*u/h, y-length*t+dz*u/h
        def band(t0,t1,offset,span,w,bevel,samples,x=0):
            samples=max(1,samples>>self.lod)
            ts=[t0+(t1-t0)*i/samples for i in range(samples+1)]
            p=[at(t,offset+span/2) for t in ts]+[at(t,offset-span/2) for t in ts[::-1]]
            self.profile(mat,p,w,bevel,x)
        band(0,1,0,depth,width,2.2,16)
        band(.08,.11,0,depth+1.2,width+1.2,.55,2)
        band(.18,.22,0,depth+2,width+2,.8,2)
        band(.94,.967,0,depth+1,width+.9,.7,2)
        band(.965,1.01,0,depth+4,width+4,.9,2)
        for i in range(ribs if self.lod<2 else 0):
            u=depth*(.69*(i/max(1,ribs-1)-.5)) if ribs>1 else 0
            band(.255,.905,u,min(6.5,depth*.48/ribs),width+2.6,1.0,10)
        if mat in ('magpoly','magolive'):
            for t in [.45,.68]:band(t,t+.027,0,depth+1.6,width+2.9,.6,1)
        if mat=='mag':band(.12,.955,-depth*.481,depth*.084,width+1.3,.65,12)
        self.pin(mat,*at(.89,-depth*.427),3.2,width+2.35,n=8)

    def sight(self,z,base_y,top_y,front=True):
        h=top_y-base_y
        self.box('steel',z,base_y+2,20,6,21,1)
        self.pin('edge',z,base_y+2,4.5,23,n=10)
        for side in [-1,1]:
            self.profile('steel',[(z-7,base_y+2),(z+7,base_y+2),(z+4,top_y-1),(z-2,top_y)],3,.6,side*7)
        if front:
            self.box('black',z,base_y+h*.5,4,h,2.4,.4)
        else:
            self.box('steel',z,top_y-6,7,6,14,.7)
            self.pin('edge',z,top_y-7,6,20,n=10)

    def stock(self,z,y,kind='carbine'):
        # Separate sloping comb and open brace, with a serrated heel.
        def shape(mat,points,width,b):self.profile(mat,[(z+u,y+v) for u,v in points],width,b)
        self.barrel('steel',z-190,z+6,y,29)
        self.barrel('edge',z-12,z,y,36)
        self.box('black',z-86,y-14,151,10,11,1)
        for i in range(5):self.pin('shadow',z-27-11*i,y-15,5,12,n=8)
        mat='fde' if kind=='fde' else 'black'
        shape(mat,[(-226,15),(-203,22),(-90,22),(-74,12),(-74,-17),(-99,-26),(-133,-26),(-184,-19),(-213,-63),(-212,-86),(-225,-85)],44,3)
        shape(mat,[(-221,-68),(-129,-22),(-103,-24),(-218,-84)],25,2)
        shape('rubber',[(-234,12),(-225,18),(-221,-86),(-235,-88)],41,2)
        shape(mat,[(-200,16),(-99,16),(-82,6),(-87,-5),(-212,-5)],48,1.8)
        self.slab('rubber',z-189,y+4,z-105,y+4,9,48.8,.55)
        self.box('steel',z-118,y-29,51,9,18,1.6)
        self.pin('edge',z-123,y-22,8,47)
        self.pin('shadow',z-210,y-20,14,45)
        self.pin('edge',z-210,y-20,8,46)
        for i in range(8):self.box('rubber',z-235,y+6-i*12,4,5,32,0)
