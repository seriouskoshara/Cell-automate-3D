using System.Collections.Generic;
using UnityEngine;

public partial class BodyManager
{
    // Усыпление за границей окна сохраняет Transform. Разрушение оставляет пустую ссылку.
    readonly Dictionary<Vector3Int,Transform> furnitureBodies=new();
    internal bool FindFurniture(Vector3Int origin,out Transform body)=>furnitureBodies.TryGetValue(origin,out body);
    public BlockModel doorModel;
    public BlockModel clothModel;

    internal bool InstallHouseDoor(WorldController owner, BlockModel model, Vector3Int anchor, Vector3Int across)
    {
        if (!TryInit() || wc!=owner) return false;
        RefreshCollidable();
        if (!TryPlaceDoor(model,anchor,across)) return false;
        RefreshFixtureCells();
        return true;
    }

    void RefreshFixtureCells()
    {
        CollectFootprint();
        BuildCellMap();
        BuildStamps();
    }

    // Предмет появляется один раз за мир. При сдвиге окна BodyWindow сохраняет
    // само тело (или его обломки), исходное место больше не заполняется.
    internal void InstallFurniture(WorldController owner,HousePlan[] houses,HashSet<Vector3Int> placed)
    {
        if (!TryInit() || wc!=owner) return;
        wc.JoinSimulation();
        RefreshCollidable();
        int before=bodies.Count;
        void Install(List<HousePlan.Item> list)
        {
            foreach(var item in list){
                if(item.role==BlockModel.HouseRole.Door||placed.Contains(item.origin))continue;
                if(w.Windowed&&!InsideWindow(item.bounds.center,item.windowRadius))continue;
                if(PlaceFurniture(item))placed.Add(item.origin);
                else if(wc.Population?.Run==true && wc.Population.HasFind(item.origin))
                    wc.Population.FurnitureMissing(item.origin);
            }
        }
        foreach (var house in houses)
        {
            Install(house.shedItems);
            if (house.center.x+house.halfX<w.MinX || house.center.x-house.halfX>=w.MaxX ||
                house.center.z+house.halfZ<w.MinZ || house.center.z-house.halfZ>=w.MaxZ) continue;
            Install(house.items);
        }
        if (bodies.Count!=before) RefreshFixtureCells();
    }

    bool PlaceFurniture(HousePlan.Item item)
    {
        var bounds=item.bounds;
        var size=bounds.size;
        int n=size.x*size.y*size.z;
        var vox=new byte[n];
        var paint=item.paint==null ? null : new byte[n];
        float raw=0;
        foreach (var block in item.model.blocks)
        {
            var local=Vector3Int.RoundToInt(block.min);
            var p=item.World(local);
            if (!w.In(p.x,p.y,p.z)) return false;
            int i=w.Idx(p.x,p.y,p.z);
            if (!w.chunkLoaded[w.ChunkOf(i)] || w.g[i]!=0 || cellMap.ContainsKey(i)) return false;
            var q=p-bounds.min;
            int k=(q.y*size.z+q.z)*size.x+q.x;
            vox[k]=(byte)block.materialId;
            raw+=Mathf.Max(reg.dens[block.materialId],.1f);
            if (paint!=null) paint[k]=(byte)item.paint[local.x,local.y,local.z];
        }
        float vs=wc.voxelSize,kg=item.model.furnishing.mass;
        float unscaled=raw*vs*vs*vs*massScale;
        float factor=kg>0&&unscaled>0?kg/unscaled:1f;
        var body=CreateBody(vox,new float[n],size.x,size.y,size.z,bounds.center*vs,
            Quaternion.identity,Vector3.zero,Vector3.zero,null,bounds.min,paint,factor);
        if (body==null) return false;
        body.furnitureRadius=item.windowRadius;
        furnitureBodies[item.origin]=body.go.transform;
        body.go.name=item.model.name;
        return true;
    }

