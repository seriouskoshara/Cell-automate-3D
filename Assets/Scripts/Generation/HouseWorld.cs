using System;
using System.Collections.Generic;
using UnityEngine;

// Владелец временных моделей и установленных петель на главном потоке.
internal sealed class HouseWorld : IDisposable
{
    readonly HouseCatalog catalog;
    readonly HousePlan[] houses;
    readonly BlockModel wicket;
    readonly HashSet<Vector3Int> placed = new();
    readonly HashSet<Vector3Int> placedFurniture = new();
    readonly HashSet<Vector3Int> placedCurtains = new();
    readonly HashSet<int> placedCables = new();
    readonly HashSet<int> placedNets = new();
    internal readonly VillagePlan village;
    internal HousePlan Home => village?.home ?? houses[0];
    internal readonly Vector3Int spawn;

    internal static string StandError(int x,int y,int z,EstateSettings settings=null)
    {
        bool upper=settings?.enabled==true&&settings.era>=2&&
            settings.architecture is EstateType.Tower or EstateType.Unfinished;
        int height=upper?EstatePlan.DoubleStandHeight:4+HousePlan.Height;
        return x<128||z<128||y<height?$"Для стенда дома нужен размер сетки от 128 × {height} × 128.":null;
    }

    internal HouseWorld(WorldController owner, VoxelWorld w, int seed, SettlementMode mode)
    {
        catalog=new HouseCatalog(owner.library,owner.houseModels);
        try
        {
            if (mode==SettlementMode.House)
            {
                string error = StandError(w.sx,w.sy,w.sz,owner.estates);
                if (error != null) throw new ArgumentException(error);
                // В коротком окне оставляем перед дверью место для старта и взмаха створки.
                bool alongZ=(owner.houseTurns&1)==0;
                int space=((alongZ ? w.sz : w.sx)-1)/2;
                int shift=Math.Max(0,HouseLayout.Extents(seed).y+HousePlan.EntryDistance+3-space);
                var center=new Vector3Int(w.sx/2,4,w.sz/2)+HousePlan.Rotate(Vector3Int.forward*shift,owner.houseTurns);
                HousePlan house;
                if(owner.estates?.enabled==true){
                    var plan=new EstatePlan(seed,0,owner.estates,HousePlan.Condition.InUse,HousePlan.Household.Single,
                        hero:true,allowTower:w.sy>=EstatePlan.DoubleStandHeight);
                    if(w.sy<plan.height+4)throw new ArgumentException($"Для дома нужно {plan.height+4} клеток по высоте");
                    int distance=plan.depth/2+HousePlan.EntryDistance+4;
                    int extra=Math.Max(0,distance-space);
                    center=new Vector3Int(w.sx/2,4,w.sz/2)+HousePlan.Rotate(Vector3Int.forward*extra,owner.houseTurns);
                    house=new HousePlan(catalog,plan,center,owner.houseTurns);
                }else house=new HousePlan(catalog,seed,center,owner.houseTurns);
                houses=new[]{house};
                spawn=house.entry;
            }
            else
            {
                village=new VillagePlan(catalog,owner.library,seed,mode==SettlementMode.Impact,owner.occupiedPercent,owner.playerDiameterCells,owner.powerLines,owner.villageCatalog,owner.estates);
                houses=village.houses;
                wicket=catalog.CreateWicket(owner.library);
                spawn=village.spawn;
#if UNITY_EDITOR
                if(StreetReview.Enabled) spawn=StreetReview.StartPoint(village);
#endif
            }
            w.panes=new WindowPanes(w,village?.panes ?? Home.panes);
        }
        catch { catalog.Dispose(); throw; }
    }

