using System;
using UnityEngine;
using Room = HousePlan.Room;

// План в клетках чистого пола. Слева от входа хозяйственная часть и
// спальня, справа кухня. Всё здание можно отразить до поворота к улице.
internal sealed class HouseLayout
{
    internal const float MetersPerCell=.90f/6;
    internal const float CellArea=MetersPerCell*MetersPerCell;
    internal const int Timber=2, Masonry=3, Divider=2;
    internal const int DoorWidth=13, DoorHeight=18, DoorHalf=DoorWidth/2;
    internal readonly int shell;
    internal readonly int width,depth,sign,axis;
    internal readonly RectInt hall,passage,kitchen,bedroom,living,store;
    readonly RectInt storeBay;
    internal readonly int sideDoor,storeDoor;
    internal readonly int? diningDoor;
    readonly int bedside;
    internal readonly float insideArea;
    readonly EstatePlan estate;
    internal HouseLayout(EstatePlan plan)
    {
        estate=plan;sign=1;shell=EstatePlan.Wall;width=plan.width;depth=plan.depth;
        axis=plan.Front.at.x;
        hall=Bounds(Room.Hall);living=Bounds(Room.Living);bedroom=Bounds(Room.Bedroom);
        store=Bounds(Room.Store);passage=Bounds(Room.Corridor);kitchen=Bounds(Room.Kitchen);
        insideArea=plan.Area*CellArea;
    }

    // Сохраняем выбор исходного плана по семени. Все габариты
    // округляем вверх до целой клетки при масштабе застройки 3:2.
    internal static int Size(int cells) => (cells*3+1)/2;

    internal static Vector2Int Extents(int seed)
    {
        var random=new SimRandom((uint)seed);
        random.Seed(51,0);
        // Пределы участка и отдельного стенда. Учитываем наружные стены
        // и запас под перегородки при расчёте минимальной глубины.
        int x=31+random.Ri(5);
        const int maxPartitions=69+2*40+23+18;
        int minDepth=Mathf.CeilToInt((70/CellArea+maxPartitions)/(2*x-1));
        int minZ=Math.Max(29,(minDepth+2)/2);
        return new Vector2Int(Size(x+1),Size(minZ+random.Ri(33-minZ)+1));
    }

    internal HouseLayout(int seed,HousePlan.Household household,bool masonry)
    {
        var size=Extents(seed);
        shell=masonry ? Masonry : Timber;
        width=2*(size.x-shell)+1;
        depth=2*(size.y-shell)+1;
        sign=(seed&1)==0 ? -1 : 1;
        var random=new SimRandom((uint)seed);
        random.Seed(52,0);
        // Гостиной оставляем не менее 4,5 м в глубину во всю ширину
        // дома. Кухня вытянута вдоль коридора, спальня поперёк.
        bool couple=household==HousePlan.Household.Couple;
        int beds=Size(couple ? 23 : 21+random.Ri(2));
        bedside=(couple ? 24 : 12)+5;
        int maxFront=Math.Min(39,4*size.y/3-24);
        int front=Math.Min(depth-Divider-30,Size(35+random.Ri(maxFront-34)));
        int corridor=Math.Max(Size(11+random.Ri(2)),width-beds-2*Divider-(front-9));
        int pantry=beds-12;
        store=new RectInt(0,0,pantry,front-20-Divider);
        // Ниша у входа под шкаф. За её задней стенкой кладовая
        // расширяется до бокового прохода из коридора.
        hall=new RectInt(pantry+Divider,0,corridor+12,15);
        storeBay=new RectInt(pantry,hall.height+Divider,12,store.height-hall.height-Divider);
        bedroom=new RectInt(0,front-20,beds,20);
        passage=new RectInt(beds+Divider,hall.height,corridor,front-hall.height);
        kitchen=new RectInt(passage.xMax+Divider,0,width-passage.xMax-Divider,front);
        living=new RectInt(0,front+Divider,width,depth-front-Divider);
        // Если за большим столом собираются гости, оставляем короткий
        // путь из кухни к столу, когда хватает ширины для второго проёма.
        if (kitchen.width>=41 && household is HousePlan.Household.Company or HousePlan.Household.Summer)
            diningDoor=width-33;
        axis=passage.x+passage.width/2;
        storeDoor=store.height-8;
        sideDoor=bedroom.y+6;
        for (Room r=Room.Hall;r<Room.Attic;r++) insideArea+=Area(r);
    }

