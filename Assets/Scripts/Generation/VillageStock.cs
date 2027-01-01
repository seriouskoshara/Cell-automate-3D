using System;
using System.Collections.Generic;
using UnityEngine;

internal enum Species
{
    Human, Dog, Cat, Hen, Cock, Chick, Duck, Goose, Rabbit, Pig, Piglet, Goat, Buck, Kid,
    Sheep, Ram, Lamb, Cow, Calf, Bull, Horse, Wolf, Boar, Fox, Crow
}

internal enum Shelter { Kennel, Coop, Birds, Hutch, Sty, Goats, Sheep, Cows, Bull, Stable }

internal sealed partial class VillagePlan
{
    internal sealed class Farm
    {
        internal readonly int lot;
        internal readonly List<Vector3Int> homeCells=new();
        internal int people => homeCells.Count;
        internal readonly bool cat;
        internal bool pair;
        internal readonly List<Pen> pens = new();
        internal Farm(int lot,bool cat) { this.lot=lot;this.cat=cat; }
    }

    internal readonly List<Farm> farms = new();
    internal readonly List<string> refusals = new();
    internal int requested, residents;
    sealed partial class Plot { internal Farm farm; }

    // Группы выбираем единожды. Отдельные потоки сохраняют исходную геометрию деревни.
    void PlanStock()
    {
        var random=new SimRandom((uint)seed);
        var occupied=new List<int>();
        for (int i=0;i<plots.Length;i++)
        {
            var h=houses[i];
            random.Seed(712,i);
            bool used=h.condition==HousePlan.Condition.InUse;
            bool pair=i!=0 && (h.household==HousePlan.Household.Couple ||
                (h.household!=HousePlan.Household.Single && random.Rf()<.25f));
            var f=new Farm(i,used && random.Rf()<.4f);
            if(used)
            {
                // Герой живёт один. В остальных семьях может быть больше двух взрослых.
                random.Seed(713,i);
                int wanted=pair ? 2 : 1;
                while(pair && random.Rf()<.30f) wanted++;
                if(data.controlStreet && i<=12) wanted=i is 5 or 11 ? 2 : 1;
                if(garageTrial && i is >=14 and <=17) wanted=1;
                if(h.estate!=null) wanted=h.estate.people;
                var first=i==0 ? HousePlan.Room.Bedroom : HousePlan.Room.Kitchen;
                h.FillPlaces(f.homeCells,1,first,h.layout.Target(first));
                h.FillPlaces(f.homeCells,wanted,HousePlan.Room.Living,h.layout.Target(HousePlan.Room.Living));
                h.FillPlaces(f.homeCells,wanted,HousePlan.Room.Kitchen,h.layout.Target(HousePlan.Room.Kitchen));
                if(f.people<wanted) refusals.Add($"Двор {i}, места жильцов {f.people}/{wanted}");
            }
            bool couple=h.household==HousePlan.Household.Couple ||
                VoxelRenderer.Hash(i,seed,1570)>=data.parentHouseholdChance;
            f.pair=f.people>=2 && (data.controlStreet && i<=12 ? i is 5 or 11 : couple);
            plots[i].farm=f;
            farms.Add(f);
            if (used) occupied.Add(i);
            residents+=f.people;
        }
        // Крупные дворы предпочтительнее для скота. Сортировка не меняет номера участков.
        int Rank(int i) => (farms[i].people>=2 ? 300 : 0)+plots[i].depth+
            (houses[i].household==HousePlan.Household.Summer ? -300 : 0);
        occupied.Sort((a,b)=>Rank(b)!=Rank(a) ? Rank(b).CompareTo(Rank(a)) : a.CompareTo(b));
        void Want(Shelter role,float perVillage,params Species[] members)
        {
            random.Seed(718,(int)role);
            float exact=role==Shelter.Kennel ? residents*.3f : perVillage*occupied.Count/33f;
            int count=Mathf.FloorToInt(exact+random.Rf());
            int start=random.Ri(Math.Max(1,role==Shelter.Kennel ? occupied.Count : occupied.Count/2));
            for(int j=0;j<count;j++)
            {
                requested+=members.Length;
                if(data.controlStreet && j==0 && role is Shelter.Coop or Shelter.Kennel)
                {
                    int address=role==Shelter.Coop?5:8;
                    if(!plots[address].farm.pens.Exists(p=>p.kind==role) &&
                       TryPen(plots[address],role,members)) continue;
                }
                if(!Allocate(role,members,occupied,(start+j)%occupied.Count))
                    refusals.Add($"{role} ×{members.Length}: нет места для помещения и выгула");
            }
        }
        Want(Shelter.Cows,1f,Species.Cow,Species.Cow,Species.Calf);
        Want(Shelter.Bull,.35f,Species.Bull);
        Want(Shelter.Stable,.08f,Species.Horse);
        Want(Shelter.Sheep,.85f,Species.Sheep,Species.Sheep,Species.Ram,Species.Lamb);
        Want(Shelter.Goats,1.1f,Species.Goat,Species.Goat,Species.Buck,Species.Kid);
        Want(Shelter.Sty,1,Species.Pig,Species.Piglet);
        Want(Shelter.Birds,.8f,Species.Duck,Species.Duck,Species.Goose,Species.Goose,Species.Goose);
        Want(Shelter.Coop,3,Species.Cock,Species.Hen,Species.Hen,Species.Hen,Species.Hen,Species.Hen,
            Species.Hen,Species.Hen,Species.Hen,Species.Hen,Species.Hen,Species.Chick,Species.Chick);
        Want(Shelter.Hutch,.8f,Species.Rabbit,Species.Rabbit,Species.Rabbit,Species.Rabbit,
            Species.Rabbit,Species.Rabbit,Species.Rabbit,Species.Rabbit);
        Want(Shelter.Kennel,0,Species.Dog);
        for(int i=1;i<plots.Length;i++)
        {
            random.Seed(719,i);
            if(houses[i].condition!=HousePlan.Condition.Vacant && random.Rf()<(farms[i].people==0?.45f:.12f))
                TryPen(plots[i],(Shelter)random.Ri(5),Array.Empty<Species>());
        }
    }
}
