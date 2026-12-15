using System;
using UnityEngine;
using UnityEngine.EventSystems;

namespace SeoulDrive
{
    internal sealed class MapGesture : MonoBehaviour,
        IPointerClickHandler, IBeginDragHandler, IDragHandler
    {
        public Action<Vector2, bool> click;
        public Action<Vector2> pan;
        Vector2 previous;

        Vector2 Local(PointerEventData input)
        {
            RectTransformUtility.ScreenPointToLocalPointInRectangle(
                (RectTransform)transform, input.position, input.pressEventCamera, out var point
            );

            return point;
        }

        public void OnPointerClick(PointerEventData input)
        {
            if (input.dragging || input.button == PointerEventData.InputButton.Middle)
            {
                return;
            }

            click?.Invoke(Local(input), input.button == PointerEventData.InputButton.Right);
        }

        public void OnBeginDrag(PointerEventData input)
        {
            previous = Local(input);
            input.eligibleForClick = false;
        }

        public void OnDrag(PointerEventData input)
        {
            var point = Local(input);

            pan?.Invoke(point - previous);
            previous = point;
        }
    }
}
