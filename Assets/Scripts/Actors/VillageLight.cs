using UnityEngine;

internal sealed partial class VillagePopulation
{
    internal enum LightClue { None, Lens, Spot }
    internal sealed partial class Creature
    {
        internal LightClue lightClue;
    }

    PlayerSight heroSight;
    float noticeRange,lightDelay;
    bool nightLamp;
    int nextObserver;
    const int ObserversPerSweep=8;
    const float SweepPeriod=.12f;

    internal void ObserveLamp(in PlayerSight sight,RenderOptions options,float night)
    {
        heroSight=sight;
        nightLamp=night>.5f && options.chestLight && options.beamBrightness>0 && sight.range>0;
        noticeRange=options.chestLight && sight.range>0 && options.beamBrightness>0 ?
            Mathf.Clamp(options.lampNoticeRange,0,80)*Mathf.Sqrt(Mathf.Clamp01(options.beamBrightness*.01f))*
            Mathf.Lerp(.8f,1,night) : 0;
        if(noticeRange==0) lightDelay=0;
    }

    // У прямого контакта, выстрела и окрика приоритет над светом. Отметка
    // одноразовая: ни обновления пути за каждый взмах луча, ни захвата цели.
    void NoticeLight(Creature c,LightClue clue,Vector3 point)
    {
        var to=Flat(point-c.position);
        float distance=to.magnitude;
        // Подойти с видимой стороны. Точка на уровне глаз недоступна пешком.
        float stop=clue==LightClue.Lens ? 2 : c.body.radius+vs;
        var mark=c.position+to.normalized*Mathf.Max(0,distance-stop);
        Alert(c,mark,Mathf.Clamp(3+distance*1.25f/Mathf.Max(1,c.speed),6,30));
        c.lightClue=clue;
        debug?.Log(c,clue==LightClue.Lens?"Заметил линзу фонаря":"Заметил свет на поверхности");
    }

    // Одна общая точка на земле или стене и максимум две линии зрения
    // на наблюдателя. Проверки продолжаются со следующего существа.
    void CheckLamp(float dt)
    {
        if(noticeRange<=0 || active.Count==0 || (lightDelay-=dt)>0) return;
        lightDelay=SweepPeriod;
        int budget=ObserversPerSweep;
        float spotRange=noticeRange*.78f;
        float limit=Mathf.Max(noticeRange,spotRange+heroSight.range);
        bool sampled=false,hasSpot=false;
        Vector3 spot=default;
        for(int i=0;i<active.Count && budget>0;i++)
        {
            if(nextObserver>=active.Count) nextObserver=0;
            var c=active[nextObserver++];
            if(!c.Alive || c.growing>0 || c.visible || c.memory>0 || c.morale.fleeing) continue;
            var eye=Eyes(c.body);
            var to=heroSight.origin-eye;
            if(to.sqrMagnitude>limit*limit) continue;
            budget--;
            // Линза различима спереди и сбоку. Попав в сам луч, можно
            // насторожиться и спиной к источнику, но преграды остаются.
            if(to.sqrMagnitude<=noticeRange*noticeRange &&
               Vector3.Dot(heroSight.axis,-to.normalized)>.25f &&
               (FacesLight(c,to) || heroSight.Illuminates(c.body.Bounds.center)) &&
               SightLine.Light(world,registry,vs,eye,heroSight.origin,out _))
            {
                NoticeLight(c,LightClue.Lens,heroSight.origin);
                continue;
            }
            if(!sampled)
            {
                sampled=true;
                hasSpot=heroSight.TryLightSpot(world,registry,vs,out spot);
            }
            if(!hasSpot) continue;
            var reflected=spot-eye;
            if(reflected.sqrMagnitude<=spotRange*spotRange && FacesLight(c,reflected) &&
                SightLine.Light(world,registry,vs,eye,spot,out _))
                NoticeLight(c,LightClue.Spot,spot);
        }
    }

    static bool FacesLight(Creature c,Vector3 to) =>
        Vector3.Dot(c.facing,Flat(to).normalized)>=CreatureProfile.SightDot;

    // Видимый за пределами луча силуэт не заставляет врага уклоняться от света.
    bool InSightSector(PlayerController body) => !body.HiddenFromPlayer &&
        (!heroSight.FromEyes || heroSight.Overlaps(body.Bounds,0) &&
            heroSight.Sees(body,world,registry,vs,sectorOnly:true));

