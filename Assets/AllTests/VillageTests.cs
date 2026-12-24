using System;
using System.IO;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

internal static class VillageTests
{
    static void RoadsAndRiver(MaterialLibrary library,ColumnGenerator generator,VillagePlan plan,
        VillagePlan after,VillagePlan other)
    {
        const int ground=VillagePlan.Ground;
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
            int at=At(x,ground,z);
            if (col.ids[at]!=asphalt || col.ids[at+256]!=0)
                throw new InvalidOperationException("Разрыв трассы на Z="+z);
            if (Math.Abs(z-plan.RiverCenter(x))<=1)
            {
                bridges++;
                if (col.ids[at-256]==0 || col.ids[at-512]!=0 || col.ids[at-6*256]!=water)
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
            int at=At(p.x,ground,p.z);
            if (col.ids[at]==asphalt) paved++;
            if (col.ids[at]==0 || col.ids[at+2*256]!=0)
                throw new InvalidOperationException("Нет проезда у дома "+house.center);
        }
        if (fronts.Count!=4 || paved==0 || paved>=plan.houses.Length)
            throw new InvalidOperationException("Нет дворов на трассе или боковых улицах");
        int wood=library.materials.FindIndex(m=>m.name=="Wood");
        var pier=plan.PierEnd;
        for (int dz=0;dz<19;dz++)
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

    internal static void Run(StringBuilder report,MaterialLibrary library,int seed=777)
    {
        void Check(bool ok,string message)
        {
            if (!ok) throw new InvalidOperationException(message);
        }
        using var catalog=new HouseCatalog(library,null);
        var before=new VillagePlan(catalog,library,seed,false,55);
        var after=new VillagePlan(catalog,library,seed,true,55);
        var home=before.home;
        Check(before.houses.Length==60,"Число участков");
        Check(Array.FindAll(before.houses,h=>h.condition==HousePlan.Condition.InUse).Length==33,"Доля обжитых дворов");
        Check(home.condition==HousePlan.Condition.InUse && home.bed==after.impact,"Центр падения");
        var options=new GenSettings();
        var original=new ColumnGenerator(seed,256,options,library,before);
        var fallen=new ColumnGenerator(seed,256,options,library,after);
        RoadsAndRiver(library,original,before,after,new VillagePlan(catalog,library,seed+1,false,55));
        report.AppendLine("PASS Трасса, связность сети, четыре ориентации дворов, русло, мост и лес");
        var a=new WorldColumn(16);
        var b=new WorldColumn(16);
        var scratch=new WorldColumn(16);
        foreach (var house in before.houses)
        {
            if (!house.HasRoof) continue;
            // До удара проверяем пол и габарит через канаву, калитку и порог.
            int lastX=-1,lastZ=-1;
            for (int z=house.Local(before.StreetPoint(house)).z;z<=-HousePlan.Z;z++)
            for (int i=-3;i<=3;i++)
            {
                var p=house.World(house.Local(house.entry).x+i,0,z);
                int cx=p.x>>4,cz=p.z>>4;
                if (lastX!=cx || lastZ!=cz)
                {
                    scratch.Reset(cx,cz); original.Fill(scratch);
                    lastX=cx; lastZ=cz;
                }
                int at=(p.y<<8)+((p.z&15)<<4)+(p.x&15);
                Check(scratch.ids[at]!=0,"Разрыв пути к дому "+house.center);
                for (int y=1;y<=12;y++)
                {
                    byte id=scratch.ids[at+(y<<8)];
                    if (id!=0 && (library.materials[id].kind!=MatKind.Plant || !library.materials[id].passThrough))
                        throw new InvalidOperationException("Перекрыта калитка или дверь "+p);
                }
            }
        }
        int cellars=0;
        foreach (var house in before.houses)
        {
            if (!house.HasRoof || (house.seed&2)==0) continue;
            cellars++;
            for (int step=0;step<40;step++)
            {
                var p=house.World(0,-Math.Min(16,1+step/2),HousePlan.Z+32-step);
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
        int middle=VillagePlan.Middle>>4;
        for (int z=middle-2;z<middle+2;z++)
        for (int x=middle-2;x<middle+2;x++)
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
        foreach (int radius in new[]{350,940,1800})
        {
            int x=after.impact.x+radius,z=after.impact.z;
            Check(Read(x,33,z)==0 && Read(x,49,z)!=0,"Сквозной проход кольца");
            // Улица теперь может выходить на кольцо как севернее, так и южнее кровати.
            foreach (int side in new[]{-1,1})
            {
                int sampleZ=z+side*20;
                bool gate=Math.Abs(sampleZ-after.RouteZ(x+7))<=4;
                Check(Read(x,33,sampleZ)==0 && (Read(x+7,33,sampleZ)==0)==gate,"Коридор кольца");
            }
            Check(Read(x,0,z)!=0,"Основание кольца");
        }
        foreach (var gate in after.gates)
        {
            Check(Read(gate.x,gate.y,gate.z)!=0,"Нет косяка в стене");
            for (int i=1;i<=9;i++)
            for (int y=0;y<14;y++)
                Check(Read(gate.x,gate.y+y,gate.z+i)==0,"Стена перекрыла проём");
        }
        string dir=Path.Combine(Application.temporaryCachePath,"VillageTest-"+Guid.NewGuid().ToString("N"));
        try
        {
            var archive=new ColumnArchive(dir,fallen,seed,16);
            foreach (var p in new[]{home.World(0,6,-25),home.bed-Vector3Int.up})
            {
                a.Reset(p.x>>4,p.z>>4);
                archive.Load(a);
                int i=(p.y<<8)+((p.z&15)<<4)+(p.x&15);
                Check(a.ids[i]!=0,"Нет исходной стены или кровати");
                a.ids[i]=0;
                archive.Save(a);
                b.Reset(a.x,a.z);
                new ColumnArchive(dir,fallen,seed,16).Load(b);
                Check(a.ids.AsSpan().SequenceEqual(b.ids),"Восстановился разрушенный предмет или стена");
            }
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir,true); }
        report.AppendLine("PASS Деревня, 60 дворов, пути, кольца, швы дома и возврат разрушений");
    }
}
