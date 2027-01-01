using System;
using System.Collections.Generic;
using UnityEngine;
using Role = BlockModel.HouseRole;

// Целый дом строится до разрезания на колонки. Начало координат в центре пола.
internal sealed partial class HousePlan
{
    internal enum Room { Hall, Corridor, Kitchen, Living, Bedroom, Store, Attic }
    internal enum Household { Single, Couple, Workshop, Summer, Company }
    internal readonly Household household;
    internal enum Condition { InUse, Empty, Abandoned, Ruin, Vacant }
    internal readonly struct Item
    {
        internal readonly Room room;
        internal readonly Role role;
        internal readonly int variant, turns;
        internal readonly Vector3Int origin;
        internal readonly BlockModel model;
        internal readonly BoundsInt bounds;
        internal readonly float windowRadius;
        internal readonly Finish[,,] paint;
        internal Item(Room room, BlockModel model, Vector3Int origin, int turns,
            BoundsInt bounds=default,Finish[,,] paint=null,float windowRadius=0)
        {
            this.room=room; role=model.houseRole; variant=model.houseVariant;
            this.origin=origin; this.turns=turns;
            this.model=model; this.bounds=bounds; this.paint=paint;
            this.windowRadius=windowRadius;
        }
        internal Vector3Int World(Vector3Int p) => origin+Rotate(p,turns);
    }

    internal const int Ceiling=26, Height=51, EntryDistance=17;
    internal readonly HouseLayout layout;
    internal readonly EstatePlan estate;
    internal int Layers=>estate?.height??Height;
    internal readonly List<(Vector3Int anchor,Vector3Int across,BlockModel door)> otherDoors=new();
    internal readonly int X,Z;
    internal float Area => (2*X+1)*(2*Z+1)*HouseLayout.CellArea;
    internal Vector3Int WallSample => World(12-X,4,-Z);

    internal readonly Vector3Int center, anchor, across, bed, entry;
    internal readonly int turns, seed;
    internal readonly Condition condition;
    internal readonly List<Item> items = new();
    internal Vector2Int? gatheringTable { get; private set; }
    internal readonly List<BoundsInt> panes = new();
    internal readonly List<(Vector3Int anchor,Vector3Int inward,Room room)> curtains = new();
    internal readonly BlockModel door;
    internal readonly int halfX, halfZ;
    readonly byte[] cells;
    // Занятость нужна для планировки и расселения. В колонки попадает только конструкция дома.
    readonly System.Collections.BitArray furnished;
    internal bool HasRoof => condition<Condition.Ruin;

    internal static Vector3Int Rotate(Vector3Int p,int turns) => (turns&3) switch
    {
        1 => new Vector3Int(p.z,p.y,-p.x),
        2 => new Vector3Int(-p.x,p.y,-p.z),
        3 => new Vector3Int(-p.z,p.y,p.x),
        _ => p
    };

    internal Vector3Int World(int x,int y,int z) => center+Rotate(new Vector3Int(x,y,z),turns);
    internal Vector3Int Local(Vector3Int p) => Rotate(p-center,-turns);
    int WallDepth(int x,int z) => Math.Min(X-Math.Abs(x),Z-Math.Abs(z));

    internal bool Contains(int x,int z)
    {
        if(Math.Abs(x-center.x)>halfX||Math.Abs(z-center.z)>halfZ)return false;
        if(estate==null)return true;
        var p=Local(new Vector3Int(x,center.y,z));
        return estate.Inside(p.x+X,p.z+Z);
    }
    int Index(int x,int y,int z) => ((z+Z)*(2*X+1)+x+X)*Layers+y;
    internal byte At(int x,int y,int z) => cells[Index(x,y,z)];
    internal bool Occupied(int x,int y,int z)
    {
        int i=Index(x,y,z);
        return cells[i]!=0 || furnished[i];
    }

