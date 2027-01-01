using System.Collections.Generic;
using UnityEngine;

// Только неизменяемые координаты генерации. Живые клетки и архив колонок
// не участвуют ни в построении силуэтов, ни в расчёте расстояния до стены.
internal sealed partial class VillagePlan
{
    internal IReadOnlyList<(Vector3Int root,int height)> BorderPlantsAt(int lot) => plots[lot].border;
    internal RectInt LotBounds(int lot)=>plots[lot].bounds;
    internal IReadOnlyList<PowerPole> PowerPoles => poles;
    internal int PoleHeight => lines.height;
    internal int ArmStart => WireOffset(0);
    internal int ArmEnd => WireOffset(lines.count-1);
    internal int HorizonRoads=>RoadCount;
    internal (bool vertical,int first,int last) RoadRange(int index)
    {
        var lane=lanes[index];
        return (lane.vertical,lane.start,lane.end);
    }
    internal float StreetEdges(int index,int s,out Vector3 left,out Vector3 right)
    {
        var lane=lanes[index];
        // Слева и справа при взгляде по возрастанию координаты вдоль пути.
        var axis=(lane.vertical ? new Vector3(lane.axis[s],0,s) : new Vector3(s,0,lane.axis[s]))+
            new Vector3(.5f,0,.5f);
        float half=lane.half[s]+.5f;
        var width=(lane.vertical ? Vector3.right : -Vector3.forward)*half;
        float wheel=0;
        if(lane.tracks!=null)
        {
            ref readonly var section=ref lane.tracks[s-lane.start];
            axis+=(lane.vertical ? Vector3.right : Vector3.forward)*(section.center-lane.axis[s]);
            wheel=section.wheel/half;
        }
        left=axis+width;
        right=axis-width;
        // Просёлок повторяет поперечный уклон. Полотно шоссе следует
        // продольному профилю, пролёт моста остаётся горизонтальным.
        if(index==0 && Mathf.Abs(s-bridgeZ)<=BridgeHalfLength)
            left.y=right.y=HighwayY+1;
        else
        {
            int lift=index==0 ? HighwayY-Ground+1 : 1;
            left.y=GroundAt((int)left.x,(int)left.z)+lift;
            right.y=GroundAt((int)right.x,(int)right.z)+lift;
        }
        return wheel;
    }
}

// Один меш за дальней плоскостью. Камера свободно перемещается внутри
// запаса в 20 м. Поворот и изменение поля зрения не требуют новой геометрии.
internal sealed partial class VillageHorizon
{
    internal const float Margin=20;
    internal const float Range=150;
    VillagePlan plan;
    Mesh mesh;
    Vector3 origin;
    float unit;
    int meshRoofRevision;
    bool mapLoaded;
    readonly List<Vector3> positions=new();
    readonly List<Vector4> tones=new();
    readonly HashSet<Vector3Int> lostServices=new();
    readonly List<int> indices=new();
    // Удалённый двор целиком вне боевого окна. Его форма не зависит
    // от нового положения камеры, пока не изменилась сохранность крыши.
    sealed class Lot
    {
        internal Vector3[] points;
        internal Vector4[] tags;
        internal int[] faces;
        internal bool missing;
    }
    Lot[] distantLots;
    // Уклон и колея зависят только от плана. Оба прохода запрашивают
    // одни и те же сечения, включая неполные шаги на границах колец.
    readonly Dictionary<(int road,int s),(Vector3 a,Vector3 b,float wheel)> sections=new();
    // Диагональ всего плана с запасом на высоту рельефа и вылет крон.
    internal float ViewDepth=>(VoxelWorld.MapSide*1.415f+VoxelWorld.MapHeight)*unit;
    internal Vector4 TreeFocus=>new(origin.x,origin.z,Range+Margin,vista.Ready ? 1 : 0);
    internal readonly VillageVista vista=new();

    internal Mesh Update(VillagePlan village,Vector3 eye,float voxelSize)
    {
        if(village==null)
        {
            if(plan!=null) Dispose();
            return null;
        }
        if(plan!=village || meshRoofRevision!=RoofRevision || unit!=voxelSize || mapLoaded!=vista.Ready ||
           (eye-origin).sqrMagnitude>Margin*Margin)
        {
            if(plan!=village)
            {
                gardens=woods=hills=null;
                sections.Clear();
            }
            if(plan!=village || unit!=voxelSize)distantLots=new Lot[village.houses.Length];
            plan=village;
            meshRoofRevision=RoofRevision;
            unit=voxelSize;
            origin=eye;
            mapLoaded=vista.Ready;
            Rebuild();
        }
        return positions.Count==0 ? null : mesh;
    }

