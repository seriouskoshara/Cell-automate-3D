using System;
using System.Linq;

// Author overrides are plain values, safe to copy into the generation snapshot.
// The family record owns sex and physique, including its movement profile.
[Serializable]
public struct ResidentAssignment
{
    public int seed,id;
    public bool controlStreet;
    public ResidentLook look;
    public bool Matches(int world,int root,bool street)=>world==seed && id==root && street==controlStreet;
}

public static class ResidentRoster
{
    public struct Entry
    {
        public int id,age,lot;
        public string name,role,occupation,origin,activity,parents;
        public ResidentLook look;
        public bool assigned;
    }

    public static int Seed(WorldController world)=>world ? world.Population?.SeedForRoster??world.seed : 777;

    public static Entry[] Read(WorldController world,int seed,MaterialLibrary library)
    {
        if(world && world.Population is VillagePopulation live && live.SeedForRoster==seed)
            return live.ReadRoster();
        if(!library)throw new ArgumentException("Выберите библиотеку материалов деревни");
        using var catalog=new HouseCatalog(library,world?world.houseModels:null);
        var plan=new VillagePlan(catalog,library,seed,world && world.settlement==SettlementMode.Impact,
            world?world.occupiedPercent:55,world?world.playerDiameterCells:5,world?world.powerLines:null,
            world?world.villageCatalog:new VillageCatalog{controlStreet=true});
        using var people=new VillagePopulation(plan,world?world.voxelSize:.25f);
        return people.ReadRoster();
    }
}

internal sealed partial class VillagePopulation
{
    internal int SeedForRoster=>village.Seed;

    internal ResidentRoster.Entry[] ReadRoster()
    {
        ResidentRoster.Entry Entry(Resident r,string activity)
        {
            return new ResidentRoster.Entry{
                id=r.id,age=r.age,lot=r.lot,name=r.fullName,role=r.role,origin=r.origin,activity=activity,
                occupation=village.data.Get(r.role).label,look=r.look,assigned=r.assigned,
                parents=string.Join(", ",r.parents.Where(residents.ContainsKey).Select(id=>residents[id].fullName))
            };
        }
        return all.Where(c=>c.Person && c.resident?.hasLook==true)
            .GroupBy(c=>c.root).Select(group=>group.First()).OrderBy(c=>c.lot).ThenBy(c=>c.root)
            .Select(c=>Entry(c.resident,c.activity)).Prepend(Entry(residents[0],"Игрок")).ToArray();
    }
}
