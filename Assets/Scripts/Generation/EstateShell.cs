using System;
using UnityEngine;
using Role=BlockModel.HouseRole;

internal sealed partial class EstatePlan
{
    internal bool Inside(int x,int z)
    {
        if(core.Contains(new Vector2Int(x,z)))return true;
        foreach(var room in rooms)
        {
            var r=room.rect;
            if(x>=r.x-Wall&&x<r.xMax+Wall&&z>=r.y-Wall&&z<r.yMax+Wall)return true;
        }
        return false;
    }
}

internal sealed partial class HousePlan
{
    internal HousePlan(HouseCatalog catalog,EstatePlan plan,Vector3Int center,int turns)
    {
        estate=plan;seed=plan.seed;this.center=center;this.turns=turns&3;
        condition=plan.condition;household=plan.household;layout=new HouseLayout(plan);
        pane=catalog.glass;
        (siding,trim,roofing)=Finishes(plan.masonry);
        X=plan.width/2;Z=plan.depth/2;
        halfX=(turns&1)==0?X:Z;halfZ=(turns&1)==0?Z:X;
        cells=new byte[plan.width*plan.depth*Layers];
        furnished=new System.Collections.BitArray(cells.Length);
        across=Rotate(Vector3Int.right,turns);
        int front=plan.Front.at.x-X;
        anchor=World(front-7,1,-Z);
        entry=World(front,1,-Z-EntryDistance);
        if(condition==Condition.Vacant)return;
        Structure(catalog);
        if(!HasRoof)return;
        door=catalog.Pick(Role.Door,seed,0);
        foreach(var o in plan.openings)Cut(o,catalog);
        Furnish(catalog,out bed,out var gatheringPoint);
        gatheringTable=gatheringPoint;
        Weather(catalog);
    }

    void Structure(HouseCatalog c)
    {
        var p=estate;
        int eave=p.levels*EstatePlan.Storey;
        for(int z=0;z<p.depth;z++)
        for(int x=0;x<p.width;x++){
            if(!p.Inside(x,z))continue;
            int k=Index(x-X,0,z-Z);
            var ground=p.At(x,z);
            bool outer=x<2||x>=p.width-2||z<2||z>=p.depth-2;
            cells[k]=ground==null||!HasRoof?c.stone:c.wood;
            if(!HasRoof){
                RuinColumn(c,x-X,z-Z,k,ground==null,p.Front.at.x-X);
                continue;
            }
            int top=p.Top(x,z);
            for(int f=0;f<p.levels;f++){
                int start=k+f*EstatePlan.Storey;
                bool wall=p.At(x,z,f)==null;
                if(wall){
                    bool bearing=outer||x==p.core.width-1||x==p.core.width-2;
                    byte mat=bearing&&p.masonry?c.stone:c.wood;
                    for(int y=1;y<=Ceiling;y++)cells[start+y]=mat;
                }
                cells[start+Ceiling]=c.wood;
                cells[start+Ceiling+1]=f+1<p.levels||wall||x%8==0?c.wood:c.dirt;
                if(wall&&f+1==p.levels){
                    int junction=top;
                    if(x==p.core.width-1&&x+1<p.width)junction=Math.Max(junction,p.Top(x+1,z));
                    if(z==p.core.height-1&&z+1<p.depth)junction=Math.Max(junction,p.Top(x,z+1));
                    for(int y=eave+1;y<junction;y++)cells[k+y]=c.wood;
                }
            }
            // Сплошная обрешётка с поперечными стропилами.
            if(x%9==0||z%9==0)cells[k+top-1]=c.wood;
            cells[k+top]=c.wood;cells[k+top+1]=c.stone;
        }
        if(!p.Double)return;
        var stairs=p.stairs;
        for(int x=stairs.x;x<stairs.xMax;x++)
        for(int z=stairs.y;z<stairs.yMax;z++){
            int i=Index(x-X,0,z-Z);
            int rise=(z-stairs.y)/2+1;
            cells[i+26]=cells[i+27]=0;
            for(int j=1;j<=rise;j++)cells[i+j]=c.wood;
        }
    }

