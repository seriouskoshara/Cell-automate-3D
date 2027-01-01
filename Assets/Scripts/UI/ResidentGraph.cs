using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

internal sealed partial class VillagePopulation
{
    // Одна вершина на запись переписи, включая героя и уехавших. Потомки
    // после деления относятся к исходному жителю и не меняют родословную.
    internal sealed class ResidentGraph
    {
        internal enum Kind { None, Parent, Spouse, Sibling }
        internal sealed class Node
        {
            internal readonly Resident person;
            internal readonly List<Edge> edges=new();
            internal readonly string address,shortName;
            internal Vector2 at;
            internal bool Player=>person.id==0;
            internal int generation;
            internal Node(Resident r)
            {
                person=r;
                address=Player?"Игрок":r.present?$"Дом №{r.lot}":r.origin;
                var words=r.fullName.Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries);
                shortName=words.Length<2?r.fullName:words[0]+" "+words[1][0]+".";
            }
        }

        internal sealed class Edge
        {
            internal Node a,b;
            internal Kind kind;
            internal Tie ab,ba;
            internal string social,shortSocial;
            internal bool conflict;
            internal Node Other(Node n)=>n==a?b:a;
            internal bool Touches(Node n)=>a==n || b==n;
            internal bool Family=>kind!=Kind.None;
            internal string Relation(Node from)
            {
                var r=Other(from).person;
                return kind switch {
                    Kind.Parent when r.parents.Contains(from.person.id)=>r.woman?"Дочь":"Сын",
                    Kind.Parent=>r.woman?"Мать":"Отец",
                    Kind.Spouse=>r.woman?"Жена":"Муж",
                    Kind.Sibling=>r.woman?"Сестра":"Брат",
                    _=>shortSocial
                };
            }
            internal string Description(Node from)
            {
                string kin=Family?Relation(from):null;
                if(string.IsNullOrEmpty(social))return kin;
                return kin==null?social:kin+"  ·  "+social;
            }
        }

        internal readonly Dictionary<int,Node> nodes=new();
        internal readonly List<Edge> edges=new();
        internal readonly List<Node> visible=new();
        internal readonly List<Rect> families=new();
        internal readonly Node player;
        internal readonly Node[] nearby;
        internal bool NearHome=>focus==player && focus.edges.Count==0;
        internal Node focus;
        internal Rect bounds;
        internal const float CardWidth=200, CardHeight=74;
        const float StepX=230, StepY=142;

        internal ResidentGraph(VillagePopulation pop)
        {
            foreach(var r in pop.residents.Values.OrderBy(r=>r.id))nodes.Add(r.id,new Node(r));
            var pairs=new Dictionary<(int,int),Edge>();
            Edge Get(int i,int j)
            {
                var key=(Math.Min(i,j),Math.Max(i,j));
                if(pairs.TryGetValue(key,out var link))return link;
                link=new Edge{a=nodes[key.Item1],b=nodes[key.Item2]};
                pairs.Add(key,link);
                link.a.edges.Add(link);
                link.b.edges.Add(link);
                edges.Add(link);
                return link;
            }
            foreach(var r in pop.residents.Values)
            {
                if(r.spouse!=0 && nodes.ContainsKey(r.spouse))Get(r.id,r.spouse).kind=Kind.Spouse;
                foreach(int parent in r.parents)
                    if(nodes.ContainsKey(parent))Get(parent,r.id).kind=Kind.Parent;
            }
            foreach(var group in nodes.Values.SelectMany(n=>n.person.parents.Select(p=>(parent:p,child:n.person.id)))
                .GroupBy(pair=>pair.parent))
            {
                var children=group.Select(pair=>pair.child).Distinct().ToArray();
                for(int i=0;i<children.Length;i++)
                for(int j=0;j<i;j++)
                {
                    var e=Get(children[i],children[j]);
                    if(!e.Family)e.kind=Kind.Sibling;
                }
            }
            foreach(var pair in pop.ties)
            {
                var (from,to)=pair.Key;
                if(from==to || !nodes.ContainsKey(from) || !nodes.ContainsKey(to))continue;
                var e=Get(from,to);
                if(e.a.person.id==from)e.ab=pair.Value;
                else e.ba=pair.Value;
            }
            foreach(var e in edges)
            {
                var reasons=new SortedSet<string>(StringComparer.Ordinal);
                if(e.ab!=null)reasons.UnionWith(e.ab.reasons);
                if(e.ba!=null)reasons.UnionWith(e.ba.reasons);
                if(e.Family)reasons.Remove("Родня");
                e.conflict=reasons.Contains("Спор о меже");
                e.social=string.Join(", ",reasons);
                var labels=reasons.Select(s=>s.Split('•')[0].Trim()).Distinct();
                e.shortSocial=e.conflict?"Спор о меже":string.Join(", ",labels);
                if(e.shortSocial.Length>19 && reasons.Count>1)e.shortSocial=labels.First()+"  +"+(reasons.Count-1);
            }
            foreach(var n in nodes.Values)
                n.edges.Sort((a,b)=>{
                    int order=b.Family.CompareTo(a.Family);
                    return order!=0?order:a.Other(n).person.id.CompareTo(b.Other(n).person.id);
                });
            focus=player=nodes[0];
            // Жители ближайших дворов не становятся знакомыми в таблице доверия.
            nearby=nodes.Values.Where(n=>n.person.present && n.person.lot>0)
                .GroupBy(n=>n.person.lot).Select(g=>g.First())
                .OrderBy(DistanceFromHome).Take(6).ToArray();
        }

