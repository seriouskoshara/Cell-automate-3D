using System;
using System.Collections.Generic;
using UnityEngine;

// Радиальная сеть. Один ряд опор обслуживает обе стороны улицы.
// Координаты зажимов задаются один раз и для столбов, и для физики проводов.
internal sealed partial class VillagePlan
{
    readonly PowerLineSettings lines;
    internal int WireId => lines.wireId;
    internal readonly List<(Vector3Int a,Vector3Int b,float sag)> cables=new();
    internal int TrunkCount { get; private set; }
    readonly Dictionary<Vector2Int,Dictionary<int,(byte id,Finish finish)>> powerCells=new();
    internal readonly struct PowerPole
    {
        internal readonly Vector3Int foot,arm;
        internal readonly int height,turn;
        internal PowerPole(Vector3Int foot,Vector3Int arm,int height,int turn)
        {
            this.foot=foot;
            this.arm=arm;
            this.height=height;
            this.turn=turn;
        }

        internal Vector3Int Along => new(arm.z,0,arm.x);
        // Уклон 1:4. Половину клетки округляем вниз, чтобы на короткой
        // траверсе с двумя проводами сместился ровно один конец.
        internal Vector3Int Offset(int k) => arm*k+Along*(turn*Mathf.CeilToInt((k-2)*.25f));
    }

    readonly List<PowerPole> poles=new();
    readonly HashSet<Vector3Int> mastTops=new();
    internal bool IsMast(Vector3Int p) => mastTops.Contains(p);
    readonly HashSet<Vector2Int> wireCorridor=new();

    int WireOffset(int index) => index*lines.spacing-(lines.count-1)*lines.spacing/2;
    Vector3Int ClampAt(int pole,int index)
    {
        var post=poles[pole];
        return post.foot+Vector3Int.up*(post.height+1)+post.Offset(WireOffset(index));
    }

    void Cable(Vector3Int a,Vector3Int b)
    {
        if (CrossesWall(a,b)) return;
        float percent=Mathf.Lerp(lines.minSag,lines.maxSag,VoxelRenderer.Hash(a.x,seed,a.z));
        float sag=(b-a).magnitude*percent*.01f;
        // По пути пролёта может оказаться гребень выше обеих опор.
        // При разметке просеки оставляем запас под насыпь и рост человека.
        int steps=Math.Max(1,Math.Max(Math.Abs(a.x-b.x),Math.Abs(a.z-b.z))/4);
        for (int i=0;i<=steps;i++)
        {
            var line=Vector3.Lerp(a,b,(float)i/steps);
            var p=Vector3Int.RoundToInt(line);
            int road=GroundAt(p.x,p.z)+(HighwayY-Ground);
            sag=Math.Min(sag,line.y-road-ResidentLook.Clearance-1);
            wireCorridor.Add(new Vector2Int(p.x>>3,p.z>>3));
        }
        cables.Add((a,b,Math.Max(0,sag)));
    }

    bool UnderWire(int x,int z)
    {
        for (int i=(x-10)>>3;i<=(x+10)>>3;i++)
        for (int j=(z-10)>>3;j<=(z+10)>>3;j++)
            if (wireCorridor.Contains(new Vector2Int(i,j))) return true;
        return false;
    }

