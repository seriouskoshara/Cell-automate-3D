using UnityEngine;

internal sealed partial class WorldAudio
{
    internal void Shot(Vector3 muzzle,GunRound r,bool hero,int barrels=1,int copies=1)
    {
        if(hero || Near(muzzle,32)) Music?.Activity.Shot();
        // У жителей обычный выстрел с пространственным затуханием.
        if(!hero)
        {
            Play("Shotgun",SoundBus.Weapon,muzzle,.88f,64,1.12f*Vary(.075f));
            return;
        }
        bool pair=barrels>1;
        Play("Shotgun",SoundBus.Weapon,muzzle,.87f,64,Vary()*(pair?.81f:.92f),local:true);
        Play(pair?"DoubleReport":"Report",SoundBus.Weapon,muzzle,pair?.66f:.57f,32,Vary(.046f),local:true);
        if(pair) Play("Shotgun",SoundBus.Weapon,muzzle,.36f,64,1.06f,.049f,true);
        if(copies>1 && r.payload!=GunCard.Buckshot)
            Play("Scatter",SoundBus.Weapon,muzzle,.22f,23,1.31f,.053f,true);
        if(r.sine || r.guided || r.glow) Play("Arc",SoundBus.Effect,muzzle,.6f,19,Vary(),local:hero);
        string accent=Material(r.materialId) switch
        {
            "Ice" or "FrozenWater" or "Glass"=>"Glass",
            "Oil" or "Water" or "Acid"=>"Wade",
            "Fire" or "BurningWood"=>"Whoosh",
            _=>r.trail==BarrelBlock.Fire?"Whoosh":null
        };
        if(accent!=null) Play(accent,SoundBus.Weapon,muzzle,.26f,17,1.31f,.04f,hero);
    }

    // У веера один отклик на тип оболочки, у двух разных стволов — два.
    // Место, дистанция и препятствия те же, что у удара по материалу.
    readonly float[] nextShell=new float[(int)GunCard.Buckshot+1];
    internal void Shell(Vector3 position,GunCard shell,float radius)
    {
        int i=(int)shell;
        if((uint)i>=nextShell.Length || paused || time<nextShell[i] || !Near(position,39))return;
        (string key,float volume,float pitch)=shell switch
        {
            GunCard.Buckshot=>("Scatter",.53f,1f),
            GunCard.Blast=>("Rupture",.57f,Mathf.Clamp(1.18f-radius*.042f,.78f,1.24f)),
            GunCard.Absorber=>("Vacuum",.79f,1f),
            GunCard.Compressor=>("Crush",.82f,1f),
            GunCard.Reflector=>("Deflect",.46f,1f),
            GunCard.Spray or GunCard.Open=>("Jet",.36f,1f),
            GunCard.Exchange=>("Shift",.68f,.83f),
            GunCard.Convert=>("Shift",.56f,1.27f),
            GunCard.Generator=>("ShellTap",.34f,.78f),
            GunCard.Replicator=>("ShellTap",.31f,1.55f),
            GunCard.Displacer=>("Jet",.58f,.67f),
            _=>("ShellTap",.48f,1.07f)
        };
        bool cycle=shell is GunCard.Generator or GunCard.Replicator;
        nextShell[i]=time+(cycle?.115f:.064f);
        bool pull=shell is GunCard.Absorber or GunCard.Compressor;
        Play(key,SoundBus.Impact,position,volume,39,pitch*Vary(pull?.02f:.085f));
    }

    internal void Reload(Vector3 pos,bool hero,bool finish)
    {
        float gain=(hero?.66f:.45f)*(finish?.53f:1);
        Play(finish?"Lock":"OpenGun",SoundBus.Weapon,pos,gain,14,finish?1.06f:.94f,finish?0:.09f,hero);
        if(hero) Play(finish?"Hard":"Latch",SoundBus.Weapon,pos,finish?.24f:.33f,11,finish?.82f:1.13f,finish?.024f:0,true);
        else if(!finish) Play("Case",SoundBus.Weapon,pos,.32f,11,.81f,.23f);
    }

    internal void Pass(Vector3 p,ref bool played)
    {
        if(played || !Near(p,2.4f)) return;
        played=true;
        Play("Whoosh",SoundBus.Weapon,p,.54f,7,Vary(.13f));
    }

