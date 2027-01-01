#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

// Полный обход вынесен из быстрого прогона F9. Запуск из редактора
// или через -batchmode -nographics -executeMethod RoadCheck.Batch -quit.
public static class RoadCheck
{
    [MenuItem("Tools/Cell Automate 3D/Проверить планировки деревень")]
    public static void Layouts()
    {
        var lib=AssetDatabase.LoadAssetAtPath<MaterialLibrary>("Assets/MaterialLibrary.asset");
        using var catalog=new HouseCatalog(lib,null);
        var counts=new HashSet<int>();
        var banks=new HashSet<int>();
        var loops=new HashSet<int>();
        for (int seed=777;seed<789;seed++)
        {
            var village=new VillagePlan(catalog,lib,seed,false,85,estates:new EstateSettings());
            var shape=village.CheckLayout();
            counts.Add(shape.roads);
            banks.Add(village.riverSide);
            loops.Add(shape.loops);
            if (seed==777)
            {
                var repeat=new VillagePlan(catalog,lib,seed,true,85,estates:new EstateSettings());
                village.CompareLayout(repeat);
                var sparse=new VillagePlan(catalog,lib,seed,false,15,estates:new EstateSettings());
                village.CompareLayout(sparse,lessPopulated:true);
            }
        }
        if (counts.Count<3 || banks.Count!=2 || loops.Count<2)
            throw new InvalidOperationException("Пропало разнообразие сети улиц или сторон реки");
        Debug.Log($"PASS 12 планировок деревни, вариантов числа дорог {counts.Count}, петель {loops.Count}");
    }

    [MenuItem("Tools/Cell Automate 3D/Проверить варианты общественных участков")]
    public static void Variants()
    {
        var lib=AssetDatabase.LoadAssetAtPath<MaterialLibrary>("Assets/MaterialLibrary.asset");
        using var catalog=new HouseCatalog(lib,null);
        var seen=new HashSet<(int,bool)>();
        // В совокупности эти семена покрывают все девять планировок в обоих состояниях.
        foreach (int seed in new[]{777,778,779,794,800,915})
        {
            var village=new VillagePlan(catalog,lib,seed,false,55,estates:new EstateSettings());
            var generator=new ColumnGenerator(seed,256,new GenSettings(),lib,village);
            village.CheckVariants(generator,seen);
        }
        if (seen.Count!=18) throw new InvalidOperationException("Проверены не все варианты общественных участков");
        Debug.Log($"PASS Общественные участки · {seen.Count} вариантов, входы, витрины и повреждения");
    }

    [MenuItem("Tools/Cell Automate 3D/Проверить дорожную сеть")]
    public static void Batch()
    {
        var lib=AssetDatabase.LoadAssetAtPath<MaterialLibrary>("Assets/MaterialLibrary.asset");
        using var catalog=new HouseCatalog(lib,null);
        foreach (int seed in new[]{777,778,782})
        foreach (int width in new[]{4,5,6})
        {
            var plan=new VillagePlan(catalog,lib,seed,false,55,width,estates:new EstateSettings());
            plan.CheckNetwork(new ColumnGenerator(seed,256,new GenSettings(),lib,plan));
        }
    }
}

internal sealed partial class VillagePlan
{
    internal (int roads,int loops) CheckLayout()
    {
        if (plots.Length!=60) throw new InvalidOperationException("Число участков "+seed);
        var reached=new HashSet<int>{0};
        int loops=0;
        foreach (var j in junctions)
        {
            var p=j.point;
            if (!reached.Contains(j.parent) || lanes[j.parent].Edge(p.x,p.z)>0 ||
                lanes[j.child].Edge(p.x,p.z)>0 || reached.Add(j.child)==j.closing)
                throw new InvalidOperationException($"Неверное примыкание {seed} {p}");
            if (j.closing) loops++;
        }
        if (reached.Count!=RoadCount) throw new InvalidOperationException("Изолированная дорога "+seed);
        for (int i=0;i<RoadCount;i++)
        {
            var road=lanes[i];
            for (int s=road.start;s<=road.end;s++)
            {
                var p=road.Point(s,road.axis[s]);
                if ((uint)p.x>=Size || (uint)p.z>=Size ||
                    Math.Abs(channel[p.x]-p.z)<=banks[p.x] && !OnBridge(p.x,p.z) || PondRadiusSquared(p.x,p.z)<1)
                    throw new InvalidOperationException($"Дорога вне суши {seed} {p}");
            }
        }
        return (RoadCount,loops);
    }

