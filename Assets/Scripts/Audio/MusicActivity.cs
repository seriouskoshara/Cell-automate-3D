using UnityEngine;
using Intent=VillagePopulation.Intent;

internal enum MusicState { Still, Growth, Pressure, Peak }

// Короткое событие должно дожить до следующего такта. После боя слои уходят по очереди.
internal sealed class MusicActivity
{
    float growth,pressure,peak,burst,scan;
    internal MusicState State => peak>0 ? MusicState.Peak : pressure>0 ? MusicState.Pressure :
        growth>0 ? MusicState.Growth : MusicState.Still;

    internal void Reset() => growth=pressure=peak=burst=scan=0;

    internal void Raise(MusicState state)
    {
        if(state==MusicState.Peak) peak=4;
        if(state>=MusicState.Pressure) pressure=Mathf.Max(pressure,peak+5);
        if(state>=MusicState.Growth) growth=Mathf.Max(growth,pressure+4);
    }

    internal void Shot()
    {
        Raise(burst>0 ? MusicState.Peak : MusicState.Pressure);
        burst=2.5f;
    }

    internal void Tick(float dt,PlayerController player,VillagePopulation population)
    {
        growth=Mathf.Max(0,growth-dt);
        pressure=Mathf.Max(0,pressure-dt);
        peak=Mathf.Max(0,peak-dt);
        burst=Mathf.Max(0,burst-dt);
        if(player==null || population==null || (scan-=dt)>0) return;
        scan=.25f;
        int attackers=0;
        foreach(var c in population.active)
        {
            if(!c.Alive || (c.position-player.pos).sqrMagnitude>24*24) continue;
            if(c.growing>0) Raise(MusicState.Growth);
            if(!c.visible || c.target!=player || c.morale.fleeing) continue;
            if(c.intent is Intent.Pursue or Intent.Strike or Intent.Flank or Intent.Intercept
                or Intent.Strafe or Intent.KeepRange or Intent.Reposition) attackers++;
        }
        if(attackers>0)
            Raise(attackers>=3 || player.life.HP<=player.life.Max*.3f ? MusicState.Peak : MusicState.Pressure);
    }
}
