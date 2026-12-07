using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.UIElements;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>The inline style keys `uitk modify-visual-element` sets; others are reported with <see cref="SkippedPrefix"/>.</summary>
    internal static class UiInlineStyles
    {
        public const string SkippedPrefix = "[skipped]";

        public static void Apply(VisualElement element, JObject map, List<string> done)
        {
            foreach (var entry in map)
            {
                var key = entry.Key.Replace("-", "").ToLowerInvariant();
                var value = entry.Value;
                switch (key)
                {
                    case "backgroundcolor":
                        if (ColorUtility.TryParseHtmlString(value.ToString(), out var background)) { element.style.backgroundColor = background; done.Add($"backgroundColor={value}"); }
                        break;
                    case "color":
                        if (ColorUtility.TryParseHtmlString(value.ToString(), out var color)) { element.style.color = color; done.Add($"color={value}"); }
                        break;
                    case "fontsize": element.style.fontSize = (float)value; done.Add($"fontSize={value}"); break;
                    case "width": element.style.width = (float)value; done.Add($"width={value}"); break;
                    case "height": element.style.height = (float)value; done.Add($"height={value}"); break;
                    case "opacity": element.style.opacity = (float)value; done.Add($"opacity={value}"); break;
                    case "display":
                        if (Enum.TryParse<DisplayStyle>(value.ToString(), true, out var display)) { element.style.display = display; done.Add($"display={value}"); }
                        break;
                    case "visibility":
                        if (Enum.TryParse<Visibility>(value.ToString(), true, out var visibility)) { element.style.visibility = visibility; done.Add($"visibility={value}"); }
                        break;
                    case "flexgrow": element.style.flexGrow = (float)value; done.Add($"flexGrow={value}"); break;
                    case "flexshrink": element.style.flexShrink = (float)value; done.Add($"flexShrink={value}"); break;
                    case "marginleft": element.style.marginLeft = (float)value; done.Add($"marginLeft={value}"); break;
                    case "marginright": element.style.marginRight = (float)value; done.Add($"marginRight={value}"); break;
                    case "margintop": element.style.marginTop = (float)value; done.Add($"marginTop={value}"); break;
                    case "marginbottom": element.style.marginBottom = (float)value; done.Add($"marginBottom={value}"); break;
                    case "paddingleft": element.style.paddingLeft = (float)value; done.Add($"paddingLeft={value}"); break;
                    case "paddingright": element.style.paddingRight = (float)value; done.Add($"paddingRight={value}"); break;
                    case "paddingtop": element.style.paddingTop = (float)value; done.Add($"paddingTop={value}"); break;
                    case "paddingbottom": element.style.paddingBottom = (float)value; done.Add($"paddingBottom={value}"); break;
                    case "borderradius":
                        var radius = (float)value;
                        element.style.borderTopLeftRadius = radius;
                        element.style.borderTopRightRadius = radius;
                        element.style.borderBottomLeftRadius = radius;
                        element.style.borderBottomRightRadius = radius;
                        done.Add($"borderRadius={value}");
                        break;
                    default:
                        done.Add($"{SkippedPrefix} {entry.Key} (unsupported inline style)");
                        break;
                }
            }
        }
    }
}