    // Полотно из одного слоя досок. Храним клетки в системе самой створки,
    // чтобы у повёрнутого тела не было ступенек на коллайдере.
    internal bool InstallWicket(WorldController owner,BlockModel model,VillagePlan.Wicket gate,byte wood)
    {
        if (!TryInit() || wc!=owner) return false;
        wc.JoinSimulation();
        RefreshCollidable();
        if (!AnchorPresent(gate.anchor) || !AnchorPresent(gate.strike)) return false;
        const int height=HouseFurniture.WicketHeight;
        int width=Mathf.RoundToInt(gate.width);
        var vox=new byte[width*height];
        for (int x=0;x<width;x++)
        {
            var p=gate.BaseCell(x);
            for (int y=0;y<height;y++)
            {
                p.y=gate.anchor.y+y;
                if (!w.In(p.x,p.y,p.z)) return false;
                int i=w.Idx(p.x,p.y,p.z);
                if (!w.chunkLoaded[w.ChunkOf(i)] || w.g[i]!=0 || cellMap.ContainsKey(i)) return false;
                vox[y*width+x]=wood;
            }
        }
        float vs=wc.voxelSize;
        var rotation=Quaternion.LookRotation(Vector3.Cross(gate.across,Vector3.up),Vector3.up);
        var paint=new byte[vox.Length];
        System.Array.Fill(paint,(byte)gate.finish);
        var body=CreateBody(vox,new float[vox.Length],width,height,1,gate.center*vs,
            rotation,Vector3.zero,Vector3.zero,null,gate.anchor,paint);
        if (body==null) return false;
        var box=body.go.GetComponent<BoxCollider>();
        // При ходе дальше 90° ближний торец задевает угол столба.
        // Учитываем полудиагональ столба и проекцию выноса петли за упор.
        float inset=Mathf.Sqrt(.5f)*(1+Mathf.Sin(Mathf.Abs(gate.swing)*Mathf.Deg2Rad));
        box.center=Vector3.right*(.5f*inset*vs);
        box.size=new Vector3(gate.width-inset,height,1)*vs;
        var scale=new Vector3(gate.width/HouseFurniture.WicketWidth,1,1);
        var bounds=new Bounds(new Vector3(HouseFurniture.WicketWidth,height,1)*.5f,
            new Vector3(HouseFurniture.WicketWidth,height,1));
        var offset=-Vector3.Scale(bounds.center,scale);
        MountDoor(body,gate.anchor,Vector3Int.right,model.door,bounds,gate.center+rotation*offset,
            rotation,gate.strike,scale.x,gate.swing);
        RefreshFixtureCells();
        return true;
    }

