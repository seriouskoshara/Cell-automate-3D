using UnityEngine;
using static XenoKit;

internal sealed partial class FieldWorkshop
{
    // У каждой вкладки собственные история, выбор, камера и черновики.
    void DrawPrograms(Rect area)
    {
        graph.Draw(area);
        if(graph.requestSwitch)
        {
            graph.requestSwitch=false;
            sandboxPanel??=runPanel.OpenSandbox();
            graph=graph==runPanel?sandboxPanel:runPanel;
            GUI.FocusControl(null);
        }
        else if(graph.requestImport)
        {
            graph.requestImport=false;
            if(runPanel.Import(sandboxPanel))graph=runPanel;
        }
    }
}

internal sealed partial class GraphPanel
{
    internal bool Sandbox=>weapon.Sandbox;
    internal bool requestSwitch,requestImport,reviewImport;
    GraphPanel destination;
    readonly NodeWeapon.Barrel[] initialBarrels;
    float reviewScroll;

    internal GraphPanel OpenSandbox()
    {
        var copy=weapon.OpenSandbox(Graph);
        return new GraphPanel(copy,library,weapon.ExperimentBarrel??barrel){destination=this};
    }

    // В песочнице исходные программы неизменны. Для отмены изменения
    // состава достаточно вернуть ссылки на стволы и черновики из истории.
    void RestoreBarrels(NodeWeapon.Barrel[] barrels)
    {
        weapon.barrels.Clear();
        weapon.barrels.AddRange(barrels);
    }

    void RemoveBarrel()
    {
        Before(true);
        weapon.barrels.RemoveAt(barrel);
        edits.Remove(barrel);
        for(int i=barrel+1;i<=weapon.barrels.Count;i++)
            if(edits.Remove(i,out var edit))edits[i-1]=edit;
        Select(Mathf.Min(barrel,weapon.barrels.Count-1));
        Notify("Ствол убран из песочницы. Вернуть его можно кнопкой «Отменить шаг».");
    }

    internal void RememberExperiment(NodeWeapon run)
    {
        var graphs=new GunGraph[weapon.barrels.Count];
        for(int i=0;i<graphs.Length;i++)graphs[i]=Graph(i).Copy();
        run.RememberExperiment(graphs,barrel);
    }

    internal bool Import(GraphPanel source)
    {
        var snapshot=source.Snapshot();
        if(snapshot==null){source.Notify(source.error,true);return false;}
        var reason=weapon.ImportSandbox(snapshot);
        if(reason!=null){source.Notify(reason,true);return false;}
        history.Clear();edits.Clear();
        market=false;stockQuery="";stockScroll=0;
        Select(source.barrel);
        map?.Sync();
        Notify($"Сборка в забеге   ·   Стволов перенесено   {snapshot.barrels.Count}   ·   Очки сохранены");
        return true;
    }

    void Modes()
    {
        bool enabled=!Carrying && !panning && adjusting==0;
        bool run=Button(new Rect(1248,10,95,36),"Забег",enabled,!Sandbox);
        bool lab=Button(new Rect(1347,10,160,36),"Песочница",enabled,Sandbox);
        if(Sandbox?run:lab)
        {
            socket=null;
            until=0;
            requestSwitch=true;
        }
    }

    void SandboxHeader(int weight)
    {
        ui.Code(new Rect(704,64,329,36),$"ВЕС  {weight}   ·   БЕЗ ЛИМИТА",Sensor,17,0);
        if(Button(new Rect(1052,65,191,34),"+ Новый ствол",!Carrying))
        {
            Before(true);
            weapon.Grow();
            Select(weapon.barrels.Count-1);
        }
        if(Button(new Rect(1252,65,240,34),"Импорт в забег",error==null && !Carrying,main:true))
        {
            GUI.FocusControl(null);
            socket=null;
            reviewScroll=0;
            reviewImport=true;
        }
        if(Button(new Rect(1506,65,199,34),"Мои сборки",!Carrying))OpenShelf();
    }

    void ImportDialog()
    {
        int count=weapon.barrels.Count;
        float listHeight=Mathf.Min(count,6)*46;
        float h=286+listHeight,x=Width/2-350,y=(height-h)/2;
        Box(x,y,700,h,Surface);
        Box(x,y,700,3,Sensor);
        ui.Text(new Rect(x+30,y+17,640,48),"Импорт в забег",Bone,32,Face.Title);
        ui.Code(new Rect(x+433,y+17,237,48),"СТВОЛОВ   "+count,Sensor,17,1);
        ui.Paragraph(new Rect(x+30,y+74,640,59),
            "Стволы с теми же номерами получат новые программы. Остальные сохранят свои. Недостающие карты и стволы добавятся бесплатно, лимит веса вырастет до нужного.",Bone,18);
        var list=new Rect(x+30,y+137,651,listHeight);
        Scroll(list,count*46,ref reviewScroll);
        ui.BeginPanel(list);
        for(int i=0;i<count;i++)
        {
            float top=i*46-reviewScroll;
            if(top+46<=0 || top>=listHeight)continue;
            var g=Graph(i);
            bool exists=i<destination.weapon.barrels.Count;
            Box(0,top,637,42,Ink);
            ui.Text(new Rect(13,top,112,42),"Ствол "+(i+1),Bone,18,Face.Bold);
            ui.Code(new Rect(148,top,149,42),"КАРТ   "+g.nodes.Count,Muted,16);
            ui.Code(new Rect(310,top,125,42),"ВЕС   "+g.Weight,Muted,16);
            ui.Text(new Rect(451,top,170,42),exists?"Замена":"Новый ствол",exists?Signal:Life,18,Face.Bold,1);
        }
        ui.EndPanel();
        float bottom=y+h;
        ui.Text(new Rect(x+30,bottom-138,640,48),destination.dirty?
            "Несохранённые правки в забеге будут сброшены.":$"Очки развития в забеге сохранятся   ·   {destination.weapon.Points}",
            destination.dirty?Signal:Life,17,Face.Bold);
        if(Button(new Rect(x+30,bottom-76,210,48),"Отмена"))reviewImport=false;
        if(Button(new Rect(x+260,bottom-76,410,48),"Импортировать бесплатно",main:true))
        {
            reviewImport=false;
            requestImport=true;
        }
    }
}
