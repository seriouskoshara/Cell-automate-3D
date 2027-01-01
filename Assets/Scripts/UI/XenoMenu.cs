using UnityEngine;
using static GunPaint;

// Та же геометрия, что у проекции на стволе. Девять сегментов сохраняют
// размер вырезов при растяжении, в том числе внутри прокрутки IMGUI.
internal static class XenoMenu
{
    internal static XenoText.Vocabulary Words=XenoText.Basque;
    static GUIStyle face,outline,frame,rim,glyph;
    static GUISkin skin;
    static Texture2D grid;
    static readonly System.Collections.Generic.List<Object> owned=new();

    internal static Color Alpha(Color c,float a) { c.a=a; return c; }

    internal static Texture2D Plate(int cut,Color fill,Color edge)
    {
        int n=cut*2+4;
        var tex=new Texture2D(n,n,TextureFormat.RGBA32,false) {
            name="Xeno",wrapMode=TextureWrapMode.Clamp,hideFlags=HideFlags.HideAndDontSave
        };
        for(int y=0;y<n;y++)
        for(int x=0;x<n;x++)
        {
            int dx=n-1-x,dy=n-1-y;
            float diagonal=Mathf.Min(x+dy-cut,dx+y-cut/2)*.7071f;
            float d=Mathf.Min(Mathf.Min(Mathf.Min(x,dx),Mathf.Min(y,dy)),diagonal);
            Color c=Color.Lerp(edge,fill,Mathf.Clamp01(d));
            c.a*=Mathf.Clamp01(diagonal+1);
            tex.SetPixel(x,y,c);
        }
        tex.Apply(false,true);
        return tex;
    }

    static GUIStyle Surface(int cut,Color fill,Color edge)
    {
        int b=cut+1;
        var texture=Plate(cut,fill,edge);
        owned.Add(texture);
        return new GUIStyle(GUIStyle.none) {
            border=new RectOffset(b,b,b,b),normal={background=texture,textColor=Text}
        };
    }

    static void Prepare()
    {
        if(face!=null && face.normal.background)return;
        face=Surface(6,Color.white,Color.white);
        outline=Surface(6,new Color(1,1,1,0),Color.white);
        frame=Surface(16,Color.white,Color.white);
        rim=Surface(16,new Color(1,1,1,0),Color.white);
        glyph=new GUIStyle(GUIStyle.none) {font=Resources.Load<Font>("Fonts/XenoGothic"),
            alignment=TextAnchor.MiddleLeft,clipping=TextClipping.Clip};
#if UNITY_EDITOR
        UnityEditor.AssemblyReloadEvents.beforeAssemblyReload-=Release;
        UnityEditor.AssemblyReloadEvents.beforeAssemblyReload+=Release;
#endif
    }

    internal static void Release()
    {
        foreach(var asset in owned)
            if(asset)
            {
                if(Application.isPlaying)Object.Destroy(asset);
                else Object.DestroyImmediate(asset);
            }
        owned.Clear();
        face=outline=frame=rim=glyph=null;
        skin=null;
        grid=null;
    }

    // Копию скина включаем только при отрисовке меню. У ScrollView
    // стили дорожки и бегунка запрашиваются через GUI.skin по имени.
    internal readonly struct Scope : System.IDisposable
    {
        readonly GUISkin original;
        internal Scope(GUISkin original)
        {
            this.original=original;
            if(!skin)
            {
                skin=Object.Instantiate(original);
                skin.hideFlags=HideFlags.HideAndDontSave;
                owned.Add(skin);
                skin.label=new GUIStyle(original.label) {
                    fontSize=15,wordWrap=true,normal={textColor=Text},alignment=TextAnchor.MiddleLeft
                };
                var field=Surface(5,Ink,Edge);
                field.fontSize=15;
                field.alignment=TextAnchor.MiddleLeft;
                field.padding=new RectOffset(9,9,3,3);
                field.clipping=TextClipping.Clip;
                field.stretchWidth=true;
                field.fixedHeight=30;
                field.hover.background=Surface(5,Panel,Ice).normal.background;
                field.focused.background=Surface(5,Panel,Mint).normal.background;
                field.active.background=field.focused.background;
                field.focused.textColor=field.active.textColor=field.hover.textColor=Text;
                skin.textField=field;
                skin.settings.cursorColor=Mint;
                skin.settings.selectionColor=Alpha(Ice,.38f);
                var track=Surface(1,Panel,Panel);
                track.fixedWidth=9;
                track.margin=new RectOffset(6,1,0,0);
                skin.verticalScrollbar=track;
                var thumb=Surface(3,Edge,Ice);
                thumb.fixedWidth=9;
                thumb.hover.background=thumb.active.background=Surface(3,Ice,Mint).normal.background;
                skin.verticalScrollbarThumb=thumb;
                skin.verticalScrollbarUpButton=new GUIStyle();
                skin.verticalScrollbarDownButton=new GUIStyle();
            }
            GUI.skin=skin;
        }
        public void Dispose()=>GUI.skin=original;
    }

