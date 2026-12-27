using System;
using UnityEngine;
using Object=UnityEngine.Object;

// All coordinates before emission are integer sixteenths. The scratch buffers are
// reused synchronously on the Unity main thread, never retained by an actor.
public static class ResidentModel
{
    const int Width=128, Depth=80, Layer=Width*Depth, MaxHeight=272;
    static readonly ushort[] input=new ushort[96*96*208];
    static readonly ushort[] grid=new ushort[Layer*MaxHeight];
    public enum View { Внешность, Органы, Скелет, Срез }
    public static bool Organ(int m)=>m>=57 && m<=63;
    public static bool Bone(int m)=>m==56 || m==64 || m==65;
    public static bool Garment(int m)=>m>=19 && m<=54;
    public static bool OriginalTissue(int m)=>m>=55 && m<=65;

    // Y displacement is absorbed below the neck. Boots and facial landmarks keep
    // their shape. Limb growth changes the distance from the ankles to the hips.
    readonly struct Fit
    {
        public readonly int top,baseTop;
        readonly int ankle,hip,neck,hipOut,neckOut;
        readonly ResidentMorph morph;
        public Fit(ResidentLook look,ResidentMorph morph)
        {
            this.morph=morph;
            baseTop=look.BaseHeight;
            top=look.Height+morph.extra;
            ankle=baseTop/16;
            hip=Mathf.RoundToInt(baseTop*(89f/192));
            neck=Mathf.RoundToInt(baseTop*(151f/192));
            hipOut=hip+morph.extra+(look.Height-baseTop)/2;
            neckOut=neck+top-baseTop;
        }
        public int FromY(int y)
        {
            if(y<ankle)return y;
            if(y>=neckOut)return y+baseTop-top;
            if(y<hipOut)return ankle+((2*(y-ankle)+1)*(hip-ankle))/(2*(hipOut-ankle));
            return hip+((2*(y-hipOut)+1)*(neck-hip))/(2*(neckOut-hipOut));
        }
        float ToY(float y)
        {
            if(y<=ankle)return y;
            if(y>=neck)return y+top-baseTop;
            return y<=hip?Mathf.Lerp(ankle,hipOut,(y-ankle)/(hip-ankle)):
                Mathf.Lerp(hipOut,neckOut,(y-hip)/(neck-hip));
        }
        public float Girth(float y)
        {
            float v=y*192/baseTop;
            return 1+.001f*morph.torso*Mathf.Clamp01((v-84)/14)*Mathf.Clamp01((154-v)/12);
        }
        public float Leg(float y)
        {
            float v=y*192/baseTop;
            return 1+.001f*morph.legs*Mathf.Clamp01((v-9)/15)*Mathf.Clamp01((89-v)/17);
        }
        public Vector3 Joint(Vector3Int p)
        {
            float g=Girth(p.y);
            return new Vector3(Mathf.Round(p.x*g),Mathf.Round(ToY(p.y)),Mathf.Round(p.z*g))/16;
        }
    }

