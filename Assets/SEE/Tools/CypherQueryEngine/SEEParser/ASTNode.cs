using System;
using System.Collections.Generic;

using SEE.Graphs;

namespace SEE.Tools.CypherQueryEngine
{
    /// <summary>
    /// The abstract node type every concrete node.
    /// </summary>
    public abstract class ASTNode
    {
    }

    /// <summary>
    /// The root node consisting of a MATCH and MATCH object.
    /// </summary>
    public class ASTRoot : ASTNode
    {
        /// <summary>
        /// The MATCH object defining the graph pattern.
        /// </summary>
        public MatchASTNode Match;
        /// <summary>
        /// The RETURN object defining which elements or values should be returned.
        /// </summary>
        public ReturnASTNode Return;
    }

    /// <summary>
    /// MATCH node containing patterns and the WHERE clause.
    /// </summary>
    public class MatchASTNode : ASTNode
    {
        /// <summary>
        /// The number of nodes contained in the MATCH patterns.
        /// </summary>
        public int NodeCount = 0;
        /// <summary>
        /// The number of relationships contained in the MATCH patterns.
        /// </summary>
        public int PathCount = 0;
        /// <summary>
        /// Dictionary mapping each variable name to its type (node or relationship).
        /// </summary>
        public Dictionary<string, string> Variables;
        /// <summary>
        /// The list of patterns defined in the MATCH clause.
        /// </summary>
        public List<PatternASTNode> PatternList;
        /// <summary>
        /// The optional WHERE clause used to filter the matched patterns.
        /// </summary>
        public ExpressionASTNode Where {  get; set; }

        /// <summary>
        /// Initializes a new MatchASTNode with empty variables and pattern lists.
        /// </summary>
        public MatchASTNode()
        {
            Variables = new Dictionary<string, string>();
            PatternList = new List<PatternASTNode>();
        }

        /// <summary>
        /// Sets the list of patterns, collects their variables and counts the nodes and paths.
        /// </summary>
        /// <param name="list">The list of patterns to be set.</param>
        /// <exception cref="NotSupportedException">Thrown if the same variable is used for both a node and an edge.</exception>
        public void SetPatternList(List<PatternASTNode> list)
        {
            PatternList = list;
            foreach (PatternASTNode pattern in list)
            {
                foreach (var entry in pattern.Variables)
                {
                    if (Variables.TryGetValue(entry.Key, out string existingType) && entry.Value != existingType)
                    {
                        throw new NotSupportedException($"The same variable: {entry.Key} must not be used for nodes and edges simultaneously.");
                    }
                    else
                    {
                        Variables[entry.Key] = entry.Value;
                    }
                }
            }
            foreach (var type in Variables)
            {
                if (type.Value == "Node")
                {
                    NodeCount++;
                }
                else
                {
                    PathCount++;
                }
            }
        }
    }

    /// <summary>
    /// Only a transport node.
    /// </summary>
    public class PatternListASTNode : ASTNode
    {
        /// <summary>
        /// The list of patterns contained in this node.
        /// </summary>
        public List<PatternASTNode> PatternsList { get; set; }
        /// <summary>
        /// Initializes a new PatternListASTNode with an empty list of patterns.
        /// </summary>
        public PatternListASTNode()
        {
            PatternsList = new List<PatternASTNode>();
        }
    }

    /// <summary>
    /// Node to store a single pattern within MATCH.
    /// </summary>
    public class PatternASTNode : ASTNode
    {
        /// <summary>
        /// The list of nodes and relationships contained in this pattern.
        /// </summary>
        public List<AttributableASTNode> Pattern { get; }
        /// <summary>
        /// Dictionary mapping variable names to their corresponding types (Node or Edge).
        /// </summary>
        public Dictionary<string, string> Variables;

