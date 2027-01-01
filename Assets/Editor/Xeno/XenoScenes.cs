using System.IO;
using UnityEngine;
using static XenoKit;

public sealed partial class XenoBench
{
    // На стенде воспроизводится тот же кадр при каждом изменении цвета и HP.
    // Снимки из паспорта остаются вне Assets и сборки игрока.
    Texture2D World()
    {
        int index=night?1:0;
        if(worlds[index])return worlds[index];
        string path=Path.Combine(Application.dataPath,"..","Паспорт","Облик-мира","Unity-777",
            night?"Ночь.png":"День.png");
        var tex=new Texture2D(2,2){hideFlags=HideFlags.HideAndDontSave};
        worlds[index]=tex;
        if(File.Exists(path) && tex.LoadImage(File.ReadAllBytes(path),true))return tex;
        tex.SetPixels(new[]{Surface,Line,Line,Surface});
        tex.Apply();
        return tex;
    }

    void Combat()
    {
        float mid=(Top+Bottom)*.5f;
        var field=new Rect(0,Top,Width,Bottom-Top);
        if(Event.current.type==EventType.Repaint)Image(field,World(),Color.white,ScaleMode.ScaleAndCrop);
        var shadow=Tint(Ink,opacity*.01f);
        if(Critical)
        {
            Box(0,Top,Width,6,Alarm);
            Box(0,Bottom-6,Width,6,Alarm);
            ui.Stripes(new Rect(0,Top+6,10,field.height-12),Alarm,16);
            ui.Stripes(new Rect(Width-10,Top+6,10,field.height-12),Alarm,16);
        }

        if(showPulse)
        {
            int seconds=137-Mathf.FloorToInt(combatTime);
            Color tint=seconds<=8?Alarm:Signal;
            Box(30,Top+26,255,86,shadow);
            Box(30,Top+26,5,86,tint);
            ui.Text(new Rect(50,Top+31,108,66),$"{seconds/60:00}:{seconds%60:00}",Bone,46,Face.Number);
            ui.Text(new Rect(174,Top+44,100,24),Words.pulse,tint,17,Face.Gothic);
            ui.Code(new Rect(174,Top+68,100,24),"ИМПУЛЬС",tint,16);
            Meter(new Rect(50,Top+94,214,6),seconds/225f,tint,26);
        }

        if(hp>0 && reticle)
        {
            float radius=28+recoil*22;
            var aim=new Rect(Width/2-radius,mid-radius,2*radius,2*radius);
            Brackets(new Rect(aim.x-1,aim.y-1,aim.width+2,aim.height+2),Ink,13,5);
            Brackets(aim,rounds==0?Signal:Bone,11,3);
            ui.Dot(Width/2,mid,5,Ink);
            ui.Dot(Width/2,mid,3,rounds==0?Signal:Life);
        }
        if(hp==0)
        {
            Box(0,mid-92,Width,184,Tint(Ink,.94f));
            ui.Text(new Rect(0,mid-88,Width,68),Words.danger,Alarm,54,Face.Mincho,0);
            ui.Text(new Rect(0,mid-27,Width,76),"ВЫ ПОГИБЛИ",Bone,72,Face.Title,0,.8f);
            ui.Code(new Rect(0,mid+51,Width,32),"R   /   СБРОС",Bone,17,0);
        }

        float y=Bottom-146;
        Box(30,y,340,116,shadow);
        Box(30,y,5,116,Vitals);
        if(Critical)ui.Stripes(new Rect(35,y,335,7),Alarm,16);
        ui.Text(new Rect(50,y+9,122,72),hp.ToString("000"),Vitals,62,Face.Number);
        ui.Text(new Rect(181,y+16,164,29),Words.health,Vitals,22,Face.Gothic,1);
        ui.Code(new Rect(174,y+47,171,24),hp==0?"НЕТ СИГНАЛА":Critical?"УГРОЗА ЖИЗНИ":"ЗДОРОВЬЕ",Bone,16,1);
        Meter(new Rect(50,y+83,294,14),hp*.01f,Vitals,25);
        float x=Width-336;
        Box(x,y,306,116,shadow);
        ui.Text(new Rect(x+18,y+6,144,38),"ТОЗ-БМ",Bone,26,Face.Bold);
        ui.Text(new Rect(x+144,y+11,142,27),Words.charge,Signal,22,Face.Stencil,1);
        for(int i=0;i<2;i++)
        {
            float px=x+19+i*137;
            Box(px,y+48,131,12,i<rounds?Signal:Line);
            if(i>=rounds)ui.Stripes(new Rect(px,y+48,131,12),Ink,12);
        }
        if(hp==0)ui.Code(new Rect(x+18,y+66,272,40),"НЕДОСТУПНО",Muted);
        else if(Tool(x+18,y+66,272,"ENTER",rounds==0?"ПЕРЕЗАРЯДИТЬ":"ВЫСТРЕЛ"))Confirm();
        if(!clean || settings)HudSettings();
    }

