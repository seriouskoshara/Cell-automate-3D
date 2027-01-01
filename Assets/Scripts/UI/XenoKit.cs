using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

// Экранные цвета sRGB. Всё, включая глифы и обводку, задаётся в единицах макета.
// Этот слой не зависит от UnityEditor, сцены и состояния симуляции.
internal sealed class XenoKit : IDisposable
{
    internal static readonly Color
        Ink = Rgb(0x0C0B10), Surface = Rgb(0x1C1920), Line = Rgb(0x494149),
        Muted = Rgb(0xB6ACAB), Bone = Rgb(0xF5EBD7), Signal = Rgb(0xFF692E),
        Life = Rgb(0xC0F96A), Sensor = Rgb(0xBFA3FF), Alarm = Rgb(0xFF4038);

    internal static Color Rgb(int hex) => new Color32((byte)(hex >> 16),(byte)(hex >> 8),(byte)hex,255);
    internal static Color Tint(Color c,float a) { c.a=a; return c; }

    internal enum Face { Body, Bold, Mono, Title, Number, Mincho, Gothic, Stencil }
    readonly List<Object> owned = new();
    readonly GUIContent content = new();
    readonly GUIStyle type;
    readonly Texture2D band,grid,disc,stroke;
    readonly Font[] fonts;
    readonly Font fallback;

    internal XenoKit()
    {
        fallback = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        var installed = new HashSet<string>(Font.GetOSInstalledFontNames(),StringComparer.OrdinalIgnoreCase);
        Font Local(params string[] names)
        {
            foreach(var name in names)
            {
                if(!installed.Contains(name)) continue;
                var font=Font.CreateDynamicFontFromOSFont(name,32);
                if(font) return Own(font);
            }
            return fallback;
        }
        var body = Local("Arial","Liberation Sans","DejaVu Sans");
        fonts = new[] { body,body,Local("Consolas","Menlo","DejaVu Sans Mono"),
            Local("Times New Roman","Liberation Serif","Georgia","DejaVu Serif"),
            Local("Impact","Helvetica Neue Condensed Black","Arial Black"),
            Resources.Load<Font>("Fonts/XenoMincho"),Resources.Load<Font>("Fonts/XenoGothic"),
            Resources.Load<Font>("Fonts/XenoStencil") };
        type = new GUIStyle(GUIStyle.none) { alignment=TextAnchor.MiddleLeft, wordWrap=false };
        band = Mask(64,64,(x,y)=> (x-y+64)%64<32 ? 1:0,true);
        grid = Mask(48,48,(x,y)=>x==0 || y==0 ? 1:0,true);
        disc = Mask(96,96,(x,y)=>48-Vector2.Distance(new Vector2(x,y),new Vector2(47.5f,47.5f)));
        stroke = Mask(1,8,(x,y)=>Mathf.Min(y,7-y)*.5f);
    }

    T Own<T>(T obj) where T:Object
    {
        obj.hideFlags=HideFlags.HideAndDontSave;
        owned.Add(obj);
        return obj;
    }

    internal Texture2D Mask(int w,int h,Func<int,int,float> sample,bool repeat=false)
    {
        var tex=Own(new Texture2D(w,h,TextureFormat.RGBA32,true) {
            wrapMode=repeat?TextureWrapMode.Repeat:TextureWrapMode.Clamp,
            filterMode=FilterMode.Trilinear
        });
        var pixels=new Color32[w*h];
        for(int y=0;y<h;y++)
        for(int x=0;x<w;x++)
            pixels[x+y*w]=new Color32(255,255,255,(byte)(255*Mathf.Clamp01(sample(x,y))));
        tex.SetPixels32(pixels);
        tex.Apply(true,true);
        return tex;
    }