    internal HousePlan(HouseCatalog catalog, int seed, Vector3Int center, int turns,
        Condition condition=Condition.InUse, bool masonry=false, Household household=Household.Single)
    {
        this.seed=seed;
        this.household=household;
        this.center=center;
        this.turns=turns&3;
        this.condition=condition;
        layout=new HouseLayout(seed,household,masonry);
        pane=catalog.glass;
        (siding,trim,roofing)=Finishes(masonry);
        X=layout.width/2+layout.shell;
        Z=layout.depth/2+layout.shell;
        halfX=(turns&1)==0 ? X : Z;
        halfZ=(turns&1)==0 ? Z : X;
        cells=new byte[(2*X+1)*(2*Z+1)*Height];
        furnished=new System.Collections.BitArray(cells.Length);
        int doorX=layout.X(layout.axis);
        across=Rotate(Vector3Int.right,turns);
        anchor=World(doorX-HouseLayout.DoorHalf-1,1,-Z);
        entry=World(doorX,1,-Z-EntryDistance);
        byte wood=catalog.wood, stone=catalog.stone, wall=masonry ? stone : wood;
        void Set(int x,int y,int z,byte id) => cells[Index(x,y,z)]=id;
        if (condition==Condition.Vacant) return;
        int leakX=EstatePlan.Roll(seed,171,X)-X/2,leakZ=EstatePlan.Roll(seed,172,Z)-Z/2;
        int leakRadius=6+EstatePlan.Roll(seed,173,9);

        for (int z=-Z;z<=Z;z++)
        for (int x=-X;x<=X;x++)
        {
            int layer=WallDepth(x,z);
            bool outer=layer<layout.shell;
            Set(x,0,z,outer || !HasRoof ? stone : wood);
            if (!HasRoof)
            {
                RuinColumn(catalog,x,z,Index(x,0,z),outer,doorX);
                continue;
            }
            int u=layout.U(x),v=layout.V(z);
            // У петли за наружным косяком даём торцу створки место на поворот.
            bool frontDoor=v<0 && Math.Abs(x-doorX)<=HouseLayout.DoorHalf;
            bool relief=v<0 && layer>0 && x==doorX-HouseLayout.DoorHalf-1;
            bool passage=false;
            bool wallCell=outer || layout.Partition(u,v,out passage);
            int window=outer ? layout.WindowOffset(u,v) : int.MaxValue;
            if (window==0 && layer==layout.shell-1 && condition<=Condition.Empty)
            {
                var inside=new Vector3Int(u<0 || u>=layout.width ? -Math.Sign(x) : 0,0,
                    v<0 || v>=layout.depth ? -Math.Sign(z) : 0);
                if (layout.At(x+inside.x,z+inside.z) is Room room && room!=Room.Store)
                    curtains.Add((World(x,20,z),Rotate(inside,turns),room));
            }
            // Поперечная стена гостиной продолжает материал наружных стен.
            byte core=outer || v>=layout.kitchen.yMax ? wall : wood;
            if (wallCell)
            for (int y=1;y<Ceiling;y++)
            {
                if ((frontDoor || relief || passage) && y<=HouseLayout.DoorHeight) continue;
                if (Math.Abs(window)<=5 && y>=9 && y<=19)
                {
                    // Один переплёт на всю толщину проёма, за ним свободный откос.
                    if (layer!=0) continue;
                    if (y==15 || window==0) Set(x,y,z,wood);
                    else if (Math.Abs(window)==1 && (y==9 || y==16))
                    {
                        bool side=Math.Abs(x)==X;
                        int along=(side ? v : u)-window;
                        if (condition==Condition.Abandoned &&
                            (y<15 || VoxelRenderer.Hash(along,seed,Math.Sign(window))<.55f)) continue;
                        var a=World(x,y,z);
                        var b=World(x+(side?0:4*layout.sign*window),y==9?14:19,z+(side?4*window:0));
                        panes.Add(WindowPanes.Rect(a,b));
                    }
                }
                else Set(x,y,z,core);
            }
            Set(x,Ceiling,z,wood);
            Set(x,Ceiling+1,z,outer || x%9==0 ? wood : catalog.dirt);
            if (outer) Set(x,Ceiling+2,z,wood);
            int roof=Roof(z);
            if (X-Math.Abs(x)<layout.shell)
                for (int y=29;y<roof;y++) Set(x,y,z,wall);
            if (condition!=Condition.Abandoned ||
                Math.Abs(x-leakX)*2+Math.Abs(z-leakZ)>leakRadius*2+(x+X)%4)
            {
                Set(x,roof,z,wood);
                Set(x,roof+1,z,stone);
            }
        }

        if (!HasRoof) return;
        // Координаты отсчитываются от ближнего угла помещения. При отражении
        // сохраняем целые модели, меняются место и поворот фасада.
        Vector3Int Put(Room room,Role role,int u,int v,int facing=0,int y=1,int variantSlot=0)
        {
            var model=catalog.Pick(role,seed,(int)room*16+variantSlot);
            int rot=(facing*layout.sign)&3;
            var min=Vector3Int.one*int.MaxValue;
            var max=Vector3Int.one*int.MinValue;
            foreach (var b in model.blocks)
            {
                var p=Rotate(Vector3Int.RoundToInt(b.min),rot);
                min=Vector3Int.Min(min,p); max=Vector3Int.Max(max,p);
            }
            var r=layout.Bounds(room);
            var span=max-min+Vector3Int.one;
            if (room!=Room.Attic && (u<0 || v<0 || u+span.x>r.width || v+span.z>r.height))
                throw new InvalidOperationException($"За пределами комнаты {room}: {role}");
            int left=layout.X(r.x+u)-(layout.sign<0 ? span.x-1 : 0);
            var origin=new Vector3Int(left,y,layout.Z(r.y+v))-min;
            if (room==Room.Living && role==Role.Table)
                gatheringTable=new Vector2Int(left+span.x/2,layout.Z(r.y+v)+span.z/2);
            foreach (var b in model.blocks)
            {
                var p=origin+Rotate(Vector3Int.RoundToInt(b.min),rot);
                if (Occupied(p.x,p.y,p.z)) throw new InvalidOperationException("Пересечение мебели " + role);
                furnished[Index(p.x,p.y,p.z)]=true;
            }
            var a=center+Rotate(origin+min,turns);
            var bMax=center+Rotate(origin+max,turns);
            var lo=Vector3Int.Min(a,bMax);
            var bounds=new BoundsInt(lo,Vector3Int.Max(a,bMax)-lo+Vector3Int.one);
            // Телевизор должен войти в окно после тумбы и выйти раньше неё.
            float radius=((Vector3)bounds.size).magnitude*.5f;
            if (y>1)
            foreach (var below in items)
            {
                var b=below.bounds;
                if (b.yMax!=bounds.yMin || b.xMax<=bounds.xMin || b.xMin>=bounds.xMax ||
                    b.zMax<=bounds.zMin || b.zMin>=bounds.zMax) continue;
                var offset=b.center-bounds.center;
                radius=Mathf.Max(radius,below.windowRadius+Mathf.Max(Mathf.Abs(offset.x),Mathf.Abs(offset.z))+1);
            }
            items.Add(new Item(room,model,World(origin.x,origin.y,origin.z),(rot+turns)&3,bounds,catalog.Paint(model),radius));
            return origin+min;
        }

        // Печь у внутренней стены греет кухню и гостиную. Плита и
        // холодильник стоят у наружной стены, стол — под боковым окном.
        var k=layout.kitchen;
        var stove=Put(Room.Kitchen,Role.Heater,k.width-11,k.height-9,2);
        int pipe=stove.y;
        while (Occupied(stove.x+3,pipe,stove.z+3)) pipe++;
        chimney=new Vector2Int(stove.x+3,stove.z+3);
        pipeBase=pipe;
        for (int y=pipe;y<Height;y++)
            for (int i=0;i<9;i++) Set(stove.x+3+i%3,y,stove.z+3+i/3,stone);
        door=catalog.Pick(Role.Door,seed,0);
        items.Add(new Item(Room.Hall,door,anchor+across,turns));
        Put(Room.Hall,Role.Cupboard,0,0,1);
        bool workshop=condition==Condition.InUse && household==Household.Workshop;
        Put(Room.Store,workshop ? Role.Table : Role.Chest,0,0);
        Put(Room.Kitchen,Role.Stove,k.width-8,0);
        Put(Room.Kitchen,Role.Table,k.width-12,k.height/2-8,3);

        // Спальня непроходная. Вдоль кровати остаётся проход шириной
        // семь клеток даже с максимально глубокой моделью.
        var mattress=Put(Room.Bedroom,Role.Bed,0,0,1);
        bed=World(mattress.x+5,6,mattress.z+9);
        if (condition==Condition.InUse && household==Household.Couple)
            Put(Room.Bedroom,Role.Bed,12,0,1,variantSlot:1);
        else Put(Room.Bedroom,Role.Stand,12,14,2);

        // В гостиной диван смотрит на телевизор, у дальнего окна
        // обеденная группа. Между ними свободен путь из коридора.
        var l=layout.living;
        Put(Room.Living,Role.Sofa,11,l.height-12,2);
        Put(Room.Living,Role.Stand,12,0);
        Put(Room.Attic,Role.Crate,layout.axis-8,layout.depth/2-3,0,29);
        if (condition==Condition.Abandoned) return;
        Put(Room.Kitchen,Role.Fridge,k.width-15,0);
        Put(Room.Kitchen,Role.Cupboard,0,0);
        Put(Room.Kitchen,Role.Stool,k.width-18,k.height/2-2);
        Put(Room.Living,Role.TV,14,0,0,7);
        int tableX=l.width-27,tableZ=l.height/2-6;
        Put(Room.Living,Role.Table,tableX,tableZ);
        Put(Room.Living,Role.Stool,tableX-6,tableZ+3);
        Put(Room.Living,Role.Stool,tableX+17,tableZ+3,variantSlot:1);
        if (condition==Condition.Empty) return;
        switch (household)
        {
            case Household.Summer: Put(Room.Living,Role.Chest,0,0,1); break;
            case Household.Company: Put(Room.Living,Role.Stool,tableX+3,tableZ-6,variantSlot:2); break;
        }
    }

