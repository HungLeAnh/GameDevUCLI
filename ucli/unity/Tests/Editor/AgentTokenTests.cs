using NUnit.Framework;

namespace Ucli.Tests
{
    public class AgentTokenTests
    {
        private const string Token = "0123456789abcdef0123456789abcdef";

        [Test]
        public void ANewTokenIs128BitsOfLowercaseHex()
        {
            StringAssert.IsMatch("^[0-9a-f]{32}$", AgentToken.New());
        }

        [Test]
        public void TwoNewTokensDiffer()
        {
            Assert.AreNotEqual(AgentToken.New(), AgentToken.New());
        }

        [Test]
        public void TheSameTokenMatches()
        {
            Assert.IsTrue(AgentToken.Matches(Token, string.Copy(Token)));
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("0123456789abcdef0123456789abcdee")]
        [TestCase("0123456789abcdef0123456789abcde")]
        [TestCase("0123456789abcdef0123456789abcdef0")]
        [TestCase("0123456789ABCDEF0123456789ABCDEF")]
        public void AnythingElseDoesNotMatch(string presented)
        {
            Assert.IsFalse(AgentToken.Matches(Token, presented));
        }

        [TestCase(null)]
        [TestCase("")]
        public void AnEmptyExpectedTokenMatchesNothing(string expected)
        {
            Assert.IsFalse(AgentToken.Matches(expected, expected));
        }
    }
}
