using System;
using System.Collections.Generic;

internal enum GunNode { Receiver, Barrel }
internal enum GunOp
{
    Speed, Gravity, Power, Damage, Radius, Volume, Impulse, Size,
    Split, Multiply, Trail, Wave, Guide, Fan, Converge, Timer, Contact, Alternate, Repeat,
    Mass, Strength, Elasticity, Stability, Coating, Rate, Duration,
    Merge, RandomSubset, Amplify, Mirror, Rotate, Ring, Sequence, Jitter, SideTrail, Seek,
    Immediate, Remote, OnImpact, Spiral, Return, Bounce, Pierce
}

internal readonly struct GunStep
{
    internal readonly GunOp op;
    internal readonly float value;
    internal GunStep(GunOp op,float value=1) { this.op=op; this.value=value; }

    internal string Title(MaterialLibrary lib)
    {
        string amount=$" ×{value:0.##}";
        if(op is GunOp.Trail or GunOp.SideTrail or GunOp.Seek && (int)value>=lib.materials.Count) return "Материал удалён";
        return op switch {
            GunOp.Speed=>"Скорость"+amount, GunOp.Gravity=>"Тяжесть"+amount,
            GunOp.Power=>"Пробитие"+amount, GunOp.Damage=>"Урон"+amount,
            GunOp.Radius=>"Радиус"+amount, GunOp.Volume=>"Объём"+amount,
            GunOp.Impulse=>"Толчок"+amount, GunOp.Size=>"Размер"+amount,
            GunOp.Split=>"Деление"+amount, GunOp.Multiply=>"Копии"+amount,
            GunOp.Trail=>"След · "+lib.materials[(int)value].name,
            GunOp.Wave=>"Волна", GunOp.Guide=>"Доведение", GunOp.Fan=>"Веер",
            GunOp.Converge=>"Сведение", GunOp.Timer=>"Таймер 0,3 с",
            GunOp.Contact=>"Контакт", GunOp.Alternate=>"Через один", GunOp.Repeat=>"Повтор",
            GunOp.Mass=>"Масса"+amount, GunOp.Strength=>"Прочность"+amount,
            GunOp.Elasticity=>"Упругость"+amount, GunOp.Stability=>"Стабилизация"+amount,
            GunOp.Coating=>"Покрытие"+amount, GunOp.Rate=>"Частота"+amount, GunOp.Duration=>"Время"+amount,
            GunOp.Merge=>"Слияние", GunOp.RandomSubset=>"Случ. часть", GunOp.Amplify=>"Следующий ×2",
            GunOp.Mirror=>"Зеркало", GunOp.Rotate=>"Поворот 45°", GunOp.Ring=>"Кольцо",
            GunOp.Sequence=>"По очереди", GunOp.Jitter=>"Случ. пауза",
            GunOp.SideTrail=>"По бокам · "+lib.materials[(int)value].name,
            GunOp.Immediate=>"Сразу у дула",
            GunOp.Seek=>"Искать · "+lib.materials[(int)value].name, GunOp.Remote=>"По выстрелу",
            GunOp.OnImpact=>"След. при ударе", GunOp.Spiral=>"Спираль", GunOp.Return=>"Возврат",
            GunOp.Bounce=>"Рикошет", GunOp.Pierce=>"Сквозной",
            _=>throw new ArgumentOutOfRangeException()
        };
    }
}

// Один экземпляр на весь забег. Ориентация хранится отдельно от выпавшей последовательности.
internal sealed class GunArtifact
{
    internal readonly GunNode node;
    readonly GunStep[] steps;
    internal int Count=>steps.Length;
    internal GunStep Read(int i,bool reverse)=>steps[reverse ? Count-1-i : i];
    internal GunArtifact(GunNode node,params GunStep[] steps)
    {
        this.node=node;
        this.steps=(GunStep[])steps.Clone();
    }

