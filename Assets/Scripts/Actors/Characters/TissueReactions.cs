using System.Collections.Generic;
using UnityEngine;
using Site=System.ValueTuple<int,UnityEngine.Vector3Int>;

internal sealed partial class TissueBody
{
    // One surface cell spans 4³ anatomical voxels within a single joint.
    // The mask selects only the exposed layer to consume on this tick.
    internal static Vector3Int Tile(Vector3Int p)=>new(p.x&~3,p.y&~3,p.z&~3);
    internal enum Cover { None, Hard, Tissue, Hide, Leather, Cloth, Hair }
    internal static Cover CoverOf(int id,bool human)
    {
        if(id==0)return Cover.None;
        if(!human && id<17)return id switch {
            <=5 or 12 or 13 or 15 or 16=>Cover.Hide, 8 or 10=>Cover.Hard, _=>Cover.Tissue };
        return id switch {
            >=12 and <=18 or >=102 and <=105=>Cover.Hair,
            >=39 and <=45=>Cover.Leather,
            >=19 and <=50 or 90=>Cover.Cloth,
            >=51 and <=54 or 56 or 64 or 65 or 82 or 85 or 86 or 92 or 93 or 97 or 98=>Cover.Hard,
            _=>Cover.Tissue };
    }

    internal struct Coat
    {
        internal float heat,wet,fuel,acid,burn,etch,cooling;
        internal bool lit;
        internal Cover kind;
        internal byte visual;
        internal bool Active=>heat>0 || wet>0 || fuel>0 || acid>0 || lit;
        internal byte Shade=>(byte)((wet>.2f?1:0) | (burn>.12f?2:0) | (burn>.5f?4:0) |
            (lit?8:0) | (acid>.1f?16:0) | (fuel>.2f?32:0));
        internal Color Tint(Color original)
        {
            if((visual&1)!=0)original*=new Color(.62f,.72f,.81f,1);
            if((visual&32)!=0)original*=new Color(.65f,.58f,.44f,1);
            if((visual&16)!=0)original=Color.Lerp(original,new Color(.66f,.74f,.25f),.38f);
            if((visual&2)!=0)original=Color.Lerp(original,(visual&4)!=0?
                new Color(.09f,.055f,.04f):new Color(.5f,.12f,.06f),.76f);
            if((visual&8)!=0)original=Color.Lerp(original,new Color(1,.31f,.035f),.78f);
            return original;
        }
    }

    internal struct ReactionStats
    {
        internal int burning,scorched,soaked,corroding;
        internal float pain,load,hands,legs,face;
        internal float Walk=>1-.19f*load-.26f*legs-.08f*pain;
        internal float Jump=>1-.24f*load-.33f*legs;
        internal float Reload=>1-.45f*hands-.12f*pain;
        internal float AimLoss=>hands*3+face*4+pain*1.5f;
    }
    internal ReactionStats reaction;
    internal System.Action<TissueBody> onCoating;
    internal bool smother;
    internal Vector3 hazardPoint;
    internal bool touchingHazard;
    bool reacting;
    Dictionary<Site,Coat> nextCoats;
    Dictionary<Site,(float heat,float wet)> flux;
    readonly struct Loss
    {
        internal readonly Grid grid;
        internal readonly Vector3Int at;
        internal readonly ulong mask;
        internal readonly bool acid;
        internal Loss(Grid g,Vector3Int p,ulong mask,bool acid)
        {grid=g;at=p;this.mask=mask;this.acid=acid;}
    }
    List<Loss> losses;

    void RestoreCoatings()
    {
        if(!scars.Coated)return;
        foreach(var pair in scars.coatings)
        {
            var (part,at)=pair.Key;
            if(!parts.TryGetValue(part,out var g) || !g.Available)continue;
            int k=g.Index(at);
            if(k>=0 && g.pages[k]!=null)g.dirty.Add(k);
        }
        reacting=true;
    }

    static Vector3Int Within(int i)=>new(i&3,i>>4,(i>>2)&3);

    // Per-instance geometry cache. Erase invalidates the page and its halo,
    // independently of the asynchronous mesh upload.
    internal struct SurfaceCell
    {
        internal bool known;
        internal Cover kind;
        internal ulong mask;
    }

