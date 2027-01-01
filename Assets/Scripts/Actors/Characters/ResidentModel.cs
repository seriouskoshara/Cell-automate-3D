using System;
using UnityEngine;
using Object=UnityEngine.Object;

// All coordinates before emission are integer sixteenths. Each generator owns
// its scratch buffers. No actor retains the dense grid.
public static class ResidentModel
{
    internal const int Width=128, Depth=80, Layer=Width*Depth, MaxHeight=272;
    static readonly Generator main=new();

    internal sealed class Draft
    {
        internal ResidentLook look;
        internal ResidentMorph morph;
        internal Fit fit;
        internal readonly Vector3[] joints=new Vector3[16];
        internal Vector3 scale;
        internal readonly System.Collections.Generic.List<BlockModel.Block> blocks;
        // The reference adult alone has over 125k blocks. Reserve the old
        // final capacity up front instead of discarding the 36k and 72k arrays.
        internal Draft(int capacity=144000)=>blocks=new(capacity);
    }

    // Only the managed kit data travels to workers. Resources, palettes and
    // Unity objects are loaded or created by the caller on the main thread.
    static readonly System.Collections.Concurrent.ConcurrentBag<Generator> idle=new();
    internal static Draft PrepareDetached(ResidentKit kit,ResidentLook look,ResidentMorph morph)
    {
        if(!idle.TryTake(out var generator))generator=new Generator();
        try { return generator.Prepare(kit,look,morph); }
        finally { idle.Add(generator); }
    }

    sealed class Generator
    {
        readonly ushort[] input=new ushort[96*96*208];
        readonly ushort[] grid=new ushort[Layer*MaxHeight];

        internal Draft Prepare(ResidentKit kit,ResidentLook look,ResidentMorph morph)
        {
            var fit=new Fit(look,morph);
            kit.Head(look,input);
            var anatomy=new ResidentAnatomy(look,morph,fit,kit,grid);
            anatomy.Build(input);
            var result=new Draft{look=look,morph=morph,fit=fit,scale=anatomy.TissueScale};
            for(int i=1;i<16;i++)result.joints[i]=anatomy.Joint(i);
            for(int y=0;y<fit.top;y+=8)
            for(int z=0;z<Depth;z+=8)
            for(int x=0;x<Width;x+=8)Cube(result.blocks,grid,Width,Depth,x,y,z,8);
            return result;
        }
    }
    public enum View { Внешность, Органы, Скелет, Срез, Мышцы, Жир, Кожа }
    public static bool Organ(int m)=>m>=57 && m<=63;
    public static bool Bone(int m)=>m==56 || m==64 || m==65;
    public static bool Garment(int m)=>m>=19 && m<=54;
    public static bool Soft(int m)=>m is 55 or GrowthBody.Muscle or GrowthBody.Fat or GrowthBody.Tendon;
    public static bool OriginalTissue(int m)=>Soft(m) || Bone(m) || Organ(m);

    // Y displacement is absorbed below the neck. Boots and facial landmarks keep
    // their shape. Limb growth changes the distance from the ankles to the hips.
    internal readonly struct Fit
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
        public Vector3 Joint(Vector3Int p)
        {
            float g=Girth(p.y);
            return new Vector3(Mathf.Round(p.x*g),Mathf.Round(ToY(p.y)),Mathf.Round(p.z*g))/16;
        }
    }


    // One large cube can replace its children only if part and tissue both agree.
    internal static void Emit(BlockModel model,ushort[] cells,int width,int depth,int height)
    {
        for(int y=0;y<height;y+=8)
        for(int z=0;z<depth;z+=8)
        for(int x=0;x<width;x+=8)Cube(model.blocks,cells,width,depth,x,y,z,8);
    }

    internal static void Cube(System.Collections.Generic.List<BlockModel.Block> blocks,ushort[] cells,int width,int depth,int x,int y,int z,int d)
    {
        int layer=width*depth,i=x+z*width+y*layer;
        ushort label=cells[i];
        if(d>1)
        {
            for(int v=0;v<d;v++)
            for(int k=0;k<d;k++)
            {
                int j=i+v*layer+k*width;
                for(int u=0;u<d;u++)if(cells[j+u]!=label)
                {
                    int h=d/2;
                    for(int t=0;t<8;t++)Cube(blocks,cells,width,depth,x+(t&1)*h,y+((t>>1)&1)*h,z+(t>>2)*h,h);
                    return;
                }
            }
        }
        if(label!=0)blocks.Add(new BlockModel.Block {partId=label>>8,materialId=label&255,
            min=new Vector3(x-width/2,y,z-depth/2)/16,divisions=16/d});
    }

    public static BlockModel Create(ResidentLook look,ResidentMorph morph=default,BlockModel template=null,
        View view=View.Внешность,int plane=4,int axis=2,ResidentSection section=null,bool reverse=false)
    {
        var draft=main.Prepare(ResidentKit.For(look),look,morph);
        return Materialize(draft,template,view,plane,axis,section,reverse);
    }

    internal static BlockModel Materialize(Draft draft,BlockModel template,
        View view=View.Внешность,int plane=4,int axis=2,ResidentSection section=null,bool reverse=false)
    {
        var look=draft.look;
        var morph=draft.morph;
        var fit=draft.fit;
        var library=ResidentKit.For(look).Palette(look);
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
        model.anatomyShell=view==View.Внешность;
        model.checkShirt=look.top==ResidentLook.Top.Рубашка;
        model.tissueScale=draft.scale;
        model.blocks=draft.blocks;
        if(view==View.Скелет)model.blocks.RemoveAll(b=>!Bone(b.materialId));
        if(view==View.Органы)model.blocks.RemoveAll(b=>!Organ(b.materialId));
        if(view==View.Мышцы)model.blocks.RemoveAll(b=>b.materialId is not (GrowthBody.Muscle or GrowthBody.Tendon));
        if(view==View.Жир)model.blocks.RemoveAll(b=>b.materialId!=GrowthBody.Fat);
        if(view==View.Кожа)model.blocks.RemoveAll(b=>b.materialId>8);
        foreach(var p in model.parts)if(p.id>=1 && p.id<=14)
        {
            p.pivot=draft.joints[p.id];
            p.flexibleJoint=p.id is >=6 and <=13;
        }
        var grip=model.rig.MainPoint(model);
        if(grip!=null)grip.position=draft.joints[15];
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