    internal void Stand(VoxelWorld w,CellOperations ops)
    {
        w.Clear();
        var house=houses[0];
        for (int z=0;z<w.sz;z++)
        for (int x=0;x<w.sx;x++)
        {
            bool inside=house.Contains(x,z);
            for (int y=0;y<house.center.y;y++)
                ops.Create(w.Idx(x,y,z),y==0 ? catalog.stone : catalog.dirt);
            if (!inside)
            {
                bool porch=house.Porch(x,z,out int roof);
                ops.Create(w.Idx(x,house.center.y,z),porch ? catalog.wood : catalog.dirt);
                if (house.WindowLedge(x,z,out int crown))
                {
                    ops.Create(w.Idx(x,house.center.y+8,z),catalog.wood);
                    for (int y=22;y<=crown;y++) ops.Create(w.Idx(x,house.center.y+y,z),catalog.wood);
                }
                if (roof>0)
                {
                    ops.Create(w.Idx(x,house.center.y+roof-1,z),catalog.wood);
                    ops.Create(w.Idx(x,house.center.y+roof,z),catalog.stone);
                }
                continue;
            }
            var p=house.Local(new Vector3Int(x,house.center.y,z));
            for (int y=0;y<house.Layers;y++)
            {
                byte m=house.At(p.x,y,p.z);
                if (m!=0) ops.Create(w.Idx(x,y+house.center.y,z),m);
            }
        }
    }

    internal void InstallFixtures(WorldController owner, VoxelWorld w, BodyManager manager)
    {
        w.panes.Refresh();
        if (!manager) return;
        void Install(BlockModel door,Vector3Int p,Vector3Int across)
        {
            if (!door || placed.Contains(p)) return;
            if (!w.ContainsXZ(p.x-18,p.z-18) || !w.ContainsXZ(p.x+18,p.z+18)) return;
            if (manager.InstallHouseDoor(owner,door,p,across)) placed.Add(p);
        }
        foreach (var h in houses)
        {
            Install(h.door,h.anchor,h.across);
            foreach(var d in h.otherDoors)Install(d.door,d.anchor,d.across);
            foreach (var (anchor,inward,room) in h.curtains)
            {
                if (!w.ContainsXZ(anchor.x-6,anchor.z-6) || !w.ContainsXZ(anchor.x+6,anchor.z+6) ||
                    placedCurtains.Contains(anchor)) continue;
                var span=new Vector3Int(inward.z,0,-inward.x)*5;
                if (village!=null && village.CrossesWall(anchor-span,anchor+span)) continue;
                if (manager.InstallCurtain(owner,anchor,inward,room,h.seed,()=>placedCurtains.Remove(anchor)))
                    placedCurtains.Add(anchor);
            }
        }
        manager.InstallFurniture(owner,houses,placedFurniture);
        if (village==null) return;
        foreach(var service in village.utilityDoors)Install(service.door,service.anchor,service.across);
        InstallYardGates(village.wickets);
        InstallYardGates(village.stockGates);
        void InstallYardGates(List<VillagePlan.Wicket> gates)
        {
        foreach (var gate in gates)
        {
            var a=gate.anchor;
            if (placed.Contains(a) || !w.ContainsXZ(a.x-19,a.z-19) || !w.ContainsXZ(a.x+19,a.z+19) ||
                !w.ContainsXZ(gate.strike.x,gate.strike.z)) continue;
            if (manager.InstallWicket(owner,wicket,gate,catalog.wood)) placed.Add(a);
        }
        }
        for (int i=0;i<village.nets.Count;i++)
        {
            var frame=village.nets[i];
            var a=frame.a; var b=frame.b;
            if (!w.ContainsXZ(a.x,a.z) || !w.ContainsXZ(b.x,b.z) || placedNets.Contains(i)) continue;
            int index=i;
            if (manager.InstallNet(owner,frame,()=>placedNets.Remove(index))) placedNets.Add(i);
        }
        // У длинного пролёта обе опоры могут лежать вне окна.
        for (int i=0;i<village.cables.Count;i++)
        {
            if (placedCables.Contains(i)) continue;
            var (a,b,sag)=village.cables[i];
            if (Math.Max(a.x,b.x)<w.MinX || Math.Min(a.x,b.x)>=w.MaxX ||
                Math.Max(a.z,b.z)<w.MinZ || Math.Min(a.z,b.z)>=w.MaxZ) continue;
            if (manager.InstallCable(owner,a,b,sag,village.WireId)) placedCables.Add(i);
        }
    }

    internal int FinishAt(int x,int y,int z,byte id)
    {
        if (village!=null) return village.FinishAt(x,y,z,id);
        var h=houses[0];
        if (!h.Contains(x,z)) return h.DetailFinish(x,y-h.center.y,z,id,catalog.wood,catalog.stone);
        var p=h.Local(new Vector3Int(x,y,z));
        return h.Coating(p.x,p.y,p.z,id);
    }

    public void Dispose() => catalog.Dispose();
}
