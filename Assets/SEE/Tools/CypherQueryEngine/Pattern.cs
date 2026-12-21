using System;
using System.Collections.Generic;
using System.Linq;

namespace SEE.Tools.CypherQueryEngine
{
    /// <summary>
    /// Describes the given MATCH Pattern from the parsed User-Input.
    /// It is essentially an easy to use Datastructure made from the Parser Output.
    /// A Pattern can describe a node or an edge.
    /// If it describes a node, then Relation and Goal are null.
    /// </summary>
    public class Pattern
    {
        /// <summary>
        /// The starting node of the pattern.
        /// </summary>
        public PatternNode Start { get; set; }

        /// <summary>
        /// The optional relationship edge connecting the start and goal nodes.
        /// </summary>
        public PatternEdge? Relation { get; set; }

        /// <summary>
        /// The optional goal node of the pattern.
        /// </summary>
        public PatternNode? Goal { get; set; }

        /// <summary>
        /// Initializes a new pattern with a start node, an optional relationship, and an optional goal node.
        /// </summary>
        /// <param name="start">The starting node of the pattern.</param>
        /// <param name="r">The relationship edge connecting the nodes, if present.</param>
        /// <param name="goal">The goal node of the pattern, if present.</param>
        public Pattern(PatternNode start, PatternEdge? r, PatternNode? goal)
        {
            Start = start;
            Relation = r;
            Goal = goal;
        }
    }
    /// <summary>
    /// A node in Cypher can have the following forms:
    /// ()
    /// (Variable)
    /// (Variable:Type)
    /// This class allows construction of all of them for the Pattern.
    /// </summary>
    public class PatternNode
    {
        /// <summary>
        /// The optional variable assigned to the node.
        /// </summary>
        public string? Variable { get; set; }

        /// <summary>
        /// The optional type of the node.
        /// </summary>
        public string? Type { get; set; }

        /// <summary>
        /// Initializes a new pattern node with an optional variable and type.
        /// </summary>
        /// <param name="v">The variable assigned to the node, if present.</param>
        /// <param name="t">The type of the node, if present.</param>
        public PatternNode(string? v, string? t)
        {
            Variable = v;
            Type = t;
        }
    }

    /// <summary>
    /// An edge in Cypher can have the following form:
    /// --[]--
    /// --[Variable]--
    /// --[Variable:Type]--
    /// This class allows construction of all of them for the Pattern.
    /// </summary>
    public class PatternEdge
    {
        /// <summary>
        /// The optional variable assigned to the edge.
        /// </summary>
        public string? Variable { get; set; }

        /// <summary>
        /// The optional type of the edge.
        /// </summary>
        public string? Type { get; set; }

        /// <summary>
        /// Initializes a new pattern edge with an optional variable and type.
        /// </summary>
        /// <param name="v">The variable assigned to the edge, if present.</param>
        /// <param name="t">The type of the edge, if present.</param>
        public PatternEdge(string? v, string? t)
        {
            Variable = v;
            Type = t;
        }
    }
}
