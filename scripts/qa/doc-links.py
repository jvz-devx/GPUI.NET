#!/usr/bin/env python3
"""scripts/qa/doc-links.py [root]: checks every relative Markdown link in README.md, QUICKSTART.md, SECURITY.md, THIRD_PARTY_NOTICES.md and
docs/*.md points to an existing file or directory (anchors are not checked; http(s)/mailto links are skipped; links into
results/ and artifacts/ are reported separately because those directories are machine-local and not part of a clone).
Exit 1 when a link to a tracked-tree path is broken. Standard library only."""
import os, re, sys

root = os.path.abspath(sys.argv[1] if len(sys.argv) > 1 else os.path.join(os.path.dirname(__file__), "..", ".."))
files = [os.path.join(root, f) for f in ("README.md", "QUICKSTART.md", "SECURITY.md", "THIRD_PARTY_NOTICES.md") if os.path.exists(os.path.join(root, f))]
d = os.path.join(root, "docs")
files += sorted(os.path.join(d, f) for f in os.listdir(d) if f.endswith(".md"))
link = re.compile(r"\]\(([^)\s]+)(?:\s+\"[^\"]*\")?\)")
broken, local_only, n = [], [], 0
for f in files:
    in_code = False
    for ln, line in enumerate(open(f, encoding="utf-8"), 1):
        if line.lstrip().startswith("```"):
            in_code = not in_code
            continue
        if in_code:
            continue
        for m in link.finditer(line):
            target = m.group(1)
            if re.match(r"^(https?:|mailto:|#)", target):
                continue
            n += 1
            path = target.split("#", 1)[0]
            full = os.path.normpath(os.path.join(os.path.dirname(f), path))
            rel = os.path.relpath(f, root)
            if not os.path.exists(full):
                where = os.path.relpath(full, root)
                (local_only if where.split(os.sep)[0] in ("results", "artifacts", "milestones") else broken).append("%s:%d -> %s" % (rel, ln, target))
print("checked %d relative links in %d files" % (n, len(files)))
print("broken (tracked paths): %d" % len(broken))
for b in broken:
    print("  BROKEN " + b)
print("links to machine-local results/artifacts that do not exist here: %d" % len(local_only))
for b in local_only:
    print("  LOCAL  " + b)
sys.exit(1 if broken else 0)
