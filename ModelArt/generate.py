"""Rebuild this mod's original DWM1 game art into staging. Does not modify the game."""
from pathlib import Path
import struct, sys, importlib
import numpy as np
from art import Mesh, PALETTE, FAMILIES, SURFACE
from forms import Furniture
from markings import stamp
from details import dress

class Prop(Furniture,Mesh):
    def export(self,key,dest):
        materials=sorted(self.groups,key=lambda k:(k.startswith('mag'),k!='steel',k))
        mags=[k for k in materials if k.startswith('mag')]
        if len(mags)>1:raise ValueError((key,mags))
        verts=[];pivot=(0,0,0);tag=255;bolt=255;planes=[]
        out=bytearray(struct.pack('<4sI',b'DWM1',len(materials)))
        for i,name in enumerate(materials):
            tint,metal,gloss=PALETTE[name]
            t=np.array(self.groups[name],dtype=float)
            n=np.cross(t[:,1]-t[:,0],t[:,2]-t[:,0]);length=np.linalg.norm(n,axis=1)
            if not np.all(np.isfinite(t)) or np.any(length<1e-6):raise ValueError((key,name,'degenerate faces',t[length<1e-6][:2]))
            normals=np.repeat(n/length[:,None],3,axis=0)
            v=t.reshape(-1,3);verts.append(v)
            if len(v)>65000:raise ValueError((key,name,len(v)))
            if name in mags:
                tag=i
                pivot=self.magPivot or (0,np.max(v[:,1]),(np.min(v[:,2])+np.max(v[:,2]))*.5)
            if name=='steel' and key in ('g19','aps','deagle'):bolt=i
            rgb=[c/255 for c in bytes.fromhex(tint)]
            out.extend(struct.pack('<6fI',*rgb,1,metal,gloss,len(v)))
            out.extend((v*.001).astype('<f4').tobytes())
            # Weld shading at low-angle circular bands only. Keep separation lines and rims sharp.
            _,inv=np.unique(np.round(v,4),axis=0,return_inverse=True);inv=inv.ravel()
            w=np.zeros((inv.max()+1,3));np.add.at(w,inv,normals)
            avg=w[inv];avg/=np.maximum(1e-8,np.linalg.norm(avg,axis=1)[:,None]);smooth=np.sum(avg*normals,axis=1)>.90
            normals[smooth]=avg[smooth]
            out.extend(normals.astype('<f4').tobytes())
            # Project per face, so a triangle never mixes two planes. One texture tile is 120 mm.
            axis=np.repeat(np.argmax(abs(n),axis=1),3)
            uv=np.c_[np.where(axis==2,v[:,0],v[:,2]),np.where(axis==1,v[:,0],v[:,1])]/120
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
        out.extend(struct.pack('<4sB%dB'%len(materials),b'ART2',len(materials),*(SURFACE[k] for k in materials)))
        (dest/('weapon_'+key+'.dwmesh')).write_bytes(out)
        print('%-10s %5d tris  %2d finishes  z=[%4d,%4d] y=[%4d,%4d] mag=%s'%(key,len(allv)//3,len(materials),lo[2],hi[2],lo[1],hi[1],','.join(mags)))

if __name__=='__main__':
    dest=Path(__file__).resolve().parent/'staging';dest.mkdir(exist_ok=True)
    for family,keys in FAMILIES.items():
        if len(sys.argv)>1 and family not in sys.argv:continue
        module=importlib.import_module(family)
        for key in keys.split():
            m=Prop();m.wear=key not in ('g19','aps','deagle');module.build(m,key);print('parts',dress(m,key),'marks',stamp(m,key),end=' ');m.export(key,dest)
