using System;
using System.Text;
using UnityEngine;

// Короткие русские окрики. Гласные задаются тремя резонансами речевого тракта,
// у согласных есть отдельный шум, у смычных — пауза перед выбросом воздуха.
internal static partial class VillageSynth
{
    internal const int Rate=24000;
    const double Tau=2*Math.PI;
    struct Resonator
    {
        double a,b,g,y,z;
        internal void Tune(double hz,double width)
        {
            double r=Math.Exp(-Math.PI*width/Rate);
            a=2*r*Math.Cos(Tau*hz/Rate);
            b=r*r;
            g=(1-r)*Math.Sin(Tau*hz/Rate);
        }
        internal double Tick(double input)
        {
            double sample=g*input+a*y-b*z;
            z=y; y=sample;
            return sample;
        }
    }

    // Длительность в мс, частоты в Гц, доля шума и сила.
    static (int ms,int f1,int f2,int f3,double noise,double gain) Phone(char ch) => ch switch
    {
        'а'=>(185,810,1280,2600,.025,1), 'о'=>(178,515,890,2450,.025,1),
        'э'=>(170,575,1830,2630,.02,1), 'и'=>(155,285,2250,3000,.02,.89),
        'у'=>(142,330,745,2240,.015,.96), 'й'=>(106,260,2350,3120,.03,.62),
        'н'=>(94,260,1450,2200,.04,.45), 'м'=>(98,250,1010,2020,.03,.46),
        'ы'=>(148,395,1370,2350,.025,.9), 'л'=>(88,375,1070,2530,.04,.55),
        'р'=>(92,410,1510,2150,.08,.56), 'з'=>(95,420,3860,5620,.7,.53),
        'х'=>(105,1140,1780,2890,1,.56), 'ф'=>(97,1300,2900,5300,1,.47),
        'в'=>(75,335,1150,2400,.43,.48), 'ж'=>(124,440,1850,2890,.7,.58),
        'с'=>(120,3900,5520,7300,1,.53), 'ш'=>(135,1650,2620,3950,1,.55),
        'т'=>(65,1500,3850,5100,1,.49), 'д'=>(59,510,1840,2880,.85,.58),
        'п'=>(74,650,1200,2480,1,.61), 'г'=>(70,530,1550,2420,.88,.57),
        'к'=>(75,1050,2100,3040,1,.59), 'б'=>(65,480,1120,2150,.8,.58),
        ' '=>(74,300,1200,2400,0,0),
        _=>throw new ArgumentException("Нет фонемы "+ch)
    };

    // Небольшой фонетический алфавит для пробы своих реплик. Встроенные
    // фразы используют уточнённую транскрипцию без словаря и сетевых служб.
    internal static string Transcribe(string text)
    {
        var result=new StringBuilder();
        bool vowel=true;
        foreach(char ch in text.ToLowerInvariant())
        {
            if(result.Length>=64) break;
            switch(ch)
            {
                case 'ь': case 'ъ': vowel=true; continue;
                case 'я': case 'ё': case 'ю': case 'е':
                    if(vowel || ch=='ю') result.Append('й');
                    result.Append(ch switch { 'я'=>'а','ё'=>'о','ю'=>'у',_=>'э' });
                    break;
                case 'ц': result.Append("тс"); break;
                case 'ч': result.Append("тш"); break;
                case 'щ': result.Append("шй"); break;
                default:
                    if(ch>='а' && ch<='я') result.Append(ch);
                    else if(result.Length>0 && result[result.Length-1]!=' ') result.Append(' ');
                    break;
            }
            vowel=ch<'а' || ch>'я' || "аоуыэиеюя".IndexOf(ch)>=0;
        }
        return result.ToString().Trim();
    }

