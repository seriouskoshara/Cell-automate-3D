using System;

// Короткие слои поверх полевых записей. Частота меняется в Гц, время в секундах.
// Все сэмплы готовятся вместе с голосами мира, до первого выстрела.
internal static class WeaponSynth
{
    const int Rate=VillageSynth.Rate;
    const double Tau=2*Math.PI;

    sealed class Layer
    {
        readonly float[] samples;
        readonly Random noise;
        internal Layer(int ms,int seed)
        {
            samples=new float[Rate*ms/1000];
            noise=new Random(seed);
        }

        // Линейное скольжение с экспоненциальным спадом и короткой атакой.
        internal void Tone(double delay,double length,double start,double end,double level,
            double attack=.001,double decay=4,double grit=0)
        {
            double phase=0;
            int offset=(int)(delay*Rate);
            int count=Math.Min(samples.Length-offset,(int)(length*Rate));
            for(int i=0;i<count;i++)
            {
                double t=(double)i/count;
                phase+=Tau/Rate*(start+(end-start)*t);
                double env=Math.Min(1,i/(attack*Rate))*Math.Exp(-decay*t)*Math.Min(1,(count-i)/150d);
                samples[offset+i]+=(float)(level*env*Math.Sin(phase+grit*Math.Sin(phase*2.39)));
            }
        }

        // Шум между двумя скользящими фильтрами. Обратная огибающая для втягивания.
        internal void Air(double delay,double length,double start,double end,double level,bool reverse=false)
        {
            int offset=(int)(delay*Rate);
            int count=Math.Min(samples.Length-offset,(int)(length*Rate));
            double fast=0,slow=0;
            for(int i=0;i<count;i++)
            {
                double t=(double)i/count;
                double k=1-Math.Exp(-Tau/Rate*(start+(end-start)*t));
                double input=noise.NextDouble()*2-1;
                fast+=k*(input-fast);
                slow+=k*.24*(input-slow);
                double env=Math.Exp(-4*(reverse?1-t:t))*Math.Min(1,Math.Min(i,count-i)/24d);
                samples[offset+i]+=(float)(level*(fast-slow)*env);
            }
        }

        internal void Fragments(int count,double offset,double span,double pitch)
        {
            for(int i=0;i<count;i++)
            {
                double at=offset+span*noise.NextDouble();
                double hz=pitch*(.6+noise.NextDouble());
                Tone(at,.027+.077*noise.NextDouble(),hz,.73*hz,.16,.0004,5,.42);
                Air(at,.016,6300,1200,.32);
            }
        }

        internal float[] Finish()
        {
            double peak=.001;
            for(int i=0;i<samples.Length;i++)
            {
                samples[i]=(float)Math.Tanh(samples[i]*1.35);
                peak=Math.Max(peak,Math.Abs(samples[i]));
            }
            float gain=(float)(.77/peak);
            for(int i=0;i<samples.Length;i++)samples[i]*=gain;
            return samples;
        }
    }

    internal static float[] Report(bool pair)
    {
        var s=new Layer(410,pair?341:758);
        s.Air(0,.026,7800,1500,1.35);
        s.Tone(0,.038,1230,140,.42,.0004,5,1.18);
        s.Tone(.002,.074,184,62,.57,.002,3,.54);
        s.Tone(.024,.32,pair?87:106,39,.63,.021,4,.27);
        s.Air(.029,.36,840,120,.95);
        s.Air(.076,.18,3200,540,.23);
        s.Fragments(pair?11:6,.041,.103,2050);
        return s.Finish();
    }

    internal static float[] Impact(GunCard shell)
    {
        var s=new Layer(shell==GunCard.Blast?620:390,1030+(int)shell);
        switch(shell)
        {
            case GunCard.Blast:
                s.Air(0,.28,4300,340,1.05);
                s.Tone(.002,.1,238,48,.67,.001,4,.7);
                s.Tone(.021,.53,78,35,.54,.014);
                s.Fragments(26,.033,.41,1640);
                break;
            case GunCard.Compressor:
            case GunCard.Absorber:
                bool dense=shell==GunCard.Compressor;
                s.Air(0,.225,220,4300,1.1,true);
                s.Tone(0,.226,dense?121:282,dense?760:1430,.29,.21,.23,.48);
                s.Tone(0,.226,410,62,.35,.12,.43,.28);
                s.Tone(.223,.166,dense?146:225,43,.83,.002,4,.45);
                s.Air(.224,.105,4500,330,.66);
                break;
            case GunCard.Reflector:
                s.Tone(0,.165,3020,790,.42,.001,4,.34);
                s.Tone(.031,.28,1570,430,.22,.006);
                s.Air(0,.065,7600,820,1);
                break;
            case GunCard.Exchange:
            case GunCard.Convert:
                s.Tone(0,.26,276,1270,.41,.005,3,.62);
                s.Tone(.038,.32,1680,234,.33,.007,3,.32);
                s.Fragments(8,.022,.21,2650);
                break;
            case GunCard.Open:
            case GunCard.Spray:
                s.Air(0,.33,6800,450,1.4);
                s.Tone(0,.122,340,90,.33,.002,5,.86);
                s.Fragments(11,.026,.13,1100);
                break;
            case GunCard.Buckshot:
                s.Fragments(17,0,.103,2330);
                s.Air(.006,.19,1640,360,.74);
                break;
            default:
                s.Tone(0,.18,530,94,.53,.002,5,.76);
                s.Air(0,.152,3920,730,.9);
                s.Fragments(5,.014,.078,1470);
                break;
        }
        return s.Finish();
    }
}
