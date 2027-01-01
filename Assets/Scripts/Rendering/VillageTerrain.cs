using UnityEngine;

internal sealed partial class VillagePlan
{
    internal (float y,bool wet,bool field,bool meadow) DistantSurface(int x,int z)
    {
        if((uint)x>=Size || (uint)z>=Size)return (Ground+1,false,false,false);
        var site=new Site(this,x,z);
        int h=Elevation(x,z,site,out int surface);
        // Само полотно и мост идут поверх сетки отдельной полосой.
        bool meadow=surface==0 && !site.DirtRoad && site.pavedEdge>12 && !Pier(x,z);
        if(meadow && site.plot!=null && site.street>=site.plot.lane.front)
        {
            var p=site.plot;
            var local=p.Local(x,z);
            meadow=!p.house.Contains(x,z) && !p.shed.Contains(local) && !p.ServiceNear(local.x,local.y,1);
        }
        return (Mathf.Max(h,surface)+.82f,surface>h,site.field,meadow);
    }

    internal void VisibleShrubs(VillageHorizon horizon)
    {
        // На границе колонки один куст записан сразу в несколько списков.
        foreach(var pair in roadShrubs)
            foreach(var (root,height) in pair.Value)
                if((root.x>>4)==pair.Key.x && (root.z>>4)==pair.Key.y)
                    horizon.RoadShrub(root,height);
    }
}

internal sealed partial class VillageHorizon
{
    // Ключи мировые. Сдвиг камеры переиспользует пересечение сеток, в том
    // числе пустые участки. Смена забега сбрасывает все слои целиком.
    struct Tile
    {
        internal int x,z;
        internal bool present,wet,field,meadow,sampled;
        internal float elevation;
        internal Vector3Int root;
        internal int height;
        internal TreeGenerator.Kind kind;
    }
    const int Side=64, GardenSide=128, HillSide=32;
    internal const int Terrain=10;
    Tile[] gardens,woods,hills;

    // Для внешнего кольца нужны только деревья. Высоту узла земли
    // рассчитываем один раз, когда он попадёт в подробную сетку.
    ref Tile TreeTile(Tile[] cache,int side,int i,int j,bool garden)
    {
        ref var t=ref cache[(j&(side-1))*side+(i&(side-1))];
        if(!t.present || t.x!=i || t.z!=j)
        {
            t=new Tile {present=true,x=i,z=j};
            if(plan.TreePosition(i,j,garden,out int x,out int z))
                t.height=plan.TreeHeight(x,z,garden,out t.root,out t.kind);
        }
        return ref t;
    }

    int Landscape(float radius)
    {
        gardens??=new Tile[GardenSide*GardenSide];
        woods??=new Tile[Side*Side];
        int extent=Sample(gardens,VillagePlan.GardenStep,true);
        Sample(woods,VillagePlan.ForestStep,false);
        return extent;

        int Sample(Tile[] cache,int step,bool garden)
        {
            int side=garden ? GardenSide : Side;
            int cx=Mathf.FloorToInt(origin.x/(unit*step));
            int cz=Mathf.FloorToInt(origin.z/(unit*step));
            int half=Mathf.Min(Side/2-1,Mathf.CeilToInt(radius/(step*unit))+1);
            for(int j=cz-half;j<=cz+half;j++)
            for(int i=cx-half;i<=cx+half;i++)
            {
                ref var t=ref TreeTile(cache,side,i,j,garden);
                if(!garden)continue;
                if(!t.sampled)
                {
                    (t.elevation,t.wet,t.field,t.meadow)=plan.DistantSurface(i*step,j*step);
                    t.sampled=true;
                }
                int a=positions.Count;
                positions.Add(new Vector3(i*step,t.elevation,j*step)*unit);
                tones.Add(new Vector4(t.wet?1:0,0,Terrain,t.field?1:0));
                if(i>cx-half && j>cz-half)
                {
                    int prev=a-2*half-1;
                    Quad(prev-1,a-1,a,prev);
                }
            }

            // Кроны добавляются после непрерывной сетки грунта.
            for(int j=cz-half;j<=cz+half;j++)
            for(int i=cx-half;i<=cx+half;i++)
            {
                ref var t=ref cache[(j&(side-1))*side+(i&(side-1))];
                if(t.height==0)continue;
                var delta=(Vector3)t.root*unit-origin;
                float d=delta.x*delta.x+delta.z*delta.z;
                if(d>radius*radius)continue;
                Canopy(t.root,t.height,t.kind,d>98*98);
            }
            return half;
        }
    }