    static readonly GunOp[] barrel={GunOp.Split,GunOp.Multiply,GunOp.Wave,GunOp.Guide,
        GunOp.Fan,GunOp.Converge,GunOp.Timer,GunOp.Contact,GunOp.Alternate,GunOp.Repeat,
        GunOp.Merge,GunOp.RandomSubset,GunOp.Amplify,GunOp.Mirror,GunOp.Rotate,GunOp.Ring,
        GunOp.Sequence,GunOp.Jitter,GunOp.Immediate,GunOp.Remote,GunOp.OnImpact,GunOp.Spiral,GunOp.Return,
        GunOp.Bounce,GunOp.Pierce};
    static readonly GunOp[] receiver={GunOp.Speed,GunOp.Gravity,GunOp.Power,GunOp.Damage,
        GunOp.Radius,GunOp.Volume,GunOp.Impulse,GunOp.Size,GunOp.Repeat,
        GunOp.Mass,GunOp.Strength,GunOp.Elasticity,GunOp.Stability,GunOp.Coating,GunOp.Rate,GunOp.Duration};
    internal static GunArtifact Generate(int seed,int number,GunNode node,MaterialLibrary library)
    {
        var rng=new SimRandom((uint)seed);
        rng.Seed(1931+(int)node,number);
        var result=new GunStep[2+rng.Ri(3)];
        if(node==GunNode.Receiver)
        {
            for(int i=0;i<result.Length;i++)
            {
                var op=receiver[rng.Ri(receiver.Length)];
                if(i==0 && op==GunOp.Repeat) op=GunOp.Damage;
                float factor=i>0 && rng.Ri(4)==0 ? .75f : rng.Ri(2)==0 ? 1.5f : 2;
                result[i]=new GunStep(op,factor);
            }
        }
        else
        {
            var trails=new List<int>();
            for(int i=1;i<library.materials.Count && i<256;i++)
                if(library.materials[i].kind is MatKind.Liquid or MatKind.Powder or MatKind.Effect or MatKind.Gas)
                    trails.Add(i);
            for(int i=0;i<result.Length;i++)
            {
                if(trails.Count>0 && rng.Ri(4)==0)
                    result[i]=new GunStep(rng.Ri(3)==0 ? GunOp.SideTrail : GunOp.Trail,trails[rng.Ri(trails.Count)]);
                else if(library.materials.Count>1 && rng.Ri(10)==0)
                    result[i]=new GunStep(GunOp.Seek,1+rng.Ri(Math.Min(255,library.materials.Count-1)));
                else
                {
                    var op=barrel[rng.Ri(barrel.Length)];
                    result[i]=new GunStep(op,op==GunOp.Split ? 4 : op==GunOp.Multiply ? 2 : 1);
                }
            }
            // Хотя бы один эффект работает на одиночной пуле без других находок.
            if(!Array.Exists(result,s=>s.op is GunOp.Split or GunOp.Multiply or GunOp.Trail or GunOp.Wave or GunOp.Guide or GunOp.Spiral or GunOp.Bounce or GunOp.Pierce or GunOp.SideTrail or GunOp.Seek))
                result[rng.Ri(result.Length)]=new GunStep(GunOp.Split,4);
        }
        return new GunArtifact(node,result);
    }
}

internal sealed class ArtifactRack
{
    internal const int Cost=1;
    internal const int Slots=3;
    internal int shards;
    internal readonly List<GunArtifact> items=new();
    readonly List<bool> reversed=new();
    // В каждой паре патрон/дуло своя очередь. Ноль означает пустое гнездо.
    readonly int[,,] sockets=new int[2,2,Slots];
    internal ArtifactRack Copy()
    {
        var copy=new ArtifactRack {shards=shards};
        copy.items.AddRange(items);
        copy.reversed.AddRange(reversed);
        Array.Copy(sockets,copy.sockets,sockets.Length);
        return copy;
    }
    internal int Add(GunArtifact item)
    {
        reversed.Add(false);
        items.Add(item);
        return items.Count-1;
    }
    internal int At(GunNode node,int side,int slot)=>sockets[(int)node,side,slot]-1;
    internal bool Reversed(int id)=>reversed[id];
    internal void Flip(int id)=>reversed[id]=!reversed[id];
    internal GunStep Step(int id,int i)=>items[id].Read(i,reversed[id]);
    internal void Put(GunNode node,int side,int slot,int id)
    {
        if(id>=0)
        {
            if(items[id].node!=node) throw new ArgumentException("Неверный узел");
            for(int r=0;r<2;r++)
            for(int s=0;s<Slots;s++)
                if(At(node,r,s)==id) sockets[(int)node,r,s]=sockets[(int)node,side,slot];
        }
        sockets[(int)node,side,slot]=id+1;
    }
    internal void Clear()=>Array.Clear(sockets,0,sockets.Length);
}
