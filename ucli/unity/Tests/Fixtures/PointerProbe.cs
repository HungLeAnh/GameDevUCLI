using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Ucli.Tests
{
    /// <summary>A custom clickable that is not a Selectable: records the pointer events it receives, in order.</summary>
    public class PointerProbe : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IPointerClickHandler
    {
        public readonly List<string> Events = new List<string>();

        public void OnPointerDown(PointerEventData eventData) => Events.Add("down");

        public void OnPointerUp(PointerEventData eventData) => Events.Add("up");

        public void OnPointerClick(PointerEventData eventData) => Events.Add("click");
    }

    /// <summary>A clickable that only listens for pointer-down (the shape of many hand-rolled game buttons).</summary>
    public class DownOnlyProbe : MonoBehaviour, IPointerDownHandler
    {
        public int Downs;

        public void OnPointerDown(PointerEventData eventData) => Downs++;
    }
}
