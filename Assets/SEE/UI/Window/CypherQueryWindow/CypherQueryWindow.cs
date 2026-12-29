using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

using SEE;
using SEE.Controls;
using SEE.Controls.KeyActions;
using SEE.Controls.Players;
using SEE.Extensions;
using SEE.Game;
using SEE.Game.City;
using SEE.Graphs;
using SEE.GraphElementRefs;
using SEE.Tools.CypherQueryEngine;
using SEE.Utils;

namespace SEE.UI.Window.CypherQueryWindow
{
    /// <summary>
    /// This window will be used to run Cypher-Queries on graphs in the current scene.
    /// </summary>
    public class CypherQueryWindow : BaseWindow
    {
        // Variables //////////////////////////////////////
        /// <summary>
        /// List that stores all QueryResults of ExecuteQuery().
        /// Is needed for the output and its visualisation.
        /// </summary>
        private List<QueryResult> allQueryResults = new();

        /// <summary>
        /// List that stores all graphs in the current scene.
        /// ExecuteQuery() runs on all graphs in this List.
        /// </summary>
        private List<Graph> allLoadedGraphs = new List<Graph>();

        /// <summary>
        /// List that contains all GraphElements in allQueryResults.
        /// Used for highlight and dehighlight.
        /// </summary>
        private HashSet<GraphElement> foundGraphElementList = new();

        /// <summary>
        /// Pairs foundGraphElementList with References to GameObjects
        /// </summary>
        private Dictionary<GraphElement, GraphElementRef> refs = new();

        /// <summary>
        /// Default Text of outputText.
        /// It provides users with examples and explanations of the supported Cypher syntax.
        /// </summary>
        private readonly String helpText =
            "Cypher Syntax Help:\n" +
            "Every query requires a MATCH and a RETURN clause.\n"+

            "-- MATCH examples: --\n"+
            "MATCH (n)\n"+
            "Selects all nodes and assigns them to the variable n.\n\n"+

            "MATCH (n)-[r]-(m)\n"+
            "Selects all edges. The start nodes are assigned to n, the edges to r, and the end nodes to m.\n\n"+

            "MATCH (n:File)\n"+
            "Selects all nodes of type File.\n\n"+

            "MATCH ()-[r:help]->()\n"+
            "Selects every edge of type 'help' in the graph.\n\n"+

            "-- WHERE Beispiel: --\n"+
            "MATCH (n)\n"+
            "WHERE n.Source.Name = 'tx.c' AND n.Metric.LOC > 0\n"+
            "Filters the results of MATCH according to the conditions specified in WHERE.\n\n"+

            "-- RETURN Beispiel: --\n"+
            "MATCH (n:File)\n"+
            "RETURN n, n.Source.Name, n.Metric.LOC\n"+
            "Returns every node of type File, the Source.Name of each file, and the Metric.LOC of each file.";

        // Window Components ///////////////////////////////
        /// <summary>
        /// Project path of the prefab.
        /// </summary>
        private const string cypherQueryWindowPrefab = "Prefabs/UI/CypherQueryWindow/CypherQueryWindow";

        /// <summary>
        /// Project path of the Row prefab.
        /// </summary>
        private const string cypherQueryWindowRowPrefab = "Prefabs/UI/CypherQueryWindow/CypherQueryWindowRow";

        /// <summary>
        /// Project path of the GraphTitle prefab.
        /// </summary>
        private const string resultTitlePrefab = "Prefabs/UI/CypherQueryWindow/CypherQueryWindowGraphTitle";

        /// <summary>
        /// User Input for the Cypher-Query.
        /// Currently only MATCH, WHERE and RETURN supported.
        /// </summary>
        private TMP_InputField queryInput;

        /// <summary>
        /// Output of the Cypher-Query in form of a table.
        /// </summary>
        private TMP_Text outputText;

