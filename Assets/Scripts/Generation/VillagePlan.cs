using System;
using UnityEngine;
using Condition = HousePlan.Condition;

// Неизменяемый план одного забега. Рабочие потоки читают только числа и готовые клетки.
internal sealed partial class VillagePlan
{
    internal const int Ground=32, Middle=VoxelWorld.MapSide/2, Road=Middle-72;
    const int Front=30;
    internal readonly HousePlan[] houses;
    internal readonly HousePlan home;
    internal readonly Vector3Int spawn;
    internal readonly Vector3Int impact;
    internal readonly Vector3Int[] gates;
    static readonly int[] Radii={350,940,1800};
    readonly int seed, pondX, pondZ;
    readonly bool after;
    readonly byte rock,dirt,wood,grass,leaves,water,metal,asphalt;
    readonly float noise;

    internal VillagePlan(HouseCatalog catalog, MaterialLibrary library, int seed, bool after, int occupied)
    {
        this.seed=seed;
        this.after=after;
        rock=catalog.stone; wood=catalog.wood; dirt=catalog.dirt;
        byte Id(string name)
        {
            int id=library.materials.FindIndex(m=>m.name==name);
            if (id<=0 || id>=255) throw new ArgumentException("Для деревни нужен материал "+name);
            return (byte)id;
        }
        grass=Id("Grass"); leaves=Id("Leaves"); water=Id("Water"); metal=Id("Bedrock"); asphalt=Id("Asphalt");
        var rnd=new SimRandom((uint)seed);
        rnd.Seed(1,0);
        noise=rnd.Rf()*400;
        branchSide=VoxelRenderer.Hash(seed,13,181)<.5f ? 1 : -1;
        lanes=Roads(rnd,out FarmX,out FarmZ,out pondX,out pondZ,out pierX,out pierZ);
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
            var center=hero ? new Vector3Int(Middle,Ground,Middle) : plot.Center(rnd);
            int turns=(plot.lane.vertical ? 1 : 0)+(plot.side>0 ? 0 : 2);
            plot.house=houses[i]=new HousePlan(catalog,rnd.Ri(int.MaxValue),center,
                turns,state,!hero && rnd.Ri(4)==0,(HousePlan.Household)rnd.Ri(5));
        }
        home=houses[heroLot];
        impact=home.bed;
        spawn=home.World(-home.Local(home.entry).x,1,13);
        gates=new Vector3Int[after ? Radii.Length*2 : 0];
        for (int i=0;i<gates.Length;i++)
        {
            int radius=Radii[i/2]-7;
            // Поиск косяка на внутренней оболочке кольца в месте пересечения улицы.
            float best=float.MaxValue;
            for (int d=radius/2;d<=radius;d++)
            {
                int x=impact.x+(i%2==0 ? d : -d);
                int z=lanes[1].axis[x]-5;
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
            if (dx<=40) return Mathf.RoundToInt(Mathf.Lerp(gate.z+5,street,(dx-22)/18f));
        }
        return street;
    }

    // Вызывается после очистки буферов ColumnGenerator. Координата Y идёт с шагом 256.
    internal void Fill(WorldColumn column)
    {
        int x0=column.x*16,z0=column.z*16;
        var ids=column.ids;
        for (int z=z0;z<z0+16;z++)
        for (int x=x0;x<x0+16;x++)
        {
            int at=(z-z0)*16+x-x0;
            var site=new Site(this,x,z);
            int h=Elevation(x,z,site,out int surface);
            bool ditch=site.plot!=null && site.street>=17 && site.street<=21;
            int top=ditch ? h-3 : h;
            for (int y=0;y<=top;y++) ids[at+(y<<8)]=y<top-4 ? rock : dirt;
            for (int y=h+1;y<=surface;y++) ids[at+(y<<8)]=water;
            if (site.asphalt)
            {
                ids[at+(Ground<<8)]=asphalt;
                ids[at+((Ground-1)<<8)]=rock;
                if (surface==0)
                    for (int y=h+1;y<Ground-1;y++) ids[at+(y<<8)]=rock;
            }
            else if (Pier(x,z))
            {
                ids[at+((WaterLine+2)<<8)]=wood;
            }
            else if (site.DirtRoad)
            {
                if (site.track==-5 || site.track==-4 || VoxelRenderer.Hash(x,seed,z)<.06f)
                    ids[at+(h<<8)]=rock;
                else if (site.track<=-7 && VoxelRenderer.Hash(x,seed,z)<.35f) ids[at+((h+1)<<8)]=grass;
            }
            else if (site.plot!=null && site.street>=17)
            {
                Yard(ids,at,x,z,site.plot,site.street-Front);
            }
            else if (surface==0 && site.track>5)
            {
                if (site.field ? Furrow(x,z,site.crop)%4!=0 : VoxelRenderer.Hash(x,seed,z)<.58f)
                    ids[at+((h+1)<<8)]=grass;
            }
        }
        Infrastructure(column);
        foreach (var house in houses)
            if (house.condition!=Condition.Vacant && x0<=house.center.x+house.halfX && x0+15>=house.center.x-house.halfX &&
                z0<=house.center.z+house.halfZ && z0+15>=house.center.z-house.halfZ)
                house.Write(column);
        Trees(column);
        if (after) Walls(column);
        for (int i=0;i<ids.Length;i++) if (ids[i]==water) column.mass[i]=1;
    }

