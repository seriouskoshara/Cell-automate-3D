using System;
using System.Linq;
using UnityEngine;
using Object=UnityEngine.Object;

internal static class AudioTests
{
    static void Check(bool ok,string detail)
    {
        if(!ok) throw new InvalidOperationException("Звук — "+detail);
    }

    internal static void Run(TestFixture fixture,MaterialLibrary library)
    {
        var clips=Resources.LoadAll<AudioClip>("VillageAudio");
        Check(clips.Length>=86 && clips.All(c=>c.channels==1 && c.samples>0),"записи");
        var env=fixture.Make(32,32,32);
        var parent=new GameObject("Проверка звука");
        var mix=new SoundSettings();
        var state=UnityEngine.Random.state;
        try
        {
            using var sound=new WorldAudio(env.w,fixture.reg,library,.25f,mix,parent.transform);
            env.w.sound=sound;
            var channels=parent.GetComponentsInChildren<AudioSource>();
            Check(channels.Length==WorldAudio.Capacity,"размер пула");
            foreach(var channel in channels) channel.mute=true;
            var pos=new Vector3(1.125f,2.125f,2.125f);
            var point=pos+Vector3.right*4;
            sound.Listen(pos,Vector3.right,false);
            Check(sound.Obstruction(pos,point)==0,"прямой путь");
            int wall=env.w.Idx(12,8,8);
            env.ops.Create(wall,fixture.idStone);
            Check(sound.Obstruction(pos,point)>0,"стена");
            env.ops.Clear(wall);
            Check(sound.Obstruction(pos,point)==0,"пролом");
            Check(WorldAudio.StepKey("Grass",false,true)=="GrassSlow" &&
                WorldAudio.StepKey("Wood",true,false)=="Wade","покрытия");
            Check(WorldAudio.Attenuate(2,12)>WorldAudio.Attenuate(8,12) &&
                WorldAudio.Attenuate(12,12)==0,"расстояние");
            var ambusher=new VillagePopulation.Creature {kind=Species.Human,position=point};
            sound.Ambush(ambusher);
            sound.Update(.016f);
            var breath=channels.Single(s=>s.clip);
            Check(breath.clip.name=="Breath" && breath.panStereo>0 && breath.volume>0,"дыхание в засаде");
            float[] air=VillageSynth.Breath();
            Check(air.All(v=>Mathf.Abs(v)<1) && air.Any(v=>v>.1f),"уровень дыхания");
            sound.Reset();
            ambusher.kind=Species.Dog;
            sound.Ambush(ambusher);
            Check(channels.Single(s=>s.clip).clip.name.StartsWith("Growl"),"звук пса в засаде");
            sound.Reset();

            CheckNight(sound,mix,parent,channels,pos,point);
            int roof=env.w.Idx(4,11,8),beam=env.w.Idx(10,11,8);
            byte boards=(byte)library.materials.FindIndex(m=>m.name=="Wood");
            env.ops.Create(roof,boards);
            env.ops.Create(beam,boards);
            sound.Update(2.2f,1);
            sound.Update(13,1);
            Check(channels.Single(s=>s.clip).clip.name.StartsWith("Timber"),"скрип под крышей");
            var wind=parent.GetComponentsInChildren<AudioSource>().Single(s=>s.name=="NightWind");
            Check(wind.GetComponent<AudioLowPassFilter>().enabled,"приглушение улицы под крышей");
            env.ops.Clear(roof);
            env.ops.Clear(beam);
            sound.Reset();

            foreach(Species kind in Enum.GetValues(typeof(Species)))
            {
                if(kind==Species.Human) continue;
                var (key,pitch)=WorldAudio.Animal(kind,true);
                sound.Play(key,SoundBus.Animal,point,.5f,20,pitch);
                Check(channels.Any(s=>s.clip && s.clip.name.StartsWith(key)),kind.ToString());
                sound.Reset();
            }
            foreach(string phrase in WorldAudio.CallKeys)
            {
                sound.Preview(SoundBus.Speech);
                var line=channels.Single(s=>s.clip).clip;
                var pcm=new float[line.samples];
                Check(line.name==phrase && line.GetData(pcm,0) &&
                    pcm.All(v=>Mathf.Abs(v)<1) && pcm.Any(v=>v>.1f),phrase);
            }
            sound.Reset();
            Check(!sound.SpeakText("...") && sound.SpeakText("Ёж, стой!"),"ввод текста");
            var letters=VillageSynth.Transcribe("абвгдеёжзийклмнопрстуфхцчшщъыьэюя");
            Check(VillageSynth.Speak(letters).All(v=>Mathf.Abs(v)<1),"алфавит");
            sound.Reset();
            var particles=new FreeParticles(env.w,env.ops,fixture.reg,32);
            try
            {
                particles.QueueBlastSound(9,8,8,4);
                Check(channels.All(s=>!s.clip),"в фоне нельзя запускать аудио");
                particles.PlayBlasts();
                Check(channels.Count(s=>s.clip && s.clip.name=="Heavy")==1,"взрыв реакции");
                sound.Reset();
                particles.PlayBlasts();
                Check(channels.All(s=>!s.clip),"повторный взрыв");
                byte wood=(byte)library.materials.FindIndex(m=>m.name=="Wood");
                particles.RecordBreak(point/.25f,wood);
                particles.DrainDust(new BreakDust());
                Check(channels.Single(s=>s.clip).clip.name.StartsWith("Crack"),"обломки дерева");
            }
            finally { particles.Dispose(); }
            sound.Reset();
            foreach(int barrels in new[]{1,2})
            {
                var round=new GunRound {payload=GunCard.Buckshot};
                sound.Shot(pos,round,true,barrels,9);
                var report=channels.Single(s=>s.clip && s.clip.name==(barrels==1?"Report":"DoubleReport"));
                Check(channels.Count(s=>s.clip)==barrels+1,"число каналов залпа");
                CheckReport(report.clip);
                sound.Reset();
            }
            foreach(var shell in new[]{GunCard.Buckshot,GunCard.Blast,GunCard.Compressor,GunCard.Absorber,
                GunCard.Reflector,GunCard.Spray,GunCard.Exchange,GunCard.Deposit})
            {
                for(int j=0;j<32;j++)sound.Shell(point,shell,4);
                sound.Update(.016f);
                var cue=channels.Single(s=>s.clip);
                Check(cue.panStereo>0 && cue.volume>0,"позиция оболочки "+shell);
                CheckReport(cue.clip);
                sound.Reset();
            }
            mix.impacts=0;
            sound.Shell(point,GunCard.Absorber,4);
            Check(channels.All(s=>!s.clip),"громкость срабатывания");
            mix.impacts=1;
            sound.Reset();
            sound.Shot(point,default,false);
            sound.Update(.016f);
            var shot=channels.Single(s=>s.clip);
            Check(shot.clip.name.StartsWith("Shotgun") && shot.panStereo>.5f && shot.volume>0,"выстрел справа");
            sound.Listen(pos,Vector3.left,true);
            sound.Foot(pos,true,Species.Human,1,false);
            Check(channels.Count(s=>s.clip)==1,"пауза");
            sound.Listen(pos,Vector3.left,false);
            mix.weapons=0;
            sound.Update(.016f);
            Check(shot.panStereo<-.5f && shot.volume==0,"поворот и громкость");
            for(int i=0;i<100;i++) sound.Play("Strike",SoundBus.Impact,point,.5f,10);
            Check(channels.Count(s=>s.clip)==WorldAudio.Capacity,"ограничение пула");
            sound.Reset();
            Check(channels.All(s=>!s.clip),"перезапуск");
            mix.weapons=.85f;
            sound.Reload(pos,true,false);
            sound.Reload(pos,true,true);
            sound.Update(.12f);
            float open=channels.Single(s=>s.clip && s.clip.name.StartsWith("OpenGun")).volume;
            float close=channels.Single(s=>s.clip && s.clip.name.StartsWith("Lock")).volume;
            Check(close>0 && close<open*.65f,"уровень защёлки при перезарядке");
            sound.Reset();
            CheckMusic(sound,parent,pos);
            Check(UnityEngine.Random.state.Equals(state),"случайные числа физики");
        }
        finally
        {
            env.w.sound=null;
            Object.Destroy(parent);
        }
    }