    void Rebuild()
    {
        obstacles.Clear();
        positions.Clear();
        tones.Clear();
        indices.Clear();
        Streets(false);
        Perimeter();
        int firstGround=positions.Count;
        int half=Landscape(Range+Margin);
        // Расширяем только видимую часть меша. После загрузки в GPU
        // индексу попаданий оставляем прежние четырёхугольники.
        int solid=indices.Count;
        if(!vista.Ready)
        {
            OuterGround(firstGround,half);
            OuterTrees(false);
            OuterTrees(true);
        }
        Meadow(firstGround,half);
        Streets(true);
        // Просвет рабицы не становится сплошной стеной для дальнего луча.
        foreach(var frame in plan.nets)
        {
            var a=(Vector3)frame.a+new Vector3(.5f,0,.5f);
            var b=(Vector3)frame.b+new Vector3(.5f,0,.5f);
            a.y=b.y=frame.bottom+1;
            var rise=Up*ChainLink.Height;
            int n=positions.Count;
            Add(a,0,0,Net,Finish.Zinc); Add(b,frame.length,0,Net,Finish.Zinc);
            Add(b+rise,frame.length,0,Net,Finish.Zinc); Add(a+rise,0,0,Net,Finish.Zinc);
            Quad(n,n+1,n+2,n+3);
        }
        plan.VisibleShrubs(this);
        if(!mesh) mesh=new Mesh {name="Village silhouettes",hideFlags=HideFlags.HideAndDontSave};
        mesh.Clear();
        mesh.indexFormat=positions.Count>65535 ? UnityEngine.Rendering.IndexFormat.UInt32 :
            UnityEngine.Rendering.IndexFormat.UInt16;
        mesh.SetVertices(positions);
        mesh.SetUVs(0,tones);
        mesh.SetTriangles(indices,0);
        indices.RemoveRange(solid,indices.Count-solid);
    }

