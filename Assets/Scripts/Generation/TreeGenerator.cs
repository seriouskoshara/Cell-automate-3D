using System;
using UnityEngine;

// Форма зависит только от семени и координат корня. Отсечение по колонке
// применяется при записи, чтобы ветви по обе стороны шва совпадали.
internal sealed class TreeGenerator
{
    internal enum Kind { Broadleaf, Spruce, Orchard }
    readonly int seed, x0, z0, x1, z1;
    readonly byte wood, leaves, grass;
    readonly WorldColumn column;
    readonly byte[] protectedHeight;
    readonly VoxelWorld world;
    readonly CellOperations ops;
    readonly SimRandom rnd;
    // У обычной древесины и листвы нет таймера. Признак побега хранится
    // с самой клеткой и уходит вместе с ней при расчистке куста.
    internal const byte ShrubState = 1;
    bool shrub;

    TreeGenerator(int seed,byte wood,byte leaves,byte grass)
    {
        this.seed=seed;
        this.wood=wood;
        this.leaves=leaves;
        this.grass=grass;
        rnd=new SimRandom((uint)seed);
    }

    internal TreeGenerator(int seed,byte wood,byte leaves,byte grass,WorldColumn column,byte[] protectedHeight=null)
        : this(seed,wood,leaves,grass)
    {
        this.column=column;
        this.protectedHeight=protectedHeight;
        x0=column.x*16; x1=x0+15;
        z0=column.z*16; z1=z0+15;
    }

    internal TreeGenerator(int seed,byte wood,byte leaves,byte grass,VoxelWorld world,CellOperations ops)
        : this(seed,wood,leaves,grass)
    {
        this.world=world;
        this.ops=ops;
        x1=world.sx-1; z1=world.sz-1;
    }

    const int MaxLean=2;
    internal static int Reach(int length,int radius) => length+radius+MaxLean;

    void Put(int x,int y,int z,byte id)
    {
        if (x<x0 || x>x1 || z<z0 || z>z1) return;
        int i=column!=null ? (y<<8)+(z-z0)*16+x-x0 : world.Idx(x,y,z);
        if(protectedHeight!=null&&y<=protectedHeight[i&255])return;
        byte old=column!=null ? column.ids[i] : world.g[i];
        if (old!=0 && old!=grass && !(id==wood && old==leaves)) return;
        if (column!=null)
        {
            column.ids[i]=id;
            column.state[i]=shrub ? ShrubState : (byte)0;
        }
        else
        {
            ops.Create(i,id);
            if (shrub) world.state[i]=world.newState[i]=ShrubState;
        }
    }

    // На стенде число попыток задано на весь мир, в открытом мире — на 256 × 256.
    // Разносим корни по участкам со случайным смещением внутри каждого.
    internal void Terrain(GenSettings s,int top,int waterLevel,Func<int,int,int> height)
    {
        if (wood==0 || s.treeCount<=0) return;
        int width=world?.sx ?? 256, depth=world?.sz ?? 256;
        int count=Math.Min(s.treeCount,Math.Max(1,width*depth/100));
        int rows=Math.Clamp(Mathf.RoundToInt(Mathf.Sqrt(count*(float)depth/width)),1,count);
        int radius=Math.Clamp(s.crownRadius,0,9), length=Math.Clamp(s.branchLength,1,16);
        int reach=Reach(length,radius);
        int maxX=world?.sx ?? VoxelWorld.MapSide, maxZ=world?.sz ?? VoxelWorld.MapSide;
        for (int tz=Math.Max(0,z0-reach)/depth;tz<=Math.Min(maxZ-1,z1+reach)/depth;tz++)
        for (int tx=Math.Max(0,x0-reach)/width;tx<=Math.Min(maxX-1,x1+reach)/width;tx++)
        for (int row=0;row<rows;row++)
        {
            int across=count/rows+(row<count%rows ? 1 : 0);
            for (int i=0;i<across;i++)
            {
                int u=tx*across+i,v=tz*rows+row;
                int x=tx*width+(int)((i+.23f+.54f*VoxelRenderer.Hash(u,seed+31,v))*width/across);
                int z=tz*depth+(int)((row+.23f+.54f*VoxelRenderer.Hash(u,seed+53,v))*depth/rows);
                if (x<x0-reach || x>x1+reach || z<z0-reach || z>z1+reach) continue;
                int h=height(x,z),room=top-1-h;
                if (h<=waterLevel+1 || room<1) continue;
                int min=Math.Clamp(s.treeMinHeight,1,room);
                int max=Math.Clamp(s.treeMaxHeight,min,room);
                int size=min+Mathf.RoundToInt((max-min)*VoxelRenderer.Hash(x,seed+7,z));
                var kind=VoxelRenderer.Hash(x,seed+11,z)<.34f ? Kind.Spruce : Kind.Broadleaf;
                Grow(new Vector3Int(x,h,z),kind,size,radius,s.branchCount,length);
            }
        }
    }