    static void CheckNight(WorldAudio sound,SoundSettings mix,GameObject parent,AudioSource[] channels,
        Vector3 pos,Vector3 point)
    {
        var beds=parent.GetComponentsInChildren<AudioSource>().Where(s=>s.loop).ToArray();
        var wind=beds.Single(s=>s.name=="NightWind");
        var cricket=beds.Single(s=>s.name=="Cricket");
        sound.Update(15);
        float day=cricket.volume;
        Check(wind.volume==0 && channels.All(s=>!s.clip),"дневная тишина");
        sound.Update(2.2f,1);
        float outside=wind.volume;
        Check(outside>0 && cricket.volume>day,"ночное окружение");
        sound.Update(13,1);
        var call=channels.Single(s=>s.clip);
        Check(call.clip.name.StartsWith("Owl") || call.clip.name.StartsWith("Howl"),"ночной голос");
        mix.ambience=0;
        sound.Update(.1f,1);
        Check(call.volume==0 && wind.volume==0,"громкость ночного окружения");
        mix.ambience=.55f;
        sound.Reset();
        sound.Update(1,1,warning:1);
        var beat=channels.Single(s=>s.clip);
        Check(beat.clip.name.StartsWith("Heart") && beat.panStereo==0 && beat.volume>0 &&
            wind.volume<outside,"сердцебиение перед импульсом");
        sound.Reset();
        mix.heartbeat=0;
        sound.Update(1,health:.12f);
        Check(channels.All(s=>!s.clip),"отключение пульса");
        mix.heartbeat=.65f;
        sound.Update(1,health:.12f);
        Check(channels.Single(s=>s.clip).clip.name.StartsWith("Heart"),"ранение героя");
        sound.Reset();
        var c=new VillagePopulation.Creature {kind=Species.Dog,cycle=14,position=point};
        Check(WorldAudio.MutationVoice(c)==0,"пропущенные циклы");
        c.traits.Add(Mutation.Strength);
        float first=WorldAudio.MutationVoice(c);
        c.humanity=30;
        Check(first>0 && WorldAudio.MutationVoice(c)>first,"человечность и голос");
        sound.Ambush(c);
        sound.Update(.1f);
        Check(channels.Any(s=>s.clip && s.clip.name.StartsWith("Rattle") && s.panStereo>0),"хрип в засаде");
        sound.Reset();
        sound.Call(c,true);
        sound.Update(.1f);
        Check(channels.Any(s=>s.clip && s.clip.name.StartsWith("Snarl") && s.volume>0),"угроза мутанта");
        sound.Reset();
        sound.Listen(pos,Vector3.right,true);
        sound.MutationAt(point,false);
        sound.MutationAt(pos-Vector3.right,true);
        sound.MutationAt(point,false);
        sound.Update(1,1);
        Check(channels.All(s=>!s.clip),"публикация на паузе");
        sound.Listen(pos,Vector3.right,false);
        sound.Update(.1f);
        var split=channels.Single(s=>s.clip);
        Check(split.clip.name.StartsWith("Bellow") && split.panStereo<0,"ближайшее деление");
        mix.mutants=0;
        sound.Update(.1f);
        Check(split.volume==0,"отключение голоса мутанта");
        mix.mutants=.78f;
        sound.Reset();
    }