    static void Fill(Fit fit,ResidentMorph morph,ResidentLook look,View view)
    {
        int n=(fit.top+7)&~7;
        Array.Clear(grid,0,n*Layer);
        float air=Mathf.Pow(1+morph.lungs*.001f,1f/3);
        float ratio=((int)look.build%3) switch {0=>.83f,1=>1f,_=>1.164f};
        for(int y=0;y<fit.top;y++)
        {
            int sy=fit.FromY(y), row=sy*9216;
            float body=fit.Girth(sy), leg=fit.Leg(sy), v=(sy+.5f)*192/fit.baseTop;
            float g=body*leg;
            bool torso=body!=1, lung=morph.lungs>0 && v>114 && v<151;
            int dest=y*Layer;
            if(g==1 && !lung && view==View.Внешность)
            {
                for(int z=-32;z<32;z++) Array.Copy(input,row+(z+48)*96,grid,dest+(z+40)*Width+16,96);
                continue;
            }
            float mid=11*ratio;
            int reach=Math.Min(63,Mathf.CeilToInt(48*body));
            int depth=Math.Min(39,Mathf.CeilToInt(30*g));
            for(int z=-depth;z<depth;z++)
            {
                int iz=Mathf.FloorToInt((z+.5f)/g)+48;
                for(int x=-reach;x<reach;x++)
                {
                    float cx=x<0?-mid:mid;
                    int ix=Mathf.FloorToInt(leg==1 ? (x+.5f)/body : cx+(x+.5f-cx)/leg)+48;
                    if((uint)ix>=96)continue;
                    ushort cell=input[row+iz*96+ix];
                    if(cell==0)continue;
                    int mat=cell&255;
                    // The muscle envelope moves around the central organs.
                    if(torso && (cell>>8)==14 && mat>=55)
                    {
                        int old=Math.Abs(x)<48 ? input[row+(z+48)*96+x+48]&255 : 0;
                        mat=OriginalTissue(old)?old:55;
                    }
                    if(lung && mat==55 && (cell>>8)==14)
                    {
                        float a=(Mathf.Abs(x+.5f)/ratio-8.9f)/(7.3f*air);
                        float b=(v-133)/(12.7f*air);
                        float c=((z+.5f)/(1+.9f*(ratio-1))-1)/(10.6f*air);
                        if(a*a+b*b+c*c<=1)mat=x<0?58:59;
                    }
                    if(view==View.Органы && !Organ(mat) || view==View.Скелет && !Bone(mat))continue;
                    grid[dest+(z+40)*Width+x+64]=(ushort)((cell&0xff00)|mat);
                }
            }
        }
    }

    // One large cube can replace its children only if part and tissue both agree.
    static void Emit(BlockModel model,int x,int y,int z,int d)
    {
        int i=x+z*Width+y*Layer;
        ushort label=grid[i];
        if(d>1)
        {
            for(int v=0;v<d;v++)
            for(int k=0;k<d;k++)
            {
                int j=i+v*Layer+k*Width;
                for(int u=0;u<d;u++)if(grid[j+u]!=label)
                {
                    int h=d/2;
                    for(int t=0;t<8;t++)Emit(model,x+(t&1)*h,y+((t>>1)&1)*h,z+(t>>2)*h,h);
                    return;
                }
            }
        }
        if(label!=0)model.blocks.Add(new BlockModel.Block {partId=label>>8,materialId=label&255,
            min=new Vector3(x-64,y,z-40)/16,divisions=16/d});
    }

    public static BlockModel Create(ResidentLook look,ResidentMorph morph=default,BlockModel template=null,
        View view=View.Внешность,int plane=4,int axis=2,ResidentSection section=null,bool reverse=false)
    {
        var kit=ResidentKit.For(look);
        var fit=new Fit(look,morph);
        kit.Assemble(look,input);
        Fill(fit,morph,look,view==View.Срез ? View.Внешность : view);
        var library=kit.Palette(look);
        bool rig=template && template.rig!=null && template.GetPart(14)!=null;
        var model=rig?Object.Instantiate(template):BlockModelExample.Create(library);
        if(!rig)
        {
            var point=model.rig.MainPoint(model);
            if(point!=null){Free(point.mounted);point.mounted=null;}
        }
        model.library=library;
        model.name="Житель "+look.build;
        model.residentGrid=true;
        model.blocks.Clear();
        model.blocks.Capacity=Math.Max(model.blocks.Capacity,36000);
        for(int y=0;y<fit.top;y+=8)
        for(int z=0;z<Depth;z+=8)
        for(int x=0;x<Width;x+=8)Emit(model,x,y,z,8);
        foreach(var p in model.parts)if(p.id>=1 && p.id<=14)p.pivot=fit.Joint(kit.pivots[p.id]);
        var grip=model.rig.MainPoint(model);
        if(grip!=null)grip.position=fit.Joint(kit.pivots[15]);
        model.rig.stride*=1+morph.extra/(fit.baseTop*.42f);
        if(view==View.Срез)(section??new ResidentSection()).Cut(model,axis,plane,reverse);
        return model;
    }

    public static void Free(Object value)
    {
        if(!value)return;
        if(Application.isPlaying) Object.Destroy(value);
        else Object.DestroyImmediate(value);
    }

    public static void Release(BlockModel model)
    {
        if(!model)return;
        Free(model.library);
        Free(model);
    }
}
