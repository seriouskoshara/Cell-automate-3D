using System;
using System.Collections.Generic;
using UnityEngine;

internal sealed partial class VillagePlan
{
    sealed partial class Plot
    {
        // Один обход двора для всех подходов. Центры с шагом в две клетки,
        // препятствия расширены на половину ширины жителя и ошибку округления.
        void EstatePaths()
        {
            const int step=2;
            int w=landWidth,cols=(w+step-1)/step;
            int low=0,max=0;
            for(int s=start;s<end;s++){
                low=Math.Min(low,Offset(s));
                max=Math.Max(max,Offset(s)+Back(s));
            }
            // Начало глубины привязано к калитке. За крутым поворотом крыльцо
            // законно имеет отрицательную координату в этой системе.
            low-=step;max+=step;
            var grid=new int[cols*((max-low+step)/step)];
            Vector2Int Cell(int i)=>new(i%cols*step,i/cols*step+low);
            int Index(int x,int y)=>((y-low+1)/step)*cols+(x+1)/step;
            for(int x=0;x<w;x+=step){
                int first=Offset(start+x)+5,last=Offset(start+x)+Back(start+x)-5;
                for(int d=low;d<max;d+=step)
                    if(x<5||x>=w-5||d<first||d>last)grid[Index(x,d)]=-1;
            }
            void Block(RectInt r)
            {
                if(r.width<=0)return;
                for(int d=Math.Max(low,r.y-4);d<Math.Min(max,r.yMax+4);d++)
                    for(int x=Math.Max(0,r.x-4);x<Math.Min(w-1,r.xMax+4);x++)grid[Index(x,d)]=-1;
            }
            Block(footprint);Block(shed);Block(bath);Block(pile);
            Block(new RectInt(well.x-8,well.y-8,17,17));
            foreach(var section in farm.pens)Block(section.bounds);
            foreach(var b in buildings)Block(b.rect);
            int root=Index(EntranceOffset,9);
            var queue=new int[grid.Length];
            int head=0,tail=1;queue[0]=root;grid[root]=root+1;
            void Visit(int here,int next){
                if((uint)next>=grid.Length||grid[next]!=0)return;
                queue[tail++]=next;grid[next]=here+1;
            }
            while(head<tail){
                int i=queue[head++];
                Visit(i,i+cols);Visit(i,i-1);Visit(i,i+1);Visit(i,i-cols);
            }
            void PathTo(int x,int y,YardPath path,bool porch=false)
            {
                int target=Index(x,y);
                if((uint)target>=grid.Length||grid[target]<=0){
                    int best=int.MaxValue;
                    for(int j=0;j<tail;j++){
                        int dist=(Cell(queue[j])-new Vector2Int(x,y)).sqrMagnitude;
                        if(dist<best){best=dist;target=queue[j];}
                    }
                    if(best>64)house.estate?.issues.Add($"Нет подхода {path} ({x}, {y}) от {Cell(target)}");
                }

                var points=new List<Vector2Int>();
                for(int i=target;;i=grid[i]-1){
                    var p=Cell(i);
                    if(points.Count>1 && (points[^1].x==points[^2].x&&p.x==points[^1].x ||
                        points[^1].y==points[^2].y&&p.y==points[^1].y))points[^1]=p;
                    else points.Add(p);
                    if(i==root)break;
                }
                if(porch)porchRoute.Add(Front(Entrance));
                var prev=new Vector2Int(EntranceOffset,0);
                // Один след для карты, травы и жителей. Расширенный при
                // поиске контур здания остаётся запретным и на срезе угла.
                void LineTo(Vector2Int dst){
                    if(prev==dst)return;
                    walks.Add((prev,dst));
                    int n=Math.Max(Math.Abs(prev.x-dst.x),Math.Abs(prev.y-dst.y));
                    for(int j=1;j<=n;j++){
                        var v=Vector2.Lerp(prev,dst,(float)j/n);
                        if(j==n || (j&1)==0) Footsteps(v,path);
                        if(porch)porchRoute.Add(YardPoint(this,Vector2Int.RoundToInt(v)));
                    }
                    prev=dst;
                }
                for(int i=points.Count-1;i>=0;i--){
                    var corner=points[i];
                    if(i==0 || i==points.Count-1){LineTo(corner);continue;}
                    var incoming=points[i+1]-corner;
                    var outgoing=points[i-1]-corner;
                    int reach=Math.Min(22,(int)Math.Min(incoming.magnitude,outgoing.magnitude)/2);
                    for(;reach>=3;reach/=2){
                        Vector2 a=(Vector2)corner+((Vector2)incoming).normalized*reach;
                        Vector2 b=(Vector2)corner+((Vector2)outgoing).normalized*reach;
                        Vector2Int Arc(int j){
                            float t=(float)j/(2*reach),f=1-t;
                            return Vector2Int.RoundToInt(f*f*a+2*t*f*(Vector2)corner+t*t*b);
                        }
                        bool clear=true;
                        for(int j=0;j<=2*reach;j++){
                            var p=Arc(j);
                            if(grid[Index(p.x,p.y)]<=0){clear=false;break;}
                        }
                        if(!clear)continue;
                        for(int j=0;j<=2*reach;j++)LineTo(Arc(j));
                        break;
                    }
                    if(reach<3)LineTo(corner);
                }
            }
            foreach(var b in buildings){
                var door=b.threshold;
                var route=b.kind==ServiceKind.Cellar?YardPath.Cellar:YardPath.Drive;
                PathTo(door.x,door.y-8,route);
                Landing(door.x,door.y,route);
            }
            if(house.estate==null)return;
            firstBoard=1;
            for(int u=EntranceOffset-5;u<=EntranceOffset+5;u++)
                firstBoard=Math.Max(firstBoard,Offset(start+u)+1);
            for(int d=0;d<=12;d++)for(int x=EntranceOffset-7;x<=EntranceOffset+7;x++)
                Mark(x,d+Offset(start+x),YardPath.Drive,108-9*Math.Abs(x-EntranceOffset));
            PathTo(EntranceOffset,shed.y-7,YardPath.Drive);
            Landing(EntranceOffset,shed.y,YardPath.Drive);
            PathTo(well.x,well.y-15,YardPath.Well);
            Landing(well.x,well.y-8,YardPath.Well);
            if(bath.width>0){
                PathTo(bath.x+17,bath.y-7,YardPath.Bath);
                Landing(bath.x+17,bath.y,YardPath.Bath);
            }
            foreach(var section in farm.pens){
                PathTo(section.bounds.x+section.Half,section.bounds.y-7,YardPath.Pens);
                Landing(section.bounds.x+section.Half,section.bounds.y,YardPath.Pens);
            }
            foreach(var op in house.estate.openings){
                if(op.b!=null||op.window||op.boarded)continue;
                var entry=house.World(op.at.x-house.X,0,op.at.y-house.Z+op.normal.y*12);
                var pt=Local(entry.x,entry.z);
                PathTo(pt.x,pt.y,YardPath.Porch,op==house.estate.Front);
            }
            if(shareRight||shareLeft){
                int target=shareLeft?74:w-16;
                if(shareRight)PathTo(target,274+Offset(start+target),YardPath.Drive);
                for(int u=shareLeft?0:target;u<=(shareLeft?target:w-1);u++)
                    for(int v=270;v<=278;v++)Mark(u,v+Offset(start+u),YardPath.Neighbor,108);
            }
        }
    }
}
