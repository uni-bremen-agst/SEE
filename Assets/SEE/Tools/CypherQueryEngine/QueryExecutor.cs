using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using UnityEngine;

using SEE.Graphs;

namespace SEE.Tools.CypherQueryEngine
{
    /// <summary>
    /// Main Class for the Engine
    /// Basically we take a List of all Edges or Nodes of a Graph and filter it with MATCH, WHERE and RETURN Functions.
    /// </summary>
    public class QueryExecutor
    {
        /// <summary>
        /// MATCH Pattern used in ExecuteQuery()
        /// </summary>
        private Pattern pattern;

        /// <summary>
        /// WHERE Condition used in ExecuteQuery()
        /// </summary>
        private Condition? condition = null;

        /// <summary>
        /// RETURN Requests used in ExecuteQuery()
        /// </summary>
        private ReturnRequest returns;

        /// <summary>
        /// Simple check if WHERE Condition is not null
        /// </summary>
        private bool whereExists = false;
        #region MATCH
        // MATCH //////////////////////////////////////////////////////////
        /// <summary>
        /// Takes either the nodes or edges List from graph.
        /// May filter List according to Type and/or Pattern form.
        /// </summary>
        /// <param name="graph">Graph to search in</param>
        /// <param name="searchPattern">Uses Pattern to search</param>
        /// <returns>List<MatchResult> to gather found pairings for each node/edge in graph</returns>
        public List<MatchResult> FindPattern(Graph graph, Pattern searchPattern)
        {
            if (searchPattern.Goal == null)
            {
                return FindNodes(graph, searchPattern);
            }
            List<MatchResult> found = new();
            foreach (Edge edge in graph.Edges())
            {
                // Nur gültige Edges zulassen
                if (!string.IsNullOrEmpty(searchPattern.Start.Type) &&
                    searchPattern.Start.Type != edge.Source.Type)
                {
                    continue;
                }
                if (!string.IsNullOrEmpty(searchPattern.Relation?.Type) &&
                    searchPattern.Relation.Type != edge.Type)
                {
                    continue;
                }
                if (!string.IsNullOrEmpty(searchPattern.Goal.Type) &&
                    searchPattern.Goal.Type != edge.Target.Type)
                {
                    continue;
                }
                // Variablenzuordnung
                Dictionary<string, GraphElement> variables = new();
                if (!string.IsNullOrEmpty(searchPattern.Start.Variable))
                {
                    variables.Add(searchPattern.Start.Variable, edge.Source);
                }
                if (!string.IsNullOrEmpty(searchPattern.Relation?.Variable))
                {
                    variables.Add(searchPattern.Relation.Variable, edge);
                }
                if (!string.IsNullOrEmpty(searchPattern.Goal.Variable))
                {
                    variables.Add(searchPattern.Goal.Variable, edge.Target);
                }
                found.Add(new MatchResult(variables));
            }
            return found;
        }

