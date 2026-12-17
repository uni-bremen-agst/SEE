using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace SEE.Issues.Trackers
{
    /// <summary>
    /// Tests for <see cref="AtlassianDocumentFormat"/>.
    /// </summary>
    internal class TestAtlassianDocumentFormat
    {
        [Test]
        public void TestNullAndNonObject()
        {
            Assert.AreEqual(string.Empty, AtlassianDocumentFormat.ToText(null));
            Assert.AreEqual(string.Empty, AtlassianDocumentFormat.ToText(JValue.CreateNull()));
            Assert.AreEqual(string.Empty, AtlassianDocumentFormat.ToText(new JArray()));
        }

        [Test]
        public void TestHeadingCodeAndRule()
        {
            JObject document = Document(
                "{'type':'heading','attrs':{'level':2},'content':[{'type':'text','text':'Steps'}]}",
                "{'type':'codeBlock','attrs':{'language':'csharp'},'content':[{'type':'text','text':'int x = 1;\\nx++;'}]}",
                "{'type':'rule'}");

            Assert.AreEqual("## Steps\n\n```csharp\nint x = 1;\nx++;\n```\n\n---", AtlassianDocumentFormat.ToText(document));
        }

        [Test]
        public void TestNestedLists()
        {
            JObject document = Document(
                "{'type':'orderedList','attrs':{'order':3},'content':["
                + "{'type':'listItem','content':[{'type':'paragraph','content':[{'type':'text','text':'first'}]},"
                + "{'type':'bulletList','content':[{'type':'listItem','content':[{'type':'paragraph','content':[{'type':'text','text':'inner'}]}]}]}]},"
                + "{'type':'listItem','content':[{'type':'paragraph','content':[{'type':'text','text':'second'}]}]}]}");

            Assert.AreEqual("3. first\n   - inner\n4. second", AtlassianDocumentFormat.ToText(document));
        }

        [Test]
        public void TestInlineNodesAndMarks()
        {
            JObject document = Document(
                "{'type':'paragraph','content':["
                + "{'type':'mention','attrs':{'id':'123','text':'@Rainer'}},"
                + "{'type':'text','text':' see '},"
                + "{'type':'text','text':'the docs','marks':[{'type':'link','attrs':{'href':'https://example.org'}}]},"
                + "{'type':'text','text':' and '},"
                + "{'type':'text','text':'Foo.Bar','marks':[{'type':'code'}]},"
                + "{'type':'text','text':' '},"
                + "{'type':'emoji','attrs':{'shortName':':smile:'}},"
                + "{'type':'text','text':' by '},"
                + "{'type':'date','attrs':{'timestamp':'1797465600000'}},"
                + "{'type':'hardBreak'},"
                + "{'type':'inlineCard','attrs':{'url':'https://example.org/browse/SEE-1'}}]}");

            Assert.AreEqual("@Rainer see [the docs](https://example.org) and `Foo.Bar` :smile: by 2026-12-17\n"
                            + "https://example.org/browse/SEE-1",
                            AtlassianDocumentFormat.ToText(document));
        }

        [Test]
        public void TestBlockquoteAndTable()
        {
            JObject document = Document(
                "{'type':'blockquote','content':[{'type':'paragraph','content':[{'type':'text','text':'quoted'}]}]}",
                "{'type':'table','content':["
                + "{'type':'tableRow','content':[{'type':'tableHeader','content':[{'type':'paragraph','content':[{'type':'text','text':'A'}]}]},"
                + "{'type':'tableHeader','content':[{'type':'paragraph','content':[{'type':'text','text':'B'}]}]}]},"
                + "{'type':'tableRow','content':[{'type':'tableCell','content':[{'type':'paragraph','content':[{'type':'text','text':'1'}]}]},"
                + "{'type':'tableCell','content':[{'type':'paragraph','content':[{'type':'text','text':'2'}]}]}]}]}");

            Assert.AreEqual("> quoted\n\nA | B\n1 | 2", AtlassianDocumentFormat.ToText(document));
        }

        [Test]
        public void TestUnknownNodesKeepTheirText()
        {
            JObject document = Document(
                "{'type':'panel','attrs':{'panelType':'info'},'content':[{'type':'paragraph','content':[{'type':'text','text':'note'}]}]}",
                "{'type':'somethingNew','content':[{'type':'text','text':'inline'}]}");

            Assert.AreEqual("note\n\ninline", AtlassianDocumentFormat.ToText(document));
        }

        [Test]
        public void TestFromText()
        {
            JObject document = AtlassianDocumentFormat.FromText("first line\r\nsecond line\n\n\nnext paragraph\n");

            JArray content = (JArray)document["content"];
            Assert.AreEqual("doc", (string)document["type"]);
            Assert.AreEqual(1, (int)document["version"]);
            Assert.AreEqual(2, content.Count);
            CollectionAssert.AreEqual(new[] { "text", "hardBreak", "text" },
                                      ((JArray)content[0]["content"]).Select(n => (string)n["type"]));
            Assert.AreEqual("first line\nsecond line\n\nnext paragraph", AtlassianDocumentFormat.ToText(document));
        }

        [Test]
        public void TestFromTextWithEmptyLineInParagraph()
        {
            JObject document = AtlassianDocumentFormat.FromText("a\n \nb");

            // ADF does not allow empty text nodes.
            foreach (JToken node in document["content"][0]["content"])
            {
                Assert.IsTrue((string)node["type"] == "hardBreak" || ((string)node["text"]).Length > 0);
            }
        }

        [Test]
        public void TestFromBlankText()
        {
            Assert.IsNull(AtlassianDocumentFormat.FromText(null));
            Assert.IsNull(AtlassianDocumentFormat.FromText(" \n "));
        }

        /// <summary>
        /// Returns an ADF document whose content consists of the given block nodes.
        /// </summary>
        /// <param name="blocks">The block nodes in JSON notation (single quotes allowed).</param>
        /// <returns>The document.</returns>
        private static JObject Document(params string[] blocks)
        {
            return JObject.Parse("{'type':'doc','version':1,'content':[" + string.Join(",", blocks) + "]}");
        }
    }
}
