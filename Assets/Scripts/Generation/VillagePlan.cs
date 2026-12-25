using System;
using UnityEngine;
using Condition = HousePlan.Condition;

// Неизменяемый план одного забега. Рабочие потоки читают только числа и готовые клетки.
internal sealed partial class VillagePlan
{
    const int GateHalf=HouseFurniture.GateWidth/2;
    internal const int Ground=32, Middle=VoxelWorld.MapSide/2, Road=Middle-72;
    readonly int playerWidth,laneWidth;
    internal readonly int laneCount,bridgeZ;
    int BridgeHalfWidth => lanes[0].radius+playerWidth+3;
    int RiverHalfWidth => banks[MainX(bridgeZ)];
    int BridgeHalfLength => RiverHalfWidth+24;
    internal readonly HousePlan[] houses;
    internal readonly HousePlan home;
    internal readonly Vector3Int spawn;
    internal readonly Vector3Int impact;
    internal readonly Vector3Int[] gates;
    static readonly int[] Radii={350,940,1800};
    readonly int seed, pondX, pondZ;
    readonly bool after;
    readonly byte rock,dirt,wood,glass,grass,leaves,water,metal,asphalt,paint,gravel,sand,clay;
    readonly float noise;

    internal VillagePlan(HouseCatalog catalog, MaterialLibrary library, int seed, bool after, int occupied, float playerDiameterCells=5,
        PowerLineSettings powerLines=null)
    {
        this.seed=seed;
        this.after=after;
        rock=catalog.stone; wood=catalog.wood; glass=catalog.glass; dirt=catalog.dirt;
        byte Id(string name)
        {
            int id=library.materials.FindIndex(m=>m.name==name);
            if (id<=0 || id>=255) throw new ArgumentException("Для деревни нужен материал "+name);
            return (byte)id;
        }
        grass=Id("Grass"); leaves=Id("Leaves"); water=Id("Water"); metal=Id("Bedrock"); asphalt=Id("Asphalt");
        paint=Id("RoadPaint"); gravel=Id("Gravel"); sand=Id("Sand"); clay=Id("Clay");
        playerWidth=Mathf.CeilToInt(Mathf.Clamp(playerDiameterCells,4,6));
        // Два места, по клетке на борта и ещё ширина человека на боковые зазоры.
        int carWidth=2*playerWidth+2;
        laneWidth=carWidth+playerWidth;
        laneCount=VoxelRenderer.Hash(seed,71,29)<.7f ? 4 : 2;
        var rnd=new SimRandom((uint)seed);
        rnd.Seed(1,0);
        noise=rnd.Rf()*400;
        branchSide=VoxelRenderer.Hash(seed,13,181)<.5f ? 1 : -1;
        lanes=Roads(rnd,out FarmX,out FarmZ,out pondX,out pondZ,out pierX,out pierZ,out bridgeZ);
        plots=Subdivide(rnd);
        houses=new HousePlan[plots.Length];
        const int heroLot=0;
        // Соседние дворы пустеют группами. Центр застройки всегда обжит.
        var order=new int[houses.Length];
        var scores=new int[houses.Length];
        for (int i=0;i<houses.Length;i++)
        {
            order[i]=i;
            rnd.Seed(2,i/3);
            int group=rnd.Ri(1000);
            rnd.Seed(4,i);
            scores[i]=i==heroLot ? -1 : (group+rnd.Ri(120))*houses.Length+i;
        }
        Array.Sort(scores,order);
        var used=new bool[houses.Length];
        for (int i=0;i<Mathf.RoundToInt(houses.Length*Mathf.Clamp(occupied,15,85)*.01f);i++) used[order[i]]=true;
        for (int i=0;i<plots.Length;i++)
        {
            var plot=plots[i];
            bool hero=i==heroLot;
            rnd.Seed(3,i+1);
            var idle=(Condition)(1+rnd.Ri(4));
            var state=used[i] ? Condition.InUse : idle;
            int houseSeed=rnd.Ri(int.MaxValue);
            var center=plot.Center(rnd,HouseLayout.Extents(houseSeed),hero);
            int turns=(plot.lane.vertical ? 1 : 0)+(plot.side>0 ? 0 : 2);
            plot.house=houses[i]=new HousePlan(catalog,houseSeed,center,
                turns,state,!hero && rnd.Ri(4)==0,(HousePlan.Household)rnd.Ri(5));
            plot.PlanBuildings();
            plot.PlanBorder(lanes[0]);
        }
        PlanTracks();
        home=houses[heroLot];
        impact=home.bed;
        lines=(powerLines ?? new PowerLineSettings()).Snapshot(library);
        if (lines.enabled) PlanCables();
        PlanFences();
        var start=home.layout.Target(HousePlan.Room.Bedroom);
        spawn=home.World(start.x,1,start.y);
        gates=new Vector3Int[after ? Radii.Length*2 : 0];
        for (int i=0;i<gates.Length;i++)
        {
            int radius=Radii[i/2]-7;
            // Поиск косяка на внутренней оболочке кольца в месте пересечения улицы.
            float best=float.MaxValue;
            for (int d=radius/2;d<=radius;d++)
            {
                int x=impact.x+(i%2==0 ? d : -d);
                int z=lanes[1].axis[x]-GateHalf-1;
                float error=Math.Abs(Mathf.Sqrt(d*d+(z-impact.z)*(z-impact.z))-radius);
                if (error>=best) continue;
                best=error;
                gates[i]=new Vector3Int(x,Ground+1,z);
            }
        }
    }