    internal float pixels=1;
    internal readonly GraphWires threads=new();
    // В карточке всегда одно название. Все прочие сведения принадлежат панели.
    internal void Card(Rect r,string title,Color color,Color label,int size,bool hover=false,bool selected=false,bool? owned=null)
    {
        float stroke=Mathf.Max(1,Mathf.Round((selected?2.5f:hover?1.8f:1.1f)*pixels))/pixels;
        float Snap(float z)=>Mathf.Round(z*pixels)/pixels;
        r=Rect.MinMaxRect(Snap(r.x),Snap(r.y),Snap(r.xMax),Snap(r.yMax));
        Color border=selected?Bone:hover?Bone:Tint(color,.87f);

        var fill=selected?Color.Lerp(Ink,color,.15f):hover?Surface:Ink;
        Box(r.x,r.y,r.width,r.height,fill);
        Box(r.x,r.y,r.width,stroke,border);
        Box(r.x,r.yMax-stroke,r.width,stroke,border);
        Box(r.x,r.y,stroke,r.height,border);
        Box(r.xMax-stroke,r.y,stroke,r.height,border);
        if(owned.HasValue)
        {
            CardMark(r,owned.Value);
            r.xMin+=15;
        }
        var fg=selected || hover?Bone:label;
        float pad=r.width<100?5:7;
        float w=r.width-pad*2;
        int split=title.IndexOf(' ');
        if(split>0 && title.Length*size*.48f>w)
        {
            float h=Mathf.Min(16,r.height*.46f);
            Text(new Rect(r.x+pad,r.center.y-h,w,h),title.Substring(0,split),fg,
                Mathf.Min(15,size,Mathf.FloorToInt(h)),Face.Bold,0,.92f);
            Text(new Rect(r.x+pad,r.center.y,w,h),title.Substring(split+1),fg,
                Mathf.Min(15,size,Mathf.FloorToInt(h)),Face.Bold,0,.92f);
        }
        else Text(new Rect(r.x+pad,r.y,w,r.height),title,fg,size,Face.Bold,0,.94f);
    }

    // Галочка и замок остаются различимы без цветовой легенды.
    internal static void CardMark(Rect r,bool owned)
    {
        float x=r.x+7,y=r.center.y;
        if(owned)
        {
            for(int i=0;i<4;i++)Box(x+i,y-1+i,3,3,Life);
            for(int i=1;i<=7;i++)Box(x+3+i,y+2-i,3,3,Life);
        }
        else
        {
            Box(x+2,y-6,8,7,Muted);
            Box(x+4,y-4,4,5,Ink);
            Box(x,y-1,12,8,Muted);
        }
    }

    public void Dispose()
    {
        threads.Dispose();
        foreach(var asset in owned)
            if(asset)
            {
                if(Application.isPlaying) Object.Destroy(asset);
                else Object.DestroyImmediate(asset);
            }
        owned.Clear();
    }

    // Не даём системной гарнитуре подменить письменность Xeno кириллицей.
    internal void Text(Rect r,string value,Color color,int size=18,Face face=Face.Body,int align=-1,float squeeze=1)
    {
        if(Event.current.type!=EventType.Repaint || string.IsNullOrEmpty(value) || r.width<=0)return;
        var font=fonts[(int)face];
        if(!font) return;
        type.font=font;
        type.fontSize=size;
        type.fontStyle=face is Face.Bold or Face.Title || face==Face.Number && font==fallback
            ? FontStyle.Bold:FontStyle.Normal;
        type.normal.textColor=color;
        content.text=value;
        float width=type.CalcSize(content).x;
        if(width<=0) return;
        float sx=Mathf.Min(squeeze,r.width/width);
        float x=r.x+(r.width-width*sx)*(.5f+.5f*align);
        var original=GUI.matrix;
        // При сжатии текста начало вложенной панели должно оставаться неподвижным.
        GUI.matrix=original*Matrix4x4.TRS(new Vector3(x+(1-sx)*groupLeft,0),Quaternion.identity,new Vector3(sx,1,1));
        type.Draw(new Rect(0,r.y,width+4,r.height),content,false,false,false,false);
        GUI.matrix=original;
    }

