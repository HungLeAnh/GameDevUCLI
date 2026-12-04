using NUnit.Framework;
using Ucli.Editor.Bridge;

namespace Ucli.Tests
{
    /// <summary>A test key prefix, so the live bridge's token and port are untouched.</summary>
    public class BridgeSessionStateTests
    {
        private const string Prefix = "Ucli.Tests.BridgeSessionState.";

        private BridgeSessionState _session;

        [SetUp]
        public void CreateSession()
        {
            _session = new BridgeSessionState(Prefix);
            _session.Clear();
        }

        [TearDown]
        public void ClearSession()
        {
            _session.Clear();
        }

        [Test]
        public void TheTokenIs128BitsOfHex()
        {
            StringAssert.IsMatch("^[0-9a-f]{32}$", _session.LoadOrCreateToken());
        }

        [Test]
        public void TheTokenStaysTheSameForTheSession()
        {
            var first = _session.LoadOrCreateToken();

            Assert.AreEqual(first, new BridgeSessionState(Prefix).LoadOrCreateToken());
        }

        [Test]
        public void ANewSessionGetsANewToken()
        {
            var first = _session.LoadOrCreateToken();

            _session.Clear();

            Assert.AreNotEqual(first, _session.LoadOrCreateToken());
        }

        [Test]
        public void NoPortIsRememberedAtFirst()
        {
            Assert.IsNull(_session.LastPort);
        }

        [Test]
        public void TheRememberedPortIsReadBack()
        {
            _session.RememberPort(6543);

            Assert.AreEqual(6543, new BridgeSessionState(Prefix).LastPort);
        }

        [Test]
        public void AnotherPrefixSeesNothing()
        {
            _session.LoadOrCreateToken();
            _session.RememberPort(6543);
            var other = new BridgeSessionState(Prefix + "Other.");

            Assert.IsNull(other.LastPort);
            Assert.AreNotEqual(_session.LoadOrCreateToken(), other.LoadOrCreateToken());
            other.Clear();
        }
    }
}
