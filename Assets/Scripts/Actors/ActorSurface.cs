using System;
using System.Collections.Generic;
using UnityEngine;

// Снимок для всех персонажей. Обновляется вместе с таблицами симуляции.
internal sealed class SurfaceCatalog
{
    internal readonly Exposure[] profiles;
    internal readonly string[] names;
    internal readonly byte water, fire, mud, frozen;
    readonly MaterialRegistry reg;

    internal SurfaceCatalog(MaterialLibrary lib, MaterialRegistry registry)
    {
        reg = registry;
        profiles = new Exposure[reg.n];
        names = new string[reg.n];
        for (byte i = 1; i < reg.n; i++)
        {
            var m = lib.materials[i];
            names[i] = m.name;
            profiles[i] = m.Contact;
            switch (profiles[i].role)
            {
                case SurfaceRole.Fire when fire == 0: fire = i; break;
                case SurfaceRole.Water when water == 0: water = i; break;
                case SurfaceRole.Frozen when frozen == 0: frozen = i; break;
                case SurfaceRole.Mud when mud == 0 || m.name == "Mud": mud = i; break;
            }
        }
    }

    // Карточка задаёт доступность пары. Обмен долями отличается от замены целой клетки.
    internal bool Pair(int a, int b) => a != 0 && b != 0 && reg.contacts[a * reg.n + b]?.surface == true;
}

public sealed class ActorSurface
{
    readonly float[] amount = new float[256];
    readonly float[] contact = new float[256];
    public float Walk { get; private set; } = 1;
    public float Jump { get; private set; } = 1;
    public float Reload { get; private set; } = 1;
    // Между Tick и просмотром слой уже мог перейти на другое тело.
    // Сохраняем только ненулевые вклады последнего расчёта в порядке ID материала.
    List<(int id,float walk,float jump,float reload)> factors;

    internal void ExplainFactors(List<StatStep> steps,bool jump,bool reload)
    {
        var w=StatValue.Start(Stat.WalkFactor,1,steps,StatSource.Body);
        var j=jump ? StatValue.Start(Stat.JumpFactor,1,steps,StatSource.Body) : default;
        var r=reload ? StatValue.Start(Stat.ReloadFactor,1,steps,StatSource.Body) : default;
        if(factors==null) return;
        foreach(var f in factors)
        {
            if(f.walk!=1) w=w.Apply(StatSource.Coating,StatOp.Multiply,f.walk,f.id,condition:StatCondition.Coated);
            if(jump && f.jump!=1) j=j.Apply(StatSource.Coating,StatOp.Multiply,f.jump,f.id,condition:StatCondition.Coated);
            if(reload && f.reload!=1) r=r.Apply(StatSource.Coating,StatOp.Multiply,f.reload,f.id,condition:StatCondition.Coated);
        }
    }

    public float this[int id] => amount[id];
    internal float steam;
    internal void Apply(byte id, float part, SurfaceCatalog catalog)
    {
        if (id == 0 || id >= catalog.profiles.Length) return;
        var role = catalog.profiles[id].role;
        if (role == SurfaceRole.None || role == SurfaceRole.Smoke) return;
        Coat(role == SurfaceRole.Heat ? catalog.fire : id,part);
    }

    public void Clear()
    {
        Array.Clear(amount,0,amount.Length);
        BeginContact();
        factors?.Clear();
        Walk = Jump = Reload = 1;
        steam = 0;
    }

    internal void BeginContact() => Array.Clear(contact,0,contact.Length);
    internal void Touch(byte id, float part = 1) => contact[id] = Mathf.Max(contact[id], Mathf.Clamp01(part));
    public void Coat(byte id, float part)
    {
        if (id > 0) amount[id] = Mathf.Clamp01(amount[id] + part);
    }

    internal void Exchange(ActorSurface other, SurfaceCatalog catalog, float dt)
    {
        for (int i = 1; i < catalog.profiles.Length; i++)
        {
            var p = catalog.profiles[i];
            if (p.transfer <= 0) continue;
            float diff = amount[i] - other.amount[i];
            float moved = Mathf.Clamp(diff, -p.transfer*dt, p.transfer*dt);
            if (p.role == SurfaceRole.Fire)
            {
                // Зажигание не гасит источник.
                if (diff > 0) other.amount[i] += moved;
                else amount[i] -= moved;
                continue;
            }
            moved = Mathf.Clamp(diff * .5f, -p.transfer*dt, p.transfer*dt);
            amount[i] -= moved;
            other.amount[i] += moved;
        }
    }

