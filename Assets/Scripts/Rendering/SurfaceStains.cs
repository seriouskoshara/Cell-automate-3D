using UnityEngine;

// Цвет берём из текущей библиотеки, в архиве остаются только ID и отпечаток.
internal readonly struct StainStyle
{
    internal readonly bool enabled;
    readonly int dye;

    internal StainStyle(MatDef material)
    {
        var mode=material.Stains;
        enabled=material.kind==MatKind.Liquid && mode!=StainMode.Off;
        dye=0;
        if(!enabled)return;
        if(mode==StainMode.Wet)
        {
            dye=-Mathf.RoundToInt(material.Wetness*255);
            return;
        }
        var color=mode==StainMode.Custom ? material.stainColor : material.color;
        int Channel(float x)=>Mathf.Clamp(Mathf.RoundToInt(x*31),0,31);
        dye=Channel(color.r) | Channel(color.g)<<5 | Channel(color.b)<<10;
        if(mode==StainMode.Liquid && material.name=="Blood")dye|=32768;
    }

    // Модуль _Wear.xy хранит два точных 24-битных числа. Младшие байты —
    // повреждение и копоть. Отрицательный y означает бесцветную мокрость.
    internal void Encode(ref Vector4 wear,uint mark)
    {
        if(!enabled)return;
        wear.x=((mark>>16)<<8)+Mathf.RoundToInt(wear.x*255);
        int soot=Mathf.RoundToInt(wear.y*255);
        wear.y=(dye<<8)+(dye<0 ? -soot : soot);
    }
}

// В данных клетки остаётся исходная стена. Краска существует только на её открытых гранях.
// Страницы создаются при первом пятне в чанке, без обращений к графике из симуляции.
internal sealed class SurfaceStains
{
    readonly VoxelWorld w;
    readonly MaterialRegistry reg;
    internal readonly CellPages<uint> marks;

    internal SurfaceStains(VoxelWorld world,MaterialRegistry registry)
    {
        w=world;
        reg=registry;
        marks=new CellPages<uint>(w.chunkCount);
    }

    internal void Forget(int i)
    {
        if(marks[i]!=0)marks[i]=0;
    }

    internal void Swap(int i,int j)
    {
        uint a=marks[i], b=marks[j];
        if(a!=b){marks[i]=b;marks[j]=a;}
    }

    // ID опоры и жидкости, 6 граней в порядке Dirs, размер и координаты центра 16×16.
    // Потёк слабее брызг. Несколько ударов одной краской расширяют покрытие.
    void Paint(int i,byte liquid,int face,int size,int u,int v)
    {
        byte host=w.g[i];
        if(host==0 || host>=reg.n || reg.kind[host]!=MatKind.Solid || !w.chunkLoaded[w.ChunkOf(i)])return;
        uint old=marks[i];
        int mask=1<<face;
        if((byte)old==host)
        {
            int previous=(int)(old>>22)&3;
            if((byte)(old>>8)==liquid)
            {
                if(size==0 && ((old>>16)&mask)!=0)return;
                mask|=(int)(old>>16)&63;
                if(size<=previous)
                {
                    u=(int)(old>>24)&15;
                    v=(int)(old>>28);
                    size=size==0?previous:Mathf.Min(3,previous+1);
                }
            }
            else if(size==0 && previous>0 && reg.stainStyles[(byte)(old>>8)].enabled)return;
        }
        uint mark=(uint)(host | liquid<<8 | mask<<16 | size<<22 | u<<24 | v<<28);
        if(old==mark)return;
        marks[i]=mark;
        w.chunkDirty[w.ChunkOf(i)]=true;
    }

    internal void Splash(int i,byte liquid,int axis,float speed,Vector3 position)
    {
        if(liquid>=reg.n || !reg.stainStyles[liquid].enabled)return;
        int face=2*axis+(speed>0?1:0);
        int Coord(float x)=>Mathf.Clamp((int)((x-Mathf.Floor(x))*16),1,14);
        Paint(i,liquid,face,Mathf.Abs(speed)>9?2:1,Coord(axis==0?position.z:position.x),
            Coord(axis==1?position.z:position.y));
    }

    // Только серийная фаза после барьера FlowChunk. Отмечаем освободившееся русло,
    // не сканируем озёра и не будим спящие чанки из-за оптики.
    internal void Recede(int i,byte liquid)
    {
        if(liquid>=reg.n || !reg.stainStyles[liquid].enabled)return;
        w.Coords(i,out int x,out int y,out int z);
        for(int d=0;d<6;d++)
        {
            if(d==2)continue;
            int a=x+Dirs.NX[d],b=y+Dirs.NY[d],c=z+Dirs.NZ[d];
            if(!w.In(a,b,c))continue;
            int j=w.Idx(a,b,c);
            if(w.g[j]!=0)Paint(j,liquid,d^1,0,5+(i*13&7),d==3?5+((i>>4)&7):2);
        }
    }

    // Правка следов не сбрасывает накопленный урон и не будит симуляцию.
    internal void Refresh(MaterialLibrary library)
    {
        for(int i=0;i<reg.n;i++)reg.stainStyles[i]=new StainStyle(library.materials[i]);
        for(int c=0;c<w.chunkCount;c++)
            if(marks.Page(c)!=null)w.chunkDirty[c]=true;
    }
}