    // Короткий прямой участок в толще стены нужен для створки на петле.
    internal int RouteZ(int x)
    {
        int street=lanes[1].axis[x];
        foreach (var gate in gates)
        {
            int dx=Math.Abs(gate.x-x);
            if (dx<=40) return Mathf.RoundToInt(Mathf.Lerp(gate.z+GateHalf+1,street,(dx-22)/18f));
        }
        return street;
    }

    // Вызывается после очистки буферов ColumnGenerator. Координата Y идёт с шагом 256.
    internal void Fill(WorldColumn column)
    {
        int x0=column.x*16,z0=column.z*16;
        var ids=column.ids;
        // Не больше одного корня на клетку плана. Высокую траву поднимаем
        // последней, чтобы ветки, подоконники и постройки прерывали стебель.
        Span<(int soil,float neglect)> patches=stackalloc (int,float)[256];
        int count=0;
        for (int z=z0;z<z0+16;z++)
        for (int x=x0;x<x0+16;x++)
        {
            int at=(z-z0)*16+x-x0;
            var site=new Site(this,x,z);
            int h=Elevation(x,z,site,out int surface);
            byte cover=dirt,subsoil=dirt;
            bool blade=false;
            float neglect=0;
            if (site.DirtRoad && !site.asphalt && surface==0)
                h+=TrackSurface(x,z,site,out cover,out subsoil,out blade);
            for (int y=0;y<=h;y++) ids[at+(y<<8)]=y<h-4 ? rock : dirt;
            for (int y=h+1;y<=surface;y++) ids[at+(y<<8)]=water;
            if (OnBridge(x,z))
                Bridge(ids,at,x,z,h);
            else if (site.asphalt)
            {
                RoadBed(ids,at+(HighwayY<<8),x,z,site.track);
            }
            else if (Pier(x,z))
            {
                ids[at+((WaterLine+2)<<8)]=wood;
                int dx=Math.Abs(x-pierX);
                if (dx==6)
                {
                    bool pile=(z-pierZ+8)%9==0;
                    for (int y=pile ? h+1 : WaterLine+1;y<=WaterLine+1;y++) ids[at+(y<<8)]=wood;
                }
            }
            else if (site.DirtRoad)
            {
                int top=at+(h<<8);
                if (cover==rock)
                    for (int y=Math.Min(h,Ground-1);y<=h;y++) ids[at+(y<<8)]=rock;
                else if (surface==0) LaySoil(ids,top,cover,subsoil);
                if (blade) ids[top+256]=grass;
            }
            else if (site.plot!=null && site.street>=site.plot.lane.front)
                Yard(column,at,x,z,site.plot,site.street-site.plot.lane.front,out neglect);
            else if (surface==0)
            {
                int top=at+(h<<8);
                if (site.plot!=null || site.pavedEdge<=10 || site.track<=6)
                    Verge(ids,top,x,z,site,out neglect);
                else if (site.field)
                {
                    if (Furrow(x,z,site.crop)%4!=0) ids[top+256]=grass;
                }
                else neglect=Forest(x,z,site) ? .32f : .57f;
            }
            if (neglect>0) patches[count++]=(at+(h<<8),neglect);
        }
        Infrastructure(column);
        foreach (var house in houses)
            if (house.condition!=Condition.Vacant && x0<=house.center.x+house.halfX && x0+15>=house.center.x-house.halfX &&
                z0<=house.center.z+house.halfZ && z0+15>=house.center.z-house.halfZ)
                house.Write(column);
        Trees(column);
        if (after) Walls(column);
        for (int i=0;i<count;i++)
        {
            var (soil,neglect)=patches[i];
            GrassClump(ids,soil,x0+(soil&15),z0+((soil>>4)&15),neglect);
        }
        for (int i=0;i<ids.Length;i++)
            if (ids[i]==water) column.mass[i]=1;
    }

