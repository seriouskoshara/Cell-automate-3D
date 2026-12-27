using System;
using System.IO;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

internal static class VillageTests
{
    static void RoadScale(HouseCatalog catalog,MaterialLibrary library)
    {
        int Id(string name) => library.materials.FindIndex(m=>m.name==name);
        int asphalt=Id("Asphalt"),paint=Id("RoadPaint"),wood=Id("Wood"),rock=Id("Stone");
        int mud=Id("Mud"),water=Id("Water");
        var col=new WorldColumn(16);
        const int ground=VillagePlan.Ground,deck=VillagePlan.HighwayY;
        foreach (int seed in new[]{777,778,782})
        foreach (int width in new[]{4,6})
        {
            var plan=new VillagePlan(catalog,library,seed,false,55,width);
            var generator=new ColumnGenerator(seed,256,new GenSettings(),library,plan);
            col.Reset(-1,-1);
            byte Read(int x,int y,int z)
            {
                if (col.x!=x>>4 || col.z!=z>>4)
                {
                    col.Reset(x>>4,z>>4);
                    generator.Fill(col);
                }
                return col.ids[(y<<8)+((z&15)<<4)+(x&15)];
            }
            plan.CheckGrid();
            plan.CheckYardPaths();
            if (plan.TrunkCount<2 || plan.TrunkCount%2!=0)
                throw new InvalidOperationException("Нет парных проводов");
            var (a,b,sag)=plan.cables[0];
            if (a.y!=ground+49 || b.y!=ground+49 || sag<=0 || Read(a.x,a.y,a.z)!=rock || Read(b.x,b.y,b.z)!=rock ||
                Read(a.x,a.y-1,a.z)!=wood || Read(b.x,b.y-1,b.z)!=wood ||
                Read((a.x+b.x)/2,ground+23,(a.z+b.z)/2)==rock)
                throw new InvalidOperationException("Крепления и просвет под проводами "+seed);
            int across=Array.FindAll(plan.houses,h=>h.center.z>plan.RiverCenter(h.center.x)).Length;
            if (plan.houses.Length!=60 || (seed==782 ? across!=0 : across<4))
                throw new InvalidOperationException("Распределение дворов по берегам "+seed);
            int z=plan.bridgeZ,x=plan.MainX(z);
            int lines=0,half=0;
            while (half<64)
            {
                int id=Read(x+half,deck,z);
                if (id!=asphalt && id!=paint) break;
                if (Read(x+half,deck+1,z)!=0 || Read(x-half,deck+1,z)!=0)
                    throw new InvalidOperationException("Перекрыта полоса моста");
                half++;
            }
            int count=seed==778 ? 2 : 4;
            if (plan.laneCount!=count || 2*half-1<count*(3*width+2))
                throw new InvalidOperationException("Мост уже расчётной ширины трассы");
            int dash=z-z%40+6;
            for (int dx=1-half;dx<half;dx++)
                if (Read(x+dx,deck,dash)==paint) lines++;
            if (lines!=(count==4 ? 4 : 1)) throw new InvalidOperationException("Разметка моста");
            foreach (int side in new[]{-1,1})
            {
                int edge=x+side*(half+width+2);
                if (Read(edge,deck+6,z)!=wood || Read(edge-side,deck+1,z)!=rock ||
                    Read(x,ground-6,z)!=water || Read(x,deck-2,z)!=rock)
                    throw new InvalidOperationException("Перила, тротуар, русло или балка моста");
                bool support=false;
                for (int dz=8;dz<48;dz++)
                    if (Read(x,ground-5,z+side*dz)==rock && Read(x+6,ground-6,z+side*dz)==water)
                        support=true;
                if (!support) throw new InvalidOperationException("Нет отдельной опоры в русле");
            }
            plan.CheckTracks(Read,mud);
            plan.CheckRoadDetails(Read);
        }
    }

    static void CheckPassage(MaterialLibrary library,byte[] ids,int at,Vector3Int p)
    {
        bool Free(int id) => id==0 || library.materials[id].kind==MatKind.Plant && library.materials[id].passThrough;
        int floor=at+256;
        while (floor>=at-2*256 && Free(ids[floor])) floor-=256;
        if (floor<at-2*256 || library.materials[ids[floor]].kind is not (MatKind.Solid or MatKind.Powder))
            throw new InvalidOperationException($"Разрыв пути к дому {p}, профиль {ids[at-768]}/{ids[at-512]}/{ids[at-256]}/{ids[at]}/{ids[at+256]}/{ids[at+512]}");
        for (int y=1;y<=ResidentLook.Clearance;y++)
            if (!Free(ids[floor+(y<<8)])) throw new InvalidOperationException("Перекрыт путь к дому "+p);
    }

