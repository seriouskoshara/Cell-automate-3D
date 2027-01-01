using System.Collections.Generic;
using UnityEngine;
using K=VillagePlan.ServiceKind;

// Геометрия берётся из того же плана, что и у колонок. Все расстояния
// до Add заданы в клетках. Начало каждого прямоугольника — угол, не центр.
internal sealed partial class HousePlan
{
    internal Finish FacadePaint=>siding;
    internal Finish FramePaint=>trim;
    internal Finish RoofPaint=>roofing;
    internal List<RectInt> RoofFlues=>flues;
    internal Vector2Int StovePipe=>chimney;
}

internal sealed partial class VillagePlan
{
    internal (RectInt shed,RectInt bath,List<ServiceLot> other) Outbuildings(int index)
    {
        var p=plots[index];
        return (p.shed,p.bath,p.buildings);
    }

    internal Vector3Int HorizonYardPoint(int index,int x,int z)=>YardPoint(plots[index],new Vector2Int(x,z));
    internal (int left,int right,int last,bool net,Finish paint) Boundary(int index)
    {
        var p=plots[index];
        return (p.Left,p.Right,p.landWidth-1,p.wire,p.fencePaint);
    }

    internal (int depthLeft,int depthRight,int shared,bool water,bool gapLeft,bool gapRight) PlotEdges(int index)
    {
        var p=plots[index];
        return (p.Back(p.start),p.Back(p.end-1),p.sharedDepth,p.waterPath,p.shareLeft,p.shareRight);
    }

    internal Vector3Int FencePost(int index,int u,bool rear)
    {
        var p=plots[index];
        int s=p.start+u;
        return rear ? p.lane.Point(s,p.lane.axis[s]+p.side*(p.lane.front+p.Back(s))) : p.Front(s);
    }
}

internal sealed partial class VillageHorizon
{
    const int Wall=1, Roof=2, Trim=3, Glass=4, Picket=5, Foliage=6, Post=7, Cable=8, Weathered=9;
    internal const int Net=18;
    static readonly Vector3 Up=Vector3.up;

    // Выбор внешней стороны нужен и у зеркальных дворов на другой стороне улицы.
    void Face(Vector3 a,Vector3 b,Vector3 c,Vector3 d,Vector3 normal,float value,int kind,Finish paint)
    {
        int i=positions.Count;
        Add(a,value,0,kind,paint); Add(b,value,0,kind,paint);
        Add(c,value,0,kind,paint); Add(d,value,0,kind,paint);
        if(Vector3.Dot(Vector3.Cross(b-a,d-a),normal)<0) Quad(i,i+3,i+2,i+1);
        else Quad(i,i+1,i+2,i+3);
    }

    void Block(Vector3 corner,Vector3 x,Vector3 z,float height,float value,Finish paint)
    {
        var y=Up*height;
        Face(corner,corner+x,corner+x+y,corner+y,-z,value,Trim,paint);
        Face(corner+z,corner+x+z,corner+x+z+y,corner+z+y,z,value,Trim,paint);
        Face(corner,corner+z,corner+z+y,corner+y,-x,value*.75f,Trim,paint);
        Face(corner+x,corner+x+z,corner+x+z+y,corner+x+y,x,value*.75f,Trim,paint);
        Face(corner+y,corner+y+x,corner+y+x+z,corner+y+z,Up,value*1.15f,Trim,paint);
    }

