using System;
using System.Threading;
using UnityEngine;

// Цвета плана и снимка поверхности. +Z направлен к верхнему краю карты.
internal static class MapColors
{
    internal static readonly Color32 Water=new(69,145,164,255), Forest=new(47,91,75,255),
        Lowland=new(61,106,82,255), Highland=new(221,199,147,255),
        Meadow=new(142,162,112,255), Field=new(196,172,105,255), Road=new(226,209,165,255),
        Asphalt=new(79,83,91,255), Yard=new(165,156,111,255), Wall=new(48,47,56,255), Roof=new(181,90,57,255),
        Empty=new(197,152,112,255), Abandoned=new(112,105,126,255), Ruin=new(110,97,81,255), Timber=new(118,81,57,255),
        Rock=new(140,138,129,255), Soil=new(165,138,99,255), Sand=new(214,191,136,255),
        Trail=new(150,148,88,255);

    internal static Color32 Tint(Color32 c,int d) => new((byte)Math.Clamp(c.r+d,0,255),
        (byte)Math.Clamp(c.g+d,0,255),(byte)Math.Clamp(c.b+d,0,255),255);

    internal static Color32 House(HousePlan.Condition state) => state switch
    {
        HousePlan.Condition.InUse=>Roof,
        HousePlan.Condition.Empty=>Empty,
        HousePlan.Condition.Abandoned=>Abandoned,
        _=>Ruin
    };
}

internal sealed partial class VillagePlan
{
    // Дальняя карта берёт признаки того же плана, не создавая 262144 колонок.
    internal Color32 Overview(int x,int z)
    {
        if (after)
        {
            int dx=x-impact.x,dz=z-impact.z;
            float radius=Mathf.Sqrt(dx*dx+dz*dz);
            if (Shell(radius)) return MapColors.Wall;
        }
        var site=new Site(this,x,z);
        if (site.asphalt) return MapColors.Asphalt;
        if (OnBridge(x,z)) return MapColors.Rock;
        if (Pier(x,z)) return MapColors.Timber;
        if (FarmDrive(x-FarmX,z-FarmZ)) return MapColors.Rock;
        if (site.DirtRoad) return site.unpaved.tracks==null ? MapColors.Trail : MapColors.Road;
        if (site.place is Common place)
        {
            var sample=YardColumn.Overview();
            CommonColumn(place,x,z,ref sample);
            if (sample.finish!=Finish.Raw) return VillagePalette.Color(sample.finish);
            return place.abandoned ? MapColors.Tint(MapColors.Meadow,-15) : MapColors.Meadow;
        }
        int front=site.plot?.lane.front ?? 0;
        if (site.plot!=null && site.plot.AtSill(x,z)) return MapColors.Timber;
        if (site.plot!=null && site.street<front &&
            site.plot.SurfaceAt(site.plot.lane.S(x,z)-site.plot.start,site.street-front)!=Footing.Grass)
            return MapColors.Trail;
        if (site.plot!=null && site.street>=front)
        {
            var h=site.plot.house;
            if (h.condition!=HousePlan.Condition.Vacant && h.Contains(x,z))
                return MapColors.House(h.condition);
            int s=site.plot.lane.S(x,z),u=s-site.plot.start;
            int v=site.street-site.plot.lane.front;
            var footing=site.plot.SurfaceAt(u,v);
            if (site.plot.PathAt(u,v)==YardPath.Shore)
                return footing==Footing.Grass ? MapColors.Meadow : MapColors.Trail;
            if(site.plot.Gap(u,v))return MapColors.Trail;
            if (u<3 || v==0 && !site.plot.Opening(s) || v>=site.plot.Back(s)-2)
                return VillagePalette.Color(site.plot.fencePaint);
            var local=site.plot.Local(x,z);
            if (h.condition!=HousePlan.Condition.Vacant && (site.plot.shed.Contains(local) || site.plot.bath.Contains(local)))
                return MapColors.Ruin;
            if (h.condition!=HousePlan.Condition.Vacant)
            {
                if (Math.Abs(local.x-site.plot.well.x)<=8 && Math.Abs(local.y-site.plot.well.y)<=8 ||
                    site.plot.pile.Contains(local) || h.Porch(x,z,out _)) return MapColors.Timber;
                if (footing==Footing.Slab) return MapColors.Rock;
                if (footing==Footing.Board) return MapColors.Timber;
                if (footing!=Footing.Grass) return MapColors.Trail;
            }
            if(site.plot.ServiceNear(local.x,local.y,0))return MapColors.Timber;
            if (site.plot.StockClear(local.x,local.y)) return MapColors.Timber;
            if (site.plot.Garden(s,v))
            {
                return GardenTree(x/GardenStep,z/GardenStep) ? new Color32(77,119,76,255) : new Color32(128,151,87,255);
            }
            if (h.condition>=HousePlan.Condition.Abandoned) return MapColors.Meadow;
            if (v>=188 && u>57 && u<site.plot.end-site.plot.start-18 && h.condition==HousePlan.Condition.InUse)
                return MapColors.Tint(MapColors.Field,u%12<6 ? -25 : -10);
            return MapColors.Tint(MapColors.Yard,(h.seed%24)-12);
        }
        int yardX=x-FarmX,yardZ=z-FarmZ;
        if (StationAt(x,z)) return MapColors.Ruin;
        if (StationDrive(x,z)) return MapColors.Rock;
        if (StopAt(yardX,yardZ)) return MapColors.Rock;
        if (BarnAt(yardX,yardZ))
            return MapColors.Ruin;
        int height=Elevation(x,z,site,out int surface);
        if (surface>0) return MapColors.Tint(MapColors.Water,(height-surface+4)*4);
        int d=(height-Ground)*2+(int)(VoxelRenderer.Hash(x,seed,z)*10)-5;
        if (site.field)
        {
            int rows=Furrow(x,z,site.crop)&31;
            var crop=site.crop==1 ? MapColors.Field : site.crop==2 ? new Color32(175,164,103,255) : new Color32(161,167,94,255);
            return MapColors.Tint(crop,d+(rows<8 ? -7 : 0));
        }
        return MapColors.Tint(Forest(x,z,site) ? MapColors.Forest : MapColors.Meadow,d);
    }
}