    void PlanCables()
    {
        var targets=new List<int>[RoadCount];
        var runs=new List<int>[RoadCount];
        var branches=new List<(int parent,int child,Vector3Int corner)>();
        for (int i=0;i<targets.Length;i++) targets[i]=new();
        foreach (var plot in plots)
        {
            if (!plot.house.HasRoof) continue;
            var row=targets[Array.IndexOf(lanes,plot.lane)];
            row.Add(plot.start);
            row.Add(plot.end-1);
        }

        var station=Transformer();
        targets[3].Add(station.z+16);
        targets[3].Add(FarmZ+280);
        // От листьев к корню: промежуточный переулок нужен даже без домов,
        // если за ним есть жилой проезд. Повторный въезд в сеть не запитываем.
        for (int i=junctions.Count-1;i>=0;i--)
        {
            var j=junctions[i];
            if (j.closing || targets[j.child].Count==0) continue;
            var p=j.point;
            p.y=WalkHeight(p.x,p.z);
            targets[j.parent].Add(lanes[j.parent].S(p.x,p.z));
            targets[j.child].Add(lanes[j.child].S(p.x,p.z));
            branches.Add((j.parent,j.child,p));
        }
        for (int i=0;i<runs.Length;i++)
            runs[i]=PlanRun(lanes[i],targets[i]);
        TrunkCount=cables.Count;

        // Ответвление — единый кабель с ближайшего крайнего изолятора.
        Vector3Int Tap(int id,Vector3Int target)
        {
            int best=int.MaxValue;
            Vector3Int tap=ClampAt(runs[id][0],0);
            foreach (int pole in runs[id])
            for (int i=0;i<lines.count;i++)
            {
                var cell=ClampAt(pole,i);
                int distance=(cell-target).sqrMagnitude;
                if (distance>=best) continue;
                best=distance;
                tap=cell;
            }
            return tap;
        }
        Cable(station,Tap(3,station));
        foreach (var (parent,child,corner) in branches)
        {
            var a=Tap(parent,corner);
            var b=Tap(child,a);
            Cable(Tap(parent,b),b);
        }
        for (int i=0;i<2;i++)
        {
            int z=FarmZ+130+i*150;
            var foot=new Vector3Int(FarmX+104,GroundAt(FarmX+104,z),z);
            var mast=Mast(foot);
            Cable(Tap(3,mast),mast);
        }
        foreach (var plot in plots)
        {
            if (!plot.house.HasRoof) continue;
            var mast=Service(plot.house);
            Cable(Tap(Array.IndexOf(lanes,plot.lane),mast),mast);
        }
        foreach (var plot in plots)
            plot.border.RemoveAll(plant=>plant.height>12 && UnderWire(plant.root.x,plant.root.z));
    }

    List<int> PlanRun(Lane lane,List<int> targets)
    {
        var run=new List<int>();
        if (targets.Count==0) return run;
        targets.Sort();
        var sites=new SortedSet<int>();
        // Места на межах соседних рядов могут почти совпадать.
        // В разрывах застройки ставим промежуточные опоры вдоль изгибов.
        int step=lines.followPlots ? 196 : lines.step;
        int from=targets[0],end=targets[^1];
        sites.Add(from);
        foreach (int to in targets)
        {
            if (to!=end && (!lines.followPlots || to-from<86)) continue;
            int count=Math.Max(1,Mathf.RoundToInt((float)(to-from)/step));
            for (int n=1;n<=count;n++) sites.Add(from+Mathf.RoundToInt((float)(to-from)*n/count));
            from=to;
        }
        if (lane==lanes[0] && sites.Min<bridgeZ && sites.Max>bridgeZ)
        {
            int bank=BridgeHalfLength+9;
            sites.RemoveWhere(s=>Math.Abs(s-bridgeZ)<bank+18);
            sites.Add(bridgeZ-bank);
            sites.Add(bridgeZ+bank);
        }
        var arm=lane.vertical ? Vector3Int.right : Vector3Int.forward;
        int Place(int goal,int reach)
        {
            // Сначала пробуем небольшое смещение вдоль и поперёк улицы.
            // У ворот, моста или на мокрой обочине остаётся обычный поиск.
            int along=Mathf.RoundToInt(8*VoxelRenderer.Hash(goal,seed+301,lane.start))-4;
            int across=Mathf.RoundToInt(4*VoxelRenderer.Hash(goal,seed+302,lane.start))-2;
            for (int d=-1;d<=2*reach;d++)
            {
                int s=goal+(d<0 ? along : d%2==0 ? d/2 : -(d+1)/2);
                if (s<lane.start || s>lane.end) continue;
                var foot=lane.Point(s,lane.axis[s]+lane.front-8+(d<0 ? across : 0));
                if (!PoleSite(foot)) continue;
                int rise=Mathf.RoundToInt(4*VoxelRenderer.Hash(foot.x,seed+303,foot.z))-2;
                int turn=Mathf.RoundToInt(2*VoxelRenderer.Hash(foot.x,seed+304,foot.z))-1;
                int height=Math.Max(PowerLineSettings.MinHeight,lines.height+rise);
                poles.Add(new PowerPole(foot,arm,height,turn));
                return poles.Count-1;
            }
            return -1;
        }
        foreach (int goal in sites)
        {
            int pole=Place(goal,80);
            if (pole>=0) run.Add(pole);
        }
        int Along(int i) => lane.S(poles[i].foot.x,poles[i].foot.z);
        run.Sort((i,j)=>Along(i).CompareTo(Along(j)));
        // На изгибе проверяем сам пролёт. Прямая между опорами может
        // срезать поворот и пройти над двором или серединой проезжей части.
        for (int n=1;n<run.Count;n++)
        {
            int a=Along(run[n-1]),b=Along(run[n]),mid=(a+b)/2;
            if (b-a<64) continue;
            int bend=Math.Abs(2*lane.axis[mid]-lane.axis[a]-lane.axis[b]);
            if (bend<=12 && (poles[run[n]].foot-poles[run[n-1]].foot).sqrMagnitude<=250*250) continue;
            int pole=Place(mid,(b-a)/4);
            if (pole<0) continue;
            run.Insert(n,pole);
            n--;
        }
        for (int n=0;n<run.Count;n++)
        {
            if (n>0)
                for (int i=0;i<lines.count;i++) Cable(ClampAt(run[n-1],i),ClampAt(run[n],i));
            Post(run[n],n%4==1);
        }
        return run;
    }

