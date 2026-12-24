using UnityEngine;

public enum SettlementMode
{
    [InspectorName("Прежний рельеф")] Terrain,
    [InspectorName("Один дом на плоскости")] House,
    [InspectorName("Деревня до падения")] Village,
    [InspectorName("Деревня после падения")] Impact
}
