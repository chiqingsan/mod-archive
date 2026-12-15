using UnityEngine;
using UnityEngine.EventSystems;

namespace UndergroundExchangeAssistant;

// Button handles pointer down/up/click; own drag gestures so they cannot
// bubble to the trashcan's inventory drag handler.
public sealed class PaperPointerBlocker : MonoBehaviour, ICanvasRaycastFilter, IBeginDragHandler, IDragHandler, IEndDragHandler
{
    // Let the native raycast reach the bin during a drag, including the release frame.
    public bool IsRaycastLocationValid(Vector2 screenPoint, Camera eventCamera)
        => !(ItemMouseDragHandler.current?.IsDraggingItem ?? false)
           && !(ItemMultiSelectHandler.current?.IsGroupDragging ?? false);

    public void OnBeginDrag(PointerEventData data) { data.Use(); }
    public void OnDrag(PointerEventData data) { data.Use(); }
    public void OnEndDrag(PointerEventData data) { data.Use(); }
}
