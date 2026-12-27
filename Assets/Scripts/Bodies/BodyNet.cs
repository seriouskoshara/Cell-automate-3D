using System.Collections.Generic;
using UnityEngine;

internal static class ChainLink
{
    internal const string Name="ChainLink";
    internal const int Id=24, PostHeight=15, Height=12;

    // a и b — основания опор. У каждой рамы свой уровень и прямоугольный
    // просвет. Его границы одинаковы для стали, проволоки и креплений.
    internal readonly struct Frame
    {
        internal readonly Vector3Int a,b;
        internal readonly int bottom,steps;
        internal readonly Vector3 axis;
        internal readonly float length;
        internal int Top => bottom+Height+1;
        internal float Width => length-3;
        internal Vector3 Center => ((Vector3)a+b)*.5f+new Vector3(.5f,0,.5f);

        internal Frame(Vector3Int a,Vector3Int b,int rise)
        {
            this.a=a; this.b=b;
            bottom=Mathf.Max(a.y,b.y)+1+rise;
            var span=b-a;
            span.y=0;
            steps=Mathf.Abs(span.x)+Mathf.Abs(span.z);
            length=span.magnitude;
            axis=(Vector3)span/length;
        }

        // Растеризация по одной координате за шаг связывает сталь по граням.
        internal Vector3Int Cell(int step,int y)
        {
            int dx=b.x-a.x,dz=b.z-a.z;
            int x=Mathf.RoundToInt((float)step*Mathf.Abs(dx)/steps);
            return new Vector3Int(a.x+(dx<0 ? -x : x),y,a.z+(dz<0 ? x-step : step-x));
        }

        internal Vector3Int Anchor(float along,float down,float edge)
        {
            if (along<edge) return Cell(1,Top-1-Mathf.FloorToInt(down));
            if (along>Width-edge) return Cell(steps-1,Top-1-Mathf.FloorToInt(down));
            int step=Mathf.RoundToInt((1.5f+along)*steps/length);
            return Cell(Mathf.Clamp(step,1,steps-1),down<Height*.5f ? Top : bottom);
        }
    }

    // После поворота на 45° центры кубов лежат в шахматном порядке.
    // Блоки храним в осях ткани, чтобы соседство по граням осталось обычным.
    internal static List<BlockModel.Block> Generate(BlockModel.ClothDefinition pattern,MatDef fabric,
        out Quaternion turn)
    {
        turn=Quaternion.identity;
        int d=pattern.Divisions(fabric);
        float step=1/(Mathf.Sqrt(2)*d);
        int lastX=Mathf.RoundToInt(pattern.width/step)-2, lastY=Mathf.RoundToInt(pattern.height/step)-2;
        if (fabric.clothHole<=0 || lastX<2 || lastY<2) return pattern.Generate(fabric);
        int pitch=Mathf.Clamp(fabric.clothHole,1,10)+1;
        turn=Quaternion.AngleAxis(45,Vector3.back);
        var first=pattern.corner+new Vector3((pattern.width-lastX*step)*.5f,
            -(pattern.height-lastY*step)*.5f,.5f/d);
        var origin=Quaternion.Inverse(turn)*first-Vector3.one*(.5f/d);
        var blocks=new List<BlockModel.Block>();
        for (int y=0;y<=lastY;y++)
        for (int x=y&1;x<=lastX;x+=2)
        {
            int u=(x+y)/2, v=(y-x)/2;
            // Два крайних полуряда образуют непрерывную кромку после обрезки.
            if (x>1 && y>1 && x<lastX-1 && y<lastY-1 && u%pitch!=0 && v%pitch!=0) continue;
            blocks.Add(new BlockModel.Block { min=origin+new Vector3(u,-v,0)/d, divisions=d,
                materialId=fabric.id, clothPin=pattern.pins==BlockModel.ClothPins.TopEdge && y<=1 });
        }
        return blocks;
    }

    internal static void Configure(MatDef material)
    {
        material.kind=MatKind.Cloth;
        material.size=.2f;
        material.clothHole=5;
        material.clothStiffness=.96f;
        material.clothStretch=.5f;
        material.clothSail=.12f;
        material.absorbency=material.flammability=0;
    }
}

public partial class BodyManager
{
    sealed class NetPattern
    {
        public ClothSimulation simulation;
        public Mesh mesh;
        public Material material;
    }

