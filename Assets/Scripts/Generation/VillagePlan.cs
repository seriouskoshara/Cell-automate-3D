using System;
using UnityEngine;
using Condition = HousePlan.Condition;

// Неизменяемый план одного забега. Рабочие потоки читают только числа и готовые клетки.
internal sealed partial class VillagePlan
{
    internal const int Ground=32, Middle=VoxelWorld.MapSide/2, Road=Middle-72;
    readonly int playerWidth,laneWidth;
    internal int PlayerWidth => playerWidth;
    internal readonly int laneCount,bridgeZ;
    int BridgeHalfWidth => lanes[0].radius+playerWidth+3;
    int RiverHalfWidth => banks[MainX(bridgeZ)];
    int BridgeHalfLength => RiverHalfWidth+24;
    internal readonly HousePlan[] houses;
    internal readonly HousePlan home;
    internal readonly Vector3Int spawn;
    internal readonly Vector3Int impact;
    internal const int ShellWidth=8, ExitMargin=64;
    internal readonly int outerRadius;
    internal int InsideRadius => outerRadius-ShellWidth;
    readonly int seed, pondX, pondZ;
    readonly bool after;
    readonly byte rock,dirt,wood,grass,leaves,water,steel,metal,foundation,asphalt,paint,gravel,sand,clay;
    readonly float noise;
    internal readonly VillageCatalog data;

    internal VillagePlan(HouseCatalog catalog, MaterialLibrary library, int seed, bool after, int occupied, float playerDiameterCells=5,
        PowerLineSettings powerLines=null,VillageCatalog settings=null,EstateSettings estates=null)
    {
        data=(settings??new VillageCatalog()).Snapshot(library?.materials.Count??256);
        this.seed=seed;
        this.after=after;
        rock=catalog.stone; wood=catalog.wood; dirt=catalog.dirt;
        houseGlass=catalog.glass;
        int oilId=library.materials.FindIndex(m=>m.name=="Oil"&&m.kind==MatKind.Liquid);
        oil=(byte)(oilId>0&&oilId<255?oilId:0);
        byte Id(string name)
        {
            int id=library.materials.FindIndex(m=>m.name==name);
            if (id<=0 || id>=255) throw new ArgumentException("Для деревни нужен материал "+name);
            return (byte)id;
        }
        steel=Id("Steel");
        grass=Id("Grass"); leaves=Id("Leaves"); water=Id("Water"); metal=after?Id("Hull"):(byte)0; foundation=after?Id("Bedrock"):(byte)0; asphalt=Id("Asphalt");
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
        // Отдельный поток для географии. Изменения полей и леса не меняют адреса домов.
        var land=rnd.Fork();
        land.Seed(101,0);
        riverSide=data.controlStreet || land.Ri(2)==0 ? 1 : -1;
        pondWidth=data.controlStreet ? 140 : 100+land.Ri(151);
        pondDepth=data.controlStreet ? 90 : 70+land.Ri(101);
        land.Seed(102,0);
        groveScale=.00065f+.0011f*land.Rf();
        forestThreshold=.395f+.14f*land.Rf();
        clearingRadius=1600+land.Ri(1800);
        relief=14+land.Ri(25);
        lanes=Roads(rnd,land,out FarmX,out FarmZ,out pondX,out pondZ,out pierX,out pierZ,out bridgeZ);
        PlanCommons(occupied);
        fields=PlanFields(land);
        plots=Subdivide(rnd);
        elevations=PlanRelief();
        foreach (var lane in lanes) lane.plan=this;
        lines=(powerLines ?? new PowerLineSettings()).Snapshot(library);
        LevelInfrastructure();
        if(data.controlStreet) OrderControlStreet();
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
        if(data.controlStreet) SetControlHomes(used,order);
        for (int i=0;i<plots.Length;i++)
        {
            var plot=plots[i];
            bool hero=i==heroLot;
            rnd.Seed(3,i+1);
            var idle=(Condition)(1+rnd.Ri(4));
            var state=used[i] ? Condition.InUse : idle;
            if(data.controlStreet && i<=12) state=ControlState(i);
            int houseSeed=rnd.Ri(int.MaxValue);
            var size=HouseLayout.Extents(houseSeed);
            var center=plot.Center(rnd,size,hero);
            int turns=(plot.lane.vertical ? 1 : 0)+(plot.side>0 ? 0 : 2);
            bool shut=!hero && rnd.Ri(4)==0;
            var type=(HousePlan.Household)rnd.Ri(5);
            if(data.controlStreet && i>0 && i<=12)
                type=i is 5 or 11 ? HousePlan.Household.Couple : i==6 ? HousePlan.Household.Summer : HousePlan.Household.Single;
            if(garageTrial && i==17) type=HousePlan.Household.Workshop;
            if(estates?.enabled==true){
                var plan=new EstatePlan(houseSeed,i,estates,state,type,data.controlStreet,plot.lane==lanes[1],hero);
                center=plot.Position(plan,hero);
                center=HouseBase(center,turns,plan.width/2,plan.depth/2);
                plot.house=houses[i]=new HousePlan(catalog,plan,center,turns);
                plot.workshop=plan.pattern==3&&plan.occupied;
            }else {
                if (state!=Condition.Vacant) center=HouseBase(center,turns,size.x,size.y);
                plot.house=houses[i]=new HousePlan(catalog,houseSeed,center,turns,state,shut,type);
            }
            if (plot.house.HasRoof) LevelPorches(plot.house);
            plot.workshop|=data.controlStreet && (i==11 || garageTrial && i==17);
            plot.PlanBuildings();
        }
        foreach (var plot in plots) LevelYardBuildings(plot);
        PlanStock();
        if(estates?.enabled==true)ShareGardens();
        foreach (var plot in plots)
        {
            plot.PlanOutbuildings(data.controlStreet);
            foreach (var building in plot.buildings) LevelLot(plot,building.rect);
        }
        // Координаты дверей, утвари и маршрутов выдаём уже в мировом Y.
        foreach (var plot in plots)
        {
            plot.FitYardDoors(this,catalog);
            plot.FurnishShed(catalog);
            plot.PlanPaths();
            plot.PlanBorder();
        }
        ProtectApproaches();
        PlanTracks();
        PlanTurns();
        home=houses[heroLot];
        impact=home.bed;
        int closest=Math.Min(Math.Min(impact.x,impact.z),Size-1-Math.Max(impact.x,impact.z));
        outerRadius=closest-ExitMargin;
        PlanYards();
        PlanLowShrubs();
        if (lines.enabled) PlanCables();
        PlanFences();
        PlanWindows();
        var start=home.layout.Target(HousePlan.Room.Bedroom);
        spawn=home.World(start.x,1,start.y);
    }