    static void RoadsAndRiver(MaterialLibrary library,ColumnGenerator generator,VillagePlan plan,
        VillagePlan after,VillagePlan other)
    {
        const int ground=VillagePlan.Ground,deck=VillagePlan.HighwayY;
        var col=new WorldColumn(16);
        int cx=-1,cz=-1;
        int At(int x,int y,int z)
        {
            if (cx!=x>>4 || cz!=z>>4)
            {
                cx=x>>4; cz=z>>4;
                col.Reset(cx,cz);
                generator.Fill(col);
            }
            return (y<<8)+((z&15)<<4)+(x&15);
        }

        int asphalt=library.materials.FindIndex(m=>m.name=="Asphalt");
        int paint=library.materials.FindIndex(m=>m.name=="RoadPaint");
        int water=library.materials.FindIndex(m=>m.name=="Water");
        if (asphalt<=0 || library.materials[asphalt].kind!=MatKind.Solid ||
            plan.MainX(0)-plan.MainX(8000)==other.MainX(0)-other.MainX(8000))
            throw new InvalidOperationException("Материал или наклон трассы");
        int bridges=0;
        for (int z=0;z<VoxelWorld.MapSide;z++)
        {
            int x=plan.MainX(z);
            if (x!=after.MainX(z) || !plan.Overview(x,z).Equals(MapColors.Asphalt))
                throw new InvalidOperationException("Ось дороги расходится с картой");
            int at=At(x,deck,z);
            if (col.ids[at]!=asphalt && col.ids[at]!=paint || col.ids[at+256]!=0)
                throw new InvalidOperationException("Разрыв трассы на Z="+z);
            if (Math.Abs(z-plan.RiverCenter(x))<=1)
            {
                bridges++;
                if (col.ids[at-256]==0 || col.ids[at-768]!=0 || col.ids[at-(deck-ground+6)*256]!=water)
                    throw new InvalidOperationException("Нет настила или русла под мостом");
            }
        }
        if (bridges==0) throw new InvalidOperationException("Трасса не пересекает реку");
        for (int x=0;x<VoxelWorld.MapSide;x++)
        {
            int z=plan.RiverCenter(x);
            int i=At(x,ground-6,z);
            if (after.RiverCenter(x)!=z || col.ids[i]!=water || col.mass[i]!=1 ||
                x>0 && Math.Abs(z-plan.RiverCenter(x-1))>2)
                throw new InvalidOperationException("Разрыв реки на X="+x);
        }

        // Обход фактической дорожной сети по карте. Шаг равен радиусу
        // самой узкой тропы. Участки могут выходить на разные стороны поворота.
        const int step=5;
        var seen=new HashSet<Vector2Int>();
        var next=new Queue<Vector2Int>();
        void Visit(int x,int z)
        {
            if (x<0 || z<0 || x>=VoxelWorld.MapSide || z>=VoxelWorld.MapSide) return;
            var point=new Vector2Int(x,z);
            if (seen.Contains(point)) return;
            var color=plan.Overview(x,z);
            if (!color.Equals(MapColors.Road) && !color.Equals(MapColors.Asphalt)) return;
            seen.Add(point);
            next.Enqueue(point);
        }
        Visit(plan.MainX(0)/step*step,0);
        while (next.Count>0)
        {
            var n=next.Dequeue();
            Visit(n.x-step,n.y); Visit(n.x+step,n.y);
            Visit(n.x,n.y-step); Visit(n.x,n.y+step);
        }
        int paved=0;
        var fronts=new HashSet<int>();
        foreach (var house in plan.houses)
        {
            var p=plan.StreetPoint(house);
            fronts.Add(house.turns);
            if (plan.Lot(house.center.x,house.center.z)!=house ||
                !seen.Contains(new Vector2Int(p.x/step*step,p.z/step*step)))
                throw new InvalidOperationException("Нет связи с трассой у дома "+house.center);
            int at=At(p.x,p.y,p.z);
            if (col.ids[at]==asphalt || col.ids[at]==paint) paved++;
            CheckPassage(library,col.ids,at,p);
        }
        if (fronts.Count!=4 || paved==0 || paved>=plan.houses.Length)
            throw new InvalidOperationException("Нет дворов на трассе или боковых улицах");
        int wood=library.materials.FindIndex(m=>m.name=="Wood");
        var pier=plan.PierEnd;
        for (int dz=0;dz<VillagePlan.PierReach;dz++)
        {
            int at=At(pier.x,pier.y,pier.z-dz);
            if (col.ids[at]!=wood || col.ids[at-512]!=water || col.ids[at+256]!=0)
                throw new InvalidOperationException("Мостки должны проходить поверх воды");
        }
        int leaves=library.materials.FindIndex(m=>m.name=="Leaves");
        for (int x=32;x<8000;x+=32)
        {
            int z=plan.RiverCenter(x)+140;
            if (plan.Landmark(x,z)!="Лес") continue;
            At(x,ground,z);
            if (Array.IndexOf(col.ids,(byte)wood)>=0 && Array.IndexOf(col.ids,(byte)leaves)>=0) return;
        }
        throw new InvalidOperationException("В лесу у реки нет деревьев");
    }

    static void CheckPowerLines(HouseCatalog catalog, MaterialLibrary library, int seed, VillagePlan original)
    {
        var settings=new PowerLineSettings
        {
            height=31, count=3, spacing=3, followPlots=false, step=48,
            minSag=5, maxSag=5, wireId=20, poleId=catalog.stone, insulatorId=catalog.wood
        };
        var plan=new VillagePlan(catalog,library,seed,false,55,powerLines:settings);
        plan.CheckGrid();
        if (plan.WireId!=20 || plan.TrunkCount%3!=0 || plan.TrunkCount/3<=original.TrunkCount/2)
            throw new InvalidOperationException("Ручной шаг опор или число проводов");
        for (int i=0;i<plan.TrunkCount;i+=3)
        {
            var (a,b,sag)=plan.cables[i];
            var middle=plan.cables[i+1];
            var last=plan.cables[i+2];
            if (a.y!=VillagePlan.Ground+32 || (a-middle.a).sqrMagnitude!=9 || (b-middle.b).sqrMagnitude!=9 ||
                last.a-middle.a!=middle.a-a || last.b-middle.b!=middle.b-b ||
                Mathf.Abs(sag-(b-a).magnitude*.05f)>.001f || (b-a).sqrMagnitude<16)
                throw new InvalidOperationException("Геометрия ЛЭП");
        }
        // Настройки в инспекторе могут измениться между генерацией соседних колонок.
        settings.enabled=false;
        settings.height=20;
        settings.wireId=25;
        var off=new VillagePlan(catalog,library,seed,false,55,powerLines:settings);
        var p=plan.cables[1].a;
        var column=new WorldColumn(16);
        int index=(p.y<<8)+((p.z&15)<<4)+(p.x&15);
        void Fill(VillagePlan village)
        {
            column.Reset(p.x>>4,p.z>>4);
            new ColumnGenerator(seed,256,new GenSettings(),library,village).Fill(column);
        }
        Fill(plan);
        if (plan.WireId!=20 || column.ids[index]!=catalog.wood || column.ids[index-256]!=catalog.stone ||
            column.ids[index-16*256]!=catalog.stone)
            throw new InvalidOperationException("Материалы изолятора и опоры");
        Fill(off);
        if (off.cables.Count!=0 || column.ids[index]!=0 || column.ids[index-16*256]!=0)
            throw new InvalidOperationException("Отключение ЛЭП");
    }

