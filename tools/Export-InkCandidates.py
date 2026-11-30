"""Export potential player-facing text from every compiled Ink container."""
import argparse
import csv
import json
from pathlib import Path


def scan(node, path, writer):
    if isinstance(node, dict):
        for name, child in node.items():
            if isinstance(child, (list, dict)):
                scan(child, f"{path}.{name}", writer)
    if not isinstance(node, list):
        return

    for index, token in enumerate(node):
        position = f"{path}.{index}"
        if isinstance(token, (list, dict)):
            scan(token, position, writer)
            continue
        if not isinstance(token, str) or not token.startswith("^"):
            continue
        rest = node[index + 1:index + 4]
        kind, tags = None, ""
        is_choice = False
        if index > 0 and node[index - 1] == "str":
            # Choice text may carry a Unity Localization id inside the string
            # capture. Test the closing Ink evaluation before treating a
            # `#id` block as an ordinary line: currentChoices exposes that
            # literal label and does not resolve its nearby table id.
            block_start = max((i for i, value in enumerate(node[:index - 1]) if value == "ev"), default=-1)
            block_boundary = max((i for i, value in enumerate(node[:index - 1]) if isinstance(value, str) and value in {"/ev", "\n"}), default=-1)
            is_first_capture = block_start > block_boundary and "str" not in node[block_start + 1:index - 1]
            if is_first_capture:
                close = next((i for i, value in enumerate(node[index + 1:], start=index + 1) if value == "/str"), -1)
                if close >= 0:
                    for end, following in enumerate(node[close + 1:], start=close + 1):
                        if following == "\n" or following == "ev":
                            break
                        if following == "/ev":
                            is_choice = end + 1 < len(node) and isinstance(node[end + 1], dict) and "*" in node[end + 1]
                            break
        if is_choice:
            kind = "choice"
            if len(rest) == 3 and rest[0] == "#" and isinstance(rest[1], str) and rest[1].startswith("^id:"):
                tags = rest[1][1:]
        elif rest and rest[0] == "\n":
            kind = "line"
        elif len(rest) == 3 and rest[0] == "#" and isinstance(rest[1], str) and rest[1].startswith("^id:"):
            kind, tags = "line", rest[1][1:]
        if kind:
            parts = path.split(".")
            knot = parts[2] if len(parts) > 2 and parts[:2] == ["root", "2"] else parts[0]
            writer.writerow([knot, kind, position, token[1:], tags])


parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("story", type=Path)
parser.add_argument("report", type=Path)
args = parser.parse_args()
story = json.loads(args.story.read_text(encoding="utf-8-sig"))
with args.report.open("w", encoding="utf-8-sig", newline="") as target:
    writer = csv.writer(target, delimiter="\t")
    writer.writerow(["Knot", "Kind", "Path", "Text", "Tags"])
    scan(story["root"], "root", writer)
