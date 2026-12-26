
import json

cache = {}

def size(node):
    if "bytes" in node:
        return node["bytes"]
    if node["name"] not in cache:
        cache[node["name"]] = sum(size(child) for child in node["children"])
    return cache[node["name"]]

with open("tree.json") as f:
    print("total bytes:", size(json.load(f)))
