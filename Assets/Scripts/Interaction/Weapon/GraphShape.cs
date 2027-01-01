using System;
using System.Collections.Generic;
using UnityEngine;
using K=GunGraph.Kind;
using Node=GunGraph.Node;
using Lane=BarrelProgram.Lane;

// Фигура хранит заполненные отрезки вдоль полёта. Отдельные стенки полой
// фигуры с общим сечением используют один запас энергии.
internal sealed class GraphShape
{
    internal Lane[] lanes;
    internal bool sphere;
    internal float roll;
    internal int Volume
    {
        get { int sum=0;foreach(var l in lanes)sum+=Mathf.RoundToInt(l.size.z);return sum; }
    }
    internal IEnumerable<Vector3> Cells()
    {
        var rotation=roll==0?Quaternion.identity:Quaternion.AngleAxis(roll,Vector3.forward);
        foreach(var l in lanes)
            for(int z=0;z<l.size.z;z++)
                yield return rotation*(l.offset+Vector3.forward*(z-(l.size.z-1)*.5f));
    }
    internal bool Same(GraphShape other)
    {
        if(other==null || other.roll!=roll || other.sphere!=sphere || other.lanes.Length!=lanes.Length)return false;
        for(int i=0;i<lanes.Length;i++)
            if(lanes[i].offset!=other.lanes[i].offset || lanes[i].size!=other.lanes[i].size)return false;
        return true;
    }
    internal bool Contains(Vector3 p)
    {
        p=Quaternion.AngleAxis(-roll,Vector3.forward)*p;
        if(sphere)return (p-lanes[0].offset).sqrMagnitude<=.25f;
        foreach(var l in lanes)
        {
            var d=p-l.offset;
            if(Mathf.Abs(d.x)<=.5f && Mathf.Abs(d.y)<=.5f && Mathf.Abs(d.z)<=l.size.z*.5f)return true;
        }
        return false;
    }
    // Полуклеточная сетка сохраняет центр фигур с чётной стороной.
    static Vector3Int Key(Vector3 p)=>Vector3Int.RoundToInt(p*2);
    static Vector3Int Snap(Vector3 p,Vector3Int parity)=>
        Vector3Int.FloorToInt(p-(Vector3)parity*.5f+Vector3.one*.50001f)*2+parity;
    static readonly Vector3Int[] sides={Vector3Int.right,Vector3Int.left,Vector3Int.up,Vector3Int.down,Vector3Int.forward,Vector3Int.back};
    // У области и фильтра одинаковое округление поворота и чётных габаритов.
    // Порядок обхода важен для дозы, лимита замен и роста.
    internal sealed class Mask
    {
        internal readonly List<Vector3Int> offsets;
        readonly Dictionary<Vector3Int,(int index,Vector3 point)> cells;
        internal static Vector3Int Cell(Vector3 p)=>Vector3Int.FloorToInt(p+Vector3.one*.50001f);
        internal Mask(GraphShape shape,Quaternion rotation,Vector3 origin=default)
        {
            // Сначала резервируем все округлённые центры. Иначе смещённая
            // клетка может вытеснить соседнюю и сдвинуть весь остаток ряда.
            int count=shape.Volume;
            offsets=new(count);
            cells=new(count);
            List<(int index,Vector3 point)> collisions=null;
            foreach(var p in shape.Cells())
            {
                var point=rotation*p-origin;
                var cell=Cell(point);
                var entry=(index:offsets.Count,point);
                if(!cells.TryAdd(cell,entry))
                {
                    var old=cells[cell];
                    if((point-(Vector3)cell).sqrMagnitude<(old.point-(Vector3)cell).sqrMagnitude)
                    {
                        cells[cell]=entry;
                        entry=old;
                    }
                    (collisions??=new()).Add(entry);
                }
                offsets.Add(cell);
            }
            if(collisions==null)return;
            // Если одна ось сетки не смешивается с остальными, переносим
            // клетку только внутри её слоя. У плоского диска не появится глубина.
            var basis=rotation*Quaternion.AngleAxis(shape.roll,Vector3.forward);
            int fixedAxis=AlignedAxis(basis);
            foreach(var (index,point) in collisions)
            {
                var cell=ClosestFree(offsets[index],point,fixedAxis);
                cells.Add(cell,(index,point));
                offsets[index]=cell;
            }
        }
        static int AlignedAxis(Quaternion basis)
        {
            for(int i=2;i>=0;i--)
            {
                var axis=basis*(i==2?Vector3.forward:i==1?Vector3.up:Vector3.right);
                if(Mathf.Abs(axis.x)>.999999f)return 0;
                if(Mathf.Abs(axis.y)>.999999f)return 1;
                if(Mathf.Abs(axis.z)>.999999f)return 2;
            }
            return -1;
        }
        Vector3Int ClosestFree(Vector3Int center,Vector3 point,int fixedAxis)
        {
            var best=center;
            float distance=float.PositiveInfinity;
            for(int r=1;;r++)
            {
                int rx=fixedAxis==0?0:r,ry=fixedAxis==1?0:r,rz=fixedAxis==2?0:r;
                for(int x=-rx;x<=rx;x++)for(int y=-ry;y<=ry;y++)for(int z=-rz;z<=rz;z++)
                {
                    if(Math.Abs(x)<r && Math.Abs(y)<r && Math.Abs(z)<r)continue;
                    var q=center+new Vector3Int(center.x<0?-x:x,center.y<0?-y:y,center.z<0?-z:z);
                    float d=((Vector3)q-point).sqrMagnitude;
                    if(d>=distance-.00001f || cells.ContainsKey(q))continue;
                    best=q;distance=d;
                }
                // За этой оболочкой до любого центра ещё как минимум r+½.
                if(distance<=(r+.4999f)*(r+.4999f))return best;
            }
        }
        internal bool Accept(Vector3Int p,int mode)
        {
            if(!cells.ContainsKey(p))return mode==2;
            if(mode!=1)return mode==0;
            foreach(var side in sides)if(!cells.ContainsKey(p+side))return true;
            return false;
        }
    }
    internal static GraphShape Pack(IEnumerable<Vector3> cells,float roll=0)
    {
        var keys=new HashSet<Vector3Int>();
        foreach(var p in cells)
        {
            var key=Key(p);
            if(keys.Contains(key))continue;
            if(Mathf.Max(Mathf.Abs(key.x),Mathf.Abs(key.y))>64 || Mathf.Abs(key.z)>64 || keys.Count>=4096)
                throw new InvalidOperationException("Форма · предел 4096 клеток и смещение 32");
            keys.Add(key);
        }
        var sorted=new List<Vector3Int>(keys);
        sorted.Sort((a,b)=>a.y!=b.y?a.y.CompareTo(b.y):a.x!=b.x?a.x.CompareTo(b.x):a.z.CompareTo(b.z));
        var lanes=new List<Lane>();
        int section=-1;
        for(int i=0;i<sorted.Count;)
        {
            var p=sorted[i];
            if(i==0 || p.x!=sorted[i-1].x || p.y!=sorted[i-1].y)section++;
            int j=i+1;
            while(j<sorted.Count && sorted[j]==p+Vector3Int.forward*(2*(j-i)))j++;
            if(j-i>32 || lanes.Count>=256)throw new InvalidOperationException("Форма · предел 256 участков и глубина 32");
            lanes.Add(new Lane(p.x*.5f,p.y*.5f,1,j-i,p.z*.5f+(j-i-1)*.5f,section));
            i=j;
        }
        return new GraphShape{lanes=lanes.ToArray(),roll=roll};
    }
    internal GraphShape Scaled(int x,int y,int z)
    {
        if(x==1 && y==1 && z==1)return this;
        var size=new Vector3(x,y,z);
        var cells=new List<Vector3>();
        foreach(var l in lanes)
        {
            int depth=Mathf.RoundToInt(l.size.z)*z;
            var first=Vector3.Scale(l.offset,size)-new Vector3(x-1,y-1,depth-1)*.5f;
            for(int i=0;i<x;i++)for(int j=0;j<y;j++)for(int k=0;k<depth;k++)
            {
                if(cells.Count==4096)throw new InvalidOperationException("Масштаб · больше 4096 клеток");
                cells.Add(first+new Vector3(i,j,k));
            }
        }
        return Pack(cells,roll);
    }
    internal static GraphShape Build(Node n,GunValues v)
    {
        int R(int i)=>v.Set(n,i);
        int r=R(0);
        var points=new List<Vector3>();
        void Box(Vector3 center,int dx,int dy,int dz)
        {
            var start=center-new Vector3(dx-1,dy-1,dz-1)*.5f;
            for(int i=0;i<dx;i++)for(int j=0;j<dy;j++)for(int k=0;k<dz;k++)
                points.Add(start+new Vector3(i,j,k));
        }
        switch(n.kind)
        {
            case K.Ball when r==0:return new GraphShape{sphere=true,lanes=new[]{new Lane(0,0,1,1)}};
            case K.Cube:Box(default,r,r,r);break;
            case K.Block:Box(default,r,R(1),R(2));break;
            case K.Cross:
                int width=R(1),depth=R(2);
                Box(default,r*2+width,width,depth);Box(default,width,r*2+width,depth);
                if(R(3)!=0)Box(default,width,width,r*2+depth);
                break;
            case K.Wave:
                for(int i=0;i<R(1);i++)
                {
                    float x=i-(R(1)-1)*.5f;
                    Box(new Vector3(x,Mathf.Round(Mathf.Sin(x*2*Mathf.PI/R(2)+R(3)*Mathf.Deg2Rad)*r),0),1,R(4),1);
                }
                break;
            case K.Branch:
                void Branch(Vector3 start,float angle,int level)
                {
                    Vector3 d=Quaternion.AngleAxis(angle,Vector3.forward)*Vector3.up;
                    for(int i=0;i<=R(1);i++)Box(Vector3Int.RoundToInt(start+d*i),R(2),R(2),1);
                    if(level==0)return;
                    Branch(start+d*R(1),angle+R(3),level-1);
                    Branch(start+d*R(1),angle-R(3),level-1);
                }
                Branch(Vector3.down*R(1),0,r);break;
            case K.Rotate:
            case K.Scale:
            case K.Shift:
            case K.Hollow:
            case K.Union:
            case K.Intersect:
            case K.Subtract:
            case K.Surface:
                var a=v.Shape(n,0);
                if(n.kind==K.Scale)return a.Scaled(r,R(1)==0?r:R(1),R(2)==0?r:R(2));
                if(n.kind==K.Surface)return v.world==null?a:v.world.ProjectSurface(v,n,a);
                if(n.kind==K.Rotate)
                {
                    if(n.links[1]==0)return new GraphShape{lanes=a.lanes,roll=a.roll+r,sphere=a.sphere};
                    var axisLocal=Quaternion.Inverse(v.Rotation)*v.Vector(n,1);
                    if(Mathf.Abs(axisLocal.z)>.99999f)return new GraphShape{lanes=a.lanes,roll=a.roll+r*Mathf.Sign(axisLocal.z),sphere=a.sphere};
                    var q=Quaternion.AngleAxis(r,axisLocal);
                    // Сохраняем полуклеточный центр чётных габаритов.
                    foreach(var p in a.Cells())
                    {
                        var k=Key(q*p);
                        var anchor=new Vector3(k.x&1,k.y&1,k.z&1)*.5f;
                        foreach(var cell in new Mask(a,q,anchor).offsets)points.Add((Vector3)cell+anchor);
                        break;
                    }
                    break;
                }
                if(n.kind==K.Shift)
                {
                    var d=Vector3Int.RoundToInt(Quaternion.Inverse(v.Rotation)*v.Vector(n,1)*r)+new Vector3Int(R(1),R(2),0);
                    var moved=(Lane[])a.lanes.Clone();
                    for(int i=0;i<moved.Length;i++)
                    {
                        var l=moved[i];var p=l.offset+Quaternion.AngleAxis(-a.roll,Vector3.forward)*(Vector3)d;
                        if(Mathf.Abs(p.x)>32 || Mathf.Abs(p.y)>32 || Mathf.Abs(p.z)>32)
                            throw new InvalidOperationException("Сдвиг · предел 32 клетки");
                        moved[i]=new Lane(p.x,p.y,1,l.size.z,p.z,l.section);
                    }
                    return new GraphShape{lanes=moved,roll=a.roll,sphere=a.sphere};
                }
                var set=new HashSet<Vector3Int>();
                var parity=Vector3Int.zero;
                var undoRoll=Quaternion.AngleAxis(-a.roll,Vector3.forward);
                foreach(var p in a.Cells())
                {
                    var q=undoRoll*p;
                    if(set.Count==0){var key=Key(q);parity=new Vector3Int(key.x&1,key.y&1,key.z&1);}
                    set.Add(Snap(q,parity));
                }
                if(n.kind==K.Hollow)
                {
                    var core=new HashSet<Vector3Int>(set);
                    for(int i=0;i<r;i++)
                    {
                        var prev=new HashSet<Vector3Int>(core);
                        core.RemoveWhere(p=>Array.Exists(sides,d=>!prev.Contains(p+d*2)));
                    }
                    set.ExceptWith(core);
                }
                else
                {
                    var b=v.Shape(n,1);
                    var second=new HashSet<Vector3Int>();
                    foreach(var p in new Mask(b,undoRoll,(Vector3)parity*.5f).offsets)second.Add(p*2+parity);
                    if(n.kind==K.Union)set.UnionWith(second);
                    else if(n.kind==K.Intersect)set.IntersectWith(second);
                    else if(r==1)set.ExceptWith(second);
                    else
                    {
                        var mask=new HashSet<Vector2Int>();
                        foreach(var p in second)mask.Add(new Vector2Int(p.x,p.y));
                        set.RemoveWhere(p=>mask.Contains(new Vector2Int(p.x,p.y)));
                    }
                }
                foreach(var p in set)points.Add((Vector3)p*.5f);
                return Pack(points,a.roll);
            default:
                int axis=n.kind==K.Ball?0:R(n.Def.settings.Count-1);
                int t=n.kind switch{K.Torus=>R(1),K.Ring=>R(1)/2,_=>0};
                int length=n.kind switch
                {
                    K.Ball or K.Hemisphere=>2*r+1,K.Cylinder or K.Cone=>R(1),K.Torus=>2*t+1,_=>1
                };
                for(int i=0;i<length;i++)
                for(int x=-r-t;x<=r+t;x++)for(int y=-r-t;y<=r+t;y++)
                {
                    float z=i-(length-1)*.5f,rad=Mathf.Sqrt(x*x+y*y);
                    bool keep=n.kind switch
                    {
                        K.Ring=>Mathf.Abs(rad-r)<.55f+(R(1)-1)*.5f,
                        K.Torus=>rad>0 && (rad-r)*(rad-r)+z*z<=t*t+.001f,
                        K.Cylinder or K.Disc=>rad<=r,
                        K.Cone=>rad<=(R(2)==0?r*(1-i/(length-1f)):Mathf.Min(r,(length-1-i)*Mathf.Tan(R(2)*Mathf.Deg2Rad)))+.001f,
                        _=>(n.kind!=K.Hemisphere || z>=0) && x*x+y*y+z*z<=r*r
                    };
                    if(keep)points.Add(axis switch{1=>new Vector3(x,z,-y),2=>new Vector3(z,y,-x),3=>new Vector3(-x,y,-z),_=>new Vector3(x,y,z)});
                }
                break;
        }
        return Pack(points);
    }
}