    void Yard(WorldColumn column,int at,int x,int z,Plot plot,int v,out float neglect)
    {
        neglect=0;
        var ids=column.ids;
        var house=plot.house;
        var lane=plot.lane;
        var local=plot.Local(x,z);
        int s=lane.S(x,z),u=local.x,d=local.y;
        int width=plot.end-plot.start;
        int side=Math.Abs(s-lane.S(house.center.x,house.center.z));
        int rear=plot.houseRear;
        void Put(int y,byte id) => ids[at+((Ground+y)<<8)]=id;
        void Post(int height,byte id)
        {
            for (int y=1;y<=height;y++) Put(y,id);
        }
        bool worn=house.condition>=Condition.Abandoned;
        bool drive=plot.Opening(s);
        void Path()
        {
            byte cover=RoadSoil(x,z,0,0,out byte subsoil);
            LaySoil(ids,at+(Ground<<8),cover,subsoil);
        }
        if (house.Contains(x,z) && house.condition!=Condition.Vacant)
        {
            int back=rear-d;
            if ((house.seed&2)!=0 && side<=18 && back<=30)
            {
                Put(-24,rock);
                bool wall=side==18 || back==30 || back==0 && side>8;
                for (int y=-23;y<0;y++)
                    Put(y,wall ? rock : side>=14 && back>5 && y<=-18 ? wood : (byte)0);
            }
            return;
        }
        if (house.WindowLedge(x,z,out int crown))
        {
            Put(8,wood); Put(22,wood); Put(crown,wood);
        }
        if (house.Porch(x,z,out int canopy))
        {
            Put(0,wood);
            if (canopy>0) { Put(canopy-1,wood); Put(canopy,rock); }
            return;
        }
        if (Fence(column,at,plot,s,v)) return;
        if (drive && d<plot.shed.yMin)
        {
            // След старого проезда зарастает от краёв. Калитку оставляем свободной.
            if (worn && v>12 && Math.Abs(s-plot.Entrance)>2) neglect=.35f;
            else Path();
            return;
        }
        if (house.condition==Condition.Vacant)
        {
            if (plot.foundation.Contains(local) && (u==plot.foundation.xMin || u==plot.foundation.xMax-1)) Put(0,rock);
            else neglect=1;
            return;
        }
        var bath=plot.bath;
        if (bath.Contains(local))
        {
            int door=bath.xMin+(bath.width-HouseLayout.DoorWidth)/2;
            int edge=Math.Min(u-bath.xMin,bath.xMax-1-u);
            if (d<bath.yMin+HouseLayout.Timber && u>=door && u<door+HouseLayout.DoorWidth)
            {
                for (int y=HouseLayout.DoorHeight+1;y<=23;y++) Put(y,wood);
            }
            else if (edge<HouseLayout.Timber || d<bath.yMin+HouseLayout.Timber || d>=bath.yMax-HouseLayout.Timber)
                Post(23,wood);
            else if (u<Math.Min(door,bath.xMin+9)) Post(6,wood);
            else if (u>=bath.xMax-12 && d>=bath.yMax-17) Post(12,rock);
            if (!worn || u<bath.center.x)
            {
                Put(24,wood);
                int ridge=26+Math.Min(u-bath.xMin,bath.xMax-1-u)/2;
                if (d==bath.yMin || d==bath.yMax-1)
                    for (int y=25;y<ridge;y++) Put(y,wood);
                Put(ridge-1,wood);
                Put(ridge,rock);
            }
            if (u==bath.xMax-8 && d==bath.yMax-9)
                for (int y=13;y<=38;y++) Put(y,rock);
            // Высокое узкое окошко над полком.
            if (u<bath.xMin+HouseLayout.Timber && Math.Abs(d-bath.yMin-18)<=4 && !worn)
                for (int y=17;y<=19;y++) Put(y,u==bath.xMin ? glass : (byte)0);
            return;
        }
        var shed=plot.shed;
        if (shed.Contains(local))
        {
            bool door=d<shed.yMin+HouseLayout.Timber && drive;
            bool wall=u<shed.xMin+HouseLayout.Timber || u>=shed.xMax-HouseLayout.Timber ||
                d<shed.yMin+HouseLayout.Timber || d>=shed.yMax-HouseLayout.Timber;
            if (wall)
                for (int y=door ? HouseLayout.DoorHeight+1 : 1;y<=21;y++) Put(y,wood);
            if (!worn || u<shed.center.x)
            {
                int slope=24+(shed.yMax-1-d)/8;
                if (wall) for (int y=22;y<slope;y++) Put(y,wood);
                Put(slope-1,wood);
                Put(slope,rock);
            }
            if (!wall && d>=shed.yMax-9 && u<shed.xMin+18) Post(6,wood);
            return;
        }
        if (plot.pile.Contains(local))
        {
            int row=(d-plot.pile.yMin)/8;
            Post(8+row%2+(u==plot.pile.xMin || u==plot.pile.xMax-1 ? 1 : 0),wood);
            return;
        }
        int well=Math.Max(Math.Abs(u-plot.well.x),Math.Abs(d-plot.well.y));
        if (well<=8)
        {
            if (well==8) Post(6,rock);
            else for (int y=-18;y<=0;y++) Put(y,y<=-12 ? water : (byte)0);
            int dx=Math.Abs(u-plot.well.x),dz=Math.Abs(d-plot.well.y);
            if (dx==8 && dz==0) for (int y=7;y<=20;y++) Put(y,wood);
            if (dz==0) Put(12,wood);
            if (!worn)
            {
                int ridge=21-dz/2;
                Put(ridge-1,wood);
                Put(ridge,wood);
            }
            return;
        }
        if (d<rear && plot.Walk(s,v) || plot.WellWalk(s,v))
        {
            if (worn && v>6 && Math.Abs(s-plot.Door)>3 && Math.Abs(v-Plot.WalkDepth)>3)
                neglect=.38f;
            else Path();
            return;
        }
        // Лестница во дворе выходит к погребу под задним краем дома.
        // До стенки колодца остаётся не меньше 16 клеток.
        if ((house.seed&2)!=0 && side<=8 && d>rear && d<=rear+48)
        {
            int steps=Math.Min(24,1+(rear+48-d)/2);
            for (int y=0;y>-steps;y--) Put(y,0);
            Put(-steps,wood);
            return;
        }
        if (Math.Abs(v-149)<=6 && u<126)
        {
            if (house.condition!=Condition.InUse) neglect=worn ? .46f : .23f;
            return;
        }
        bool tended=house.condition==Condition.InUse;
        if (tended && u>57 && u<width-18 && v>=188 && v<plot.Back(s)-9 && !plot.Garden(s,v))
        {
            int rows=house.household switch
            {
                HousePlan.Household.Single => 3,
                HousePlan.Household.Workshop => 5,
                HousePlan.Household.Couple => 11,
                _ => 7
            };
            if (u%6<3 && u<58+6*rows) Put(1,grass);
            else if (u>=58+6*rows) neglect=.38f;
            return;
        }
        // Косой реже проходят вдоль межи, за сараем и в дальнем саду.
        int fenceDistance=Math.Min(Math.Min(u,width-1-u),Math.Min(v,plot.Back(s)-v));
        float margin=Mathf.Clamp01(1-fenceDistance/12f);
        float backLot=Mathf.Clamp01((v-160)/65f);
        if (tended && margin==0 && backLot==0)
        {
            if (GrassAt(x,z,.23f)) Put(1,grass);
            return;
        }
        float idle=house.condition switch
        {
            Condition.InUse=>.08f, Condition.Empty=>.46f, Condition.Abandoned=>.78f, _=>.91f
        };
        neglect=Mathf.Clamp01(idle+.31f*margin+.21f*backLot);
    }

