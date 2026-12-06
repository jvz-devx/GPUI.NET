#!/usr/bin/env python3
"""tools/parity/doclinks.py [root] (lane P2): every relative Markdown link in README.md, QUICKSTART.md, THIRD_PARTY_NOTICES.md and
docs/**/*.md (recursive, unlike scripts/qa/doc-links.py which reads docs/*.md only) must point to a file or directory of the tree.
Links into machine-local directories (results/, artifacts/, milestones/, .reference/, .tools/, .cache/, work/) or outside the checkout
are counted separately as "machine-local" even when the target exists on this machine, because a clone does not have them; name a
docs/evidence/INDEX.md entry instead. Anchors are not checked; http(s)/mailto links are skipped; fenced code blocks are skipped.
Exit 1 when a tracked link is broken; machine-local links are reported (they are the owning doc's to fix). Standard library only."""
import os
import re
import sys

LOCAL = ("results", "artifacts", "milestones", ".reference", ".tools", ".cache", "work")
root = os.path.abspath(sys.argv[1] if len(sys.argv) > 1 else os.path.join(os.path.dirname(__file__), "..", ".."))
files = [os.path.join(root, f) for f in ("README.md", "QUICKSTART.md", "THIRD_PARTY_NOTICES.md") if os.path.exists(os.path.join(root, f))]
for dp, dns, fns in os.walk(os.path.join(root, "docs")):
    dns.sort()
    files += sorted(os.path.join(dp, f) for f in fns if f.endswith(".md"))
link = re.compile(r"\]\(([^)\s]+)(?:\s+\"[^\"]*\")?\)")
broken, local, n = [], [], 0
for f in files:
    in_code = False
    for ln, line in enumerate(open(f, encoding="utf-8"), 1):
        if line.lstrip().startswith("\x60\x60\x60"):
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
            where = os.path.relpath(full, root)
            first = where.split(os.sep)[0]
            item = "%s:%d -> %s" % (rel, ln, target)
            if first == ".." or os.path.isabs(path) or first in LOCAL:
                local.append(item)
            elif not os.path.exists(full):
                broken.append(item)
print("doc links: %d relative links in %d files" % (n, len(files)))
print("broken (tracked paths): %d" % len(broken))
for b in broken:
    print("  BROKEN " + b)
print("machine-local (results/, artifacts/, outside the checkout, ...): %d" % len(local))
for b in local:
    print("  LOCAL  " + b)
sys.exit(1 if broken else 0)
