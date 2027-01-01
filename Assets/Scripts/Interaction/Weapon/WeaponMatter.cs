using UnityEngine;

// Обе половины пары хранят одну ссылку. Автоматический перелом после второго
// выстрела не сбрасывает уже летящие заряды, а ручной отменяет неполную пару.
internal sealed class SpatialExchange
{
    internal Vector3Int? first, second;
    internal Color tint;
    internal float radius=16;
    internal string result;
}

public partial class FreeParticles
{
    internal float Resistance(int i)
    {
        byte id=w.g[i];
        if(id==0) return 0;
        float remainder=dmgMat[i]==id ? 1-dmg[i]/255f : 1;
        return Mathf.Max(.01f,strength[id])*remainder;
    }

    // Неполное пробитие использует общий счётчик повреждений твёрдой клетки.
    internal bool BreakLayer(int i,ref float power)
    {
        byte id=w.g[i];
        if(id==0) return true;
        if(id==hull || float.IsInfinity(strength[id]) || power<=0 || power<threshold[id]) return false;
        float cost=Resistance(i);
        if(power<cost && (reg.kind[id]!=MatKind.Solid || !ApplyDamage(i,id,strength[id],power)))
            return false;
        power=Mathf.Max(0,power-cost);
        return true;
    }

    internal void ForgetDamage(int i)
    {
        if(dmgMat[i]!=0) {dmgMat[i]=0;dmg[i]=0;}
        if(charred[i]!=0) charred[i]=0;
    }

    internal void ExchangeCells(int a,int b)
    {
        if(!ops.previewOnly)
        {
            if(w.g[a]!=0 && reg.kind[w.g[a]]==MatKind.Solid) SupportEvents.Lost(a);
            if(w.g[b]!=0 && reg.kind[w.g[b]]==MatKind.Solid) SupportEvents.Lost(b);
        }
        ops.Swap(a,b);
        if(dmgMat[a]!=0 || dmgMat[b]!=0)
        {
            (dmgMat[a],dmgMat[b])=(dmgMat[b],dmgMat[a]);
            (dmg[a],dmg[b])=(dmg[b],dmg[a]);
        }
        if(charred[a]!=0 || charred[b]!=0) (charred[a],charred[b])=(charred[b],charred[a]);
        w.TouchAwake(a);
        w.TouchAwake(b);
    }

    internal bool Eject(int i,Vector3 mouth,Vector3 velocity)
    {
        if(!Emit(i,velocity)) return false;
        int k=count-1;
        px[k]=mouth.x;py[k]=mouth.y;pz[k]=mouth.z;
        ForgetDamage(i);
        w.TouchAwake(i);
        return true;
    }
}

public partial class Projectiles
{
    static Vector3 Center(Vector3Int q)=>(Vector3)q+Vector3.one*.5f;

    // Пустая клетка перед гранью контакта. При запуске в воздухе используем
    // само место срабатывания. Не переносим содержимое за препятствие.
    Vector3 Outlet(P p)
    {
        var q=Vector3Int.FloorToInt(p.pos);
        if(Editable(q,out int i) && w.g[i]==0) return p.pos;
        return p.lastFree??(p.pos-p.vel.normalized);
    }

    bool PutPortion(Vector3Int q,byte id,ref float left,Color tint)
    {
        if(left<=0 || !Editable(q,out int i) || w.g[i]!=0) return false;
        float amount=Mathf.Min(1,left);
        Deposit(Center(q),id,0,amount,tint);
        if(w.g[i]!=id) return false;
        w.TouchAwake(i);
        left-=amount;
        return true;
    }

    // Сначала заполняем освобождённый объём. Избыток выходит наружу.
    void Fill(P p,float left,System.Collections.Generic.List<Vector3Int> cavity=null,Vector3 escape=default)
    {
        if(left<=0 || p.body==0 || p.body>=reg.n) return;
        if(cavity!=null)
            foreach(var q in cavity)
            {
                PutPortion(q,p.body,ref left,p.look.core);
                if(left<=0) return;
            }
        var start=Vector3Int.FloorToInt(Outlet(p));
        var back=-Axis(p.vel);
        for(int layer=0;layer<=5 && left>0;layer++)
        for(int z=-layer;z<=layer && left>0;z++)
        for(int y=-layer;y<=layer && left>0;y++)
        for(int x=-layer;x<=layer && left>0;x++)
        {
            var d=new Vector3Int(x,y,z);
            if(Mathf.Abs(x)+Mathf.Abs(y)+Mathf.Abs(z)!=layer || Vector3.Dot(d,back)<0) continue;
            // Пролитый заряд отражателя не должен перехватывать свою
            // же оболочку на первом шаге после отражения.
            if(escape!=Vector3.zero && p.lastFree.HasValue)
            {
                var offset=Center(start+d)-p.lastFree.Value;
                var closest=escape*Mathf.Max(0,Vector3.Dot(offset,escape));
                if((offset-closest).sqrMagnitude<1) continue;
            }
            PutPortion(start+d,p.body,ref left,p.look.core);
        }
    }

    void ExchangeAt(P p,Vector3Int point)
    {
        var pair=p.round.exchange;
        if(pair==null || pair.result!=null) return;
        if(p.round.side==0)
        {
            if(pair.first.HasValue) return;
            pair.first=point;
        }
        else
        {
            if(pair.second.HasValue) return;
            pair.second=point;
        }
        pair.tint=p.look.Impact;
        pair.radius=Mathf.Min(pair.radius,p.round.radius);
        if(!pair.first.HasValue || !pair.second.HasValue) return;
        Vector3Int a=pair.first.Value,b=pair.second.Value;
        if((a-b).sqrMagnitude<=4*pair.radius*pair.radius) {pair.result="Области пересеклись";return;}
        int n=Mathf.CeilToInt(pair.radius);
        // Проверяем обе области до первой перестановки. Выгруженные колонки
        // не должны обращаться к чужим слотам кольцевого буфера.
        affected.Clear();
        for(int z=-n;z<=n;z++)
        for(int y=-n;y<=n;y++)
        for(int x=-n;x<=n;x++)
        {
            var d=new Vector3Int(x,y,z);
            if(d.sqrMagnitude>pair.radius*pair.radius) continue;
            if(!Editable(a+d,out int i) || !Editable(b+d,out int j))
            {
                pair.result="Обмен заблокирован";
                return;
            }
            if(w.g[i]!=0 || w.g[j]!=0)affected.Add(d);
        }
        pair.result="Области обменены";
        // Снимаем обе поверхности до обмена. Второй контакт уже открыт в Finish.
        foreach(var d in affected)fx.waves.Changed(point+d);
        var other=point==a?b:a;
        using(fx.waves.Begin(other,Axis(-p.vel),fx.waves.Current,area:true))
            foreach(var d in affected)fx.waves.Changed(other+d);
        foreach(var d in affected)
        {
            var u=a+d;
            var v=b+d;
            fp.ExchangeCells(w.Idx(u.x,u.y,u.z),w.Idx(v.x,v.y,v.z));
        }
        fx.Flash(Center(a),pair.tint,1.8f);
        fx.Flash(Center(b),pair.tint,1.8f);
        Pulse(p,Center(a),GunCard.Exchange,-p.vel);
        Pulse(p,Center(b),GunCard.Exchange,p.vel);
    }
}
