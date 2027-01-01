using System;
using System.Collections.Generic;
using UnityEngine;
using Role = BlockModel.HouseRole;

// Первые варианты можно сохранить как обычные BlockModel и доработать в редакторе.
public static class HouseFurniture
{
    internal const int WicketWidth=13, WicketHeight=13, GateWidth=9, GateHeight=13;

    // Размеры до увеличения в HouseCatalog. Высота включает столешницу или сиденье.
    internal static Vector3Int TableSize(int variant) => new(7+variant%2,5,5);
    internal static readonly Vector3Int StoolSize=new(3,3,3);

    // Доски с просветами, две поперечины, раскос от нижней петли и засов.
    // Дробные блоки помещаются в один ряд клеток физического полотна.
    internal static BlockModel Wicket(MaterialLibrary library,int wood,int stone)
    {
        var model=ScriptableObject.CreateInstance<BlockModel>();
        model.name="Калитка";
        model.library=library;
        model.furnitureKind=BlockModel.FurnitureKind.Door;
        model.doorConfigured=true;
        var door=model.door;
        door.pivot=new Vector3(0,WicketHeight*.5f,.5f);
        door.openAngle=90;
        door.customLock=true;
        door.lockPoint=new Vector3(WicketWidth-2.5f,7.5f,.5f);
        const int n=3, width=WicketWidth*n, height=WicketHeight*n;
        void Add(int x,int y,int z,int id) => model.blocks.Add(new BlockModel.Block {
            min=new Vector3(x,y,z)/n, divisions=n, materialId=id });
        for (int x=0;x<width;x++)
        {
            if (x%3!=2 || x==width-1)
                for (int y=0;y<height;y++) Add(x,y,1,wood);
            for (int y=4;y<=height-5;y++)
            {
                bool rail=y<=5 || y>=height-6;
                if (rail || Math.Abs(y-5-x*(height-11)/(width-1))<=1) Add(x,y,0,wood);
                if (x<5 && rail || x>=width-8 && y==22) Add(x,y,2,stone);
            }
        }
        return model;
    }

    internal static BlockModel[] Utensils()=>Resources.LoadAll<BlockModel>("Утварь");
    internal static int Variants(Role role)=>role<Role.Cup?2:Array.FindAll(Utensils(),m=>m.houseRole==role).Length;
    internal static Vector3Int Limit(Role role) => role switch
    {
        Role.Bed => new Vector3Int(13,12,8),
        Role.Door => new Vector3Int(9,14,1),
        Role.Stove or Role.Fridge => new Vector3Int(5,12,8),
        Role.TV => new Vector3Int(5,5,3),
        Role.Stand => new Vector3Int(7,4,4),
        Role.Crate => new Vector3Int(5,4,4),
        Role.Heater => new Vector3Int(6,12,6),
        Role.Stool => StoolSize,
        >=Role.Cup and <Role.Washstand or Role.Grinder or Role.Vice or >=Role.TeaThings and <Role.BedroomStorage=>new Vector3Int(10,11,7),
        >=Role.Washstand=>new Vector3Int(14,20,16),
        _ => new Vector3Int(10,12,8)
    };

    public static string Hint(Role role)
    {
        var s = Limit(role);
        if(role>=Role.Cup)return $"До {s.x} × {s.y} × {s.z} клеток. Фасад к +Z. Для масштаба 1:1 включите «Размер в клетках мира».";
        if (role==Role.Stand) return "Тумба под телевизор 7 × 4 × 4. Целые кубы, фасад к +Z.";
        return role == Role.Door
            ? "Полотно 9 × 14 × 1 от (0, 0, 0). Петля +Y на левом краю, Z = 0,5."
            : $"До {s.x} × {s.y} × {s.z} клеток. Целые кубы, фасад к +Z. У вариантов одной роли разные номера.";
    }

