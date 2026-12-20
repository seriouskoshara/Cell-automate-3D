using System;
using System.Collections.Generic;
using UnityEngine;

namespace CellRules
{
    public enum RuleTrigger : byte { Contact, Tick }
    public enum ResultTarget : byte { X, Y, FreeNeighbor, Area }
    public enum ResultAction : byte { SetMaterial, AddState, Call, SetState }
    public enum NoSpaceMode : byte { Skip, Displace }
    public enum MassMode : byte { Keep, Move, Create, Destroy }
    public enum StateSetMode : byte { Keep, Set, Random, Reset }
    public enum CmpOp : byte { Any, Eq, Ne, Lt, Le, Gt, Ge }
    public enum Direction : byte { Any, Up, Down, Left, Right, Forward, Back }
    public sealed class FunctionNameAttribute : PropertyAttribute { }

    [Serializable]
    public class SpaceCondition
    {
        public Direction direction;
        public int radius = 1, count = 1;
    }

    [Serializable]
    public class RuleCond
    {
        public float minMass, maxMass; // 0 сверху = без ограничения
        public CmpOp stateOp;
        public int stateValue;
        public List<SpaceCondition> spaces = new List<SpaceCondition>();

        public bool Check(float mass, byte st)
        {
            if (mass < minMass || (maxMass > 0 && mass > maxMass)) return false;
            switch (stateOp)
            {
                case CmpOp.Eq: return st == stateValue;
                case CmpOp.Ne: return st != stateValue;
                case CmpOp.Lt: return st < stateValue;
                case CmpOp.Le: return st <= stateValue;
                case CmpOp.Gt: return st > stateValue;
                case CmpOp.Ge: return st >= stateValue;
                default: return true;
            }
        }
    }

    [Serializable]
    public class RuleResult
    {
        public ResultTarget target;
        public ResultAction action;
        public string material;
        [FunctionName] public string function;
        public float[] args = Array.Empty<float>();
        public StateSetMode stateMode = StateSetMode.Reset;
        public int stateMin, stateMax;
        [Range(0f, 1f)] public float chance = 1f;
        public Direction direction;
        public int radius = 1;
        public NoSpaceMode noSpace;
        public MassMode mass;
        [Tooltip("Создать или перенести указанную массу. При переносе 0 = вся масса источника.")]
        public float amount = 1f;
    }

    [Serializable]
    public class ResultSet
    {
        [Range(0, 100)] public float weight = 100;
        public List<RuleResult> results = new List<RuleResult>();
    }

    [Serializable]
    public class Rule
    {
        public string name;
        public bool enabled = true;
        public RuleTrigger trigger;
        public string materialX, materialY;
        public RuleCond condX = new RuleCond(), condY = new RuleCond();
        public List<ResultSet> sets = new List<ResultSet>();
    }
}