    void House(HousePlan h,bool outer)
    {
        var e=h.estate;
        Vector3 u=h.across,v=Vector3.Cross(u,Up);
        var start=(Vector3)h.World(-h.X,0,-h.Z)+(Vector3.right+Vector3.forward-u-v)*.5f;
        int w=e?.core.width??(h.X*2+1),d=e?.core.height??(h.Z*2+1);
        int eave=(e?.levels??1)*EstatePlan.Storey;
        var paint=h.FacadePaint;
        var wall=h.condition==HousePlan.Condition.Abandoned ? Weathered : Wall;
        var trim=h.FramePaint;
        var slate=e?.renewed==true ? Finish.Zinc : h.RoofPaint;
        // Особые коньки (двойной, вальмовый, ломаный) задаёт сам генератор.
        // Основной сруб, боковая пристройка и задний прируб имеют разные скаты.
        var (nx,nz)=e?.roof switch
        {
            2 or 3 => (6,6), 4 or 5 => (6,1), 6 => (4,1),
            7 => (1,1), 1 or 8 or null => (1,2), _ => (2,1)
        };
        ShellPart(0,0,w,d,nx,nz);
        if(e!=null && e.width>w)ShellPart(w,0,e.width,d,2,1);
        if(e!=null && e.depth>d)
        {
            foreach(var room in e.rooms)
                if(room.rect.yMax+EstatePlan.Wall>d && room.extension)
                    ShellPart(room.rect.xMin-EstatePlan.Wall,d,e.width,e.depth,1,1);
        }

        void ShellPart(int x0,int z0,int x1,int z1,int columns,int rows)
        {
            Vector3 Corner(int i,int j)
            {
                float x=x0+(x1-x0)*((float)i/columns),z=z0+(z1-z0)*((float)j/rows);
                int a=Mathf.Clamp((int)x,x0,x1-1),b=Mathf.Clamp((int)z,z0,z1-1);
                int y=e==null ? 31+(h.Z-Mathf.Abs(b-h.Z))*18/h.Z : e.Top(a,b)+2;
                return start+x*u+z*v+y*Up;
            }
            // Одна сетка вершин на все скаты. Карниз и фронтон имеют
            // идентичные верхние точки со скатом на всей длине стены.
            int first=positions.Count;
            for(int j=0;j<=rows;j++)
            for(int i=0;i<=columns;i++)Add(Corner(i,j),.71f,0,Roof,slate);
            int stride=columns+1;
            for(int j=0;j<rows;j++)
            for(int i=0;i<columns;i++)
            {
                int a=first+j*stride+i;
                Quad(a,a+stride,a+stride+1,a+1);
            }
            Vector3 At(int i,int j)=>positions[first+j*stride+i]/unit;
            for(int i=0;i<columns;i++)
            {
                Edge(At(i,0),At(i+1,0),-v);
                Edge(At(i,rows),At(i+1,rows),v);
            }
            for(int j=0;j<rows;j++)
            {
                Edge(At(0,j),At(0,j+1),-u);
                Edge(At(columns,j),At(columns,j+1),u);
            }
            void Edge(Vector3 a,Vector3 b,Vector3 normal)
            {
                var low=a;low.y=start.y;
                var end=b;end.y=start.y;
                float light=.48f+.1f*normal.z-.06f*normal.x;
                var top=low+Up*eave;
                var far=end+Up*eave;
                Face(low,end,far,top,normal,light,wall,paint);
                if(a.y>top.y || b.y>far.y)
                    Face(top,far,b,a,normal,.32f,Wall,Finish.Log);
                if(outer)return;
                var outwards=normal*.09f;
                Face(low+outwards,end+outwards,end+outwards+Up*2,low+outwards+Up*2,normal,.19f,Trim,Finish.PaverDark);
                var shoulder=low+Up*(eave-1)+outwards;
                var across=end-low;
                Face(shoulder,shoulder+across,shoulder+across+Up,shoulder+Up,normal,.17f,Trim,Finish.Walnut);
                // Выступ кромки крыши и видимая снизу подшивка.
                outwards=normal*.65f;
                Face(a,b,b+outwards,a+outwards,Up,.68f,Roof,slate);
                Face(a+outwards,b+outwards,b+outwards-Up,a+outwards-Up,normal,.35f,Trim,trim);
                Face(a-Up,b-Up,b+outwards-Up,a+outwards-Up,-Up,.13f,Trim,Finish.Umber);
            }
        }

        if(e!=null)
        {
            if(!outer)foreach(var flue in h.RoofFlues)
            {
                var p=start+u*flue.x+v*flue.y;
                float top=e.Top(flue.x+1,flue.y+1)+4;
                Block(p+Up*eave,3*u,3*v,top-eave-1,.35f,Finish.Brick);
                Block(p+Up*(top-1),3*u,3*v,1,.16f,Finish.Umber);
            }
            foreach(var o in e.openings)
            {
                if(o.b!=null)continue;
                var normal=o.normal.x*u+o.normal.y*v;
                var p=start+u*(o.at.x+.5f)+v*(o.at.y+.5f)+normal*1.5f+Up*(o.a.floor*EstatePlan.Storey);
                Opening(p,normal,o.window,o.boarded);
            }
        }
        else
        {
            if(!outer)Block((Vector3)h.World(h.StovePipe.x,eave,h.StovePipe.y)+(Vector3.right+Vector3.forward-u-v)*.5f,
                u*3,v*3,HousePlan.Height-eave,.3f,Finish.Brick);
            Opening(start+u*(h.layout.X(h.layout.axis)+h.X+.5f),-v,false,false);
            // У старой планировки за проём отвечает нулевое смещение от центра окна.
            void Pane(int x,int z,Vector3 normal)
            {
                if(h.layout.WindowOffset(h.layout.U(x),h.layout.V(z))!=0)return;
                var p=start+u*(h.X+x+.5f)+v*(h.Z+z+.5f)+normal*.5f;
                Opening(p,normal,true,false);
            }
            for(int x=-h.X+h.layout.shell;x<=h.X-h.layout.shell;x++)
            {
                Pane(x,-h.Z,-v);
                Pane(x,h.Z,v);
            }
            for(int z=-h.Z+h.layout.shell;z<=h.Z-h.layout.shell;z++)
            {
                Pane(-h.X,z,-u);
                Pane(h.X,z,u);
            }
        }

        void Opening(Vector3 p,Vector3 normal,bool window,bool boarded)
        {
            var right=Vector3.Cross(Up,normal);
            void Panel(float x0,float x1,float y0,float y1,float offset,float value,int kind,Finish finish)
            {
                var q=p+normal*offset;
                Face(q+x0*right+y0*Up,q+x1*right+y0*Up,q+x1*right+y1*Up,q+x0*right+y1*Up,
                    normal,value,kind,finish);
            }
            if(outer)
            {
                if(window)Panel(-6,6,9,20,.22f,.04f,Glass,Finish.GlassBlue);
                else Panel(-7,7,1,19,.25f,.19f,Wall,Finish.Walnut);
                return;
            }
            if(window)
            {
                Panel(-7,7,8,21,.1f,.61f,Trim,trim);
                Panel(-5.5f,5.5f,9,20,.22f,.04f,Glass,Finish.GlassBlue);
                Panel(-.5f,.5f,9,20,.34f,.45f,Trim,trim);
                Panel(-5.5f,5.5f,15,16,.47f,.45f,Trim,trim);
                if(boarded)for(int y=10;y<=18;y+=4) Panel(-6,6,y,y+2,.63f,.25f,Trim,Finish.Ash);
                Block(p-right*8+Up*8,right*16,normal,1,.6f,trim);
                Panel(-8,8,21,23,.21f,.54f,Trim,trim);
                return;
            }
            Panel(-8,8,1,20,.11f,.48f,Trim,trim);
            Panel(-6.5f,6.5f,1,19,.25f,.19f,Wall,Finish.Walnut);
            Panel(-5,5,8,17,.4f,.15f,Trim,Finish.Umber);
            if(boarded || h.condition==HousePlan.Condition.Abandoned)return;
            var a=p-right*10.5f+Up*29;
            var b=a+right*21;
            var step=normal*11-Up*2.7f;
            Face(a,b,b+step,a+step,Up,.65f,Roof,slate);
            Face(a-Up,b-Up,b+step-Up,a+step-Up,-Up,.11f,Trim,Finish.Umber);
            Face(a+step,b+step,b+step-Up,a+step-Up,normal,.42f,Trim,trim);
            Face(a,a+step,a+step-Up,a-Up,-right,.3f,Trim,trim);
            Face(b,b+step,b+step-Up,b-Up,right,.3f,Trim,trim);
        }
    }

