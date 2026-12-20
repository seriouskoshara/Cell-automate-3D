using CellRules;
using UnityEngine;
using UnityEngine.EventSystems;

internal sealed class RuleRowDrop : MonoBehaviour, IDropHandler
{
    internal ResultSet set;
    internal int index;

    public void OnDrop(PointerEventData eventData)
    {
        if (eventData.pointerDrag != null && eventData.pointerDrag.TryGetComponent<RuleRowDrag>(out var drag))
            drag.MoveTo(this);
    }
}
