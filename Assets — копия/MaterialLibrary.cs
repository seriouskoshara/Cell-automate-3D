using System;
using System.Collections.Generic;
using UnityEngine;

public enum MatKind { Empty, Gas, Effect, Liquid, Powder, Solid }

[Serializable]
public class MatDef
{
    public string name = "New";
    public MatKind kind = MatKind.Powder;
    public Color color = Color.white;
    [Range(0, 1)] public float colorVariation = 0.3f;
    public float density = 1f;
    [Range(0, 1)] public float viscosity = 0f;
    [Range(0, 1)] public float buoyancy = 0.6f;
    [Range(1, 8)] public int flowRange = 3;
    public float lifetime = 0f;
    public string decayInto = "";
    [Range(0.2f, 1f)] public float size = 1f;
    [Range(0, 3)] public float glow = 0f;
}

[Serializable]
public class RuleDef
{
    public string a, b, resultA, resultB;
    [Range(0, 1)] public float chance = 0.1f;
    [NonSerialized] public int ia = -1, ib = -1, ra = -1, rb = -1;
}

[CreateAssetMenu(menuName = "CA/Material Library", fileName = "MaterialLibrary")]
public class MaterialLibrary : ScriptableObject
{
    public List<MatDef> materials = new List<MatDef>();
    public List<RuleDef> rules = new List<RuleDef>();

    void M(string n, MatKind k, Color c, float dens, float visc = 0f, float life = 0f,
           string decay = "", float buoy = 0.6f, float size = 1f, float glow = 0f,
           float vari = 0.3f, int flow = 3)
    {
        materials.Add(new MatDef
        {
            name = n, kind = k, color = c, density = dens, viscosity = visc,
            lifetime = life, decayInto = decay, buoyancy = buoy, size = size,
            glow = glow, colorVariation = vari, flowRange = flow
        });
    }

    void R(string a, string b, string ra, string rb, float chance)
    {
        rules.Add(new RuleDef { a = a, b = b, resultA = ra, resultB = rb, chance = chance });
    }

    [ContextMenu("Fill Defaults")]
    public void FillDefaults()
    {
        materials.Clear();
        rules.Clear();

        M("Air",     MatKind.Empty,  Color.black, 0f);
        M("Stone",   MatKind.Solid,  new Color(0.45f, 0.45f, 0.48f), 10f, vari: 0.5f);
        M("Dirt",    MatKind.Solid,  new Color(0.42f, 0.27f, 0.14f), 5f, vari: 0.5f);
        M("Sand",    MatKind.Powder, new Color(0.89f, 0.78f, 0.45f), 3f, vari: 0.5f);
        M("WetSand", MatKind.Powder, new Color(0.62f, 0.52f, 0.28f), 3.5f, visc: 0.6f, vari: 0.4f);
        M("Mud",     MatKind.Powder, new Color(0.28f, 0.19f, 0.1f), 3.2f, visc: 0.85f, vari: 0.3f);
        M("Water",   MatKind.Liquid, new Color(0.2f, 0.45f, 0.95f), 2f, vari: 0.15f, flow: 4);
        M("Oil",     MatKind.Liquid, new Color(0.12f, 0.1f, 0.08f), 1.5f, visc: 0.3f, vari: 0.1f, flow: 3);
        M("Wood",    MatKind.Solid,  new Color(0.5f, 0.32f, 0.15f), 1f, vari: 0.4f);
        M("Ice",     MatKind.Solid,  new Color(0.7f, 0.9f, 1f), 1.8f, vari: 0.2f);
        M("Fire",    MatKind.Effect, new Color(1f, 0.45f, 0.08f), 0.02f, life: 1.2f, decay: "Smoke",
          buoy: 0.5f, size: 0.8f, glow: 1.5f, vari: 0.8f);
        M("Smoke",   MatKind.Gas,    new Color(0.3f, 0.3f, 0.33f), 0.08f, life: 5f, decay: "",
          buoy: 0.6f, size: 0.6f, vari: 0.4f);
        M("Steam",   MatKind.Gas,    new Color(0.85f, 0.9f, 0.95f), 0.05f, life: 10f, decay: "Water",
          buoy: 0.7f, size: 0.6f, vari: 0.2f);

        R("Sand", "Water", "WetSand", "Air", 0.25f);
        R("Dirt", "Water", "Mud", "Air", 0.04f);
        R("Wood", "Fire", "Fire", "", 0.04f);
        R("Oil", "Fire", "Fire", "", 0.3f);
        R("Fire", "Water", "Air", "Steam", 0.6f);
        R("WetSand", "Fire", "Sand", "Steam", 0.2f);
        R("Mud", "Fire", "Dirt", "Steam", 0.2f);
        R("Ice", "Fire", "Water", "Air", 0.3f);
        R("Water", "Ice", "Ice", "", 0.01f);
        R("Steam", "Ice", "Water", "", 0.3f);
    }
}