using UnityEngine;

public partial class BodyManager
{
    internal bool InstallCable(WorldController owner,Vector3Int a,Vector3Int b,float sag,int wireId)
    {
        if (!TryInit() || wc!=owner) return false;
        if (!PowerLineSettings.Matches(wc.library,wireId,MatKind.Cloth)) return false;
        var wire=wc.library.materials[wireId];
        RefreshCollidable();
        float vs=wc.voxelSize;
        // Зажимы на обращённых друг к другу краях изоляторов.
        // Свободный конец может повиснуть вертикально у грани опоры.
        Vector3 delta=b-a;
        delta.y=0;
        Vector3 edge=delta*(.5f/Mathf.Max(Mathf.Abs(delta.x),Mathf.Abs(delta.z)));
        Vector3 top=new Vector3(.5f,1+.5f/BlockModel.ClothDefinition.MaterialDivisions(wire),.5f);
        Vector3 start=(a+top+edge)*vs;
        var sim=ClothSimulation.Cable(start,(b+top-edge)*vs,sag*vs,vs,wire);
        AddClothSheet(sim,new[]{a,b},start,clothIterations,1,GetClothMaterial());
        return true;
    }

    static void WakeCloth(ClothSheet sheet)
    {
        if (sheet.sleeping && sheet.curtain.HasValue) PerfStats.curtainWakes++;
        sheet.unloadIntact=null;
        if (sheet.Fixture) sheet.windowVersion=-1;
        sheet.supports.Clear();
        sheet.sleeping=false;
        sheet.quietTime=0;
    }

    // Вне окна сохраняем форму нити и все обрывы. Неподвижный край
    // видимого отрезка передаёт натяжение, пока не вернётся соседняя колонка.
    bool CableInWindow(ClothSheet sheet,bool moving=false)
    {
        var sim=sheet.simulation;
        if (moving || sheet.windowVersion!=w.WindowVersion)
        {
            int version=sim.MaterialVersion;
            sheet.windowVersion=w.WindowVersion;
            for (int i=0;i<sim.Count;i++)
            {
                var cell=sim.IsPinned(i) ? sheet.anchors[i==0 ? 0 : 1] :
                    Vector3Int.FloorToInt(sim.Position(i)/wc.voxelSize);
                sim.Freeze(i,!w.ContainsXZ(cell.x,cell.z));
            }
            if (!moving && version!=sim.MaterialVersion && sim.Hidden+sim.Holes<sim.Count)
            {
                if (sim.Holes!=0 || sim.BrokenLinks!=0 || !sim.IsPinned(0) || !sim.IsPinned(sim.Count-1))
                    WakeCloth(sheet);
                UpdateClothSurface(sheet);
            }
        }
        return sim.Hidden+sim.Holes<sim.Count;
    }

    static bool TouchesBody(ClothSheet sheet, Body body)
    {
        var box=new Bounds(Vector3.zero,new Vector3(body.nx,body.ny,body.nz)*body.vs);
        return NetTouches(sheet.simulation,box,body);
    }

    void RememberSupports(ClothSheet sheet)
    {
        sheet.supports.Clear();
        var bounds=sheet.bounds;
        bounds.center+=sheet.origin;
        for (int k=0;k<clothBodyCount;k++)
        {
            ref var item=ref clothBodies[k];
            if (bounds.Intersects(item.bounds) && TouchesBody(sheet,item.body))
                sheet.supports.Add((item.body,item.position,item.rotation,item.body.shapeRevision));
        }
    }

    // Сравниваем с моментом засыпания. Медленное смещение тоже накопится.
    // Исчезновение опоры проверяем до отсева по габаритам и флагу сна PhysX.
    static bool SupportMoved(ClothSheet sheet)
    {
        foreach (var contact in sheet.supports)
        {
            var b=contact.body;
            if (!b.go || !b.go.activeInHierarchy || b.shapeRevision!=contact.shape) return true;
            float tolerance=b.vs*.01f;
            if ((b.rb.position-contact.position).sqrMagnitude > tolerance*tolerance) return true;
            var delta=b.rb.rotation*Quaternion.Inverse(contact.rotation);
            float sin2=delta.x*delta.x+delta.y*delta.y+delta.z*delta.z;
            if (4*b.radius*b.radius*sin2 > tolerance*tolerance) return true;
        }
        return false;
    }

    bool ClothContact(ClothSheet sheet)
    {
        if (SupportMoved(sheet)) return true;
        var bounds=sheet.bounds;
        // Неподвижные занавески должны проснуться и от воды или огня
        // без удара. Проверяем клетки вокруг полотна, не каждый узел ткани.
        if (sheet.curtain.HasValue && (++sheet.contactCheck&3)==0)
        {
            var a=Vector3Int.FloorToInt((bounds.min+sheet.origin)/wc.voxelSize)-Vector3Int.one;
            var b=Vector3Int.FloorToInt((bounds.max+sheet.origin)/wc.voxelSize)+Vector3Int.one;
            for (int z=a.z;z<=b.z;z++)
            for (int x=a.x;x<=b.x;x++)
            for (int y=a.y;y<=b.y;y++)
            {
                if (!w.In(x,y,z)) continue;
                int i=w.Idx(x,y,z);
                if (!w.chunkLoaded[w.ChunkOf(i)]) continue;
                var kind=reg.kind[w.g[i]];
                if (kind==MatKind.Effect || kind==MatKind.Liquid) return true;
            }
        }
        var player=wc.Player;
        bounds.center+=sheet.origin;
        if (player!=null && bounds.Intersects(player.Bounds) &&
            (!sheet.Fixture || NetTouches(sheet.simulation,player.Bounds))) return true;
        for (int k=0;k<clothBodyCount;k++)
        {
            ref var item=ref clothBodies[k];
            if (item.sleeping || !bounds.Intersects(item.bounds)) continue;
            // У длинной створки сфера захватывает соседние шторы и секции.
            // Проверяем габариты в мировых осях, затем сами сегменты.
            if (!sheet.Fixture) return true;
            bool known=false;
            foreach (var contact in sheet.supports)
                if (contact.body==item.body) { known=true; break; }
            if (!known && TouchesBody(sheet,item.body)) return true;
        }
        return false;
    }
}