    static void Paint(Rect r,GUIStyle shape,Color color)
    {
        var old=GUI.color;
        GUI.color=color;
        shape.Draw(r,GUIContent.none,false,false,false,false);
        GUI.color=old;
    }

    internal static void Card(Rect r,Color fill,Color border)
    {
        if(Event.current.type!=EventType.Repaint || r.width<=0 || r.height<=0)return;
        Prepare();
        Paint(r,face,fill);
        if(border.a>0)Paint(r,outline,border);
    }

    internal static void Grid(Rect r,Color color)
    {
        if(Event.current.type!=EventType.Repaint)return;
        if(!grid)
        {
            const int n=32;
            grid=new Texture2D(n,n,TextureFormat.RGBA32,false) {
                wrapMode=TextureWrapMode.Repeat,filterMode=FilterMode.Bilinear,hideFlags=HideFlags.HideAndDontSave
            };
            for(int y=0;y<n;y++)
            for(int x=0;x<n;x++)
                grid.SetPixel(x,y,Alpha(Color.white,x==0 && y==0?1:x==0 || y==0?.32f:0));
            grid.Apply(false,true);
            owned.Add(grid);
        }
        var old=GUI.color;
        GUI.color=color;
        GUI.DrawTextureWithTexCoords(r,grid,new Rect(0,0,r.width/32,r.height/32));
        GUI.color=old;
    }

    internal static void Backdrop(Rect r)
    {
        Box(r.x,r.y,r.width,r.height,Alpha(Ink,.78f));
        Grid(r,Alpha(Ice,.11f));
    }

    internal static void Frame(Rect r,Color accent,float header=0)
    {
        if(Event.current.type!=EventType.Repaint)return;
        Prepare();
        Paint(r,frame,Ink);
        if(header>0)
        {
            Paint(new Rect(r.x,r.y,r.width,header),frame,Panel);
            Box(r.xMax-9,r.y+header-9,9,9,Panel);
            Box(r.x+1,r.y+header-1,r.width-2,1,Alpha(accent,.32f));
        }
        Paint(r,rim,Alpha(accent,.65f));
        Box(r.x+16,r.y,r.width-16,2,accent);
        Box(r.x+16,r.y+2,r.width-16,4,Alpha(accent,.09f));
        Box(r.x,r.y+16,3,21,accent);
        Box(r.xMax-3,r.yMax-29,3,21,accent);
        for(int i=0;i<3;i++)
        {
            float x=r.xMax-55+12*i;
            Box(x,r.y-1,8,3,accent);
            Box(x-2,r.y+2,8,3,accent);
        }
    }

    internal static void Script(Rect r,string value,Color color,int size=16)
    {
        if(Event.current.type!=EventType.Repaint)return;
        Prepare();
        if(!glyph.font)return;
        glyph.fontSize=size;
        glyph.normal.textColor=color;
        GUI.Label(r,value,glyph);
    }

    internal static void Title(float x,float y,float width,string title,string script,Color accent,int size=21)
    {
        Script(new Rect(x,y,width,21),script,accent);
        Label(x,y+18,width,28,title,Text,size,true);
    }

    internal static void Section(Rect r,string title,Color accent)
    {
        Box(r.x,r.center.y-7,3,14,accent);
        Label(r.x+11,r.y,r.width-14,r.height,title,accent,16,true);
        Box(r.x,r.yMax-1,r.width,1,Alpha(accent,.25f));
    }

    internal static void Banner(Rect r,string message,Color accent,int size=14)
    {
        Card(r,Ink,Alpha(accent,.65f));
        Box(r.x,r.y+7,3,r.height-8,accent);
        Label(r.x+6,r.y,r.width-12,r.height,message,accent,size,true,TextAnchor.MiddleCenter);
    }

    internal static void Meter(Rect r,float fraction,Color color)
    {
        if(Event.current.type!=EventType.Repaint)return;
        int n=Mathf.Clamp(Mathf.FloorToInt(r.width/10),6,32);
        float step=(r.width+2)/n;
        for(int i=0;i<n;i++)
            Box(r.x+i*step,r.y,step-2,r.height,Color.Lerp(Edge,color,n*fraction-i));
    }
}