        /// <summary>
        /// Extension for FindPattern()
        /// </summary>
        /// <param name="graph">Graph to search in</param>
        /// <param name="searchPattern">Uses Pattern to search</param>
        /// <returns>List<MatchResult> to gather found pairings for each node in graph</returns>
        public List<MatchResult> FindNodes(Graph graph, Pattern searchPattern)
        {
            List<MatchResult> found = new();
            foreach (Node node in graph.Nodes())
            {
                if (!string.IsNullOrEmpty(searchPattern.Start.Type) &&
                    searchPattern.Start.Type != node.Type)
                {
                    continue;
                }
                Dictionary<string, GraphElement> variables = new();
                if (!string.IsNullOrEmpty(searchPattern.Start.Variable))
                {
                    variables.Add(searchPattern.Start.Variable, node);
                }
                found.Add(new MatchResult(variables));
            }
            return found;
        }
        #endregion
        #region WHERE
        // WHERE ///////////////////////////////////////////////////////
        /// <summary>
        /// Filters a list of found MatchResults based on WHERE Conditon
        /// </summary>
        /// <param name="found">Found Matches in graph</param>
        /// <param name="c">Filter Condition</param>
        /// <returns>Filtered List</returns>
        public List<MatchResult> FilterPatternsWhereCondition(List<MatchResult> found, Condition c)
        {
            return found.Where(match => c.CheckCondition(c, match)).ToList();
        }
        #endregion
        #region RETURN
        // RETURN ///////////////////////////////////////////////////////
        /// <summary>
        /// Constructs a table based on parameters.
        /// </summary>
        /// <param name="matches">Determines the Rows of the table</param>
        /// <param name="returnRequest">Determines the Columns of the table</param>
        /// <returns>QueryResult table</returns>
        public QueryResult ExecuteReturn(List<MatchResult> matches, ReturnRequest returnRequest)
        {
            // Build Table for n:m
            // Build Columns
            List<string> columns = new();
            foreach (ReturnColumn rs in returnRequest.Requests)
            {
                if (string.IsNullOrEmpty(rs.Property))
                {
                    columns.Add($"{rs.Variable}");
                }
                else
                {
                   columns.Add($"{rs.Variable}.{rs.Property}");
                }
            }

            // Build Rows // Build for multiple Graphs
            List<List<object>> rows = new();
            HashSet<GraphElement> gElem = new();
            foreach (MatchResult match in matches)
            {
                List<object> row = new();
                foreach (ReturnColumn rs in returnRequest.Requests)
                {
                    object cell = new();
                    if (string.IsNullOrEmpty(rs.Property))
                    {
                        cell = match.Variables[rs.Variable];
                        gElem.Add(match.Variables[rs.Variable]);
                    }
                    else if (!match.Variables[rs.Variable].TryGetAny(rs.Property, out object propertyValue))
                    {
                        cell = "null";
                    }
                    else
                    {
                        cell = propertyValue;
                    }
                    row.Add(cell);
                }
                rows.Add(row);
            }
            QueryResult qr = new QueryResult(columns, rows);
            qr.GraphElementsInTable = gElem;
            return qr;
        }
        #endregion
        #region Exceptions
        // Throw Exceptions ///////////////////////////////////////////////////////
        /// <summary>
        /// Checks if all Variables used in RETURN exist in MATCH.
        /// </summary>
        /// <param name="searchPattern">MATCH Pattern to compare Variables</param>
        /// <param name="returnRequest">RETURN Request to compare Variables</param>
        /// <exception cref="Exception">When RETURN has a Variable which was not defined in MATCH</exception>
        public void CompareReturnVariableWithPattern(Pattern searchPattern, ReturnRequest returnRequest)
        {
            foreach (ReturnColumn column in returnRequest.Requests)
            {
                if (column.Variable != searchPattern.Start.Variable && column.Variable != searchPattern.Goal?.Variable && column.Variable != searchPattern.Relation?.Variable)
                {
                    throw new Exception(
                        $"RETURN Variable '{column.Variable}' NOT in MATCH");
                }
            }
        }

        /// <summary>
        /// Checks if all Variables used in WHERE exist in MATCH.
        /// </summary>
        /// <param name="searchPattern">MATCH Pattern to compare Variables</param>
        /// <param name="currentCondition">WHERE Condition to compare Variables</param>
        /// <exception cref="Exception">When WHERE has a Variable which was not defined in MATCH</exception>
        public void CompareConditionVariableWithPattern(
            Pattern searchPattern, Condition currentCondition)
        {
            // check if condition has variable
            if (!string.IsNullOrEmpty(currentCondition.Variable) &&
                currentCondition.Variable != searchPattern.Start.Variable &&
                currentCondition.Variable != searchPattern.Goal?.Variable &&
                currentCondition.Variable != searchPattern.Relation?.Variable)
            {
                throw new Exception(
                    $"WHERE Variable '{currentCondition.Variable}' NOT in MATCH");
            }

            // Linken Teilbaum prüfen
            if (currentCondition.Left != null)
            {
                CompareConditionVariableWithPattern(searchPattern, currentCondition.Left);
            }

            // Rechten Teilbaum prüfen
            if (currentCondition.Right != null)
            {
                CompareConditionVariableWithPattern(searchPattern, currentCondition.Right);
            }
        }