    static void CheckPressure()
    {
        var grass=new GrassPressure();
        var contacts=new List<GrassPressure.Contact>();
        var bounds=new Bounds(Vector3.zero,Vector3.one*16);
        Matrix4x4 Press(int y,int length,out float tint)
        {
            var m=Matrix4x4.Scale(new Vector3(1,length,1));
            m.m03=m.m23=.5f;
            m.m13=y+length*.5f;
            var wear=new Vector4(0,0,(6<<8)+y,-(int)Finish.Meadow);
            grass.Select(contacts,bounds,1);
            grass.Apply(ref m,ref wear,1,.75f);
            tint=wear.z;
            return m;
        }
        var center=new Vector3(.5f,1,.5f);
        contacts.Add(new GrassPressure.Contact(center+Vector3.up*7,Vector3.one,Quaternion.identity,1,true));
        if(Press(0,6,out _).m11!=6 || grass.Count!=0) throw new InvalidOperationException("След в воздухе");
        contacts.Add(new GrassPressure.Contact(center,Vector3.one,Quaternion.identity,1,true));
        var lower=Press(0,2,out float tint);
        var upper=Press(2,4,out _);
        if(tint>=0 || lower.m11>=2 || grass.Count!=1 ||
            Mathf.Abs(lower.m13+.5f*lower.m11-upper.m13+.5f*upper.m11)>.001f)
            throw new InvalidOperationException("Приминание на границе чанков");
        contacts.Add(new GrassPressure.Contact(center,Vector3.one,Quaternion.Euler(0,45,0),1,false));
        if(Press(0,2,out _).m11!=lower.m11) throw new InvalidOperationException("Двойное сжатие травы");
        contacts.RemoveAt(1);
        grass.Advance(2,1);
        if(Press(0,2,out _).m11!=lower.m11) throw new InvalidOperationException("Трава под ящиком");
        contacts.Clear();
        grass.Advance(0,1);
        if(Press(0,2,out _).m11!=lower.m11) throw new InvalidOperationException("След на паузе");
        grass.Advance(.5f,1);
        float mid=Press(0,2,out _).m11;
        if(grass.Select(contacts,new Bounds(Vector3.right*32,Vector3.one*16),1))
            throw new InvalidOperationException("След за пределами колонки");
        grass.Advance(.5f,1);
        if(mid<=lower.m11 || mid>=2 || Press(0,2,out _).m11!=2 || grass.Count!=0)
            throw new InvalidOperationException("Подъём травы после ухода");
        var tilted=new GrassPressure.Contact(new Vector3(1.7f,6.6f,.5f),Vector3.one,
            Quaternion.Euler(0,0,45),1,false);
        if(tilted.Sample(new Vector3(.5f,0,.5f),6,1,out _)<=0 ||
            tilted.Sample(new Vector3(.5f,0,.5f),5,1,out _)!=0)
            throw new InvalidOperationException("Наклонённый ящик у верхушки");
    }

    internal static void Run(StringBuilder report,MaterialLibrary library,int seed=777)
    {
        void Check(bool ok,string message)
        {
            if (!ok) throw new InvalidOperationException(message);
        }
        using var catalog=new HouseCatalog(library,null);
        PassportTests.Run(catalog,library);
        CheckPressure();
        report.AppendLine("PASS Приминание травы, тело, пауза, стык чанков и восстановление");
        RoadScale(catalog,library);
        report.AppendLine("PASS Дороги, обочины, колеи, мост, мостки, тропа к пруду, остановка, мастерская, склад и ферма");
        var before=new VillagePlan(catalog,library,seed,false,55);
        Check(before.CheckStock()>0,"Хозяйственные постройки");
        report.AppendLine("PASS Хозяйства, межи, вместимость, места и калитки");
        CheckPowerLines(catalog,library,seed,before);
        report.AppendLine("PASS ЛЭП от трансформатора до домов, мастерской и склада, шаг, три провода, материалы и отключение");
        var after=new VillagePlan(catalog,library,seed,true,55);
        RunTests.CheckRun(after,library,report);
        if(Application.isPlaying)
        {
            using var stand=new VillagePopulation(before,.25f);
            RunTests.Census(before,stand);
            report.AppendLine("PASS Перепись по дворам, супруги, свободные места жильцов и гостей");
            stand.TestAI(report,library);
        }
        var home=before.home;
        Check(before.houses.Length==60,"Число участков");
        Check(Array.FindAll(before.houses,h=>h.condition==HousePlan.Condition.InUse).Length==33,"Доля обжитых дворов");
        Check(home.condition==HousePlan.Condition.InUse && home.bed==after.impact,"Центр падения");
        var options=new GenSettings();
        var original=new ColumnGenerator(seed,256,options,library,before);
        var fallen=new ColumnGenerator(seed,256,options,library,after);
        before.CheckFences(original,report);
        before.CheckBuildings(original,report);
        before.CheckGrass(original,report);
        RoadsAndRiver(library,original,before,after,new VillagePlan(catalog,library,seed+1,false,55));
        report.AppendLine("PASS Трасса, связность сети, четыре ориентации дворов, русло, мост и лес");
        var a=new WorldColumn(16);
        var b=new WorldColumn(16);
        var scratch=new WorldColumn(16);
        foreach (var house in before.houses)
        {
            HouseTests.CheckArea(house);
            if (!house.HasRoof) continue;
            // Проверяем ширину прохода на повороте во дворе и обе колеи на выходе.
            var cells=new HashSet<Vector3Int>();
            foreach (var point in before.PathToStreet(house))
            for (int i=-3;i<=3;i++)
            for (int j=-3;j<=3;j++)
                cells.Add(point+new Vector3Int(i,0,j));
            foreach (var p in cells)
            {
                if (scratch.x!=p.x>>4 || scratch.z!=p.z>>4)
                {
                    scratch.Reset(p.x>>4,p.z>>4);
                    original.Fill(scratch);
                }
                int at=(before.ApproachHeight(p.x,p.z)<<8)+((p.z&15)<<4)+(p.x&15);
                CheckPassage(library,scratch.ids,at,p);
            }
        }
        int cellars=0;
        foreach (var house in before.houses)
        {
            if (!house.HasRoof || (house.seed&2)==0) continue;
            cellars++;
            for (int step=0;step<60;step++)
            {
                var p=house.World(0,-Math.Min(24,1+step/2),house.Z+48-step);
                if (scratch.x!=p.x>>4 || scratch.z!=p.z>>4)
                {
                    scratch.Reset(p.x>>4,p.z>>4); original.Fill(scratch);
                }
                int floor=(p.y<<8)+((p.z&15)<<4)+(p.x&15);
                Check(scratch.ids[floor]!=0,"Нет ступени в погреб");
                for (int y=1;y<=12;y++) Check(scratch.ids[floor+(y<<8)]==0,"Низкий вход в погреб");
            }
        }
        Check(cellars>0,"Нет погребов");
        var spawn=home.Local(before.spawn);
        for (int z=spawn.z-3;z<=spawn.z+3;z++)
        for (int x=spawn.x-3;x<=spawn.x+3;x++)
        for (int y=1;y<=ResidentLook.Clearance;y++) Check(!home.Occupied(x,y,z),"Старт в мебели");
        for (int z=(home.center.z-home.halfZ)>>4;z<=(home.center.z+home.halfZ)>>4;z++)
        for (int x=(home.center.x-home.halfX)>>4;x<=(home.center.x+home.halfX)>>4;x++)
        {
            a.Reset(x,z); original.Fill(a);
            b.Reset(511-x,511-z); fallen.Fill(b);
            b.Reset(x,z); fallen.Fill(b);
            Check(a.ids.AsSpan().SequenceEqual(b.ids) && a.mass.AsSpan().SequenceEqual(b.mass),"Дом изменился при падении");
        }
        byte Read(int x,int y,int z)
        {
            if (a.x!=x>>4 || a.z!=z>>4) { a.Reset(x>>4,z>>4); fallen.Fill(a); }
            return a.ids[(y<<8)+((z&15)<<4)+(x&15)];
        }
        byte hull=(byte)library.materials.FindIndex(m=>m.name=="Hull");
        Check(hull>0 && after.outerRadius>3500,"Радиус оболочки");
        for(int angle=0;angle<360;angle+=15)
        {
            var unit=Quaternion.Euler(0,angle,0)*Vector3.forward;
            var middle=after.impact+Vector3Int.RoundToInt(unit*(after.outerRadius-4));
            Check(library.materials[Read(middle.x,0,middle.z)].name=="Bedrock","Основание оболочки");
            for(int y=1;y<=VillagePlan.Ground+72;y++)
                Check(Read(middle.x,y,middle.z)==hull,"Разрыв оболочки "+middle);
            foreach(int r in new[]{350,940,1800,after.outerRadius+10})
            {
                var off=after.impact+Vector3Int.RoundToInt(unit*r);
                Check(Read(off.x,33,off.z)!=hull,"Лишняя стена");
            }
        }
        string dir=Path.Combine(Application.temporaryCachePath,"VillageTest-"+Guid.NewGuid().ToString("N"));
        try
        {
            var archive=new ColumnArchive(dir,fallen,seed,16);
            var bed=home.bed-Vector3Int.up;
            Check(Read(bed.x,bed.y,bed.z)==0,"Кровать записана в колонку");
            foreach (var p in new[]{home.WallSample,new Vector3Int(bed.x,home.center.y,bed.z)})
            {
                a.Reset(p.x>>4,p.z>>4);
                archive.Load(a);
                int i=(p.y<<8)+((p.z&15)<<4)+(p.x&15);
                Check(a.ids[i]!=0,"Нет исходной стены или пола под кроватью");
                a.ids[i]=0;
                archive.Save(a);
                b.Reset(a.x,a.z);
                new ColumnArchive(dir,fallen,seed,16).Load(b);
                Check(a.ids.AsSpan().SequenceEqual(b.ids),"Восстановился разрушенный пол или стена");
            }
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir,true); }
        report.AppendLine("PASS Деревня, 60 дворов, пути, оболочка, швы дома и возврат разрушений");
    }
}

