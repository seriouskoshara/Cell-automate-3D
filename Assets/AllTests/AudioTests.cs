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
            Check(UnityEngine.Random.state.Equals(state),"случайные числа физики");
        }
        finally
        {
            env.w.sound=null;
            Object.Destroy(parent);
        }
    }
}
