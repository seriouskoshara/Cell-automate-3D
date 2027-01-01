using UnityEngine;

public partial class VoxelRenderer
{
    internal bool GpuDetails=>settings?.gpuInstances==true;

    internal static float PixelStrength(MatDef d)
    {
        if(d.transmission>0 || d.kind is not (MatKind.Solid or MatKind.Powder or MatKind.Plant))return 0;
        if(d.name is "Hull" or "Steel" or "ChainLink" or "Провод" || d.metallic>.45f)return .04f;
        if(d.kind==MatKind.Plant)return d.name=="Grass"?.065f:.14f;
        return d.name switch {
            "Wood" or "BurningWood"=>.085f, "Dirt" or "Mud" or "Clay"=>.15f,
            "Stone" or "Bedrock"=>.12f, "Sand" or "WetSand"=>.105f, _=>.09f
        };
    }

    internal static int PixelSeed(Vector3Int p)=>Mathf.RoundToInt(Hash(p.x,p.y,p.z)*1023);

    // У движущихся кубов ключ закреплён за исходной клеткой. Шесть младших бит — стыки.
    static int PixelMask(int joined,float noise)=>joined | ((1+Mathf.RoundToInt(noise*1023))<<6);

    internal Color PixelTint(Vector3Int cell,byte id,Color tint,int face,bool body,int finish)
    {
        if(!body && buildings!=null && reg.kind[id]==MatKind.Solid)
            finish=buildings.FinishAt(cell.x,cell.y,cell.z,id);
        // Та же сторона покраски, что в FinishColor. Открытый срез сохраняет цвет основы.
        if(finish>0)finish=face<4?(finish>>(face*6))&63:0;
        if(finish==0)return tint;
        Color paint=VillagePalette.Color((Finish)Mathf.Abs(finish));
        paint.a=tint.a;
        return paint;
    }
}

public partial class FreeParticles
{
    internal bool pixelVoxels=true;
    internal VoxelRenderer pixelRenderer;

    // Одна траектория Detail. Дочерние кубики существуют только при отрисовке.
    const int MaxPixels=1024;
    struct PixelBurst
    {
        public Quaternion basis;
        public float strength,size;
        public ushort seed;
        public byte count,face;
        public bool reduced;
    }

    static int ImpactFace(Vector3 outward)
    {
        float x=Mathf.Abs(outward.x),y=Mathf.Abs(outward.y),z=Mathf.Abs(outward.z);
        if(y>Mathf.Max(x,z))return outward.y>0?4:5;
        if(z>=x)return outward.z>0?0:2;
        return outward.x>0?1:3;
    }

    void SplitPixels(ref Detail d,MatDef def,Vector3 shot,int count,Vector3Int key=default,
        Quaternion basis=default,float step=0,int finish=0)
    {
        if(!pixelVoxels)return;
        float strength=VoxelRenderer.PixelStrength(def);
        if(strength<=0)return;
        bool body=step>0;
        if(!body)
        {
            key=Vector3Int.FloorToInt(d.position);
            basis=Quaternion.identity;
            step=1;
        }
        int face=ImpactFace(Quaternion.Inverse(basis)*(shot.sqrMagnitude>.0001f?-shot:Vector3.up));
        int seed=VoxelRenderer.PixelSeed(key);
        d.pixels=new PixelBurst{basis=basis,strength=strength,size=step*reg.size[d.material],
            seed=(ushort)seed,count=(byte)count,face=(byte)face};
        d.tint=new Color(def.color.r,def.color.g,def.color.b,def.glow);
        if(pixelRenderer!=null)d.tint=pixelRenderer.PixelTint(key,d.material,d.tint,face,body,finish);
    }

    // Код xyz совпадает с CellPixelIndex в CellPixels.hlsl, шаг 5 обходит все 16 позиций.
    static int PieceIndex(in PixelBurst p,int i)
    {
        if(p.count==64)return i;
        int j=(p.seed+i*5)&15, u=j&3,v=j>>2;
        return p.face switch {
            0=>j+48, 1=>3+u*4+v*16, 2=>j, 3=>u*4+v*16,
            4=>u+12+v*16, _=>u+v*16
        };
    }