    // Главная ось чуть отклоняется к вершине. Радиус убывает от наплыва
    // у земли до одной клетки в кроне. Рост блочного человека — 12 клеток.
    internal void Grow(Vector3Int root,Kind kind,int height,int radius,int branches,int length)
    {
        rnd.Seed(root.x,root.z);
        bool spruce=kind==Kind.Spruce, fruit=kind==Kind.Orchard;
        int lean=spruce ? 0 : Math.Min(MaxLean,height/15);
        var tilt=new Vector3Int(rnd.Ri(lean*2+1)-lean,0,rnd.Ri(lean*2+1)-lean);
        radius=leaves==0 ? 0 : Math.Min(radius,height/5);
        length=Math.Min(length,height/3);
        branches=Math.Clamp(branches,0,14);
        int cap=spruce ? Math.Min(3,radius) : radius;
        int trunk=height-cap;
        Vector3Int Axis(int y)
        {
            float t=(float)y/trunk;
            return root+new Vector3Int(Mathf.RoundToInt(tilt.x*t*t),y,Mathf.RoundToInt(tilt.z*t*t));
        }
        float girth=Math.Min(2.35f,.48f+height*.024f+rnd.Rf()*.35f);
        var prev=root;
        for (int y=1;y<=trunk;y++)
        {
            var p=Axis(y);
            Line(prev,p);
            float r=girth*(1-.83f*y/trunk)+Math.Max(0,5-y)*.25f;
            int n=(int)r;
            for (int dz=-n;dz<=n;dz++)
            for (int dx=-n;dx<=n;dx++)
                if (dx*dx+dz*dz<=r*r) Put(p.x+dx,p.y,p.z+dz,wood);
            prev=p;
        }
        if (radius==0) return;
        float angle=rnd.Rf()*2*Mathf.PI;
        if (spruce)
        {
            Spruce(root,trunk,cap,branches,length,angle);
            return;
        }

        // Развилки поднимаются по спирали. Нижние длиннее верхних.
        int first=Math.Min(trunk,fruit ? height/3 : Math.Max(14,height*4/10));
        for (int b=0;b<branches;b++)
        {
            float t=(b+.5f)/branches;
            int y=first+Mathf.RoundToInt((trunk-first)*.8f*t);
            var basePoint=Axis(y);
            angle+=2.4f+(rnd.Rf()-.5f)*.65f;
            float span=length*(1-(fruit ? .18f : .38f)*t)*(.8f+.2f*rnd.Rf());
            int rise=Mathf.RoundToInt((trunk-y)*(.27f+.32f*rnd.Rf()));
            var fork=basePoint+Offset(angle,span*.52f,rise/3);
            var tip=basePoint+Offset(angle+.28f,span,rise);
            Line(basePoint,fork);
            if (span>6) Line(basePoint+Vector3Int.up,fork+Vector3Int.up);
            Line(fork,tip);
            int r=Math.Max(1,radius-rnd.Ri(2));
            Cluster(tip,r,Math.Max(1,r-rnd.Ri(3)),radius);
            if (span<4) continue;
            var spur=basePoint+Offset(angle-.53f,span*.84f,rise*2/3);
            Line(fork,spur);
            Cluster(spur,Math.Max(1,r-1),Math.Max(1,r-2),r);
        }
        Cluster(prev,radius,cap,radius);
    }