    internal static BlockModel CopyUtensil(BlockModel source,MaterialLibrary library)
    {
        var copy=UnityEngine.Object.Instantiate(source);
        copy.name=source.name;
        if(copy.library==library)return copy;
        // Отдельные стенды собирают собственную библиотеку с другим порядком материалов.
        for(int i=0;i<copy.blocks.Count;i++){
            var block=copy.blocks[i];
            string id=copy.library.materials[block.materialId].name;
            int local=library.materials.FindIndex(m=>m.name==id&&m.kind==MatKind.Solid);
            if(local<=0)throw new ArgumentException($"Для предмета «{source.name}» нужен материал {id}");
            block.materialId=local;
            copy.blocks[i]=block;
        }
        copy.library=library;
        return copy;
    }

    public static BlockModel Create(MaterialLibrary library, Role role, int variant)
    {
        if(role>=Role.Cup){
            var original=Array.Find(Utensils(),m=>m.houseRole==role&&m.houseVariant==variant);
            if(!original)throw new ArgumentException($"Нет предмета {role}-{variant}");
            return CopyUtensil(original,library);
        }
        int wood = library.materials.FindIndex(m => m.name == "Wood");
        int stone = library.materials.FindIndex(m => m.name == "Stone");
        int dirt = library.materials.FindIndex(m => m.name == "Dirt");
        if (wood <= 0 || stone <= 0 || dirt <= 0) throw new ArgumentException("Для дома нужны Wood, Stone и Dirt");
        var model = ScriptableObject.CreateInstance<BlockModel>();
        model.name = role + "-" + variant;
        model.houseRole = role;
        model.houseVariant = variant;
        model.library = library;
        int v = variant % 2, trim = v == 0 ? stone : dirt;
        void Box(int x, int y, int z, int width, int height, int depth, int material)
        {
            for (int j=y; j<y+height; j++)
            for (int k=z; k<z+depth; k++)
            for (int i=x; i<x+width; i++)
                model.blocks.Add(new BlockModel.Block { min=new Vector3(i,j,k), divisions=1, materialId=material });
        }
        if(role==Role.TV)model.furnishing.support=BlockModel.Furnishing.Support.Surface;
        if(role is Role.TV or Role.Radio or Role.Fridge or Role.Stove)model.furnishing.since=1;
        model.furnishing.capacity=role switch { Role.Table or Role.Stand=>3,_=>0 };
        switch (role)
        {
            case Role.Door:
                model.furnitureKind = BlockModel.FurnitureKind.Door;
                model.doorConfigured = true;
                model.door.pivot = new Vector3(0,7,.5f);
                model.door.openAngle = 95;
                model.door.customLock = true;
                model.door.lockPoint = new Vector3(7.5f,6.5f,.5f);
                for (int y=0;y<14;y++)
                for (int x=0;x<9;x++)
                    Box(x,y,0,1,1,1, x==7 && y==6 || (x==0 && (y==2 || y==11)) ? stone :
                        v==1 && (y==3 || y==10) ? dirt : wood);
                break;
            case Role.Table:
            case Role.Stool:
                var dimensions=role==Role.Stool ? StoolSize : TableSize(v);
                int w=dimensions.x,d=dimensions.z,h=dimensions.y-1;
                for (int i=0;i<4;i++) Box((i%2)*(w-1),0,(i/2)*(d-1),1,h,1,wood);
                Box(0,h,0,w,1,d,v==0 ? wood : dirt);
                break;
            case Role.Bed:
            case Role.Sofa:
                bool bed = role==Role.Bed;
                int width = bed ? 13 : 9+v, depth = bed ? 6+v : 4+v;
                Box(0,0,0,width,2,depth,wood);
                Box(0,2,0,width,1,depth,dirt);
                Box(0,3,0,1,bed ? 3 : 1,depth,wood);
                Box(width-1,3,0,1,1,depth,wood);
                if (bed) Box(1,3,1,2,1,depth-2,trim);
                else Box(1,3,0,width-2,3+v,1,trim);
                break;
            case Role.Fridge:
            case Role.Cupboard:
                bool fridge = role==Role.Fridge;
                int span = fridge ? 4 : 7+v;
                Box(0,0,0,span,10+v,4,fridge ? stone : wood);
                Box(span/2-1,4,4,fridge ? 1 : 2,2,1,fridge ? wood : stone);
                Box(0,8,4,span,1,1,dirt);
                break;
            case Role.Stove:
                Box(0,0,0,5,4,5,stone);
                Box(1,1,5,3,2,1,dirt);
                for (int i=0;i<4;i++) Box(i%2*2+1,4,i/2*2+1,1,1,1,v==0 ? dirt : wood);
                break;
            case Role.TV:
                Box(0,0,0,5,4,2,wood);
                // Опора под тяжёлым экраном удерживает центр масс над основанием.
                Box(0,0,2,5,1,1,wood);
                Box(0,1,2,4,3,1,trim);
                Box(4,2,2,1,1,1,stone);
                break;
            case Role.Heater:
                Box(0,0,0,6,8+v,5,stone);
                Box(1,1,5,4,3,1,dirt);
                break;
            case Role.Stand:
            case Role.Crate:
            case Role.Chest:
                int length = role==Role.Stand ? 7 : role==Role.Chest ? 8 : 5;
                Box(0,0,0,length,3,4,wood);
                Box(0,3,0,length,1,4,trim);
                break;
            default: throw new ArgumentOutOfRangeException(nameof(role));
        }
        return model;
    }
}

