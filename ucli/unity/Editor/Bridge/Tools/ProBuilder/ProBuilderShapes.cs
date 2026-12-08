using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>One call of a ProBuilder ShapeGenerator method: its name and its arguments after the pivot.</summary>
    internal sealed class ProBuilderShapeCall
    {
        public ProBuilderShapeCall(string method, object[] args, int? axis = null)
        {
            Method = method;
            Args = args;
            Axis = axis;
        }

        public string Method { get; }

        /// <summary>Arguments after the leading PivotLocation (ints, floats, bools, Vector3s).</summary>
        public object[] Args { get; }

        /// <summary>For a plane: the Axis value appended last (0 right, 1 left, 2 up, ...); null for the other shapes.</summary>
        public int? Axis { get; }
    }

    /// <summary>
    /// Which ShapeGenerator method builds a `pb create-shape` shape and with which dimensions: the request's `size`,
    /// `width`, `height`, `depth`, `radius` and the shape's own keys, else ProBuilder-like defaults. A shape type without
    /// a sized generator (Sprite, Custom, or no ShapeType at all) has no plan.
    /// </summary>
    internal static class ProBuilderShapes
    {
        public static ProBuilderShapeCall Plan(string shapeType, ProBuilderParams p)
        {
            var size = p.Float(0f, "size");
            var width = p.Float(0f, "width");
            var height = p.Float(0f, "height");
            var depth = p.Float(0f, "depth");
            var radius = p.Float(0f, "radius");
            float Or(float given, float fallback) => given > 0 ? given : fallback;
            float Sized(float given, float fallback) => Or(given, Or(size, fallback));
            float Radius(float fallback) => Or(radius, size > 0 ? size / 2f : fallback);

            switch ((shapeType ?? "").ToUpperInvariant())
            {
                case "CUBE":
                    return new ProBuilderShapeCall("GenerateCube", new object[] { new Vector3(Sized(width, 1f), Sized(height, 1f), Sized(depth, 1f)) });
                case "PRISM":
                    return new ProBuilderShapeCall("GeneratePrism", new object[] { new Vector3(Sized(width, 1f), Sized(height, 1f), Sized(depth, 1f)) });
                case "CYLINDER":
                    return new ProBuilderShapeCall("GenerateCylinder", new object[]
                    {
                        p.Int(24, "axisDivisions", "segments"), Radius(0.5f), Sized(height, 2f), p.Int(0, "heightCuts"), p.Int(-1, "smoothing"),
                    });
                case "CONE":
                    return new ProBuilderShapeCall("GenerateCone", new object[] { Radius(0.5f), Sized(height, 1f), p.Int(6, "subdivAxis", "segments") });
                case "SPHERE":
                    return new ProBuilderShapeCall("GenerateIcosahedron", new object[] { Radius(0.5f), p.Int(2, "subdivisions"), true, false });
                case "TORUS":
                    // ProBuilder's innerRadius is the ring and its outerRadius the tube; the request names them the other way round.
                    return new ProBuilderShapeCall("GenerateTorus", new object[]
                    {
                        p.Int(8, "rows"), p.Int(16, "columns"),
                        p.Float(radius > 0 ? radius : (size > 0 ? size / 2f : 0.5f), "outerRadius", "ringRadius"),
                        p.Float(radius > 0 ? radius * 0.1f : 0.1f, "innerRadius", "tubeRadius"),
                        p.Bool(true, "smooth"), p.Float(360f, "horizontalCircumference"), p.Float(360f, "verticalCircumference"), false,
                    });
                case "PIPE":
                    return new ProBuilderShapeCall("GeneratePipe", new object[]
                    {
                        Radius(1f), Sized(height, 2f), p.Float(0.2f, "thickness"), p.Int(6, "subdivAxis", "segments"), p.Int(1, "subdivHeight"),
                    });
                case "PLANE":
                    return new ProBuilderShapeCall("GeneratePlane", new object[]
                    {
                        Sized(width, 1f), Or(height, Or(depth, Or(size, 1f))), p.Int(0, "widthCuts"), p.Int(0, "heightCuts"),
                    }, p.Int(2, "axis"));
                case "STAIR":
                    return new ProBuilderShapeCall("GenerateStair", new object[]
                    {
                        new Vector3(Sized(width, 2f), Sized(height, 2.5f), Sized(depth, 4f)), p.Int(10, "steps"), p.Bool(true, "buildSides"),
                    });
                case "CURVEDSTAIR":
                    return new ProBuilderShapeCall("GenerateCurvedStair", new object[]
                    {
                        Sized(width, 2f), Sized(height, 2.5f), p.Float(radius > 0 ? radius : 2f, "innerRadius"), p.Float(90f, "circumference"),
                        p.Int(10, "steps"), p.Bool(true, "buildSides"),
                    });
                case "ARCH":
                    return new ProBuilderShapeCall("GenerateArch", new object[]
                    {
                        p.Float(180f, "angle"), Radius(2f), Or(width, 0.5f), Or(depth, 0.5f), p.Int(6, "radialCuts"),
                        p.Bool(true, "insideFaces"), p.Bool(true, "outsideFaces"), p.Bool(true, "frontFaces"), p.Bool(true, "backFaces"),
                        p.Bool(true, "endCaps"),
                    });
                case "DOOR":
                    return new ProBuilderShapeCall("GenerateDoor", new object[]
                    {
                        Sized(width, 4f), Sized(height, 4f), p.Float(0.1f, "ledgeHeight"), p.Float(1f, "legWidth"), Sized(depth, 0.5f),
                    });
                default:
                    return null;
            }
        }
    }
}