internal sealed class WorldMapSource
{
    internal readonly int width,depth,seed;
    internal readonly float meters;
    internal readonly RectInt loaded;
    internal readonly ColumnGenerator generator;
    internal VillagePlan Village => generator?.Village;
    internal readonly Vector2? player;
    internal readonly HousePlan home;
    readonly Color32[] palette=new Color32[256];
    readonly Color32[] snapshot;

    // Снимок снимается на основном потоке после JoinSimulation. В фоновую задачу
    // не передаются ни сетка сцены, ни архив, ни локальные индексы кольца.
    internal WorldMapSource(int seed,float meters,MaterialLibrary library,ColumnGenerator generator,
        VoxelWorld w=null,ColumnStore store=null,Vector2? player=null,HousePlan home=null)
    {
        this.seed=seed;
        this.meters=meters;
        this.generator=generator;
        this.player=player;
        this.home=home ?? Village?.home;
        width=generator!=null ? VoxelWorld.MapSide : w.sx;
        depth=generator!=null ? VoxelWorld.MapSide : w.sz;
        for (int i=1;i<Math.Min(library.materials.Count,256);i++)
        {
            var m=library.materials[i];
            palette[i]=m.name switch
            {
                "Water"=>MapColors.Water, "Wood"=>MapColors.Timber, "Stone"=>MapColors.Rock,
                "Grass"=>MapColors.Meadow, "Leaves"=>MapColors.Forest, "Bedrock" or "Hull"=>MapColors.Wall,
                "Mud"=>new Color32(93,65,41,255), "Gravel"=>new Color32(168,155,134,255),
                "Asphalt"=>MapColors.Asphalt, "Sand"=>MapColors.Sand, "Dirt"=>MapColors.Soil, _=>(Color32)m.color
            };
        }
        if (w==null) return;
        loaded=new RectInt(w.MinX,w.MinZ,w.sx,w.sz);
        snapshot=new Color32[w.sx*w.sz];
        for (int cz=w.MinZ>>4;cz<(w.MaxZ+15)>>4;cz++)
        for (int cx=w.MinX>>4;cx<(w.MaxX+15)>>4;cx++)
        for (int cy=w.ncy-1;cy>=0;cy--)
        {
            int ch=w.Slot(cx,cy,cz);
            if (w.chunkLoaded[ch] && w.materials.Flags(ch)==ChunkFlags.None) continue;
            ReadOnlySpan<byte> cells=w.chunkLoaded[ch]
                ? new ReadOnlySpan<byte>(w.g,w.ChunkBase(ch),4096) : store.StoredChunk(ch);
            if (cells.IsEmpty) continue;
            for (int dz=0;dz<16 && cz*16+dz<w.MaxZ;dz++)
            for (int dx=0;dx<16 && cx*16+dx<w.MaxX;dx++)
            {
                int i=(cz*16+dz-w.MinZ)*w.sx+cx*16+dx-w.MinX;
                if (snapshot[i].a!=0) continue;
                snapshot[i]=Surface(cells,dx+dz*16,cy*16,cx*16+dx,cz*16+dz);
            }
        }
    }

