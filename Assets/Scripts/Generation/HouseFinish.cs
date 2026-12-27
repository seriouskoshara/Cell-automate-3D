using System;
using UnityEngine;
using Role = BlockModel.HouseRole;

// В _Wear.w помещаются четыре шестибитных индекса (+Z,+X,-Z,-X).
// Отрицательное число задаёт одну отделку для всей детали. Ноль оставляет
// материал открытым, в том числе на свежем срезе стены.
internal enum Finish
{
    Raw, Blue, Sage, Teal, Ochre, Ash, Umber, Lime, Brick, Cream, Pine, Slate, Zinc,
    Oxide, Ridge, Paper, Stripe, Mint, Dado, Blush, Boards, Oak, Wine, Border, Tile, TileDark,
    Tar, Patch, Dust, Log, Sedge, Olive, Hay, Straw, Rut,
    Enamel, Linen, Quilt, Seam, Walnut, Brass, Upholstery, Velour, GlassBlue, CastIron,
    Fern, Moss, Meadow, GrassTip, Lawn, Paver, PaverLight, PaverDark, Signal,
    Brushed, Pressed, Trodden, TroddenShade
}

internal static class VillagePalette
{
    static readonly Vector4[] colors=new Vector4[64];
    static VillagePalette()
    {
        void Set(Finish finish,int rgb)
        {
            // Четвёртый канал палитры задаёт рисунок боковой грани.
            int pattern=finish switch
            {
                Finish.Blue or Finish.Sage or Finish.Teal or Finish.Ochre or Finish.Ash => 2,
                Finish.Log => 3, Finish.Brick => 4, _ => 1
            };
            colors[(int)finish]=new Vector4((rgb>>16)/255f,((rgb>>8)&255)/255f,(rgb&255)/255f,pattern);
        }
        Set(Finish.Blue,0x68a6bd); Set(Finish.Sage,0x8eaa78); Set(Finish.Teal,0x478d86);
        Set(Finish.Ochre,0xd4a462); Set(Finish.Ash,0x928879); Set(Finish.Umber,0x614738);
        Set(Finish.Lime,0xe3d8b8); Set(Finish.Brick,0xac5941); Set(Finish.Cream,0xfff1d2);
        Set(Finish.Pine,0x315e59); Set(Finish.Slate,0x78838b); Set(Finish.Zinc,0xa4a8a4);
        Set(Finish.Oxide,0x9e4e38); Set(Finish.Ridge,0x48545b); Set(Finish.Paper,0xe4c997);
        Set(Finish.Stripe,0xcba778); Set(Finish.Mint,0xb7d2be); Set(Finish.Dado,0x69948a);
        Set(Finish.Blush,0xd7b5a1); Set(Finish.Boards,0xa87850); Set(Finish.Oak,0x956644);
        Set(Finish.Wine,0x913a3c); Set(Finish.Border,0xd7a364); Set(Finish.Tile,0xd8c6a9);
        Set(Finish.TileDark,0x887567); Set(Finish.Tar,0x191c21); Set(Finish.Patch,0x303238);
        Set(Finish.Dust,0x756554); Set(Finish.Log,0x896548);
        Set(Finish.Sedge,0x476039); Set(Finish.Olive,0x84934a);
        Set(Finish.Hay,0x907b40); Set(Finish.Straw,0xc3a359);
        Set(Finish.Rut,0x71442b);
        Set(Finish.Enamel,0xe5e6d3); Set(Finish.Linen,0xf5dfb9);
        Set(Finish.Quilt,0x397874); Set(Finish.Seam,0x91baa4);
        Set(Finish.Walnut,0x53332a); Set(Finish.Brass,0xe6b361);
        Set(Finish.Upholstery,0x638d7b); Set(Finish.Velour,0x304f48);
        Set(Finish.GlassBlue,0x74a7b3); Set(Finish.CastIron,0x292c33);
        Set(Finish.Fern,0x547542); Set(Finish.Moss,0x394d34);
        Set(Finish.Meadow,0x6a8b4e); Set(Finish.GrassTip,0x9ca652);
        Set(Finish.Lawn,0x405636);
        Set(Finish.Paver,0xa39e92); Set(Finish.PaverLight,0xb7b2a7); Set(Finish.PaverDark,0x88877f);
        Set(Finish.Signal,0xffc635);
        Set(Finish.Brushed,0x485a36); Set(Finish.Pressed,0x5c6637); Set(Finish.Trodden,0x75753f);
        Set(Finish.TroddenShade,0x696e3c);
    }
    internal static void Bind() => Shader.SetGlobalVectorArray("_VillagePalette",colors);
    internal static Color32 Color(Finish f)
    {
        var tint=colors[(int)f];
        return new Color(tint.x,tint.y,tint.z);
    }
}