    const int GardenStep=24, ForestStep=36;
    bool GardenTree(int tx,int tz) => VoxelRenderer.Hash(tx,seed+17,tz)<.78f;

    void Trees(WorldColumn c)
    {
        var trees=new TreeGenerator(seed,wood,leaves,grass,c);
        BorderPlants(c,trees);
        RoadShrubs(c,trees);
        Plant(true,GardenStep,7,4);
        Plant(false,ForestStep,11,6);

        void Plant(bool garden,int step,int length,int radius)
        {
            int x0=c.x*16,z0=c.z*16,reach=TreeGenerator.Reach(length,radius);
            for (int tz=Math.Max(0,z0-reach)/step;tz<=(z0+15+reach)/step;tz++)
            for (int tx=Math.Max(0,x0-reach)/step;tx<=(x0+15+reach)/step;tx++)
            {
                if (garden && !GardenTree(tx,tz)) continue;
                float jitter=garden ? .26f : .56f;
                int x=tx*step+(int)(step*(.5f+jitter*(VoxelRenderer.Hash(tx,seed+31,tz)-.5f)));
                int z=tz*step+(int)(step*(.5f+jitter*(VoxelRenderer.Hash(tx,seed+53,tz)-.5f)));
                if (x>=Size || z>=Size || x<x0-reach || x>x0+15+reach || z<z0-reach || z>z0+15+reach) continue;
                var site=new Site(this,x,z);
                if (garden)
                {
                    if (site.plot==null || !site.plot.Garden(site.plot.lane.S(x,z),site.street-site.plot.lane.front)) continue;
                }
                else if (!Forest(x,z,site)) continue;
                int h=Elevation(x,z,site,out int surface);
                if (surface!=0) continue;
                bool spruce=!garden && Math.Abs(z-channel[x])-banks[x]>60 &&
                    VoxelRenderer.Hash(x,seed+11,z)<Mathf.PerlinNoise(x*.006f,noise+z*.006f);
                var kind=garden ? TreeGenerator.Kind.Orchard : spruce ? TreeGenerator.Kind.Spruce : TreeGenerator.Kind.Broadleaf;
                float growth=VoxelRenderer.Hash(x,seed+7,z);
                int height=garden ? 26+(int)(10*growth) : (spruce ? 58 : 48)+(int)(24*growth);
                trees.Grow(new Vector3Int(x,h,z),kind,height,radius,garden ? 6 : 8,length);
            }
        }
    }

