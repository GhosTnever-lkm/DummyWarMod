"""Rebuild this mod's original DWM1 game art into staging. Does not modify the game."""
from pathlib import Path
import struct, sys, importlib
import numpy as np
from art import Mesh, PALETTE, FAMILIES, SURFACE, PISTOLS
from collections import defaultdict
from forms import Furniture
from markings import stamp
from details import dress

def surface(t):
    """Positions, welded normals and per-face UVs for one finish, exactly as the DWM1 body stores them."""
    n=np.cross(t[:,1]-t[:,0],t[:,2]-t[:,0]);length=np.linalg.norm(n,axis=1)
    normals=np.repeat(n/length[:,None],3,axis=0)
    v=t.reshape(-1,3)
    # Weld shading across facets up to 30 degrees (rounded rims, round parts). 45 degree chamfers and separation lines stay sharp.
    _,inv=np.unique(np.round(v,4),axis=0,return_inverse=True);inv=inv.ravel()
    w=np.zeros((inv.max()+1,3));np.add.at(w,inv,normals)
    avg=w[inv];avg/=np.maximum(1e-8,np.linalg.norm(avg,axis=1)[:,None]);smooth=np.sum(avg*normals,axis=1)>.86
    normals[smooth]=avg[smooth]
    # Project per face, so a triangle never mixes two planes. One texture tile is 120 mm.
    axis=np.repeat(np.argmax(abs(n),axis=1),3)
    uv=np.c_[np.where(axis==2,v[:,0],v[:,2]),np.where(axis==1,v[:,0],v[:,1])]/120
    return v,normals,uv

def faces(key,name,groups):
    t=np.array(groups.get(name,[]),dtype=float).reshape(-1,3,3)
    if not len(t):return t
    n=np.cross(t[:,1]-t[:,0],t[:,2]-t[:,0]);length=np.linalg.norm(n,axis=1)
    if not np.all(np.isfinite(t)) or np.any(length<1e-6):raise ValueError((key,name,'degenerate faces',t[length<1e-6][:2]))
    return t

def pack_lods(key,materials,levels):
    """DWL1: distance levels of one gun. Same finishes in the same order as its DWM1 body; an empty finish hides that part at that level."""
    out=bytearray(struct.pack('<4sII',b'DWL1',len(levels),len(materials)))
    for groups in levels:
        extra=set(groups)-set(materials)
        if extra:raise ValueError((key,'finish missing from the close model',extra))
        for name in materials:
            t=faces(key,name,groups)
            if not len(t):out.extend(struct.pack('<I',0));continue
            v,normals,uv=surface(t)
            if len(v)>65000:raise ValueError((key,name,len(v)))
            out.extend(struct.pack('<I',len(v)))
            out.extend((v*.001).astype('<f4').tobytes());out.extend(normals.astype('<f4').tobytes());out.extend(uv.astype('<f4').tobytes())
    return bytes(out)