internal sealed class HouseCatalog : IDisposable
{
    readonly Dictionary<Role,List<BlockModel>> choices = new();
    readonly List<BlockModel> generated = new();
    readonly Dictionary<BlockModel,BlockModel> gateModels = new();
    readonly Dictionary<BlockModel,Finish[,,]> finishes = new();
    internal Finish[,,] Paint(BlockModel model) => finishes.TryGetValue(model,out var paint) ? paint : null;
    internal readonly byte wood, stone, dirt, glass;
    internal readonly EstateCompositions compositions;
    internal readonly BlockModel privyDoor,cellarDoor;
    internal readonly IReadOnlyList<BlockModel> cellarStores;
    BlockModel BoardDoor(MaterialLibrary library,bool vent)
    {
        var m=ScriptableObject.CreateInstance<BlockModel>();
        generated.Add(m);
        m.name=vent?"Дверь уборной":"Дверь погребицы";
        m.furnitureKind=BlockModel.FurnitureKind.Door;
        m.library=library;m.doorConfigured=true;
        const int half=VillagePlan.YardDoorHalf,h=VillagePlan.YardDoorHeight;
        m.door.pivot=new Vector3(0,h*.5f,.5f);
        m.door.bothWays=false;m.door.openAngle=96;
        m.door.customLock=true;m.door.lockPoint=new Vector3(2*half-.5f,8.5f,.5f);
        int iron=library.materials.FindIndex(mat=>mat.name=="Steel");
        for(int x=0;x<=2*half;x++)for(int y=0;y<h;y++){
            if(vent&&Math.Abs(x-half)+Math.Abs(y-13)<=1)continue;
            bool strap=x<=2&&(y==3||y==h-4)||x==2*half-1&&y==8;
            var finish=strap?Finish.CastIron:vent?(x%3==0?Finish.Oak:Finish.Boards):
                (x%3==0?Finish.Walnut:Finish.Log);
            m.blocks.Add(new BlockModel.Block{min=new Vector3(x,y,0),divisions=1,
                materialId=strap&&iron>0?iron:wood,houseFinish=(byte)finish});
        }
        return m;
    }