        /// <summary>
        /// Checks if a Variable is used more than once in MATCH Pattern.
        /// Also checks for not supported form of the Pattern.
        /// </summary>
        /// <param name="searchPattern">MATCH Pattern to check</param>
        /// <exception cref="Exception">MATCH Pattern is not supported or contains multiples of the same Variable</exception>
        public void CompareVariablesInPattern(Pattern searchPattern)
        {
            // check if a variable in pattern is used more than once
            if ((searchPattern.Start.Variable == searchPattern.Goal?.Variable && !string.IsNullOrEmpty(searchPattern.Goal?.Variable)) ||
                (searchPattern.Start.Variable == searchPattern.Relation?.Variable && !string.IsNullOrEmpty(searchPattern.Relation?.Variable)) ||
                (searchPattern.Goal?.Variable == searchPattern.Relation?.Variable && !string.IsNullOrEmpty(searchPattern.Goal?.Variable)))
            {
                throw new Exception(
                    "MATCH Variable defined more than once");
            }
            // check if patternform is not accepted
            if ((searchPattern.Goal == null && searchPattern.Relation != null) ||
                (searchPattern.Goal != null && searchPattern.Relation == null))
            {
                throw new Exception(
                    "Not supported MATCH Form");
            }
        }
        #endregion
        #region Execute
        /////////////////////////////////////////////////////////////////////////////
        /// <summary>
        /// Contains Engine steps before graph is needed.
        /// InputQuery -> Parser -> ASTTree -> ConvertAST -> ThrowExceptions
        /// </summary>
        /// <param name="query">User-Input</param>
        public void PrepareExecute(string query)
        {
            ParseTree pt = new ParseTree(query);
            ASTRoot root = pt.GetTypedTree();
            // ASTRoot Evaluation ////////////////////////////////
            MatchASTNode parsePattern = root.Match;
            ExpressionASTNode? parseCondition = root.Match.Where;
            ReturnASTNode parseReturns = root.Return;
            // check if where exists
            whereExists = parseCondition is not null;
            // Convert from Parser ///////////////////////////////
            pattern = ConvertAST.ConvertPattern(parsePattern);
            if (whereExists)
            {
                condition = ConvertAST.ConvertCondition(parseCondition!);
            }
            returns = ConvertAST.ConvertReturn(parseReturns);

            // Throw Exceptions //////////////////////////////////
            // check if all variables in returns exist in pattern
            CompareReturnVariableWithPattern(pattern, returns);
            // check if the condition variable exist in pattern
            if (whereExists)
            {
                CompareConditionVariableWithPattern(pattern, condition!);
            }
            // check if a variable in pattern is used more than once
            CompareVariablesInPattern(pattern);
        }
        /// <summary>
        /// Gathers QueryResult tables for each graph in graphs
        /// Applies MATCH, WHERE and RETURN functions.
        /// </summary>
        /// <param name="graphs">Graphs to search in</param>
        /// <returns>QueryResults for each searched graph</returns>
        public List<QueryResult> ExecuteQuery(List<Graph> graphs)
        {
            List<QueryResult> result = new List<QueryResult>();
            QueryResult qr;

            foreach (Graph graph in graphs)
            {
                // MATCH
                List<MatchResult> foundPatterns = FindPattern(graph, pattern);
                // WHERE
                if (whereExists)
                {
                    foundPatterns = FilterPatternsWhereCondition(foundPatterns, condition!);
                }
                // RETURN
                qr = ExecuteReturn(foundPatterns, returns);
                qr.GraphName = graph.Name;
                result.Add(qr);
            }
            return result;
        }
        /// <summary>
        /// Combines PrepareExecute() and ExecuteQuery() in one function.
        /// </summary>
        /// <param name="graphs">Used for ExecuteQuery()</param>
        /// <param name="query">Used for PrepareExecute()</param>
        public List<QueryResult> FullExecute(List<Graph> graphs, string query)
        {
            PrepareExecute(query);
            return ExecuteQuery(graphs);
        }
        #endregion
    }
}
