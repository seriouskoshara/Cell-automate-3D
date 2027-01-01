using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using static XenoKit;

internal sealed partial class GraphPanel
{
    internal bool shelfOpen;
    internal string shelfFolder=Path.Combine(Application.persistentDataPath,"WeaponBuilds");
    internal string buildName="";
    readonly List<WeaponBlueprint> builds=new();
    WeaponBlueprint pending,renaming;
    bool deleting,readError;
    float shelfScroll;
    string shelfMessage,renameFrom;

    void RefreshShelf()
    {
        builds.Clear();
        readError=true;
        builds.AddRange(WeaponBlueprint.Read(shelfFolder,out int skipped));
        readError=false;
        shelfMessage=skipped>0?"Не удалось прочитать файлов   "+skipped:null;
    }

    void OpenShelf()
    {
        GUI.FocusControl(null);
        socket=null;shelfScroll=0;shelfOpen=true;
        TryShelf(RefreshShelf);
    }
    void CloseShelf()
    {
        GUIUtility.keyboardControl=0;
        if(renaming!=null)buildName=renameFrom;
        pending=renaming=null;
        deleting=shelfOpen=false;
    }
    void TryShelf(Action action)
    {
        try{action();}
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        {
            pending=null;
            shelfMessage=e is InvalidDataException?e.Message:"Ошибка доступа к сборке. Проверьте папку WeaponBuilds.";
        }
    }
    void LoadBuild(WeaponBlueprint b)
    {
        var barrels=b.Restore(weapon);
        Before(true,buildName);
        edits.Clear();
        RestoreBarrels(barrels);
        Select(b.selected);
        market=false;
        buildName=b.title;
        CloseShelf();
        Notify("Загружено   ·   "+buildName+"    ·    Предыдущую схему вернёт «Отменить шаг»");
    }
    void SaveBuild(WeaponBlueprint replace)
    {
        var b=WeaponBlueprint.Capture(buildName,barrel,weapon,Graph);
        b.Write(shelfFolder,replace?.path);
        buildName=b.title;
        CloseShelf();
        Notify("Сборка сохранена   ·   "+buildName);
    }
    void SubmitName()
    {
        string title=buildName.Trim();
        var match=builds.Find(b=>string.Equals(b.title,title,StringComparison.OrdinalIgnoreCase));
        if(renaming!=null)
        {
            if(match!=null && match!=renaming){shelfMessage="Это название уже занято";return;}
            string old=renaming.title;
            renaming.title=title;
            try{renaming.Write(shelfFolder,renaming.path);}
            catch{renaming.title=old;throw;}
            renaming=null;buildName=renameFrom==old?title:renameFrom;
            RefreshShelf();
        }
        else if(match!=null){pending=match;deleting=false;GUI.FocusControl(null);}
        else SaveBuild(null);
    }

    void DrawShelf()
    {
        float x=Width/2-475,y=(height-620)/2;
        Box(x,y,950,620,Surface);
        Box(x,y,950,3,Sensor);
        ui.Text(new Rect(x+30,y+14,600,48),"Мои сборки",Bone,32,Face.Title);
        if(Button(new Rect(x+780,y+17,140,38),"Закрыть")){CloseShelf();return;}
        if(pending!=null)
        {
            ui.Text(new Rect(x+30,y+205,890,52),pending.title,Bone,27,Face.Bold,0);
            ui.Text(new Rect(x+30,y+264,890,46),deleting?"Удалить сохранённую сборку из библиотеки?":
                "Заменить сохранённую сборку текущей схемой песочницы?",Signal,20,Face.Bold,0);
            if(Button(new Rect(x+190,y+342,265,50),"Отмена"))pending=null;
            else if(Button(new Rect(x+480,y+342,280,50),deleting?"Удалить":"Перезаписать",main:true))
                TryShelf(()=>{
                    if(!deleting){SaveBuild(pending);return;}
                    File.Delete(pending.path);
                    if(buildName==pending.title)buildName="";
                    pending=null;deleting=false;
                    RefreshShelf();
                });
            return;
        }
        bool rename=renaming!=null;
        ui.Text(new Rect(x+30,y+63,890,30),rename?"Новое название для «"+renaming.title+"»":
            "Сохраните все стволы песочницы. Сборка будет доступна в любом забеге на этом устройстве.",Muted,18);
        Search(new Rect(x+30,y+105,585,46),ref buildName,"Название сборки");
        if(Button(new Rect(x+627,y+105,rename?165:293,46),rename?"Переименовать":"Сохранить сборку",
            !readError && !string.IsNullOrWhiteSpace(buildName),main:true))
        {TryShelf(SubmitName);return;}
        if(rename && Button(new Rect(x+799,y+105,121,46),"Отмена"))
        {renaming=null;buildName=renameFrom;shelfMessage=null;return;}
        ui.Code(new Rect(x+30,y+168,890,33),"СОХРАНЕНО   "+builds.Count,Sensor,17);
        var r=new Rect(x+30,y+209,898,336);
        Scroll(r,builds.Count*67,ref shelfScroll);
        WeaponBlueprint load=null;
        ui.BeginPanel(r);
        if(builds.Count==0 && !readError)
            ui.Text(new Rect(0,100,890,60),"Здесь появятся ваши сборки",Muted,22,Face.Bold,0);
        for(int i=0;i<builds.Count;i++)
        {
            float top=i*67-shelfScroll;
            if(top+62<0 || top>r.height)continue;
            var b=builds[i];
            Box(0,top,885,62,Ink);
            ui.Text(new Rect(15,top+2,403,33),b.title,Bone,19,Face.Bold);
            ui.Code(new Rect(15,top+33,403,24),"СТВОЛОВ   "+b.plans.Length,Muted,15);
            if(Button(new Rect(431,top+12,141,38),"Загрузить",!rename))load=b;
            if(Button(new Rect(580,top+12,168,38),"Переименовать",!rename))
            {renaming=b;renameFrom=buildName;buildName=b.title;GUI.FocusControl(null);}
            if(Button(new Rect(756,top+12,118,38),"Удалить",!rename))
            {pending=b;deleting=true;GUI.FocusControl(null);}
        }
        ui.EndPanel();
        ui.Text(new Rect(x+30,y+555,890,45),shelfMessage??
            "Загрузите сборку в песочницу, измените её или нажмите «Импорт в забег».",shelfMessage==null?Muted:Alarm,17);
        if(load!=null)TryShelf(()=>LoadBuild(load));
    }
}
