using System;
using UnityEngine;
using Role = BlockModel.HouseRole;

// В _Wear.w помещаются четыре шестибитных индекса (+Z,+X,-Z,-X).
// Отрицательное число задаёт одну отделку для всей детали. Ноль оставляет
// материал открытым, в том числе на свежем срезе стены.
internal enum Finish
{
    Raw, Blue, Sage, Teal, Ochre, Ash, Umber, Lime, Brick, Cream, Pine, Slate, Zinc,
    Oxide, Ridge, Paper, Stripe, Mint, Dado, Blush, Boards, Oak, Wine, Border, FloorPaint, FloorShade,
    Tar, Patch, Dust, Log, Sedge, Olive, Hay, Straw, Rut,
    Enamel, Linen, Quilt, Seam, Walnut, Brass, Upholstery, Velour, GlassBlue, CastIron,
    Fern, Moss, Meadow, GrassTip, Lawn, Paver, PaverLight, PaverDark, Signal,
    Brushed, Pressed, Trodden, TroddenShade, Linoleum, LinoleumSeam, FloorWear, Tire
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
        Set(Finish.Wine,0x913a3c); Set(Finish.Border,0xd7a364); Set(Finish.FloorPaint,0x844934);
        Set(Finish.FloorShade,0x78422f); Set(Finish.Tar,0x191c21); Set(Finish.Patch,0x292c32);
        Set(Finish.Tire,0x303238);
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
        Set(Finish.Linoleum,0xa18b69); Set(Finish.LinoleumSeam,0x988361); Set(Finish.FloorWear,0x985e41);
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
    // У исходных образцов сетка мельче, чем у мебели после установки.
    // Для предпросмотра берём середину соответствующего участка рисунка.
    internal static Finish Source(BlockModel model,BlockModel.Block block,Vector3Int size)
    {
        if(block.houseFinish is >0 and <64)return (Finish)block.houseFinish;
        if(model.houseRole is Role.None or >=Role.Cup)return Finish.Raw;
        var p=Vector3Int.FloorToInt(block.min);
        if(model.houseRole==Role.Door){
            if(p.x==7&&p.y==6)return Finish.Brass;
            if(p.x==0&&p.y is 2 or 11)return Finish.CastIron;
            bool green=(model.houseVariant&1)==0;
            if(p.x is 0 or 8 || p.y is 0 or 13 or 3 or 10 || p.x==4)
                return green?Finish.Pine:Finish.Walnut;
            return green?Finish.Quilt:p.x%2==0?Finish.Oak:Finish.Boards;
        }
        int Mid(int n)=>(HouseLayout.Size(n)+HouseLayout.Size(n+1))/2;
        return Part(model.houseRole,Mid(p.x),Mid(p.y),Mid(p.z),HouseLayout.Size(size.x),HouseLayout.Size(size.z));
    }

    internal static Vector3Int SourceSize(BlockModel model) =>
        model.houseRole is >Role.Door and <Role.Cup?HousePlan.Dimensions(model):Vector3Int.zero;