// Рисунок в локальной сетке уже увеличенной модели. Одна таблица на
// вариант для всех домов, без изменения материала и массы клеток.
internal static class FurnitureFinish
{
    internal static Finish[,,] Build(BlockModel model)
    {
        var size=Vector3Int.zero;
        foreach (var b in model.blocks)
            size=Vector3Int.Max(size,Vector3Int.RoundToInt(b.min)+Vector3Int.one);
        var paint=new Finish[size.x,size.y,size.z];
        foreach (var b in model.blocks)
        {
            var p=Vector3Int.RoundToInt(b.min);
            paint[p.x,p.y,p.z]=Part(model.houseRole,p.x,p.y,p.z,size.x,size.z);
        }
        return paint;
    }

    static Finish Part(Role role,int x,int y,int z,int width,int depth)
    {
        int edge=Math.Min(Math.Min(x,width-1-x),Math.Min(z,depth-1-z));
        switch(role)
        {
            case Role.Bed:
                if(y<3 || x<2 || x>=width-2) return Finish.Walnut;
                if(x<6) return y>=5 ? Finish.Cream : Finish.Linen;
                if(x==7) return Finish.Border;
                return x==6 || x==width-5 ? Finish.Seam : Finish.Quilt;
            case Role.Sofa:
                if(y<3 || x<2 || x>=width-1) return Finish.Walnut;
                if(z<2 || (x-2)%4==3) return Finish.Velour;
                return x<5 && z<5 ? Finish.Ochre : Finish.Upholstery;
            case Role.Table:
                if(y<6) return Finish.Walnut;
                return edge==1 ? Finish.Brick : Finish.Linen;
            case Role.Stool: return y<3 || edge==0 ? Finish.Walnut : Finish.Ochre;
            case Role.Fridge:
                if(z<6) return edge==0 ? Finish.Mint : Finish.Enamel;
                return y<10 ? Finish.Brass : z==6 ? Finish.Ridge : Finish.Seam;
            case Role.Cupboard:
                if(z>=6) return y<10 ? Finish.Brass : Finish.Velour;
                return edge==0 ? Finish.Dado : Finish.Seam;
            case Role.Stove:
                if(z>=8 || y>=6) return Finish.CastIron;
                return y==5 && (x==1 || x==2 || x==4 || x==5) &&
                    (z==1 || z==2 || z==4 || z==5) ? Finish.Patch : Finish.Enamel;
            case Role.Heater: return z>=8 ? Finish.CastIron : y<2 ? Finish.Brick : Finish.Lime;
            case Role.TV:
                if(z>=3) return x<6 ? Finish.GlassBlue : Finish.Brass;
                return z==1 && x%2==1 ? Finish.Tar : Finish.CastIron;
            case Role.Stand: return y<5 || edge==0 ? Finish.Walnut : Finish.Oak;
            case Role.Chest:
                if(x==2 || x==width-3) return Finish.CastIron;
                return z==depth-1 && Math.Abs(2*x-width+1)<3 ? Finish.Brass : Finish.Oak;
            case Role.Crate: return edge==0 || x==z || width-x-1==z ? Finish.Umber : Finish.Boards;
            default: return Finish.Raw;
        }
    }
}

internal sealed partial class HousePlan
{
    readonly Finish siding,trim,roofing;
    readonly Vector2Int chimney;
    readonly byte pane;
    readonly int pipeBase;

    (Finish,Finish,Finish) Finishes(bool masonry)
    {
        var rnd=new SimRandom((uint)seed);
        rnd.Seed(82,0);
        var paint=masonry ? (rnd.Ri(3)==0 ? Finish.Brick : Finish.Lime) : rnd.Ri(10) switch
        {
            <3=>Finish.Blue, <5=>Finish.Sage, <7=>Finish.Teal, 7=>Finish.Ochre,
            8=>condition==Condition.InUse ? Finish.Blue : Finish.Ash, _=>Finish.Log
        };
        var roof=rnd.Ri(8) switch { <4=>Finish.Slate, <6=>Finish.Oxide, 6=>Finish.Pine, _=>Finish.Zinc };
        return (paint,paint==Finish.Lime ? Finish.Pine : Finish.Cream,roof);
    }

    int Roof(int z) => 29+(Z-Math.Abs(z))*18/Z;

    Finish Sheet(int x,int z)
    {
        if (z==0 || Math.Abs(x)==X) return Finish.Ridge;
        int panel=(x+X)/11,row=(z+Z)/15;
        float patch=VoxelRenderer.Hash(panel,seed,row);
        if (condition==Condition.Abandoned && patch<.34f) return Finish.Oxide;
        if (patch<.065f) return Finish.Zinc;
        return (x+X)%11==0 ? Finish.Ridge : roofing;
    }