    // На ночь можно разложить подстилку на полу. Днём тот же пол свободен.
    // Два квадрата 7×7 с общей строкой покрывают 7×13 клеток одного человека.
    internal void ReserveSleepingPlaces(int people,List<(Vector3Int start,Vector3Int end)> spots)
    {
        if(people<=0) return;
        var used=new List<RectInt>();
        foreach(var room in new[]{Room.Living,Room.Kitchen})
        {
            var bounds=layout.Bounds(room);
            var aisle=layout.Target(room);
            for(int orientation=0;orientation<2;orientation++)
            for(int v=bounds.yMin+3;v<bounds.yMax-3;v+=2)
            for(int u=bounds.xMin+3;u<bounds.xMax-3;u+=2)
            {
                if(spots.Count>=people) return;
                int dx=orientation==0?6:0,dz=6-dx;
                if(u+dx>=bounds.xMax-3 || v+dz>=bounds.yMax-3) continue;
                var area=new RectInt(u-3,v-3,7+dx,7+dz);
                int aisleX=layout.U(aisle.x);
                if(aisleX>=area.xMin-3 && aisleX<area.xMax+3 || used.Exists(area.Overlaps)) continue;
                int x=layout.X(u),z=layout.Z(v),endX=layout.X(u+dx),endZ=layout.Z(v+dz);
                if(!FitsResident(x,z) || !FitsResident(endX,endZ)) continue;
                used.Add(area);
                spots.Add((World(x,1,z),World(endX,1,endZ)));
            }
        }
    }

