"""Validate documentation examples with Python 3.10+ and the standard library.

This is fixture consistency checking, not an API implementation or approval verifier.
Run from any directory: python /path/to/docs/ask-see/examples/validate.py
"""

import json
from datetime import datetime
from pathlib import Path

HERE = Path(__file__).resolve().parent


def require(condition, message):
    if not condition:
        raise ValueError(message)


def unique_object(pairs):
    result = {}
    for key, value in pairs:
        require(key not in result, f"Duplicate JSON key: {key}")
        result[key] = value
    return result


def load(name):
    def invalid_constant(value):
        raise ValueError(f"Non-finite JSON value: {value}")
    return json.loads((HERE / name).read_text(encoding="utf-8"),
                      object_pairs_hook=unique_object, parse_constant=invalid_constant)


def validate():
    graph = load("graph.json")
    cases = load("exchanges.json")["cases"]
    decision = load("approved-decision.json")
    decision_schema = load("approved-decision.schema.json")
    mcp = load("mcp.json")
    nodes = {n["node_id"]: n for n in graph["nodes"]}
    require(len(nodes) == len(graph["nodes"]), "Duplicate node IDs")
    all_edges = graph["dependency_edges"] + graph["hierarchy_edges"]
    require(len({e["edge_id"] for e in all_edges}) == len(all_edges), "Duplicate edge IDs")
    for e in all_edges:
        require(e["source_id"] in nodes and e["target_id"] in nodes, "Dangling edge")
    for n in nodes.values():
        parent = n["parent_id"]
        require(parent is None or parent in nodes, "Dangling parent")
        seen = {n["node_id"]}
        while parent:
            require(parent not in seen, "Hierarchy cycle")
            seen.add(parent)
            parent = nodes[parent]["parent_id"]
        source = n["source"]
        if source:
            require(1 <= source["start_line"] <= source["end_line"], "Invalid node range")
            require(not source["path"].startswith("/") and ".." not in source["path"].split("/"),
                    "Invalid source path")
            if source["path"] in graph["sources"]:
                file = graph["sources"][source["path"]]
                require(source["source_revision"] == file["source_revision"], "Source revision mismatch")
                require(source["end_line"] <= len(file["lines"]), "Node range exceeds file")
            else:
                require(source["path"] in graph["missing_paths"], "Unexpected missing source")
    expected_hierarchy = {(n["parent_id"], n["node_id"]) for n in nodes.values() if n["parent_id"]}
    require({(e["source_id"], e["target_id"]) for e in graph["hierarchy_edges"]} == expected_hierarchy,
            "Hierarchy edges differ from parent fields")
    require(sum(n["name"] == "Process" for n in nodes.values()) == 2, "Ambiguity fixture missing")
    require(nodes["arch"]["source"] is None, "Missing-location fixture lost")
    require(nodes["missing"]["source"]["path"] not in graph["sources"], "Missing-file fixture lost")
    require(not nodes["hidden"]["visible"], "Hidden-node fixture lost")
    require(len({i["instance_id"] for i in graph["instances"]}) == 2, "Two instances required")
    for instance in graph["instances"]:
        require(instance["city_id"] == graph["city_id"], "Instance city mismatch")
        require(instance["node_count"] == len(nodes), "Wrong node count")
        require(instance["edge_count"] == len(graph["dependency_edges"]), "Wrong dependency count")

    indexed = {c["id"]: c for c in cases}
    require(len(indexed) == len(cases), "Duplicate exchange IDs")
    tools = {"find_nodes", "get_node", "neighbors", "read_source", "focus", "clear", "show_path",
             "open_code", "city_status", "decisions"}
    require(tools <= {c["tool"] for c in cases if c["expected"]["status"] == 200},
            "Every tool needs a successful example")
    for c in cases:
        body = c["expected"]["body"]
        ok = c["expected"]["status"] < 300
        require(c["http"]["method"] == "POST" and c["http"]["path"] == "/v1/" + c["tool"], "Wrong route")
        require(set(body) == {"api_version", "request_id", "data", "error"}, "Wrong envelope")
        require(body["api_version"] == "1.0", "Wrong API version")
        require((body["error"] is None) == ok, "Status/error disagreement")
        require((body["data"] is not None) == ok, "Status/data disagreement")
        require(len(json.dumps(c["http"]["body"]).encode()) <= 65536, "Oversize request fixture")
        require(len(json.dumps(body).encode()) <= 1048576, "Oversize response fixture")
        if not ok:
            require(set(body["error"]) == {"code", "message", "retryable", "details"}, "Wrong error shape")
        elif "context" in c["http"]["body"]:
            require(body["data"]["context"] == c["http"]["body"]["context"], "Context not preserved")

    def data(id): return indexed[id]["expected"]["body"]["data"]
    def arguments(id): return indexed[id]["http"]["body"]
    def code(id): return indexed[id]["expected"]["body"]["error"]["code"]

    require(data("get-node")["node"] == nodes["svc-a"], "Wrong get_node record")
    matching = sorted((n for n in nodes.values() if n["name"] == "Process"), key=lambda n: n["node_id"])
    require(data("find-ambiguous")["items"] == matching, "Search fixture mismatch")
    require(data("find-page-1")["items"] + data("find-page-2")["items"] == matching, "Pagination gaps")
    require(arguments("find-page-2")["cursor"] == data("find-page-1")["next_cursor"], "Cursor mismatch")
    require(data("find-page-2")["next_cursor"] is None, "Final page must terminate")
    for id in ("neighbors-out", "neighbors-in", "hierarchy"):
        a = arguments(id)
        edges = graph["hierarchy_edges"] if a.get("relation") == "hierarchy" else graph["dependency_edges"]
        outgoing = a.get("direction", "out") == "out"
        selected = sorted((e for e in edges if e["source_id" if outgoing else "target_id"] == a["node_id"]),
                          key=lambda e: e["edge_id"])
        expected = [{"edge": e, "node": nodes[e["target_id" if outgoing else "source_id"]]} for e in selected]
        require(data(id)["items"] == expected, "Wrong directed neighborhood")
    source = data("read-source")
    lines = graph["sources"][source["path"]]["lines"]
    require(source["text"] == "\n".join(lines[source["start_line"] - 1:source["end_line"]]), "Source slice mismatch")
    require("\n\n" in source["text"], "Blank line was lost")
    require(arguments("past-eof")["end_line"] > len(lines) and code("past-eof") == "invalid_range", "EOF case")
    edge_map = {e["edge_id"]: e for e in graph["dependency_edges"]}
    for id in ("show-path", "reverse-path"):
        a = arguments(id)
        valid = all((edge_map[e]["source_id"], edge_map[e]["target_id"]) == tuple(a["node_ids"][i:i+2])
                    for i, e in enumerate(a["edge_ids"]))
        require(valid == (id == "show-path"), "Directed path fixture mismatch")
    for tool in ("focus", "clear", "show_path", "open_code"):
        id = "shared-" + tool
        require(arguments(id)["scope"] == "everyone" and code(id) == "not_supported_yet", "Scope case")
        require(indexed[id]["expected"]["status"] == 422, "Scope HTTP status")
    require(data("clear")["cleared_operation_ids"] == [data("focus")["operation_id"]], "Effect sequence")
    require(data("clear-again")["cleared_operation_ids"] == [], "Clear no-op")
    require(data("open-hidden")["node_id"] == "hidden" and code("hidden-focus") == "node_not_visible", "Visibility distinction")
    require(data("second-instance")["node"] == data("get-node")["node"], "Persistent identity changed")
    require(code("stale-graph") == "stale_graph", "Stale revision case")

    fields = {"schema_version", "decision_id", "city_id", "meeting_id", "entry_id", "version", "title", "statement",
              "rationale", "node_refs", "evidence", "created_at", "approval"}
    require(set(decision) == fields, "Decision fields differ from contract")
    require(set(decision_schema["required"]) == fields and
            set(decision_schema["properties"]) == fields, "Decision schema fields differ from contract")
    require(decision_schema["additionalProperties"] is False, "Decision schema must reject unknown fields")
    require(decision["schema_version"] == "1.0" and type(decision["version"]) is int and decision["version"] >= 1,
            "Decision version")
    for key, maximum in (("title", 200), ("statement", 4000), ("rationale", 8000)):
        require(isinstance(decision[key], str) and len(decision[key]) <= maximum, "Decision text limit")
    require(decision["title"] and decision["statement"], "Empty decision")
    approval = decision["approval"]
    require(set(approval) == {"status", "approved_by", "approved_at", "receipt_id"}, "Approval fields")
    require(set(decision_schema["properties"]["approval"]["required"]) == set(approval), "Approval schema fields")
    require(approval["status"] == "approved", "Approval status")
    require("synthetic" in approval["receipt_id"], "Example must not suggest real approval")
    for timestamp in (decision["created_at"], approval["approved_at"]):
        require(timestamp.endswith("Z"), "Timestamps must be UTC")
    require(datetime.fromisoformat(approval["approved_at"].replace("Z", "+00:00")) >=
            datetime.fromisoformat(decision["created_at"].replace("Z", "+00:00")), "Approval predates creation")
    require(data("city-status")["items"] == graph["instances"], "Discovery fixture drift")
    require(decision["entry_id"] and decision["entry_id"] not in {e["entry_id"] for e in decision["evidence"]},
            "Decision entry must be distinct from example evidence")
    for ref in decision["node_refs"]:
        require(all(ref["project_revision"] == i["project_revision"] for i in graph["instances"]),
                "Persistent project revision mismatch")
        require(set(ref) == {"city_id", "node_id", "project_revision"}, "Node ref fields")
        require(ref["city_id"] == graph["city_id"] and ref["node_id"] in nodes, "Invalid example decision ref")
    require(all(e["meeting_id"] == decision["meeting_id"] for e in decision["evidence"]), "Evidence meeting")
    require(data("decisions-get")["decision"] == decision, "Decision get differs")
    require(data("decisions-list")["items"] == [decision], "Decision list differs")
    require(arguments("approved-ingestion")["decision"] == decision, "Ingestion record differs")
    require(code("unverified-ingestion") == "approval_unverified", "Unverified approval case missing")
    require(code("display-name-is-not-approval") == "approval_unverified", "Display name must not establish approval")
    require(code("raw-transcript-is-not-decision") == "invalid_argument", "Raw transcript must not become a decision")
    require(code("approval-store-unavailable") == "decisions_unavailable", "Approval verification must fail closed")
    bundle = load("../exemples.json")
    require(bundle["contract"] == load("exchanges.json")["contract"] == "ask-see/1.0-draft.3", "Bundle contract drift")
    for key, name in (("graph", "graph.json"), ("exchanges", "exchanges.json"),
                      ("mcp", "mcp.json"), ("approved_decision", "approved-decision.json"),
                      ("approved_decision_schema", "approved-decision.schema.json")):
        require(bundle[key] == load(name), "Consolidated example drift: " + key)
    for mapping in mcp:
        c = indexed[mapping["case_id"]]
        result = mapping["response"]["result"]
        require(mapping["request"]["params"] == {"name": c["tool"], "arguments": c["http"]["body"]}, "MCP arguments")
        require(result["structuredContent"] == c["expected"]["body"], "MCP result changed HTTP envelope")
        require(json.loads(result["content"][0]["text"]) == result["structuredContent"], "MCP text mismatch")
        require(result["isError"] == (result["structuredContent"]["error"] is not None), "MCP error flag")
    print(f"Validated {len(nodes)} nodes, {len(all_edges)} edges, {len(cases)} exchanges, and {len(mcp)} MCP mappings.")
    print("No live API, Unity behavior, or genuine human approval was tested.")


if __name__ == "__main__":
    validate()
