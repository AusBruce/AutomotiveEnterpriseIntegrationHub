"""TC-10. Check the wire shapes used by the operations candidate on native HTTP."""
import re
from uuid import UUID

from contracts import candidate

DOCUMENT = candidate("operations")
SCHEMAS = DOCUMENT["components"]["schemas"]


def response(path, method, status, data):
    resource = path.split("?")[0]
    matches = [ops[method] for route, ops in DOCUMENT["paths"].items()
               if re.fullmatch(re.sub(r"\{\w+\}", "[^/]+", route), resource)]
    assert len(matches) == 1
    replies = matches[0]["responses"]
    assert str(status) in replies
    schema = replies["200"]["content"]["application/json"]["schema"] if status == 200 else SCHEMAS["Error"]
    check(schema, data)


def check(schema, value):
    if "$ref" in schema:
        return check(SCHEMAS[schema["$ref"].split("/")[-1]], value)
    if "anyOf" in schema:
        assert schema["anyOf"][1] == {"type": "null"}
        return None if value is None else check(schema["anyOf"][0], value)
    if "oneOf" in schema and "type" not in schema:
        alternatives = [s for s in schema["oneOf"] if value["kind"] in s["properties"]["kind"]["enum"]]
        assert len(alternatives) == 1
        return check(alternatives[0], value)
    if "oneOf" in schema:
        # ERP inventory requires either all three price fields or three nulls.
        alternatives = [s for s in schema["oneOf"] if all(
            (value[key] is None) == (field["type"] == "null") for key, field in s["properties"].items())]
        assert len(alternatives) == 1
    types = schema["type"]
    if value is None:
        assert "null" in types
        return
    if isinstance(types, list):
        types = types[0]
    if types == "object":
        assert isinstance(value, dict) and set(schema["required"]) <= value.keys() <= schema["properties"].keys()
        for key, field in value.items():
            check(schema["properties"][key], field)
    elif types == "array":
        assert isinstance(value, list) and len(value) <= schema.get("maxItems", len(value))
        for item in value:
            check(schema["items"], item)
    elif types == "string":
        assert type(value) is str and value in schema.get("enum", [value])
        assert schema.get("minLength", 0) <= len(value) <= schema.get("maxLength", len(value))
        if "pattern" in schema:
            assert re.fullmatch(schema["pattern"], value)
        if schema.get("format") == "uuid":
            assert str(UUID(value)) == value and schema.get("not", {}).get("const") != value
    elif types == "boolean":
        assert type(value) is bool
    else:
        assert type(value) is int or (types == "number" and type(value) is float)
        assert schema.get("minimum", value) <= value <= schema.get("maximum", value)
