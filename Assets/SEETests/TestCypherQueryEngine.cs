
using NUnit.Framework;
using System.Collections.Generic;

using SEE.Graphs;
using SEE.Tools.CypherQueryEngine;

namespace SEE.Utils
{
    /// <summary>
    /// Tests the three main methods used in PrepareExecute() of class QueryExecutor.
    /// FindPattern()
    /// CheckCondition()
    /// ExecuteReturn()
    /// </summary>
    internal class TestQueryExecutor
    {
        /// <summary>
        /// node for construction of Test graph.
        /// </summary>
        private Node node;

        /// <summary>
        /// node for construction of Test graph.
        /// </summary>
        private Node node2;

        /// <summary>
        /// node for construction of Test graph.
        /// </summary>
        private Node node3;

        /// <summary>
        /// graph used for multiple tests.
        /// </summary>
        private Graph graph;

        /// <summary>
        /// MatchResult for easier CheckCondition tests.
        /// </summary>
        private MatchResult match;

        [SetUp]
        public void SetUp()
        {
            node = new Node
            {
                ID = "n1",
                SourceName = "n1",
                Type = "Type1"
            };
            node2 = new Node
            {
                ID = "n2",
                SourceName = "n2",
                Type = "Type1"
            };

            node3 = new Node
            {
                ID = "n3",
                SourceName = "n3",
                Type = "Type2"
            };
            node.SetInt("TestInt", 10);
            node.SetString("Name", "Test");

            graph = new Graph("TESTPATH", "Test Graph");
            graph.AddNode(node);
            graph.AddNode(node2);
            graph.AddNode(node3);

            graph.AddEdge(node, node2, "call");
            graph.AddEdge(node, node2, "use");
            graph.AddEdge(node2, node3, "call");

            match = new(new Dictionary<string, GraphElement>
            {
                { "n", node }
            });
        }

        #region FINDPATTERN
        /// <summary>
        /// Tests whether FindPattern returns all nodes matching a pattern
        /// containing a single node without any type or property constraints.
        /// </summary>
        [Test]
        public void FindPattern_SingleNode_ReturnsAllMatchingNodes()
        {
            Pattern pattern = new Pattern(new PatternNode("n", null), null, null);
            QueryExecutor qx = new();

            List<MatchResult> result = qx.FindPattern(graph, pattern);

            Assert.AreEqual(3, result.Count);
        }

        /// <summary>
        /// Tests whether FindPattern returns all matching patterns containing
        /// two nodes connected by a relationship without any type or property constraints.
        /// </summary>
        [Test]
        public void FindPattern_Relationship_ReturnsMatchingPattern()
        {
            Pattern pattern = new Pattern(
                new PatternNode("a", null),
                new PatternEdge(null, null),
                new PatternNode("b", null)
            );

            QueryExecutor qx = new();

            List<MatchResult> result = qx.FindPattern(graph, pattern);

            Assert.AreEqual(3, result.Count);
        }

        /// <summary>
        /// Tests whether FindPattern returns no results when no relationship
        /// matches the specified type and variable constraints.
        /// </summary>
        [Test]
        public void FindPattern_Relationship_NothingFound()
        {
            Pattern pattern = new Pattern(
                new PatternNode("a", null),
                new PatternEdge("c", "False"),
                new PatternNode("b", null)
            );

            QueryExecutor qx = new();

            List<MatchResult> result = qx.FindPattern(graph, pattern);

            Assert.AreEqual(0, result.Count);
        }

        /// <summary>
        /// Tests whether FindPattern returns only patterns containing
        /// a relationship of the specified type.
        /// </summary>
        [Test]
        public void FindPattern_Relationship_SpecificResultsFound()
        {
            Pattern pattern = new Pattern(
                new PatternNode("a", null),
                new PatternEdge("c", "call"),
                new PatternNode("b", null)
            );

            QueryExecutor qx = new();

            List<MatchResult> result = qx.FindPattern(graph, pattern);

            Assert.AreEqual(2, result.Count);
        }
        #endregion
        #region CHECKCONDITION
        /// <summary>
        /// Tests whether CheckCondition correctly evaluates a greater-than comparison
        /// between a node property and an integer value.
        /// </summary>
        [Test]
        public void CheckCondition_GreaterThan_ReturnsTrue()
        {
            Condition c = new Condition(
                new Condition("n", "TestInt"),
                new Condition(3),
                ">"
            );

            Assert.IsTrue(c.CheckCondition(c, match));
        }

