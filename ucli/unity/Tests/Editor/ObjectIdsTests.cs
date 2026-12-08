using NUnit.Framework;
using Ucli.Editor.Bridge.Tools;
using UnityEngine;

namespace Ucli.Tests
{
    /// <summary>`ObjectIds`: the int instance id the replies carry, and back to the object, on every supported Unity.</summary>
    public class ObjectIdsTests : SceneTestBase
    {
        [Test]
        public void AnIdRoundTripsForAGameObjectAComponentAndAnInactiveChild()
        {
            Assert.AreSame(Root, ObjectIds.Resolve(ObjectIds.Of(Root)));
            Assert.AreSame(Sample, ObjectIds.Resolve(ObjectIds.Of(Sample)));
            Assert.AreSame(Hidden, ObjectIds.Resolve(ObjectIds.Of(Hidden)));
        }

        [Test]
        public void DifferentObjectsHaveDifferentNonZeroIds()
        {
            Assert.AreNotEqual(0, ObjectIds.Of(Root));
            Assert.AreNotEqual(ObjectIds.Of(Root), ObjectIds.Of(Hidden));
            Assert.AreNotEqual(ObjectIds.Of(Root), ObjectIds.Of(Root.transform));
        }

        [Test]
        public void AnUnknownIdResolvesToNull()
        {
            var gone = new GameObject("UcliGone");
            var id = ObjectIds.Of(gone);
            Object.DestroyImmediate(gone);

            Assert.IsNull(ObjectIds.Resolve(id));
            Assert.IsNull(ObjectIds.Resolve(0));
        }

#if !UNITY_6000_5_OR_NEWER
        [Test]
        public void BeforeUnity6000_5TheIdIsUnitysInstanceId()
        {
#pragma warning disable CS0618
            Assert.AreEqual(Root.GetInstanceID(), ObjectIds.Of(Root));
#pragma warning restore CS0618
        }
#else
        [Test]
        public void OnUnity6000_5AndNewerTheIdIsTheLow32BitsOfTheEntityId()
        {
            Assert.AreEqual(unchecked((int)EntityId.ToULong(Root.GetEntityId())), ObjectIds.Of(Root));
        }
#endif
    }
}
