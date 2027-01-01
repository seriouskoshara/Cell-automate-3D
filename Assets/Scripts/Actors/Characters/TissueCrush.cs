using Unity.Collections;
using Unity.Jobs;
using UnityEngine;

internal sealed partial class TissueBody
{
    // В отличие от снаряда, у всего предмета один запас работы. Мысленно
    // продвигаем его от первого касания вдоль относительной скорости.
    // Боксы сохраняют разрывы в форме. На широкой грани работа расходуется
    // сразу на много ячеек, узкое ребро при той же энергии проходит глубже.
    bool Crush(in BodyManager.Strike strike,float amount)
    {
        if(!Alive || !actor || strike.unit<=0 || strike.axis==default)return false;
        float side=actor.ModelUnit/(16*strike.unit);
        float volume=side*side*side*Mathf.Abs(actor.transform.localToWorldMatrix.determinant);
        if(!(volume>0))return false;
        // Баланс: одна единица урона может вытеснить 0,15 мировой клетки
        // ткани единичной прочности. Глубина деформации растёт со скоростью.
        float work=amount*.15f/volume;
        if(work<1)return false;
        float depth=Mathf.Min(8,Mathf.Sqrt(amount)*.4f);
        Vector3 travel=strike.axis*(depth*strike.unit);
        using var pages=new NativeList<ShotLayers.Page>(64,Allocator.TempJob);
        using var materials=new NativeList<byte>(64*512,Allocator.TempJob);
        using var heads=new NativeList<int>(132,Allocator.TempJob);
        using var cells=new NativeList<ShotLayers.Cell>(4096,Allocator.TempJob);
        var layers=new ShotLayers{pages=pages,materials=materials,heads=heads,cells=cells,length=depth*16};
        var bounds=Outside;
        foreach(var entry in strike.boxes)
        {
            var box=entry.box;
            if(!box || !box.enabled)continue;
            var center=strike.origin+strike.rotation*box.center;
            var path=new ActorSweep(center,travel,box.size,strike.rotation,false);
            if(!path.bounds.Intersects(bounds))continue;
            var limit=new ActorSweep.Hit{time=float.PositiveInfinity};
            Sweep(path,ref limit,layers);
        }
        if(pages.IsEmpty)return false;
        layers.Run();
        int before=Removed;
        var hits=cells.AsArray();
        for(int layer=0;layer<heads.Length && work>0;layer++)
        for(int index=heads[layer];index>=0 && work>0;)
        {
            var cell=hits[index];
            index=cell.next;
            var grid=volumes[cell.volume].grid;
            // Участки соседних боксов могут перекрываться. Уже снятая
            // клетка ничего не стоит и не попадает в счётчик второй раз.
            if(Remove(grid,cell.at,true,out float cost)==0)continue;
            if(before==Removed-1)LastPart=grid.id;
            work-=cost;
        }
        if(before==Removed)return false;
        Pending=true;
        return true;
    }
}