    // Улица, дома и провода продолжаются до дальнего рельефа. На стыке
    // колец каждый объект принадлежит только одному из них.
    void Streets(bool outer)
    {
        const float radius=Range+Margin;
        bool Within(Vector3 cell,float extra,float distance)
        {
            var delta=cell*unit-origin;
            float r=distance+extra*unit;
            return delta.x*delta.x+delta.z*delta.z<r*r;
        }
        bool Include(Vector3 p,float extra)=>Within(p,extra,radius)!=outer;

        // Две вершины на сечение грунтовки, ещё две у шоссе для насыпи.
        int innerReach=Mathf.CeilToInt(radius/unit)+12;
        for(int road=0;road<plan.HorizonRoads;road++)
        {
            var (vertical,first,last)=plan.RoadRange(road);
            int center=Mathf.FloorToInt((vertical?origin.z:origin.x)/unit/12)*12;
            int beginInner=Mathf.Max(first,center-innerReach);
            int endInner=Mathf.Min(last,center+innerReach);
            int start=outer ? first : beginInner;
            int stop=outer ? last : endInner;
            if(stop<=start)continue;
            int prev=-1;
            bool prevInner=false,prevInRange=false;
            Vector3 lastA=default,lastB=default;
            float lastWheel=0;
            var paint=road==0?Finish.PaverDark:Finish.Raw;
            var verge=(vertical?Vector3.right:-Vector3.forward)*13;
            var drop=Up*(VillagePlan.HighwayY-VillagePlan.Ground);
            int Section(Vector3 a,Vector3 b,float wheel)
            {
                int i=positions.Count;
                positions.Add(a*unit);positions.Add(b*unit);
                tones.Add(new Vector4(-.1f,0,wheel,(int)paint));
                tones.Add(new Vector4(-2.1f,0,wheel,(int)paint));
                if(road==0)
                {
                    Add(a+verge-drop,-.1f);Add(b-verge-drop,-2.1f);
                }
                return i;
            }
            // Сохраняем исходную сетку сечений внутри игрового окна,
            // включая крайние точки при неполном шаге у конца дороги.
            int Next(int s)=>Mathf.Min(s+12,s<beginInner ? Mathf.Min(stop,beginInner) :
                s<endInner ? Mathf.Min(stop,endInner) : stop);
            for(int s=start;;s=Next(s))
            {
                if(!sections.TryGetValue((road,s),out var section))
                {
                    float track=plan.StreetEdges(road,s,out var left,out var right);
                    sections.Add((road,s),section=(left,right,track));
                }
                var (a,b,wheel)=section;
                var middle=(a+b)*.5f;
                bool inner=s>=beginInner && s<=endInner && Within(middle,64,Range+Margin);
                bool inRange=inner || outer;
                if(inRange && prevInRange && !(outer && inner && prevInner))
                {
                    // Дублируем одно сечение на стыке, сам участок только один.
                    if(prev<0)prev=Section(lastA,lastB,lastWheel);
                    int i=Section(a,b,wheel);
                    Quad(prev,prev+1,i+1,i);
                    if(road==0)
                    {
                        Quad(prev+2,prev,i,i+2);
                        Quad(prev+1,prev+3,i+3,i+1);
                    }
                    prev=i;
                }
                else prev=-1;
                prevInner=inner;prevInRange=inRange;
                lastA=a;lastB=b;lastWheel=wheel;
                if(s==stop)break;
            }
        }
        if(!outer)lostServices.Clear();
        for(int i=0;i<plan.houses.Length;i++)
        {
            var h=plan.houses[i];
            if(!outer && RoofGone(i)) lostServices.Add(h.World(h.layout.X(h.layout.axis-9),36,-h.Z-1));
            // У длинного огорода ближняя межа может быть в пределах
            // выстрела, даже когда сам дом стоит далеко за ней.
            var bounds=plan.LotBounds(i);
            var nearest=new Vector3(Mathf.Clamp(origin.x/unit,bounds.xMin,bounds.xMax),0,
                Mathf.Clamp(origin.z/unit,bounds.yMin,bounds.yMax));
            bool whole=!Within(nearest,16,radius);
            if(whole && !outer)continue;
            int start=positions.Count,face=indices.Count;
            bool missing=RoofGone(i);
            if(whole && distantLots[i] is Lot lot && lot.missing==missing)
            {
                positions.AddRange(lot.points);
                tones.AddRange(lot.tags);
                foreach(int index in lot.faces)indices.Add(start+index);
                continue;
            }
            if(h.HasRoof && !missing && (whole || Include(h.center,h.X+h.Z))) House(h,outer);
            Yard(i,outer,whole);
            var plants=plan.BorderPlantsAt(i);
            for(int j=0;j<plants.Count;j++)
            {
                var (root,height)=plants[j];
                if(!whole && !Include(root,12))continue;
                if(outer)DistantTree(root,height,TreeGenerator.Kind.Orchard);
                else Tree(root,height);
            }
            if(whole)
            {
                int count=positions.Count-start;
                var saved=new Lot {missing=missing,points=new Vector3[count],tags=new Vector4[count],
                    faces=new int[indices.Count-face]};
                positions.CopyTo(start,saved.points,0,count);
                tones.CopyTo(start,saved.tags,0,count);
                for(int j=0;j<saved.faces.Length;j++)saved.faces[j]=indices[face+j]-start;
                distantLots[i]=saved;
            }
        }
        Landmarks(outer);
        foreach(var frame in plan.nets)
        {
            if(!Include(frame.Center,frame.length*.5f+2))continue;
            var a=(Vector3)frame.a+new Vector3(.5f,0,.5f);
            var b=(Vector3)frame.b+new Vector3(.5f,0,.5f);
            var topA=a+Up*(frame.Top+1-a.y);
            var topB=b+Up*(frame.Top+1-b.y);
            var side=frame.axis*.55f;
            var normal=Vector3.Cross(Up,frame.axis);
            Face(a-side,a+side,topA+side,topA-side,normal,.32f,Trim,Finish.Zinc);
            Face(b-side,b+side,topB+side,topB-side,normal,.32f,Trim,Finish.Zinc);
            Face(topA-Up,topB-Up,topB,topA,normal,.4f,Trim,Finish.Zinc);
            var drop=Up*(frame.Top-frame.bottom);
            Face(topA-drop-Up,topB-drop-Up,topB-drop,topA-drop,normal,.4f,Trim,Finish.Zinc);
        }
        var poles=plan.PowerPoles;
        for(int i=0;i<poles.Count;i++)
        {
            var pole=poles[i];
            if(!Include(pole.foot,10)) continue;
            var p=(Vector3)pole.foot+Vector3.one*.5f;
            var top=p+Vector3.up*(pole.height+1);
            Strip(p,top,.5f,.5f,.13f);
            var endCap=(Vector3)pole.arm*.5f;
            Wire(top+pole.Offset(plan.ArmStart)-endCap,top+pole.Offset(plan.ArmEnd)+endCap,.5f);
        }
        for(int i=0;i<plan.cables.Count;i++)
        {
            var (a,b,sag)=plan.cables[i];
            if(lostServices.Contains(b))continue;
            if(!Include(((Vector3)a+b)*.5f,(b-a).magnitude*.5f)) continue;
            // Стояк у карниза опускается до щитка.
            Vector3 clamp=new Vector3(.5f,1.2f,.5f);
            Vector3 start=(Vector3)a+clamp;
            if(i>=plan.TrunkCount)
            {
                if(plan.IsMast(a))Strip(start-Up*36,start,.5f,.5f,.15f);
                if(plan.IsMast(b)){var endPoint=(Vector3)b+Vector3.one*.5f; Strip(endPoint-Up*22,endPoint,.5f,.5f,.15f);}
            }
            int segments=outer ? 5 : 10;
            for(int k=1;k<=segments;k++)
            {
                float t=k/(float)segments;
                var end=Vector3.Lerp(a,b,t)+clamp-Vector3.up*(4*sag*t*(1-t));
                Wire(start,end,.20f);
                start=end;
            }
        }
    }

