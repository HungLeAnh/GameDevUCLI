using NUnit.Framework;
using Ucli.Editor.Bridge;
using UnityEditor;

namespace Ucli.Tests
{
    /// <summary>
    /// The per-user switch itself. These tests flip the real EditorPrefs key but never call
    /// <see cref="BridgeHost.ApplySettings"/>, so the live bridge keeps running; the prior value is restored.
    /// What "off" does to the host is in <see cref="BridgeHostTests"/>.
    /// </summary>
    public class BridgeSettingsTests
    {
        private bool _hadKey;
        private bool _priorValue;

        [SetUp]
        public void SaveSetting()
        {
            _hadKey = EditorPrefs.HasKey(BridgeSettings.EnabledKey);
            _priorValue = EditorPrefs.GetBool(BridgeSettings.EnabledKey, true);
        }

        [TearDown]
        public void RestoreSetting()
        {
            if (_hadKey) EditorPrefs.SetBool(BridgeSettings.EnabledKey, _priorValue);
            else EditorPrefs.DeleteKey(BridgeSettings.EnabledKey);
        }

        [Test]
        public void TheBridgeIsOnUnlessTheUserTurnedItOff()
        {
            EditorPrefs.DeleteKey(BridgeSettings.EnabledKey);

            Assert.IsTrue(BridgeSettings.IsEnabled);
        }

        [Test]
        public void TurningItOffIsRemembered()
        {
            BridgeSettings.IsEnabled = false;

            Assert.IsFalse(EditorPrefs.GetBool(BridgeSettings.EnabledKey, true));
            Assert.IsFalse(BridgeSettings.IsEnabled);
        }

        [Test]
        public void TurningItBackOnIsRemembered()
        {
            BridgeSettings.IsEnabled = false;

            BridgeSettings.IsEnabled = true;

            Assert.IsTrue(BridgeSettings.IsEnabled);
        }
    }
}