        internal float DistanceFromHome(Node n)
        {
            var delta=n.person.home-player.person.home;
            return new Vector2(delta.x,delta.z).magnitude;
        }

        internal void Layout(bool all,float aspect,Predicate<Edge> filter=null)
        {
            visible.Clear();
            families.Clear();
            if(all)Village(aspect);else Circle(filter);
            var half=new Vector2(CardWidth,CardHeight)*.5f;
            Vector2 min=focus.at,max=focus.at;
            foreach(var n in visible)
            {
                min=Vector2.Min(min,n.at);
                max=Vector2.Max(max,n.at);
            }
            bounds=Rect.MinMaxRect(min.x-half.x,min.y-half.y,max.x+half.x,max.y+half.y);
        }

        void Place(Node n,float x,float y)
        {
            n.at=new Vector2(x,y);
            visible.Add(n);
        }

        // В локальном виде родители всегда выше, дети ниже, знакомые по бокам.
        void Circle(Predicate<Edge> filter)
        {
            Place(focus,0,0);
            if(NearHome)
            {
                for(int i=0;i<nearby.Length;i++)
                {
                    float angle=i*Mathf.PI/3;
                    Place(nearby[i],Mathf.Cos(angle)*StepX*1.22f,Mathf.Sin(angle)*StepY*1.27f);
                }
                return;
            }
            var parents=new List<Node>();
            var children=new List<Node>();
            var sides=new List<Node>();
            foreach(var e in focus.edges)
            {
                if(filter!=null && !filter(e))continue;
                var n=e.Other(focus);
                if(e.kind==Kind.Parent)
                {
                    if(focus.person.parents.Contains(n.person.id))parents.Add(n);
                    else children.Add(n);
                }
                else if(e.kind==Kind.Spouse)sides.Insert(0,n);
                else sides.Add(n);
            }
            void Row(List<Node> row,int y)
            {
                for(int i=0;i<row.Count;i++)Place(row[i],(i-(row.Count-1)*.5f)*StepX,y*StepY);
            }
            Row(parents,-1);
            Row(children,1);
            float outer=Mathf.Max(1,(Mathf.Max(parents.Count,children.Count)+1)*.5f);
            for(int i=0;i<sides.Count;i++)
            {
                // Сначала заполняем середину обеих колонок, затем края.
                int rows=(sides.Count+1-i%2)/2, index=i/2;
                float y=(index%2==0?1:-1)*((index+rows%2)/2+(rows%2==0?.5f:0));
                Place(sides[i],(i%2==0?1:-1)*outer*StepX,y*102);
            }
        }

        // Независимые семьи упаковываем рядами. Внутри каждой семьи одна
        // горизонталь на поколение. Социальные рёбра не сдвигают поколения.
        void Village(float aspect)
        {
            var groups=new List<List<Node>>();
            var seen=new HashSet<Node>();
            foreach(var seed in nodes.Values.OrderBy(n=>n.person.lot))
            {
                if(!seen.Add(seed))continue;
                var family=new List<Node>{seed};
                for(int i=0;i<family.Count;i++)
                {
                    var n=family[i];
                    n.generation=0;
                    foreach(var e in n.edges)
                        if(e.Family && seen.Add(e.Other(n)))family.Add(e.Other(n));
                }
                groups.Add(family);
            }
            var boxes=new List<(List<Node> family,float width,float height)>();
            float area=0;
            foreach(var family in groups)
            {
                for(int pass=0;pass<family.Count;pass++)
                {
                    bool changed=false;
                    foreach(var n in family)
                    {
                        int level=n.generation;
                        foreach(int id in n.person.parents)
                            if(nodes.TryGetValue(id,out var p))level=Mathf.Max(level,p.generation+1);
                        if(n.person.spouse!=0 && nodes.TryGetValue(n.person.spouse,out var mate))
                            level=Mathf.Max(level,mate.generation);
                        if(level==n.generation)continue;
                        n.generation=level;
                        changed=true;
                    }
                    if(!changed)break;
                }
                var generations=family.GroupBy(n=>n.generation).ToArray();
                float width=generations.Max(g=>g.Count())*StepX;
                foreach(var group in generations)
                {
                    float x=(width-StepX*(group.Count()-1))/2;
                    foreach(var n in group.OrderBy(n=>n.person.lot).ThenBy(n=>n.person.id))
                    {
                        n.at=new Vector2(x,group.Key*StepY);
                        x+=StepX;
                    }
                }
                float height=(1+generations.Max(g=>g.Key))*StepY;
                boxes.Add((family,width+42,height));
                area+=(width+42)*height;
            }
            float limit=Mathf.Sqrt(area*Mathf.Max(.5f,aspect));
            float left=0,top=0,lineHeight=0;
            foreach(var box in boxes.OrderByDescending(b=>b.height).ThenByDescending(b=>b.width))
            {
                if(left>0 && left+box.width>limit){top+=lineHeight;left=lineHeight=0;}
                families.Add(new Rect(left+4,top-StepY*.5f+6,box.width-50,box.height-12));
                foreach(var n in box.family)Place(n,left+n.at.x,top+n.at.y);
                lineHeight=Mathf.Max(lineHeight,box.height);
                left+=box.width;
            }
        }
    }
}