    void Yard(int lot,bool outer,bool whole)
    {
        var h=plan.houses[lot];
        var (left,right,last,net,paint)=plan.Boundary(lot);
        var corner=plan.HorizonYardPoint(lot,0,0);
        Vector3 u=plan.HorizonYardPoint(lot,1,0)-corner;
        Vector3 v=plan.HorizonYardPoint(lot,0,1)-corner;
        u.y=v.y=0;
        var zero=(Vector3)corner+(Vector3.right+Vector3.forward-u-v)*.5f;
        var boundary=plan.PlotEdges(lot);
        float height=12+(h.seed&1);
        bool Include(Vector3 center,float span)
        {
            if(whole)return true;
            float distance=(center*unit-origin).sqrMagnitude;
            float near=Range+Margin+unit*span;
            return outer ? distance>near*near : distance<=near*near;
        }
        Vector3 PostAt(int x,bool rear=false)=>(Vector3)plan.FencePost(lot,x,rear)+(Vector3.right+Vector3.forward)*.5f;
        void FenceRun(Vector3 p,Vector3 q,Vector3 offset,bool detailed)
        {
            if(!Include((p+q)*.5f,(q-p).magnitude*.5f))return;
            var top=height*Up;
            void Plank(Vector3 bottom,Vector3 upper,int kind)
            {
                int n=positions.Count;
                Add(p+bottom,.35f,0,kind,paint); Add(q+bottom,.35f,0,kind,paint);
                Add(q+upper,.35f,0,kind,paint); Add(p+upper,.35f,0,kind,paint);
                Quad(n,n+1,n+2,n+3);
            }
            Plank(Up,top,Picket);
            Plank(Up*9+offset,Up*10+offset,Trim);
            Plank(Up*3+offset,Up*4+offset,Trim);
            if(detailed)Strip(p,p+top+Up,.67f,.67f,.18f);
        }
        void Row(int from,int to,bool rear=false)
        {
            var p=PostAt(from,rear);
            bool detailed=!rear;
            for(int i=from;i<to;)
            {
                i=Mathf.Min(to,i+(detailed?14:42));
                var q=PostAt(i,rear);
                FenceRun(p,q,v*.13f,detailed);
                p=q;
            }
            if(detailed && Include(p,1))Strip(p,p+Up*(height+1),.7f,.7f,.18f);
        }
        void Side(int x,int start,int depth,bool gap)
        {
            var p=PostAt(x);
            void Section(int a,int b)
            {
                if(b<=a)return;
                var prev=p+v*a;
                prev.y=plan.GroundAt((int)prev.x,(int)prev.z);
                while(a<b)
                {
                    a=Mathf.Min(a+42,b);
                    var q=p+v*a;
                    q.y=plan.GroundAt((int)q.x,(int)q.z);
                    FenceRun(prev,q,u*.13f,false);
                    prev=q;
                }
            }
            if(!gap)Section(start,depth);
            else
            {
                Section(start,Mathf.Min(267,depth));
                Section(Mathf.Max(282,start),depth);
            }
        }
        if(!net)
        {
            if(boundary.water)
            {
                Row(0,5); Row(0,5,true);
            }
            int first=boundary.water?15:0;
            Row(first,left); Row(right,last); Row(first,last,true);
            Side(0,0,boundary.depthLeft,boundary.gapLeft);
            Side(last,boundary.shared+1,boundary.depthRight,boundary.gapRight);
        }
        if(h.condition==HousePlan.Condition.Vacant)return;
        var (shed,bath,buildings)=plan.Outbuildings(lot);
        if(shed.width>0)Building(shed,25,0,Finish.Boards,Finish.Slate,true);
        if(bath.width>0)Building(bath,27,bath.width/4,Finish.Log,Finish.Slate);
        foreach(var b in buildings)
        {
            var r=b.rect;
            switch(b.kind)
            {
                case K.Greenhouse: Building(r,17,r.width/4,Finish.GlassBlue,Finish.Zinc); break;
                case K.Garage: case K.Workshop: case K.Barn: case K.SummerKitchen: case K.Privy:
                case K.Coop: case K.Shower: case K.Pump:
                    Building(r,23,r.width/6,b.kind==K.Garage ? Finish.Brick : Finish.Ash,Finish.Slate);
                    break;
            }
        }

        void Building(RectInt r,float edge,float rise,Finish paint,Finish roof,bool lean=false)
        {
            var p=zero+u*r.x+v*r.y;
            p.y=plan.HorizonYardPoint(lot,r.x,r.y).y;
            var x=u*r.width;var z=v*r.height;
            if(!Include(p+.5f*(x+z),r.height))return;
            var a=p+Up*(edge+(lean?(r.height-1)/8:0));
            var b=p+Up*edge+z;
            var c=a+x*.5f+Up*rise;
            var d=b+x*.5f+Up*rise;
            Face(a,b,d,c,Up,.6f,Roof,roof);
            Face(c,d,b+x,a+x,Up,.72f,Roof,roof);
            Face(p,p+z,b,a,-u,.28f,Wall,paint);
            Face(p+x,p+x+z,b+x,a+x,u,.37f,Wall,paint);
            Face(p,p+x*.5f,c,a,-v,.42f,Wall,paint);
            Face(p+x*.5f,p+x,a+x,c,-v,.42f,Wall,paint);
            Face(p+z,p+z+x*.5f,d,b,v,.32f,Wall,paint);
            Face(p+z+x*.5f,p+z+x,b+x,d,v,.32f,Wall,paint);
            var door=p+x*.5f-v*.12f;
            var gap=u*Mathf.Min(lean?9:6,r.width*.32f);
            Face(door-gap,door+gap,door+gap+Up*19,door-gap+Up*19,-v,.04f,Glass,Finish.Umber);
        }
    }
}
