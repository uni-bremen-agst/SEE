using System;
using System.Collections.Generic;
using System.Linq;

namespace SEE.Tools.CypherQueryEngine
{
    /// <summary>
    /// Describes the given MATCH Pattern from the parsed User-Input.
    /// It is essentially an easy to use Datastructure made from the Parser Output.
    /// Could be replaced with MatchASTNode directly from Parser.
    /// </summary>
    public class Pattern
    {
        public PatternNode Start { get; set; }
        public PatternEdge? Relation { get; set; }
        public PatternNode? Goal { get; set; }

        public Pattern(PatternNode start, PatternEdge? r, PatternNode? goal)
        {
            Start = start;
            Relation = r;
            Goal = goal;
        }
    }
    /// <summary>
    /// A node in Cypher can have the following form:
    /// ()
    /// (Variable)
    /// (Variable:Type)
    /// This class allows construction of all of them for the Pattern.
    /// </summary>
    public class PatternNode
    {
        public string? Variable { get; set; }
        public string? Type { get; set; }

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
        public string? Variable { get; set; }
        public string? Type { get; set; }

        public PatternEdge(string? v, string? t)
        {
            Variable = v;
            Type = t;
        }
    }
}