    static Vector3 PieceCenter(int index)=>
        new Vector3(index&3,(index>>2)&3,index>>4)*.25f-Vector3.one*.375f;

    // Локальный разброс не зависит от порядка обхода, частоты кадров и генератора физики.
    static readonly Vector3[] scatter=MakeScatter();
    static Vector3[] MakeScatter()
    {
        var directions=new Vector3[64];
        uint state=4157;
        for(int i=0;i<directions.Length;i++)directions[i]=Noise(ref state).normalized;
        return directions;
    }

    bool OutsideWindow(in Detail d)=>d.particle!=0 && w.Windowed &&
        !w.ContainsXZ(Mathf.FloorToInt(d.position.x),Mathf.FloorToInt(d.position.z));

    int BuildDetails()
    {
        visualData??=new GpuDetail[details.Length+MaxPixels];
        // Сначала резервируем место для центра взрыва, затем для слоя и краевых сколов.
        // Считаем заново при каждом выводе, включая смену лимита и сдвиг окна.
        int remaining=Mathf.Clamp(Budget-detailCount,0,MaxPixels);
        int core=0,layer=0;
        if(pixelVoxels && remaining>0)
        {
            for(int i=0;i<detailCount;i++)
            {
                ref readonly var d=ref details[i];
                if(d.pixels.reduced || OutsideWindow(d))continue;
                if(d.pixels.count==64)core+=64;
                if(d.pixels.count==16)layer+=16;
            }
        }
        core=Mathf.Min(core,remaining/64*64);
        layer=Mathf.Min(layer,(remaining-core)/16*16);
        int edge=remaining-core-layer;
        int n=0;
        for(int i=0;i<detailCount;i++)
        {
            ref readonly var d=ref details[i];
            if(OutsideWindow(d))continue;
            ref var pixels=ref details[i].pixels;
            var rotation=Rotation(d);
            var light=LightFragment(d.light,LightLevel(d));
            bool intact=pixelVoxels && pixels.count!=0 && d.age<=d.delay;
            if(!pixelVoxels || pixels.count==0 || intact)
            {
                // Пока волна не дошла до клетки, сохраняем всю грань, включая промежутки между сколами.
                var grain=intact?new Vector4(pixels.seed,0,pixels.strength,1):default;
                var basisRotation=intact?rotation*pixels.basis:rotation;
                visualData[n++]=new GpuDetail(d.position,basisRotation,d.tint,light,intact?pixels.size:1,grain);
                continue;
            }
            // При перегрузке оставляем первый скол до конца полёта. Обратно в куб он не собирается.
            ref int slots=ref (pixels.count==64?ref core:ref (pixels.count==16?ref layer:ref edge));
            if(slots<pixels.count)pixels.reduced=true;
            int pieces=pixels.reduced?1:pixels.count;
            if(!pixels.reduced)slots-=pieces;
            float t=Mathf.Max(0,d.age-d.delay);
            float spread=1-Mathf.Exp(-5*t);
            float land=d.landed?Mathf.Clamp01(d.rest*10):0;
            float size=pixels.size*.25f;
            var basis=rotation*pixels.basis;
            for(int j=0;j<pieces;j++)
            {
                int index=PieceIndex(pixels,j);
                var axis=scatter[(index^pixels.seed)&63];
                var offset=PieceCenter(index);
                var delta=basis*(offset*pixels.size)+spread*(basis*offset*1.65f+axis*.86f);
                float angle=t*(245+160*axis.y)*motion.spin;
                var q=Quaternion.AngleAxis(angle,axis)*basis;
                if(land>0)
                {
                    delta.y=Mathf.Lerp(delta.y,-.5f+size*.5f,land);
                    q=Quaternion.Slerp(q,Quaternion.AngleAxis(180*axis.x,Vector3.up),land);
                }
                var pixel=new Vector4(pixels.seed,index,pixels.strength,0);
                visualData[n++]=new GpuDetail(d.position+delta,q,d.tint,light,size,pixel);
            }
        }
        return n;
    }
}