    bool PoleSite(Vector3Int p)
    {
        if ((uint)p.x>=Size || (uint)p.z>=Size || OnBridge(p.x,p.z)) return false;
        int x=p.x-FarmX,z=p.z-FarmZ;
        if (x>=40 && x<=104 && z>=42 && z<=520 && FarmAccess(z)<5) return false;
        if (StationDrive(p.x,p.z)) return false;
        var site=new Site(this,p.x,p.z);
        if (site.pavedEdge<5 || site.track<4) return false;
        if (site.place!=null && Math.Abs(site.place.Local(p.x,p.z).x)<19) return false;
        if (site.plot is Plot plot && (site.street>=plot.lane.front-2 ||
            Math.Abs(plot.lane.S(p.x,p.z)-plot.Entrance)<15)) return false;
        Elevation(p.x,p.z,site,out int waterLevel);
        if (waterLevel!=0) return false;
        foreach (var place in places)
            if ((place.center-p).sqrMagnitude<25*25) return false;
        foreach (var pole in poles)
            if ((pole.foot-p).sqrMagnitude<24*24) return false;
        return true;
    }

    Finish PowerFinish(int x,int y,int z,byte id)
    {
        if(powerCells.TryGetValue(new Vector2Int(x>>4,z>>4),out var cells) &&
           cells.TryGetValue((y<<8)+((z&15)<<4)+(x&15),out var cell) && cell.id==id)return cell.finish;
        return Finish.Raw;
    }

    void ElectricCell(Vector3Int p,byte id,Finish finish)
    {
        var key=new Vector2Int(p.x>>4,p.z>>4);
        if (!powerCells.TryGetValue(key,out var list)) powerCells.Add(key,list=new());
        list[(p.y<<8)+((p.z&15)<<4)+(p.x&15)]=(id,finish);
    }

    void WritePower(WorldColumn column)
    {
        if (!powerCells.TryGetValue(new Vector2Int(column.x,column.z),out var list)) return;
        foreach (var cell in list) column.ids[cell.Key]=cell.Value.id;
    }

    void Post(int index,bool lantern)
    {
        var post=poles[index];
        var foot=post.foot;
        int h=Elevation(foot.x,foot.z,new Site(this,foot.x,foot.z),out _);
        for (int y=h-foot.y+1;y<post.height;y++)
            ElectricCell(foot+Vector3Int.up*y,(byte)lines.poleId,y<=4?Finish.Tar:y<=8?Finish.Lime:Finish.Ash);
        void Beam(Vector3Int center,int first,int last,byte id,Finish finish)
        {
            var prev=center+post.Offset(first);
            ElectricCell(prev,id,finish);
            for (int k=first+1;k<=last;k++)
            {
                var cell=center+post.Offset(k);
                // На ступеньке оставляем соединение гранью для расчёта опор.
                if (prev+post.arm!=cell) ElectricCell(prev+post.arm,id,finish);
                ElectricCell(cell,id,finish);
                prev=cell;
            }
        }
        Beam(foot+Vector3Int.up*post.height,WireOffset(0),WireOffset(lines.count-1),(byte)lines.poleId,Finish.Umber);
        for (int i=0;i<lines.count;i++) ElectricCell(ClampAt(index,i),(byte)lines.insulatorId,Finish.Enamel);
        if (!lantern || post.height<30) return;
        // Кронштейн и плафон над краем проезжей части.
        var basePoint=foot+Vector3Int.up*Math.Min(post.height-6,32);
        Beam(basePoint,-10,-1,steel,Finish.Ridge);
        for (int k=8;k<=11;k++)
        for (int w=-1;w<=1;w++)
        {
            var p=basePoint+post.Offset(-k)+post.Along*w;
            ElectricCell(p,steel,Finish.Slate);
            if (k==9 || k==10) ElectricCell(p-Vector3Int.up,paint,Finish.Cream);
        }
    }