    internal static float[] Speak(string phones)
    {
        var noise=new System.Random(87);
        int length=0;
        foreach(char ch in phones) length+=Phone(ch).ms*Rate/1000;
        var samples=new float[length];
        Resonator first=default,second=default,third=default;
        double phase=0,previous=0;
        float peak=.001f;
        int offset=0;
        for(int p=0;p<phones.Length;p++)
        {
            var f=Phone(phones[p]);
            var next=p+1<phones.Length?Phone(phones[p+1]):f;
            bool stop="птдгкб".IndexOf(phones[p])>=0;
            bool connected=p>0 && Phone(phones[p-1]).noise<.5 && phones[p-1]!=' ';
            int n=f.ms*Rate/1000;
            for(int j=0;j<n;j++)
            {
                double x=(double)j/n,t=(offset+j)/(double)length;
                double blend=f.noise<.5 && next.noise<.5 ? Math.Clamp((x-.58)/.42,0,1):0;
                if(j%24==0)
                {
                    double width=85+f.noise*520;
                    first.Tune(f.f1+(next.f1-f.f1)*blend,width);
                    second.Tune(f.f2+(next.f2-f.f2)*blend,width*1.25);
                    third.Tune(f.f3+(next.f3-f.f3)*blend,width*1.65);
                }
                // Интонация окрика, срыв на конце и дыхание.
                double hz=153+51*Math.Sin(t*4.25)+4*Math.Sin(t*23)-17*t;
                phase+=hz/Rate;
                phase-=Math.Floor(phase);
                double flow=phase<.62?Math.Pow(Math.Sin(Math.PI*phase/.62),1.25):0;
                double pulse=(flow-previous)*24;
                previous=flow;
                double air=(noise.NextDouble()*2-1)*.84;
                double input=(1-f.noise)*pulse+f.noise*air;
                double value=first.Tick(input)+.65*second.Tick(input)+.37*third.Tick(input);
                double gate=stop?(x<.58?0:Math.Exp(-5*(x-.58))):1;
                double edge=Math.Min(1,Math.Min(j,n-1-j)/100d);
                if(f.noise<.5 && next.noise<.5 && j>n/2 && next.gain>0 && p+1<phones.Length) edge=1;
                if(connected && j<n/2 && f.noise<.5) edge=1;
                if(phones[p]=='р') gate*=.5+.5*Math.Sin(Tau*28*t);
                double fade=Math.Min(1,Math.Min(offset+j,length-1-offset-j)/520d);
                float y=(float)(value*f.gain*gate*edge*fade);
                samples[offset+j]=y;
                peak=Math.Max(peak,Math.Abs(y));
            }
            offset+=n;
        }
        // Единый уровень окриков, в том числе для коротких звуков с резким началом.
        double energy=0;
        for(int i=0;i<length;i++) energy+=samples[i]*samples[i];
        double gain=Math.Min(.73/peak,.148/Math.Sqrt(energy/Math.Max(1,length)+1e-10));
        for(int i=0;i<length;i++) samples[i]*=(float)gain;
        return samples;
    }

    // Вдох и более низкий, длинный выдох. Клип создаётся один раз на мир.
    internal static float[] Breath()
    {
        var samples=new float[Rate*12/10];
        var random=new System.Random(368);
        Resonator throat=default,mouth=default;
        float peak=.001f;
        for(int i=0;i<samples.Length;i++)
        {
            double t=(double)i/Rate;
            bool inhale=t<.42;
            double phase=inhale?t/.42:Math.Clamp((t-.53)/.67,0,1);
            if(i%48==0)
            {
                throat.Tune(inhale?680+170*phase:590-190*phase,210);
                mouth.Tune(inhale?1850:1310,450);
            }
            double air=random.NextDouble()*2-1;
            double envelope=Math.Sin(Math.PI*phase)*(inhale?.72:1.15-.6*phase);
            samples[i]=(float)(envelope*(throat.Tick(air)+.36*mouth.Tick(air)));
            peak=Math.Max(peak,Math.Abs(samples[i]));
        }
        for(int i=0;i<samples.Length;i++) samples[i]*=.74f/peak;
        return samples;
    }