    internal HouseCatalog(MaterialLibrary library, BlockModel[] models)
    {
        byte Solid(string name)
        {
            int id = library.materials.FindIndex(m => m.name==name && m.kind==MatKind.Solid);
            if (id<=0 || id>=255) throw new ArgumentException("Для деревни нужен материал " + name);
            return (byte)id;
        }
        wood=Solid("Wood"); stone=Solid("Stone"); dirt=Solid("Dirt"); glass=Solid("Glass");
        foreach (Role role in Enum.GetValues(typeof(Role)))
            if (role!=Role.None) choices.Add(role,new List<BlockModel>());
        if (models!=null)
        foreach (var m in models)
        {
            if (!m || m.houseRole==Role.None) continue;
            var list=choices[m.houseRole];
            if (!Valid(m,library) || list.Exists(a=>a.houseVariant==m.houseVariant))
                throw new ArgumentException($"Проверьте модель {m.name}, материал и уникальность номера. " + HouseFurniture.Hint(m.houseRole));
            list.Add(m);
        }
        var utensils=HouseFurniture.Utensils();
        foreach (var pair in choices)
        {
            var list=pair.Value;
            bool builtIn=list.Count==0;
            if(builtIn&&pair.Key>=Role.Cup){
                foreach(var asset in utensils){
                    if(asset.houseRole!=pair.Key)continue;
                    var m=asset;
                    if(asset.library!=library){m=HouseFurniture.CopyUtensil(asset,library);generated.Add(m);}
                    if(!Valid(m,library)||list.Exists(other=>other.houseVariant==m.houseVariant))
                        throw new ArgumentException($"Проверьте предмет {asset.name}, вариант {asset.houseVariant}");
                    list.Add(m);
                }
                if(list.Count==0)throw new ArgumentException($"В Resources/Утварь отсутствует {pair.Key}");
            }else if(builtIn){
                for(int i=0;i<HouseFurniture.Variants(pair.Key);i++){
                    var m=HouseFurniture.Create(library,pair.Key,i);
                    generated.Add(m);
                    list.Add(m);
                }
            }
            list.Sort((a,b)=>a.houseVariant.CompareTo(b.houseVariant));
            for (int i=0;i<list.Count;i++)
            {
                var source=list[i];
                // Предметы в клетках мира уже готовы к установке. Ресурсы
                // не принадлежат каталогу и не должны уничтожаться с ним.
                bool direct=source.houseRole>=Role.Cup && source.furnishing.worldGrid &&
                    source.blocks.TrueForAll(b=>b.min.x>=0&&b.min.y>=0&&b.min.z>=0) &&
                    source.blocks.Exists(b=>b.min.x==0)&&source.blocks.Exists(b=>b.min.y==0)&&source.blocks.Exists(b=>b.min.z==0);
                var enlarged=direct?source:ScaleModel(source);
                if(!direct)generated.Add(enlarged);
                list[i]=enlarged;
                if (pair.Key!=Role.Door && (builtIn||pair.Key<Role.Cup||source.blocks.Exists(b=>b.houseFinish!=0)))
                    finishes.Add(enlarged,FurnitureFinish.Build(enlarged));
                if (pair.Key==Role.Door)
                {
                    var gate=ScaleModel(source,HouseFurniture.GateWidth,HouseFurniture.GateHeight);
                    generated.Add(gate);
                    gateModels.Add(enlarged,gate);
                }
            }
        }
        compositions=new EstateCompositions(choices);
        privyDoor=BoardDoor(library,true);cellarDoor=BoardDoor(library,false);
        // Из штатных «Запасов» для погреба подходят бочка, кадка, ящик лука,
        // дубовый бочонок и корзина капусты. Муку и комбикорм держим в сухости.
        cellarStores=choices[Role.Pantry].FindAll(m=>m.houseVariant is 0 or 1 or 4 or 6 or 7);
    }

    internal BlockModel Gate(BlockModel door) => gateModels[door];