    internal int RouteZ(int x) => lanes[1].axis[Math.Clamp(x,lanes[1].start,lanes[1].end)];

    // Вызывается после очистки буферов ColumnGenerator. Координата Y идёт с шагом 256.
    internal void Fill(WorldColumn column)
    {
        int x0=column.x*16,z0=column.z*16;
        var ids=column.ids;
        // Не больше одного корня на клетку плана. Высокую траву поднимаем
        // последней, чтобы ветки, подоконники и постройки прерывали стебель.
        Span<(int soil,float neglect)> patches=stackalloc (int,float)[256];
        byte[] protectedHeight=null;
        int count=0;
        for (int z=z0;z<z0+16;z++)
        for (int x=x0;x<x0+16;x++)
        {
            int at=(z-z0)*16+x-x0;
            var site=new Site(this,x,z);
            float soilY=SurfaceHeight(x,z,site,out int surface);
            byte cover=dirt,subsoil=dirt;
            bool blade=false;
            float neglect=0;
            if (site.DirtRoad && !site.asphalt && surface==0)
                soilY+=TrackSurface(x,z,site,out cover,out subsoil,out blade);
            int h=Mathf.RoundToInt(soilY);
            for (int y=0;y<=h;y++) ids[at+(y<<8)]=y<h-4 ? rock : dirt;
            for (int y=h+1;y<=surface;y++) ids[at+(y<<8)]=water;
            if (OnBridge(x,z))
                Bridge(ids,at,x,z,h);
            else if (site.asphalt)
            {
                RoadBed(ids,at+(h<<8),x,z,site.track);
            }
            else if (Pier(x,z))
            {
                ids[at+((WaterLine+2)<<8)]=wood;
                int dx=Math.Abs(x-pierX);
                if (dx==6)
                {
                    bool pile=PierOffset(z)%9==0;
                    for (int y=pile ? h+1 : WaterLine+1;y<=WaterLine+1;y++) ids[at+(y<<8)]=wood;
                }
            }
            else if (site.DirtRoad)
            {
                int top=at+(h<<8);
                if (cover==rock)
                    for (int y=Math.Min(h,GroundAt(x,z)-1);y<=h;y++) ids[at+(y<<8)]=rock;
                else if (surface==0) LaySoil(ids,top,cover,subsoil);
                if (blade) ids[top+256]=grass;
            }
            else if (site.place!=null && site.pavedEdge>12)
            {
                var yard=new YardColumn(ids,at+(h<<8));
                CommonColumn(site.place,x,z,ref yard);
                if (yard.BareGround(dirt)) neglect=site.place.abandoned ? 1f : .38f;
            }
            else if (site.plot!=null && site.street>=site.plot.lane.front)
            {
                var plot=site.plot;
                Yard(column,at+(h<<8),x,z,plot,site.street-plot.lane.front,out neglect);
                // Ветки не должны занимать пустоту под целой крышей. Там появятся
                // физические тела, которых ещё нет в буфере клеток колонки.
                var house=plot.house;
                if(house.condition<=Condition.Empty){
                    var local=plot.Local(x,z);
                    int height=house.estate!=null&&house.Contains(x,z)?house.estate.levels*EstatePlan.Storey:
                        plot.shed.Contains(local)?23:plot.ServiceNear(local.x,local.y,1)?26:0;
                    if(height>0){
                        protectedHeight??=new byte[256];
                        protectedHeight[at]=(byte)(h+height);
                    }
                }
            }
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
            if (neglect>0)
            {
                // Узкий порог под закрытой калиткой оставляет место створке.
                if (site.plot!=null && site.plot.AtSill(x,z)) ids[at+(h<<8)]=wood;
                else patches[count++]=(at+(h<<8),neglect);
            }
        }
        Infrastructure(column);
        foreach (var house in houses)
            if (house.condition!=Condition.Vacant && x0<=house.center.x+house.halfX && x0+15>=house.center.x-house.halfX &&
                z0<=house.center.z+house.halfZ && z0+15>=house.center.z-house.halfZ)
                house.Write(column);
        WriteRails(column);
        WritePower(column);
        Trees(column,protectedHeight);
        for (int i=0;i<count;i++)
        {
            var (soil,neglect)=patches[i];
            GrassClump(ids,soil,x0+(soil&15),z0+((soil>>4)&15),neglect);
        }
        WriteStreet(column);
        if (after) Walls(column);
        for (int i=0;i<ids.Length;i++)
            if (ids[i]==water || oil!=0&&ids[i]==oil) column.mass[i]=1;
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
        void Put(int y,byte id) => ids[at+(y<<8)]=id;
        void Post(int height,byte id)
        {
            for (int y=1;y<=height;y++) Put(y,id);
        }
        bool worn=house.condition>=Condition.Abandoned;
        bool drive=plot.Opening(s);
        if (house.Contains(x,z) && house.condition!=Condition.Vacant)
        {
            // После записи фундамента трава взойдёт только в проёмах с грунтом.
            if (house.condition==Condition.Ruin) neglect=1f;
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
        if(plot.PathAt(u,v)==YardPath.Shore)
        {
            neglect=GrowthOnPath(plot.SurfaceAt(u,v),.82f);
            return;
        }
        if (Fence(column,at,plot,s,v))
        {
            // Трава заполняет просветы штакетника и полосу под сеткой.
            neglect=.1f;
            return;
        }
        var yard=new YardColumn(ids,at);
        if(data.controlStreet && ControlDetail(plot,u,d,v,ref yard)) return;
        if(plot.blocked && drive && v>=3 && v<=5)
        {
            Post(10+(u%3),wood);
            return;
        }
        if (house.condition==Condition.Vacant)
        {
            if (plot.foundation.Contains(local) && (u==plot.foundation.xMin || u==plot.foundation.xMax-1)) Put(0,rock);
            else neglect=1;
            return;
        }
        if(StockYard(plot,local,ids,at)) return;
        if(plot.Services(local,ref yard,this))return;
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
                for (int y=17;y<=19;y++) Put(y,0);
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
            if(plot.workshop && !wall && house.estate==null)
            {
                // Верстак у глухой стены, тиски с выступающими губками, стеллаж с железом.
                int right=shed.xMax-u, back=shed.yMax-d;
                if(right>=4 && right<=21 && back>=4 && back<=10)
                {
                    Put(8,wood);Put(9,wood);
                    if((right==5 || right==20) && (back==5 || back==9)) Post(9,wood);
                    if(right>=7 && right<=11 && back>=7 && back<=10)
                    { Put(10,rock); if(right!=9) Put(11,rock); }
                }
                if(right>=4 && right<=7 && back>=15 && back<=28)
                {
                    if(back==15 || back==28) Post(15,wood);
                    for(int h=3;h<=15;h+=6) { Put(h,wood); if((back+h)%4<2) Put(h+1,rock); }
                }
            }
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
        var footing=plot.SurfaceAt(u,v);
        if (footing==Footing.Board) { Put(0,wood); return; }
        if (footing==Footing.Slab) { Put(0,rock); Put(-1,gravel); return; }
        bool tended=house.condition==Condition.InUse||house.estate?.usedGarden==true;
        if (tended && plot.PathAt(u,v)==YardPath.None && u>57 && u<width-18 && v>=188 && v<plot.Back(s)-9 && !plot.Garden(s,v))
        {
            int rows=house.household switch
            {
                HousePlan.Household.Single => 3,
                HousePlan.Household.Workshop => 5,
                HousePlan.Household.Couple => 11,
                _ => 7
            };
            if(house.estate!=null)rows=house.estate.rows;
            if (u%6<3 && u<58+6*rows) Put(1,grass);
            else if (u>=58+6*rows) neglect=.38f;
            return;
        }
        // Косой реже проходят вдоль межи, за сараем и в дальнем саду.
        int fenceDistance=Math.Min(Math.Min(u,width-1-u),Math.Min(v,plot.Back(s)-v));
        float margin=Mathf.Clamp01(1-fenceDistance/12f);
        float backLot=Mathf.Clamp01((v-160)/65f);
        if(house.estate!=null&&house.estate.tended)margin*=.4f;
        float idle=house.condition switch
        {
            Condition.InUse=>.16f, Condition.Empty=>.46f, Condition.Abandoned=>.78f, _=>.91f
        };
        if(house.estate is EstatePlan ep){
            if(ep.tended)idle*=.55f;
            if(plot.shed.Contains(new Vector2Int(u,d+5))&&ep.years>3)idle=.98f;
            if(ep.usedGarden&&v>188&&u>55&&u<95)idle=.14f;
        }
        neglect=GrowthOnPath(footing,Mathf.Clamp01(idle+.31f*margin+.21f*backLot));
    }

    internal const int GardenStep=24, ForestStep=36;
    bool GardenTree(int tx,int tz) => VoxelRenderer.Hash(tx,seed+17,tz)<.78f;

    // Одинаковая привязка деревьев для генератора колонок и дальней сцены.
    // Отсечение по границам колонки должно оставаться до построения Site.
    internal bool TreePosition(int tx,int tz,bool garden,out int x,out int z)
    {
        x=z=0;
        if(garden && !GardenTree(tx,tz))return false;
        int step=garden ? GardenStep : ForestStep;
        float jitter=garden ? .26f : .56f;
        x=tx*step+(int)(step*(.5f+jitter*(VoxelRenderer.Hash(tx,seed+31,tz)-.5f)));
        z=tz*step+(int)(step*(.5f+jitter*(VoxelRenderer.Hash(tx,seed+53,tz)-.5f)));
        return (uint)x<Size && (uint)z<Size;
    }

    internal int TreeHeight(int x,int z,bool garden,out Vector3Int root,out TreeGenerator.Kind kind)
    {
        root=default;
        kind=default;
        if((uint)x>=Size || (uint)z>=Size)return 0;
        if(garden)
        {
            int clearance=int.MaxValue;
            var plot=FindPlot(x,z,ref clearance,out int street);
            if(plot==null || !plot.Garden(plot.lane.S(x,z),street-plot.lane.front))return 0;
        }
        var site=new Site(this,x,z);
        if(!garden && !Forest(x,z,site))return 0;
        int h=Elevation(x,z,site,out int surface);
        if(surface!=0 || UnderWire(x,z))return 0;
        root=new Vector3Int(x,h,z);
        bool spruce=!garden && Math.Abs(z-channel[x])-banks[x]>60 &&
            VoxelRenderer.Hash(x,seed+11,z)<Mathf.PerlinNoise(x*.006f,noise+z*.006f);
        kind=garden ? TreeGenerator.Kind.Orchard : spruce ? TreeGenerator.Kind.Spruce : TreeGenerator.Kind.Broadleaf;
        float growth=VoxelRenderer.Hash(x,seed+7,z);
        return garden ? 26+(int)(10*growth) : (spruce ? 58 : 48)+(int)(24*growth);
    }

    void Trees(WorldColumn c,byte[] protectedHeight)
    {
        var trees=new TreeGenerator(seed,wood,leaves,grass,c,protectedHeight);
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
                if (!TreePosition(tx,tz,garden,out int x,out int z) ||
                    x<x0-reach || x>x0+15+reach || z<z0-reach || z>z0+15+reach) continue;
                int height=TreeHeight(x,z,garden,out var root,out var kind);
                if(height>0)trees.Grow(root,kind,height,radius,garden ? 6 : 8,length);
            }
        }
    }

    internal bool Shell(float radius) => after && radius>=InsideRadius && radius<outerRadius;

    void Walls(WorldColumn column)
    {
        for(int at=0;at<256;at++)
        {
            int dx=column.x*16+(at&15)-impact.x;
            int dz=column.z*16+(at>>4)-impact.z;
            if(!Shell(Mathf.Sqrt(dx*dx+dz*dz))) continue;
            column.ids[at]=foundation;
            for(int y=1;y<=Ground+72;y++) column.ids[at+(y<<8)]=metal;
        }
    }
}