    void Cut(EstatePlan.Opening o,HouseCatalog c)
    {
        int floor=o.a.floor*EstatePlan.Storey;
        var start=new Vector3Int(o.at.x-X,floor,o.at.y-Z);
        var right=new Vector3Int(o.Across.x,0,o.Across.y);
        var normal=new Vector3Int(o.normal.x,0,o.normal.y);
        Vector3Int LocalPoint(int dx,int dy,int t)=>start+right*dx+Vector3Int.up*dy+normal*t;
        Vector3Int WorldPoint(int dx,int dy,int t)=>center+Rotate(LocalPoint(dx,dy,t),turns);
        if(o.boarded&&!o.window){
            for(int y=1;y<=18;y++)for(int x=-6;x<=6;x++){
                var b=LocalPoint(x,y,0);
                cells[Index(b.x,b.y,b.z)]=y%4==0?c.stone:c.wood;
            }
            return;
        }
        int reach=o.window?5:6;
        for(int t=0;t<2;t++)
        for(int x=-reach;x<=reach;x++)
        for(int y=o.window?9:1;y<=(o.window?19:18);y++){
            var b=LocalPoint(x,y,t);
            bool frame=o.window&&t==1&&(x==0||y==15||o.boarded&&y%4<2);
            cells[Index(b.x,b.y,b.z)]=frame?c.wood:(byte)0;
        }
        if(o.window){
            if(o.boarded)return;
            for(int a=-5;a<=1;a+=6)
            for(int y=9;y<=16;y+=7){
                if(condition==Condition.Abandoned&&EstatePlan.Roll(estate.damage,o.id*37+y+a,3)!=0)continue;
                panes.Add(WindowPanes.Rect(WorldPoint(a,y,1),WorldPoint(a+4,y==9?14:19,1)));
            }
            if(condition<=Condition.Empty&&o.a.role!=Room.Store)
                curtains.Add((WorldPoint(0,20,0),Rotate(-normal,turns),o.a.role));
            return;
        }
        if(!o.leaf)return;
        var mount=WorldPoint(-7,1,1);
        var direction=Rotate(right,turns);
        // Угол петли требует свободного торца с внутренней стороны косяка.
        for(int y=1;y<=18;y++){
            var b=LocalPoint(-7,y,0);cells[Index(b.x,b.y,b.z)]=0;
        }
        if(o!=estate.Front)otherDoors.Add((mount,direction,door));
        items.Add(new Item(o.a.role,door,mount+direction,(turns+(o.normal.y>0?2:o.normal.x==0?0:o.normal.x>0?3:1))&3));
    }

    int EstateFinish(int x,int y,int z,byte id)
    {
        if((uint)y>=Layers||id==0||At(x,y,z)!=id)return 0;
        if(!HasRoof)return -(int)RuinFinish(x,y,z);
        int u=x+X,v=z+Z,top=estate.Top(u,v);
        if(y>0 && HasFlue(u,v))return -(int)(y==top+3?Finish.Umber:Finish.Brick);
        if(condition==Condition.Abandoned){
            if(estate.cause==EstatePlan.Loss.Fire && y>=estate.levels*EstatePlan.Storey-6 &&
                FireDistance(u,v)<BurnSize+5)return -(int)(y>=top ? Finish.Patch : Finish.Tar);
            if(estate.cause is EstatePlan.Loss.Rot or EstatePlan.Loss.Sag && y<=6 && y>0 &&
                estate.At(u,v)==null)return -(int)(y%3==0 ? Finish.Umber : Finish.Dust);
            if(y==top+1 && estate.cause==EstatePlan.Loss.Patch && id==At(x,top,z))
                return -(int)Finish.Boards;
        }
        if(y>=top){
            if(y>top+1)return -(int)Finish.Brick;
            if(y==top)return -(int)trim;
            bool along=estate.roof is 1 or 7 or 8;
            int panel=along?v:u;
            if(panel%11==0 || estate.roof!=7&&
                (along?v==estate.core.height/2:u==estate.ridge&&estate.roof!=6))
                return -(int)Finish.Ridge;
            if(estate.renewed&&v<Z)return -(int)Finish.Zinc;
            float age=VoxelRenderer.Hash(u/11,estate.decor,v/15);
            return -(int)(condition==Condition.Abandoned&&age<.13f+estate.years*.025f?Finish.Oxide:age<.045f?Finish.Zinc:roofing);
        }
        if(y==0)return -(int)(estate.At(u,v)==null?Finish.PaverDark:Floor(x,z));
        if(estate.Double && estate.stairs.Contains(new Vector2Int(u,v)) && y<=EstatePlan.Storey)
            return -(int)(y==(v-estate.stairs.y)/2+1?Finish.Oak:Finish.Walnut);
        int f=y/EstatePlan.Storey,level=y%EstatePlan.Storey;
        if(level==0 || level==26)return -(int)Finish.Boards;
        if(f>=estate.levels)return -(int)Finish.Log;
        if(level<=21)foreach(var op in estate.openings){
            if(op.a.floor!=f)continue;
            int dx=u-op.at.x,dz=v-op.at.y;
            int normal=dx*op.normal.x+dz*op.normal.y;
            if(normal is <0 or >1)continue;
            int along=Math.Abs(dx*op.Across.x+dz*op.Across.y);
            if(!op.window && along<=7 && level<=19){
                if(op.boarded && along<=6 && level<=18)return -(int)(level%4==0?Finish.Ridge:Finish.Ash);
                if(along==7||level==19)return -(int)(op.b==null?trim:Finish.Oak);
            }
            if(op.window && op.b==null && normal==1 && along<=7 && level>=8)
                return -(int)(op.boarded?Finish.Ash:estate.renewed?Finish.Enamel:trim);
        }
        if(estate.At(u,v,f)!=null)return 0;
        int Side(int dx,int dz,int n){
            var adjacent=estate.At(u+dx,v+dz,f);
            Finish paint=adjacent!=null ? Interior(adjacent.role,dx==0?u:v,level):
                !estate.Inside(u+dx,v+dz)?Exterior(dx==0?u:v,level):Finish.Raw;
            return (int)paint<<(6*((n+turns)&3));
        }
        return Side(0,1,0)|Side(1,0,1)|Side(0,-1,2)|Side(-1,0,3);
    }
}
