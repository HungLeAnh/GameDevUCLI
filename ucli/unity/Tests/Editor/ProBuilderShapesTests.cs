using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ucli.Editor.Bridge.Tools;
using UnityEngine;

namespace Ucli.Tests
{
    /// <summary>
    /// `pb create-shape` picks ProBuilder's sized generator for the shape and fills its arguments from the request or the
    /// defaults (no ProBuilder needed: only the plan is checked here).
    /// </summary>
    public class ProBuilderShapesTests
    {
        private static ProBuilderShapeCall Plan(string shape, string properties = "{}") =>
            ProBuilderShapes.Plan(shape, new ProBuilderParams(new JObject { ["properties"] = JObject.Parse(properties) }));

        [Test]
        public void ACylinderDefaultsTo24SidesHalfUnitRadiusAndTwoUnitsHigh()
        {
            var call = Plan("Cylinder");

            Assert.AreEqual("GenerateCylinder", call.Method);
            CollectionAssert.AreEqual(new object[] { 24, 0.5f, 2f, 0, -1 }, call.Args);
            Assert.IsNull(call.Axis);
        }

        [Test]
        public void ACubeTakesItsSizeOnEveryAxisUnlessAnAxisIsGiven()
        {
            CollectionAssert.AreEqual(new object[] { new Vector3(2, 2, 2) }, Plan("cube", "{\"size\":2}").Args);
            CollectionAssert.AreEqual(new object[] { new Vector3(3, 2, 2) }, Plan("CUBE", "{\"size\":2,\"width\":3}").Args);
            CollectionAssert.AreEqual(new object[] { Vector3.one }, Plan("Cube").Args);
        }

        [Test]
        public void ASphereIsAnIcosahedronOfTheGivenRadius()
        {
            var call = Plan("Sphere", "{\"radius\":2,\"subdivisions\":3}");

            Assert.AreEqual("GenerateIcosahedron", call.Method);
            CollectionAssert.AreEqual(new object[] { 2f, 3, true, false }, call.Args);
        }

        [Test]
        public void ATorusTakesTheRingAsOuterRadiusAndTheTubeAsInnerRadius()
        {
            var call = Plan("Torus", "{\"outerRadius\":2,\"innerRadius\":0.25}");

            Assert.AreEqual("GenerateTorus", call.Method);
            CollectionAssert.AreEqual(new object[] { 8, 16, 2f, 0.25f, true, 360f, 360f, false }, call.Args);
        }

        [Test]
        public void APlaneCarriesItsAxisUpByDefault()
        {
            var call = Plan("Plane", "{\"widthCuts\":2}");

            Assert.AreEqual("GeneratePlane", call.Method);
            CollectionAssert.AreEqual(new object[] { 1f, 1f, 2, 0 }, call.Args);
            Assert.AreEqual(2, call.Axis);
        }

        [Test]
        public void EveryOtherSizedShapeHasAGenerator()
        {
            Assert.AreEqual("GeneratePrism", Plan("Prism").Method);
            Assert.AreEqual("GenerateCone", Plan("Cone").Method);
            Assert.AreEqual("GeneratePipe", Plan("Pipe").Method);
            Assert.AreEqual("GenerateStair", Plan("Stair").Method);
            Assert.AreEqual("GenerateCurvedStair", Plan("CurvedStair").Method);
            Assert.AreEqual("GenerateArch", Plan("Arch").Method);
            Assert.AreEqual("GenerateDoor", Plan("Door").Method);
        }

        [Test]
        public void AShapeWithoutASizedGeneratorHasNoPlan()
        {
            Assert.IsNull(Plan("Sprite"));
            Assert.IsNull(Plan("Blob"));
        }
    }
}