    internal void CompareLayout(VillagePlan repeat,bool lessPopulated=false)
    {
        if (lanes.Length!=repeat.lanes.Length || !channel.AsSpan().SequenceEqual(repeat.channel))
            throw new InvalidOperationException("Не повторились дороги или река");
        for (int i=0;i<lanes.Length;i++)
            if (!lanes[i].axis.AsSpan().SequenceEqual(repeat.lanes[i].axis))
                throw new InvalidOperationException("Изменилась дорога "+i);
        for (int i=0;i<houses.Length;i++)
            if (!lessPopulated && houses[i].center!=repeat.houses[i].center)
                throw new InvalidOperationException("Изменилось положение дома "+i);
        for (int i=0;i<commons.Count;i++)
        {
            var a=commons[i];
            var b=repeat.commons[i];
            bool wrongState=lessPopulated ? a.abandoned && !b.abandoned : a.abandoned!=b.abandoned;
            if (a.Center!=b.Center || a.design!=b.design || wrongState || a.wearSide!=b.wearSide)
                throw new InvalidOperationException("Изменился участок "+a.Title);
        }
    }

    internal void CheckVariants(ColumnGenerator generator,HashSet<(int,bool)> seen)
    {
        foreach (var place in commons) seen.Add(((int)place.design,place.abandoned));
        var col=new WorldColumn(16);
        col.Reset(-1,-1);
        CheckCommons((x,y,z)=>{
            if (col.x!=(x>>4) || col.z!=(z>>4))
            {
                col.Reset(x>>4,z>>4);
                generator.Fill(col);
            }
            return col.ids[(y<<8)+((z&15)<<4)+(x&15)];
        });
    }

