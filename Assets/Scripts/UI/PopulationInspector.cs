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
                1=>-c.life.HP,2=>-c.speed,3=>-c.force,4=>-c.generation,5=>c.lot,_=>c.id
            };
            rows.Sort((a,b)=>{int r=Score(a).CompareTo(Score(b));return r!=0?r:a.id.CompareTo(b.id);});
            summary=$"Историй {pop.residents.Count} • присутствуют {originals+1} • в зоне {inside+1} • заражённых в начале {pop.all.Count(c=>c.parent==0)+pop.archive.Count(c=>c.retired && c.parent==0)}\n"+
                $"Живых тел {living} • загружено {pop.active.Count} • найдено {rows.Count}";
            refreshAt=Time.unscaledTime+.5f;
        }

        bool familyMode;
        Resident selectedPerson;

        void FamilyTree(Resident r,HashSet<int> shown,int level)
        {
            if(!shown.Add(r.id)) return;
            string address=r.present?$"двор №{r.lot}":r.origin;
            GUILayout.BeginHorizontal();
            GUILayout.Space(14*level);
            if(GUILayout.Button($"{r.fullName} • {r.age} • {address}"))
                selectedPerson=r;
            GUILayout.EndHorizontal();
            foreach(var child in pop.residents.Values.Where(p=>p.parents.Contains(r.id)))
                FamilyTree(child,shown,level+1);
        }

        void FamiliesPage()
        {
            query=GUILayout.TextField(query);
            var r=selectedPerson;
            if(r!=null)
            {
                Row($"#{r.id} • {r.fullName} • {r.age} лет • {r.origin}");
                if(r.spouse!=0 && GUILayout.Button("В браке • "+pop.residents[r.spouse].fullName))
                    selectedPerson=pop.residents[r.spouse];
                if(r.lot>=0 && GUILayout.Button($"К дому №{r.lot}")) VisitYard(r.lot,false);
                if(r.lot>=0 && GUILayout.Button("Знакомые и встречи на карте")) ShowNetwork(r);
                foreach(var link in pop.ties.Where(a=>a.Key.from==r.id))
                {
                    var target=pop.residents[link.Key.to];
                    if(GUILayout.Button($"→ {target.fullName} • "+string.Join(", ",link.Value.reasons))) selectedPerson=target;
                }
                if(r.id>0) Jump(r.id,this);
                Row("Родители и потомки");
                var shown=new HashSet<int>();
                foreach(int parent in r.parents) FamilyTree(pop.residents[parent],shown,0);
                if(r.parents.Count==0) FamilyTree(r,shown,0);
                if(GUILayout.Button("Все семьи")) selectedPerson=null;
                return;
            }
            Row($"Историй {pop.residents.Count} • отсутствуют {pop.residents.Values.Count(a=>!a.present)}");
            foreach(var a in pop.residents.Values)
            {
                var place=a.present?"дом="+a.lot:"Отсутствует • "+a.origin;
                string item=$"#{a.id}  {a.fullName} • {place}";
                if(item.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0 && GUILayout.Button(item))
                    selectedPerson=a;
            }
        }

        void PopulationPage()
        {
            bool mode=GUILayout.Toggle(familyMode,"Жители, родословные и уехавшие","button");
            if(familyMode!=mode) { query="";familyMode=mode;scroll=default;refreshAt=0; }
            if(familyMode) { FamiliesPage();return; }
            Row("Имя, #ID, вид, статус, ружьё, мутация, дом=3, группа=1, поколение=0, место=Гость");
            string next=GUILayout.TextField(query);
            int sort=GUILayout.SelectionGrid(order,new[]{"ID","HP","Ход","Сила","Покол.","Дом"},6);
            if(next!=query || sort!=order) { page=0; refreshAt=0; }
            query=next; order=sort;
            if(Time.unscaledTime>=refreshAt && Event.current.type==EventType.Layout) Refresh(query,order);
            Row(summary);
            int last=Math.Max(0,(rows.Count-1)/PageSize);
            page=Math.Min(page,last);
            GUILayout.BeginHorizontal();
            if(GUILayout.Button("‹") && page>0) page--;
            Row($"{page+1} / {last+1}");
            if(GUILayout.Button("›") && page<last) page++;
            GUILayout.EndHorizontal();
            for(int i=page*PageSize;i<Math.Min(rows.Count,(page+1)*PageSize);i++)
            {
                var c=rows[i];
                if(GUILayout.Button($"{Title(c)}   •   {State(c)}   •   {Place(c)}\nHP {c.life.HP:0.#}   {c.speed:0.##} м/с   •   поколение {c.generation}"))
                {
                    Select(c); tab=0;
                }
            }
        }
    }
}