    // Удалённая опушка использует те же мировые узлы, породы и высоты,
    // что и дерево, которое вырастет здесь при загрузке колонки.
    void OuterTrees(bool garden)
    {
        int step=garden ? VillagePlan.GardenStep : VillagePlan.ForestStep;
        var cache=garden ? gardens : woods;
        int side=garden ? GardenSide : Side;
        const float inner=Range+Margin;
        float outer=GroundRange+Margin+unit*16;
        float size=unit*step;
        int cx=Mathf.FloorToInt(origin.x/size),cz=Mathf.FloorToInt(origin.z/size);
        int half=Mathf.Min(side/2-1,Mathf.CeilToInt(outer/size)+1);
        for(int j=cz-half;j<=cz+half;j++)
        for(int i=cx-half;i<=cx+half;i++)
        {
            float dx=(i+.5f)*size-origin.x,dz=(j+.5f)*size-origin.z;
            float d=dx*dx+dz*dz;
            if((size<inner && d<(inner-size)*(inner-size)) || d>(outer+size)*(outer+size))continue;
            ref var t=ref TreeTile(cache,side,i,j,garden);
            if(t.height==0)continue;
            var delta=(Vector3)t.root*unit-origin;
            float r=delta.x*delta.x+delta.z*delta.z;
            if(r>inner*inner && r<=outer*outer)DistantTree(t.root,t.height,t.kind);
        }
    }

    // Удалённая крона и ствол на двух неподвижных сечениях в мировых
    // координатах. Форма по высоте и просветы выбираются в шейдере.
    void DistantTree(Vector3Int root,int height,TreeGenerator.Kind kind)
    {
        float extent=height<13 ? 3 : kind==TreeGenerator.Kind.Orchard ? 8 :
            kind==TreeGenerator.Kind.Spruce ? 11 : 15;
        float offset=kind==TreeGenerator.Kind.Spruce ? 2 : 0;
        var p=(Vector3)root+Vector3.one*.5f;
        Cross(Vector3.right*extent);
        Cross(Vector3.forward*extent);
        void Cross(Vector3 half)
        {
            int n=positions.Count;
            Vertex(p-half,0,0); Vertex(p+half,1,0);
            Vertex(p+half,1,1); Vertex(p-half,0,1);
            Quad(n,n+1,n+2,n+3);
        }
        void Vertex(Vector3 pos,float u,float v)
        {
            positions.Add((pos+Vector3.up*(v*(height+3)-3))*unit);
            tones.Add(new Vector4(u,0,13,offset+v));
        }
    }

    // Заполняем склон отдельными куртинами. Привязка к мировым
    // координатам сохраняет их положение при сдвиге окна.
    void Meadow(int first,int half)
    {
        const int blades=12;
        float size=unit*VillagePlan.GardenStep;
        int cx=Mathf.FloorToInt(origin.x/size),cz=Mathf.FloorToInt(origin.z/size);
        const float range=Range+Margin;
        int reach=Mathf.Min(half,Mathf.CeilToInt(range/size)+1);
        float radius=range+size*1.415f;
        int row=2*half+1;
        bool Grass(int x,int z)=>gardens[(z&(GardenSide-1))*GardenSide+(x&(GardenSide-1))].meadow;
        for(int z=cz-reach;z<cz+reach;z++)
        for(int x=cx-reach;x<cx+reach;x++)
        {
            if(!Grass(x,z))continue;
            int a=first+(z-cz+half)*row+(x-cx+half);
            var p=positions[a];
            var delta=p-origin;
            if(delta.x*delta.x+delta.z*delta.z>radius*radius)continue;
            var opposite=positions[a+row+1];
            bool across=Grass(x+1,z+1);
            Tufts(1,0,85);
            Tufts(0,1,86);
            if(across && delta.x*delta.x+delta.z*delta.z<84*84)
            {
                Tufts(1,0,87);Tufts(0,1,88);
                Tufts(1,0,89);Tufts(0,1,90);
            }
            if(!vista.Ready)
            {
                float roll=VoxelRenderer.Hash(x,51,z);
                if(roll<.5f)Tufts(0,1,51);
                else Tufts(1,0,51);
            }
            void Tufts(int u,int v,int salt)
            {
                if(!Grass(x+u,z+v))return;
                var side=positions[a+u+v*row];
                var end=across ? opposite : (p+side)*.5f;
                var (lo,hi)=salt>=89 ?
                    VillageVista.Clump(end,p,side,VoxelRenderer.Hash(x,salt,z)) :
                    VillageVista.Clump(p,side,end,VoxelRenderer.Hash(x,salt,z));
                int n=positions.Count;
                float field=tones[a].w;
                Blade(lo,0,field);Blade(hi,0,field);Blade(hi,5,field);Blade(lo,5,field);
                Quad(n,n+1,n+2,n+3);
            }
        }
        void Blade(Vector3 p,int y,float field)
        {
            positions.Add(p+Vector3.up*(y*unit));
            tones.Add(new Vector4(field,0,blades,y));
        }
    }