    internal void CheckNetwork(ColumnGenerator generator)
    {
        var columns=new HashSet<Vector2Int>();
        int rows=0,steps=0,holes=0,painted=0,patches=0,green=0,bare=0,centerBush=0,sideBush=0;
        int trails=0,edges=0,bends=0,pebbles=0;
        void Require(bool ok,string detail,int x=0,int z=0)
        {
            if (!ok) throw new InvalidOperationException($"Дороги {seed}/{playerWidth} ({x}, {z}) · {detail}");
        }
        foreach (var lane in lanes)
        for (int s=lane.start;s<=lane.end;s++)
        {
            int radius=lane.half[s]+16;
            for (int t=lane.axis[s]-radius;t<lane.axis[s]+radius+16;t+=16)
            {
                var p=lane.Point(s,t);
                if ((uint)p.x<Size && (uint)p.z<Size) columns.Add(new Vector2Int(p.x>>4,p.z>>4));
            }
            rows++;
        }
        var c=new WorldColumn(16);
        foreach (var key in columns)
        {
            c.Reset(key.x,key.y);
            generator.Fill(c);
            for (int at=0;at<256;at++)
            {
                int x=16*c.x+(at&15),z=16*c.z+(at>>4);
                var site=new Site(this,x,z);
                int deck=TestDeck(x,z);
                int top=at+(deck<<8);
                if (site.asphalt)
                {
                    byte id=c.ids[top];
                    if (id==0)
                    {
                        Require(!highwaySections[z].protectedZone && c.ids[top-256]==gravel &&
                            c.ids[top-512]==sand && WalkHeight(x,z)==deck-1 &&
                            Pavement(x,z,site.track)==asphalt,"Выбоина",x,z);
                        holes++;
                    }
                    else
                    {
                        Require((id==paint || id==asphalt) && WalkHeight(x,z)==deck,"Покрытие трассы",x,z);
                        int dx=x-MainX(z);
                        if (laneCount==4 && Math.Abs(dx)<=2 && site.track>1)
                        {
                            if (dx==0) Require(id!=paint,"Слилась двойная сплошная",x,z);
                            else if (Math.Abs(dx)==1 || z>0 && Math.Abs(x-MainX(z-1))==1 ||
                                z+1<Size && Math.Abs(x-MainX(z+1))==1)
                                Require(id==paint,"Разрыв двойной сплошной",x,z);
                        }
                        if (id==paint) painted++;
                        if (FinishAt(x,deck,z,id)==-(int)Finish.Patch) patches++;
                    }
                    Require(c.ids[top+256]==0,"Помеха на асфальте",x,z);
                    continue;
                }
                if (OnBridge(x,z) || Pier(x,z)) continue;
                if (site.pavedEdge<=4)
                    Require(c.ids[top]==gravel,"Обрыв обочины",x,z);
                if (!site.DirtRoad) continue;
                int h=WalkHeight(x,z);
                int floor=at+(h<<8);
                Require(RoadGround(c.ids[floor]) || c.ids[floor]==rock,"Нет опоры",x,z);
                byte above=c.ids[floor+256];
                if (above==0 && c.ids[floor]==gravel)
                {
                    int count=LooseStones(x,h,z,gravel);
                    Require(count>=0 && count<=4 && count==LooseStones(x,h,z,gravel),"Плотность щебня",x,z);
                    pebbles+=count;
                }
                var road=site.unpaved;
                if (road.tracks==null)
                {
                    if (above==grass) edges++;
                    else trails++;
                    continue;
                }
                if (site.turn.weight>.8f && site.turn.wheel<.8f)
                {
                    Require(above!=grass && InRut(x,z),"Разрыв колеи в повороте",x,z);
                    bends++;
                }
                int s=road.S(x,z);
                if (s<road.start || s>road.end) continue;
                ref readonly var section=ref road.tracks[s-road.start];
                if (section.wear<.95f || section.obstacle!=Obstacle.None || site.turn.weight>0) continue;
                int t=road.T(x,z);
                if (t==Mathf.RoundToInt(section.center))
                {
                    if (above==grass) green++;
                    if (above==0) bare++;
                }
                if (t==Mathf.RoundToInt(section.center-section.wheel) ||
                    t==Mathf.RoundToInt(section.center+section.wheel))
                    Require(above!=grass && InRut(x,z),"Разрыв следа колеса",x,z);
            }
            if (!roadShrubs.TryGetValue(key,out var shrubs)) continue;
            foreach (var (p,height) in shrubs)
            {
                if (height>4 || p.x>>4!=c.x || p.z>>4!=c.z) continue;
                int stem=((p.y+1)<<8)+((p.z&15)<<4)+(p.x&15);
                Require(c.ids[stem]==wood && c.state[stem]==TreeGenerator.ShrubState &&
                    RoadGround(c.ids[stem-256]) && !InRut(p.x,p.z),"Поросль в колее или без корня",p.x,p.z);
                var road=new Site(this,p.x,p.z).unpaved;
                int s=road.S(p.x,p.z);
                ref readonly var section=ref road.tracks[s-road.start];
                if (Math.Abs(road.T(p.x,p.z)-section.center)<section.wheel) centerBush++;
                else sideBush++;
            }
        }
        foreach (var p in plots)
        foreach (var (a,b) in p.walks)
        {
            int n=Math.Max(Math.Abs(a.x-b.x),Math.Abs(a.y-b.y));
            for (int i=1;i<=n;i++)
            {
                var q=Vector2Int.RoundToInt(Vector2.Lerp(a,b,(float)i/n));
                int v=q.y-p.Offset(q.x+p.start);
                Require(p.PathAt(q.x,v)!=YardPath.None,"Разрыв дворовой тропы",q.x+p.start,v);
                steps++;
            }
        }
        Require(holes>0 && patches>0 && painted>0 && bends>0 && steps>0 && pebbles>0,"Не все типы покрытия проверены");
        Require(centerBush>0 && sideBush>0 && green>0 && bare>0 && trails>0 && edges>0,"Нет вариации растительности");
        Debug.Log($"ROAD PASS {seed}/{playerWidth} · полос {laneCount}, дорог {lanes.Length}, сечений {rows}, " +
            $"колонок {columns.Count}, дворов {plots.Length}, шагов {steps}, повороты {bends}, " +
            $"разметка {painted}, выемки {holes}, заплаты {patches}, тропы {trails}/{edges}, " +
            $"гребень дёрн/грунт {green}/{bare}, кусты середина/край {centerBush}/{sideBush}, камешков {pebbles}");
    }
}
#endif