        /// <summary>
        /// Initializes a new PatternASTNode with empty pattern and variable collections.
        /// </summary>
        public PatternASTNode()
        {
            Pattern = new List<AttributableASTNode>();
            Variables = new Dictionary<string, string>();
        }
        /// <summary>
        /// Adds an attributable AST node to the pattern and registers its variable, if present.
        /// </summary>
        /// <param name="attObj">The node or relationship to be added to the pattern.</param>
        public void AddPattern(AttributableASTNode attObj)
        {
            Pattern.Add(attObj);
            if (attObj.Variable != null)
            {
                string type = attObj is NodeASTNode ? "Node" : "Edge";
                Variables.Add(attObj.Variable, type);
            }
        }
    }

    /// <summary>
    /// The superclass of Edge, Node and Relationship.
    /// </summary>
    public abstract class AttributableASTNode : ASTNode
    {
        /// <summary>
        /// The variable name assigned to this element, if present.
        /// </summary>
        public string Variable { get; set; }
        /// <summary>
        /// The label assigned to this element, if present.
        /// </summary>
        public string Label { get; set; }
        /// <summary>
        /// Dictionary containing the properties of this element and their corresponding expressions.
        /// </summary>
        public Dictionary<string, ExpressionASTNode> Properties { get; set; }

        /// <summary>
        /// Adds a property with the specified key and expression value.
        /// Initializes the property dictionary if it does not exist yet.
        /// </summary>
        /// <param name="key">The name of the property.</param>
        /// <param name="value">The expression representing the property's value.</param>
        public void SetProperty(string key, ExpressionASTNode value)
        {
            if (Properties == null) Properties = new Dictionary<string, ExpressionASTNode>();
            Properties.Add(key, value);
        }
    }

    /// <summary>
    /// Node type attributable.
    /// </summary>
    public class NodeASTNode : AttributableASTNode
    {
        // intentionally empty
    }

    /// <summary>
    /// Edge type node.
    /// </summary>
    public class EdgeASTNode : AttributableASTNode
    {
        /// <summary>
        /// The source node of the edge.
        /// </summary>
        public NodeASTNode From { get; set; }
        /// <summary>
        /// The target node of the edge.
        /// </summary>
        public NodeASTNode To { get; set; }
        /// <summary>
        /// Indicates whether the relationship is undirected.
        /// </summary>
        public bool Undirected = false;
    }

    /// <summary>
    /// Relationship type to construct an edge with knowledge of its context.
    /// </summary>
    public class RelationshipASTNode : EdgeASTNode
    {
        /// <summary>
        /// Indicates whether the relationship points to the left.
        /// </summary>
        public bool Left { get; set; } = false;
        /// <summary>
        /// Indicates whether the relationship points to the right.
        /// </summary>
        public bool Right { get; set; } = false;

        /// <summary>
        /// Creates a new EdgeASTNode with the same endpoints, properties and attributes,
        /// but without the directional context stored in Left and Right.
        /// </summary>
        /// <returns>A new EdgeASTNode representing this relationship.</returns>
        public EdgeASTNode GetEdge()
        {
            return new EdgeASTNode()
            {
                From = this.From,
                To = this.To,
                Variable = this.Variable,
                Label = this.Label,
                Properties = this.Properties,
                Undirected = this.Undirected
            };
        }
    }

    /// <summary>
    /// A transaport node to transmit label properties.
    /// </summary>
    public class LabelASTNode : ASTNode
    {
        /// <summary>
        /// The name of the label.
        /// </summary>
        public string Name;
        /// <summary>
        /// Indicates whether the label expression is negated using NOT.
        /// </summary>
        public bool NOT;
    }

    /// <summary>
    /// RETURN node to filter the results.
    /// </summary>
    public class ReturnASTNode : ASTNode
    {
        /// <summary>
        /// Indicates whether duplicate results should be removed.
        /// </summary>
        public bool DISTINCT = false;
        /// <summary>
        /// Indicates whether all elements should be returned.
        /// </summary>
        public bool ANYTHING = false;
        /// <summary>
        /// The list of items to be returned.
        /// </summary>
        public List<ReturnItemASTNode> ReturnItems;
        /// <summary>
        /// The optional ordering specification for the results.
        /// </summary>
        public OrderASTNode Order;
        /// <summary>
        /// The maximum number of results to return.
        /// </summary>
        public int Limit;
    }