    float groupLeft;
    internal bool InPanel=>groupLeft>0;
    internal void BeginPanel(Rect r)
    {
        groupLeft=r.x;
        GUI.BeginGroup(r);
    }
    internal void EndPanel()
    {
        GUI.EndGroup();
        groupLeft=0;
    }

    internal void Code(Rect r,string value,Color color,int size=16,int align=-1) =>
        Text(r,value,color,size,Face.Mono,align);

    internal void Paragraph(Rect r,string value,Color color,int size=18)
    {
        if(Event.current.type!=EventType.Repaint)return;
        type.font=fonts[(int)Face.Body];
        type.fontSize=size;
        type.fontStyle=FontStyle.Normal;
        type.normal.textColor=color;
        type.wordWrap=true;
        type.alignment=TextAnchor.UpperLeft;
        content.text=value;
        while(type.fontSize>12 && type.CalcHeight(content,r.width)>r.height)type.fontSize--;
        type.Draw(r,content,false,false,false,false);
        type.wordWrap=false;
        type.alignment=TextAnchor.MiddleLeft;
    }

    internal static void Image(Rect r,Texture image,Color color,ScaleMode mode=ScaleMode.StretchToFill)
    {
        if(Event.current.type!=EventType.Repaint || r.width<=0 || r.height<=0 || !image)return;
        var saved=GUI.color;
        GUI.color=color;
        GUI.DrawTexture(r,image,mode);
        GUI.color=saved;
    }
    internal static void Box(float x,float y,float width,float height,Color color) =>
        Image(new Rect(x,y,width,height),Texture2D.whiteTexture,color);

    static void Repeat(Rect r,Texture texture,Color color,float step)
    {
        if(Event.current.type!=EventType.Repaint || r.width<=0 || r.height<=0)return;
        var saved=GUI.color;
        GUI.color=color;
        GUI.DrawTextureWithTexCoords(r,texture,new Rect(0,0,r.width/step,r.height/step));
        GUI.color=saved;
    }

    internal void Stripes(Rect r,Color color,float step=22) => Repeat(r,band,color,step);
    internal void Grid(Rect r,Color color,float step=48) => Repeat(r,grid,color,step);
    internal void Dot(float x,float y,float radius,Color color) =>
        Image(new Rect(x-radius,y-radius,2*radius,2*radius),disc,color);

    internal void Trace(float x,float y,float endX,float endY,Color color,float weight=1.5f)
    {
        if(Event.current.type!=EventType.Repaint)return;
        var d=new Vector2(endX-x,endY-y);
        var original=GUI.matrix;
        GUI.matrix=original*Matrix4x4.TRS(new Vector3(x,y),
            Quaternion.Euler(0,0,Mathf.Atan2(d.y,d.x)*Mathf.Rad2Deg),Vector3.one);
        Image(new Rect(-.5f,-weight,d.magnitude+1,2*weight),stroke,color);
        GUI.matrix=original;
    }

    internal static void Cross(float x,float y,Color color,float size=6)
    {
        Box(x-size,y,2*size+1,1,color);
        Box(x,y-size,1,2*size+1,color);
    }

    internal static void Brackets(Rect r,Color c,float length=16,float thickness=2)
    {
        for(int i=0;i<4;i++)
        {
            float x=i%2==0?r.x:r.xMax-thickness;
            float y=i<2?r.y:r.yMax-thickness;
            Box(i%2==0?r.x:r.xMax-length,y,length,thickness,c);
            Box(x,i<2?r.y:r.yMax-length,thickness,length,c);
        }
    }

    internal static bool Over(Rect r) => r.Contains(Event.current.mousePosition);
    internal static bool Hit(Rect r) => GUI.Button(r,GUIContent.none,GUIStyle.none);