internal sealed partial class VillagePlan
{
    internal void CheckGrid()
    {
        var graph=new Dictionary<Vector3Int,List<Vector3Int>>();
        void Link(Vector3Int p,Vector3Int q)
        {
            if (!graph.TryGetValue(p,out var near)) graph.Add(p,near=new());
            near.Add(q);
        }
        for (int i=0;i<poles.Count;i++)
        {
            var p=poles[i].foot;
            var site=new Site(this,p.x,p.z);
            Elevation(p.x,p.z,site,out int wet);
            if (wet!=0 || site.track<=0 || site.asphalt || OnBridge(p.x,p.z) || StationDrive(p.x,p.z) ||
                site.plot is Plot plot && Math.Abs(plot.lane.S(p.x,p.z)-plot.Entrance)<15)
                throw new InvalidOperationException($"Опора в воде или на проезде {seed} {p}");
            for (int j=0;j<lines.count;j++)
            {
                var clamp=ClampAt(i,j);
                Link(p,clamp);
                Link(clamp,p);
            }
        }
        var column=new WorldColumn(16);
        void Clamp(Vector3Int p)
        {
            column.Reset(p.x>>4,p.z>>4);
            int at=(p.y<<8)+((p.z&15)<<4)+(p.x&15);
            column.ids[at]=column.ids[at-256]=0;
            WritePower(column);
            if (column.ids[at]!=lines.insulatorId || column.ids[at-256]==0)
                throw new InvalidOperationException($"Нет крепления ЛЭП {seed} {p}");
        }
        foreach (var (a,b,sag) in cables)
        {
            if ((a.x-b.x)*(a.x-b.x)+(a.z-b.z)*(a.z-b.z)<16 || (a-b).magnitude>270)
                throw new InvalidOperationException($"Длина пролёта ЛЭП {seed} {a} — {b}");
            Clamp(a);
            Clamp(b);
            Link(a,b);
            Link(b,a);
        }
        var station=new Vector3Int(FarmX+78,Ground+36,FarmZ+100);
        var connected=new HashSet<Vector3Int>();
        var queue=new Queue<Vector3Int>();
        queue.Enqueue(station);
        while (queue.Count>0)
        {
            var p=queue.Dequeue();
            if (!connected.Add(p)) continue;
            foreach (var q in graph[p]) queue.Enqueue(q);
        }
        if (connected.Count!=graph.Count) throw new InvalidOperationException("Отдельная ветка ЛЭП "+seed);
        foreach (var house in houses)
        {
            var mast=house.World(house.layout.X(house.layout.axis-9),36,-house.Z-1);
            if (connected.Contains(mast)!=house.HasRoof)
                throw new InvalidOperationException($"Ввод в дом {seed} {mast}");
        }
        for (int i=0;i<2;i++)
            if (!connected.Contains(new Vector3Int(FarmX+104,Ground+36,FarmZ+130+i*150)))
                throw new InvalidOperationException("Нет ввода в хоздвор "+seed);
    }

    internal Vector3Int HomeWicket => plots[0].Front(plots[0].Entrance);
    internal Wicket HomeLeaf => wickets[0];

