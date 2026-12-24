using System;
using System.Collections.Generic;
using UnityEngine;
using Role = BlockModel.HouseRole;

// Целый дом строится до разрезания на колонки. Начало координат в центре пола.
internal sealed class HousePlan
{
    internal enum Room { Hall, Kitchen, Living, Bedroom, Attic }
    internal enum Household { Single, Couple, Workshop, Summer, Company }
    internal readonly Household household;
    internal enum Condition { InUse, Empty, Abandoned, Ruin, Vacant }
    internal readonly struct Item
    {
        internal readonly Room room;
        internal readonly Role role;
        internal readonly int variant, turns;
        internal readonly Vector3Int origin;
        internal Item(Room room, BlockModel model, Vector3Int origin, int turns)
        {
            this.room=room; role=model.houseRole; variant=model.houseVariant;
            this.origin=origin; this.turns=turns;
        }
    }

    internal const int X=29, Z=25, Ceiling=17, Height=34;
    internal readonly Vector3Int center, anchor, across, bed, entry;
    internal readonly int turns, seed;
    internal readonly Condition condition;
    internal readonly List<Item> items = new();
    internal readonly BlockModel door;
    internal readonly int halfX, halfZ;
    readonly byte[] cells;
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
    internal bool Contains(int x,int z) => Math.Abs(x-center.x)<=halfX && Math.Abs(z-center.z)<=halfZ;
    int Index(int x,int y,int z) => ((z+Z)*(2*X+1)+x+X)*Height+y;
    internal byte At(int x,int y,int z) => cells[Index(x,y,z)];