    // Форма зависит от вектора пролёта, а не от положения на карте.
    readonly Dictionary<(Vector3Int span,int divisions,int hole,float unit,MatDef fabric),NetPattern> netPatterns = new();

    void ClearNetPatterns()
    {
        foreach (var pattern in netPatterns.Values)
        {
            Destroy(pattern.mesh);
            Destroy(pattern.material);
        }
        netPatterns.Clear();
        netColumns.Clear();
        netEntries.Clear();
    }

    // Каждое полотно крепится к четырём сторонам своей рамы.
    internal bool InstallNet(WorldController owner,ChainLink.Frame frame,System.Action unload)
    {
        if (!TryInit() || wc!=owner || !PowerLineSettings.Matches(wc.library,ChainLink.Id,MatKind.Cloth)) return false;
        RefreshCollidable();
        var fabric=wc.library.materials[ChainLink.Id];
        var pattern=new BlockModel.ClothDefinition
        {
            pins=BlockModel.ClothPins.Selected, materialId=fabric.id, height=ChainLink.Height
        };
        var span=frame.b-frame.a;
        span.y=0;
        int d=pattern.Divisions(fabric);
        pattern.width=frame.Width;
        if (pattern.width<=0) return false;
        pattern.corner=Vector3.back*(.5f/d);
        float vs=wc.voxelSize;
        var top=frame.Center-frame.axis*(pattern.width*.5f);
        top.y=frame.Top;
        top*=vs;
        var key=(span,d,fabric.clothHole,vs,fabric);
        if (!netPatterns.TryGetValue(key,out var shared))
        {
            var blocks=ChainLink.Generate(pattern,fabric,out var turn);
            if (blocks==null || blocks.Count==0) return false;
            for (int i=0;i<blocks.Count;i++)
            {
                var block=blocks[i];
                var center=turn*block.Box.center;
                if (center.x>=1f/d && center.x<pattern.width-1f/d &&
                    center.y<=-1f/d && center.y>=-pattern.height+1f/d) continue;
                block.clothPin=true;
                blocks[i]=block;
            }
            var rotation=Quaternion.FromToRotation(Vector3.right,span)*turn;
            var model=ClothSimulation.Create(pattern,blocks,wc.library,null,vs,rotation,Vector3.zero);
            if (model==null) return false;
            shared=new NetPattern { simulation=model, mesh=new Mesh { name="Рабица" }, material=new Material(GetClothMaterial()) };
            new ClothSurface().Build(shared.mesh,model,Vector3.zero,staticNet:true);
            shared.mesh.UploadMeshData(true);
            shared.material.enableInstancing=true;
            shared.material.SetTexture("_SurfaceCondition",Texture2D.blackTexture);
            netPatterns.Add(key,shared);
        }
        ApplyClothMaterial(shared.material,fabric);
        var sim=new ClothSimulation(shared.simulation,top);
        var anchors=new Vector3Int[sim.Count];
        for (int i=0;i<sim.Count;i++)
        {
            if (!sim.IsPinned(i)) continue;
            var center=(sim.Position(i)-top)/vs;
            float along=Vector3.Dot(center,frame.axis);
            float down=Mathf.Clamp(-center.y,0,pattern.height-.001f);
            anchors[i]=frame.Anchor(along,down,1f/d);
        }
        // На длинной кромке нагрузка должна успеть дойти до стоек за шаг ткани.
        int iterations=Mathf.Max(clothIterations,Mathf.CeilToInt(pattern.width*d/6));
        AddClothSheet(sim,anchors,top,iterations,1,GetClothMaterial(),unload,net:shared);
        return true;
    }

    // У складки на земле отдельные сегменты дрожат даже в покое. Сравниваем
    // форму через четверть секунды, но не даём уснуть быстро падающему краю.
    bool NetSettled(ClothSheet sheet, float dt)
    {
        var sim = sheet.simulation;
        if (sheet.quietTime == 0)
        {
            sheet.netSample ??= new Vector3[sim.Count];
            for (int i=0; i<sim.Count; i++) sheet.netSample[i] = sim.Position(i);
        }
        sheet.quietTime += dt;
        if (sheet.quietTime < .25f) return false;
        sheet.quietTime = 0;
        float maxShift = wc.voxelSize * .5f;
        float meanShift = sim.MaxSize * .4f;
        float total = 0;
        for (int i=0; i<sim.Count; i++)
        {
            if (sim.Torn(i)) continue;
            float shift = (sim.Position(i) - sheet.netSample[i]).magnitude;
            if (shift > maxShift) return false;
            total += shift;
        }
        return total <= meanShift * (sim.Count - sim.Holes);
    }

