using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using static RuleWidgets;

// Только рукоятка перехватывает drag. На остальной площади работает ScrollRect.
internal sealed class RuleRowDrag : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler
{
    RuleRowDrop source;
    ScrollRect scroll;
    Action moved;
    RectTransform marker;
    Vector2 pointer;

    internal void Bind(RuleRowDrop slot, ScrollRect list, Action onMove)
    {
        source = slot;
        scroll = list;
        moved = onMove;
    }

    public void OnBeginDrag(PointerEventData e)
    {
        if (e.button != PointerEventData.InputButton.Left) return;
        scroll.StopMovement();
        source.GetComponent<Image>().color = Selected;
        marker = Node(source.transform, "Новое место");
        marker.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
        var image = marker.gameObject.AddComponent<Image>();
        image.raycastTarget = false;
        image.color = Accent;
        marker.sizeDelta = new Vector2(0, 4);
        pointer = e.position;
    }

    public void OnDrag(PointerEventData e)
    {
        if (marker == null) return;
        pointer = e.position;
        var hit = e.pointerCurrentRaycast.gameObject;
        var slot = hit != null ? hit.GetComponentInParent<RuleRowDrop>() : null;
        bool valid = slot != null && slot != source && slot.set == source.set;
        marker.gameObject.SetActive(valid);
        if (!valid) return;
        marker.SetParent(slot.transform, false);
        float edge = slot.index > source.index ? 0 : 1;
        marker.anchorMin = new Vector2(0, edge);
        marker.anchorMax = new Vector2(1, edge);
        marker.anchoredPosition = Vector2.zero;
    }

    void Update()
    {
        if (marker == null || !RectTransformUtility.ScreenPointToLocalPointInRectangle(
            scroll.viewport, pointer, null, out var pos)) return;
        var view = scroll.viewport.rect;
        float range = scroll.content.rect.height - view.height;
        if (range <= 0 || pos.x < view.xMin || pos.x > view.xMax) return;
        float dir = pos.y > view.yMax - 44 ? 1 : pos.y < view.yMin + 44 ? -1 : 0;
        if (dir != 0)
            scroll.verticalNormalizedPosition = Mathf.Clamp01(scroll.verticalNormalizedPosition +
                dir * 510 * Time.unscaledDeltaTime / range);
    }

    internal void MoveTo(RuleRowDrop target)
    {
        if (marker == null || target == source || target.set != source.set) return;
        var list = source.set.results;
        var item = list[source.index];
        list.RemoveAt(source.index);
        list.Insert(target.index, item);
        Finish();
        moved();
    }

    public void OnEndDrag(PointerEventData e) => Finish();
    void OnDisable() => Finish();

    void Finish()
    {
        if (marker == null) return;
        Destroy(marker.gameObject);
        marker = null;
        if (source != null) source.GetComponent<Image>().color = Panel;
    }
}
