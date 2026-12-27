using UnityEngine;

internal sealed partial class VillagePopulation
{
    internal sealed partial class Creature
    {
        internal int wing;
        internal bool support;
    }

    // Временная группа существует, пока соседи наблюдают одну цель.
    // Номер стабилен при перестановке active и не требует ссылок на спящих.
    void Formation(Creature c)
    {
        bool gun=c.rifle!=null;
        bool wolf=c.kind==Species.Wolf;
        bool runner=c.Person || c.kind==Species.Dog || wolf;
        if(!runner) return;
        int guns=0,earlier=0;
        Vector3 center=default;
        foreach(var a in active)
        {
            if(!a.Alive || !a.visible || a.target!=c.target || a.growing>0 ||
                (c.position-a.position).sqrMagnitude>20*20) continue;
            if(a.rifle!=null)
            {
                if(wolf) continue;
                guns++;
                center+=a.position;
                if(gun && a.id<c.id) earlier++;
            }
            else if(!gun && a.id<c.id && (wolf ? a.kind==Species.Wolf && a.pack==c.pack :
                a.Person || a.kind==Species.Dog)) earlier++;
        }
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
            int order=earlier+(guns>0?1:0);
            c.wing=order==0?0:order%2==0?1:-1;
        }
    }

    void Intercept(Creature c,float range,ref Vector3 goal)
    {
        if(!c.Person && c.kind is not (Species.Wolf or Species.Dog)) return;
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
            if(range>Reach(c)+1)
                foreach(var ally in active)
                {
                    if(ally.root==c.root || !ally.Alive || !CloseTo(c,ally) ||
                        (ally.position-c.lastSeen).sqrMagnitude>16 ||
                        !Clear(Eyes(c.body),Eyes(ally.body))) continue;
                    var between=Vector3.Lerp(ally.position,c.lastSeen,.6f);
                    if((between-c.position).sqrMagnitude<1 || !c.body.Fits(between,vs)) continue;
                    c.intent=Intent.Guard;
                    goal=between;
                    return;
                }
        }
        // На подступах срезать путь движущейся цели. Вблизи сомкнуться,
        // иначе постоянная боковая поправка уведёт за пределы удара.
        float t=Mathf.Clamp((range-2)/c.speed,0,.65f);
        var point=c.lastSeen+Vector3.ClampMagnitude(c.observedSpeed*t,2.4f);
        float width=Mathf.Clamp((range-2.8f)*.7f,0,3.8f);
        if(c.wing!=0 && width>.2f)
        {
            var flank=point+Vector3.Cross(Vector3.up,c.facing)*(width*c.wing);
            if(Loaded(flank) && c.body.Fits(flank,vs))
            {
                goal=flank;
                c.intent=Intent.Flank;
                return;
            }
        }
        if(Loaded(point)) goal=point;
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