    Finish Floor(int x,int z)
    {
        int u=layout.U(x),v=layout.V(z);
        var l=layout.living;
        if (condition==Condition.InUse && l.Contains(new Vector2Int(u,v)))
        {
            int dx=Math.Abs(u-18),dz=Math.Abs(v-l.y-l.height/2);
            int edge=Math.Min(12-dx,6-dz);
            if (edge>=0) return edge==1 || dx+dz==2 ? Finish.Border : Finish.Wine;
        }
        if (layout.kitchen.Contains(new Vector2Int(u,v)) && (seed&4)!=0)
            return ((u/3+v/3)&1)==0 ? Finish.Tile : Finish.TileDark;
        return VoxelRenderer.Hash((u+v%3*9)/23,seed,v/2)<.45f ? Finish.Oak : Finish.Boards;
    }

    Finish Interior(Room room,int along,int y)
    {
        if (y==1) return Finish.Umber;
        if (y==Ceiling-1) return Finish.Cream;
        return room switch
        {
            Room.Kitchen=>y<=11 ? Finish.Dado : Finish.Mint,
            Room.Living=>along%5==0 ? Finish.Stripe : Finish.Paper,
            Room.Bedroom=>along%4==0 ? Finish.Paper : Finish.Blush,
            Room.Store=>Finish.Log,
            _=>y<=8 ? Finish.Oak : Finish.Lime
        };
    }

    Finish Exterior(int along,int y)
    {
        // Выцветание идёт пятнами, у земли доски темнеют и облезают раньше.
        float weather=Mathf.PerlinNoise((seed&1023)+along*.12f,y*.24f);
        float age=condition switch { Condition.Abandoned=>.58f, Condition.Empty=>.37f, _=>.17f };
        if (weather<age+(y<4 ? .14f : 0))
            return siding switch { Finish.Lime=>Finish.Brick, Finish.Brick=>Finish.Umber, _=>Finish.Ash };
        return siding;
    }

    internal int DetailFinish(int x,int height,int z,byte id,byte wood,byte rock)
    {
        if (id==wood && (height==8 || height==22 || height==23) &&
            WindowLedge(x,z,out int crown) && height<=crown) return -(int)trim;
        if (height>=25 && Porch(x,z,out int canopy))
        {
            if (height==canopy && id==rock) return -(int)Finish.Pine;
            if (height==canopy-1 && id==wood) return -(int)trim;
        }
        return 0;
    }

    internal int Coating(int x,int y,int z,byte id)
    {
        if ((uint)y>=Height || !HasRoof || Math.Abs(x)>X || Math.Abs(z)>Z ||
            id==0 || id==pane || At(x,y,z)!=id) return 0;
        bool end=Math.Abs(x)==X, front=Math.Abs(z)==Z;
        bool outer=WallDepth(x,z)<layout.shell;
        if (y==0) return outer ? 0 : -(int)Floor(x,z);
        if (y>=pipeBase && (uint)(x-chimney.x)<3 && (uint)(z-chimney.y)<3)
            return -(int)(y==Height-1 ? Finish.Umber : Finish.Brick);
        if (y>=29)
        {
            int roof=Roof(z);
            if (y==roof+1) return -(int)Sheet(x,z);
            if (y==roof) return end || front ? -(int)trim : 0;
            if (!outer && y<roof) return 0;
            if (!end || y>roof) return 0;
        }
        if (y>=Ceiling && y<29) return end || front ? -(int)(y==Ceiling ? Finish.Umber : trim) : 0;

        int u=layout.U(x),v=layout.V(z);
        if (outer)
        {
            int w=Math.Abs(layout.WindowOffset(u,v));
            bool frame=w<=6 && y>=8 && y<=20 || w<=8 && y==22 || w<=3 && y==23 || w<=7 && y==21;
            bool jamb=v<0 && Math.Abs(u-layout.axis)<=HouseLayout.DoorHalf+1 && y<=HouseLayout.DoorHeight+1;
            if (frame || jamb || end && front) return -(int)trim;
        }
        else if (!layout.Partition(u,v,out bool opening)) return 0;
        else if (opening && y==HouseLayout.DoorHeight+1) return -(int)Finish.Oak;

        int Face(int dx,int dz,int side)
        {
            int a=x+dx,b=z+dz,along=dx==0 ? x+X : z+Z;
            Finish f;
            if (Math.Abs(a)>X || Math.Abs(b)>Z) f=Exterior(along,y);
            else if (y<Ceiling && layout.At(a,b) is Room room) f=Interior(room,along,y);
            else if (!outer && y<=HouseLayout.DoorHeight &&
                layout.Partition(layout.U(a),layout.V(b),out bool jamb) && jamb) f=Finish.Oak;
            else return 0;
            return (int)f << (6*((side+turns)&3));
        }
        return Face(0,1,0) | Face(1,0,1) | Face(0,-1,2) | Face(-1,0,3);
    }
}

