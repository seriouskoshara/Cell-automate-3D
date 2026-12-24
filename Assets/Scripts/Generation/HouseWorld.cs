using System;
using System.Collections.Generic;
using UnityEngine;

// Владелец временных моделей и установленных петель на главном потоке.
internal sealed class HouseWorld : IDisposable
{
    readonly HouseCatalog catalog;
    readonly HousePlan[] houses;
    readonly HashSet<Vector3Int> placed = new();
    internal readonly VillagePlan village;
    internal HousePlan Home => village?.home ?? houses[0];
    internal readonly Vector3Int spawn;

    internal HouseWorld(WorldController owner, VoxelWorld w, int seed, SettlementMode mode)
    {
        catalog=new HouseCatalog(owner.library,owner.houseModels);
        try
        {
            if (mode==SettlementMode.House)
            {
                if (w.sx<80 || w.sz<80 || w.sy<4+HousePlan.Height)
                    throw new ArgumentException("Для стенда дома нужен размер сетки от 80 × 38 × 80");
                var house=new HousePlan(catalog,seed,new Vector3Int(w.sx/2,4,w.sz/2),owner.houseTurns);
                houses=new[]{house};
                spawn=house.entry;
            }
            else
            {
                village=new VillagePlan(catalog,owner.library,seed,mode==SettlementMode.Impact,owner.occupiedPercent);
                houses=village.houses;
                spawn=village.spawn;
            }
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
            if (!inside) { ops.Create(w.Idx(x,house.center.y,z),catalog.dirt); continue; }
            var p=house.Local(new Vector3Int(x,house.center.y,z));
            for (int y=0;y<HousePlan.Height;y++)
            {
                byte m=house.At(p.x,y,p.z);
                if (m!=0) ops.Create(w.Idx(x,y+house.center.y,z),m);
            }
        }
    }

    internal void InstallDoors(WorldController owner, VoxelWorld w, BodyManager manager)
    {
        if (!manager) return;
        void Install(BlockModel door,Vector3Int p,Vector3Int across)
        {
            if (!door || placed.Contains(p)) return;
            if (!w.ContainsXZ(p.x-12,p.z-12) || !w.ContainsXZ(p.x+12,p.z+12)) return;
            if (manager.InstallHouseDoor(owner,door,p,across)) placed.Add(p);
        }
        foreach (var h in houses) Install(h.door,h.anchor,h.across);
        if (village!=null)
            foreach (var gate in village.gates) Install(Home.door,gate,Vector3Int.forward);
    }

    internal HousePlan Interior(Vector3Int p)
    {
        foreach (var h in houses)
            if (h.HasRoof && h.Contains(p.x,p.z) && p.y<h.center.y+HousePlan.Ceiling) return h;
        return null;
    }

    public void Dispose() => catalog.Dispose();
}
