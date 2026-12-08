using System.Collections.Generic;
using NUnit.Framework;
using Ucli.Editor.Bridge.Tools;

namespace Ucli.Tests
{
    /// <summary>The UXML text rules of `uitk create|update|link-stylesheet`.</summary>
    public class UxmlTextTests
    {
        private const string Plain = "<ui:UXML xmlns:ui=\"UnityEngine.UIElements\"><ui:Label name=\"a\" /></ui:UXML>";

        [Test]
        public void ValidUxmlPassesValidation()
        {
            Assert.IsNull(UxmlText.Validate(Plain, new List<string>()));
        }

        [Test]
        public void BrokenXmlFailsWithAMessage()
        {
            var error = UxmlText.Validate("<ui:UXML><oops></ui:UXML>", new List<string>());

            Assert.IsNotNull(error);
        }

        [Test]
        public void TheEditorExtensionModeIsAddedToTheRoot()
        {
            var result = UxmlText.WithEditorExtensionMode(Plain);

            StringAssert.Contains("editor-extension-mode=\"False\"", result);
        }

        [Test]
        public void AnExistingEditorExtensionModeIsKept()
        {
            var text = Plain.Replace("<ui:UXML ", "<ui:UXML editor-extension-mode=\"True\" ");

            Assert.AreEqual(text, UxmlText.WithEditorExtensionMode(text));
        }

        [Test]
        public void ALinkedStylesheetIsFoundAndNotAddedTwice()
        {
            var linked = UxmlText.WithStylesheet(Plain, "Assets/a.uss");

            Assert.IsTrue(UxmlText.LinksStylesheet(linked, "Assets/a.uss"));
            Assert.IsFalse(UxmlText.LinksStylesheet(Plain, "Assets/a.uss"));
            Assert.Less(UxmlText.BodyStart(linked), linked.Length);
        }
    }
}