    internal void Keycap(Rect r,string key,Color color)
    {
        Box(r.x,r.y,r.width,r.height,color);
        Box(r.x+1,r.y+1,r.width-2,r.height-2,Ink);
        Code(r,key,color,15,0);
    }

    internal enum ActionStyle { Primary, Secondary, Locked, Danger }

    internal bool Action(Rect r,string label,string key,ActionStyle state=ActionStyle.Primary)
    {
        bool enabled=state!=ActionStyle.Locked;
        bool over=enabled && Over(r);
        bool clicked=enabled && Hit(r);
        Color accent=state==ActionStyle.Danger?Alarm:Signal;
        bool outline=state==ActionStyle.Secondary;
        Color fg=!enabled?Muted:outline && !over?Bone:Ink;
        Color bg=!enabled?Surface:over?Bone:outline?Surface:accent;
        Box(r.x,r.y,r.width,r.height,bg);
        if(outline || !enabled)Brackets(r,enabled?Bone:Line,10);
        if(!enabled)Stripes(new Rect(r.xMax-46,r.y+6,40,r.height-12),Line,12);
        float shortcut=string.IsNullOrEmpty(key)?0:16+9*key.Length;
        if(shortcut>0 && enabled)
        {
            Box(r.x+14,r.center.y-13,shortcut,26,fg);
            Code(new Rect(r.x+14,r.center.y-13,shortcut,26),key,bg,15,0);
        }
        Text(new Rect(r.x+20+shortcut,r.y,r.width-60-shortcut,r.height),label,fg,19,Face.Bold,0,.92f);
        if(enabled)
        {
            float x=r.xMax-(over?19:24),y=r.center.y;
            Trace(x-6,y-7,x+1,y,fg,2.4f);
            Trace(x+1,y,x-6,y+7,fg,2.4f);
        }
        return clicked;
    }

    internal bool Switch(Rect r,string title,bool value)
    {
        if(Hit(r))value=!value;
        var color=Over(r)?Bone:value?Life:Muted;
        Text(new Rect(r.x,r.y,r.width-95,r.height),title,Bone,17,Face.Bold);
        Code(new Rect(r.xMax-95,r.y,40,r.height),value?"ВКЛ":"ВЫКЛ",color,15,1);
        Box(r.xMax-42,r.center.y-9,42,18,color);
        Box(r.xMax-40,r.center.y-7,38,14,Ink);
        Box(r.xMax-(value?19:38),r.center.y-5,15,10,color);
        return value;
    }

    internal static void Meter(Rect r,float value,Color color,int count=28,float projected=1)
    {
        float step=(r.width+3)/count;
        float fill=Mathf.Clamp01(value)*count;
        for(int i=0;i<count;i++)
        {
            float w=step-3,x=r.x+i*step;
            float amount=Mathf.Clamp01(fill-i);
            float kept=Mathf.Min(amount,Mathf.Clamp01(projected*count-i));
            Box(x,r.y,w,r.height,Line);
            if(kept>0)Box(x,r.y,w*kept,r.height,color);
            if(amount>kept)Box(x+w*kept,r.y,w*(amount-kept),r.height,Signal);
        }
    }

    internal int Slider(Rect r,int value,Color color)
    {
        var rail=new Rect(r.x+5,r.y,r.width-10,r.height);
        float pos=GUI.HorizontalSlider(r,value,0,100,GUIStyle.none,sliderThumb);
        int result=Mathf.Clamp(Mathf.RoundToInt(pos),0,100);
        float extent=rail.width*result*.01f;
        Box(rail.x,rail.center.y-2,rail.width,4,Line);
        Box(rail.x,rail.center.y-2,extent,4,color);
        Box(rail.x+extent-5,rail.center.y-10,10,20,Over(r)?Bone:color);
        return result;
    }
    readonly GUIStyle sliderThumb=new(GUIStyle.none){fixedWidth=10,fixedHeight=24};
}
