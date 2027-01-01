using System;
using System.Collections.Generic;
using UnityEngine;

// Общая подложка для нитей дерева и схемы. Перестраиваем только при изменениях.
internal sealed class GraphWires : IDisposable
{
    internal readonly struct Wire
    {
        internal readonly Vector2 from,to;
        internal readonly Color32 color;
        internal readonly bool on,arrow;
        internal Wire(Vector2 from,Vector2 to,Color color,bool on,bool arrow)
        {this.from=from;this.to=to;this.color=color;this.on=on;this.arrow=arrow;}
    }
    readonly List<Wire> lines=new();
    int count;
    bool changed;
    Texture2D tex;
    Color32[] data;
    int width,height;
    Vector2 origin;
    internal void Begin(Rect bounds){count=0;origin=bounds.position;}
    internal void Add(Vector2 from,Vector2 to,Color color,bool on=false,bool arrow=false)
    {
        var line=new Wire(from-origin,to-origin,color,on,arrow);
        if(count>=lines.Count){lines.Add(line);changed=true;}
        else
        {
            var old=lines[count];
            if(line.from!=old.from || line.to!=old.to || !line.color.Equals(old.color) || line.on!=old.on || line.arrow!=old.arrow)
            {lines[count]=line;changed=true;}
        }
        count++;
    }
    void Stamp(Vector2 p,float r,Color32 color)
    {
        int x0=Mathf.Max(0,(int)(p.x-r-1)),x1=Mathf.Min(width-1,(int)(p.x+r+1));
        int y0=Mathf.Max(0,(int)(p.y-r-1)),y1=Mathf.Min(height-1,(int)(p.y+r+1));
        for(int y=y0;y<=y1;y++)for(int x=x0;x<=x1;x++)
        {
            float dx=x-p.x,dy=y-p.y;
            float a=r+.55f-Mathf.Sqrt(dx*dx+dy*dy);
            if(a<=0)continue;
            int idx=(height-1-y)*width+x;
            var c=color;c.a=(byte)(c.a*Mathf.Min(a,1));
            if(c.a>=data[idx].a)data[idx]=c;
        }
    }
    void Draw(Wire wire)
    {
        var a=wire.from;var b=wire.to;
        float dy=(b.y-a.y)*.53f;
        var c=a+Vector2.up*dy;
        var d=b-Vector2.up*dy;
        int steps=Mathf.Clamp(Mathf.CeilToInt((Mathf.Abs(a.x-b.x)+Mathf.Abs(a.y-b.y))*2),2,4800);
        for(int i=0;i<=steps;i++)
        {
            float t=(float)i/steps,q=1-t;
            var p=a*(q*q*q)+c*(3*q*q*t)+d*(3*t*t*q)+b*(t*t*t);
            Stamp(p,wire.on?1.13f:.73f,wire.color);
        }
        if(!wire.arrow || (b-a).sqrMagnitude<400)return;
        // Касательная кубической кривой в середине пролёта.
        var axis=(b+d-a-c).normalized;
        var side=new Vector2(-axis.y,axis.x);
        var tip=(a+b)*.5f+axis*5;
        var ink=wire.color;
        ink.a=(byte)Math.Max(ink.a,(byte)215);
        for(int i=0;i<=9;i++)
        {
            var p=tip-axis*i;
            Stamp(p+side*(i*.55f),1.1f,ink);
            Stamp(p-side*(i*.55f),1.1f,ink);
        }
    }
    internal void Paint(Rect bounds)
    {
        if(Event.current.type!=EventType.Repaint)return;
        int w=Mathf.CeilToInt(bounds.width),h=Mathf.CeilToInt(bounds.height);
        if(count!=lines.Count){lines.RemoveRange(count,lines.Count-count);changed=true;}
        if(count==0)return;
        if(!tex || w!=width || h!=height)
        {
            Dispose();
            width=w;height=h;
            tex=new Texture2D(w,h,TextureFormat.RGBA32,false){hideFlags=HideFlags.HideAndDontSave};
            data=new Color32[w*h];changed=true;
        }
        if(changed)
        {
            Array.Clear(data,0,data.Length);
            for(int i=0;i<count;i++)if(!lines[i].on)Draw(lines[i]);
            for(int i=0;i<count;i++)if(lines[i].on)Draw(lines[i]);
            tex.SetPixels32(data);tex.Apply(false);changed=false;
        }
        GUI.DrawTexture(bounds,tex);
    }
    public void Dispose()
    {
        if(!tex)return;
        if(Application.isPlaying)UnityEngine.Object.Destroy(tex);
        else UnityEngine.Object.DestroyImmediate(tex);
        tex=null;
    }
}
