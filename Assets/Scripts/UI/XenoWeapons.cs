using UnityEngine;
using static XenoKit;
using static XenoUpgrades;

// Поле и панель разделены. Зум меняет только расположение и состав дерева.
internal sealed partial class XenoWeapons
{
    const float Width=1728,Margin=16,Side=1360;
    float Field=>host==null?60:GraphPanel.Top;
    readonly GraphPanel host;
    static readonly Color dormant=new Color32(143,135,157,255);
    readonly XenoKit ui;
    readonly XenoUpgrades book;
    int current;
    float height;
    float Floor=>height-44;
    Branch Active=>book.all[current];
    Node Selected=>Active.selected;
    static Color Tone(Node n)=>n.owned?Life:n.Ready?Signal:dormant;

    internal XenoWeapons(XenoKit ui,MaterialLibrary library,GraphPanel host=null)
    {
        this.ui=ui;
        this.host=host;
        book=new XenoUpgrades(library,host?.weapon);
        sections=new Rect[book.all.Length];
        if(host==null)order=benchOrder;
        else
        {
            order=new int[book.all.Length];
            ArrangeFamilies();
        }
        current=order[0];
    }

    internal void Sync()=>book.Sync(host.weapon);
    internal Branch[] Categories=>book.all;

    internal void DrawLive(float h)
    {
        height=h;
        Layout();
        if(!host.Carrying)Input();
        Diagram();
        Box(0,0,Width,Field,Ink);
        Box(0,Floor,Width,height-Floor,Ink);
        Box(0,Field,Margin,View.height,Ink);
        Box(Side-Margin,Field,Margin,View.height,Ink);
        Panel();
    }

    Node lastCard,lastMaterial;
    internal bool OnMaterials=>host!=null && Selected.materialType!=null;
    internal void ShowMaterials(float h)
    {
        matches.Clear();
        host.ClearSearch();
        height=h;
        Layout();
        var item=lastMaterial??book.all[Matter].nodes.Find(n=>n.materialType!=null && n.tier==0)
            ??book.all[Matter].nodes.Find(n=>n.materialType!=null);
        if(item==null)return;
        Select(Matter,item);
        Fit();
    }
    internal int Percent=>Mathf.RoundToInt(zoom*100);
    internal void ZoomBy(float by)
    {
        if(by==0)Fit();
        else ScaleAt(zoom*by,View.center);
    }

    internal bool Draw(float w,float h,float density=1)
    {
        float s=Mathf.Min(w/Width,h/920);
        if(s<=0)return false;
        ui.pixels=s*density;
        height=Mathf.Clamp(h/s,920,1152);
        var original=GUI.matrix;
        var tint=GUI.color;
        GUI.color=Color.white;
        Box(0,0,w,h,Ink);
        GUI.matrix=original*Matrix4x4.TRS(new Vector3((w-s*Width)*.5f,(h-s*height)*.5f),
            Quaternion.identity,new Vector3(s,s,1));
        try
        {
            Layout();
            Input();
            Diagram();
            // Закрываем края карты после перемещения, в том числе в широком окне.
            Box(-w/s,-h/s,3*w/s,h/s+Field,Ink);
            Box(-w/s,Floor,3*w/s,h/s+height-Floor,Ink);
            Box(-w/s,Field,w/s+Margin,View.height,Ink);
            Box(Side-Margin,Field,w/s+Margin,View.height,Ink);
            Header();
            Panel();
            return Footer();
        }
        finally { GUI.matrix=original;GUI.color=tint; }
    }

    void Header()
    {
        ui.Text(new Rect(23,0,95,Field),"XENO",Signal,33,Face.Number);
        Box(112,14,1,30,Line);
        ui.Text(new Rect(134,1,352,Field),"ПРОКАЧКА ОРУЖИЯ",Bone,29,Face.Title,-1,.87f);
        ui.Code(new Rect(472,1,124,Field),"ТОЗ-БМ",Muted,19);
        ui.Text(new Rect(675,1,126,Field),"Открыто",Life,17,Face.Body,0);
        ui.Text(new Rect(805,1,126,Field),"Доступно",Signal,17,Face.Body,0);
        ui.Text(new Rect(936,1,126,Field),"Закрыто",dormant,17,Face.Body,0);
        int owned=0,total=0;
        foreach(var b in book.all){owned+=b.Opened();total+=b.nodes.Count;}
        ui.Code(new Rect(1093,0,Margin+220,Field),$"ИЗУЧЕНО   {owned} / {total}",Bone,17,1);
        Box(Side,0,1,Field,Line);
        ui.Code(new Rect(Side+24,0,210,Field),"ОЧКИ РАЗВИТИЯ",Signal,18);
        ui.Text(new Rect(1616,0,86,Field),book.points.ToString(),Signal,36,Face.Number,1);
        Box(Margin,Field-1,Width-Margin,1,Line);
    }

    bool Footer()
    {
        Box(Margin,Floor,Width-Margin,1,Line);
        if(Button(24,113,"Вся карта",zoom>1))Fit();
        if(Button(147,42,"−",zoom>1))ScaleAt(zoom/1.26f,View.center);
        ui.Code(new Rect(198,Floor,72,44),Mathf.RoundToInt(zoom*100)+"%",Bone,17,0);
        if(Button(279,42,"+",zoom<4.5f))ScaleAt(zoom*1.26f,View.center);
        ui.Code(new Rect(355,Floor,660,44),"Колесо   Масштаб     /     ЛКМ   Тянуть     /     2× ЛКМ   Раскрыть",Muted,15);
        if(Button(1050,156,"Z   Отменить",book.CanUndo))book.Undo();
        if(Button(1224,106,"R   Сброс")){book.Reset();Select(current,Selected,true);}
        if(Button(Side+14,134,"P   +5 очков",book.points<99))TopUp();
        return Button(Side+168,180,"F2   Образцы стиля");

        bool Button(float x,float w,string label,bool enabled=true)
        {
            var r=new Rect(x,Floor+5,w,34);
            var c=!enabled?dormant:Over(r)?Signal:Bone;
            ui.Code(r,label,c,label.Length==1?23:16,0);
            return enabled && Hit(r);
        }
    }

    void TopUp()=>book.points=Mathf.Min(99,book.points+5);
}
