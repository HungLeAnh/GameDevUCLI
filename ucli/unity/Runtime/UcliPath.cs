using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Ucli
{
    /// <summary>
    /// Path expressions over live objects. Grammar:
    ///   root    := T:Type (statics) | S:Type (first live instance) | G:/Path (GameObject) | A:Assets/x (asset, Editor only)
    ///   segment := .member | [int] | ["key"] | :ComponentType | (json, args)
    /// Names containing . [ : can be quoted: G:"/Root/a.b".name
    /// </summary>
    public static class UcliPath
    {
        /// <summary>Loads an asset for `A:`. The Editor assembly sets it; it stays null at runtime.</summary>
        public static Func<string, UnityEngine.Object> AssetResolver;

        public static object Resolve(string expr)
        {
            var start = ResolveRoot(UcliPathParser.ParseExpression(expr));
            return Walk(start, start.Segments.Count, false).Result;
        }

        public static object ResolveFrom(object root, string path)
        {
            var start = RelativeStart(root, path);
            return Walk(start, start.Segments.Count, false).Result;
        }

        public static void Assign(string expr, string valueText)
        {
            AssignAt(ResolveRoot(UcliPathParser.ParseExpression(expr)), type => UcliValues.ParseText(valueText, type));
        }

        public static void AssignOn(object root, string path, object value)
        {
            AssignAt(RelativeStart(root, path), type => UcliValues.Coerce(value, type));
        }

        /// <summary>Resolves a path that ends in a call: <c>G:/Foo:Bar.Method(1,"x")</c>. Arguments are JSON literals.</summary>
        public static object Invoke(string callExpr)
        {
            var start = ResolveRoot(UcliPathParser.ParseExpression(callExpr));
            var count = start.Segments.Count;
            if (count < 2 || start.Segments[count - 1].Kind != SegmentKind.Args || start.Segments[count - 2].Kind != SegmentKind.Member)
                throw new UcliPathException("invoke needs a call at the end: <path>.Method(args)");
            return Walk(start, count, true).Value;
        }

        public static object CallOn(object target, string method, params object[] args)
        {
            var converters = (args ?? new object[0])
                .Select(arg => (Func<Type, object>)(type => UcliValues.Coerce(arg, type)))
                .ToList();
            return UcliMembers.Invoke(NodeOf(target), method, converters);
        }

        public static Type ResolveType(string name) => UcliTypes.Resolve(name);

        public static GameObject FindGameObject(string hierarchyPath) => UcliScene.FindGameObject(hierarchyPath);

        public static string PathOf(Transform transform) => UcliScene.PathOf(transform);

        // ---- walking ----------------------------------------------------------------------

        private sealed class Start
        {
            public PathNode Node;
            public List<Segment> Segments;
            public string Label;
        }

        private static Start ResolveRoot(ParsedPath parsed)
        {
            var label = RootLetter(parsed.Root) + ":" + parsed.RootText;
            switch (parsed.Root)
            {
                case RootKind.Type:
                case RootKind.Instance:
                    return ResolveTypeRoot(parsed, label);
                case RootKind.GameObject:
                    return new Start { Node = PathNode.OfValue(UcliScene.FindGameObject(parsed.RootText)), Segments = parsed.Segments, Label = label };
                default:
                    return new Start { Node = PathNode.OfValue(LoadAsset(parsed.RootText)), Segments = parsed.Segments, Label = label };
            }
        }

        private static char RootLetter(RootKind root)
        {
            switch (root)
            {
                case RootKind.Type: return 'T';
                case RootKind.Instance: return 'S';
                case RootKind.GameObject: return 'G';
                default: return 'A';
            }
        }

        /// <summary>"T:UnityEngine.Application.unityVersion": the longest dotted prefix that names a type is the root; the rest are members.</summary>
        private static Start ResolveTypeRoot(ParsedPath parsed, string label)
        {
            var members = SplitTypePrefix(parsed.RootText, out var type);
            var segments = members.Select(p => new Segment(SegmentKind.Member, p)).Concat(parsed.Segments).ToList();
            var node = parsed.Root == RootKind.Type ? PathNode.OfType(type) : PathNode.OfValue(FindLiveInstance(type));
            return new Start { Node = node, Segments = segments, Label = label };
        }

        /// <summary>Splits "A.B.C.d.e" at the longest dotted prefix that names a type; returns the parts after it. Throws when no prefix names a type.</summary>
        internal static string[] SplitTypePrefix(string dotted, out Type type)
        {
            var parts = dotted.Split('.');
            for (var count = parts.Length; count >= 1; count--)
            {
                type = UcliTypes.TryResolve(string.Join(".", parts.Take(count)));
                if (type != null) return parts.Skip(count).ToArray();
            }
            throw new UcliPathException($"type '{parts[0]}' not found in the loaded assemblies");
        }

        private static UnityEngine.Object FindLiveInstance(Type type)
        {
            if (!typeof(UnityEngine.Object).IsAssignableFrom(type))
                throw new UcliPathException($"S: needs a UnityEngine.Object type, but {type.Name} is not one");
            var instance = UnityEngine.Object.FindObjectOfType(type, true);
            return instance ? instance : throw new UcliPathException($"no live instance of {type.Name} in the loaded scenes");
        }

        private static UnityEngine.Object LoadAsset(string assetPath)
        {
            if (AssetResolver == null) throw new UcliPathException("A: is Editor only (assets cannot be loaded by path at runtime)");
            var asset = AssetResolver(assetPath);
            return asset ? asset : throw new UcliPathException($"no asset at '{assetPath}'");
        }

        private static Start RelativeStart(object root, string path)
        {
            var parsed = UcliPathParser.ParseRelative(path);
            return new Start { Node = NodeOf(root), Segments = parsed.Segments, Label = "the root object" };
        }

        /// <summary>A System.Type root means static access to that type.</summary>
        private static PathNode NodeOf(object root)
        {
            if (UcliValues.IsNullOrDestroyed(root)) throw new UcliPathException("the root object is null");
            return root is Type type ? PathNode.OfType(type) : PathNode.OfValue(root);
        }

        private static PathNode Walk(Start start, int count, bool allowCalls)
        {
            var node = start.Node;
            var previous = start.Label;
            for (var i = 0; i < count; i++)
            {
                var segment = start.Segments[i];
                RequireValue(node, previous, segment);
                var isCall = segment.Kind == SegmentKind.Member && i + 1 < count && start.Segments[i + 1].Kind == SegmentKind.Args;
                if (isCall)
                {
                    if (!allowCalls) throw new UcliPathException("calls are not allowed here; use invoke");
                    node = PathNode.OfValue(UcliMembers.Invoke(node, segment.Text, ParseArguments(start.Segments[i + 1].Text)));
                    previous = segment + start.Segments[i + 1].ToString();
                    i++;
                    continue;
                }
                node = Step(node, segment);
                previous = segment.ToString();
            }
            return node;
        }

        private static PathNode Step(PathNode node, Segment segment)
        {
            switch (segment.Kind)
            {
                case SegmentKind.Member:
                    return PathNode.OfValue(UcliMembers.Read(node, segment.Text));
                case SegmentKind.Index:
                    RequireInstance(node, segment);
                    return PathNode.OfValue(UcliCollections.Read(node.Value, segment.Key));
                case SegmentKind.Component:
                    RequireInstance(node, segment);
                    return StepComponent(node.Value, segment.Text);
                default:
                    throw new UcliPathException($"unexpected {segment}: arguments must follow a method name");
            }
        }

        private static void RequireValue(PathNode node, string previous, Segment next)
        {
            if (!node.IsStatic && UcliValues.IsNullOrDestroyed(node.Value))
                throw new UcliPathException($"null at {previous} (cannot read {next})");
        }

        private static void RequireInstance(PathNode node, Segment segment)
        {
            if (node.IsStatic)
                throw new UcliPathException($"{segment} needs an object, but the path is at the static type {node.StaticType.Name}");
        }

        /// <summary>":Type.member.member": the longest dotted prefix that names a type picks the component; the rest are members read from it.</summary>
        private static PathNode StepComponent(object holder, string dottedText)
        {
            var members = SplitTypePrefix(dottedText, out var type);
            var node = PathNode.OfValue(ComponentOf(holder, type));
            foreach (var member in members)
            {
                RequireValue(node, ":" + type.Name, new Segment(SegmentKind.Member, member));
                node = PathNode.OfValue(UcliMembers.Read(node, member));
            }
            return node;
        }

        private static UnityEngine.Object ComponentOf(object holder, Type type)
        {
            var gameObject = holder as GameObject ?? (holder as Component)?.gameObject
                ?? throw new UcliPathException($":{type.Name} needs a GameObject or Component, but the path is at {holder.GetType().Name}");
            var component = gameObject.GetComponent(type);
            return component ? component : throw new UcliPathException($"no {type.Name} on {UcliScene.PathOf(gameObject.transform)}");
        }

        private static void AssignAt(Start start, Func<Type, object> makeValue)
        {
            var count = start.Segments.Count;
            if (count == 0) throw new UcliPathException("nothing to assign: the path names no member or index");
            var last = start.Segments[count - 1];
            var owner = Walk(start, count - 1, false);
            RequireValue(owner, count > 1 ? start.Segments[count - 2].ToString() : start.Label, last);
            switch (last.Kind)
            {
                case SegmentKind.Member:
                    UcliMembers.Write(owner, last.Text, makeValue);
                    break;
                case SegmentKind.Index:
                    RequireInstance(owner, last);
                    UcliCollections.Write(owner.Value, last.Key, makeValue);
                    break;
                default:
                    throw new UcliPathException($"cannot assign to {last}");
            }
        }

        private static IReadOnlyList<Func<Type, object>> ParseArguments(string argumentsText)
        {
            if (string.IsNullOrWhiteSpace(argumentsText)) return new List<Func<Type, object>>();
            JArray tokens;
            try { tokens = JArray.Parse("[" + argumentsText + "]"); }
            catch (JsonReaderException ex)
            {
                throw new UcliPathException($"arguments ({argumentsText}) must be JSON literals separated by commas: {ex.Message}");
            }
            return tokens.Select(token => (Func<Type, object>)(type => UcliValues.FromToken(token, type))).ToList();
        }
    }
}