    void HudSettings()
    {
        const float x=Width-376;
        float y=Top+26;
        Box(x,y,346,48,Ink);
        if(Tool(x+16,y+4,132,"N",night?"НОЧЬ":"ДЕНЬ"))night=!night;
        Box(x+136,y+10,1,28,Line);
        if(Tool(x+152,y+4,187,"TAB",settings?"ЗАКРЫТЬ":"НАСТРОИТЬ"))settings=!settings;
        if(!settings)return;
        Box(x,y+48,346,265,Ink);
        Box(x,y+48,346,2,Signal);
        ui.Text(new Rect(x+18,y+66,114,29),Words.settings,Signal,19,Face.Gothic);
        ui.Text(new Rect(x+132,y+66,196,29),"ПРОЕКЦИЯ",Bone,21,Face.Bold,1);
        Box(x+18,y+112,310,1,Line);
        reticle=ui.Switch(new Rect(x+18,y+120,310,43),"Прицел",reticle);
        showPulse=ui.Switch(new Rect(x+18,y+164,310,43),"Таймер импульса",showPulse);
        Box(x+18,y+215,310,1,Line);
        ui.Text(new Rect(x+18,y+226,233,32),"Плотность подложки",Bone,17,Face.Bold);
        ui.Code(new Rect(x+254,y+226,74,32),opacity+"%",Sensor,19,1);
        opacity=ui.Slider(new Rect(x+14,y+263,318,30),opacity,Sensor);
    }

    void Warning()
    {
        float mid=(Top+Bottom)*.5f;
        bool arrived=countdown<=0;
        Color accent=silenced?Life:Alarm;
        string glyphs=silenced?Words.health:Words.danger;
        Box(0,Top,Width,Bottom-Top,accent);
        ui.Stripes(new Rect(0,Top+10,Width,27),Ink,46);
        ui.Stripes(new Rect(0,Bottom-37,Width,27),Ink,46);
        float left=50;
        Image(new Rect(left,Top+60,66,66),mark,Ink);
        ui.Text(new Rect(left+83,Top+55,530,74),silenced?"КАНАЛ ЗАКРЫТ":"ТРЕВОГА",Ink,59,Face.Title,-1,.88f);
        ui.Code(new Rect(842,Top+68,542,50),"ЗОНА  0777     /     ЦИКЛ  04",Ink,23,1);

        var belt=new Rect(0,mid-172,Width,344);
        Box(0,belt.y,Width,belt.height,Ink);
        ui.Grid(belt,Tint(accent,.11f),43);
        ui.Text(new Rect(left-5,mid-151,738,171),glyphs.ToUpperInvariant(),accent,169,Face.Mincho);
        ui.Text(new Rect(left,mid+27,750,116),silenced?"ПРИНЯТО":"ИМПУЛЬС",Bone,116,Face.Title,-1,.84f);
        Box(820,mid-137,1,274,accent);
        ui.Code(new Rect(866,mid-142,518,45),silenced?"ОТБОЙ":arrived?"НАЧАЛО РОСТА":"ДО ИМПУЛЬСА",accent,22);
        int centis=Mathf.CeilToInt(countdown*100);
        string time=silenced?"—":$"{centis/100:00}.{centis%100:00}";
        ui.Text(new Rect(858,mid-119,453,220),time,accent,188,Face.Number);
        if(!silenced)ui.Code(new Rect(1310,mid+15,75,60),"СЕК",accent,29,1);
        Meter(new Rect(866,mid+112,518,18),silenced?1:countdown/8,accent,32);

        float y=Bottom-120;
        ui.Text(new Rect(left,y,730,56),silenced?"Сигнал подтверждён":arrived?"Рост начался":"Приближается волна мутаций",
            Ink,31,Face.Bold);
        var action=new Rect(1014,y,373,56);
        bool over=Over(action);
        Box(action.x,y,action.width,56,over?Bone:Ink);
        ui.Code(new Rect(1032,y,77,56),"ENTER",over?Ink:accent,18);
        ui.Text(new Rect(1120,y,247,56),silenced?"ПОВТОРИТЬ":"ПОДТВЕРДИТЬ",over?Ink:Bone,21,Face.Bold,1);
        if(Hit(action))Confirm();
    }
}
