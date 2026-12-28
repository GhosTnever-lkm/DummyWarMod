"""Game meshes for the Unity DWM1 importer. Coordinates: profile (z,y), mesh (x,y,z)."""
from collections import defaultdict
from math import cos, sin, pi, hypot, atan2
from pathlib import Path
from importlib import import_module
import sys, struct, numpy as np

# Base tint, metal and gloss. Unity adds grain and normal detail at load time.
PALETTE = {
 'steel': ('26282b', .62, .50), 'edge': ('50555a', .67, .52), 'black': ('242627', .06, .29),
 'rubber': ('18191a', .01, .20), 'shadow': ('0e1012', .20, .29), 'accent': ('7f7d77', .65, .44),
 'wood': ('753b20', .03, .33), 'amber': ('9b542a', .04, .36), 'bakelite': ('833e25', .14, .36),
 'fde': ('917e62', .09, .32), 'olive': ('4a5142', .07, .29), 'brass': ('af803f', .51, .50),
 'worn': ('393c3e', .61, .49), 'parker': ('353937', .49, .33),
 'walnut': ('60381f', .04, .30), 'oxide': ('32343a', .55, .44),
 'grip': ('292723', .04, .23), 'sand': ('88785e', .28, .37),
 'mag': ('292b2d', .57, .45), 'magpoly': ('28292a', .06, .24), 'magred': ('964524', .16, .35), 'magolive': ('464b3b', .07, .26)
}
# Texture set per material, an index into textures.NAMES. Written to the ART2 footer.
SURFACE = {'steel': 0, 'mag': 0, 'black': 1, 'magpoly': 1, 'wood': 2, 'amber': 2, 'rubber': 3, 'shadow': 3,
           'parker': 0, 'oxide': 0, 'walnut': 2, 'grip': 3, 'sand': 4,
           'fde': 4, 'olive': 4, 'magolive': 4, 'bakelite': 4, 'magred': 4, 'edge': 5, 'accent': 5, 'brass': 5, 'worn': 5}
FAMILIES = {'kalash':'akm aks74u vityaz rpk74 ak12 saiga12', 'carbines':'hk416 m4a1 scarh m110 x95',
            'suppressed':'asval vss mp5sd dvl10', 'heavy':'m82 pkp m249 awm', 'compact':'mp7 p90 vector ks23 aps g19 deagle',
            'classic_longarms':'urgi uar10 svd pkm m60', 'classic_sidearms':'g17 m1911 mp153 m4super vepr12 rgm40 rpg7'}
FAMILIES['kalash'] += ' ak74 ak74m ak200'
PISTOLS = ('g19','g17','m1911','aps','deagle')

def orient(a,b,c):
    return (b[0]-a[0])*(c[1]-a[1])-(b[1]-a[1])*(c[0]-a[0])

def ears(p):
    remaining=list(range(len(p)))
    while len(remaining)>2:
        for i,b in enumerate(remaining):
            a,c=remaining[i-1],remaining[(i+1)%len(remaining)]
            if orient(p[a],p[b],p[c])<1e-7: continue
            if any(min(orient(p[a],p[b],p[k]),orient(p[b],p[c],p[k]),orient(p[c],p[a],p[k]))>=-1e-7
                   for k in remaining if k not in (a,b,c)): continue
            yield a,b,c
            remaining.pop(i)
            break
        else: raise ValueError('Crossed profile: '+str(p))

def inset(poly,b):
    result=[]
    for i,(z,y) in enumerate(poly):
        def normal(a,c):
            dy=c[1]-a[1];dz=c[0]-a[0];L=hypot(dz,dy)
            return (-dy/L,dz/L)
        u,v=normal(poly[i-1],poly[i]);r,t=normal(poly[i],poly[(i+1)%len(poly)])
        f=b/max(.65,1+u*r+v*t)
        result.append((z+(u+r)*f,y+(v+t)*f))
    return result