class Prop(Furniture,Mesh):
    # Split at authoring boundaries. No slicing a finished mesh or collapsing vertices in Unity.
    roles = ('body','stock','guard','rear','grip','cap','bolt')
    def __init__(self):
        super().__init__()
        self.regions = {'body':self.groups}
        self.rig = None
        self.shift_y = 0

    def section(self, name='body'):
        if name not in self.roles: raise ValueError(name)
        self.groups = self.regions.setdefault(name,defaultdict(list))

    def fit(self, joint, sleeve, lower, upper, lip=0):
        # z,y on the stock end, z0,z1,y,nominal radius on the sleeve, lower z, upper z/y and forward shoulder.
        self.rig = (*joint,*sleeve,lower,*upper,lip)

    def finish(self):
        packed={}
        for key,parts in self.regions.items():
            self.groups=parts
            if key=='bolt':
                parts=defaultdict(list,steel=[t for group in parts.values() for t in group])
                self.groups=parts
            self.fold()
            for material,triangles in parts.items():
                if not triangles: continue
                packed[material if key=='body' else key+'/'+material] = ((np.array(triangles)+[0,self.shift_y,0]).tolist()
                                                                        if self.shift_y else triangles)
        self.groups=packed
        if self.shift_y:
            if self.magPivot:self.magPivot=(0,self.magPivot[1]+self.shift_y,self.magPivot[2])
            self.muzzle=(self.muzzle[0],self.muzzle[1]+self.shift_y)

    def export(self,key,dest,levels=()):
        materials=sorted(self.groups,key=lambda k:(k.startswith('mag'),k!='steel',k))
        mags=[k for k in materials if k.startswith('mag')]
        if len(mags)>1:raise ValueError((key,mags))
        verts=[];pivot=(0,0,0);tag=255;bolt=255;planes=[]
        out=bytearray(struct.pack('<4sI',b'DWM1',len(materials)))
        for i,name in enumerate(materials):
            tint,metal,gloss=PALETTE[name.split('/')[-1]]
            v,normals,uv=surface(faces(key,name,self.groups))
            verts.append(v)
            if len(v)>65000:raise ValueError((key,name,len(v)))
            if name in mags:
                tag=i
                pivot=self.magPivot or (0,np.max(v[:,1]),(np.min(v[:,2])+np.max(v[:,2]))*.5)
            if name=='steel' and key in PISTOLS or name=='bolt/steel':bolt=i
            rgb=[c/255 for c in bytes.fromhex(tint)]
            out.extend(struct.pack('<6fI',*rgb,1,metal,gloss,len(v)))
            out.extend((v*.001).astype('<f4').tobytes())
            out.extend(normals.astype('<f4').tobytes())
            out.extend(uv.astype('<f4').tobytes())
        allv=np.vstack(verts);lo=allv.min(axis=0);hi=allv.max(axis=0)
        if hi[2]<60 or np.max(np.abs(allv))>1700:raise ValueError((key,lo,hi))
        if mags:
            magazine=verts[tag];body=np.vstack(verts[:tag]).reshape(-1,3,3)
            # Use triangles spanning the well. Its side vertices can all lie outside the magazine.
            near=body[(body[:,:,2].max(1)>=magazine[:,2].min())&(body[:,:,2].min(1)<=magazine[:,2].max())]
            if not len(near) or near[:,:,1].min()>magazine[:,1].max()+1:raise ValueError((key,'magazine floats'))
        # Optional semantic footer. Older DWM1 loaders ignore it and still display the whole prop.
        assert self.muzzle[0] >= hi[2]-12, key
        out.extend(struct.pack('<4sBB4f',b'ART1',tag,bolt,*(.001*c for c in pivot),self.muzzle[1]*.001))
        if self.rig is not None:
            roles=[self.roles.index(k.split('/')[0]) if '/' in k else 0 for k in materials]
            if len(materials)>64 or len(self.rig)!=10:raise ValueError((key,len(materials),self.rig))
            out.extend(struct.pack('<4s10f%dB'%len(roles),b'FIT1',*(v*.001 for v in self.rig),*roles))
        out.extend(struct.pack('<4sB%dB'%len(materials),b'ART2',len(materials),*(SURFACE[k.split('/')[-1]] for k in materials)))
        (dest/('weapon_'+key+'.dwmesh')).write_bytes(out)
        counts=[len(allv)//3]
        if levels:
            (dest/('weapon_'+key+'.dwlod')).write_bytes(pack_lods(key,materials,[m.groups for m in levels]))
            counts+=[sum(len(g) for g in m.groups.values()) for m in levels]
        print('%-10s %5d tris  %2d finishes  z=[%4d,%4d] y=[%4d,%4d] mag=%s  lods=%s'%(key,counts[0],len(materials),lo[2],hi[2],lo[1],hi[1],','.join(mags),'/'.join(map(str,counts))))
        return counts

def build(module,key,lod=0):
    m=Prop();m.lod=lod;m.wear=key not in PISTOLS;module.build(m,key)
    m.section()
    # Hardware sits on the body at close and mid range; stamped lettering only reads up close.
    parts=dress(m,key) if lod<2 else 0
    marks=stamp(m,key) if lod==0 else 0
    m.finish()
    return m,parts,marks

if __name__=='__main__':
    dest=Path(__file__).resolve().parent/'staging';dest.mkdir(exist_ok=True)
    for family,keys in FAMILIES.items():
        if len(sys.argv)>1 and family not in sys.argv:continue
        module=importlib.import_module(family)
        for key in keys.split():
            m,parts,marks=build(module,key)
            print('parts',parts,'marks',marks,end=' ');m.export(key,dest,[build(module,key,lod)[0] for lod in (1,2)])