    internal void Tick(ActorLife life, SurfaceCatalog c, float dt, Vector3 center)
    {
        if (life.Dead || dt <= 0) return;
        var profiles = c.profiles;
        int n = profiles.Length;
        byte fire = c.fire;
        steam = Mathf.Max(0,steam-dt*.2f);
        bool washing = false;
        for (byte i = 1; i < n; i++)
        {
            var p = profiles[i];
            if (p.role is SurfaceRole.None or SurfaceRole.Smoke) { amount[i] = 0; continue; }
            if (p.role == SurfaceRole.Water && contact[i] > 0) washing = true;
            if (p.role == SurfaceRole.Heat) { Coat(fire, contact[i]*dt*p.gain); amount[i] = 0; continue; }
            if (contact[i] > 0) Coat(i, contact[i]*dt*p.gain);
            else if (p.role == SurfaceRole.Frozen)
            {
                float melt = Mathf.Min(amount[i],dt*p.dry);
                amount[i] -= melt;
                Coat(c.water,melt);
            }
            else amount[i] = Mathf.Max(0,amount[i] - dt*p.dry);
        }

        // Сначала охлаждение, затем подача топлива. В воде можно погасить даже горящее масло.
        for (byte i = 1; i < n; i++)
        {
            if (amount[i] <= 0) continue;
            var role = profiles[i].role;
            if (role == SurfaceRole.Sand) Coat(fire,-dt*amount[i]*5);
            if (amount[fire] > 0 && (role == SurfaceRole.Frozen || (role == SurfaceRole.Ice && c.Pair(i,fire))))
            {
                float melt = Mathf.Min(amount[i], amount[fire]);
                amount[i] -= melt;
                amount[fire] -= melt;
                Coat(c.water,melt);
            }
            if (role != SurfaceRole.Water) continue;
            if (amount[fire] > 0 && c.Pair(i,fire))
            {
                float need = amount[fire]*.2f;
                float used = Mathf.Min(amount[i],need);
                amount[fire] = used >= need ? 0 : amount[fire]-used*5;
                amount[i] -= used;
                steam = Mathf.Min(.2f,steam + used);
            }
            for (byte j = 1; j < n; j++)
            {
                var other = profiles[j].role;
                if (other == SurfaceRole.Fuel || other == SurfaceRole.Mud)
                    Coat(j,-dt*contact[i]*(other == SurfaceRole.Fuel ? .35f : .8f));
                if (amount[j] <= 0 || amount[i] <= 0 || !c.Pair(i,j)) continue;
                byte product = other == SurfaceRole.Dirt ? c.mud : other == SurfaceRole.Ice ? c.frozen : (byte)0;
                if (product == 0 || (washing && other == SurfaceRole.Dirt)) continue;
                float converted = Mathf.Min(amount[i], Mathf.Min(amount[j],1-amount[product]));
                Coat(product,converted);
                amount[i] -= converted;
                amount[j] -= converted;
            }
        }
        float intensity = 1;
        for (byte i = 1; i < n; i++)
        {
            if (amount[i] <= 0 || profiles[i].role != SurfaceRole.Fuel || amount[fire] <= 0 || !c.Pair(i,fire)) continue;
            intensity += amount[i];
            Coat(i,-dt*.22f);
            Coat(fire,dt*2);
        }
        Walk = Jump = Reload = 1;
        factors?.Clear();
        for (int i = 1; i < n; i++)
        {
            float a = amount[i];
            if (a <= 0) continue;
            var p = profiles[i];
            float walk=1-a*Mathf.Clamp01(p.slow), jump=1-a*Mathf.Clamp01(p.jumpLoss),
                reload=1-a*Mathf.Clamp01(p.reloadLoss);
            Walk *= walk;
            Jump *= jump;
            Reload *= reload;
            if(walk!=1 || jump!=1 || reload!=1)
                (factors??=new List<(int,float,float,float)>(2)).Add((i,walk,jump,reload));
            if (p.dps > 0) life.Hit(new ActorHit(p.dps*a*dt*(i == fire ? intensity : 1),p.type,c.names[i],center));
        }
    }
}