        /// <summary>
        /// The Transform of the UI container in which the query result content is displayed.
        /// It serves as the parent for the result title, column headers, and result rows.
        /// It is also used to easily clear all previously mentioned UI elements.
        /// </summary>
        private Transform resultContent;

        /// <summary>
        /// Button starts ExecuteQuery().
        /// </summary>
        private Button executeButton;

        /// <summary>
        /// Button clears the InputField and Output.
        /// Also dehighlights all highlighted nodes and edges from ExecuteQuery().
        /// </summary>
        private Button clearButton;

        /// <summary>
        /// Is called when the component is mounted and initializes it.
        /// </summary>
        protected override void Start()
        {
            Title = "Cypher Query";
            base.Start();
        }

        /// <summary>
        /// Initializes the component in a desktop environment.
        /// </summary>
        protected override void StartDesktop()
        {
            base.StartDesktop();

            GameObject root = PrefabInstantiator.InstantiatePrefab(cypherQueryWindowPrefab, Window.transform.Find("Content"), false);
            root.name = "Cypher Query Window";

            // QUERY INPUT
            queryInput = root.transform
                .Find("Content/QueryInput")
                .GetComponent<TMP_InputField>();

            queryInput.onSelect.AddListener(_ =>
            {
                SEEInput.KeyboardShortcutsEnabled = false;
            });

            queryInput.onDeselect.AddListener(_ =>
            {
                SEEInput.KeyboardShortcutsEnabled = true;
            });
            // OUTPUTEXT
            outputText = root.transform
                .Find("Content/ScrollView/Viewport/Content/OutputText")
                .GetComponent<TMP_Text>();
            outputText.text = helpText;

            // QUERY RESULT OUTPUT
            resultContent = root.transform
                .Find("Content/ScrollView/Viewport/Content/ResultContent");

            // EXECUTE BUTTON
            executeButton = root.transform
                .Find("Content/ExecuteButton")
                .GetComponent<Button>();

            executeButton.onClick.AddListener(ExecuteCatch);

            // CLEAR HIGHLIGHTS BUTTON
            clearButton = root.transform
                .Find("Content/ClearButton")
                .GetComponent<Button>();

            clearButton.onClick.AddListener(Clear);
        }

        /// <summary>
        /// Starts the main method and catches all exceptions.
        /// Writes the exception in the outputText of the Window.
        /// </summary>
        private void ExecuteCatch()
        {
            try
            {
                ExecuteQuery();
            }
            catch (Exception e)
            {
                outputText.text += $"Error: {e.Message}\n";
            }
        }

