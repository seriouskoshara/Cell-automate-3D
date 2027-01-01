using UnityEngine;

internal sealed partial class VillagePopulation
{
    internal sealed partial class Creature
    {
        internal int wing;
        internal bool support;
    }

    // В одной метровой полосе порядок стабилен по ID. Дальние не мешают
    // ближним, а отступивший освобождает место для следующего.
    // У атакующих преимущество в одну полосу. Пара сантиметров до цели
    // не меняет местами уже занявшего фланг бойца и подмену из резерва.
    static int Band(Creature c)=>Mathf.FloorToInt(Flat(c.position-c.lastSeen).magnitude)+(c.tactics.reserve?1:0);
    static bool Ranged(Creature c)=>c.substance!=0 && (c.emission is Emission.Jet or Emission.Projectile) &&
        c.reserve>=1 && !c.tactics.rush;

    void Formation(Creature c)
    {
        bool gun=c.rifle!=null;
        bool wolf=c.kind==Species.Wolf;
        bool runner=c.Person || c.kind==Species.Dog || wolf;
        if(!runner) return;
        int guns=0,earlier=0,band=Band(c);
        Vector3 center=default;
        foreach(var a in Near(c.position,20))
        {
            if(!a.Alive || a.morale.fleeing || !a.visible || a.target!=c.target || a.growing>0 ||
                (c.position-a.position).sqrMagnitude>20*20) continue;
            if(a.rifle!=null)
            {
                if(wolf) continue;
                guns++;
                center+=a.position;
                if(gun && a.id<c.id) earlier++;
            }
            else if(!gun && a!=c && !a.tactics.Withdrawing && !Ranged(a) && (wolf ? a.kind==Species.Wolf && a.pack==c.pack :
                a.Person || a.kind==Species.Dog))
            {
                int other=Band(a);
                if(other<band || other==band && a.id<c.id) earlier++;
                if(earlier>=3 && !c.tactics.rush) break;
            }
        }
        c.tactics.reserve=!gun && earlier>=3 && !c.tactics.rush;
        c.support=gun && earlier%2==1;
        if(gun)
        {
            if(guns<2) { c.wing=0;return; }
            Vector3 offset=c.position-center/guns;
            float lateral=Vector3.Dot(offset,Vector3.Cross(Vector3.up,c.facing));
            c.wing=Mathf.Abs(lateral)>.1f ? (lateral>0?1:-1) : earlier%2==0?1:-1;
        }
        else
        {
            // При наличии стрелка оставляем середину свободной. Без него
            // первый преследователь идёт прямо, следующие расходятся.
            int order=c.tactics.reserve?0:(earlier+(guns>0?1:0))%3;
            c.wing=order==0?0:order%2==0?1:-1;
        }
    }

    void SpaceOut(Creature c,float distance)
    {
        // Ждём на своей стороне. Не перебираем шаги назад каждый кадр у стены.
        ref var t=ref c.tactics;
        bool ranged=Ranged(c);
        float radius=ranged?6:4+(c.id%3)*.65f;
        var goal=c.position;
        if(distance>radius+.5f) goal=c.lastSeen-c.facing*radius;
        else if(distance<radius-1 && Backstep(c,1.4f,out var back)) goal=back;
        // Тормозим на месте. Не тянем бойца к координате, в которой он
        // принял решение ждать, после его шага в сторону или толчка.
        t.holding=goal==c.position;
        t.point=goal;
        t.spacing=ranged?Intent.KeepRange:Intent.Hold;
    }

    void Intercept(Creature c,float range,ref Vector3 goal)
    {
        if(!c.Person && c.kind is not (Species.Wolf or Species.Dog or Species.Fox or Species.Cat)) return;
        if(c.tool!=null && c.target!=null)
        {
            var line=Flat(c.lastSeen-c.position).normalized;
            float gap=range-c.body.radius-c.target.radius;
            if(gap<c.Gear.inner)
            {
                var back=c.position-line*(c.Gear.inner-gap+.45f);
                if(!c.body.Fits(back,vs))
                    back=c.position+Vector3.Cross(line,Vector3.up)*(c.id%2==0?1:-1);
                if(Loaded(back) && c.body.Fits(back,vs))
                {
                    c.intent=Intent.Reposition;
                    goal=back;
                    return;
                }
            }
        }
        // На подступах срезать путь движущейся цели. Вблизи сомкнуться,
        // иначе постоянная боковая поправка уведёт за пределы удара.
        float t=Mathf.Clamp((range-2)/c.speed,0,c.tactics.lead);
        var point=c.lastSeen+Vector3.ClampMagnitude(c.observedSpeed*t,2.4f);
        float width=Mathf.Clamp((range-2.8f)*.7f,0,3.8f);
        // Не менять курс от каждого колебания дальности на границе обхода.
        ref var d=ref c.decision;
        d.flanking=c.wing!=0 && width>(d.flanking?.14f:.49f) && !FailedSide(c,c.wing);
        if(d.flanking)
        {
            var flank=point+Vector3.Cross(Vector3.up,c.facing)*(width*c.wing);
            if(Loaded(flank) && c.body.Fits(flank,vs))
            {
                goal=flank;
                c.intent=Intent.Flank;
                d.intercepting=false;
                return;
            }
            d.flanking=false;
            RememberFailure(c,c.wing);
        }
        if(Loaded(point))
        {
            d.intercepting=(point-c.lastSeen).sqrMagnitude>(d.intercepting?.16f:.64f);
            goal=d.intercepting ? point : c.lastSeen;
            if(d.intercepting) c.intent=Intent.Intercept;
        }
    }

    float Crowding(Creature c,Vector3 at)
    {
        float penalty=0;
        foreach(var a in active)
        {
            if(a==c || !a.Alive) continue;
            float reach=c.body.radius+a.body.radius+.5f;
            if((a.position-at).sqrMagnitude<reach*reach) penalty+=6;
            if(a.rifle!=null && (a.goal-at).sqrMagnitude<reach*reach) penalty+=4;
        }
        return penalty;
    }
}