    void Yard(byte[] ids,int at,int x,int z,Plot plot,int v)
    {
        var house=plot.house;
        var lane=plot.lane;
        int s=lane.S(x,z),u=s-plot.start;
        int width=plot.end-plot.start;
        int gate=Math.Abs(s-lane.S(house.entry.x,house.entry.z));
        int side=Math.Abs(s-lane.S(house.center.x,house.center.z));
        int rear=plot.side*(lane.T(house.center.x,house.center.z)-lane.axis[s])-Front+HousePlan.Z;
        void Put(int y,byte id) => ids[at+((Ground+y)<<8)]=id;
        void Post(int height,byte id)
        {
            for (int y=1;y<=height;y++) Put(y,id);
        }
        bool worn=house.condition>=Condition.Abandoned;
        bool drive=u>=7 && u<=22;
        if (v<0)
        {
            if (v<=-7 && (gate<=5 || drive)) Put(0,wood);
            return;
        }
        if (house.Contains(x,z) && house.condition!=Condition.Vacant)
        {
            int back=rear-v;
            if ((house.seed&2)!=0 && side<=12 && back<=20)
            {
                Put(-16,rock);
                bool wall=side==12 || back==20 || back==0 && side>5;
                for (int y=-15;y<0;y++)
                    Put(y,wall ? rock : side>=9 && back>3 && y<=-12 ? wood : (byte)0);
            }
            return;
        }
        if ((u==0 || s==plot.end-1 && v>plot.sharedDepth || v==plot.Back(s) || v==0 && gate>5 && !drive) &&
            (!worn || (u+v)%29>8))
        {
            Post((u+v)%7==0 ? 6 : 5,wood);
            return;
        }
        if (house.condition==Condition.Vacant)
        {
            if ((u==32 || u==88) && v>20 && v<68) Put(0,rock);
            else Put(1,grass);
            return;
        }
        if (gate<=5 && v<68 || drive && v<113) return;
        // Лестница во дворе выходит к погребу под задним краем дома.
        // До стенки колодца остаётся не меньше 16 клеток.
        if ((house.seed&2)!=0 && side<=5 && v>rear && v<=rear+32)
        {
            int steps=Math.Min(16,1+(rear+32-v)/2);
            for (int y=0;y>-steps;y--) Put(y,0);
            Put(-steps,wood);
            return;
        }
        if (Math.Abs(v-99)<=4 && u<84) return;
        if (house.household==HousePlan.Household.Couple && u>=5 && u<=32 && v>=161 && v<=195)
        {
            if (u==5 || u==32 || v==195 || v==161 && (u<14 || u>23)) Post(15,wood);
            else if (u<11) Post(4,wood);
            else if (u>24 && v>=185) Post(8,rock);
            if (!worn || u<18) Put(16,wood);
            return;
        }
        if (u>=4 && u<=26 && v>=113 && v<=144)
        {
            if (v==113 && drive) return;
            if (u==4 || u==26 || v==113 || v==144) Post(14,wood);
            if (!worn || u<18) Put(15,rock);
            return;
        }
        if (u>=width-17 && u<=width-5 && v>=36 && v<=66)
        {
            Post((u+v)%3+4,wood);
            return;
        }
        int well=Math.Max(Math.Abs(u-width+26),Math.Abs(v-104));
        if (well<=5)
        {
            if (well==5) Post(4,rock);
            else for (int y=-12;y<=0;y++) Put(y,y<=-8 ? water : (byte)0);
            return;
        }
        if (u>38 && u<width-12 && v>=125 && v<plot.Back(s)-9 && !worn && !plot.Garden(s,v))
        {
            int rows=house.condition==Condition.Empty ? 0 : house.household switch
            {
                HousePlan.Household.Single => 3,
                HousePlan.Household.Workshop => 5,
                HousePlan.Household.Couple => 11,
                _ => 7
            };
            if (u%6<3 && u<39+6*rows) Put(1,grass);
            else if (u>=39+6*rows && VoxelRenderer.Hash(x,seed,z)<.65f) Put(1,grass);
            return;
        }
        if (VoxelRenderer.Hash(x,seed,z)<(worn ? .87f : .18f)) Put(1,grass);
    }