        /// <summary>
        /// Main Function for the Cypher-Query.
        /// Runs FullExecute() on all graphs in the scene.
        /// Constructs and outputs a string in form of a table.
        /// The table contains every QueryResult of FullExecute().
        /// Also dehighlights all Gameobjects and highlights GameObjects that are referenced in refs.
        /// </summary>
        /// <exception cref="Exception">When no graph is loaded</exception>
        private void ExecuteQuery()
        {
            outputText.text = "Error in the Query\n";
            allLoadedGraphs = new List<Graph>();
            ClearResult();

            // copied from Network.cs InitializeGame()
            SEECity[] cities = UnityEngine.Object.FindObjectsByType<SEECity>(FindObjectsSortMode.None);
            refs = new();

            foreach (SEECity city in cities)
            {
                Graph graph = city.LoadedGraph;
                if (graph is null)
                {
                    continue;
                }
                allLoadedGraphs.Add(graph);
                foreach (NodeRef nodeRef in city.GetComponentsInChildren<NodeRef>())
                {
                    if (nodeRef.Value is not null) {refs[nodeRef.Value] = nodeRef;}
                    nodeRef.gameObject.SetHighlight(false);
                }
                foreach (EdgeRef edgeRef in city.GetComponentsInChildren<EdgeRef>())
                {
                    if (edgeRef.Value is not null) {refs[edgeRef.Value] = edgeRef;}
                    edgeRef.gameObject.SetHighlight(false);
                }
            }

            // GRAPH INPUT
            if (allLoadedGraphs.Count == 0) // No Input Graph found, use throw Exception
            {
                throw new Exception("No Graph loaded");
            }

            // ENGINE
            allQueryResults = new QueryExecutor().FullExecute(allLoadedGraphs, queryInput.text);

            // RESULT OUTPUT
            foreach (QueryResult qr in allQueryResults)
            {
                List<CypherQueryWindowRow> allGeneratedRows = new();
                CypherQueryWindowRow row;

                row = AddResultHeader(qr);
                allGeneratedRows.Add(row);

                foreach (List<object> queryRow in qr.Rows)
                {
                    row = AddResultRow(queryRow);
                    allGeneratedRows.Add(row);
                }
                // Formatting
                List<float> maxWidths = getMaxWidths(allGeneratedRows);
                foreach (CypherQueryWindowRow generatedRow in allGeneratedRows)
                {
                    SetRowWidths(maxWidths, generatedRow);
                }
            }
            // HIGHLIGHT
            // Gather GraphElement Lists
            foundGraphElementList = new();
            foreach (QueryResult qr in allQueryResults)
            {
                foundGraphElementList.UnionWith(qr.GraphElementsInTable);
            }
            StringBuilder result = new();

            // Highlight all GraphElements in List
            int highlight_counter = 0;
            foreach (GraphElement element in foundGraphElementList)
            {
                if (refs.TryGetValue(element, out GraphElementRef r))
                {
                    GameObject g = r.gameObject;
                    // highlight g
                    g.EnableGlowOutline();
                    highlight_counter += 1;
                }
                else
                {
                    // Improvemend Suggestion: write "No Unity object for highlighting found"
                    // if no element to highlight was found instead of mentioning every element in a seperate Line.
                    result.AppendLine($"{element.ToShortString()}: Failed to highlight.");
                }
            }
            result.AppendLine($"{highlight_counter} Objects successfully highlighted.");
            outputText.text = result.ToString();
        }

        /// <summary>
        /// Helpmethod for formatting the QueryResult Table in the UI.
        /// Search every row of a QueryResult and finds the maximum Width of every Column.
        /// The widest cell of a column determines the width of the entire colum.
        ///
        /// Example:
        /// Row1: [cell1{width:10}, cell2{width:30}, cell3{width:100}]
        /// Row2: [cell4{width:100}, cell5{width:10}, cell6{width:10}]
        /// getMaxWidths([Row1, Row2]) = [100, 30, 100]
        /// </summary>
        /// <param name="rows">rows to search in.</param>
        /// <returns>List of maximum widths as floats</returns>
        private List<float> getMaxWidths(List<CypherQueryWindowRow> rows)
        {
            List<float> maxWidths = new();
            int countColumn = 0;
            while (countColumn < rows[0].Cells.Count())
            {
                float maxWidth = 0;
                int countRow = 0;
                while (countRow < rows.Count())
                {
                    float pref = rows[countRow].Cells[countColumn].PreferredWidth;
                    if (maxWidth < pref){maxWidth = pref;}
                    countRow += 1;
                }
                maxWidths.Add(maxWidth);
                countColumn += 1;
            }
            return maxWidths;
        }

        /// <summary>
        /// Helpmethod for formatting the QueryResult Table in the UI.
        /// Takes a row and formats all cells according to maxWidths.
        /// </summary>
        /// <param name="maxWidths">List of cell-widths for each column</param>
        /// <param name="row">single row to be formatted</param>
        private void SetRowWidths(List<float> maxWidths, CypherQueryWindowRow row)
        {
            int i = 0;
            while (i < row.Cells.Count())
            {
                row.Cells[i].SetWidth(maxWidths[i] + 10);
                i += 1;
            }
        }