    internal Cover Layer(Grid g,Vector3Int at,out ulong mask)
    {
        mask=0;
        int k=g.Index(at);
        if(k<0 || g.pages[k]==null)return Cover.None;
        g.layers??=new SurfaceCell[g.pages.Length][];
        var chunk=g.layers[k]??=new SurfaceCell[8];
        ref var entry=ref chunk[(at.x&4)/4+(at.z&4)/2+(at.y&4)];
        if(entry.known){mask=entry.mask;return entry.kind;}
        Cover layer=Cover.None;
        var page=g.pages[k];
        int start=(at.x&4)+8*(at.z&4)+64*(at.y&4);
        for(int i=0;i<64;i++)
        {
            byte m=page[start+(i&3)+2*(i&12)+4*(i&48)];
            if(m==0)continue;
            var kind=CoverOf(m,human);
            if(kind<layer)continue;
            var p=at+Within(i);
            foreach(var axis in axes)
            {
                if(g.Get(p+axis)!=0)continue;
                if(kind>layer){layer=kind;mask=0;}
                mask|=1UL<<i;
                break;
            }
        }
        entry=new SurfaceCell{known=true,mask=mask,kind=layer};
        return layer;
    }

    internal static bool Local(Exposure p)=>p.role is SurfaceRole.Fire or SurfaceRole.Heat or
        SurfaceRole.Water or SurfaceRole.Fuel or SurfaceRole.Frozen or SurfaceRole.Ice or SurfaceRole.Sand ||
        p.role==SurfaceRole.Coating && p.type==DamageType.Chemical && p.dps>0;

    // Doses already include contact duration and fraction of a liquid mixture.
    internal void Deposit(Grid g,Vector3Int position,byte id,float dose,SurfaceCatalog catalog)
    {
        if(!g.Available || dose<=0 || id==0 || id>=catalog.profiles.Length)return;
        var profile=catalog.profiles[id];
        if(!Local(profile))return;
        var at=Tile(position);
        Site key=(g.id,at);
        Coat s=default;
        if(profile.role is SurfaceRole.Sand or SurfaceRole.Ice or SurfaceRole.Frozen)
        {
            if(scars.coatings==null || !scars.coatings.TryGetValue(key,out s) || s.heat<=0 ||
                profile.role==SurfaceRole.Ice && !catalog.Pair(id,catalog.fire))return;
            s.cooling+=dose*5;
            scars.coatings[key]=s;
            reacting=true;
            return;
        }
        var kind=Layer(g,at,out _);
        if(kind==Cover.None)return;
        scars.coatings?.TryGetValue(key,out s);
        if(s.kind!=kind){s.kind=kind;s.burn=s.etch=0;s.lit=false;}
        switch(profile.role)
        {
            case SurfaceRole.Fire: case SurfaceRole.Heat:
                s.heat=Mathf.Min(1,s.heat+dose);
                break;
            case SurfaceRole.Water:
                s.wet=Mathf.Min(1,s.wet+dose*(s.kind==Cover.Cloth?2:1));
                s.acid=Mathf.Max(0,s.acid-dose*2);
                s.fuel=Mathf.Max(0,s.fuel-dose*.4f);
                break;
            case SurfaceRole.Fuel:
                if(catalog.Pair(id,catalog.fire))s.fuel=Mathf.Min(1,s.fuel+dose);
                break;
            default:s.acid=Mathf.Min(1,s.acid+dose*profile.dps/18);break;
        }
        (scars.coatings??=new())[key]=s;
        reacting=true;
    }

    internal void Splash(Vector3 point,byte id,float dose,SurfaceCatalog c)
    {
        if(!actor || !Alive || id>=c.profiles.Length || !Local(c.profiles[id]) ||
            !Find(point,default,false,out var g,out var at))return;
        Deposit(g,at,id,dose,c);
        foreach(var axis in axes)Deposit(g,at+axis*4,id,dose*.55f,c);
    }

    // Called after the parallel read. Only this serial stage looks up joints.
    internal void Contact(List<(Bounds box,byte id,float dose)> samples,SurfaceCatalog catalog)
    {
        touchingHazard=false;
        if(actor && samples?.Count>0)
        {
            foreach(var pair in actor.Surfaces)
            {
                if(!parts.TryGetValue(pair.Key,out var g) || !g.Available || !pair.Value ||
                    !pair.Value.gameObject.activeSelf || human && g.id is >=17 and <=23)continue;
                var joint=pair.Value.transform;
                var forward=joint.localToWorldMatrix;
                var worldBox=Enclose(forward,g.bounds);
                var inverse=joint.worldToLocalMatrix;
                foreach(var sample in samples)
                {
                    if(!worldBox.Intersects(sample.box))continue;
                    var box=Enclose(inverse,sample.box);
                    var low=Vector3Int.Max(g.low,Tile(Vector3Int.FloorToInt(box.min*16)));
                    var high=Vector3Int.Min(g.high,Vector3Int.CeilToInt(box.max*16));
                    var role=catalog.profiles[sample.id].role;
                    for(int y=low.y;y<high.y;y+=4)
                    for(int z=low.z;z<high.z;z+=4)
                    for(int x=low.x;x<high.x;x+=4)
                    {
                        var at=new Vector3Int(x,y,z);
                        var p=forward.MultiplyPoint3x4(((Vector3)at+Vector3.one*2)/16);
                        if(!sample.box.Contains(p))continue;
                        Deposit(g,at,sample.id,sample.dose,catalog);
                        if(role is SurfaceRole.Fire or SurfaceRole.Heat or SurfaceRole.Coating &&
                            scars.coatings?.ContainsKey((g.id,at))==true)
                        {
                            touchingHazard=true;
                            hazardPoint=sample.box.center;
                        }
                    }
                }
            }
        }
    }