    // По одной потенциальной точке на квадрат 12×12. Соседи видят те же корни.
    void Trees(WorldColumn c)
    {
        int x0=c.x*16,z0=c.z*16;
        for (int tz=Math.Max(0,z0-3)/12;tz<=(z0+18)/12;tz++)
        for (int tx=Math.Max(0,x0-3)/12;tx<=(x0+18)/12;tx++)
        {
            int x=tx*12+3+(int)(VoxelRenderer.Hash(tx,seed,tz)*6);
            int z=tz*12+3+(int)(VoxelRenderer.Hash(tz,seed,tx)*6);
            if (x>=VoxelWorld.MapSide || z>=VoxelWorld.MapSide) continue;
            var site=new Site(this,x,z);
            bool garden=site.plot!=null && site.plot.Garden(site.plot.lane.S(x,z),site.street-Front);
            if (garden ? VoxelRenderer.Hash(tx,seed+17,tz)>.46f : !Forest(x,z,site)) continue;
            int h=Elevation(x,z,site,out _), top=h+(garden ? 7 : 10)+(int)(VoxelRenderer.Hash(tx,seed+7,tz)*7);
            for (int zz=Math.Max(z0,z-3);zz<=Math.Min(z0+15,z+3);zz++)
            for (int xx=Math.Max(x0,x-3);xx<=Math.Min(x0+15,x+3);xx++)
            {
                int at=(zz-z0)*16+xx-x0;
                int r=(xx-x)*(xx-x)+(zz-z)*(zz-z);
                if (r==0) for (int y=h+1;y<=top;y++) c.ids[at+(y<<8)]=wood;
                for (int y=-3;y<=3;y++)
                    if (r+y*y<=11 && c.ids[at+((top+y)<<8)]==0) c.ids[at+((top+y)<<8)]=leaves;
            }
        }
    }

    static float RingDistance(float radius) => Math.Min(Math.Abs(radius-Radii[0]),
        Math.Min(Math.Abs(radius-Radii[1]),Math.Abs(radius-Radii[2])));

    internal bool NearWall(Vector3Int p)
    {
        if (!after) return false;
        int x=p.x-impact.x,z=p.z-impact.z;
        float r=Mathf.Sqrt(x*x+z*z);
        return RingDistance(r)<48 || r>Radii[0] && r<Radii[2] && Math.Abs(Math.Abs(x)-Math.Abs(z))<64;
    }

    internal bool WallTop(int y,byte id) => id==metal && y>Ground+14 && y<=Ground+72;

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
            bool street=ring<=20 && Math.Abs(z+impact.z-RouteZ(x+impact.x))<=4;
            if (street && ring<=20) c.ids[at+((Ground+1)<<8)]=0;
            if (ring>8 && !spoke) continue;
            // Ось прохода совпадает с уже проложенной улицей.
            bool opening=ring<=8 ? ring<6 || street :
                sector<=7 || Math.Abs(radius-650)<10 || Math.Abs(radius-1380)<10;
            for (int y=0;y<=Ground+72;y++)
                c.ids[at+(y<<8)]=opening && y>Ground && y<=Ground+16 ? (byte)0 : metal;
        }
    }
}