    internal void Shield(Vector3 center)
    {
        if(time<nextShield) return;
        nextShield=time+.25f;
        Play("Arc",SoundBus.Effect,center,.43f,13,1.43f);
    }

    internal void EmissionSound(Vector3 pos,byte substance)
    {
        if(time<nextEmitter || !Near(pos,15)) return;
        nextEmitter=time+.44f;
        Play(Liquid(substance)?"Wade":"Whoosh",SoundBus.Effect,pos,.34f,15,Vary(.15f));
    }

    internal void Fragment(Vector3 position,byte material,float gain)
    {
        if(time<nextFragment || !Near(position,20)) return;
        nextFragment=time+.14f;
        string key=Material(material) switch
        {
            "Wood" or "BurningWood"=>"Crack", "Glass" or "Ice"=>"Glass",
            "Steel" or "Hull" or "ChainLink" or "Провод"=>"Metal", _=>"Rubble"
        };
        Play(key,SoundBus.Impact,position,Mathf.Clamp(gain,.12f,.4f),20,Vary(.25f));
    }

    // Один акцент на разрыв или перелом, даже когда несколько дробин
    // приходят в соседние тики. Отдельно от удара по стене за целью.
    float nextWound,nextSever;
    internal void Wound(Vector3 pos,bool bone,bool sever,bool fatal)
    {
        if(paused || !Near(pos,29) || time<(sever?nextSever:nextWound))return;
        nextWound=time+.083f;
        if(sever)nextSever=time+.105f;
        if(bone || sever)Play("Crack",SoundBus.Impact,pos,sever?.53f:.37f,29,sever?.79f:1.28f,.012f);
        if(sever || fatal)Play("Strike",SoundBus.Impact,pos,.68f,29,.61f,.046f);
    }

    internal void Hit(Vector3 pos,bool actor)
    {
        if(time<nextImpact || !Near(pos,35)) return;
        nextImpact=time+.045f;
        byte id=Cell(pos,true);
        string key=actor?"Strike":Liquid(id)?"Wade":Material(id) switch
        {
            "Steel" or "Hull" or "ChainLink" or "Провод"=>"Metal",
            "Wood" or "BurningWood"=>"Crack",
            "Glass" or "Ice" or "FrozenWater"=>"Glass",
            "Grass" or "Leaves"=>"Grass",
            _=>"Rubble"
        };
        Play(key,SoundBus.Impact,pos,.69f,35,Vary(.13f));
        if(key=="Metal") Play("Ricochet",SoundBus.Impact,pos,.28f,28,Vary(.2f),.027f);
    }

    internal void Blast(Vector3 center,float radius)
    {
        if(time<nextBlast || !Near(center,82) || radius<=0) return;
        nextBlast=time+.067f;
        float range=Vector3.Distance(center,ears);
        if(range<32) Music?.Activity.Raise(range<14 ? MusicState.Peak : MusicState.Pressure);
        string key=range>32?"Far":radius<3?"Near":radius<6?"Heavy":"Deep";
        Play(key,SoundBus.Impact,center,1,82,Vary(.1f),range/343);
    }

    readonly int[] brokenCount=new int[4];
    readonly Vector3[] brokenPoint=new Vector3[4];
    static readonly string[] breaks={"Rubble","Crack","Glass","Metal"};
    float nextBreak;
    internal void Debris(Vector3[] cells,byte[] types,int count)
    {
        if(count==0 || time<nextBreak) return;
        System.Array.Clear(brokenCount,0,4);
        for(int i=0;i<count;i++)
        {
            var p=cells[i]*vs;
            if(!Near(p,30)) continue;
            int k=Material(types[i]) switch
            {
                "Glass" or "FrozenWater" or "Ice"=>2, "Wood" or "BurningWood"=>1,
                "Steel" or "Hull" or "ChainLink" or "Провод"=>3, _=>0
            };
            if(brokenCount[k]++==0) brokenPoint[k]=p;
        }
        for(int i=0;i<4;i++)
        {
            int n=brokenCount[i];
            if(n==0) continue;
            Music?.Activity.Raise(n>=10 ? MusicState.Pressure : MusicState.Growth);
            nextBreak=time+.15f;
            Play(breaks[i],SoundBus.Impact,brokenPoint[i],Mathf.Min(.68f,.19f+.05f*n),30,
                n>10?.71f:Vary(.18f),.065f+i*.026f);
            if(n>=10) Play("Rubble",SoundBus.Impact,brokenPoint[i],.44f,27,Vary(.2f),.34f);
        }
    }