    internal bool BurningNear(Vector3 point,float reach)
    {
        if(!actor || !scars.Coated)return false;
        foreach(var pair in scars.coatings)
        {
            var (part,at)=pair.Key;
            if(!pair.Value.lit || !parts.TryGetValue(part,out var g) || !g.Available ||
                !actor.Surfaces.TryGetValue(part,out var mesh) || !mesh)continue;
            var center=mesh.transform.TransformPoint(((Vector3)at+Vector3.one*2)/16);
            if((point-center).sqrMagnitude<=reach*reach)return true;
        }
        return false;
    }

    void Spread()
    {
        flux.Clear();
        foreach(var pair in scars.coatings)
        {
            var s=pair.Value;
            bool wick=s.wet>.25f && s.kind==Cover.Cloth;
            if(!s.lit && !wick)continue;
            var (part,at)=pair.Key;
            if(!parts.TryGetValue(part,out var g) || !g.Available)continue;
            float sent=0;
            foreach(var axis in axes)
            {
                Site to=(part,at+axis*4);
                scars.coatings.TryGetValue(to,out var n);
                if(!s.lit && n.wet>=s.wet)continue;
                n.kind=Layer(g,to.Item2,out _);
                if(n.kind==Cover.None || !s.lit && n.kind!=Cover.Cloth || !Connected(g,at,axis))continue;
                float water=wick && n.kind==Cover.Cloth?Mathf.Max(0,s.wet-n.wet)*.075f:0;
                if(!s.lit && water==0)continue;
                flux.TryGetValue(to,out var f);
                flux[to]=(f.heat+(s.lit?.26f:0),f.wet+water);
                sent+=water;
            }
            if(sent==0)continue;
            flux.TryGetValue(pair.Key,out var own);
            flux[pair.Key]=(own.heat,own.wet-sent);
        }
        foreach(var entry in flux)
        {
            scars.coatings.TryGetValue(entry.Key,out var s);
            s.heat=Mathf.Min(1,s.heat+entry.Value.heat);
            s.wet=Mathf.Clamp01(s.wet+entry.Value.wet);
            scars.coatings[entry.Key]=s;
        }
    }

    static bool Connected(Grid g,Vector3Int at,Vector3Int axis)
    {
        int d=axis.x!=0?0:axis.y!=0?1:2;
        if(axis[d]>0)at[d]+=3;
        for(int i=0;i<16;i++)
        {
            var p=at;
            p[(d+1)%3]+=i&3;
            p[(d+2)%3]+=i>>2;
            if(g.Get(p)!=0 && g.Get(p+axis)!=0)return true;
        }
        return false;
    }

    void Measure(Grid grid,Coat s)
    {
        if(s.lit)reaction.burning++;
        if(s.burn>.12f)reaction.scorched++;
        if(s.acid>.1f)reaction.corroding++;
        float wet=s.kind is Cover.Cloth or Cover.Leather or Cover.Hide?s.wet:0;
        if(wet>.2f)reaction.soaked++;
        reaction.load=Mathf.Min(1,reaction.load+wet/140);
        float injury=s.kind is Cover.Tissue or Cover.Hide?s.burn:0;
        float stress=injury+wet*.28f+(s.lit?.45f:0)+s.acid;
        int part=grid.id;
        if(human && part is 3 or 4 or >=10 and <=13 || (grid.roles&Grip)!=0)
            reaction.hands=Mathf.Min(1,reaction.hands+stress/10);
        if(human && part is 1 or 2 or >=6 and <=9 || (grid.roles&Step)!=0)
            reaction.legs=Mathf.Min(1,reaction.legs+stress/20);
        if(part==(human?5:AnimalModel.Head))reaction.face=Mathf.Min(1,reaction.face+stress/14);
    }

