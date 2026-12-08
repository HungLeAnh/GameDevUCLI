using System;
using System.Globalization;
using System.Threading;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ucli.Editor.Bridge.Tools;
using UnityEngine;

namespace Ucli.Tests
{
    /// <summary>
    /// Numbers read the same under a culture whose decimal separator is a comma (de-DE): a JSON number is read as a number,
    /// numeric text in the invariant culture. Each area keeps its own fraction rule and error text.
    /// </summary>
    public class ParamReaderCultureTests
    {
        private CultureInfo _saved;
        private CultureInfo _savedUi;

        [SetUp]
        public void UseGerman()
        {
            _saved = Thread.CurrentThread.CurrentCulture;
            _savedUi = Thread.CurrentThread.CurrentUICulture;
            Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
            Thread.CurrentThread.CurrentUICulture = new CultureInfo("de-DE");
        }

        [TearDown]
        public void PutTheCultureBack()
        {
            Thread.CurrentThread.CurrentCulture = _saved;
            Thread.CurrentThread.CurrentUICulture = _savedUi;
        }

        [Test]
        public void AVectorOfJsonFractionsReadsUnderACommaCulture()
        {
            var ok = ParamReader.TryVector3(JToken.Parse("[1.5, 2.25, -3.5]"), out var vector, out var error);

            Assert.IsTrue(ok, error);
            Assert.AreEqual(new Vector3(1.5f, 2.25f, -3.5f), vector);
        }

        [Test]
        public void FloatsReadNumbersAndInvariantTextOnly()
        {
            Assert.AreEqual(1.5f, ParamReader.FloatValue(new JValue(1.5)));
            Assert.AreEqual(1.5f, ParamReader.FloatValue(new JValue("1.5")));
            Assert.AreEqual(4f, ParamReader.FloatValue(new JValue(4)));
            Assert.IsNull(ParamReader.FloatValue(new JValue("1,5")));
            Assert.IsNull(ParamReader.FloatValue(new JValue(true)));
            Assert.IsNull(ParamReader.FloatValue(JValue.CreateNull()));
            Assert.IsNull(ParamReader.FloatValue(null));
        }

        [Test]
        public void IntsFollowTheFractionRuleTheCallerAsksFor()
        {
            Assert.AreEqual(2, ParamReader.IntValue(new JValue(2.0)));
            Assert.IsNull(ParamReader.IntValue(new JValue(2.5)));
            Assert.AreEqual(2, ParamReader.IntValue(new JValue(2.7), IntFraction.Truncate));
            Assert.AreEqual(-2, ParamReader.IntValue(new JValue(-2.7), IntFraction.Truncate));
            Assert.AreEqual(2, ParamReader.IntValue(new JValue(2.5), IntFraction.RoundToEven));
            Assert.AreEqual(4, ParamReader.IntValue(new JValue(3.5), IntFraction.RoundToEven));
            Assert.AreEqual(-8, ParamReader.IntValue(new JValue("-8")));
            Assert.IsNull(ParamReader.IntValue(new JValue("2.0")));
            Assert.IsNull(ParamReader.IntValue(new JValue(1e12)));
        }

        [Test]
        public void BoolsAndEnumsReadTheirOwnSpellings()
        {
            Assert.AreEqual(true, ParamReader.BoolValue(new JValue("TRUE")));
            Assert.AreEqual(false, ParamReader.BoolValue(new JValue(false)));
            Assert.IsNull(ParamReader.BoolValue(new JValue(1)));
            Assert.IsFalse(ParamReader.TryEnumValue(new JValue("sideways"), out ForceMode _));
            Assert.IsTrue(ParamReader.TryEnumValue(new JValue("impulse"), out ForceMode mode));
            Assert.AreEqual(ForceMode.Impulse, mode);
            Assert.IsTrue(ParamReader.TryEnumValue(new JValue(5), out ForceMode byNumber));
            Assert.AreEqual(ForceMode.Acceleration, byNumber);
        }

        [Test]
        public void RequiredReadsNameTheKeyAsTheAnimCommandsDid()
        {
            Assert.AreEqual(0.25f, ParamReader.RequireFloat(new JValue(0.25), "speed"));
            var error = Assert.Throws<ArgumentException>(() => ParamReader.RequireFloat(new JValue("fast"), "speed"));
            Assert.AreEqual("'speed' must be a number, got 'fast'.", error.Message);
            Assert.AreEqual("'layer' must be an integer, got '1.5'.",
                Assert.Throws<ArgumentException>(() => ParamReader.RequireInt(new JValue("1.5"), "layer")).Message);
            Assert.AreEqual("'loop' must be true or false, got 'often'.",
                Assert.Throws<ArgumentException>(() => ParamReader.RequireBool(new JValue("often"), "loop")).Message);
        }

        [Test]
        public void EachAreaKeepsItsFractionRuleAndErrorText()
        {
            Assert.AreEqual(2, GraphicsJson.IntOf(new JValue(2.9)));
            Assert.AreEqual(0.5f, GraphicsJson.FloatOf(new JValue(0.5)));
            Assert.AreEqual(4, VfxValues.Int(new JValue(3.5)));
            Assert.AreEqual(0.75f, VfxValues.Float(new JValue("0.75")));
            Assert.AreEqual("Could not convert 'x' to an integer.", Assert.Throws<FormatException>(() => VfxValues.Int(new JValue("x"))).Message);
            Assert.IsTrue(PhysicsParams.TryFloat(new JValue(0.1), out var friction));
            Assert.AreEqual(0.1f, friction);
            Assert.AreEqual(1.5f, CameraParams.Float(JObject.Parse("{\"properties\":{\"fov\":1.5}}"), "fov"));
            Assert.AreEqual(3, ParamReader.IntOf(JObject.Parse("{\"page_size\":3.0}"), "pageSize"));
        }

        [Test]
        public void ProBuilderReadsRoundIntsAndNameTheKeyOnABadNumber()
        {
            var p = new ProBuilderParams(JObject.Parse("{\"size\":\"2.5\",\"steps\":2.5,\"bad\":\"2,5\"}"));

            Assert.AreEqual(2.5f, p.Float(0f, "size"));
            Assert.AreEqual(2, p.Int(0, "steps"));
            Assert.AreEqual("bad must be a number, not \"2,5\".", Assert.Throws<ProBuilderError>(() => p.Float(0f, "bad")).Message);
        }
    }
}