    Color32 Surface(ReadOnlySpan<byte> ids,int offset,int y0,int x,int z)
    {
        for (int i=ids.Length-256+offset;i>=0;i-=256)
        {
            byte id=ids[i];
            if (id==0) continue;
            int y=(i>>8)+y0;
            int code=Village?.FinishAt(x,y,z,id) ?? 0;
            if (code<0) return VillagePalette.Color((Finish)(-code));
            return MapColors.Tint(palette[id],Math.Min(24,y-12));
        }
        return default;
    }

    Color32 Overview(int x,int z)
    {
        if (Village!=null) return Village.Overview(x,z);
        int height=generator.Height(x,z), water=generator.WaterLevel;
        if (height<water) return MapColors.Tint(MapColors.Water,Math.Max(-36,(height-water)*3));
        if (height<=water+1) return MapColors.Sand;
        return Color32.Lerp(MapColors.Lowland,MapColors.Highland,generator.Relief(height));
    }

    // Один пиксель на клетку вблизи. У открытого мира за пределами окна
    // используется исходная генерация. В фиксированном мире доступен весь снимок.
    internal Color32[] Raster(RectInt area,int step,CancellationToken cancel)
    {
        int stride=area.width/step;
        var pixels=new Color32[stride*(area.height/step)];
        if (step>1)
        {
            for (int z=0;z<area.height;z+=step)
            {
                cancel.ThrowIfCancellationRequested();
                for (int x=0;x<area.width;x+=step)
                    pixels[z/step*stride+x/step]=Overview(area.x+x+step/2,area.y+z+step/2);
            }
            return pixels;
        }
        WorldColumn column=null;
        for (int z=area.y;z<area.yMax;z+=16)
        for (int x=area.x;x<area.xMax;x+=16)
        {
            cancel.ThrowIfCancellationRequested();
            bool live=loaded.Contains(new Vector2Int(x,z));
            if (!live)
            {
                column??=new WorldColumn(VoxelWorld.MapHeight/16);
                column.Reset(x>>4,z>>4);
                generator.Fill(column);
            }
            for (int dz=0;dz<16 && z+dz<area.yMax;dz++)
            for (int dx=0;dx<16 && x+dx<area.xMax;dx++)
            {
                var c=live ? snapshot[(z+dz-loaded.y)*loaded.width+x+dx-loaded.x]
                    : Surface(column.ids,dz*16+dx,0,x+dx,z+dz);
                pixels[(z+dz-area.y)*stride+x+dx-area.x]=c;
            }
        }
        return pixels;
    }
}
