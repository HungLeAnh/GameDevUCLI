using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// The two shapes a GameObject is described in. `Summary` is what `go get` / `go find` answer (flat transform with
    /// world and local values, children and component type names, path); `Created` is what `go create|modify|duplicate`
    /// answer (scene path, full type names, parent id). Numbers are floats, as the clients read them.
    /// </summary>
    internal static class GameObjectData
    {
        public static JObject Summary(GameObject go)
        {
            var t = go.transform;
            return new JObject
            {
                ["instanceID"] = ObjectIds.Of(go),
                ["name"] = go.name,
                ["tag"] = go.tag,
                ["layer"] = go.layer,
                ["layerName"] = LayerMask.LayerToName(go.layer),
                ["active"] = go.activeSelf,
                ["activeInHierarchy"] = go.activeInHierarchy,
                ["isStatic"] = go.isStatic,
                ["transform"] = new JObject
                {
                    ["position"] = Vector(t.position),
                    ["localPosition"] = Vector(t.localPosition),
                    ["rotation"] = Vector(t.eulerAngles),
                    ["localRotation"] = Vector(t.localEulerAngles),
                    ["scale"] = Vector(t.localScale),
                    ["lossyScale"] = Vector(t.lossyScale),
                },
                ["parent"] = t.parent != null ? (JToken)ObjectIds.Of(t.parent.gameObject) : JValue.CreateNull(),
                ["children"] = new JArray(t.Cast<Transform>().Select(child => (object)ObjectIds.Of(child.gameObject))),
                ["componentTypes"] = new JArray(go.GetComponents<Component>().Where(c => c != null).Select(c => c.GetType().Name)),
                ["path"] = TargetResolver.PathOf(go),
            };
        }

        public static JObject Created(GameObject go)
        {
            var t = go.transform;
            return new JObject
            {
                ["name"] = go.name,
                ["instanceID"] = ObjectIds.Of(go),
                ["tag"] = go.tag,
                ["layer"] = go.layer,
                ["activeSelf"] = go.activeSelf,
                ["activeInHierarchy"] = go.activeInHierarchy,
                ["isStatic"] = go.isStatic,
                ["scenePath"] = go.scene.path,
                ["transform"] = new JObject
                {
                    ["position"] = Vector(t.position),
                    ["localPosition"] = Vector(t.localPosition),
                    ["rotation"] = Vector(t.rotation.eulerAngles),
                    ["localRotation"] = Vector(t.localRotation.eulerAngles),
                    ["scale"] = Vector(t.localScale),
                    ["forward"] = Vector(t.forward),
                    ["up"] = Vector(t.up),
                    ["right"] = Vector(t.right),
                },
                ["parentInstanceID"] = t.parent != null ? ObjectIds.Of(t.parent.gameObject) : 0,
                ["componentNames"] = new JArray(go.GetComponents<Component>().Select(c => c.GetType().FullName)),
            };
        }

        public static JObject Vector(Vector3 v) => new JObject { ["x"] = v.x, ["y"] = v.y, ["z"] = v.z };
    }
}