    internal HousePlan(HouseCatalog catalog, int seed, Vector3Int center, int turns,
        Condition condition=Condition.InUse, bool masonry=false, Household household=Household.Single)
    {
        this.seed=seed;
        this.household=household;
        this.center=center;
        this.turns=turns&3;
        this.condition=condition;
        halfX=(turns&1)==0 ? X : Z;
        halfZ=(turns&1)==0 ? Z : X;
        cells=new byte[(2*X+1)*(2*Z+1)*Height];
        int hall=(seed&1)==0 ? -1 : 1;
        int doorX=hall*15;
        across=Rotate(Vector3Int.right,turns);
        anchor=World(doorX-5,1,-Z);
        entry=World(doorX,1,-Z-11);
        byte wood=catalog.wood, stone=catalog.stone, wall=masonry ? stone : wood;
        void Set(int x,int y,int z,byte id) => cells[Index(x,y,z)]=id;
        if (condition==Condition.Vacant) return;

        for (int z=-Z;z<=Z;z++)
        for (int x=-X;x<=X;x++)
        {
            bool outer=Math.Abs(x)==X || Math.Abs(z)==Z;
            Set(x,0,z,outer || !HasRoof ? stone : wood);
            if (!HasRoof) continue;
            bool frontDoor=z==-Z && Math.Abs(x-doorX)<=4;
            bool passage=x==0 && Math.Abs(Math.Abs(z)-13)<=4 ||
                         z==0 && Math.Abs(Math.Abs(x)-15)<=4;
            bool window=outer && !frontDoor && (Math.Abs(z)==Z && Math.Abs(Math.Abs(x)-15)<=3 ||
                Math.Abs(x)==X && Math.Abs(Math.Abs(z)-13)<=3);
            if (outer || x==0 || z==0)
            for (int y=1;y<Ceiling;y++)
            {
                if ((frontDoor || passage) && y<=14) continue;
                if (window && y>=6 && y<=12 && (condition==Condition.Abandoned ||
                    y!=10 && (Math.Abs(x)==X ? Math.Abs(z)!=13 : Math.Abs(x)!=15))) continue;
                Set(x,y,z,outer ? wall : wood);
            }
            Set(x,Ceiling,z,wood);
            Set(x,Ceiling+1,z,x%6==0 ? wood : catalog.dirt);
            int roof=19+(Z-Math.Abs(z))/2;
            if (Math.Abs(x)==X)
                for (int y=19;y<roof;y++) Set(x,y,z,wall);
            if (condition!=Condition.Abandoned || x<6 || x>13 || z<3 || z>10)
            {
                Set(x,roof,z,wood);
                Set(x,roof+1,z,stone);
            }
        }

        // Угол комнаты определяет слот. Передняя грань модели обращена к середине.
        // Две свободные полосы крест-накрест оставляют проходы шире персонажа.
        Vector3Int Put(Room room,Role role,int sx,int sz,int corner,int y=1)
        {
            int slot=(int)room*16+corner;
            var model=catalog.Pick(role,seed,slot);
            bool back=(corner&2)!=0;
            int rot=back ? 2 : 0;
            int x=(sx<0 ? -28 : 1)+((corner&1)==0 ? 0 : 18);
            int z=(sz<0 ? -24 : 1)+(back ? 16 : 0);
            if (role==Role.Crate) { x=-2; z=-2; }
            var origin=new Vector3Int(x,y,z);
            var min=Vector3Int.one*int.MaxValue;
            var max=Vector3Int.one*int.MinValue;
            foreach (var b in model.blocks)
            {
                var p=Rotate(Vector3Int.RoundToInt(b.min),rot);
                min=Vector3Int.Min(min,p); max=Vector3Int.Max(max,p);
            }
            if (back) origin.z+=7-(max.z-min.z);
            if (role==Role.TV) origin.x++;
            if (role==Role.Fridge) origin.x+=5;
            origin-=min;
            foreach (var b in model.blocks)
            {
                var p=origin+Rotate(Vector3Int.RoundToInt(b.min),rot);
                if (At(p.x,p.y,p.z)!=0) throw new InvalidOperationException("Пересечение мебели " + role);
                Set(p.x,p.y,p.z,(byte)b.materialId);
            }
            items.Add(new Item(room,model,World(origin.x,origin.y,origin.z),(rot+turns)&3));
            return origin+min;
        }

        int kitchen=-hall;
        var stove=Put(Room.Kitchen,Role.Heater,kitchen,-1,2);
        int pipe=stove.y;
        while (At(stove.x+2,pipe,stove.z+2)!=0) pipe++;
        for (int y=pipe;y<Height;y++)
            for (int i=0;i<4;i++) Set(stove.x+2+i%2,y,stove.z+2+i/2,stone);
        if (!HasRoof) return;
        door=catalog.Pick(Role.Door,seed,0);
        items.Add(new Item(Room.Hall,door,anchor+across,turns));
        Put(Room.Hall,Role.Chest,hall,-1,0);
        Put(Room.Kitchen,Role.Stove,kitchen,-1,0);
        Put(Room.Kitchen,Role.Table,kitchen,-1,3);
        Put(Room.Living,Role.Sofa,hall,1,0);
        Put(Room.Living,Role.Stand,hall,1,2);
        var mattress=Put(Room.Bedroom,Role.Bed,kitchen,1,0);
        bed=World(mattress.x+4,4,mattress.z+3);
        Put(Room.Bedroom,Role.Cupboard,kitchen,1,3);
        Put(Room.Bedroom,Role.Stand,kitchen,1,1);
        Put(Room.Attic,Role.Crate,0,0,0,19);
        if (condition==Condition.Abandoned) return;
        Put(Room.Kitchen,Role.Fridge,kitchen,-1,0);
        Put(Room.Kitchen,Role.Cupboard,kitchen,-1,1);
        Put(Room.Living,Role.Table,hall,1,1);
        Put(Room.Living,Role.TV,hall,1,2,5);
        Put(Room.Hall,Role.Stool,hall,-1,3);
        if (condition==Condition.Empty) return;
        switch (household)
        {
            case Household.Couple: Put(Room.Bedroom,Role.Bed,kitchen,1,2); break;
            case Household.Workshop: Put(Room.Hall,Role.Table,hall,-1,2); break;
            case Household.Summer: Put(Room.Hall,Role.Chest,hall,-1,1); break;
            case Household.Company: Put(Room.Living,Role.Stool,hall,1,3); break;
        }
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
            for (int y=0;y<Height;y++,dst+=256) column.ids[dst]=cells[offset+y];
        }
    }
}