    /// <summary>
    /// Only a transport node.
    /// </summary>
    public class ReturnItemsASTNode : ASTNode
    {
        /// <summary>
        /// The list of items to be returned.
        /// </summary>
        public List<ReturnItemASTNode> ReturnItems;
        /// <summary>
        /// Indicates whether all elements should be returned.
        /// </summary>
        public bool ANYTHING = false;
        /// <summary>
        /// Initializes a new ReturnItemsASTNode with an empty list of return items.
        /// </summary>
        public ReturnItemsASTNode()
        {
            ReturnItems = new List<ReturnItemASTNode>();
        }
    }

    /// <summary>
    /// Node to store the RETURN items of the RETURN node.
    /// </summary>
    public class ReturnItemASTNode : ASTNode
    {
        /// <summary>
        /// The optional alias assigned to the return item.
        /// </summary>
        public string Alias = null;
        /// <summary>
        /// The expression defining the value to be returned.
        /// </summary>
        public ExpressionASTNode Expression;
        /// <summary>
        /// Initializes a new ReturnItemASTNode with the specified alias and expression.
        /// </summary>
        /// <param name="alias">The optional alias assigned to the return item.</param>
        /// <param name="exp">The expression defining the value to be returned.</param>
        public ReturnItemASTNode(string alias, ExpressionASTNode exp)
        {
            Alias = alias;
            Expression = exp;
        }
    }

    /// <summary>
    /// Node to store the RETURN order of the RETURN node.
    /// </summary>
    public class OrderASTNode : ASTNode
    {
        /// <summary>
        /// The list of expressions used for ordering.
        /// </summary>
        public List<(ExpressionASTNode by, string order)> OrderList { get; set; }

        /// <summary>
        /// Initializes a new OrderASTNode with an empty ordering list.
        /// </summary>
        public OrderASTNode()
        {
            OrderList = new List<(ExpressionASTNode by, string order)>();
        }
    }

    /// <summary>
    /// String transport node.
    /// </summary>
    public class StringASTNode : ASTNode
    {
        /// <summary>
        /// The string value stored in this node.
        /// </summary>
        public string Value { get; set; }
        /// <summary>
        /// Initializes a new StringASTNode with the specified string value.
        /// </summary>
        /// <param name="value">The string value to be stored.</param>
        public StringASTNode(string value)
        {
            Value = value;
        }
    }

    /// <summary>
    /// Node to store map entrys.
    /// </summary>
    public class MapASTNode : ASTNode
    {
        /// <summary>
        /// The map containing string keys and their corresponding expression values.
        /// </summary>
        public Dictionary<string, ExpressionASTNode> Map { get; set; }
        /// <summary>
        /// Initializes a new MapASTNode with an empty dictionary.
        /// </summary>
        public MapASTNode()
        {
            Map = new Dictionary<string, ExpressionASTNode>();
        }
    }

    /// <summary>
    /// Node to store a nested Expression.
    /// </summary>
    public class ExpressionASTNode : ASTNode
    {
        /// <summary>
        /// The left operand of the expression.
        /// </summary>
        public ExpressionASTNode LeftNode {  get; set; }
        /// <summary>
        /// The right operand of the expression.
        /// </summary>
        public ExpressionASTNode RightNode { get; set; }
        /// <summary>
        /// The operator connecting the operands.
        /// </summary>
        public string Operator { get; set; }
        /// <summary>
        /// The value represented by the expression, if applicable.
        /// </summary>
        public string Value { get; set; }
        /// <summary>
        /// The type of the expression.
        /// </summary>
        public string Type { get; set; }
        /// <summary>
        /// The graph element associated with the expression, if applicable.
        /// </summary>
        public GraphElement CurrentGraphElement { get; set; }
    }
}