    // Уходим по касательной с одновременным сближением. Уже рассчитанный
    // путь, проход в двери, помощь стае и начатую атаку не перебиваем.
    void EvadeSight(Creature c,float dt,float distance,float reach,ref Vector3 dir)
    {
        ref var t=ref c.tactics;
        ref var d=ref c.decision;
        bool waiting=t.reserve || Ranged(c);
        if(d.reserveSteps>0 && (!waiting || !InSightSector(c.body) ||
            Flat(c.lastSeen-d.reserveMark).sqrMagnitude>6.25f))
            d.reserveSteps=0;
        if(heroSight.range<=0 || !c.visible || c.target!=hero ||
            c.intent is not (Intent.Pursue or Intent.Intercept or Intent.Flank or Intent.KeepRange or Intent.Hold) ||
            c.path.Count!=0 || c.requested || c.charge>0 || c.anger>0 || t.rush || t.sawReload ||
            distance<=reach+.65f)
        {
            t.evadeTime=0;
            d.exposure=0;
            return;
        }
        if((t.evadeTime-=dt)<=0)
        {
            // За последний шаг до удара новый уход уже не успеет завершиться.
            if(!waiting && distance<=reach+1.55f) return;
            // Состояние отрисовки уже учитывает стены, двери и края тела.
            if(!InSightSector(c.body))
            {
                d.exposure=0;
                return;
            }
            // Резерв смещается к краю, но не нарезает круги вокруг одной
            // отметки. При новом освещении или смещении цели попытка доступна вновь.
            if(waiting && d.reserveSteps>=2) return;
            // Случайный взмах луча не отменяет выбранный манёвр.
            if(d.exposure>=0)
            {
                d.exposure+=dt;
                if(d.exposure<Reaction(c)) return;
                d.exposure=-1; // Уже отреагировал, до выхода из поля зрения.
            }
            var outward=Flat(c.position-c.lastSeen).normalized;
            float lateral=heroSight.Lateral(c.position);
            int side=d.sideTime>0 ? d.side : Mathf.Abs(lateral)>.65f ? (lateral>0?-1:1) :
                c.wing!=0 ? c.wing : c.id%2==0 ? -1 : 1;
            var right=Vector3.Cross(outward,Vector3.up);
            float advance=waiting ? 0 : .8f;
            float length=1.35f+.15f*(c.id%4);
            t.evadeTime=Mathf.Min(.75f,length/Mathf.Max(1,c.body.walkSpeed));
            t.evade=default;
            // Если ближайший край перекрыт, пробуем противоположный один раз.
            bool continuing=waiting && d.reserveSteps>0;
            for(int i=0;i<(continuing?1:2);i++,side=-side)
            {
                if(FailedSide(c,side)) continue;
                var heading=(right*side-outward*advance).normalized;
                var move=heading*length;
                if(Footing(c,c.position+move) && Clear(c.body.Bounds.center,c.body.Bounds.center+move))
                {
                    t.evade=heading;
                    KeepSide(c,side);
                    if(waiting)
                    {
                        if(d.reserveSteps==0) d.reserveMark=c.lastSeen;
                        d.reserveSteps++;
                    }
                    break;
                }
                RememberFailure(c,side);
            }
            if(waiting && t.evade==default)
            {
                d.reserveMark=c.lastSeen;
                d.reserveSteps=2;
            }
        }
        if(t.evade==default) return;
        dir=t.evade;
        c.intent=Intent.EvadeSight;
    }

    // Стрелок уже перебирает позиции. Сравнение со срезом конуса
    // не требует ни дополнительных трассировок, ни новых маршрутов.
    float ShadeBonus(Creature c,Vector3 candidate)
    {
        if(heroSight.range<=0 || !c.visible || c.target!=hero || c.tactics.rush || c.anger>0) return 0;
        if(!heroSight.Contains(Shoulder(c.body)+candidate-c.position)) return 3;
        return Mathf.Clamp(Mathf.Abs(heroSight.Lateral(candidate))-
            Mathf.Abs(heroSight.Lateral(c.position)),-2,2);
    }
}