    internal void CheckYardPaths()
    {
        var seen=new HashSet<Vector2Int>();
        var queue=new Queue<Vector2Int>();
        foreach (var plot in plots)
        {
            var start=plot.porchRoute[0];
            var goal=plot.porchRoute[^1];
            // Срезы поперёк подхода, в стороне от ворот и крыльца.
            int samples=0,worn=0,width=0;
            for (int i=plot.porchRoute.Count/4;i<plot.porchRoute.Count*3/4;i++)
            {
                var p=plot.porchRoute[i];
                int s=plot.lane.S(p.x,p.z);
                int v=plot.side*(plot.lane.T(p.x,p.z)-plot.lane.axis[s])-plot.lane.front;
                int n=0;
                for (int dv=-10;dv<=10;dv++)
                {
                    var footing=plot.SurfaceAt(s-plot.start,v+dv);
                    if (footing is Footing.Board or Footing.Slab)
                        throw new InvalidOperationException("Мощение поперёк палисадника "+p);
                    if (footing!=Footing.Grass) n++;
                }
                if (n>0) worn++;
                width+=n;
                samples++;
            }
            if (plot.house.condition==HousePlan.Condition.InUse && !plot.blocked)
            {
                if (worn*10<samples*9 || width<samples*8)
                    throw new InvalidOperationException($"След у жилого дома {start}, виден {worn}/{samples}, ширина {width/(float)samples}");
                // Считаем реально примятую середину, без мягкой кромки.
                void CheckLanding(int center,int d,bool alongFence=false)
                {
                    int count=0;
                    for (int u=center-11;u<=center+11;u++)
                        if (plot.SurfaceAt(u,alongFence ? d : d-plot.Offset(plot.start+u))>=Footing.Pressed) count++;
                    if (count<11)
                        throw new InvalidOperationException($"Узкий подход {start}, вход ({center},{d}), ширина {count}");
                }
                int gate=plot.Entrance-plot.start;
                CheckLanding(gate,-3,alongFence:true);
                CheckLanding(gate,4,alongFence:true);
                CheckLanding(plot.Door-plot.start,plot.houseRear-2*plot.house.Z-14);
                CheckLanding(gate,plot.shed.yMin-3);
                if (plot.bath.width>0) CheckLanding((int)plot.bath.center.x,plot.bath.yMin-3);
                foreach (var pen in plot.farm.pens) CheckLanding(pen.bounds.xMin+pen.Half,pen.bounds.yMin-3);
            }
            if ((plot.unusedPath || !plot.house.HasRoof) && (worn>0 ||
                plot.SurfaceAt(plot.Entrance-plot.start,-1)!=Footing.Grass))
                throw new InvalidOperationException("Протоптан вход в пустой двор "+start);
            if (!plot.house.HasRoof || plot.unusedPath) continue;
            // Проверяем связность свободного коридора независимо от износа травы.
            seen.Clear();
            queue.Enqueue(plot.Local(start.x,start.z));
            while (queue.Count>0)
            {
                var q=queue.Dequeue();
                if ((uint)q.x>=plot.end-plot.start || seen.Contains(q) ||
                    plot.PathAt(q.x,q.y-plot.Offset(plot.start+q.x))==YardPath.None) continue;
                seen.Add(q);
                queue.Enqueue(q+Vector2Int.up);
                queue.Enqueue(q+Vector2Int.down);
                queue.Enqueue(q+Vector2Int.left);
                queue.Enqueue(q+Vector2Int.right);
            }
            if (!seen.Contains(plot.Local(goal.x,goal.z)) ||
                !seen.Contains(new Vector2Int(plot.Entrance-plot.start,plot.shed.yMin-1)) ||
                plot.house.condition<=HousePlan.Condition.Empty && !seen.Contains(plot.well-13*Vector2Int.up))
                throw new InvalidOperationException($"Обрыв дорожки на участке {plot.start}, семя {seed}");
        }
    }

    internal IEnumerable<Vector3Int> PathToStreet(HousePlan h)
    {
        var plot=Array.Find(plots,p=>p.house==h);
        var lane=plot.lane;
        var route=new Walk();
        route.Add(h.World(h.layout.X(h.layout.axis),0,-h.Z));
        for (int i=plot.porchRoute.Count-1;i>=0;i--) route.Add(plot.porchRoute[i]);
        route.Add(lane.Point(plot.Entrance,lane.axis[plot.Entrance]));
        return route.Cells();
    }

    internal int ApproachHeight(int x,int z) => Ground+RoadLift(lanes[0].Edge(x,z));

    bool RoadGround(int id) => id==dirt || id==sand || id==clay || id==gravel;

    internal void CheckRoadDetails(Func<int,int,int,byte> read)
    {
        int z=Road-1600;
        var highway=lanes[0];
        foreach (int side in new[]{-1,1})
        {
            int edge=MainX(z)+side*highway.half[z];
            if (read(edge-side,HighwayY,z)!=paint || read(edge+side,HighwayY,z)!=gravel)
                throw new InvalidOperationException("Разметка или подсыпка обочины "+seed);
            if (read(edge,HighwayY-1,z)!=gravel || read(edge,HighwayY-2,z)!=sand ||
                read(edge,HighwayY-3,z)!=sand || read(edge,HighwayY-4,z)!=dirt)
                throw new InvalidOperationException("Основание трассы "+seed);
            int previous=HighwayY;
            for (int d=1;d<=12;d++)
            {
                int x=edge+side*d;
                int top=HighwayY+1;
                while (top>Ground-2 && !RoadGround(read(x,top,z))) top--;
                if (d<=4 && top!=HighwayY || top>previous || previous-top>1 ||
                    d==12 && top!=Ground || !RoadGround(read(x,top-1,z)))
                    throw new InvalidOperationException($"Откос насыпи {seed} на {x},{z}, высота {top} после {previous}");
                previous=top;
            }
        }
        var path=lanes[lanes.Length-1];
        if (PondRadiusSquared(pondX,path.start)>1 || !RoadGround(read(pondX,Ground-1,path.start)))
            throw new InvalidOperationException("Тропа не доходит до пруда");
        if (read(pierX+6,WaterLine,pierZ+10)!=wood || read(pierX,WaterLine,pierZ+10)!=water)
            throw new InvalidOperationException("Свая или просвет под мостками");
        byte Farm(int x,int y,int dz) => read(FarmX+x,Ground+y,FarmZ+dz);
        bool Glazed(int y,int dz) => Farm(110,y,dz)==0 &&
            panes.Exists(r=>r.Contains(new Vector3Int(FarmX+110,Ground+y,FarmZ+dz)));
        if (Farm(62,5,60)!=wood || Farm(44,25,60)!=rock || Farm(45,12,60)!=0 ||
            !Glazed(16,98) || Farm(110,16,248)!=rock || !Glazed(22,248) ||
            Farm(104,18,157)!=0 || Farm(194,18,398)!=0 || Farm(104,18,548)!=0)
            throw new InvalidOperationException("Остановка, мастерская, склад или разобранная ферма");
        foreach (int dz in new[]{60,157,307,457})
            for (int x=32+FarmLane.radius;x<(dz==60 ? 44 : 104);x++)
                if (Farm(x,1,dz)!=0 || Farm(x,0,dz)!=(x<44 ? gravel : rock))
                    throw new InvalidOperationException("Обрыв съезда в хозяйственный двор");
    }

