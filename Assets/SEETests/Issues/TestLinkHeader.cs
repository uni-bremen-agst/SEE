using NUnit.Framework;

namespace SEE.Issues
{
    /// <summary>
    /// Tests for <see cref="LinkHeader"/>.
    /// </summary>
    internal class TestLinkHeader
    {
        [Test]
        public void TestNextLinkOfGitHub()
        {
            // As sent by GitHub for the first page of the issues of SEE.
            const string header = "<https://api.github.com/repositories/202318786/issues?state=all&per_page=3"
                + "&after=Y3Vyc29yOnYyOpLPAAABon_QXyDPAAAAAaSyxtU%3D&page=2>; rel=\"next\"";
            Assert.AreEqual("https://api.github.com/repositories/202318786/issues?state=all&per_page=3"
                            + "&after=Y3Vyc29yOnYyOpLPAAABon_QXyDPAAAAAaSyxtU%3D&page=2",
                            LinkHeader.GetNextUrl(header));
        }

        [Test]
        public void TestSeveralLinks()
        {
            const string header = "<https://example.org/items?page=1>; rel=\"prev\", "
                + "<https://example.org/items?page=3>; rel=\"next\", "
                + "<https://example.org/items?page=5>; rel=\"last\"";
            Assert.AreEqual("https://example.org/items?page=3", LinkHeader.GetNextUrl(header));
            Assert.AreEqual("https://example.org/items?page=1", LinkHeader.GetUrl(header, "prev"));
            Assert.AreEqual("https://example.org/items?page=5", LinkHeader.GetUrl(header, "last"));
        }

        [Test]
        public void TestRelationAmongSeveralRelationTypes()
        {
            const string header = "<https://example.org/items?page=2>; rel=\"next last\"";
            Assert.AreEqual("https://example.org/items?page=2", LinkHeader.GetNextUrl(header));
            Assert.AreEqual("https://example.org/items?page=2", LinkHeader.GetUrl(header, "last"));
        }

        [Test]
        public void TestFurtherParameters()
        {
            const string header = "<https://example.org/items?page=2>; title=\"Page 2\"; rel=\"next\"";
            Assert.AreEqual("https://example.org/items?page=2", LinkHeader.GetNextUrl(header));
        }

        [Test]
        public void TestNoNextLink()
        {
            Assert.IsNull(LinkHeader.GetNextUrl("<https://example.org/items?page=1>; rel=\"prev\""));
            Assert.IsNull(LinkHeader.GetNextUrl("<https://example.org/items?page=1>; rel=\"nextpage\""));
            Assert.IsNull(LinkHeader.GetNextUrl(string.Empty));
            Assert.IsNull(LinkHeader.GetNextUrl(null));
        }
    }
}
