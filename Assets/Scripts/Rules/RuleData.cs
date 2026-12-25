using System;
using System.Collections.Generic;
using UnityEngine;

namespace CellRules
{
    public enum RuleTrigger : byte
    {
        [InspectorName("Контакт X и Y")] Contact,
        [InspectorName("Тик клетки X")] Tick
    }
    public enum ResultTarget : byte
    {
        [InspectorName("Клетка X")] X,
        [InspectorName("Клетка Y")] Y,
        [InspectorName("Свободная рядом")] FreeNeighbor,
        [InspectorName("Область")] Area
    }
    public enum ResultAction : byte
    {
        [InspectorName("Сменить материал")] SetMaterial,
        [InspectorName("Прибавить к состоянию")] AddState,
        [InspectorName("Вызвать функцию")] Call,
        [InspectorName("Задать состояние")] SetState
    }
    public enum NoSpaceMode : byte
    {
        [InspectorName("Пропустить")] Skip,
        [InspectorName("Вытеснить")] Displace
    }
    public enum MassMode : byte
    {
        [InspectorName("Сохранить")] Keep,
        [InspectorName("Перенести")] Move,
        [InspectorName("Создать")] Create,
        [InspectorName("Обнулить")] Destroy
    }
    public enum StateSetMode : byte
    {
        [InspectorName("Сохранить")] Keep,
        [InspectorName("Задать")] Set,
        [InspectorName("Случайно")] Random,
        [InspectorName("Сбросить")] Reset
    }
    public enum CmpOp : byte
    {
        [InspectorName("Любое")] Any,
        [InspectorName("=")] Eq,
        [InspectorName("≠")] Ne,
        [InspectorName("<")] Lt,
        [InspectorName("≤")] Le,
        [InspectorName(">")] Gt,
        [InspectorName("≥")] Ge
    }
    public enum Direction : byte
    {
        [InspectorName("Любое")] Any,
        [InspectorName("Вверх")] Up,
        [InspectorName("Вниз")] Down,
        [InspectorName("Влево")] Left,
        [InspectorName("Вправо")] Right,
        [InspectorName("Вперёд")] Forward,
        [InspectorName("Назад")] Back
    }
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
        public bool worldOnly;
        public RuleTrigger trigger;
        public string materialX, materialY;
        public RuleCond condX = new RuleCond(), condY = new RuleCond();
        public List<ResultSet> sets = new List<ResultSet>();
    }
}