    internal void CheckTracks(Func<int,int,int,byte> read,int mud)
    {
        var lane=lanes[1];
        int paired=0,lowest=Ground,highest=Ground,tracked=0,green=0,gateGreen=0,gateTrail=0;
        var found=new int[256];
        for (int s=Middle-128;s<Middle+128;s++)
        {
            var section=lane.tracks[s-lane.start];
            int Height(float t)
            {
                int z=Mathf.RoundToInt(t);
                for (int y=Ground+6;y>=Ground-6;y--)
                {
                    int id=read(s,y,z);
                    if (id==mud) throw new InvalidOperationException("Грязь на сухой дороге");
                    if (id==grass) found[grass]++;
                    if (RoadGround(id) || id==rock)
                    {
                        if (id==clay && read(s,y-1,z)!=clay)
                            throw new InvalidOperationException("Под глиной нет глинистого слоя");
                        found[id]++;
                        return y;
                    }
                }
                throw new InvalidOperationException("Нет грунта под колеёй");
            }
            if (s%4==0)
                for (int d=-lane.half[s];d<=lane.half[s];d++) Height(lane.axis[s]+d);
            int ridge=Height(section.center);
            int left=Height(section.center-section.wheel),right=Height(section.center+section.wheel);
            if (left<ridge && right<ridge) paired++;
            if (Math.Abs(s-plots[0].Entrance)<=9)
            {
                if (read(s,ridge+1,Mathf.RoundToInt(section.center))==grass) gateGreen++;
                int z=lane.axis[s]+plots[0].side*lane.half[s];
                int finish=GrassFinish(s,z);
                if (read(s,Ground+1,z)==grass &&
                    (finish==-(int)Finish.Pressed || finish==-(int)Finish.Trodden)) gateTrail++;
            }
            if(section.wear>.95f)
            {
                int a=Mathf.RoundToInt(section.center-section.wheel),b=Mathf.RoundToInt(section.center+section.wheel);
                if(!InRut(s,a) || !InRut(s,b) || read(s,left+1,a)==grass || read(s,right+1,b)==grass)
                    throw new InvalidOperationException("Разрыв следа колеса "+s);
                tracked++;
                if(read(s,ridge+1,Mathf.RoundToInt(section.center))==grass) green++;
            }
            lowest=Math.Min(lowest,Math.Min(left,right));
            highest=Math.Max(highest,ridge);
        }
        foreach (byte material in new[]{dirt,sand,clay,gravel,grass})
            if (found[material]<4) throw new InvalidOperationException("На просёлке не хватает материала "+material);
        if (paired<128 || highest-lowest<2) throw new InvalidOperationException("Нет углублений от колёс");
        if (tracked==0 || green*2<tracked) throw new InvalidOperationException("Пустой гребень между колеями");
        if (gateGreen<12 || gateTrail<4)
            throw new InvalidOperationException($"Обрыв дёрна у калитки {seed}, гребень {gateGreen}, подход {gateTrail}");
        int pits=0,stones=0,bushes=0;
        foreach (var road in lanes)
        {
            if (road.tracks==null) continue;
            for (int s=road.start;s<=road.end;s++)
            {
                var section=road.tracks[s-road.start];
                if (section.obstacle==Obstacle.None || section.along!=0) continue;
                if ((section.across-road.axis[s])*(section.center-road.axis[s])>=0)
                    throw new InvalidOperationException("Колея не огибает препятствие "+road.Point(s,section.across));
                var p=road.Point(s,section.across);
                if (section.obstacle==Obstacle.Bush && read(p.x,Ground+1,p.z)==wood) bushes++;
                if (section.obstacle==Obstacle.Pit && read(p.x,Ground,p.z)==0) pits++;
                if (section.obstacle==Obstacle.Boulder && read(p.x,Ground+2,p.z)==rock) stones++;
            }
        }
        if (pits==0 || stones==0 || bushes==0) throw new InvalidOperationException("На дороге нет ям, камней или кустов");
    }

    static int CellAt(ColumnGenerator generator,WorldColumn col,Vector3Int p)
    {
        if (col.x!=(p.x>>4) || col.z!=(p.z>>4))
        {
            col.Reset(p.x>>4,p.z>>4);
            generator.Fill(col);
        }
        return (p.y<<8)+((p.z&15)<<4)+(p.x&15);
    }

    internal void CheckGrass(ColumnGenerator generator,StringBuilder report)
    {
        for (int h=1;h<=2;h++)
            if (VoxelRenderer.GrassColor(-(int)Finish.Straw,h)!=VoxelRenderer.GrassColor(0,h) ||
                VoxelRenderer.GrassColor(-(int)Finish.Hay,h)!=VoxelRenderer.GrassColor(0,h))
                throw new InvalidOperationException("Сухие пятна в скошенной траве");
        var col=new WorldColumn(16);
        var repeat=new WorldColumn(16);
        // Одинаковая полоса между домом и огородом на каждом участке.
        // Сравниваем группы, не требуя зарослей в каждой отдельной колонке.
        int[] samples=new int[3],covered=new int[3],tall=new int[3],dry=new int[3];
        int high=0,shortGrass=0;
        foreach (var plot in plots)
        {
            int group=Math.Min(2,(int)plot.house.condition);
            var p=plot.Front(plot.end-48);
            p+=plot.side*132*(plot.lane.vertical ? Vector3Int.right : Vector3Int.forward);
            col.Reset(p.x>>4,p.z>>4);
            generator.Fill(col);
            repeat.Reset(col.x,col.z);
            generator.Fill(repeat);
            if (!col.ids.AsSpan().SequenceEqual(repeat.ids))
                throw new InvalidOperationException("Состав зарослей изменился при повторной генерации "+p);
            for (int at=0;at<256;at++)
            {
                int soil=(Ground<<8)+at;
                if (col.ids[soil]!=dirt || col.ids[soil+256]!=0 && col.ids[soil+256]!=grass) continue;
                samples[group]++;
                int height=0;
                while (col.ids[soil+((height+1)<<8)]==grass) height++;
                if(height>0) covered[group]++;
                if (height>MaxGrassHeight) throw new InvalidOperationException("Высота травы "+height);
                if (group==2 && height==1) shortGrass++;
                if (height<3) continue;
                tall[group]++;
                if (group==2 && height>=6) high++;
                int x=col.x*16+(at&15),z=col.z*16+(at>>4);
                int color=FinishAt(x,Ground+height,z,grass);
                if (color==-(int)Finish.Straw || color==-(int)Finish.Hay) dry[group]++;
            }
        }
        float Share(int g) => tall[g]/(float)Math.Max(1,samples[g]);
        for(int g=0;g<3;g++)
            if(covered[g]!=samples[g]) throw new InvalidOperationException("Проплешины во дворе "+g);
        report.AppendLine($"PASS Покрытие травой во дворах {covered[0]}/{samples[0]}, {covered[1]}/{samples[1]}, {covered[2]}/{samples[2]}");
        if (Share(2)<=Share(0) || samples[1]>0 && (Share(1)<=Share(0) || Share(1)>=Share(2)) ||
            high==0 || shortGrass==0 || dry[2]==0 || dry[2]>=tall[2])
            throw new InvalidOperationException("Нет перехода от скошенной травы к смешанным зарослям");
        report.AppendLine($"PASS Высокая трава во дворах: жилые {Share(0):P0}, пустующие {Share(1):P0}, запущенные {Share(2):P0}, сухих стеблей среди высоких {dry[2]}/{tall[2]}");
    }

