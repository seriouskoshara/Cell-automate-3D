using System;
using UnityEngine;

// Постоянные данные вида и комплекции. Положение, здоровье и фазы действий живут у особи.
internal readonly struct CreatureProfile
{
    internal readonly Species kind;
    internal readonly int health;
    internal readonly float diameter,height;
    internal readonly float speed,force,mass,physical,fire,sight;
    internal const float Period=1.2f, MinMass=.12f, Reach=.25f, Push=3, StrikeDot=.65f;
    internal const float NearSight=5, SightDot=-.25f, Memory=8;
    // Сохраняем дистанцию тарана при более медленном обычном ходе.
    internal const float ChargeRecovery=2, ChargeRange=3, ChargeDuration=.95f, ChargeFactor=2.625f;
    internal const float DiveNear=4, DiveFar=6, DiveMinSpeed=4;
    internal const float DiveRecovery=2.8f, ClimbTime=1.05f, DiveContact=.67f;

    internal bool CanShoot => kind==Species.Human;
    internal bool CanDive => kind==Species.Crow;
    internal bool CanCharge => kind is Species.Bull or Species.Ram or Species.Boar or Species.Buck;
    internal bool JumpsObstacles => kind is Species.Cat or Species.Goat or Species.Kid or Species.Rabbit;
    internal float CallPeriod => kind is Species.Human or Species.Dog ? 1.8f : 4;
    internal static float Windup(Species kind) => kind switch
    {
        Species.Human => .32f,
        Species.Bull or Species.Boar or Species.Ram or Species.Buck or Species.Cow or Species.Horse => .4f,
        _ => .21f
    };

    internal static float ContactTime(Species kind,float period,System.Collections.Generic.List<StatStep> steps=null) =>
        StatValue.Start(Stat.Windup,Windup(kind),steps,StatSource.Species,(int)kind)
            .Apply(StatSource.Body,StatOp.AtMost,period*.55f,(int)Stat.Period).value;

    static readonly Vector3 HumanPace=new(2.08f,1.92f,1.68f);

    // У героя своя базовая скорость, но те же пропорции комплекций, что у обычных людей.
    internal static float PlayerSpeed(float standard,int build) =>
        standard*(VillageCatalog.ByBuild(HumanPace,build)/HumanPace.y);

    internal CreatureProfile(Species kind,int root)
    {
        this.kind=kind;
        (int hp,int width,int tall,float pace,int attack)=kind switch
        {
            Species.Human when root%3==0 => (80,4,11,HumanPace.x,8),
            Species.Human when root%3==2 => (150,6,13,HumanPace.z,12),
            Species.Human => (100,5,12,HumanPace.y,10),
            Species.Bull => (1100,7,11,2.4f,40),
            Species.Cow => (750,6,10,1.84f,32),
            Species.Horse => (750,6,12,1.84f,32),
            Species.Calf => (280,4,7,2.16f,17),
            Species.Wolf => (160,3,5,3.68f,19),
            Species.Dog when root%3==0 => (55,2,3,3.68f,9),
            Species.Dog when root%3==2 => (140,3,5,3.2f,16),
            Species.Dog => (90,3,4,3.44f,12),
            Species.Fox => (50,2,3,3.52f,9),
            Species.Pig => (300,4,5,2.24f,16),
            Species.Boar => (420,5,6,3.04f,30),
            Species.Goat or Species.Sheep => (130,4,6,2.08f,13),
            Species.Ram or Species.Buck => (210,4,6,2.4f,22),
            Species.Piglet or Species.Kid or Species.Lamb => (65,2,3,2.4f,8),
            Species.Cat => (30,2,2,3.36f,6),
            Species.Rabbit => (20,2,2,2.88f,3),
            Species.Crow => (8,2,2,5f,4),
            Species.Chick => (2,1,1,1.44f,1),
            Species.Goose => (40,3,4,2.4f,7),
            Species.Cock => (25,2,3,2.4f,5),
            Species.Hen or Species.Duck => (18,2,2,1.6f,3),
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
        health=hp;
        diameter=kind==Species.Human ? ResidentLook.DiameterCells(width) : width;
        height=kind==Species.Human ? tall*ResidentLook.WorldScale : tall;
        speed=pace;
        force=attack;
        mass=kind switch
        {
            Species.Bull=>4, Species.Cow or Species.Horse=>3.24f,
            _=>Mathf.Max(MinMass,width*width*tall/300f)
        };
        physical=kind==Species.Boar ? .25f : 0;
        fire=kind is Species.Sheep or Species.Ram ? -.5f : 0;
        sight=kind switch { Species.Human=>29, Species.Crow=>26, _=>18 };
    }
}