    // Куст даёт несколько побегов от земли. Нижний край листвы не уходит в грунт.
    internal void Shrub(Vector3Int root,int height)
    {
        shrub=true;
        rnd.Seed(root.x,root.z);
        // Молодая поросль на гребне и кромках колеи. Короткий побег
        // держит листья, вся крона помещается в две клетки от корня.
        if (height<=4)
        {
            var top=root+Vector3Int.up*(height-1);
            Line(root,top);
            Cluster(top,1,1,1);
            int direction=rnd.Ri(4);
            for (int i=0;i<height-2;i++)
            {
                var shoot=top+Offset((direction+2*i)*Mathf.PI*.5f,1,0);
                Line(top,shoot);
                Cluster(shoot,1,1,1);
            }
            shrub=false;
            return;
        }
        int r=height>=8 ? 3 : 2;
        var basePoint=root+Vector3Int.up;
        var tip=root+Vector3Int.up*(height-r);
        Line(root,tip);
        Cluster(tip,r,r,r);
        float angle=rnd.Rf()*2*Mathf.PI;
        int shoots=3+rnd.Ri(3);
        for (int i=0;i<shoots;i++)
        {
            angle+=2.4f+rnd.Rf()*.5f;
            int y=2+rnd.Ri(height-4);
            var end=basePoint+Offset(angle,1+rnd.Ri(3),y);
            Line(basePoint,end);
            Cluster(end,2,2,2);
        }
        shrub=false;
    }

    void Spruce(Vector3Int root,int trunk,int cap,int branches,int length,float angle)
    {
        // Ярусы лап с опущенными концами и узкая вершина.
        int first=Math.Min(trunk,Math.Max(15,trunk/4));
        for (int y=first;y<trunk-2 && branches>0;y+=4+rnd.Ri(2))
        {
            float span=1+(length-1)*(trunk-y)/(float)(trunk-first);
            var center=root+Vector3Int.up*y;
            int r=Math.Min(cap,span>5 ? 3 : 2);
            Cluster(center,r,cap,r);
            for (int i=0;i<branches;i++)
            {
                angle+=2*Mathf.PI/branches;
                float reach=span*(.75f+.25f*rnd.Rf());
                var elbow=center+Offset(angle,reach*.52f,rnd.Ri(2));
                var tip=center+Offset(angle,reach,-(int)(reach*.25f));
                Line(center,elbow);
                Line(elbow,tip);
                Cluster(elbow,r,Math.Min(2,r),r);
                int end=Math.Min(r,2);
                Cluster(tip,end,end,end);
            }
            angle+=.55f;
        }
        Cluster(root+Vector3Int.up*trunk,Math.Min(2,cap),cap,Math.Min(2,cap));
    }

    static Vector3Int Offset(float angle,float distance,int y) =>
        new(Mathf.RoundToInt(Mathf.Cos(angle)*distance),y,Mathf.RoundToInt(Mathf.Sin(angle)*distance));

    // При смене нескольких координат заполняем промежуточные клетки.
    // Иначе ветка касается ствола только ребром и отламывается при проверке опор.
    void Line(Vector3Int a,Vector3Int b)
    {
        var d=b-a;
        int n=Math.Max(Math.Abs(d.x),Math.Max(Math.Abs(d.y),Math.Abs(d.z)));
        var p=a;
        for (int i=1;i<=n;i++)
        {
            float t=(float)i/n;
            var next=a+new Vector3Int(Mathf.RoundToInt(d.x*t),Mathf.RoundToInt(d.y*t),Mathf.RoundToInt(d.z*t));
            if (p.y!=next.y) Put(p.x,next.y,p.z,wood);
            if (p.x!=next.x) Put(next.x,next.y,p.z,wood);
            if (p.z!=next.z) Put(next.x,next.y,next.z,wood);
            p=next;
        }
    }

    // Шум только на внешнем слое, внутри остаётся сплошная опора для листьев.
    void Cluster(Vector3Int p,int rx,int ry,int rz)
    {
        float edge=.85f/Math.Max(rx,Math.Max(ry,rz));
        int left=Math.Max(x0,p.x-rx),right=Math.Min(x1,p.x+rx);
        for (int z=Math.Max(z0,p.z-rz);z<=Math.Min(z1,p.z+rz);z++)
        for (int x=left;x<=right;x++)
        {
            float dx=(x-p.x)/(float)rx,dz=(z-p.z)/(float)rz;
            float d=dx*dx+dz*dz;
            if (d>1+edge) continue;
            for (int y=-ry;y<=ry;y++)
            {
                float q=d+y*y/(float)(ry*ry);
                if (q<=1 || q<=1+edge && q<=1+edge*VoxelRenderer.Hash(x,seed+p.y+y,z))
                    Put(x,p.y+y,z,leaves);
            }
        }
    }
}