    // Устанавливает створку так, чтобы её ось проходила через грань опоры.
    public bool TryPlaceDoor(BlockModel model, Vector3Int anchor, Vector3Int direction)
    {
        if (model == null || model.furnitureKind != BlockModel.FurnitureKind.Door || model.door == null ||
            model.blocks.Count == 0 || w == null || wc == null || isSol == null ||
            direction.y != 0 ||
            Mathf.Abs(direction.x) + Mathf.Abs(direction.z) != 1) return false;
        wc.JoinSimulation();
        if (!AnchorPresent(anchor)) return false;
        var door = model.door;
        if (!door.Valid) return false;

        foreach (var b in model.blocks) if (b.divisions < 1) return false;
        Bounds bounds = model.blocks[0].Box;
        foreach (var b in model.blocks) bounds.Encapsulate(b.Box);
        Vector3 axis = BlockModel.Axis(door.axis);
        Quaternion rotation = Quaternion.FromToRotation(axis, Vector3.up);
        Vector3 across = rotation * (bounds.center - door.pivot);
        across.y = 0f;
        if (across.sqrMagnitude < 1e-6f) return false;
        rotation = Quaternion.AngleAxis(Vector3.SignedAngle(across, direction, Vector3.up), Vector3.up) * rotation;

        float minY = float.PositiveInfinity;
        foreach (var b in model.blocks)
        {
            for (int c = 0; c < 8; c++)
            {
                Vector3 p = b.min + new Vector3(c & 1, (c >> 1) & 1, (c >> 2) & 1) * b.Size;
                minY = Mathf.Min(minY, (rotation * (p - door.pivot)).y);
            }
        }
        int bottom = AnchorPresent(anchor + Vector3Int.up) ? anchor.y : anchor.y + 1;
        Vector3 pivotCell = (Vector3)anchor + Vector3.one * .5f + (Vector3)direction * .5f;
        pivotCell.y = bottom - minY;
        Vector3 origin = pivotCell - rotation * door.pivot;

        // Коллизии и штамп используют клетки мира. Мелкие блоки занимают пересечённую клетку.
        var cells = new Dictionary<int,(Vector3Int point,byte material,byte finish)>();
        Vector3Int lo = new Vector3Int(int.MaxValue, int.MaxValue, int.MaxValue);
        Vector3Int hi = new Vector3Int(int.MinValue, int.MinValue, int.MinValue);
        byte fallback = FindMaterial(spawnMaterial);
        foreach (var b in model.blocks)
        {
            Bounds box = default;
            for (int c = 0; c < 8; c++)
            {
                Vector3 p = origin + rotation * (b.min + new Vector3(c & 1, (c >> 1) & 1, (c >> 2) & 1) * b.Size);
                if (c == 0) box = new Bounds(p, Vector3.zero); else box.Encapsulate(p);
            }
            var a = Vector3Int.FloorToInt(box.min + Vector3.one * .0001f);
            var z = Vector3Int.CeilToInt(box.max - Vector3.one * .0001f) - Vector3Int.one;
            long volume = (long)(z.x - a.x + 1) * (z.y - a.y + 1) * (z.z - a.z + 1);
            if (volume < 0 || volume > 8192 || !w.In(a.x,a.y,a.z) || !w.In(z.x,z.y,z.z)) return false;
            byte mat = b.materialId > 0 && b.materialId < reg.n && b.materialId < 256 && isSol[b.materialId]
                ? (byte)b.materialId : fallback;
            if (!isSol[mat]) return false;
            byte finish=(byte)FurnitureFinish.Source(model,b,default);
            for (int y = a.y; y <= z.y; y++)
                for (int zz = a.z; zz <= z.z; zz++)
                    for (int x = a.x; x <= z.x; x++)
                    {
                        int i = w.Idx(x,y,zz);
                        if (!w.chunkLoaded[w.ChunkOf(i)] || w.g[i] != 0 || cellMap.ContainsKey(i)) return false;
                        if (cells.ContainsKey(i)) continue;
                        if (cells.Count >= 8192) return false;
                        var p = new Vector3Int(x,y,zz);
                        cells.Add(i,(p,mat,finish));
                        lo = Vector3Int.Min(lo, p); hi = Vector3Int.Max(hi, p);
                    }
        }
        if (cells.Count == 0) return false;
        var size = hi - lo + Vector3Int.one;
        long total = (long)size.x * size.y * size.z;
        if (total > 65536) return false;
        var vox = new byte[(int)total];
        var paint=new byte[vox.Length];
        foreach (var cell in cells.Values)
        {
            var p = cell.point - lo;
            int i=(p.y * size.z + p.z) * size.x + p.x;
            vox[i]=cell.material;
            paint[i]=cell.finish;
        }
        float vs = wc.voxelSize;
        Vector3 center = ((Vector3)lo + (Vector3)size * .5f) * vs;
        var body = CreateBody(vox, new float[vox.Length], size.x, size.y, size.z,
            center, Quaternion.identity, Vector3.zero, Vector3.zero, null, lo, paint);
        if (body == null) return false;
        MountDoor(body, anchor, direction, door, bounds, origin, rotation);
        return true;
    }