    // Навигация проверяет сотни позиций в одном кадре. Перестраиваем индекс
    // при первом запросе после изменения формы или состава оград.
    readonly Dictionary<Vector2Int,int> netColumns = new();
    readonly List<(ClothSheet sheet,int next)> netEntries = new();
    bool netsDirty;

    Vector2Int NetColumn(Vector3 point)
    {
        float width = wc.voxelSize * VoxelWorld.ChunkSize;
        return new Vector2Int(Mathf.FloorToInt(point.x/width),Mathf.FloorToInt(point.z/width));
    }

    void IndexNets()
    {
        netColumns.Clear();
        netEntries.Clear();
        foreach (var sheet in clothSheets)
        {
            if (!sheet.net) continue;
            var bounds = sheet.bounds;
            bounds.center += sheet.origin;
            var lo = NetColumn(bounds.min);
            var hi = NetColumn(bounds.max);
            for (int z=lo.y; z<=hi.y; z++)
            for (int x=lo.x; x<=hi.x; x++)
            {
                var cell = new Vector2Int(x,z);
                int next = netColumns.TryGetValue(cell,out int head) ? head : -1;
                netColumns[cell] = netEntries.Count;
                netEntries.Add((sheet,next));
            }
        }
        netsDirty = false;
    }

    internal static bool NetBlocks(VoxelWorld world,Bounds box) => NetBlocks(world,box,out _);

    // Считаем от исходного числа узлов. Оторванный узел теряет флаг IsPinned
    // и после попадания в проволоку, и после разрушения клетки опоры.
    static bool Taut(ClothSheet sheet)
    {
        if (!sheet.fence) return false;
        int held=0;
        bool overhead=false;
        foreach (int i in sheet.pinnedEdge)
        {
            if (!sheet.simulation.IsPinned(i)) continue;
            held++;
            if (sheet.anchors[i].y==sheet.railY) overhead=true;
        }
        return overhead && 2*held>sheet.pinnedEdge.Length;
    }

    internal static bool NetBlocks(VoxelWorld world,Bounds box,out bool loose,int sill=-1)
    {
        loose=false;
        var manager = Instance;
        if (!manager || manager.w!=world) return false;
        if (manager.netsDirty) manager.IndexNets();
        if (manager.netEntries.Count==0) return false;
        var lo = manager.NetColumn(box.min);
        var hi = manager.NetColumn(box.max);
        for (int z=lo.y; z<=hi.y; z++)
        for (int x=lo.x; x<=hi.x; x++)
        {
            if (!manager.netColumns.TryGetValue(new Vector2Int(x,z),out int entry)) continue;
            while (entry>=0)
            {
                var item = manager.netEntries[entry];
                var bounds = item.sheet.bounds;
                bounds.center += item.sheet.origin;
                if (bounds.Intersects(box) && NetTouches(item.sheet.simulation,box))
                {
                    if (Taut(item.sheet)) return true;
                    if (sill<0 || item.sheet.fence && item.sheet.railY-ChainLink.Height-1==sill)
                        loose=true;
                }
                entry = item.next;
            }
        }
        return false;
    }

    // Для повёрнутого тела переносим отрезок в его локальные оси.
    static bool NetTouches(ClothSimulation sim,Bounds test,Body body=null)
    {
        var inverse = body==null ? Quaternion.identity : Quaternion.Inverse(body.rb.rotation);
        var origin = body==null ? Vector3.zero : body.rb.position;
        test.Expand(sim.Size(0));
        for (int i=0;i<sim.Count;i++)
        {
            if (sim.Torn(i)) continue;
            var center=sim.Position(i);
            if (body!=null) center=inverse*(center-origin);
            float distance=test.SqrDistance(center);
            if (distance==0) return true;
            if (distance>sim.ReachSquared(i)) continue;
            sim.Segment(i,out _,out var rotation,out var size);
            var axis=rotation*(size-Vector3.one*sim.Size(i));
            if (body!=null) axis=inverse*axis;
            if (test.Contains(center-axis*.5f)) return true;
            if (axis.sqrMagnitude>1e-10f && test.IntersectRay(new Ray(center-axis*.5f,axis),out float hit)
                && hit<=axis.magnitude) return true;
        }
        return false;
    }
}