    // Fixed 100 ms. Inputs diffuse from the old frontier. No cells are cut
    // until every site has read the same geometry, including the face halo.
    internal void React(ActorLife life,SurfaceCatalog catalog)
    {
        if(!Alive || life.Dead)return;
        float pain=Mathf.Max(0,reaction.pain-.055f);
        reaction.pain=pain;
        if(!reacting)return;
        reaction=new ReactionStats{pain=pain};
        reacting=false;
        nextCoats??=new();flux??=new();losses??=new();
        nextCoats.Clear();losses.Clear();
        Spread();
        bool changed=false;
        float thermal=Mathf.Max(0,1-life.settings.fire)*catalog.profiles[catalog.fire].dps/14;
        float chemical=Mathf.Max(0,1-life.settings.chemical);
        bool waterCools=catalog.Pair(catalog.water,catalog.fire);
        foreach(var pair in scars.coatings)
        {
            var (part,at)=pair.Key;
            if(!parts.TryGetValue(part,out var g) || !g.Available)continue;
            var s=pair.Value;
            var kind=Layer(g,at,out ulong mask);
            if(kind==Cover.None)continue;
            if(s.kind!=kind){s.burn=s.etch=0;s.lit=false;s.kind=kind;}
            bool textile=kind is Cover.Cloth or Cover.Leather;
            bool hair=kind==Cover.Hair;
            bool living=kind is Cover.Tissue or Cover.Hide;
            float evaporated=waterCools?Mathf.Min(s.wet,s.heat*.2f):0;
            s.wet-=evaporated;
            float cooling=s.cooling+evaporated*5;
            s.cooling=0;
            s.heat=smother?0:Mathf.Max(0,s.heat-cooling);
            life.surface.steam=Mathf.Min(.2f,life.surface.steam+evaporated*.05f);
            float ignition=s.fuel>.01f?.18f:hair?.32f:kind==Cover.Cloth?.55f:kind==Cover.Hide?.66f:1.1f;
            s.lit=s.heat>=(s.lit?.22f:ignition) && ignition<=1 && !smother && cooling<.2f;
            if(s.lit){s.heat=1;s.fuel=Mathf.Max(0,s.fuel-.055f);}
            float damage=Mathf.Max(0,s.heat-.18f)*(1+s.fuel)*(living?thermal:1);
            float corrosion=s.acid*(living?chemical:1);
            if(kind!=Cover.Hard)s.burn+=damage*(hair?.46f:textile?.115f:kind==Cover.Hide?.065f:.052f);
            s.etch+=corrosion*(kind==Cover.Hard?.026f:.17f);
            if(living)reaction.pain=Mathf.Min(1,reaction.pain+(damage+corrosion)*.036f);
            if(s.burn>=1 || s.etch>=1)
            {
                losses.Add(new Loss(g,at,mask,s.etch>=1));
                s.burn=s.etch=0;s.lit=false;
            }
            s.heat=Mathf.Max(0,s.heat-.082f);
            s.wet=Mathf.Max(0,s.wet-(textile?.007f:.032f));
            s.acid=Mathf.Max(0,s.acid-.032f);
            s.fuel=Mathf.Max(0,s.fuel-.003f);
            Measure(g,s);
            if(s.Shade!=s.visual)
            {
                s.visual=s.Shade;
                g.dirty.Add(g.Index(at));changed=true;
            }
            if(s.Active || s.burn>.12f || s.etch>0)nextCoats.Add(pair.Key,s);
            reacting|=s.Active;
        }
        (scars.coatings,nextCoats)=(nextCoats,scars.coatings);
        if(!reacting)
        {
            // A dry resident may be unloaded for the remainder of the run.
            if(!scars.Coated)scars.coatings=null;
            else scars.coatings.TrimExcess();
            nextCoats=null;flux=null;
        }
        foreach(var loss in losses)
        {
            for(int i=0;i<64;i++)
                if((loss.mask&(1UL<<i))!=0 && Remove(loss.grid,loss.at+Within(i),true,cauterized:!loss.acid))
                    Pending=true;
        }
        if(Pending && losses.Count!=0)
        {
            var loss=losses[0];
            LastPart=loss.grid.id;
            Vector3 point=default;
            if(actor && actor.Surfaces.TryGetValue(LastPart,out var mesh) && mesh)
                point=mesh.transform.TransformPoint(((Vector3)loss.at+Vector3.one*2)/16);
            life.PublishReaction(new ActorHit(Mathf.Min(20,losses.Count),
                loss.acid?DamageType.Chemical:DamageType.Fire,loss.acid?"Коррозия":"Ожог",point));
        }
        else if(changed)
        {
            Revision++;
            if(onCoating!=null)onCoating(this);else RefreshAll();
        }
    }
}