internal sealed partial class VillagePlan
{
    internal int FinishAt(int x,int y,int z,byte id)
    {
        if (id==grass) return GrassFinish(x,z);
        if ((id==dirt || id==clay) && y>=Ground-4 && y<=Ground+4 && InRut(x,z))
            return -(int)Finish.Rut;
        if (y<Ground || y>=Ground+HousePlan.Height) return 0;
        if (id==asphalt && y==HighwayY && lanes[0].Edge(x,z)<=0)
        {
            // Следы шин следуют полосам даже на изгибе. Ремонт местами
            // перекрывает сразу обе колеи одной полосы.
            float position=(x-MainX(z))*(laneCount*.5f)/(lanes[0].half[z]-1);
            int lane=Mathf.FloorToInt(position);
            float across=position-lane;
            int section=z/53;
            float patch=VoxelRenderer.Hash(lane,seed,section);
            if (patch<.18f && z%53>=8 && z%53<29 && across>.11f && across<.89f)
                return -(int)Finish.Patch;
            return Math.Abs(Math.Abs(across-.5f)-.27f)<.065f ? -(int)Finish.Tar : 0;
        }
        if (id==paint && StationAt(x,z)) return -(int)Finish.Signal;
        if (id!=wood && id!=rock && id!=dirt) return 0;
        if (id==dirt && y<=Ground) return 0;
        int dx=x-FarmX,dz=z-FarmZ;
        if (StopAt(dx,dz) && y>Ground && id==rock)
            return -(int)(y>Ground+24 ? Finish.Blue : Finish.Zinc);
        if (BarnAt(dx,dz) && y>Ground)
        {
            int shed=(dz-98)/150;
            if (id==wood) return -(int)Finish.Umber;
            if (y>Ground+30) return -(int)(shed==1 ? Finish.Oxide : Finish.Slate);
            if (y<=Ground+5) return -(int)Finish.Ridge;
            return -(int)(shed==0 ? Finish.Lime : Finish.Brick);
        }
        int distance=int.MaxValue;
        var plot=FindPlot(x,z,ref distance,out int street);
        if (plot==null) return 0;
        int s=plot.lane.S(x,z), v=street-plot.lane.front;
        if (v>=0 && y==Ground && !plot.house.Contains(x,z))
        {
            var footing=plot.SurfaceAt(s-plot.start,v);
            int row=v+plot.Offset(s);
            if (id==wood && footing==Footing.Board)
                return -(int)((row&1)==0 ? Finish.Log : Finish.Umber);
            if (id==rock && footing==Footing.Slab)
            {
                int course=(row-plot.firstBoard)/3;
                return -(int)(course==0 ? Finish.PaverDark : course==1 ? Finish.Paver : Finish.PaverLight);
            }
        }
        if (v<0)
        {
            if(id!=wood || plot.farm==null || plot.farm.lot>=yards.Count) return 0;
            var place=yards[plot.farm.lot].place;
            return place==null?0:-(int)place.FurnitureFinishAt(x,y,z);
        }
        var h=plot.house;
        if (h.Contains(x,z))
        {
            var p=h.Local(new Vector3Int(x,y,z));
            return h.Coating(p.x,p.y,p.z,id);
        }
        int height=y-Ground;
        if (id==dirt) return 0;
        int detail=h.DetailFinish(x,height,z,id,wood,rock);
        if (detail!=0) return detail;
        if (!plot.wire && id==wood && height>=1 && height<=ChainLink.PostHeight)
        {
            int back=plot.Back(s)-v;
            if (v==0 || back==0 || s==plot.start || s==plot.end-1 && v>plot.sharedDepth ||
                (height==3 || height==9) && (v<=2 || back<=2))
                return -(int)plot.fencePaint;
        }
        if (h.condition==HousePlan.Condition.Vacant) return 0;
        var local=plot.Local(x,z);
        if (plot.StockClear(local.x,local.y) && height>0)
        {
            if(id==rock) return -(int)((h.seed&1)==0 ? Finish.Slate : Finish.Oxide);
            if(id==wood) return -(int)(local.x%5==0 ? Finish.Umber : Finish.Ash);
        }
        if (plot.shed.Contains(local) || plot.bath.Contains(local))
        {
            if (plot.bath.Contains(local) && id==wood)
                return -(int)Finish.Log;
            if (height>=24 && id==rock) return -(int)((h.seed&4)==0 ? Finish.Slate : Finish.Oxide);
            if (height>0 && id==wood) return -(int)(local.x%6==0 ? Finish.Umber : Finish.Ash);
        }
        return 0;
    }
}