    public bool TryHangClothModel(BlockModel model, Vector3Int centerCell, Vector3Int outward, MatDef overrideFabric = null)
    {
        if (model == null || model.furnitureKind != BlockModel.FurnitureKind.Cloth || model.cloth == null ||
            w == null || wc == null || isSol == null || ClothLimitReached() ||
            outward.y != 0 || Mathf.Abs(outward.x) + Mathf.Abs(outward.z) != 1) return false;
        return HangVoxels(model.cloth, model.blocks, centerCell, outward, overrideFabric, Quaternion.identity);
    }

    // Выкройка и связи одинаковы для данного проёма. Проверка препятствий,
    // крепления, натяжение и повреждения остаются отдельными у каждого окна.
    sealed class CurtainPattern
    {
        internal List<BlockModel.Block> blocks;
        internal Bounds bounds;
        internal ClothSimulation simulation;
        internal Mesh mesh;
        internal readonly Dictionary<Color,Material> colors=new();

        internal Material MaterialFor(Material source,Color color)
        {
            if(!mesh)
            {
                mesh=new Mesh {name="Штора"};
                new ClothSurface().Build(mesh,simulation,Vector3.zero);
                mesh.UploadMeshData(true);
            }
            if(!colors.TryGetValue(color,out var material))
            {
                material=new Material(source) { enableInstancing=true };
                material.SetTexture("_SurfaceCondition",Texture2D.blackTexture);
                ApplyClothMaterial(material,simulation.Material(0));
                material.SetColor("_BaseColor",color);
                colors.Add(color,material);
            }
            return material;
        }
    }

    readonly Dictionary<(Vector3Int inward,int height,int divisions,bool bedroom,float unit,MatDef cotton),
        CurtainPattern> curtainPatterns=new();

    // Оба полотнища живут в одной симуляции, соединены только узким верхом.
    // Середина остаётся открытой, в кухне занавески короче, чем в спальне.
    internal bool InstallCurtain(WorldController owner,Vector3Int anchor,Vector3Int inward,
        HousePlan.Room room,int seed,System.Action unload)
    {
        if (!TryInit() || wc!=owner) return false;
        RefreshCollidable();
        var cotton=wc.library.materials.Find(m=>m.name=="Хлопок" && m.kind==MatKind.Cloth);
        if (cotton==null) return false;
        var across=new Vector3Int(inward.z,0,-inward.x);
        int height=room==HousePlan.Room.Kitchen ? 9 : 12;
        for (int x=-5;x<=5;x++)
        {
            var mount=anchor+x*across;
            if (!AnchorPresent(mount)) return false;
            for (int y=0;y<height;y++)
            {
                var cell=mount+inward-y*Vector3Int.up;
                if (!w.In(cell.x,cell.y,cell.z)) return false;
                int i=w.Idx(cell.x,cell.y,cell.z);
                if (!w.chunkLoaded[w.ChunkOf(i)] || isSol[w.g[i]]) height=y;
            }
        }
        if (height<3) return false;
        var pattern=new BlockModel.ClothDefinition
        {
            materialId=cotton.id, width=11, height=height, iterations=clothIterations, windScale=.08f
        };
        int d=pattern.Divisions(cotton);
        var key=(inward,height,d,room==HousePlan.Room.Bedroom,wc.voxelSize,cotton);
        if(!curtainPatterns.TryGetValue(key,out var template))
        {
            var blocks=pattern.Generate(cotton);
            int gap=room==HousePlan.Room.Bedroom ? d+1 : 2*d;
            blocks.RemoveAll(b=>
            {
                int y=Mathf.FloorToInt(-b.Box.center.y*d);
                float x=Mathf.Abs(b.Box.center.x-5.5f)*d;
                return y>=d && x<gap+Mathf.Max(0,d-Mathf.Abs(y-height*d*2/3));
            });
            // Верхняя кромка остаётся прямой. На сгибах оставляем перемычки,
            // чтобы соседние полосы ткани соприкасались гранями, а не рёбрами.
            if (d>=3)
            {
                int count=blocks.Count;
                for (int i=0;i<count;i++)
                {
                    var b=blocks[i];
                    int x=Mathf.FloorToInt(b.Box.center.x*d);
                    int y=Mathf.FloorToInt(-b.Box.center.y*d);
                    int fold=Mathf.Min(x,11*d-1-x)%6;
                    if (y==0 || fold<2 || fold>4) continue;
                    if (fold==2 || fold==4 || y==1) blocks.Add(b);
                    b.min.z+=1f/d;
                    blocks[i]=b;
                }
            }
            var bounds=blocks[0].Box;
            foreach(var b in blocks) bounds.Encapsulate(b.Box);
            template=new CurtainPattern { blocks=blocks,bounds=bounds };
            curtainPatterns.Add(key,template);
        }
        Color color=room==HousePlan.Room.Kitchen ? new Color(.98f,.91f,.74f) :
            (seed&1)==0 ? new Color(.84f,.54f,.43f) : new Color(.61f,.77f,.79f);
        return HangVoxels(pattern,template.blocks,anchor,inward,cotton,Quaternion.identity,unload,color,template);
    }