    internal void CheckBuildings(ColumnGenerator generator,StringBuilder report)
    {
        var col=new WorldColumn(16);
        col.Reset(-1,-1);
        int At(Vector3Int p) => CellAt(generator,col,p);

        int sheds=0,baths=0;
        foreach (var plot in plots)
        {
            var h=plot.house;
            if (h.condition==HousePlan.Condition.Vacant) continue;
            // Идём по мировым осям от одного угла, не повторяя расчёт изгиба улицы.
            var lane=plot.lane;
            var along=lane.vertical ? Vector3Int.forward : Vector3Int.right;
            var inward=plot.side*(lane.vertical ? Vector3Int.right : Vector3Int.forward);
            var origin=plot.Front(plot.Entrance)-along*(plot.Entrance-plot.start);
            void Perimeter(Vector3Int corner,int width,int length,Action<Vector3Int,int,int> check)
            {
                if (width<2 || length<2) throw new InvalidOperationException("Пустой контур "+corner);
                for (int z=0;z<length;z+=length-1)
                for (int x=0;x<width;x++) check(corner+x*along+z*inward,x,z);
                for (int x=0;x<width;x+=width-1)
                for (int z=1;z<length-1;z++) check(corner+x*along+z*inward,x,z);
            }
            Perimeter(h.center-h.X*along-h.Z*inward,2*h.X+1,2*h.Z+1,(p,x,z)=>
            {
                int at=At(p);
                if (col.ids[at]!=rock || h.HasRoof && col.ids[at+HousePlan.Ceiling*256]!=wood)
                    throw new InvalidOperationException("Смещён фундамент или потолок дома "+p);
            });
            void Building(RectInt rect,bool bath)
            {
                var corner=origin+rect.xMin*along+rect.yMin*inward;
                Perimeter(corner,rect.width,rect.height,(p,x,z)=>
                {
                    int at=At(p);
                    bool door=z==0 && (bath ? x>=(rect.width-HouseLayout.DoorWidth)/2 && x<(rect.width-HouseLayout.DoorWidth)/2+HouseLayout.DoorWidth :
                        plot.Opening(plot.start+rect.xMin+x));
                    if (door)
                        for (int y=1;y<=12;y++)
                            if (col.ids[at+y*256]!=0) throw new InvalidOperationException("Занят проём постройки "+p);
                    bool roof=h.condition<HousePlan.Condition.Abandoned;
                    int top=bath ? 26+Math.Min(x,rect.width-1-x)/2 : 24+(rect.height-1-z)/8;
                    if (!door && col.ids[at+10*256]!=wood ||
                        roof && (col.ids[at+top*256]!=rock || col.ids[at+(top-1)*256]!=wood) ||
                        !Overview(p.x,p.z).Equals(MapColors.Ruin))
                        throw new InvalidOperationException($"Нарушен контур {(bath ? "бани" : "сарая")} {p}, семя {seed}");
                });
            }
            Building(plot.shed,false);
            sheds++;
            if (h.household==HousePlan.Household.Couple)
            {
                Building(plot.bath,true);
                baths++;
            }
            var well=origin+plot.well.x*along+plot.well.y*inward;
            Perimeter(well-8*along-8*inward,17,17,(p,x,z)=>
            {
                int at=At(p);
                if (col.ids[at+256]!=rock) throw new InvalidOperationException("Смещён край колодца "+p);
            });
            if (h.condition<=HousePlan.Condition.Empty)
            {
                if (col.ids[At(well)+21*256]!=wood || col.ids[At(well)+12*256]!=wood ||
                    col.ids[At(well)-15*256]!=water) throw new InvalidOperationException("Ворот или навес колодца");
                for (int j=-3;j<=3;j++)
                {
                    var q=well+along*j-11*inward;
                    int at=At(q);
                    if (Math.Abs(j)<=2 && col.ids[at]!=wood ||
                        col.ids[at+256]!=0 && col.ids[at+256]!=grass)
                        throw new InvalidOperationException("Нет подхода к колодцу "+q);
                }
            }
            var pile=plot.pile;
            Perimeter(origin+pile.xMin*along+pile.yMin*inward,20,47,(p,x,z)=>
            {
                int at=At(p);
                if (col.ids[at+256]!=wood) throw new InvalidOperationException("Смещён край поленницы "+p);
            });
        }
        report.AppendLine($"PASS Прямые стены домов, сараев ({sheds}), бань ({baths}), колодцы и поленницы, семя {seed}");
    }