    internal static Finish[,,] Build(BlockModel model)
    {
        var size=HousePlan.Dimensions(model);
        var paint=new Finish[size.x,size.y,size.z];
        foreach (var b in model.blocks)
        {
            var p=Vector3Int.RoundToInt(b.min);
            paint[p.x,p.y,p.z]=b.houseFinish is >0 and <64 ? (Finish)b.houseFinish :
                Part(model.houseRole,p.x,p.y,p.z,size.x,size.z);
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
        var rnd=new SimRandom((uint)(estate?.decor??seed));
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
        var room=estate?.At(u,v);
        var role=room?.role??(estate==null?layout.At(x,z):null);
        int color=estate?.decor??seed;
        if (condition==Condition.InUse && role==Room.Living && (color&3)!=0)
        {
            var l=room?.rect??layout.living;
            int dx=Math.Abs(u-l.x-l.width/2),dz=Math.Abs(v-l.y-l.height/2);
            int edge=Math.Min(12-dx,6-dz);
            if (edge>=0) return edge==1 || dx+dz==2 ? Finish.Border : Finish.Wine;
        }
        // Половицы идут во всю комнату. Краска стёрта вдоль прохода, по краям сохранилась.
        if (role==Room.Kitchen)
        {
            var r=room?.rect??layout.kitchen;
            int along=u-r.x,across=v-r.y;
            if(estate?.linoleum==true)
                return along==r.width/2 ? Finish.LinoleumSeam : Finish.Linoleum;
            int board=(across+across/3)/2;
            float grain=VoxelRenderer.Hash(board,color,1);
            int wear=Math.Abs(across-r.height/2);
            if(wear<2+(int)(grain*4) && along>3 && along<r.width-4 &&
                VoxelRenderer.Hash((along+board%5)/9,color,board)<.57f)
                return Finish.FloorWear;
            return grain<.36f ? Finish.FloorShade : Finish.FloorPaint;
        }
        return VoxelRenderer.Hash((u+v%3*9)/23,color,v/2)<.45f ? Finish.Oak : Finish.Boards;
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
        if(height==0 && id==wood && Porch(x,z,out _))
            return -(int)((Local(new Vector3Int(x,center.y,z)).z&3)==0?Finish.Oak:Finish.Boards);
        if (id==wood && (height==8 || height==22 || height==23) &&
            WindowLedge(x,z,out int crown) && height<=crown) return -(int)trim;
        if (height>=24 && Porch(x,z,out int canopy))
        {
            if (height==canopy && id==rock) return -(int)Finish.Pine;
            if (height==canopy-1 && id==wood) return -(int)trim;
        }
        return 0;
    }

    internal int Coating(int x,int y,int z,byte id)
    {
        if(estate!=null)return EstateFinish(x,y,z,id);
        if ((uint)y>=Height || Math.Abs(x)>X || Math.Abs(z)>Z ||
            id==0 || id==pane || At(x,y,z)!=id) return 0;
        if (!HasRoof) return -(int)RuinFinish(x,y,z);
        bool end=Math.Abs(x)==X, front=Math.Abs(z)==Z;
        bool outer=WallDepth(x,z)<layout.shell;
        if (y==0) return -(int)(outer?Finish.PaverDark:Floor(x,z));
        if (y>=pipeBase && (uint)(x-chimney.x)<3 && (uint)(z-chimney.y)<3)
            return -(int)(y==Height-1 ? Finish.Umber : Finish.Brick);
        if (y>=29)
        {
            int roof=Roof(z);
            if (y==roof+1) return -(int)Sheet(x,z);
            if (y==roof) return -(int)(end || front ? trim : Finish.Boards);
            if (!outer && y<roof) return 0;
            if (!end || y>roof) return 0;
        }
        if (y>=Ceiling && y<29) return -(int)(end || front ? (y==Ceiling ? Finish.Umber : trim) : Finish.Boards);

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
    // Только для рендера. Отрицательные коды содержат один цвет в шести
    // младших битах, следующий бит отличает ограду от такой же краски дома.
    internal const int FenceFlag=64;
    internal int FinishAt(int x,int y,int z,byte id,bool markFence=false)
    {
        if (id==grass) return GrassFinish(x,z);
        if (id!=wood && id!=rock && id!=steel && id!=paint && id!=dirt && id!=clay &&
            id!=gravel && id!=asphalt && (!lines.enabled || id!=lines.poleId && id!=lines.insulatorId)) return 0;
        int ground=GroundAt(x,z);
        int height=y-ground;
        if (height>=0 && (id==wood || id==rock || id==steel))
        {
            int clearance=int.MaxValue;
            var common=CommonAt(x,z,ref clearance);
            if (common!=null)
            {
                var cell=new YardColumn(height,id);
                CommonColumn(common,x,z,ref cell);
                if (cell.finish!=Finish.Raw) return -(int)cell.finish;
            }
        }
        if ((id==dirt || id==clay) && height is >=-4 and <=4 && InRut(x,z))
            return -(int)Finish.Rut;
        if (id==wood && y<=WaterLine+2 && Pier(x,z))
            return -(int)(y<=WaterLine?Finish.Tar:y==WaterLine+1?Finish.Umber:
                PierOffset(z)%5==0?Finish.Ash:Finish.Oak);
        if ((id==rock||id==wood) && y<=HighwayY+6 && OnBridge(x,z))
        {
            if(id==wood && y>HighwayY+1)return -(int)(y==HighwayY+6?Finish.Cream:Finish.Teal);
            if(id==rock)return -(int)(y>HighwayY?Finish.PaverLight:y>=HighwayY-1?Finish.Paver:
                y<=WaterLine?Finish.Ridge:Finish.PaverDark);
        }
        if (height>=EstatePlan.Storey*2+EstatePlan.RoofSpace || height< -CellarDepth) return 0;
        if (id==asphalt && y==(OnBridge(x,z)?HighwayY:ground+(HighwayY-Ground)) && lanes[0].Edge(x,z)<=0)
        {
            return AsphaltWear(x,z) switch
            {
                Wear.Wheel => -(int)Finish.Tire,
                Wear.Patch => -(int)Finish.Patch,
                Wear.Seam => -(int)Finish.Tar,
                _ => 0
            };
        }
        if (id==gravel && height==HighwayY-Ground-1 && lanes[0].Edge(x,z)<0 && AsphaltWear(x,z)==Wear.Hole)
            return -(int)Finish.Dust;
        if (lines.enabled && (id==steel || id==paint || id==lines.poleId || id==lines.insulatorId && height>0 ||
            id==rock && StationAt(x,z)))
        {
            var power=PowerFinish(x,y,z,id);
            if(power!=Finish.Raw)return -(int)power;
        }
        if (id!=wood && id!=rock && id!=dirt && id!=steel && id!=paint) return 0;
        if (id==dirt && height<=0) return 0;
        int dx=x-FarmX,dz=z-FarmZ;
        if (id==rock && height==0 && FarmDrive(dx,dz))
        {
            // Сборные плиты со швами на подъезде к воротам фермы.
            int row=(dz+10)%150, column=dx-44;
            if (column%15==0 || row%9==0) return -(int)Finish.Slate;
            return -(int)(VoxelRenderer.Hash(column/15,seed,(dz+10)/150*18+row/9)<.35f
                ? Finish.Paver : Finish.PaverDark);
        }
        if (StopAt(dx,dz) && height>=0)
        {
            if(id==rock)return -(int)(height==0?Finish.Paver:height>24 ? Finish.Blue : Finish.Zinc);
            if(id==wood)return -(int)(dx<64 && dz>47 && dz<72 ? height==5?Finish.Oak:Finish.Walnut : Finish.Pine);
        }
        if (BarnAt(dx,dz) && height>=0 && (id==wood || id==rock))
        {
            if(height==0)return -(int)Finish.PaverDark;
            int shed=(dz-98)/150;
            if (id==wood) return -(int)Finish.Umber;
            if (height>30) return -(int)(shed==1 ? Finish.Oxide : Finish.Slate);
            if (height<=5) return -(int)Finish.Ridge;
            return -(int)(shed==0 ? Finish.Lime : Finish.Brick);
        }
        int distance=int.MaxValue;
        var plot=FindPlot(x,z,ref distance,out int street);
        if (plot==null) return 0;
        int s=plot.lane.S(x,z), v=street-plot.lane.front;
        if (id==wood && height==0 && plot.AtSill(x,z))return -(int)Finish.Umber;
        if (v>=0 && height==0 && !plot.house.Contains(x,z))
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
            if(id!=(height==0?rock:wood) || plot.farm==null || plot.farm.lot>=yards.Count) return 0;
            var place=yards[plot.farm.lot].place;
            return place==null?0:-(int)place.FurnitureFinishAt(x,y,z);
        }
        var h=plot.house;
        if (h.condition!=HousePlan.Condition.Vacant && h.Contains(x,z))
        {
            var p=h.Local(new Vector3Int(x,y,z));
            return h.Coating(p.x,p.y,p.z,id);
        }
        var local=plot.Local(x,z);
        var yard=new YardColumn(height,id);
        if(data.controlStreet && height is >0 and <=11 && ControlDetail(plot,local.x,local.y,v,ref yard))
            return -(int)yard.finish;
        if(plot.buildings.Count>0 && plot.Services(local,ref yard,this))
            return -(int)yard.finish;
        if(height<0 || id==dirt || id==paint)return 0;
        if(id==steel){
            var post=new Vector3Int(x,ground,z);
            if(plot.wire && plot.netPosts.Contains(post) &&
                (height<=ChainLink.PostHeight || extendedPosts.TryGetValue(post,out int top) && height<=top))
                return -((int)Finish.Zinc | (markFence?FenceFlag:0));
            return 0;
        }
        int detail=h.DetailFinish(x,height,z,id,wood,rock);
        if (detail!=0) return detail;
        if (!plot.wire && id==wood && height>=1 && height<=ChainLink.PostHeight)
        {
            int back=plot.Back(s)-v;
            if (v==0 || back==0 || s==plot.start || s==plot.end-1 && v>plot.sharedDepth ||
                (height==3 || height==9) && (v<=2 || back<=2))
                return -((int)plot.fencePaint | (markFence?FenceFlag:0));
        }
        if (plot.blocked && plot.Opening(s) && v is >=3 and <=5 && id==wood)
            return -(int)(height%3==0?Finish.Ash:Finish.Log);
        if (h.condition==HousePlan.Condition.Vacant)
            return height==0 && id==rock && plot.foundation.Contains(local)?-(int)Finish.PaverDark:0;
        if (plot.StockClear(local.x,local.y) && height>0)
        {
            if(id==rock) return -(int)((h.seed&1)==0 ? Finish.Slate : Finish.Oxide);
            if(id==wood) return -(int)(local.x%5==0 ? Finish.Umber : Finish.Ash);
        }
        if (plot.shed.Contains(local) || plot.bath.Contains(local))
        {
            if (plot.bath.Contains(local) && id==wood)
                return -(int)Finish.Log;
            if (plot.bath.Contains(local) && id==rock && (height is >0 and <=12 ||
                local.x==plot.bath.xMax-8 && local.y==plot.bath.yMax-9))return -(int)Finish.Brick;
            if (height>=24 && id==rock) return -(int)((h.seed&4)==0 ? Finish.Slate : Finish.Oxide);
            if (plot.workshop && h.estate==null && id==rock && height>0)
                return -(int)(height==11?Finish.Zinc:Finish.CastIron);
            if (height>0 && id==wood) return -(int)(local.x%6==0 ? Finish.Umber : Finish.Ash);
        }
        if (plot.pile.Contains(local) && id==wood && height is >=1 and <=10){
            int row=(local.y-plot.pile.yMin)%8;
            if(row is 0 or 7)return -(int)((local.x+height)%3==0?Finish.Ochre:Finish.Boards);
            return -(int)(height%3==0?Finish.Umber:Finish.Log);
        }
        int wx=Math.Abs(local.x-plot.well.x),wz=Math.Abs(local.y-plot.well.y);
        if(Math.Max(wx,wz)<=8 && height>0){
            if(id==rock && height<=6)return -(int)(height==6?Finish.PaverLight:Finish.Paver);
            if(id==wood && height>=20-wz/2 && h.condition<HousePlan.Condition.Abandoned)
                return -(int)(wz==0?Finish.Ridge:height==21-wz/2?Finish.Pine:Finish.Oak);
            if(id==wood && wz==0)return -(int)(height==12?Finish.Walnut:Finish.Boards);
        }
        return 0;
    }
}