    // Максимальной комплекции нужен проход 7 × 16 клеток.
    internal bool FitsResident(int x,int z)
    {
        if (WallDepth(x,z)<3) return false;
        for (int dz=z-3;dz<=z+3;dz++)
        for (int dx=x-3;dx<=x+3;dx++)
        {
            if (At(dx,0,dz)==0) return false;
            for (int y=1;y<=ResidentLook.Clearance;y++)
                if (Occupied(dx,y,dz)) return false;
        }
        return true;
    }

    // Заполняем свободные места от центра комнаты или стола наружу.
    // В списке уже могут быть зарезервированные места жильцов.
    internal void FillPlaces(List<Vector3Int> places,int wanted,Room room,Vector2Int center)
    {
        const int stride=7;
        var bounds=layout.Bounds(room);
        for (int ring=0;ring*stride<Math.Max(bounds.width,bounds.height) && places.Count<wanted;ring++)
        for (int i=-ring;i<=ring && places.Count<wanted;i++)
        for (int j=-ring;j<=ring && places.Count<wanted;j++)
        {
            if (Math.Max(Math.Abs(i),Math.Abs(j))!=ring) continue;
            int x=center.x+i*stride, z=center.y+j*stride;
            if (!bounds.Contains(new Vector2Int(layout.U(x),layout.V(z))) || !FitsResident(x,z)) continue;
            var cell=World(x,1,z);
            if (!places.Exists(p=>Math.Abs(p.x-cell.x)<stride && Math.Abs(p.z-cell.z)<stride))
                places.Add(cell);
        }
    }

