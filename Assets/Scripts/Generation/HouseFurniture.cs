using System;
using System.Collections.Generic;
using UnityEngine;
using Role = BlockModel.HouseRole;

// Первые варианты можно сохранить как обычные BlockModel и доработать в редакторе.
public static class HouseFurniture
{
    internal static Vector3Int Limit(Role role) => role switch
    {
        Role.Door => new Vector3Int(9,14,1),
        Role.Stove or Role.Fridge => new Vector3Int(5,12,8),
        Role.TV => new Vector3Int(5,5,3),
        Role.Stand => new Vector3Int(7,4,4),
        Role.Crate => new Vector3Int(5,4,4),
        Role.Heater => new Vector3Int(6,12,6),
        Role.Stool => new Vector3Int(3,3,3),
        _ => new Vector3Int(10,12,8)
    };

    public static string Hint(Role role)
    {
        var s = Limit(role);
        if (role==Role.Stand) return "Тумба под телевизор 7 × 4 × 4. Целые кубы, фасад к +Z.";
        return role == Role.Door
            ? "Полотно 9 × 14 × 1 от (0, 0, 0). Петля +Y на левом краю, Z = 0,5."
            : $"До {s.x} × {s.y} × {s.z} клеток. Целые кубы, фасад к +Z. У вариантов одной роли разные номера.";
    }

    public static BlockModel Create(MaterialLibrary library, Role role, int variant)
    {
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
        switch (role)
        {
            case Role.Door:
                model.furnitureKind = BlockModel.FurnitureKind.Door;
                model.doorConfigured = true;
                model.door.pivot = new Vector3(0,7,.5f);
                model.door.openAngle = 95;
                for (int y=0;y<14;y++)
                for (int x=0;x<9;x++)
                    Box(x,y,0,1,1,1, x==7 && y==6 || (x==0 && (y==2 || y==11)) ? stone :
                        v==1 && (y==3 || y==10) ? dirt : wood);
                break;
            case Role.Table:
            case Role.Stool:
                int w = role==Role.Stool ? 3 : 7+v, d = role==Role.Stool ? 3 : 5;
                int h = role==Role.Stool ? 2 : 3;
                for (int i=0;i<4;i++) Box((i%2)*(w-1),0,(i/2)*(d-1),1,h,1,wood);
                Box(0,h,0,w,1,d,v==0 ? wood : dirt);
                break;
            case Role.Bed:
            case Role.Sofa:
                bool bed = role==Role.Bed;
                int width = bed ? 10 : 9+v, depth = bed ? 7+v : 4+v;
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
    internal readonly byte wood, stone, dirt;

    internal HouseCatalog(MaterialLibrary library, BlockModel[] models)
    {
        byte Solid(string name)
        {
            int id = library.materials.FindIndex(m => m.name==name && m.kind==MatKind.Solid);
            if (id<=0 || id>=255) throw new ArgumentException("Для деревни нужен материал " + name);
            return (byte)id;
        }
        wood=Solid("Wood"); stone=Solid("Stone"); dirt=Solid("Dirt");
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
        foreach (var pair in choices)
        {
            var list=pair.Value;
            if (list.Count==0)
            for (int i=0;i<2;i++)
            {
                var m=HouseFurniture.Create(library,pair.Key,i);
                generated.Add(m);
                list.Add(m);
            }
            list.Sort((a,b)=>a.houseVariant.CompareTo(b.houseVariant));
        }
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
        return min==Vector3Int.zero && occupied.Count==size.x*size.y && d!=null &&
            d.axis==BlockModel.Direction.PositiveY && d.pivot.x==0 && d.pivot.z==.5f && Mathf.Abs(d.openAngle)>=85;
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