    internal float Area(Room room)
    {
        if(estate!=null) return estate.First(room)?.Area??0;
        var r=Bounds(room);
        int extra=room==Room.Store ? storeBay.width*storeBay.height : 0;
        return (r.width*r.height+extra)*CellArea;
    }
    internal int U(int x) => sign*x+width/2;
    internal int V(int z) => z+depth/2;
    internal int X(int u) => sign*(u-width/2);
    internal int Z(int v) => v-depth/2;
    internal Vector2Int Point(int u,int v) => new(X(u),Z(v));

    // Оси свободных подходов к мебели, в локальных координатах дома.
    internal Vector2Int Target(Room room)
    {
        if(estate!=null){
            var t=(estate.First(room)??estate.Front.a).target;
            return Point(t.x,t.y);
        }
        return LegacyTarget(room);
    }
    Vector2Int LegacyTarget(Room room) => room switch
    {
        Room.Store => Point(store.width/2,storeDoor),
        Room.Bedroom => Point(bedside,sideDoor),
        Room.Kitchen => Point(kitchen.x+kitchen.width/2,sideDoor),
        Room.Living => Point(axis,living.y+living.height/2),
        Room.Corridor => Point(axis,sideDoor),
        _ => Point(axis,hall.height/2)
    };

    internal RectInt Bounds(Room room) => estate==null ? LegacyBounds(room) : estate.First(room)?.rect??default;
    RectInt LegacyBounds(Room room) => room switch
    {
        Room.Hall=>hall, Room.Corridor=>passage, Room.Bedroom=>bedroom,
        Room.Kitchen=>kitchen, Room.Living=>living, Room.Store=>store,
        _=>default
    };

    internal Room? At(int x,int z)
    {
        if(estate!=null)return estate.At(U(x),V(z))?.role;
        var p=new Vector2Int(U(x),V(z));
        if (storeBay.Contains(p)) return Room.Store;
        for (Room r=Room.Hall;r<Room.Attic;r++)
            if (Bounds(r).Contains(p)) return r;
        return null;
    }

    internal bool Partition(int u,int v,out bool opening)
    {
        opening=false;
        if (v>=living.y) return false;
        if (v>=kitchen.yMax)
            opening=Math.Abs(u-axis)<=DoorHalf+1 || diningDoor is int door && Math.Abs(u-door)<=DoorHalf;
        else if (u>=passage.xMax && u<kitchen.x)
            opening=Math.Abs(v-sideDoor)<=DoorHalf;
        else if (u>=bedroom.width && u<passage.x && v>=hall.height)
            opening=Math.Abs(v-sideDoor)<=DoorHalf || Math.Abs(v-storeDoor)<=DoorHalf;
        else if (v>=store.height && v<bedroom.y && u<bedroom.width) return true;
        else if (v<hall.height && u>=store.width && u<hall.x) return true;
        else if (v>=hall.height && v<storeBay.y && u>=store.width && u<bedroom.width) return true;
        else return false;
        return true;
    }

    // Центры окон приходятся на свои помещения, вдали от перегородок.
    internal int WindowOffset(int u,int v)
    {
        if (v<0) return u<store.width ? u-store.width/2 : u-kitchen.x-kitchen.width/2;
        if (v>=depth) return u<width/2 ? u-width/3 : u-2*width/3;
        if (v>=living.y) return v-living.y-living.height/2;
        if (u<0) return v<bedroom.y ? v-storeDoor : v-bedroom.y-6;
        return v-kitchen.height/2;
    }
}