        /// <summary>
        /// Tests whether CheckCondition correctly evaluates a greater-equals comparison
        /// between a node property and an integer value.
        /// </summary>
        [Test]
        public void CheckCondition_GreaterEquals_ReturnsTrue()
        {
            Condition c = new Condition(
                new Condition("n", "TestInt"),
                new Condition(3),
                ">="
            );

            Assert.IsTrue(c.CheckCondition(c, match));
        }

        /// <summary>
        /// Tests whether CheckCondition correctly evaluates a less-than comparison
        /// between a node property and an integer value, returning false when the condition is not met.
        /// </summary>
        [Test]
        public void CheckCondition_LessThan_ReturnsFalse()
        {
            Condition c = new Condition(
                new Condition("n", "TestInt"),
                new Condition(3),
                "<"
            );

            Assert.IsFalse(c.CheckCondition(c, match));
        }

        /// <summary>
        /// Tests whether CheckCondition correctly evaluates a less-equals comparison
        /// between a node property and an integer value, returning false when the condition is not met.
        /// </summary>
        [Test]
        public void CheckCondition_LessEquals_ReturnsFalse()
        {
            Condition c = new Condition(
                new Condition("n", "TestInt"),
                new Condition(3),
                "<="
            );

            Assert.IsFalse(c.CheckCondition(c, match));
        }

        /// <summary>
        /// Tests whether CheckCondition correctly evaluates an equals comparison
        /// between a node property and an integer value.
        /// </summary>
        [Test]
        public void CheckCondition_EqualityInt_ReturnsTrue()
        {
            Condition c = new Condition(
                new Condition("n", "TestInt"),
                new Condition(10),
                "="
            );

            Assert.IsTrue(c.CheckCondition(c, match));
        }

        /// <summary>
        /// Tests whether CheckCondition correctly evaluates an equals comparison
        /// between a node property and a string value.
        /// </summary>
        [Test]
        public void CheckCondition_EqualityString_ReturnsTrue()
        {
            Condition c = new Condition(
                new Condition("n", "Name"),
                new Condition("Test"),
                "="
            );

            Assert.IsTrue(c.CheckCondition(c, match));
        }

        /// <summary>
        /// Tests whether CheckCondition correctly evaluates an equals comparison
        /// between a node property and an integer value, returning false when the values are not equal.
        /// </summary>
        [Test]
        public void CheckCondition_NotEqual_ReturnsFalse()
        {
            Condition c = new Condition(
                new Condition("n", "TestInt"),
                new Condition(3),
                "="
            );

            Assert.IsFalse(c.CheckCondition(c, match));
        }

        /// <summary>
        /// Tests whether CheckCondition correctly evaluates an AND operation
        /// combining two conditions that both evaluate to true.
        /// </summary>
        [Test]
        public void CheckCondition_AND_ReturnsTrue()
        {
            Condition c = new Condition(
                new Condition(new Condition("n", "TestInt"),new Condition(10),"="),
                new Condition(new Condition("n", "Name"),new Condition("Test"),"="),
                "AND"
            );

            Assert.IsTrue(c.CheckCondition(c, match));
        }

        /// <summary>
        /// Tests whether CheckCondition correctly evaluates an OR operation
        /// when at least one of the two conditions evaluates to true.
        /// </summary>
        [Test]
        public void CheckCondition_OR_ReturnsTrue()
        {
            Condition c = new Condition(
                new Condition(new Condition("n", "TestInt"),new Condition(10),"="),
                new Condition(new Condition("n", "Name"),new Condition("False"),"="),
                "OR"
            );

            Assert.IsTrue(c.CheckCondition(c, match));
        }