    // Модели редактора остаются в исходном размере. Масштабируем границы
    // кубов один раз на каталог, чтобы соседние детали не расходились на швах.
    static BlockModel ScaleModel(BlockModel source,int width=HouseLayout.DoorWidth,int height=HouseLayout.DoorHeight)
    {
        var result=UnityEngine.Object.Instantiate(source);
        result.name=source.name;
        result.blocks.Clear();
        bool door=source.houseRole==Role.Door;
        Vector3Int origin=Vector3Int.RoundToInt(source.blocks[0].min);
        foreach (var b in source.blocks) origin=Vector3Int.Min(origin,Vector3Int.RoundToInt(b.min));
        var original=HouseFurniture.Limit(Role.Door);
        Vector3Int Corner(Vector3Int p) => door
            ? new Vector3Int((p.x*width+original.x/2)/original.x,
                (p.y*height+original.y/2)/original.y,p.z)
            : source.furnishing.worldGrid&&source.houseRole>=Role.Cup?p:new Vector3Int(HouseLayout.Size(p.x),HouseLayout.Size(p.y),HouseLayout.Size(p.z));
        foreach (var block in source.blocks)
        {
            var p=Vector3Int.RoundToInt(block.min)-origin;
            var a=Corner(p);
            var b=Corner(p+Vector3Int.one);
            var copy=block;
            if(door)copy.houseFinish=(byte)FurnitureFinish.Source(source,block,original);
            for (int z=a.z;z<b.z;z++)
            for (int y=a.y;y<b.y;y++)
            for (int x=a.x;x<b.x;x++)
            {
                copy.min=new Vector3(x,y,z);
                result.blocks.Add(copy);
            }
        }
        if (door)
        {
            var scale=new Vector3((float)width/original.x,(float)height/original.y,1);
            result.door.pivot=Vector3.Scale(source.door.pivot,scale);
            result.door.lockPoint=Vector3.Scale(source.door.lockPoint,scale);
        }
        return result;
    }

    static bool Valid(BlockModel model, MaterialLibrary library)
    {
        bool door=model.houseRole==Role.Door;
        if (model.library!=library || model.houseVariant<0 || model.blocks.Count==0 ||
            model.furnitureKind!=(door ? BlockModel.FurnitureKind.Door : BlockModel.FurnitureKind.None)) return false;
        Vector3Int size=HouseFurniture.Limit(model.houseRole);
        var occupied=new HashSet<Vector3Int>();
        Vector3Int min=Vector3Int.RoundToInt(model.blocks[0].min), max=min;
        foreach (var b in model.blocks)
        {
            var p=Vector3Int.RoundToInt(b.min);
            if (b.divisions!=1 || b.IsWedge || (Vector3)p!=b.min || !occupied.Add(p) ||
                b.materialId<=0 || b.materialId>=library.materials.Count || b.materialId>=255 ||
                library.materials[b.materialId].kind!=MatKind.Solid) return false;
            min=Vector3Int.Min(min,p); max=Vector3Int.Max(max,p);
        }
        var span=max-min+Vector3Int.one;
        if (span.x>size.x || span.y>size.y || span.z>size.z) return false;
        if (model.houseRole==Role.Stand && span!=size) return false;
        if (model.houseRole==Role.Heater && (span.x<4 || span.z<4)) return false;
        if (!door) return true;
        var d=model.door;
        return min==Vector3Int.zero && occupied.Count==size.x*size.y && d!=null && d.Valid &&
            d.axis==BlockModel.Direction.PositiveY && d.pivot.x==0 && d.pivot.z==.5f && Mathf.Abs(d.openAngle)>=85;
    }

    internal BlockModel CreateWicket(MaterialLibrary library)
    {
        var model=HouseFurniture.Wicket(library,wood,stone);
        generated.Add(model);
        return model;
    }

    internal BlockModel Pick(Role role, int seed, int slot)
    {
        var list=choices[role];
        var random=new SimRandom((uint)seed);
        random.Seed((int)role,slot);
        return list[random.Ri(list.Count)];
    }

    public void Dispose()
    {
        foreach (var model in generated)
            if (Application.isPlaying) UnityEngine.Object.Destroy(model);
            else UnityEngine.Object.DestroyImmediate(model);
        generated.Clear();
    }
}