    static void CheckMusic(WorldAudio sound,GameObject parent,Vector3 pos)
    {
        var catalog=MusicLibrary.Load();
        Check(catalog?.title=="Cubic Rot" && catalog.sample_rate==48000 && catalog.bar_frames==117551 &&
            catalog.layers.Select(l=>l.bars).SequenceEqual(new[]{20,24,12,32,32,32,16}),
            "сетка и фразы Cubic Rot");
        Check(catalog.layers.All(l=>l.clip.Contains(" Rot ")) &&
            catalog.layers.Select(l=>l.clip).Distinct().Count()==7,"только стемы Cubic Rot");
        Check(catalog.gains_linear.Still.Skip(3).All(v=>v==0) &&
            catalog.gains_linear.Peak.Skip(3).All(v=>v==1) && catalog.Trim(MusicState.Peak)<1,
            "ударные, бас и соло");
        CheckTransitions(catalog);
        int before=parent.GetComponentsInChildren<AudioSource>().Length;
        sound.EnableMusic();
        var music=sound.Music;
        Check(parent.GetComponentsInChildren<AudioSource>().Length==before+catalog.layers.Length,"независимые слои музыки");
        var a=music.Activity;
        sound.Listen(pos,Vector3.right,false);
        sound.Update(.5f,1,warning:1);
        float low=music.FocusGain;
        Check(low>.6f && low<.8f,"музыка оставляет место сердцебиению");
        music.Preview=(int)MusicState.Peak;
        Check(music.FocusGain==1,"громкость предпрослушивания");
        music.Preview=-1;
        sound.Update(.3f,1);
        Check(music.FocusGain>low && music.FocusGain<1,"плавный возврат музыки");
        sound.Reset();
        Check(music.FocusGain==1,"громкость после перезапуска");
        sound.Shot(pos+Vector3.right*50,default,false);
        Check(a.State==MusicState.Still,"далёкий выстрел");
        sound.Foot(pos,true,Species.Human,1,false);
        Check(a.State==MusicState.Growth,"движение героя");
        sound.Shot(pos,default,true);
        Check(a.State==MusicState.Pressure,"одиночный выстрел");
        a.Tick(1,null,null);
        sound.Shot(pos,default,true);
        Check(a.State==MusicState.Peak,"перестрелка");
        a.Tick(4.1f,null,null);
        Check(a.State==MusicState.Pressure,"спад после боя");
        a.Tick(5,null,null);
        Check(a.State==MusicState.Growth,"затихание ритма");
        a.Tick(4,null,null);
        Check(a.State==MusicState.Still,"возврат в покой");
        sound.Blast(pos,3);
        Check(a.State==MusicState.Peak,"близкий взрыв");
        sound.Suspend();
        Check(a.State==MusicState.Still && music.Preview==-1,"сброс музыки");
    }