    bool HangVoxels(BlockModel.ClothDefinition pattern, System.Collections.Generic.List<BlockModel.Block> blocks,
        Vector3Int centerCell, Vector3Int outward, MatDef replacement, Quaternion turn,
        System.Action unload=null, Color? curtain=null,CurtainPattern template=null)
    {
        if (!pattern.ValidAxes || !wc.library) return false;
        wc.JoinSimulation();
        var material = GetClothMaterial();
        if (material == null) return false;
        if (blocks == null || blocks.Count == 0)
            blocks = pattern.Generate(replacement ?? wc.library.materials.Find(m => m.id == pattern.materialId));
        if (blocks == null || blocks.Count == 0) return false;
        Vector3 down = BlockModel.Axis(pattern.downAxis), right = BlockModel.Axis(pattern.widthAxis);
        var rotation = Quaternion.LookRotation(outward,Vector3.up) *
            Quaternion.Inverse(Quaternion.LookRotation(Vector3.Cross(down,right),-down));
        var bounds = blocks[0].Box;
        if (template!=null) bounds=template.bounds;
        else if (turn!=Quaternion.identity)
            bounds=new Bounds(pattern.corner+new Vector3(pattern.width,-pattern.height,1f/blocks[0].divisions)*.5f,
                new Vector3(pattern.width,pattern.height,1f/blocks[0].divisions));
        else foreach (var b in blocks) bounds.Encapsulate(b.Box);
        Vector3 extent = rotation * bounds.extents;
        float depth = Mathf.Abs(Vector3.Dot(extent,outward));
        float vs = wc.voxelSize;
        Vector3 offset = ((Vector3)centerCell + Vector3.one*.5f + (Vector3)outward*(.51f+depth)
            + Vector3.up*(.49f - Mathf.Abs(extent.y)) - rotation*bounds.center)*vs;
        ClothSimulation sim;
        if(template==null)
            sim=ClothSimulation.Create(pattern,blocks,wc.library,replacement,vs,rotation*turn,offset);
        else
        {
            template.simulation??=ClothSimulation.Create(pattern,blocks,wc.library,replacement,vs,rotation*turn,Vector3.zero);
            if(template.simulation==null) return false;
            sim=new ClothSimulation(template.simulation,offset);
        }
        if (sim == null) return false;
        var anchors = new Vector3Int[sim.Count];
        int count = 0;
        for (int i=0; i<sim.Count; i++)
        {
            if (!sim.IsPinned(i)) continue;
            Vector3 p = sim.Position(i)/vs;
            p -= (Vector3)outward * Vector3.Dot(p - ((Vector3)centerCell + Vector3.one*.5f),outward);
            anchors[i] = Vector3Int.FloorToInt(p);
            if (!AnchorPresent(anchors[i])) sim.SetPinned(i,false);
            else count++;
        }
        if (count == 0) return false;
        AddClothSheet(sim, anchors, offset, pattern.iterations, pattern.windScale, material, unload, curtain, drape:template);
        return true;
    }
}