    // За игровым радиусом нужны только крупные склоны. Привязка к общей
    // решётке плана сохраняет высоты при переходе в соседнюю колонку.
    internal const float GroundRange=228;
    void OuterGround(int first,int half)
    {
        // Шаг не меньше 24 м при любом размере клетки. Для радиуса 228 м
        // хватает 11 узлов от центра с учётом перемещения и округления.
        float innerSize=unit*VillagePlan.GardenStep;
        if((half-1)*innerSize>=GroundRange+Margin)return;
        int spacing=Mathf.Max(4,Mathf.CeilToInt(24f/innerSize));
        int stride=spacing*VillagePlan.GardenStep;
        float size=stride*unit;
        int cx=Mathf.RoundToInt(origin.x/size),cz=Mathf.RoundToInt(origin.z/size);
        int start=Mathf.CeilToInt((half+1f)/spacing+.5f);
        int last=Mathf.Max(start,Mathf.CeilToInt((GroundRange+Margin)/size+.5f));
        hills??=new Tile[HillSide*HillSide];
        int edge=2*half,row=edge+1;
        SideStrip(first,1,0,-1);
        SideStrip(first+edge*row,1,0,1);
        SideStrip(first,row,-1,0);
        SideStrip(first+edge,row,1,0);

        void SideStrip(int inner,int step,int dx,int dz)
        {
            int count=edge;
            for(int r=start;r<=last;r++)
            {
                int outer=positions.Count;
                for(int s=-r;s<=r;s++)
                {
                    int i=cx+(dx==0 ? s : dx*r),j=cz+(dz==0 ? s : dz*r);
                    int x=i*stride,z=j*stride;
                    ref var t=ref hills[(j&(HillSide-1))*HillSide+(i&(HillSide-1))];
                    if(!t.present || t.x!=x || t.z!=z)
                    {
                        t=new Tile {present=true,x=x,z=z};
                        (t.elevation,t.wet,t.field,_)=plan.DistantSurface(x,z);
                    }
                    positions.Add(new Vector3(x,t.elevation,z)*unit);
                    tones.Add(new Vector4(t.wet?1:0,0,Terrain,t.field?1:0));
                }
                // Разное число отрезков. У каждого узла внутренней кромки
                // есть ребро к внешней, включая все вершины исходной сетки.
                int next=2*r,a=0,b=0;
                while(a<count || b<next)
                {
                    indices.Add(inner+a*step);
                    indices.Add(outer+b);
                    if((a+1)*next<=(b+1)*count)indices.Add(inner+(++a)*step);
                    else indices.Add(outer+(++b));
                }
                inner=outer; step=1; count=next;
            }
        }
    }