    Vector3Int Mast(Vector3Int foot)
    {
        for (int y=31;y<36;y++) ElectricCell(foot+Vector3Int.up*y,steel,Finish.Zinc);
        var mast=foot+Vector3Int.up*36;
        ElectricCell(mast,(byte)lines.insulatorId,Finish.Enamel);
        mastTops.Add(mast);
        return mast;
    }

    Vector3Int Service(HousePlan house)
    {
        // Стояк у карниза, щит со счётчиком заподлицо с внутренней стеной сеней.
        var layout=house.layout;
        int x=layout.X(layout.axis-9),z=-house.Z;
        for (int y=14;y<=30;y++) ElectricCell(house.World(x,y,z-1),steel,Finish.Ridge);
        for (int dx=-1;dx<=1;dx++)
        for (int y=11;y<=16;y++){
            bool dial=dx==0 && y is 14 or 15;
            ElectricCell(house.World(x+dx,y,z+layout.shell-1),dial?paint:steel,dial?Finish.GlassBlue:Finish.Dado);
        }
        return Mast(house.World(x,0,z-1));
    }

    int StationX => FarmX+78;
    int StationZ => FarmZ+100;
    Vector3Int StationCenter => new(StationX,GroundAt(StationX,StationZ),StationZ);
    bool StationAt(int x,int z) => lines.enabled && Math.Abs(x-StationX)<=11 && Math.Abs(z-StationZ)<=14;
    bool StationDrive(int x,int z) => lines.enabled && x>FarmX+32+FarmLane.radius &&
        x<StationX-11 && Math.Abs(z-StationZ)<=8;

    Vector3Int Transformer()
    {
        // Сухая площадка между остановкой и въездом в мастерскую.
        var center=StationCenter;
        for (int x=center.x-12;StationDrive(x,center.z);x--)
        for (int z=center.z-8;z<=center.z+8;z++)
            ElectricCell(new Vector3Int(x,GroundAt(x,z),z),gravel,Finish.Raw);
        for (int x=-11;x<=11;x++)
        for (int z=-14;z<=14;z++)
        {
            var p=center+new Vector3Int(x,0,z);
            ElectricCell(p,rock,Finish.PaverDark);
            ElectricCell(p+Vector3Int.up,rock,Finish.Paver);
            if (Math.Abs(x)>10 || Math.Abs(z)>13) continue;
            ElectricCell(p+Vector3Int.up*24,steel,Finish.Slate);
            if (Math.Abs(x)>9 || Math.Abs(z)>12) continue;
            bool wall=Math.Abs(x)==9 || Math.Abs(z)==12;
            for (int y=2;y<=23;y++)
            {
                if (!wall && y<23) continue;
                bool door=x==-9 && Math.Abs(z)<=8 && y<=20;
                bool vent=Math.Abs(z)==12 && Math.Abs(x)<=6 && y>=14 && y<=20 && y%2==0;
                bool seam=door && (z==0 || Math.Abs(z)==2 && y>=9 && y<=11);
                ElectricCell(p+Vector3Int.up*y,!seam && (door || vent) ? steel : rock,
                    seam||vent?Finish.CastIron:door?Finish.Pine:y<=5?Finish.Ridge:Finish.Lime);
            }
        }
        // Знак молнии на створке со стороны подъезда.
        string[] bolt={"...##","..##.",".##..","#####","..##.",".##..",".#..."};
        for (int row=0;row<bolt.Length;row++)
        for (int col=0;col<bolt[row].Length;col++)
            if (bolt[row][col]=='#') ElectricCell(center+new Vector3Int(-9,18-row,-2-col),paint,Finish.Signal);
        for (int y=25;y<=30;y++) ElectricCell(center+Vector3Int.up*y,steel,Finish.Ridge);
        return Mast(center);
    }
}
