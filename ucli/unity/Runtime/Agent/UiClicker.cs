using UnityEngine;
using UnityEngine.EventSystems;

namespace Ucli
{
    /// <summary>
    /// Clicks a scanned element the way StandaloneInputModule does for a tap: pointer down through the hierarchy,
    /// pointer up on whatever took the press, then pointer click when the click handler is that same object.
    /// Works for Buttons and for custom IPointerDown/Up/Click handlers alike.
    /// </summary>
    public static class UiClicker
    {
        public static bool Click(UiElement element, out string error)
        {
            error = Problem(element);
            if (error != null) return false;
            Dispatch(element.Handler, element.ScreenPos);
            return true;
        }

        private static string Problem(UiElement element)
        {
            if (element.Kind != UiElement.Clickable) return $"{element.Name} is not clickable (a text element)";
            if (!element.Handler) return $"{element.Name} is gone (destroyed since the scan)";
            if (!element.Handler.activeInHierarchy) return $"{element.Name} is no longer active";
            return null;
        }

        private static void Dispatch(GameObject target, Vector2 position)
        {
            var pointer = PointerAt(target, position);
            var pressed = ExecuteEvents.ExecuteHierarchy(target, pointer, ExecuteEvents.pointerDownHandler)
                          ?? ExecuteEvents.GetEventHandler<IPointerClickHandler>(target);
            pointer.pointerPress = pressed;
            pointer.rawPointerPress = target;
            if (pressed == null) return;
            ExecuteEvents.Execute(pressed, pointer, ExecuteEvents.pointerUpHandler);
            if (ExecuteEvents.GetEventHandler<IPointerClickHandler>(target) == pressed)
                ExecuteEvents.Execute(pressed, pointer, ExecuteEvents.pointerClickHandler);
        }

        private static PointerEventData PointerAt(GameObject target, Vector2 position)
        {
            var raycast = new RaycastResult { gameObject = target, screenPosition = position };
            return new PointerEventData(EventSystem.current)
            {
                button = PointerEventData.InputButton.Left,
                position = position,
                pressPosition = position,
                clickCount = 1,
                clickTime = Time.unscaledTime,
                eligibleForClick = true,
                pointerCurrentRaycast = raycast,
                pointerPressRaycast = raycast,
            };
        }
    }
}