    internal static (string key,float pitch) Animal(Species kind,bool danger) => kind switch
    {
        Species.Dog=>(danger?"Growl":"Dog",.94f), Species.Cat=>("Cat",1),
        Species.Cock=>("Cock",1), Species.Hen=>("Hen",1), Species.Chick=>("Hen",1.82f),
        Species.Duck=>("Duck",1), Species.Goose=>("Duck",.76f),
        Species.Cow=>("Cow",1), Species.Calf=>("Cow",1.4f), Species.Bull=>("Cow",.72f),
        Species.Pig=>("Pig",1), Species.Piglet=>("Pig",1.5f), Species.Boar=>("Pig",.61f),
        Species.Goat=>("Goat",1), Species.Buck=>("Goat",.82f), Species.Kid=>("Goat",1.41f),
        Species.Sheep=>("Sheep",1), Species.Ram=>("Sheep",.76f), Species.Lamb=>("Sheep",1.44f),
        Species.Horse=>("Horse",1), Species.Crow=>("Crow",1), Species.Rabbit=>("Squeak",1),
        Species.Wolf=>("Growl",.61f), Species.Fox=>("Dog",1.46f),
        _=>(null,1)
    };

    internal void PanicCall(VillagePopulation.Creature c)
    {
        if(!Near(c.position,12) || time<nextSpeech) return;
        nextSpeech=time+1.2f;
        Play("Помоги",SoundBus.Speech,c.body.Bounds.center,.91f,12,1+.035f*(c.root%5));
    }

    internal void Call(VillagePopulation.Creature c,bool alarm,bool pain=false)
    {
        bool human=c.Person;
        float range=alarm?39:19;
        if(!Near(c.position,range) || time<(human?nextSpeech:nextCall)) return;
        float mutation=MutationVoice(c);
        if(alarm) MutantCall(c,mutation,pain);
        if(human)
        {
            nextSpeech=time+(pain?1.2f:2.65f);
            int index=random.Next(CallKeys.Length);
            if(index==previousCall) index=(index+1)%CallKeys.Length;
            previousCall=index;
            string phrase=pain?"Ай":c.furious?"Стой":CallKeys[index];
            Play(phrase,SoundBus.Speech,c.body.Bounds.center,.91f,range,
                (.92f+.055f*(c.root%5))*(1-.18f*mutation));
            return;
        }
        nextCall=time+(alarm?.72f:1.55f);
        var (key,pitch)=Animal(c.kind,alarm);
        pitch*=Vary(.07f)*(pain?1.14f:1)*(1-.29f*mutation);
        Play(key,SoundBus.Animal,c.position,alarm?.77f:.46f,range,pitch);
        if(alarm && c.kind is Species.Crow or Species.Hen or Species.Cock or Species.Duck or Species.Goose)
            Play("Wings",SoundBus.Animal,c.position,.42f,16,Vary());
    }

    // Предупреждение для игрока. Не вызывает Noise и не поднимает тревогу.
    internal void Ambush(VillagePopulation.Creature c)
    {
        if(!Near(c.position,11)) return;
        Rattle(c,MutationVoice(c),true);
        if(c.Person) Play("Breath",SoundBus.Speech,c.position,.72f,11,Vary(.12f));
        else Play("Growl",SoundBus.Animal,c.position,.43f,11,c.kind==Species.Wolf?.74f:Vary(.15f));
    }

    internal void Idle(VillagePopulation.Creature c,float dt)
    {
        if(c.memory>0 || !Near(c.position,19) || c.Person && c.traits.Count==0) return;
        c.idleSound-=dt;
        if(c.idleSound>0) return;
        float mutation=MutationVoice(c);
        c.idleSound=8+random.Next(16)+(mutation==0?nightLevel*19:0);
        if(mutation>0 && Near(c.position,11)) Rattle(c,mutation,false);
        else if(!c.Person && (nightLevel<.5f || random.Next(3)==0)) Call(c,false);
    }

    internal void Cue(string key,float gain,float pitch=1) =>
        Play(key,SoundBus.Effect,ears,gain,1,pitch,local:true);
}
