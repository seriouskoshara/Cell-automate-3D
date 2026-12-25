using System.Collections.Generic;
using UnityEngine;

internal static class ChainLink
{
    internal const string Name="ChainLink";
    internal const int Id=24, Height=14;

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
    // Обычное полотно с выбранными креплениями вдоль двух боковых кромок.
    internal bool InstallNet(WorldController owner,Vector3Int a,Vector3Int b,System.Action unload)
    {
        if (!TryInit() || wc!=owner || !PowerLineSettings.Matches(wc.library,ChainLink.Id,MatKind.Cloth)) return false;
        RefreshCollidable();
        var fabric=wc.library.materials[ChainLink.Id];
        var pattern=new BlockModel.ClothDefinition
        {
            pins=BlockModel.ClothPins.Selected, materialId=fabric.id, height=ChainLink.Height
        };
        Vector3 span=b-a;
        float d=pattern.Divisions(fabric);
        float width=span.magnitude*(1-1/Mathf.Max(Mathf.Abs(span.x),Mathf.Abs(span.z)));
        pattern.width=Mathf.Round(width*d)/d;
        pattern.corner=Vector3.back*(.5f/d);
        var blocks=ChainLink.Generate(pattern,fabric,out var turn);
        if (blocks==null || blocks.Count==0) return false;
        for (int i=0;i<blocks.Count;i++)
        {
            var block=blocks[i];
            var center=turn*block.Box.center;
            bool left=center.x<1/d;
            if (!left && center.x<pattern.width-1/d) continue;
            block.clothPin=true;
            blocks[i]=block;
        }
        float vs=wc.voxelSize;
        var top=((Vector3)a+new Vector3(.5f,ChainLink.Height+1,.5f)+(span-span.normalized*pattern.width)*.5f)*vs;
        var sim=ClothSimulation.Create(pattern,blocks,wc.library,null,vs,Quaternion.FromToRotation(Vector3.right,span)*turn,top);
        if (sim==null) return false;
        var anchors=new Vector3Int[sim.Count];
        for (int i=0;i<sim.Count;i++)
        {
            if (!sim.IsPinned(i)) continue;
            var center=(sim.Position(i)-top)/vs;
            bool left=Vector3.Dot(center,span.normalized)<pattern.width*.5f;
            anchors[i]=(left ? a : b)+Vector3Int.up*(ChainLink.Height+1+Mathf.FloorToInt(center.y));
        }
        // На длинной кромке нагрузка должна успеть дойти до стоек за шаг ткани.
        int iterations=Mathf.Max(clothIterations,Mathf.CeilToInt(pattern.width*d/6));
        AddClothSheet(sim,anchors,top,iterations,1,GetClothMaterial(),unload);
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

    // Крупное тело упирается в уцелевшие сегменты. Снаряды проверяются точным лучом ткани.
    internal static bool NetBlocks(VoxelWorld world,Bounds box)
    {
        var manager=Instance;
        if (!manager || manager.w!=world) return false;
        foreach (var sheet in manager.clothSheets)
        {
            if (!sheet.fence) continue;
            var bounds=sheet.mesh.bounds;
            bounds.center+=sheet.origin;
            if (!bounds.Intersects(box)) continue;
            var sim=sheet.simulation;
            var test=box;
            test.Expand(sim.Size(0));
            for (int i=0;i<sim.Count;i++)
            {
                if (sim.Torn(i)) continue;
                float distance=test.SqrDistance(sim.Position(i));
                if (distance==0) return true;
                if (distance>sim.ReachSquared(i)) continue;
                sim.Segment(i,out var center,out var rotation,out var size);
                var axis=rotation*(size-Vector3.one*sim.Size(i));
                if (test.Contains(center-axis*.5f)) return true;
                if (axis.sqrMagnitude>1e-10f && test.IntersectRay(new Ray(center-axis*.5f,axis),out float hit)
                    && hit<=axis.magnitude) return true;
            }
        }
        return false;
    }
}
