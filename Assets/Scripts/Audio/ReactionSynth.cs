using System;

// Nonverbal articulation for the cycle scene. Measure the resonances of the
// selected actor once. Both breaths use these same filters and fresh airflow.
internal static partial class VillageSynth
{
    // Match the loudest 100 ms rather than averages including pauses. A short
    // cry and two gasps separated by silence should have the same headroom.
    internal static (double rms,double peak) VoiceLevel(float[] pcm)
    {
        int window=Math.Min(Rate/10,pcm.Length);
        double sum=0,best=0,peak=0;
        for(int i=0;i<pcm.Length;i++)
        {
            sum+=pcm[i]*pcm[i];
            if(i>=window)sum-=pcm[i-window]*pcm[i-window];
            best=Math.Max(sum,best);
            peak=Math.Max(peak,Math.Abs(pcm[i]));
        }
        return (Math.Sqrt(best/Math.Max(1,window)),peak);
    }

    static void MatchLevel(float[] pcm,double target)
    {
        var (rms,peak)=VoiceLevel(pcm);
        if(peak<.00001 || rms==0)return;
        float gain=(float)Math.Min(.72/peak,target/rms);
        for(int i=0;i<pcm.Length;i++)pcm[i]*=gain;
    }

    // Only the slow air pressure curve survives. Neither the pitch nor the
    // waveform of the original shared breathing track reaches the mixer.
    internal static float[] Pressure(float[] pcm)
    {
        int step=Rate/100;
        var curve=new float[pcm.Length/step+2];
        for(int i=1;i<curve.Length-1;i++)
        {
            double energy=0;
            for(int j=(i-1)*step;j<i*step;j++)energy+=pcm[j]*pcm[j];
            curve[i]=(float)Math.Sqrt(energy/step);
        }
        return curve;
    }

    // Estimate a formant centre in each band. Pre-emphasis reduces the impact
    // of low pitched harmonics, especially on the deeper male samples.
    static double Centre(float[] voice,int low,int high,int width)
    {
        double total=0,moment=0;
        for(int hz=low;hz<=high;hz+=width/2)
        {
            Resonator r=default;
            r.Tune(hz,width);
            double energy=0;
            for(int j=1;j<voice.Length;j++)
            {
                double y=r.Tick(voice[j]-.84*voice[j-1]);
                energy+=y*y;
            }
            total+=energy;
            moment+=hz*energy;
        }
        return total>0?moment/total:(low+high)*.5;
    }

    internal static (float[] inhale,float[] exhale) Reaction(float[] voice,float[] intake,float[] release,int profile)
    {
        MatchLevel(voice,.16);
        double f1=Centre(voice,300,1000,200);
        double f2=Centre(voice,950,2150,300);
        double f3=Centre(voice,2100,3900,450);
        var random=new Random(7103+profile*773);
        bool senior=profile%3==2;
        int centre=0;
        double energy=0,largest=0;
        for(int i=0;i<Math.Min(voice.Length,Rate/2);i++)
        {
            energy+=voice[i]*voice[i];
            if(i>=Rate/12)energy-=voice[i-Rate/12]*voice[i-Rate/12];
            if(energy>largest){largest=energy;centre=i;}
        }
        float[] Air(float[] curve,bool into)
        {
            int length=(int)(Rate*(into?.73:1.13)*(senior?1.09:profile%3==0?.89:1));
            var samples=new float[length];
            Resonator throat=default,mouth=default,front=default;
            double flow=0,flutter=0;
            for(int i=0;i<length;i++)
            {
                double t=(double)i/Rate,x=(double)i/length;
                if(i%96==0)
                {
                    double opening=into?.74+.48*x:1-.47*x;
                    throat.Tune(f1*opening,135);
                    mouth.Tune(f2*(into?.86+.34*x:1-.28*x),310);
                    front.Tune(f3*(into?1.05:.95),640);
                    flutter=.9*flutter+.1*(random.NextDouble()*2-1);
                }
                double pressure=x*(curve.Length-1);
                int k=(int)pressure;
                double amount=curve[k]+(pressure-k)*(curve[k+1]-curve[k]);
                double air=random.NextDouble()*2-1;
                flow+=.32*(air-flow);
                double texture=throat.Tick(flow)+.44*mouth.Tick(flow)+.26*front.Tick(flow);
                double tremor=1+flutter*(senior?.96:.44)+(senior?.072:.022)*Math.Sin(Tau*7*t);
                double envelope=into?Math.Sin(Math.PI*x)*(.56+.72*x):Math.Min(1,13*x)*Math.Exp(-2.2*x);
                samples[i]=(float)(texture*amount*tremor*envelope);
            }
            MatchLevel(samples,into?.046:.034);

            // A short, soft catch in the throat uses the actual descending
            // end of this voice, never a second speaker or a generic vowel.
            int n=(int)(Rate*(into?.19:.33));
            int begin=(int)(length*(into?.38:.05));
            var catchVoice=new float[n];
            for(int i=0;i<n;i++)
            {
                double x=(double)i/n;
                double source=centre+Rate*(into?.135-.15*x:.026+.22*x);
                int k=(int)source;
                if(k<0 || k+1>=voice.Length)continue;
                double y=voice[k]+(source-k)*(voice[k+1]-voice[k]);
                catchVoice[i]=(float)(y*Math.Sin(Math.PI*x));
            }
            MatchLevel(catchVoice,into?.028:.034);
            for(int i=0;i<n;i++)samples[begin+i]+=catchVoice[i];
            MatchLevel(samples,into?.058:.048);
            return samples;
        }
        return (Air(intake,true),Air(release,false));
    }
}