    internal static float[] Effect(string key,float seconds)
    {
        var result=new float[(int)(Rate*seconds)];
        var rng=new System.Random(540);
        double filtered=0;
        for(int i=0;i<result.Length;i++)
        {
            double x=(double)i/result.Length,t=(double)i/Rate;
            filtered+=.15*(rng.NextDouble()*2-1-filtered);
            double Sin(double hz)=>Math.Sin(Tau*t*hz);
            double y=key switch
            {
                "Pulse"=>.31*Sin(150-64*t)+.18*Sin(76-29*t)+.07*Sin(307-116*t),
                "Arc"=>.21*Sin(530+310*t+8*Sin(12))+.17*Sin(1060-330*t),
                "Whoosh"=>filtered*1.28+.07*Sin(1200-1900*t),
                "Ricochet"=>.22*Sin(2750-1950*t+24*Sin(19))+.1*Sin(3100-1250*t),
                "Squeak"=>.21*Sin(1070+235*Sin(3))+.12*Sin(2050+440*Sin(3)),
                "Pickup"=>.26*Sin(760+590*t)+.11*Sin(1518+1180*t),
                _=>0
            };
            result[i]=(float)(y*Math.Sin(Math.PI*x));
        }
        return result;
    }
}

internal sealed partial class WorldAudio
{
    internal static readonly string[] CallKeys={"Эй","Сюда","Стой","Вон он","Вижу","Помоги"};
    internal static readonly string[] Phones={"эй","сйуда","стой","вон он","вижу","памаги"};

    void Generate(string key,float[] samples)
    {
        var clip=AudioClip.Create(key,samples.Length,1,VillageSynth.Rate,false);
        clip.SetData(samples,0);
        generated.Add(clip);
        Add(key,clip);
    }

    const string CustomVoice="Проба речи";
    internal bool SpeakText(string text)
    {
        string phones=VillageSynth.Transcribe(text);
        if(phones.Length==0) return false;
        foreach(var v in voices) if(v.preview) Stop(v);
        if(clips.TryGetValue(CustomVoice,out var list))
        {
            generated.Remove(list[0]);
            UnityEngine.Object.Destroy(list[0]);
            list.Clear();
        }
        Generate(CustomVoice,VillageSynth.Speak(phones));
        Play(CustomVoice,SoundBus.Speech,ears,.76f,1,local:true,preview:true);
        return true;
    }

    void BuildSynth()
    {
        for(int i=0;i<CallKeys.Length;i++) Generate(CallKeys[i],VillageSynth.Speak(Phones[i]));
        Generate("Ай",VillageSynth.Speak("ай"));
        Generate("Breath",VillageSynth.Breath());
        BuildGrowthVoices();
        Generate("Pulse",VillageSynth.Effect("Pulse",1.3f));
        Generate("Arc",VillageSynth.Effect("Arc",.38f));
        Generate("Whoosh",VillageSynth.Effect("Whoosh",.21f));
        Generate("Ricochet",VillageSynth.Effect("Ricochet",.42f));
        Generate("Squeak",VillageSynth.Effect("Squeak",.19f));
        Generate("Pickup",VillageSynth.Effect("Pickup",.18f));
        Generate("Report",WeaponSynth.Report(false));
        Generate("DoubleReport",WeaponSynth.Report(true));
        Generate("Scatter",WeaponSynth.Impact(GunCard.Buckshot));
        Generate("Rupture",WeaponSynth.Impact(GunCard.Blast));
        Generate("Vacuum",WeaponSynth.Impact(GunCard.Absorber));
        Generate("Crush",WeaponSynth.Impact(GunCard.Compressor));
        Generate("Deflect",WeaponSynth.Impact(GunCard.Reflector));
        Generate("Jet",WeaponSynth.Impact(GunCard.Spray));
        Generate("Shift",WeaponSynth.Impact(GunCard.Exchange));
        Generate("ShellTap",WeaponSynth.Impact(GunCard.Deposit));
    }
}