class Mesh:
    def __init__(self):
        self.groups=defaultdict(list)
        self.magPivot=None
        self.wear=True  # rub the finish off steel rims; off for pistols, whose slide moves as one submesh
        self.muzzle=(0,0)
        self.lod=0  # 0 = close-up art, 1 = mid distance, 2 = far; same silhouette and finishes at every level

    def segments(self,n,diameter):
        """Facets for a round part. A multiple of 4 keeps the top, bottom and side extremes, so bounds and rig points stay put."""
        if self.lod==0:
            # 16+ facets put neighbouring normals under the 25 degree weld angle, so small rods shade round instead of faceted.
            n=max(n,16 if diameter<8 else 24 if diameter<20 else 32)
            return min(48,-(-n//4)*4)
        n=max(4,round(n*(.45 if self.lod==1 else .25)))
        if self.lod==1 and diameter>=10:n=max(n,12)
        return max(8 if self.lod==1 else 4,-(-n//4)*4)

    def fold(self):
        """Far level: move trim finishes into the body finish they sit on, so the gun needs fewer draw calls.
        Their parts stay in place; only the tint changes, and that is under a pixel at that range."""
        if self.lod<2:return
        body='steel' if self.groups.get('steel') else 'black' if self.groups.get('black') else None
        if body is None:return
        for trim in ('edge','accent','worn','shadow','rubber'):
            into='black' if trim in ('shadow','rubber') and self.groups.get('black') else body
            if trim!=into and trim in self.groups:self.groups[into].extend(self.groups.pop(trim))

    def quad(self,mat,a,b,c,d):
        self.groups[mat].extend(((a,b,c),(a,c,d)))

    def profile(self,mat,points,width,bevel=1,x=0):
        p=list(points)
        if p[0]==p[-1]:p.pop()
        for i in reversed(range(len(p))):
            if len(p)>3 and abs(orient(p[i-1],p[i],p[(i+1)%len(p)]))<1e-7:p.pop(i)
        if sum(orient((0,0),p[i-1],v) for i,v in enumerate(p))<0:p.reverse()
        n=len(p);w=width*.5
        b=min(w*.72,bevel,min(hypot(z-p[i-1][0],y-p[i-1][1]) for i,(z,y) in enumerate(p))*.33)
        if self.lod==2:b=0  # far away a rim is under a pixel
        if b>0:
            for _ in range(6):
                q=inset(p,b)
                try: tri=list(ears(q));break
                except ValueError:b*=.5
            else:b=0
        if b<=0:q=p;tri=list(ears(p));b=0
        def rim(v,pts):return [(x+v,y,z) for z,y in pts]
        left,right=rim(-w,q),rim(w,q)
        for a,c,d in tri:self.groups[mat].extend(((left[a],left[c],left[d]),(right[d],right[c],right[a])))
        rings=[left,rim(b-w,p),rim(w-b,p),right] if b else [left,right]
        # Round the rim as a quarter circle: 22-30 degree facets weld into one soft highlight; one plain chamfer at mid distance.
        steps=(4 if b>=1.5 else 3 if b>=.8 else 1) if self.lod==0 else 1
        for k in range(1,steps):
            a=k*pi/2/steps;along,inward=b-b*cos(a),b-b*sin(a)
            mid=inset(p,inward);rings.insert(k,rim(along-w,mid));rings.insert(len(rings)-k,rim(w-along,mid))
        for k,(l,r) in enumerate(zip(rings,rings[1:])):
            skin='worn' if self.wear and not self.lod and mat=='steel' and b>=.8 and k in (0,len(rings)-2) else mat
            for j in range(n):self.quad(skin,l[j-1],r[j-1],r[j],l[j])

    def box(self,mat,z,y,length,height,width,bevel=1,x=0):
        a,b=z-length*.5,z+length*.5;c,d=y-height*.5,y+height*.5
        t=min(bevel,.29*height,.29*length)
        shape=[(a+t,c),(b-t,c),(b,c+t),(b,d-t),(b-t,d),(a+t,d),(a,d-t),(a,c+t)] if t>0 else [(a,c),(b,c),(b,d),(a,d)]
        self.profile(mat,shape,width,bevel,x)

    def slab(self,mat,z1,y1,z2,y2,height,width,bevel=.6,x=0):
        a=atan2(y2-y1,z2-z1)-pi/2;r=height*.5
        k=5 if self.lod==0 else 2 if self.lod==1 else 1
        p=[(z+r*cos(a+i*pi/k),y+r*sin(a+i*pi/k)) for z,y,j in [(z2,y2,0),(z1,y1,k)] for i in range(j,j+k+1)]
        self.profile(mat,p,width,bevel,x)

    def cylinder(self,mat,a,b,diameter,n,bore=0):
        # Build a revolved profile with inset rim, actual cavity and flat end faces.
        def unit(v):return v/np.linalg.norm(v)
        if self.lod and diameter<(4.5 if self.lod==2 else 2.5):return  # pins and screw heads vanish below a pixel
        n=self.segments(n,diameter)
        if self.lod==2 and bore:bore=0  # a far muzzle reads as a dark cap
        d=np.subtract(b,a);L=np.linalg.norm(d);axis=unit(d)
        u=unit(np.cross(axis,[0,1,0] if abs(axis[1])<.9 else [1,0,0]));v=np.cross(axis,u)
        dirs=np.array([cos(2*i*pi/n)*u+sin(2*i*pi/n)*v for i in range(n)])
        r=diameter*.5;t=min(.75,.09*r,L*.19,(diameter-bore)*.22)
        if t<=0:raise ValueError((a,b,diameter,bore))
        prev=None
        for dist,rad in [(0,r-t),(t,r),(L-t,r),(L,r-t)]+([(L,bore*.5),(L-min(L*.85,r*2),bore*.5)] if bore else []):
            ring=(a+axis*dist+dirs*rad).tolist()
            for i in range(n):
                if prev is None:self.groups[mat].append((a,ring[i],ring[i-1]))
                else:self.quad('shadow' if bore and dist<L and prevdist==L else mat,prev[i-1],prev[i],ring[i],ring[i-1])
            prev=ring;prevdist=dist
        cap=(a+axis*dist).tolist()
        for i in range(n):self.groups['shadow' if bore else mat].append((cap,ring[i-1],ring[i]))

    def rod(self,mat,z1,y1,z2,y2,diameter,x=0,n=12):
        self.cylinder(mat,(x,y1,z1),(x,y2,z2),diameter,n)

    def barrel(self,mat,z1,z2,y,diameter,bore=0,x=0,n=28):
        if bore and not x and z2>self.muzzle[0]:self.muzzle=(z2,y)
        self.cylinder(mat,(x,y,z1),(x,y,z2),diameter,n,bore)

    def pin(self,mat,z,y,diameter,width,x=0,n=12):
        self.cylinder(mat,(x-width*.5,y,z),(x+width*.5,y,z),diameter,n)

    def rivet(self,z,y,width,diameter=5):
        if self.lod==2:return self.pin('edge',z,y,diameter,width+1.7)
        self.pin('shadow',z,y,diameter+1,width+.85,n=16)
        self.pin('edge',z,y,diameter,width+1.7,n=16)
        self.box('shadow',z,y,diameter*.59,.85,width+1.9,0)

    def rail(self,z1,z2,base_y,width=21):
        self.box('steel',(z1+z2)/2,base_y+1.3,abs(z2-z1),4.4,width-3,.8)
        count=max(1,int(abs(z2-z1)/10)) if self.lod<2 else 1;step=(z2-z1)/count
        # Dovetail teeth: sloped flanks and a flat crown, same 7 mm height as before.
        w=width*.5;b=base_y;s=[(-w+2.4,b+2.6),(w-2.4,b+2.6),(w,b+4.6),(w-1.6,b+7),(-w+1.6,b+7),(-w,b+4.6)]
        for i in range(count):
            c=z1+(i+.5)*step;h=abs(step)*(.265 if self.lod<2 else .5);lo=[(x,y,c-h) for x,y in s];hi=[(x,y,c+h) for x,y in s]
            for j in range(6):self.quad('steel',lo[j-1],lo[j],hi[j],hi[j-1])
            for j in range(1,5):self.groups['steel'].extend(((lo[0],lo[j+1],lo[j]),(hi[0],hi[j],hi[j+1])))