    // Реальная стенка зоны участвует в Z-тесте и перекрывает дальний луч.
    void Perimeter()
    {
        if(!plan.Shell(plan.InsideRadius))return;
        const int steps=512;
        var center=new Vector3(plan.impact.x+.5f,0,plan.impact.z+.5f);
        var top=Vector3.up*(VillagePlan.Ground+73);
        var first=center+Vector3.right*plan.InsideRadius;
        var a=first;
        for(int i=1;i<=steps;i++)
        {
            float angle=2*Mathf.PI*i/steps;
            var b=i==steps ? first : center+new Vector3(Mathf.Cos(angle),0,Mathf.Sin(angle))*plan.InsideRadius;
            int n=positions.Count;
            Add(a,.18f,0,17);Add(b,.18f,0,17);Add(b+top,.18f,0,17);Add(a+top,.18f,0,17);
            Quad(n,n+1,n+2,n+3);
            a=b;
        }
    }

    internal void RoadShrub(Vector3Int root,int height)=>DistantTree(root,height,TreeGenerator.Kind.Orchard);

    void Tree(Vector3Int root,int height)
    {
        bool distant=((Vector3)root*unit-origin).sqrMagnitude>98*98;
        if(height>12)
        {
            Canopy(root,height,TreeGenerator.Kind.Orchard,distant,true);
            return;
        }

        // Побеги ограды в пределах пяти клеток от корня (BorderReach).
        var p=(Vector3)root+Vector3.one*.5f;
        int r=height>=8 ? 2 : 1;
        PlantBlock(p,0,height-r,0,0,.14f,true);
        PlantBlock(p,Mathf.Max(1,height-2*r-1),height,r,r,.41f);
        int start=(int)(VoxelRenderer.Hash(root.x,79,root.z)*4);
        for(int i=0;i<(distant ? 2 : 4);i++)
        {
            int side=(start+i*3)&3;
            float f=VoxelRenderer.Hash(root.x,32+i,root.z);
            var axis=(side&1)==0 ? Vector3.right : Vector3.forward;
            var tip=p+axis*((side<2 ? 1 : -1)*r);
            int top=Mathf.Min(height,3+(int)(f*(height-2)));
            PlantBlock(tip,Mathf.Max(1,top-4),top,side%2==0?r:1,side%2==0?1:r,.23f+f*.23f);
        }
    }

    void Add(Vector3 point,float tone,float side=0,int kind=0,Finish paint=Finish.Raw)
    {
        positions.Add(point*unit);
        tones.Add(new Vector4(tone,side*unit,kind,(int)paint));
    }

    void Strip(Vector3 a,Vector3 b,float ra,float rb,float tone)
    {
        int i=positions.Count;
        Add(a,tone,-ra,Post,Finish.Umber); Add(a,tone,ra,Post,Finish.Umber); Add(b,tone,rb,Post,Finish.Umber); Add(b,tone,-rb,Post,Finish.Umber);
        Quad(i,i+1,i+2,i+3);
    }

    void Wire(Vector3 a,Vector3 b,float thickness)
    {
        int i=positions.Count;
        var v=Vector3.up*thickness;
        Add(a-v,.08f,0,Cable,Finish.Tar); Add(a+v,.08f,0,Cable,Finish.Tar); Add(b+v,.08f,0,Cable,Finish.Tar); Add(b-v,.08f,0,Cable,Finish.Tar);
        Quad(i,i+1,i+2,i+3);
    }

    void Quad(int a,int b,int c,int d)
    {
        indices.Add(a); indices.Add(b); indices.Add(c);
        indices.Add(a); indices.Add(c); indices.Add(d);
    }

    internal void Dispose()
    {
        figures.Dispose();
        obstacles.Clear();
        if(mesh) Object.Destroy(mesh);
        mesh=null;
        plan=null;
        gardens=woods=hills=null;
        distantLots=null;
        sections.Clear();
        vista.Dispose();
    }
}
