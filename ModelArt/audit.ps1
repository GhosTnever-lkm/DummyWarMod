param([string]$Root="$PSScriptRoot\staging",[string]$Keys='*',[int]$Chars=0)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Drawing
if (!('ProfileCheck' -as [type])) {Add-Type -ReferencedAssemblies System.Drawing -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
public class ProfileCheck {
    const int W=3400,H=940;
    static int P(float v,int offset){return (int)Math.Round(offset-v*2000);}
    static string Components(Bitmap img,int x0,int x1,int y0,int y1,int columns){
        int w=img.Width,h=img.Height;
        var mask=new bool[w*h];
        for(int y=y0;y<=y1;y++)for(int x=x0;x<=x1;x++)mask[y*w+x]=img.GetPixel(x,y).A>10;
        int pitch=Math.Max(1,(x1-x0+columns-1)/Math.Max(1,columns));
        if(columns>0)for(int y=y0;y<=y1;y+=2*pitch){
            string row="";
            for(int x=x0;x<=x1;x+=pitch){int n=0; float l=0;
                for(int i=y;i<y+2*pitch&&i<=y1;i+=2)for(int j=x;j<x+pitch&&j<=x1;j+=2){var col=img.GetPixel(j,i);if(col.A>0){n++;l+=col.GetBrightness();}}
                row+=n==0?' ':n<pitch*pitch*.1?'.':"@%#*+=-: "[Math.Min(8,(int)(l/n*14))];
            }
            Console.WriteLine(row.TrimEnd());
        }
        var areas=new List<int>();var q=new Queue<int>();
        for(int y=y0;y<=y1;y++)for(int x=x0;x<=x1;x++){
            int j=y*w+x;if(!mask[j])continue;
            mask[j]=false;q.Enqueue(j);int area=0;int U=x,D=x,L=y,H=y;
            while(q.Count>0){j=q.Dequeue();area++;U=Math.Min(U,j%w); D=Math.Max(D,j%w);L=Math.Min(L,j/w); H=Math.Max(H,j/w);
                for(int dy=-1;dy<2;dy++)for(int dx=-1;dx<2;dx++){
                    int t=j+dy*w+dx;if(mask[t]){mask[t]=false;q.Enqueue(t);}
                }
            }
            if(area>8)areas.Add(area);if(area>8 && area<20000)Console.WriteLine("segment z {0}..{1} y {2}..{3}",(2400-D)/2.0,(2400-U)/2.0,(330-H)/2.0,(330-L)/2.0);
        }
        areas.Sort();areas.Reverse();return String.Join(",",areas);
    }
    public static string Draw(string file,string output,int cols,bool top){
        int x0=W,x1=0,y0=H,y1=0;
        using(var b=new Bitmap(W,H))using(var g=Graphics.FromImage(b))using(var r=new BinaryReader(File.OpenRead(file))){
            if(r.ReadUInt32()!=0x314D5744)throw new InvalidDataException(file);
            var faces=new List<Tuple<float,Color,Point[]>>();
            int count=r.ReadInt32();
            for(int j=0;j<count;j++){
                float red=r.ReadSingle(),green=r.ReadSingle(),blue=r.ReadSingle();r.ReadSingle();r.ReadSingle();r.ReadSingle();int n=r.ReadInt32();
                if(n<3||n>65000||n%3!=0)throw new InvalidDataException(file);
                var data=new float[n*3];for(int k=0;k<3*n;k++)data[k]=r.ReadSingle();
                for(int k=0;k<n;k+=3){
                    float nx=r.ReadSingle(),ny=r.ReadSingle(),nz=r.ReadSingle();r.BaseStream.Position+=24;
                    if((top?ny:-nx)<=0.001)continue;
                    float l=255*(.75f+Math.Max(0,-.5f*nx+.7f*ny-.25f*nz));
                    var tint=Color.FromArgb((int)Math.Min(255,l*red),(int)Math.Min(255,l*green),(int)Math.Min(255,l*blue));
                    var p=new Point[3];float depth=0;
                    for(int i=0;i<3;i++){
                        int t=3*(k+i);p[i]=new Point(P(data[t+2],2400),P(data[t+(top?0:1)],330));
                        x0=Math.Min(p[i].X,x0);x1=Math.Max(p[i].X,x1);y0=Math.Min(p[i].Y,y0);y1=Math.Max(p[i].Y,y1);
                        depth+=top?data[t+1]:-data[t];
                    }
                    faces.Add(Tuple.Create(depth,tint,p));
                }
                r.BaseStream.Position+=8*n;
            }
            faces.Sort((a,c)=>a.Item1.CompareTo(c.Item1));
            foreach(var f in faces)using(var brush=new SolidBrush(f.Item2))g.FillPolygon(brush,f.Item3);
            if(x0<1||y0<1||x1>=W-1||y1>=H-1)throw new InvalidDataException("out of bounds "+file+" "+x0+","+y0+" "+x1+","+y1);
            using(var crop=b.Clone(new Rectangle(x0-1,y0-1,x1-x0+3,y1-y0+3),b.PixelFormat))crop.Save(output,System.Drawing.Imaging.ImageFormat.Png);
            return Components(b,x0,x1,y0,y1,cols);
        }
    }
}
'@}
$dest=Join-Path $Root 'profiles';[void](New-Item $dest -Type Directory -Force)
foreach($file in (Get-ChildItem $Root -Filter 'weapon_*.dwmesh')){
 $key=$file.BaseName.Substring(7);if($Keys -ne '*' -and $key -notin $Keys.Split(',')){continue}
 $a=[ProfileCheck]::Draw($file.FullName,(Join-Path $dest "$key.png"),$Chars,$false)
 $b=[ProfileCheck]::Draw($file.FullName,(Join-Path $dest "top_$key.png"),0,$true)
 "$key profile=$a top=$b"
}
