using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

internal sealed partial class VillagePopulation
{
    internal sealed partial class Creature
    {
        internal string name;
    }

    internal sealed partial class Inspector
    {
        internal Creature mapTarget;
        readonly List<Creature> rows=new();
        string query="",summary="";
        int order,page;
        float refreshAt;
        const int PageSize=24;

        internal static bool Matches(Creature c,string[] words)
        {
            if(words.Length==0) return true;
            var text=$"{Title(c)} {c.kind} {species[(int)c.kind]} {State(c)} {Place(c)} "+
                $"дом={c.lot} группа={c.company} поколение={c.generation} место={Place(c)} "+
                (c.rifle!=null?"ружьё":c.tool!=null?c.Gear.title:"безоружный");
            foreach(var m in c.traits) text+=" "+new Relic{kind=m}.Title;
            foreach(string word in words)
            {
                if(word.StartsWith("#")) { if(word!="#"+c.id) return false; }
                else if(word.Contains("="))
                {
                    if(!text.Split(' ').Any(t=>t.Equals(word,StringComparison.OrdinalIgnoreCase))) return false;
                }
                else if(text.IndexOf(word,StringComparison.OrdinalIgnoreCase)<0) return false;
            }
            return true;
        }

        internal void Refresh(string filter,int sort)
        {
            var words=filter.Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries);
            rows.Clear();
            int living=0,originals=0,inside=0;
            foreach(var c in pop.all.Concat(pop.archive))
            {
                if(c.Person && c.parent==0) { originals++; if(!c.excluded) inside++; }
                if(c.Alive) living++;
                if(Matches(c,words)) rows.Add(c);
            }
            float Score(Creature c) => sort switch
            {
                1=>c.life.UsesTissue?(c.Alive?-1:0):-c.life.HP,2=>-c.speed*c.storedPace,
                3=>-c.force,4=>-c.generation,5=>c.lot,_=>c.id
            };
            rows.Sort((a,b)=>{int r=Score(a).CompareTo(Score(b));return r!=0?r:a.id.CompareTo(b.id);});
            summary=$"Историй {pop.residents.Count} • присутствуют {originals+1} • в зоне {inside+1} • заражённых в начале {pop.all.Count(c=>c.parent==0)+pop.archive.Count(c=>c.retired && c.parent==0)}\n"+
                $"Живых тел {living} • загружено {pop.active.Count} • найдено {rows.Count}";
            refreshAt=Time.unscaledTime+.5f;
        }

        static readonly string[] orders={"Номер","Жизнь","Ход","Сила","Покол.","Дом"};

        void PopulationPage()
        {
            if(Button($"Сеть жителей   ·   {pop.residents.Count}"))OpenTree();
            Heading("Поиск по населению");
            Row("Имя, вид, номер (#176), статус, оружие или мутация. Фильтры  ·  дом=3  группа=1  поколение=0  место=Гость");
            string next=Search(query);
            int sort=Grid(order,orders,6);
            if(next!=query || sort!=order) { page=0; refreshAt=0; }
            query=next; order=sort;
            if(refreshAt==0 || Time.unscaledTime>=refreshAt && Event.current.type==EventType.Layout) Refresh(query,order);
            Row(summary);
            int last=Math.Max(0,(rows.Count-1)/PageSize);
            page=Math.Min(page,last);
            if(rows.Count==0) { Row("Совпадений нет.");return; }
            var nav=Take(32);
            if(Key(Cell(nav,0,3),"‹  Назад") && page>0) page--;
            GunPaint.Label(nav.x,nav.y,nav.width,nav.height,$"{page+1} / {last+1}",GunPaint.Text,15,false,Center);
            if(Key(Cell(nav,2,3),"Далее  ›") && page<last) page++;
            for(int i=page*PageSize;i<Math.Min(rows.Count,(page+1)*PageSize);i++)
            {
                var c=rows[i];
                string status=c.life.UsesTissue?c.BodyStatus:$"Здоровье {c.life.HP:0.#}";
                if(Button($"{Title(c)}   •   {State(c)}   •   {Place(c)}\n{status}   ·   {c.speed*c.storedPace:0.##} м/с   ·   поколение {c.generation}"))
                {
                    Select(c); tab=Page.Overview;
                }
            }
        }
    }
}