    internal void CheckFences(ColumnGenerator generator,StringBuilder report)
    {
        var col=new WorldColumn(16);
        col.Reset(-1,-1);
        int At(Vector3Int p) => CellAt(generator,col,p);

        if (wickets.Count!=plots.Length) throw new InvalidOperationException("Не на каждом участке есть калитка");
        int shrubs=0,trees=0,mesh=0,pickets=0,angled=0;
        foreach (var plot in plots)
        {
            var lane=plot.lane;
            Vector3Int StreetEdge(int s) => lane.Point(s,lane.axis[s]+plot.side*lane.front);
            var left=StreetEdge(plot.start+Plot.LeftPost);
            var right=StreetEdge(plot.start+Plot.RightPost);
            var gate=wickets.Find(g=>g.anchor==left+Vector3Int.up);
            if (gate.strike!=right+Vector3Int.up || Vector3.Dot(gate.across,((Vector3)(right-left)).normalized)<.99999f)
                throw new InvalidOperationException("Калитка не совпадает с линией забора "+left);
            if (left.x!=right.x && left.z!=right.z) angled++;
            // На крутом повороте края полотна могут попасть в соседние ряды клеток.
            int width=Mathf.RoundToInt(gate.width);
            for (int i=0;i<width;i++)
            {
                var cell=Vector3Int.FloorToInt(gate.center+gate.across*(i+.5f-width*.5f));
                cell.y=gate.anchor.y;
                int at=At(cell);
                for (int y=0;y<HouseFurniture.WicketHeight;y++)
                    if (col.ids[at+256*y]!=0) throw new InvalidOperationException("Занято место створки "+cell);
            }
            foreach (var post in new[]{left,right})
            {
                int index=At(post);
                for (int y=1;y<=HouseFurniture.WicketHeight;y++)
                    if (col.ids[index+256*y]!=(plot.wire ? steel : wood)) throw new InvalidOperationException("Нет опоры калитки "+post);
            }
            var fence=new HashSet<int>();
            if (gate.finish!=plot.fencePaint) throw new InvalidOperationException("Цвет калитки "+left);
            foreach (var point in new[]{plot.Front(plot.start+4),plot.Front(plot.start)+
                plot.side*28*(lane.vertical ? Vector3Int.right : Vector3Int.forward),
                plot.Front(plot.start+4)+plot.side*plot.Back(plot.start+4)*(lane.vertical ? Vector3Int.right : Vector3Int.forward)})
            {
                if (plot.wire)
                {
                    if (plot.netPosts.Count==0 || col.ids[At(point)+3*256]==wood)
                        throw new InvalidOperationException("Штакетник на участке с сеткой "+point);
                }
                else if (plot.netPosts.Count!=0 || col.ids[At(point)+3*256]!=wood ||
                    FinishAt(point.x,Ground+3,point.z,wood)!=-(int)plot.fencePaint)
                    throw new InvalidOperationException("Несогласованная ограда "+point);
            }
            if (plot.wire)
                foreach (var frame in nets)
                {
                    var a=frame.a; var b=frame.b;
                    if (!plot.netPosts.Contains(a) || !plot.netPosts.Contains(b)) continue;
                    int first=lane.S(a.x,a.z),last=lane.S(b.x,b.z);
                    if (a!=plot.Front(first)) continue;
                    for (int s=first;s<=last;s++) fence.Add(s);
                }
            for (int s=plot.start;s<plot.end;s++)
            {
                var p=StreetEdge(s);
                int at=At(p),u=s-plot.start;
                bool closed=col.ids[at+3*256]==wood || col.ids[at+3*256]==steel || fence.Contains(s);
                bool entry=Math.Abs(s-plot.Entrance)<=HouseFurniture.WicketWidth/2;
                if (closed==entry) throw new InvalidOperationException($"Лишний или закрытый вход {p}, смещение {u}, сетка {plot.wire}, столб {plot.netPosts.Contains(p)}");
                if (entry)
                {
                    for (int d=lane.half[s]+1;d<lane.front;d++)
                    {
                        var q=lane.Point(s,lane.axis[s]+plot.side*d);
                        q.y=ApproachHeight(q.x,q.z);
                        int top=At(q);
                        bool sill=plot.AtSill(q.x,q.z) && col.ids[top]==wood;
                        if (!sill && !RoadGround(col.ids[top]) || col.ids[top+256]!=0 && col.ids[top+256]!=grass)
                            throw new InvalidOperationException("Покрытие или препятствие на въезде "+q);
                    }
                    if (lane.tracks!=null)
                    {
                        var edge=lane.Point(s,lane.axis[s]+plot.side*lane.half[s]);
                        int shoulder=At(edge);
                        if (!RoadGround(col.ids[shoulder]) || col.ids[shoulder+256]!=0 && col.ids[shoulder+256]!=grass)
                            throw new InvalidOperationException("Въезд не соединён с дорогой "+edge);
                    }
                    at=At(p);
                    for (int y=1;y<=12;y++)
                    {
                        byte id=col.ids[at+y*256];
                        if (id!=0 && id!=grass) throw new InvalidOperationException("Занят вход во двор "+p);
                    }
                }
                else if (plot.wire)
                {
                    if (col.ids[at+4*256]==ChainLink.Id) throw new InvalidOperationException("Сплошная рабица "+p);
                    if (plot.netPosts.Contains(p))
                    {
                        if (col.ids[at+ChainLink.PostHeight*256]!=steel) throw new InvalidOperationException("Нет столба "+p);
                        mesh++;
                    }
                }
                else if (col.ids[at+3*256]==wood && col.ids[at+9*256]==wood && col.ids[at+4*256]==0)
                    pickets++;
            }
            foreach (var (root,height) in plot.border)
            {
                int at=At(root);
                if (col.ids[at+256]!=wood) throw new InvalidOperationException("Нет основания у ограды "+root);
                if (height>12) trees++;
                else
                {
                    if (col.ids[at+height*256]!=leaves) throw new InvalidOperationException("Куст без листьев "+root);
                    shrubs++;
                }
            }
        }
        if (angled==0) throw new InvalidOperationException("Нет калиток под углом");
        if (nets.Count==0) throw new InvalidOperationException("Нет полотен ограды");
        int checkedRails=0;
        foreach (var frame in nets)
        {
            var a=frame.a; var b=frame.b;
            var site=Array.Find(plots,p=>p.netPosts.Contains(a) && p.netPosts.Contains(b));
            if (frame.Width<2 || site==null) throw new InvalidOperationException("Крепления сетки");
            if (checkedRails++%100!=0) continue;
            for (int step=1;step<frame.steps;step++)
            {
                var p=frame.Cell(step,frame.bottom);
                int at=At(p);
                for (int dy=0;dy<=frame.Top-frame.bottom;dy++)
                    if ((dy==0 || p.y+dy==frame.Top || step==1 || step==frame.steps-1) && col.ids[at+dy*256]!=steel)
                        throw new InvalidOperationException("Разрыв рамки "+p);
            }
        }
        if (mesh==0 || pickets==0 || shrubs==0 || trees==0)
            throw new InvalidOperationException("Нет одного из видов ограды или посадки");
        report.AppendLine($"PASS Рабица, штакетник и косяки калиток во всех дворах, под углом {angled}. Вдоль оград кустов {shrubs}, деревьев {trees}");
    }
}