    // Сохраняем корень, верхушку и развилки при смене детализации.
    // Высоты и размах — в клетках, как в TreeGenerator.Grow и Spruce.
    void Canopy(Vector3Int root,int height,TreeGenerator.Kind kind,bool distant,bool border=false)
    {
        var p=(Vector3)root+Vector3.one*.5f;
        bool fruit=kind==TreeGenerator.Kind.Orchard;
        bool fir=kind==TreeGenerator.Kind.Spruce;
        float Noise(int k)=>VoxelRenderer.Hash(root.x,k,root.z);
        int start=(int)(Noise(17)*4);
        float tone=(fir ? .17f : fruit ? .32f : .26f)+.10f*Noise(11);
        int fork=fir ? Mathf.Max(15,(height-3)/4) : fruit ? height/3 : height*4/10;
        int cap=fir || border ? 3 : fruit ? 4 : 6;

        // Сужение ствола к развилкам. У основания есть запас на разницу
        // между сглаженным дальним рельефом и высотой конкретной клетки.
        PlantBlock(p,-3,fork+2,fruit ? 0 : 1,fruit ? 0 : 1,.14f,true);
        PlantBlock(p,fork+2,height-cap,0,0,.12f,true);

        if(fir)
        {
            // Как в TreeGenerator.Spruce, ярус через 4–5 клеток, размах
            // от 11 до 1. У группы лап общая середина и опущенные концы.
            int span=height-fork-3;
            int layer=0;
            for(int y=fork;y<height-5;y+=(distant?7:4)+(Noise(135+layer++)>.5f?1:0))
            {
                float t=(float)(y-fork)/span;
                int r=Mathf.RoundToInt((1-t)*6)+2;
                int shift=(Noise(80+layer)>.5f?1:-1);
                int rise=distant ? 5 : 3;
                float light=tone+.06f*t+.05f*Noise(165+layer);
                PlantBlock(p,y-2,Mathf.Min(height-2,y+rise),r-1,r-1,light);
                if(distant || t>.88f)continue;
                for(int s=0;s<4;s++)
                {
                    bool x=(s&1)==0;
                    var axis=(x ? Vector3.right : Vector3.forward)*(s<2 ? 1 : -1);
                    var across=x ? Vector3.forward : Vector3.right;
                    float f=Noise(46+layer*7+s);
                    int width=Mathf.Max(1,Mathf.RoundToInt((1-t)*2.5f+.6f));
                    int thick=1+Mathf.RoundToInt((1-t)*(1+f));
                    int reach=r+Mathf.RoundToInt((1-t)*(1+f*2));
                    int drop=Mathf.RoundToInt((1-t)*(1+3*f));
                    var tip=p+axis*reach+across*(shift*(1-s/2*2)*Mathf.RoundToInt((r-2)*.5f));
                    PlantBlock(tip,y-drop-2,y+1,x?width:thick,x?thick:width,light+.045f*f);
                }
            }
            PlantBlock(p,height-6,height,1,1,tone+.08f);
            return;
        }

        // Лиственные и плодовые. Разная высота развилок оставляет окна
        // между шапками. Короткие побеги разбивают их контур вблизи.
        int length=border ? 5 : fruit ? 7 : 11;
        for(int i=0;i<(fruit || distant ? 4 : 6);i++)
        {
            int side=(start+i*3)&3;
            bool x=(side&1)==0;
            var axis=(x ? Vector3.right : Vector3.forward)*(side<2 ? 1 : -1);
            var across=x ? Vector3.forward : Vector3.right;
            float f=Noise(24+i);
            int y=fork+Mathf.RoundToInt((height-cap-fork)*(.12f+.17f*(i%4)+.14f*f));
            int reach=Mathf.RoundToInt(length*(1-.07f*i)*(.82f+.18f*Noise(37+i)));
            int r=cap-(f<.42f ? 1 : 0);
            int offset=i<4 ? Mathf.RoundToInt((Noise(43+i)-.5f)*r*1.6f) : (i==4 ? 1 : -1)*r;
            int rise=1+Mathf.RoundToInt((height-cap-y)*(.16f+.28f*Noise(69+i)));
            int top=Mathf.Min(height-1,y+rise+r);
            float light=tone+.07f*i/3+.035f*f;
            var tip=p+axis*reach+across*offset;
            PlantBlock(p+axis*(reach/2),y,y+(fruit ? 1 : 2),x?reach/2:0,x?0:reach/2,.14f,true);
            PlantBlock(tip,y,top-1,r,r,light);
            if(distant)continue;
            int sign=offset>=0 ? -1 : 1;
            var spur=tip-axis*(reach/3)+across*((r+1)*sign);
            PlantBlock(spur,y-1,y+rise,r-1,r-1,light*.81f);
            var leaf=tip+axis*r-across*(r-1)*sign;
            PlantBlock(leaf,y+rise-2,top-1,r/2,r/2,light+.045f);
            if((side&1)==0)
                PlantBlock(tip+across*sign,y+rise,Mathf.Min(height,top+2),r-1,r-1,light+.04f);
        }
        PlantBlock(p,height-cap*2,height-3,cap-1,cap-1,tone+.075f);
        var peak=p+new Vector3(Mathf.RoundToInt((Noise(74)-.5f)*cap),0,
            Mathf.RoundToInt((Noise(75)-.5f)*cap));
        PlantBlock(peak,height-cap,height,cap-2,cap-2,tone+.095f);
    }

    // Восемь общих вершин. Центр проходит по оси клетки, размеры заданы
    // радиусами в целых клетках. Небольшой отступ у листьев разделяет
    // совпадающие грани соседних побегов при наложении.
    void PlantBlock(Vector3 p,int low,int high,int rx,int rz,float tone,bool wood=false)
    {
        int n=positions.Count;
        int kind=wood ? Post : Foliage;
        float inset=wood ? 0 : .12f*tone;
        float x=rx+.5f-inset,z=rz+.5f-inset;
        float bottom=p.y+low-.5f-inset,top=p.y+high-.5f;
        float shade=tone*.5f;
        // У листвы шейдер читает номер угла вместо материала.
        void Corner(float dx,float y,float dz,float light)
        {
            int tag=wood ? (int)Finish.Umber : positions.Count-n;
            positions.Add(new Vector3(p.x+dx,y,p.z+dz)*unit);
            tones.Add(new Vector4(light,0,kind,tag));
        }
        Corner(-x,bottom,-z,shade);Corner(x,bottom,-z,shade);
        Corner(x,bottom,z,shade);Corner(-x,bottom,z,shade);
        Corner(-x,top,-z,tone);Corner(x,top,-z,tone);
        Corner(x,top,z,tone);Corner(-x,top,z,tone);
        Quad(n,n+1,n+2,n+3);
        Quad(n+4,n+7,n+6,n+5);
        Quad(n,n+4,n+5,n+1);
        Quad(n+1,n+5,n+6,n+2);
        Quad(n+2,n+6,n+7,n+3);
        Quad(n+3,n+7,n+4,n);
    }
}