    static void CheckTransitions(MusicLibrary catalog)
    {
        var mix=new MusicMix(catalog);
        double bar=catalog.BarSeconds,beat=bar/4;
        mix.Start(MusicState.Still);
        mix.Tick(.1,MusicState.Pressure,false);
        Check(mix.State==MusicState.Still && mix.levels[4]==0,"ожидание доли");
        mix.Tick(.2,MusicState.Peak,false);
        mix.Tick(beat-.06,MusicState.Peak,false);
        float kick=catalog.Trim(MusicState.Peak);
        Check(Mathf.Abs(mix.levels[4]-kick*.5f)<.001f,"вход ритма до атаки");
        mix.Tick(beat,MusicState.Peak,false);
        Check(mix.State==MusicState.Peak && Mathf.Approximately(mix.levels[4],kick),"атака на доле");
        mix.Tick(beat+.1,MusicState.Growth,false);
        mix.Tick(2*beat,MusicState.Growth,false);
        Check(mix.State==MusicState.Peak,"спад ждёт такта");
        mix.Tick(bar,MusicState.Growth,false);
        Check(mix.State==MusicState.Growth && mix.levels[3]>0 && mix.levels[6]==0,"спад на такте");
        mix.Tick(bar+.1,MusicState.Peak,false);
        mix.Tick(bar+.2,MusicState.Still,true);
        mix.Tick(bar+beat,MusicState.Still,true);
        Check(mix.State==MusicState.Still && mix.levels[4]==0,"прослушивание отменяет запланированный вход");
    }

    static void CheckReport(AudioClip clip)
    {
        var pcm=new float[clip.samples];
        Check(clip.GetData(pcm,0) && pcm.All(x=>Mathf.Abs(x)<.8f) && pcm.Any(x=>Mathf.Abs(x)>.5f) &&
            Mathf.Abs(pcm[0])<.001f && Mathf.Abs(pcm[pcm.Length-1])<.001f,"границы сигнала "+clip.name);
    }
}
