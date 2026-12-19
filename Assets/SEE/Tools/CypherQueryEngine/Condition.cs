using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.AccessControl;
using System.Xml;
using UnityEngine;

using SEE.Graphs;

namespace SEE.Tools.CypherQueryEngine
{
    /// <summary>
    /// WHERE Condition
    /// Is a nested tree. Example:
    ///       AND
    ///     /     \
    ///    >       ==
    ///   / \     /  \
    /// age 30  Name John
    /// </summary>
    public class Condition
    {
        /// <summary>
        /// Tree Nodes compares Left and Right Child, depending of the operator.
        /// </summary>
        // Tree Node
        public string? Operator { get; set; }
        public Condition? Left {  get; set; }
        public Condition? Right {  get; set; }

        /// <summary>
        /// Tree Leafes only exist to transform into a Value based on their Variable and Property in GetValue().
        /// </summary>
        // Tree Leaf
        public string? Variable { get; set; }
        public string? Property { get; set; }

        /// <summary>
        /// Values are Leafes in the Tree and are compared to each other based on their parent operator.
        /// </summary>
        // Value
        public object? Value { get; set; }

        // Constructors
        // Tree Node
        public Condition(Condition l, Condition r, string op)
        {
            Left = l;
            Right = r;
            Operator = op;
        }
        // Tree Leaf
        public Condition(string v, string property)
        {
            Variable = v;
            Property = property;
        }
        // Value
        public Condition(object value)
        {
            Value = value;
        }

        /// <summary>
        /// Function that applies the WHERE Condition on a specific MatchResult.
        /// Recursive Function for logical operators
        /// Uses GetValue for comparative operators
        /// </summary>
        /// <param name="c">Recursive Condition</param>
        /// <param name="match">Tree Leafs search in match for a Value</param>
        /// <returns>True if the MatchResult fulfills the WHERE Condition</returns>
        /// <exception cref="Exception"></exception>
        public bool CheckCondition(Condition c, MatchResult match)
        {
            if (c.Operator == null)
            {
                throw new Exception("WHERE is not a BOOLEAN Term");
            }
            object? left;
            object? right;
            switch (c.Operator)
            {
                case "AND":
                    return CheckCondition(c.Left!, match) &&
                           CheckCondition(c.Right!, match);

                case "OR":
                    return CheckCondition(c.Left!, match) ||
                           CheckCondition(c.Right!, match);

                case "NOT":
                    return !CheckCondition(c.Left!, match);

                case "=":
                    left = GetValue(c.Left!, match);
                    right = GetValue(c.Right!, match);
                    if (left == null || right == null) {return false;}

                    return Equals(left, right);

                case ">":
                    left = GetValue(c.Left!, match);
                    right = GetValue(c.Right!, match);
                    if (left == null || right == null) {return false;}

                    return Convert.ToSingle(left)
                         > Convert.ToSingle(right);

                case "<":
                    left = GetValue(c.Left!, match);
                    right = GetValue(c.Right!, match);
                    if (left == null || right == null) {return false;}

                    return Convert.ToSingle(left)
                         < Convert.ToSingle(right);
                case ">=":
                    left = GetValue(c.Left!, match);
                    right = GetValue(c.Right!, match);
                    if (left == null || right == null) {return false;}

                    return Convert.ToSingle(left)
                         >= Convert.ToSingle(right);
                case "<=":
                    left = GetValue(c.Left!, match);
                    right = GetValue(c.Right!, match);
                    if (left == null || right == null) {return false;}

                    return Convert.ToSingle(left)
                         <= Convert.ToSingle(right);

                default:
                    throw new Exception("Not supported Operator in WHERE");
            }
        }
        /// <summary>
        /// Used to turn the leafes of the nested tree into comparable values
        /// </summary>
        /// <param name="c">Recursive Condition</param>
        /// <param name="match">Tree Leafs search in match for a Value</param>
        /// <returns>Usable Value for CheckCondition</returns>
        /// <exception cref="Exception"></exception>
        private object? GetValue(Condition c, MatchResult match)
        {
            // Value Leaf
            if (c.Value != null)
            {
                return c.Value;
            }
            // Tree Leaf
            if (c.Variable != null)
            {
                // if there is no variable, then null
                if (!match.Variables.TryGetValue(c.Variable, out GraphElement? element))
                {return null;}
                // if found GraphElement is null, then return null
                if (element is null)
                {return null;}
                // if there is only a variable, then return the element. Needed for example: WHERE n = m
                if (c.Property == null)
                {return element;}
                // if the property is not found in the GraphElement, then return null
                if (!element.TryGetAny(c.Property, out object? propertyValue))
                {return null;}
                return propertyValue;
            }
            throw new Exception("Faulty WHERE Condition");
        }

    }
}