        /// <summary>
        /// Tests whether CheckCondition correctly evaluates a NOT operation.
        /// </summary>
        [Test]
        public void CheckCondition_NOT_ReturnsTrue()
        {
            Condition c = new Condition(
                new Condition(new Condition("n", "TestInt"),new Condition(3),"="),
                null,
                "NOT"
            );

            Assert.IsTrue(c.CheckCondition(c, match));
        }

        /// <summary>
        /// Tests whether CheckCondition returns false when comparing a non-existing
        /// node property with a value.
        /// </summary>
        [Test]
        public void CheckCondition_NonExistingProperty_ReturnsFalse()
        {
            Condition c = new(
                new Condition("n", "NonExistingProperty"),
                new Condition(10),
                "="
            );

            Assert.IsFalse(c.CheckCondition(c, match));
        }
        #endregion
        #region EXECUTERETURN
        /// <summary>
        /// Tests whether ExecuteReturn correctly returns a graph element
        /// when the RETURN clause contains only a variable.
        /// </summary>
        [Test]
        public void ExecuteReturn_OnlyVariable_ReturnsGraphElement()
        {
            ReturnRequest request = new ReturnRequest(
                new List<ReturnColumn>
                {
                    new ReturnColumn("n", null)
                });

            QueryExecutor qx = new();

            QueryResult result = qx.ExecuteReturn(
                new List<MatchResult> { match }, request);
            Assert.AreEqual(1, result.Columns.Count);
            Assert.AreEqual("n", result.Columns[0]);
            Assert.AreEqual(1, result.Rows.Count);
            Assert.AreSame(node, result.Rows[0][0]);
            Assert.IsTrue(result.GraphElementsInTable.Contains(node));
        }

        /// <summary>
        /// Tests whether ExecuteReturn correctly returns the value of a specified
        /// node property when the RETURN clause contains a variable and a property.
        /// </summary>
        [Test]
        public void ExecuteReturn_Property_ReturnsPropertyValue()
        {

            ReturnRequest request = new ReturnRequest(
                new List<ReturnColumn>
                {
                    new ReturnColumn("n", "Name")
                });

            QueryExecutor qx = new();

            QueryResult result = qx.ExecuteReturn(
                new List<MatchResult> { match }, request);

            // Assert
            Assert.AreEqual("n.Name", result.Columns[0]);
            Assert.AreEqual(node.GetString("Name"), result.Rows[0][0]);
        }

        /// <summary>
        /// Tests whether ExecuteReturn correctly returns both a graph element
        /// and its property value as separate columns.
        /// </summary>
        [Test]
        public void ExecuteReturn_VariableAndProperty_ReturnsBothColumns()
        {
            ReturnRequest request = new ReturnRequest(
                new List<ReturnColumn>
                {
                    new ReturnColumn("n", null),
                    new ReturnColumn("n", "Name")
                });

            QueryExecutor qx = new();

            QueryResult result = qx.ExecuteReturn(
                new List<MatchResult> { match }, request);

            Assert.AreEqual(2, result.Columns.Count);
            Assert.AreEqual("n", result.Columns[0]);
            Assert.AreEqual("n.Name", result.Columns[1]);
            Assert.AreSame(node, result.Rows[0][0]);
            Assert.AreEqual(node.GetString("Name"), result.Rows[0][1]);
        }

        /// <summary>
        /// Tests whether ExecuteReturn returns the string "null" when the requested
        /// node property does not exist.
        /// </summary>
        [Test]
        public void ExecuteReturn_NonExistingProperty_ReturnsNullString()
        {
            ReturnRequest request = new ReturnRequest(
                new List<ReturnColumn>
                {
                    new ReturnColumn("n", "Fake")
                });

            QueryExecutor qx = new();

            QueryResult result = qx.ExecuteReturn(
                new List<MatchResult> { match }, request);

            Assert.AreEqual("null", result.Rows[0][0]);
        }
        #endregion
    }
}
