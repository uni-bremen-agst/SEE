using System;
using System.Collections.Generic;
using System.Linq;

using SEE.Graphs;

namespace SEE.Tools.CypherQueryEngine
{
    /// <summary>
    /// Table as the Output of the Query.
    /// Is the Output of the CypherQueryEngine.
    /// </summary>
    public class QueryResult
    {
        /// <summary>
        /// Name of the graph from which this QueryResult was created using the CypherQueryEngine.
        /// </summary>
        public string GraphName { get; set; } = "";

        /// <summary>
        /// Is the Top Row on the table and contains the "Titles" of each Column.
        /// </summary>
        public List<string> Columns { get; set; }

        /// <summary>
        /// 2-Dimensional List which contains the data.
        /// Each inner list represents one row in the result table.
        /// The objects in each row correspond to the columns defined in <see cref="Columns"/>.
        /// Each object is either a <see cref="GraphElement"/> or a value (e.g. a string or an integer).
        /// Each row should contain the same number of objects as there are columns.
        /// </summary>
        public List<List<object>> Rows { get; set; }

        /// <summary>
        /// Contains all GraphElements that are added to the rows.
        /// Used to easier highlight all GraphElements in Table.
        /// </summary>
        public HashSet<GraphElement> GraphElementsInTable { get; set; } = new();

        /// <summary>
        /// Initializes a new QueryResult with the specified column names and rows.
        /// </summary>
        /// <param name="columns">The column names of the result table.</param>
        /// <param name="rows">The data rows of the result table.</param>
        public QueryResult(List<string> columns, List<List<object>> rows)
        {
            Columns = columns;
            Rows = rows;
        }
    }
}