    static float RingDistance(float radius) => Math.Min(Math.Abs(radius-Radii[0]),
        Math.Min(Math.Abs(radius-Radii[1]),Math.Abs(radius-Radii[2])));

    static bool Spoke(int sector,float radius) => radius>Radii[0] && radius<Radii[2] && sector<=10;

    // Падение происходит последним, до применения архива изменений забега.
    void Walls(WorldColumn c)
    {
        for (int at=0;at<256;at++)
        {
            int x=c.x*16+(at&15)-impact.x,z=c.z*16+(at>>4)-impact.z;
            float radius=Mathf.Sqrt(x*x+z*z);
            float ring=RingDistance(radius);
            int sector=Math.Abs(Math.Abs(x)-Math.Abs(z));
            bool spoke=Spoke(sector,radius);
            bool street=ring<=20 && Math.Abs(z+impact.z-RouteZ(x+impact.x))<=GateHalf;
            if (street && ring>8)
            {
                // У порога ворот плавно снимаем насыпь до уровня прохода.
                int lift=Math.Min(HighwayY-Ground,Math.Max(0,(int)(ring-8)/4));
                byte pavement=c.ids[at+(HighwayY<<8)];
                for (int y=lift+1;y<=HighwayY-Ground+1;y++) c.ids[at+((Ground+y)<<8)]=0;
                if (pavement==asphalt || pavement==paint) c.ids[at+((Ground+lift)<<8)]=pavement;
            }
            if (ring>8 && !spoke) continue;
            // Ось прохода совпадает с уже проложенной улицей.
            bool opening=ring<=8 ? ring<6 || street :
                sector<=7 || Math.Abs(radius-650)<10 || Math.Abs(radius-1380)<10;
            for (int y=0;y<=Ground+72;y++)
                c.ids[at+(y<<8)]=opening && y>Ground && y<=Ground+16 ? (byte)0 : metal;
        }
        // Кольцо толще стены дома. Рядом с косяком освобождаем ход
        // ближнего угла створки при открывании в обе стороны.
        foreach (var gate in gates)
        {
            int x=gate.x-c.x*16,z=gate.z-c.z*16;
            if ((uint)z<16)
                for (int dx=-1;dx<=1;dx+=2)
                    if ((uint)(x+dx)<16)
                        for (int y=gate.y;y<gate.y+HouseFurniture.GateHeight;y++) c.ids[(y<<8)+z*16+x+dx]=0;
            // Над полотном проём закрыт перемычкой, сам тоннель остаётся высоким.
            if ((uint)x>=16) continue;
            for (int dz=1;dz<=HouseFurniture.GateWidth;dz++)
                if ((uint)(z+dz)<16)
                    for (int y=gate.y+HouseFurniture.GateHeight;y<=Ground+16;y++)
                        c.ids[(y<<8)+(z+dz)*16+x]=metal;
        }
    }
}