    // Отлив и ступенчатое навершие выступают на одну клетку из фасада.
    internal bool WindowLedge(int x,int z,out int crown)
    {
        crown=0;
        if (!HasRoof || Math.Abs(x-center.x)>halfX+1 || Math.Abs(z-center.z)>halfZ+1) return false;
        var p=Local(new Vector3Int(x,center.y,z));
        if(estate!=null){
            foreach(var op in estate.openings){
                if(!op.window||op.a.floor!=0||op.boarded)continue;
                int dx=p.x+X-op.at.x,dz=p.z+Z-op.at.y;
                if(dx*op.normal.x+dz*op.normal.y!=2)continue;
                int distance=Math.Abs(dx*op.Across.x+dz*op.Across.y);
                if(distance>7)continue;
                crown=!estate.masonry&&distance<=3?23:22;
                return true;
            }
            return false;
        }
        if (Math.Abs(p.z)!=Z+1 || Math.Abs(p.x)>=X) return false;
        int w=Math.Abs(layout.WindowOffset(layout.U(p.x),layout.V(p.z)));
        if (w>8) return false;
        crown=w<=3 ? 23 : 22;
        return true;
    }

    // Под козырьком остаётся 23 свободных клеток, в том числе над
    // траекторией открывания двери. Вынос не входит в площадь комнат.
    internal bool Porch(int x,int z,out int roof)
    {
        roof=0;
        if (!HasRoof || Math.Abs(x-center.x)>halfX+11 || Math.Abs(z-center.z)>halfZ+11) return false;
        var p=Local(new Vector3Int(x,center.y,z));
        if(estate!=null){
            if(condition==Condition.Abandoned&&estate.cause==EstatePlan.Loss.Porch)return false;
            foreach(var o in estate.openings){
                if(o.window||o.b!=null||o.boarded)continue;
                int along=p.x+X-o.at.x;
                int away=(p.z+Z-o.at.y)*o.normal.y-1;
                if(Math.Abs(along)>10 || away<1 || away>11)continue;
                if(condition!=Condition.Abandoned)roof=28-away/4;
                return true;
            }
            return false;
        }
        int distance=-Z-p.z;
        if (distance<1 || distance>11 || Math.Abs(p.x-layout.X(layout.axis))>11) return false;
        if (condition!=Condition.Abandoned) roof=29-(distance-1)/3;
        return true;
    }

    // Данные для фоновой генерации уже не требуют обращения к ScriptableObject.
    internal void Write(WorldColumn column)
    {
        int x0=column.x*16,z0=column.z*16;
        int left=Math.Max(x0,center.x-halfX), right=Math.Min(x0+15,center.x+halfX);
        int front=Math.Max(z0,center.z-halfZ), back=Math.Min(z0+15,center.z+halfZ);
        for (int z=front;z<=back;z++)
        for (int x=left;x<=right;x++)
        {
            var p=Local(new Vector3Int(x,center.y,z));
            int offset=Index(p.x,0,p.z), dst=(center.y<<8)+(z-z0)*16+x-x0;
            if(estate!=null&&!estate.Inside(p.x+X,p.z+Z))continue;
            for (int y=0;y<Layers;y++,dst+=256) column.ids[dst]=cells[offset+y];
        }
    }
}