        /// <summary>
        /// Adds the header of a query result.
        /// Contains a bit of text above the QueryResult Table containing the graph name of the QueryResult.
        /// Also adds AddHeaderRow.
        /// </summary>
        /// <param name="qr">QueryResult to get the name from. Also is forwards its columns to AddHeaderRow.</param>
        /// <returns>Row from AddHeaderRow</returns>
        private CypherQueryWindowRow AddResultHeader(QueryResult qr)
        {
            GameObject titleObject = PrefabInstantiator.InstantiatePrefab(
                resultTitlePrefab,
                resultContent,
                false
            );
            TMP_Text title = titleObject.MustGetComponent<TMP_Text>();
            title.text = "Graph Name: " + qr.GraphName;
            return AddHeaderRow(qr.Columns);
        }

        /// <summary>
        /// Row above the result rows.
        /// Contains only the names of the columns.
        /// Uses HeaderCells, which just contain a string.
        /// </summary>
        /// <param name="columns">List of names of the columns.</param>
        /// <returns>Described row to be displayed.</returns>
        private CypherQueryWindowRow AddHeaderRow(List<string> columns)
        {
            GameObject rowObject = PrefabInstantiator.InstantiatePrefab(
                cypherQueryWindowRowPrefab,
                resultContent,
                false
            );
            CypherQueryWindowRow row =
                rowObject.MustGetComponent<CypherQueryWindowRow>();

            foreach (string column in columns)
            {
                row.AddHeaderCell(column);
            }
            return row;
        }

        /// <summary>
        /// Adds a result row to the result table.
        /// Adds cells which contains the objects from <paramref name="values"/>>.
        /// Each cell contains one object.
        /// </summary>
        /// <param name="values">List of objects for the cells.</param>
        /// <returns>Described row to be displayed.</returns>
        private CypherQueryWindowRow AddResultRow(List<object> values)
        {
            GameObject rowObject = PrefabInstantiator.InstantiatePrefab(
                cypherQueryWindowRowPrefab,
                resultContent,
                false
            );
            CypherQueryWindowRow row = rowObject.MustGetComponent<CypherQueryWindowRow>();
            foreach (object value in values)
            {
                GraphElementRef reference = null;

                if (value is GraphElement element)
                {
                    refs.TryGetValue(element, out reference);
                }
                row.AddCell(value, reference);
            }
            return row;
        }

        /// <summary>
        /// Destroys all UI objects in resultContent.
        /// </summary>
        private void ClearResult()
        {
            foreach (Transform child in resultContent)
            {
                Destroy(child.gameObject);
            }
        }

        /// <summary>
        /// Resets the query window by removing all highlights, clearing stored query results
        /// and loaded graphs, and restoring the default help text.
        /// </summary>
        private void Clear()
        {
            // Dehighlight everything
            SEECity[] cities = UnityEngine.Object.FindObjectsByType<SEECity>(FindObjectsSortMode.None);
            foreach (SEECity city in cities)
            {
                foreach (NodeRef nodeRef in city.GetComponentsInChildren<NodeRef>())
                {
                    nodeRef.gameObject.SetHighlight(false);
                }
                foreach (EdgeRef edgeRef in city.GetComponentsInChildren<EdgeRef>())
                {
                    edgeRef.gameObject.SetHighlight(false);
                }
            }
            // reset all variables
            allQueryResults = new();
            allLoadedGraphs = new List<Graph>();
            foundGraphElementList = new();
            refs = new();
            ClearResult();

            // reset Window Text
            outputText.text = helpText;
        }
        #region BaseWindow
        /// <inheritdoc />
        public override void RebuildLayout()
        {
            // Nothing needs to be done.
        }

        /// <inheritdoc />
        public override void UpdateFromNetworkValueObject(WindowValues valueObject)
        {
            Title = valueObject.Title;
        }

        /// <inheritdoc />
        protected override void InitializeFromValueObject(WindowValues valueObject)
        {
            Title = valueObject.Title;
        }
        #endregion
    }
}
